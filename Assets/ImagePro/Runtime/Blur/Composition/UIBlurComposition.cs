using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nova.IMGPro
{
    internal sealed class UIBlurComposition : UIBlurCompositionRenderer
    {
        static UIBlurComposition runtimeInstance;
        internal static bool AutoCreateSuppressed;

        readonly Dictionary<ImagePro, UIBlurPanelState> panels = new();
        readonly List<ImagePro> removed = new();
        RenderTexture sharedInput;
        RenderTexture blurBackground;
        CameraCompositionFeature compositionFeature;
        bool ownsRegistration;
        bool missingFeatureReported;

        internal static UIBlurComposition Active { get; private set; }
        internal bool IsComposing => isActiveAndEnabled && ownsRegistration;
        internal int PanelCount => panels.Count;
        internal RenderTexture Input => sharedInput;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetRuntime()
        {
            runtimeInstance = null;
            AutoCreateSuppressed = false;
            Active = null;
            ResetSceneProbe();
        }

        internal static UIBlurComposition EnsureRuntimeInstance()
        {
            if (!Application.isPlaying || AutoCreateSuppressed) return null;
            if (SceneProbe && SceneProbe.isActiveAndEnabled) return Active;
            if (runtimeInstance)
            {
                if (!runtimeInstance.enabled) runtimeInstance.enabled = true;
                return runtimeInstance;
            }

            GameObject host = new("BlurUI Composition") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(host);
            runtimeInstance = host.AddComponent<UIBlurComposition>();
            return runtimeInstance;
        }

        internal static void DestroyRuntimeInstance(bool immediate = false)
        {
            if (!runtimeInstance) return;
            UIBlurComposition instance = runtimeInstance;
            runtimeInstance = null;
            instance.enabled = false;
            if (immediate || !Application.isPlaying) Object.DestroyImmediate(instance.gameObject);
            else Object.Destroy(instance.gameObject);
        }

        static void OnApplicationQuitting() => DestroyRuntimeInstance(true);

        internal bool TryGetPanelState(ImagePro image, out UIBlurPanelState state) => panels.TryGetValue(image, out state);

        internal void ReleasePanel(ImagePro image)
        {
            if (!panels.TryGetValue(image, out UIBlurPanelState state)) return;
            state.Dispose();
            panels.Remove(image);
            if (panels.Count == 0) ReleaseSharedInput();
        }

        protected override void OnEnable()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying && !IsEditorPreview) return;
#else
            if (!Application.isPlaying) return;
#endif
            if (ownsRegistration) return;
            if (Active && Active != this || SceneProbe && SceneProbe != this && SceneProbe.isActiveAndEnabled)
            {
                enabled = false;
                return;
            }
            Active = this;
            ownsRegistration = true;
            Mode = ProbeMode.Replay;
            Application.quitting += OnApplicationQuitting;
            base.OnEnable();
        }

#if UNITY_EDITOR
        internal void BeginEditorPreview()
        {
            if (Application.isPlaying) return;
            IsEditorPreview = true;
            OnEnable();
        }

        internal void EndEditorPreview()
        {
            if (!IsEditorPreview) return;
            OnDisable();
            IsEditorPreview = false;
        }
#endif

        protected override void Update()
        {
            if (!ownsRegistration) return;
            base.Update();
            removed.Clear();
            foreach (ImagePro image in panels.Keys)
            {
                if (!image || !image.isActiveAndEnabled || !image.BlurEnabled || !image.canvas || !image.canvas.isActiveAndEnabled)
                {
                    removed.Add(image);
                    continue;
                }
                // 面板仍启用时也可能失去接管相机。按当前根重新判断，保留其他相机的模糊输出。
                Canvas root = image.canvas.rootCanvas;
                if (root.renderMode == RenderMode.ScreenSpaceOverlay)
                {
                    if (!OverlayResult) removed.Add(image);
                    continue;
                }
                Camera camera = root.worldCamera;
                CameraCompositionFeature feature = CameraCompositionFeature.FindForCamera(camera);
                if (root.renderMode != RenderMode.ScreenSpaceCamera || !camera || !camera.isActiveAndEnabled
                    || !feature || !feature.EnableUIBlur) removed.Add(image);
            }
            foreach (ImagePro image in removed)
            {
                panels[image].Dispose();
                panels.Remove(image);
            }
            if (panels.Count == 0) ReleaseSharedInput();
        }

        internal override void PrepareFrame()
        {
            if (!IsComposing) return;
            Camera camera = RenderingCamera;
            if (!camera) return;
            compositionFeature = CameraCompositionFeature.FindForCamera(camera);
            bool hasFeature = compositionFeature && compositionFeature.EnableUIBlur;
            bool supported = CameraLayerCompositionRuntime.Validate(camera, out string supportDiagnostic);
            if (!hasFeature || !supported)
            {
                RestoreCurrentBatch();
                Diagnostic = !hasFeature ? "当前相机 Renderer 未登记 CameraCompositionFeature，或未启用 EnableUIBlur。"
                    : supportDiagnostic ?? "UI 合成配置不受支持。";
                if (!missingFeatureReported) Debug.LogWarning(Diagnostic, this);
                missingFeatureReported = true;
                return;
            }
            missingFeatureReported = false;
            base.PrepareFrame();
        }

        protected override bool TryRecordBlur(ImagePro image, CommandBuffer buffer, RenderTexture composition, out Texture output)
        {
            CameraCompositionContext.EnsureTexture(ref sharedInput, composition.descriptor, "Blur UI Composition Shared Input");
            if (!panels.TryGetValue(image, out UIBlurPanelState panel))
            {
                panel = new UIBlurPanelState();
                panels.Add(image, panel);
            }
            // 没有上游发布结果时，composition 就是当前相机捕获的场景颜色，也是本地模糊源。
            RenderTexture input = composition;
            CameraLayerState layer = CameraLayerCompositionRuntime.GetState(RenderingCamera);
            if (!IsOverlayPhase && layer != null && layer.Composite && layer.Diagnostic == null && layer.Background)
            {
                // 模糊采样需要完整背景，但独立 UI 输出只保留当前图层的颜色与覆盖率。
                CameraCompositionContext.EnsureTexture(ref blurBackground, composition.descriptor, "BlurUI Camera Background");
                buffer.SetGlobalTexture("_CameraLayerBackground", layer.Background);
                buffer.SetGlobalVector("_CameraLayerViewport", new Vector4(layer.Viewport.x, layer.Viewport.y, layer.Viewport.width, layer.Viewport.height));
                buffer.Blit(composition, blurBackground, CameraLayerCompositionRuntime.Material, 2);
                input = blurBackground;
            }
            panel.Record(image, buffer, input, sharedInput, compositionFeature.Iterations, compositionFeature.Radius, FrameId);
            output = panel.Output;
            return true;
        }

        protected override void ReleasePanelResources()
        {
            foreach (UIBlurPanelState panel in panels.Values) panel.Dispose();
            panels.Clear();
            ReleaseSharedInput();
        }

        void ReleaseSharedInput()
        {
            CameraCompositionContext.ReleaseTexture(ref sharedInput);
            CameraCompositionContext.ReleaseTexture(ref blurBackground);
        }

        protected override void OnDisable()
        {
            Application.quitting -= OnApplicationQuitting;
            if (!ownsRegistration) return;
            base.OnDisable();
            ownsRegistration = false;
            if (Active == this) Active = null;
            if (runtimeInstance == this) runtimeInstance = null;
            compositionFeature = null;
        }
    }
}
