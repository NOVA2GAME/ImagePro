using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Nova.IMGPro.Editor
{
    [InitializeOnLoad]
    internal static class UIBlurCompositionPreview
    {
        static bool enabled = true;
        static UIBlurComposition preview;
        static double nextUpdate;
        static bool saving;
        static bool changingPlayMode;

        internal static UIBlurComposition Active => preview;
        internal static bool Enabled
        {
            get => enabled;
            set
            {
                enabled = value;
                if (!value) Stop();
                nextUpdate = 0;
            }
        }

        static UIBlurCompositionPreview()
        {
            EditorApplication.update += Update;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.quitting += Stop;
            EditorSceneManager.sceneClosing += OnSceneClosing;
            EditorSceneManager.sceneSaving += OnSceneSaving;
            EditorSceneManager.sceneSaved += OnSceneSaved;
            PrefabStage.prefabStageOpened += OnPrefabStageOpened;
        }

        static void Update()
        {
            if (changingPlayMode || Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode
                || EditorApplication.isCompiling || EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer
                || saving || !Enabled || PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                Stop();
                return;
            }
            if (EditorApplication.timeSinceStartup < nextUpdate) return;
            nextUpdate = EditorApplication.timeSinceStartup + 1.0 / 20;

            EditorWindow[] windows = Resources.FindObjectsOfTypeAll<EditorWindow>();
            bool hasGameView = false;
            foreach (EditorWindow window in windows)
                hasGameView |= window.GetType().FullName == "UnityEditor.GameView";
            if (!hasGameView || !HasEligiblePreviewCamera())
            {
                Stop();
                return;
            }

            if (!preview)
            {
                // 展示引用和运行状态只保存在临时代理上，模糊参数由 Renderer Feature 统一提供。
                GameObject controller = new("BlurUI Edit Preview") { hideFlags = HideFlags.HideAndDontSave };
                preview = controller.AddComponent<UIBlurComposition>();
                preview.BeginEditorPreview();
            }
            // Screen 尺寸在编辑态随 GUI 窗口变化，只在 Game 相机入口采集、创建 RT 及抑制原生绘制。
            // 此处仅请求重绘，保留已经完成的合成展示，避免鼠标事件显示尚未提交的新 RT。
            foreach (EditorWindow window in windows)
                if (window.GetType().FullName == "UnityEditor.GameView") window.Repaint();
        }

        static bool HasEligiblePreviewCamera()
        {
            if (Camera.allCamerasCount == 0) return false;
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline) return false;

            SerializedObject pipelineSettings = null;
            SerializedProperty rendererList = null;
            SerializedProperty defaultRenderer = null;

            foreach (Camera camera in Object.FindObjectsOfType<Camera>())
            {
                if (!camera || !camera.isActiveAndEnabled || camera.cameraType != CameraType.Game
                    || !camera.gameObject.scene.IsValid()) continue;

                CameraCompositionFeature registered = CameraCompositionFeature.FindForCamera(camera);
                if (registered)
                {
                    if (registered.isActive && registered.EnableUIBlur) return true;
                    continue;
                }

                if (pipelineSettings == null)
                {
                    pipelineSettings = new SerializedObject(pipeline);
                    rendererList = pipelineSettings.FindProperty("m_RendererDataList");
                    defaultRenderer = pipelineSettings.FindProperty("m_DefaultRendererIndex");
                }
                if (rendererList == null || defaultRenderer == null) return false;

                int index = defaultRenderer.intValue;
                if (camera.TryGetComponent(out UniversalAdditionalCameraData data))
                {
                    SerializedProperty rendererIndex = new SerializedObject(data).FindProperty("m_RendererIndex");
                    if (rendererIndex != null && rendererIndex.intValue >= 0) index = rendererIndex.intValue;
                }
                if (index < 0 || index >= rendererList.arraySize) continue;
                if (rendererList.GetArrayElementAtIndex(index).objectReferenceValue is not UniversalRendererData renderer) continue;

                foreach (ScriptableRendererFeature feature in renderer.rendererFeatures)
                {
                    if (feature is CameraCompositionFeature composition && composition.isActive && composition.EnableUIBlur)
                        return true;
                }
            }
            return false;
        }

        internal static void Stop()
        {
            if (preview)
            {
                preview.EndEditorPreview();
                Object.DestroyImmediate(preview.gameObject);
            }
            preview = null;
        }

        static void OnPlayModeChanged(PlayModeStateChange state)
        {
            // 退出 Play 的中间阶段两个 isPlaying 标记可能不同步，只有 EnteredEditMode 才能重新接管。
            changingPlayMode = state != PlayModeStateChange.EnteredEditMode;
            Stop();
            nextUpdate = 0;
        }

        static void OnSceneClosing(Scene scene, bool removingScene) => Stop();

        static void OnSceneSaving(Scene scene, string path)
        {
            saving = true;
            Stop();
            // 保存失败时不一定触发 sceneSaved，返回编辑器循环后也必须解除暂停。
            EditorApplication.delayCall -= ResumeAfterSave;
            EditorApplication.delayCall += ResumeAfterSave;
        }

        static void OnSceneSaved(Scene scene) => ResumeAfterSave();

        static void ResumeAfterSave()
        {
            EditorApplication.delayCall -= ResumeAfterSave;
            saving = false;
            nextUpdate = 0;
        }

        static void OnPrefabStageOpened(PrefabStage stage) => Stop();
    }
}
