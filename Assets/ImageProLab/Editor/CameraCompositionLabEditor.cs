using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Nova.IMGPro.CompositionLab.Editor
{
    public static class CameraCompositionLabEditor
    {
        const string Folder = "Assets/ImageProLab/Generated";

        public static void CreateScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline)
            {
                Debug.LogError("此验证入口需要 URP。");
                return;
            }
            Directory.CreateDirectory(Folder);
            Directory.CreateDirectory("Assets/ImageProLab/Scenes");
            AssetDatabase.Refresh();
            int independentRenderer = EnsureRenderer(pipeline, false);
            int layerRenderer = EnsureRenderer(pipeline, true);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Camera a = CreateCamera("A - Independent", 0, independentRenderer, new Color(0.15f, 0.25f, 0.45f));
            a.tag = "MainCamera";
            Camera b = CreateCamera("B - Layer", 10, layerRenderer, Color.black);
            Camera c = CreateCamera("C - Layer", 20, layerRenderer, Color.black);
            Camera d = CreateCamera("D - Independent Reset", 30, independentRenderer, new Color(0.3f, 0.08f, 0.12f));
            Camera e = CreateCamera("E - Layer", 40, layerRenderer, Color.black);
            Camera overlay = CreateCamera("B - Native Overlay", 0, independentRenderer, Color.clear);
            overlay.GetUniversalAdditionalCameraData().renderType = CameraRenderType.Overlay;
            b.GetUniversalAdditionalCameraData().cameraStack.Add(overlay);

            Canvas bCanvas = CreateCanvas(b);
            AddPanel(bCanvas, "B - Half Alpha", new Vector2(0.05f, 0.15f), new Vector2(0.55f, 0.8f), new Color(0.9f, 0.3f, 0.1f, 0.5f), false);
            AddPanel(bCanvas, "B - Blur", new Vector2(0.15f, 0.25f), new Vector2(0.5f, 0.65f), new Color(1, 1, 1, 0.8f), true);
            Canvas cCanvas = CreateCanvas(c);
            AddPanel(cCanvas, "C - Half Alpha", new Vector2(0.4f, 0.2f), new Vector2(0.95f, 0.85f), new Color(0.2f, 0.8f, 0.4f, 0.5f), false);
            AddPanel(CreateCanvas(overlay), "B Overlay - Foreground", new Vector2(0.1f, 0.7f), new Vector2(0.45f, 0.9f), new Color(0.8f, 0.8f, 0.8f, 1), false);
            Canvas eCanvas = CreateCanvas(e);
            AddPanel(eCanvas, "E - Blur", new Vector2(0.25f, 0.05f), new Vector2(0.75f, 0.4f), new Color(1, 1, 1, 0.7f), true);
            Canvas screen = CreateOverlayCanvas("Screen Overlay - Background", 0);
            AddPanel(screen, "Screen Overlay - Red Upper Marker", new Vector2(0.58f, 0.7f), new Vector2(0.98f, 0.9f), Color.red, false);
            AddPanel(screen, "Screen Overlay - Blue Lower Marker", new Vector2(0.58f, 0.45f), new Vector2(0.98f, 0.65f), Color.blue, false);
            AddPanel(screen, "Screen Overlay - First Blur", new Vector2(0.62f, 0.5f), new Vector2(0.94f, 0.85f), new Color(1, 1, 1, 0.85f), true);
            Canvas popup = CreateOverlayCanvas("Screen Overlay - Foreground", 10);
            ImagePro clipped = AddPanel(popup, "Screen Overlay - Clipped Blur", new Vector2(0.72f, 0.6f), new Vector2(0.98f, 0.95f), new Color(1, 1, 1, 0.9f), true);
            RectTransform clip = new GameObject("Screen Overlay - RectMask", typeof(RectTransform), typeof(RectMask2D)).GetComponent<RectTransform>();
            clip.SetParent(popup.transform, false);
            clip.anchorMin = new Vector2(0.76f, 0.66f);
            clip.anchorMax = new Vector2(0.97f, 0.94f);
            clip.offsetMin = clip.offsetMax = Vector2.zero;
            clipped.transform.SetParent(clip, false);
            clipped.rectTransform.anchorMin = Vector2.zero;
            clipped.rectTransform.anchorMax = Vector2.one;
            clipped.rectTransform.offsetMin = new Vector2(-30, -30);
            clipped.rectTransform.offsetMax = new Vector2(30, 30);
            clip.GetComponent<RectMask2D>().softness = new Vector2Int(8, 8);
            ImagePro close = AddPanel(popup, "Screen Overlay - Close Popup", new Vector2(0.84f, 0.87f), new Vector2(0.95f, 0.92f), Color.green, false);
            Button button = close.gameObject.AddComponent<Button>();
            button.targetGraphic = close;
            UnityEditor.Events.UnityEventTools.AddBoolPersistentListener(button.onClick, popup.gameObject.SetActive, false);
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            // 初始结果应只剩 D+E；禁用 D 后观察 A+B+Overlay+C+E，再调整 Priority 和图层 Feature。
            Selection.activeGameObject = d.gameObject;
            EditorSceneManager.SaveScene(scene, "Assets/ImageProLab/Scenes/CameraCompositionValidation.unity");
            AssetDatabase.SaveAssets();
            Debug.Log("已创建相机链与混合 Canvas 验证场景。相机背景初始预期 D+E；禁用 D 后检查 A+B+Overlay+C+E。屏幕 Overlay 始终在最上层，红上蓝下用于方向检查，两层模糊应包含此前 UI，绿色按钮关闭前景弹窗。此入口不自动判定视觉验收通过。");
        }

        public static int EnsureRenderer(UniversalRenderPipelineAsset pipeline, bool composite)
        {
            string name = composite ? "CameraCompositionLayer" : "CameraCompositionIndependent";
            string path = Folder + "/" + name + ".asset";
            UniversalRendererData data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
            SerializedObject serializedPipeline = new(pipeline);
            SerializedProperty renderers = serializedPipeline.FindProperty("m_RendererDataList");
            if (!data)
            {
                data = Object.Instantiate((UniversalRendererData)renderers.GetArrayElementAtIndex(0).objectReferenceValue);
                data.name = name;
                data.rendererFeatures.Clear();
                AssetDatabase.CreateAsset(data, path);
            }
            CameraCompositionFeature configured = null;
            foreach (ScriptableRendererFeature item in data.rendererFeatures)
                if (item is CameraCompositionFeature feature) configured = feature;
            if (!configured)
            {
                CameraCompositionFeature feature = ScriptableObject.CreateInstance<CameraCompositionFeature>();
                feature.name = nameof(CameraCompositionFeature);
                AssetDatabase.AddObjectToAsset(feature, data);
                data.rendererFeatures.Add(feature);
                configured = feature;
            }
            configured.EnableUIBlur = composite;
            configured.ProvideBackground = true;
            EditorUtility.SetDirty(configured);
            data.SetDirty();
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
            for (int index = 0; index < renderers.arraySize; index++)
                if (renderers.GetArrayElementAtIndex(index).objectReferenceValue == data) return index;
            int rendererIndex = renderers.arraySize++;
            renderers.GetArrayElementAtIndex(rendererIndex).objectReferenceValue = data;
            serializedPipeline.ApplyModifiedPropertiesWithoutUndo();
            return rendererIndex;
        }

        public static int EnsureFaultRenderer(UniversalRenderPipelineAsset pipeline, bool duplicate)
        {
            string name = duplicate ? "CameraCompositionDuplicate" : "CameraCompositionMissing";
            string path = Folder + "/" + name + ".asset";
            UniversalRendererData data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
            SerializedObject serializedPipeline = new(pipeline);
            SerializedProperty renderers = serializedPipeline.FindProperty("m_RendererDataList");
            if (!data)
            {
                data = Object.Instantiate((UniversalRendererData)renderers.GetArrayElementAtIndex(0).objectReferenceValue);
                data.name = name;
                data.rendererFeatures.Clear();
                AssetDatabase.CreateAsset(data, path);
                if (duplicate)
                    for (int i = 0; i < 2; i++)
                    {
                        CameraCompositionFeature feature = ScriptableObject.CreateInstance<CameraCompositionFeature>();
                        feature.name = "Composition " + i;
                        // 两个实例均消费背景，只有首个实例向后续相机发布。
                        feature.EnableUIBlur = true;
                        feature.ProvideBackground = i == 0;
                        AssetDatabase.AddObjectToAsset(feature, data);
                        data.rendererFeatures.Add(feature);
                    }
                data.SetDirty();
                EditorUtility.SetDirty(data);
            }
            for (int index = 0; index < renderers.arraySize; index++)
                if (renderers.GetArrayElementAtIndex(index).objectReferenceValue == data) return index;
            int rendererIndex = renderers.arraySize++;
            renderers.GetArrayElementAtIndex(rendererIndex).objectReferenceValue = data;
            serializedPipeline.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
            return rendererIndex;
        }

        static Camera CreateCamera(string name, float priority, int renderer, Color background)
        {
            Camera camera = new GameObject(name, typeof(Camera), typeof(UniversalAdditionalCameraData)).GetComponent<Camera>();
            camera.depth = priority;
            camera.orthographic = true;
            camera.orthographicSize = 5;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 20;
            camera.allowHDR = true;
            camera.allowMSAA = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = background;
            camera.cullingMask = 1 << 5;
            UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
            data.SetRenderer(renderer);
            data.antialiasing = AntialiasingMode.None;
            data.renderPostProcessing = false;
            return camera;
        }

        static Canvas CreateCanvas(Camera camera)
        {
            Canvas canvas = new GameObject(camera.name + " Canvas", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster)).GetComponent<Canvas>();
            canvas.gameObject.layer = 5;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 1;
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2 | AdditionalCanvasShaderChannels.TexCoord3;
            return canvas;
        }

        static Canvas CreateOverlayCanvas(string name, int order)
        {
            Canvas canvas = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)).GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2 | AdditionalCanvasShaderChannels.TexCoord3;
            CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            return canvas;
        }

        static ImagePro AddPanel(Canvas canvas, string name, Vector2 minimum, Vector2 maximum, Color color, bool blur)
        {
            ImagePro image = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(ImagePro)).GetComponent<ImagePro>();
            // Overlay 图元故意放在相机剔除范围外，验证屏幕 UI 不依赖相机 Culling Mask。
            image.gameObject.layer = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? 0 : 5;
            image.transform.SetParent(canvas.transform, false);
            image.rectTransform.anchorMin = minimum;
            image.rectTransform.anchorMax = maximum;
            image.rectTransform.offsetMin = image.rectTransform.offsetMax = Vector2.zero;
            image.color = color;
            image.BlurEnabled = blur;
            image.ImageBlending = blur ? 0.1f : 1;
            return image;
        }
    }
}
