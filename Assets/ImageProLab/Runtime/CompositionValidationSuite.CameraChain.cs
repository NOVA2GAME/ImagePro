using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Nova.IMGPro.CompositionLab
{
    public sealed partial class CompositionValidationSuite
    {
        IEnumerator ValidateCameraChain()
        {
#if UNITY_EDITOR
            int independent = UnityEditor.SessionState.GetInt("BlurUICompositionLab.IndependentRenderer", -1);
            int layer = UnityEditor.SessionState.GetInt("BlurUICompositionLab.LayerRenderer", -1);
            int missing = UnityEditor.SessionState.GetInt("BlurUICompositionLab.MissingRenderer", -1);
            int duplicate = UnityEditor.SessionState.GetInt("BlurUICompositionLab.DuplicateRenderer", -1);
            AddLifecycleCheck("CameraChain/RenderersAvailable", independent >= 0 && layer >= 0 && missing >= 0 && duplicate >= 0);
            if (independent < 0 || layer < 0 || missing < 0 || duplicate < 0) yield break;
            Camera originalCamera = Camera.main;
            bool originalCameraEnabled = originalCamera.enabled;
            bool originalCanvasActive = Probe.SourceCanvas.gameObject.activeSelf;
            bool originalProbeEnabled = Probe.enabled;
            Probe.enabled = false;
            originalCamera.enabled = false;
            Probe.SourceCanvas.gameObject.SetActive(false);
            GameObject fixture = new("Camera chain regression");
            RenderTexture offscreenTarget = null;
            VolumeProfile postProfile = null;
            CameraCompositionFeature layerFeature = null;
            CameraCompositionFeature independentFeature = null;
            bool blurEnabled = true;
            bool layerPublishes = true;
            bool scenePublishes = true;
            UIBlurComposition domain = null;
            Scene additiveScene = default;
            CameraCompositionFeature duplicateFirst = null;
            CameraCompositionFeature duplicateSecond = null;
            System.Action<ScriptableRenderContext, Camera> observeOffscreen = null;
            UniversalRenderPipelineAsset pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            float originalRenderScale = pipeline.renderScale;
            UpscalingFilterSelection originalFilter = pipeline.upscalingFilter;
            int originalSamples = pipeline.msaaSampleCount;
            try
            {
                pipeline.renderScale = 1;
                pipeline.msaaSampleCount = 1;
                Camera plainCamera = new GameObject("Camera without additional data", typeof(Camera)).GetComponent<Camera>();
                plainCamera.transform.SetParent(fixture.transform, false);
                plainCamera.enabled = false;
                AddLifecycleCheck("Recovery/CameraQueryDoesNotAddComponents", !CameraCompositionFeature.FindForCamera(plainCamera)
                    && !CameraCompositionContext.GetBaseCamera(plainCamera)
                    && !plainCamera.TryGetComponent<UniversalAdditionalCameraData>(out _));
                Camera a = CreateChainCamera(fixture.transform, "A", 0, independent, Color.red);
                Camera b = CreateChainCamera(fixture.transform, "B", 10, layer, Color.black);
                Camera reset = CreateChainCamera(fixture.transform, "Reset", 20, independent, new Color(1, 1, 0));
                reset.enabled = false;
                Canvas bCanvas = CreateChainCanvas(fixture.transform, b, "B Canvas");
                ImagePro panel = CreateChainPanel(bCanvas, new Color(0, 1, 0, 0.5f));
                yield return CheckChainColor("CameraChain/PriorityBackground", new Color(0.5f, 0.5f, 0));
                domain = UIBlurComposition.Active;
                AddLifecycleCheck("CameraChain/AutoCreatedDomain", domain && domain.IsComposing);
                if (!domain) yield break;
                layerFeature = CameraCompositionFeature.FindForCamera(b);
                independentFeature = CameraCompositionFeature.FindForCamera(a);
                AddLifecycleCheck("CameraChain/FeatureRegistered", layerFeature && independentFeature);
                if (!layerFeature || !independentFeature) yield break;
                blurEnabled = layerFeature.EnableUIBlur;
                layerPublishes = layerFeature.ProvideBackground;
                scenePublishes = independentFeature.ProvideBackground;

                // 四种开关组合中，完全关闭必须保持原生 UI；仅消费时仍可使用上游发布结果。
                layerFeature.EnableUIBlur = false;
                layerFeature.ProvideBackground = false;
                yield return CheckChainColor("Modes/DisabledIsNative", new Color(0, 0.5f, 0));
                AddLifecycleCheck("Modes/DisabledDoesNotTakeCanvas", domain.SubmittedFrame != Time.frameCount
                    && !panel.canvasRenderer.cull);
                layerFeature.ProvideBackground = true;
                yield return CheckChainColor("Modes/ProviderOnlyIsNative", new Color(0, 0.5f, 0));
                AddLifecycleCheck("Modes/ProviderOnlyDoesNotReplayUI", domain.SubmittedFrame != Time.frameCount
                    && !panel.canvasRenderer.cull);
                layerFeature.EnableUIBlur = true;
                layerFeature.ProvideBackground = false;
                yield return CheckChainColor("Modes/ConsumerOnlyUsesProvider", new Color(0.5f, 0.5f, 0));
                AddLifecycleCheck("Modes/ConsumerOnlyReplaysUI", domain.SubmittedFrame == Time.frameCount
                    && panel.canvasRenderer.cull);
                // 场景只发布，UI 只消费。没有模糊面板时仍需合成，但无需分配面板输入。
                AddLifecycleCheck("Modes/NoPanelSkipsBlur", !domain.Input && domain.PanelCount == 0);
                a.backgroundColor = Color.blue;
                yield return CheckChainColor("CameraChain/CurrentFrameBackground", new Color(0, 0.5f, 0.5f), 1);
                UniversalAdditionalCameraData sceneData = a.GetUniversalAdditionalCameraData();
                sceneData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
                sceneData.renderPostProcessing = true;
                panel.BlurEnabled = true;
                panel.ImageBlending = 0;
                panel.color = Color.white;
                yield return CheckChainColor("AA/FXAAProviderFeedsConsumer", new Color(0, 0, 0.985f));
                AddLifecycleCheck("AA/FXAAProviderKeepsBlurCurrent", domain.TryGetPanelState(panel, out UIBlurPanelState aaState)
                    && aaState.RecordedFrame == Time.frameCount && aaState.Output);
                sceneData.antialiasing = AntialiasingMode.None;
                sceneData.renderPostProcessing = false;

                // 只切换上游发布，确保同一面板立即改采本机颜色，没有沿用上一帧的蓝色。
                independentFeature.ProvideBackground = false;
                b.backgroundColor = new Color(1, 1, 0);
                yield return CheckChainColor("CameraChain/BlurUsesCurrentCameraWithoutProvider", new Color(1, 1, 0), 1);
                AddLifecycleCheck("Modes/LocalBlurRecorded", domain.TryGetPanelState(panel, out UIBlurPanelState localState)
                    && localState.RecordedFrame == Time.frameCount && localState.Output && domain.Input);
                b.backgroundColor = Color.black;
                panel.BlurEnabled = false;
                panel.ImageBlending = 1;
                panel.color = new Color(0, 1, 0, 0.5f);
                independentFeature.ProvideBackground = scenePublishes;
                layerFeature.ProvideBackground = true;

                reset.enabled = true;
                yield return CheckChainColor("CameraChain/IndependentReset", new Color(1, 1, 0));
                b.depth = 30;
                yield return CheckChainColor("CameraChain/PriorityReordered", new Color(0.5f, 1, 0));
                reset.enabled = false;
                yield return CheckChainColor("CameraChain/DisabledPredecessor", new Color(0, 0.5f, 0.5f));
                AddLifecycleCheck("CameraChain/SharedRenderer", CameraCompositionFeature.FindForCamera(a)
                    == CameraCompositionFeature.FindForCamera(reset));

                Camera overlay = CreateChainCamera(fixture.transform, "Stack Overlay", 0, independent, Color.clear);
                overlay.GetUniversalAdditionalCameraData().renderType = CameraRenderType.Overlay;
                b.GetUniversalAdditionalCameraData().cameraStack.Add(overlay);
                Canvas stackCanvas = CreateChainCanvas(fixture.transform, overlay, "Stack Canvas");
                CreateChainPanel(stackCanvas, new Color(1, 1, 1, 0.5f));
                yield return CheckChainColor("CameraChain/NativeOverlayStack", new Color(0.5f, 0.75f, 0.75f));

                Canvas screen = CreateChainCanvas(fixture.transform, null, "Screen Canvas");
                ImagePro screenPanel = CreateChainPanel(screen, new Color(1, 0, 0, 0.5f));
                yield return CheckChainColor("CameraChain/NativeStackEnd", new Color(0.75f, 0.375f, 0.375f));
                AddLifecycleCheck("CameraChain/NativeStackEndKeepsScreenUI", domain.OverlaySubmittedFrame != Time.frameCount
                    && !screenPanel.canvasRenderer.cull);
                // 屏幕批次归末相机。切换到开启 UI 模糊的 Renderer 后，像素应一致且只提交一次。
                overlay.GetUniversalAdditionalCameraData().SetRenderer(layer);
                yield return CheckChainColor("CameraChain/MixedCanvas", new Color(0.75f, 0.375f, 0.375f));
                AddLifecycleCheck("CameraChain/OverlaySubmittedByStackEnd", domain.OverlaySubmittedFrame == Time.frameCount
                    && domain.RenderingCamera == overlay && string.IsNullOrEmpty(domain.OverlayDiagnostic));

                Camera offscreen = CreateChainCamera(fixture.transform, "Offscreen", 100, independent, Color.magenta);
                offscreenTarget = new RenderTexture(128, 128, 24, RenderTextureFormat.ARGBHalf);
                offscreenTarget.Create();
                offscreen.targetTexture = offscreenTarget;
                offscreen.GetUniversalAdditionalCameraData().SetRenderer(layer);
                offscreen.cullingMask = 1 << 5;
                offscreen.rect = new Rect(0.5f, 0, 0.5f, 1);
                Camera offscreenBackground = CreateChainCamera(fixture.transform, "Offscreen Background", 90, independent, Color.blue);
                offscreenBackground.targetTexture = offscreenTarget;
                Canvas offscreenCanvas = CreateChainCanvas(fixture.transform, offscreen, "Offscreen Canvas");
                CreateChainPanel(offscreenCanvas, new Color(0, 1, 0, 0.5f));
                yield return CheckChainColor("CameraChain/OffscreenDoesNotStealOverlay", new Color(0.75f, 0.375f, 0.375f));
                yield return null;
                yield return new WaitForEndOfFrame();
                Texture2D offscreenPixels = ReadTexture(offscreenTarget);
                Color offscreenInside = offscreenPixels.GetPixel(Mathf.RoundToInt(offscreenPixels.width * 0.75f), offscreenPixels.height / 2).linear;
                Color offscreenOutside = offscreenPixels.GetPixel(Mathf.RoundToInt(offscreenPixels.width * 0.25f), offscreenPixels.height / 2).linear;
                AddLifecycleCheck("Viewport/TargetTextureInside", Mathf.Abs(offscreenInside.g - 0.5f) < 0.02f
                    && Mathf.Abs(offscreenInside.b - 0.5f) < 0.02f, offscreenInside.ToString());
                AddLifecycleCheck("Viewport/TargetTextureOutside", offscreenOutside.b > 0.98f
                    && offscreenOutside.r < 0.02f && offscreenOutside.g < 0.02f, offscreenOutside.ToString());
                Save("Viewport-TargetTexture", offscreenPixels);
                Destroy(offscreenPixels);
                offscreen.enabled = false;
                offscreenBackground.enabled = false;

                // 相同开关影响共享 Renderer 的全部相机；画面必须及时回退，不能残留上一帧的抑制状态。
                layerFeature.EnableUIBlur = false;
                yield return CheckChainColor("CameraChain/BlurFeatureDisabled", new Color(0.75f, 0.375f, 0.25f));
                layerFeature.EnableUIBlur = true;
                yield return CheckChainColor("CameraChain/BlurFeatureReenabled", new Color(0.75f, 0.375f, 0.375f));

                stackCanvas.gameObject.SetActive(false);
                overlay.enabled = false;
                screen.gameObject.SetActive(false);
                // 禁用整个 Feature 属于错误配置，只在重新启用后检查画面。
                layerFeature.SetActive(false);
                yield return null;
                yield return new WaitForEndOfFrame();
                layerFeature.SetActive(true);
                yield return CheckChainColor("Recovery/FeatureReenabled", new Color(0, 0.5f, 0.5f));
                independentFeature.SetActive(false);
                yield return null;
                yield return new WaitForEndOfFrame();
                independentFeature.SetActive(true);
                yield return CheckChainColor("Recovery/PredecessorRestored", new Color(0, 0.5f, 0.5f));

                b.GetUniversalAdditionalCameraData().SetRenderer(independent);
                yield return CheckChainColor("Recovery/RendererChanged", new Color(0, 0.5f, 0));
                bCanvas.worldCamera = a;
                yield return CheckChainColor("Recovery/CanvasMovedToEarlierCamera", Color.black);
                bCanvas.worldCamera = b;
                yield return CheckChainColor("Recovery/CanvasCameraRestored", new Color(0, 0.5f, 0));
                b.GetUniversalAdditionalCameraData().SetRenderer(layer);
                yield return CheckChainColor("Recovery/RendererRestored", new Color(0, 0.5f, 0.5f));

                b.rect = new Rect(0, 0, 0.8f, 1);
                yield return CheckChainColor("Viewport/PartialComposite", new Color(0, 0.5f, 0.5f));
                yield return CheckChainColorAt("Viewport/PreservesOutside", Color.blue, new Vector2(0.9f, 0.5f));
                b.rect = new Rect(0, 0, 0.501f, 1);
                yield return CheckChainColorAt("Viewport/NonIntegerEdgeInside", new Color(0, 0.5f, 0.5f), new Vector2(0.25f, 0.5f));
                yield return CheckChainColorAt("Viewport/NonIntegerEdgeOutside", Color.blue, new Vector2(0.75f, 0.5f));
                b.rect = new Rect(0.5f, 0, 0.5f, 1);
                yield return CheckChainColorAt("Viewport/RightHalfInside", new Color(0, 0.5f, 0.5f), new Vector2(0.75f, 0.5f));
                yield return CheckChainColorAt("Viewport/RightHalfOutside", Color.blue, new Vector2(0.25f, 0.5f));
                b.rect = new Rect(0, 0, 0.5f, 1);
                yield return CheckChainColorAt("Viewport/LeftHalfInside", new Color(0, 0.5f, 0.5f), new Vector2(0.25f, 0.5f));
                yield return CheckChainColorAt("Viewport/LeftHalfOutside", Color.blue, new Vector2(0.75f, 0.5f));
                b.rect = new Rect(0.5f, 0.5f, 0.5f, 0.5f);
                yield return CheckChainColorAt("Viewport/UpperRightInside", new Color(0, 0.5f, 0.5f), new Vector2(0.75f, 0.75f));
                yield return CheckChainColorAt("Viewport/UpperRightOutside", Color.blue, new Vector2(0.25f, 0.75f));
                yield return CheckChainColorAt("Viewport/UpperRightVerticalOutside", Color.blue, new Vector2(0.75f, 0.25f));
                b.rect = new Rect(0, 0, 0.5f, 0.5f);
                yield return CheckChainColorAt("Viewport/LowerLeftInside", new Color(0, 0.5f, 0.5f), new Vector2(0.25f, 0.25f));
                yield return CheckChainColorAt("Viewport/LowerLeftOutside", Color.blue, new Vector2(0.75f, 0.25f));
                yield return CheckChainColorAt("Viewport/LowerLeftVerticalOutside", Color.blue, new Vector2(0.25f, 0.75f));
                b.rect = new Rect(0, 0.5f, 0.5f, 0.5f);
                yield return CheckChainColorAt("Viewport/UpperLeftInside", new Color(0, 0.5f, 0.5f), new Vector2(0.25f, 0.75f));
                b.rect = new Rect(0.5f, 0, 0.5f, 0.5f);
                yield return CheckChainColorAt("Viewport/LowerRightInside", new Color(0, 0.5f, 0.5f), new Vector2(0.75f, 0.25f));
                b.rect = new Rect(0, 0, 1, 1);
                yield return CheckChainColor("Recovery/ViewportRestored", new Color(0, 0.5f, 0.5f));

                // 首台只有半屏，无法发布完整背景。左右分屏各自绘制。
                Canvas aCanvas = CreateChainCanvas(fixture.transform, a, "A Canvas");
                ImagePro upper = CreateChainPanel(aCanvas, new Color32(128, 0, 0, 255));
                upper.rectTransform.anchorMin = new Vector2(0, 0.5f);
                upper.rectTransform.anchorMax = Vector2.one;
                a.rect = new Rect(0, 0, 0.5f, 1);
                b.rect = new Rect(0.5f, 0, 0.5f, 1);
                b.depth = 10;
                yield return CheckChainColorAt("Viewport/AdjacentLeft", Color.blue, new Vector2(0.25f, 0.25f));
                yield return CheckChainColorAt("Viewport/AdjacentRight", new Color(0, 0.5f, 0), new Vector2(0.75f, 0.25f));
                yield return CompareNativeViewport(independentFeature, layerFeature);

                // 接管绘制后由 EventSystem 按各 Canvas 的世界相机和视口过滤交互。
                int clicks = 0;
                Button button = upper.gameObject.AddComponent<Button>();
                button.targetGraphic = upper;
                button.onClick.AddListener(() => clicks++);
                yield return null;
                EventSystem events = EventSystem.current;
                List<RaycastResult> hits = new();
                PointerEventData pointer = new(events) { position = new Vector2(Screen.width * 0.25f, Screen.height * 0.75f) };
                events.RaycastAll(pointer, hits);
                bool leftOwnsClick = hits.Count > 0 && hits[0].gameObject == upper.gameObject;
                if (leftOwnsClick) ExecuteEvents.Execute(upper.gameObject, pointer, ExecuteEvents.pointerClickHandler);
                pointer.position = new Vector2(Screen.width * 0.75f, Screen.height * 0.75f);
                hits.Clear();
                events.RaycastAll(pointer, hits);
                AddLifecycleCheck("Viewport/RaycastAndClickOwnership", leftOwnsClick && clicks == 1
                    && hits.Count > 0 && hits[0].gameObject == panel.gameObject && !hits.Exists(hit => hit.gameObject == upper.gameObject));

                // 无完整背景时，第三台全屏相机从自己的黄色清屏开始。
                reset.enabled = true;
                reset.GetUniversalAdditionalCameraData().SetRenderer(layer);
                Canvas resetCanvas = CreateChainCanvas(fixture.transform, reset, "Third Base Canvas");
                CreateChainPanel(resetCanvas, new Color(0, 0, 1, 0.25f));
                b.rect = new Rect(0.25f, 0, 0.75f, 1);
                yield return CheckChainColor("Viewport/PartialStartUsesLocalClear", new Color(0.75f, 0.75f, 0.25f));
                // 全屏 A 发布红上蓝下，局部 B 消费并更新右侧，第三台读取累计画面。
                a.rect = new Rect(0, 0, 1, 1);
                float red = Mathf.GammaToLinearSpace(128 / 255f);
                yield return CheckChainColorAt("Viewport/ThreeBaseUntouchedUpper", new Color(red * 0.75f, 0, 0.25f), new Vector2(0.2f, 0.75f));
                yield return CheckChainColorAt("Viewport/ThreeBaseOverlapUpper", new Color(red * 0.375f, 0.375f, 0.25f), new Vector2(0.4f, 0.75f));
                yield return CheckChainColorAt("Viewport/ThreeBaseOverlapLower", new Color(0, 0.375f, 0.625f), new Vector2(0.4f, 0.25f));
                yield return CheckChainColorAt("Viewport/ThreeBaseRight", new Color(0, 0.375f, 0.625f), new Vector2(0.75f, 0.25f));

                reset.enabled = false;
                reset.GetUniversalAdditionalCameraData().SetRenderer(independent);
                resetCanvas.gameObject.SetActive(false);
                aCanvas.gameObject.SetActive(false);
                b.rect = new Rect(0.5f, 0, 0.5f, 1);
                b.backgroundColor = Color.black;
                overlay.enabled = true;
                stackCanvas.gameObject.SetActive(true);
                screen.gameObject.SetActive(true);
                yield return CheckChainColorAt("Viewport/PartialStackOverlayCanvasInside", new Color(0.75f, 0.375f, 0.375f), new Vector2(0.75f, 0.5f));
                yield return CheckChainColorAt("Viewport/PartialStackOverlayCanvasOutside", new Color(0.5f, 0, 0.5f), new Vector2(0.25f, 0.5f));
                AddLifecycleCheck("Viewport/PartialStackOverlayCanvasNative", domain.OverlaySubmittedFrame != Time.frameCount
                    && !screenPanel.canvasRenderer.cull);
                screen.gameObject.SetActive(false);
                stackCanvas.gameObject.SetActive(false);
                overlay.enabled = false;
                UniversalAdditionalCameraData predecessorData = a.GetUniversalAdditionalCameraData();
                predecessorData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
                predecessorData.renderPostProcessing = true;
                yield return CheckChainColorAt("Viewport/AASceneProviderKeepsCameraCanvasReplayed", new Color(0, 0.5f, 0.5f), new Vector2(0.75f, 0.5f), 1);
                AddLifecycleCheck("Viewport/AAProviderKeepsReplay", domain.SubmittedFrame == Time.frameCount && panel.canvasRenderer.cull);
                predecessorData.antialiasing = AntialiasingMode.None;
                predecessorData.renderPostProcessing = false;
                yield return CheckChainColorAt("Viewport/ProviderAAOff", new Color(0, 0.5f, 0.5f), new Vector2(0.75f, 0.5f), 1);
                b.depth = 30;
                b.rect = new Rect(0, 0, 1, 1);

                // ===== 静态 Render Scale =====
                Volume volume = new GameObject("Chain post volume", typeof(Volume)).GetComponent<Volume>();
                volume.transform.SetParent(fixture.transform, false);
                volume.gameObject.layer = 8;
                volume.isGlobal = true;
                postProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                postProfile.Add<ColorAdjustments>().postExposure.Override(1);
                volume.sharedProfile = postProfile;
                b.GetUniversalAdditionalCameraData().volumeLayerMask = 1 << 8;
                RenderTexture offscreenResult = null;
                observeOffscreen = (_, camera) =>
                {
                    if (camera == offscreen && domain.RenderingCamera == offscreen) offscreenResult = domain.Result;
                };
                RenderPipelineManager.endCameraRendering += observeOffscreen;
                offscreen.rect = new Rect(0, 0, 1, 1);
                pipeline.renderScale = 0.75f;
                offscreen.enabled = offscreenBackground.enabled = true;
                yield return null;
                yield return new WaitForEndOfFrame();
                Texture2D firstOffscreen = ReadTexture(offscreenTarget);
                Color firstOffscreenCenter = firstOffscreen.GetPixel(firstOffscreen.width / 2, firstOffscreen.height / 2).linear;
                AddLifecycleCheck("RenderScale/OffscreenReenabledFirstFrame", Mathf.Abs(firstOffscreenCenter.g - 0.5f) < 0.02f
                    && Mathf.Abs(firstOffscreenCenter.b - 0.5f) < 0.02f, firstOffscreenCenter.ToString());
                Destroy(firstOffscreen);
                foreach (float scale in new[] { 0.75f, 1.25f, 1f })
                {
                    pipeline.renderScale = scale;
                    string label = $"RenderScale/{scale:0.00}";
                    overlay.enabled = true;
                    stackCanvas.gameObject.SetActive(true);
                    screen.gameObject.SetActive(true);
                    a.backgroundColor = Color.blue;
                    yield return CheckChainColor(label + "/StackAndOverlayCanvas", new Color(0.75f, 0.375f, 0.375f));
                    RenderTexture firstResult = domain.Result;
                    RenderTexture firstOverlay = domain.OverlayResult;
                    int expectedWidth = (int)(Screen.width * scale);
                    int expectedHeight = (int)(Screen.height * scale);
                    AddLifecycleCheck(label + "/ScaledStackAndOverlayTargets",
                        firstResult && firstOverlay && firstResult.width == expectedWidth && firstResult.height == expectedHeight
                        && firstOverlay.width == expectedWidth && firstOverlay.height == expectedHeight
                        && domain.OverlaySubmittedFrame == Time.frameCount,
                        $"Expected={expectedWidth}x{expectedHeight}; Camera={firstResult?.width}x{firstResult?.height}; Overlay={firstOverlay?.width}x{firstOverlay?.height}");
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    AddLifecycleCheck(label + "/SameSizeReusesTargets", firstResult && firstOverlay
                        && firstResult == domain.Result && firstOverlay == domain.OverlayResult);
                    screen.gameObject.SetActive(false);
                    stackCanvas.gameObject.SetActive(false);
                    overlay.enabled = false;

                    panel.color = Color.white;
                    panel.BlurEnabled = true;
                    panel.ImageBlending = 0;
                    a.backgroundColor = Color.red;
                    yield return CheckChainColor(label + "/BlurSamplesCurrentFrame", Color.red, 1);
                    AddLifecycleCheck(label + "/BlurUsesScaledTarget", domain.TryGetPanelState(panel, out UIBlurPanelState scaledBlur)
                        && scaledBlur.RecordedFrame == Time.frameCount && scaledBlur.Output
                        && scaledBlur.Output.width == expectedWidth && scaledBlur.Output.height == expectedHeight);
                    a.backgroundColor = Color.blue;
                    panel.color = new Color(0, 1, 0, 0.5f);
                    panel.BlurEnabled = false;
                    panel.ImageBlending = 1;
                    b.GetUniversalAdditionalCameraData().renderPostProcessing = true;
                    yield return CheckChainColor(label + "/PostProcessCoverage", new Color(0, 1, 0.5f));
                    b.GetUniversalAdditionalCameraData().renderPostProcessing = false;

                    Texture2D scaledTarget = ReadTexture(offscreenTarget);
                    Color center = scaledTarget.GetPixel(scaledTarget.width / 2, scaledTarget.height / 2).linear;
                    Color edge = scaledTarget.GetPixel(2, scaledTarget.height / 2).linear;
                    AddLifecycleCheck(label + "/TargetTextureFinalSizeAndColors", scaledTarget.width == 128 && scaledTarget.height == 128
                        && Mathf.Abs(center.g - 0.5f) < 0.02f && Mathf.Abs(center.b - 0.5f) < 0.02f
                        && edge.b > 0.98f && edge.g < 0.02f, $"Center={center}; edge={edge}");
                    AddLifecycleCheck(label + "/TargetTextureUsesScaledBuffer", offscreenResult
                        && offscreenResult.width == (int)(offscreenTarget.width * scale)
                        && offscreenResult.height == (int)(offscreenTarget.height * scale),
                        $"Camera buffer={offscreenResult?.width}x{offscreenResult?.height}");
                    Save(label.Replace('/', '-') + "-TargetTexture", scaledTarget);
                    Destroy(scaledTarget);
                    independentFeature.ProvideBackground = false;
                    yield return CompareScaledCameraEdge(label, independentFeature, layerFeature);
                    independentFeature.ProvideBackground = scenePublishes;
                }
                offscreen.enabled = offscreenBackground.enabled = false;
                RenderPipelineManager.endCameraRendering -= observeOffscreen;
                observeOffscreen = null;

                // ===== 最终后处理与屏幕 UI 的先后顺序 =====
                // 曝光只作用于绿色 Camera UI，合成蓝色背景后再叠半透明红色。
                // 同时检查最终屏幕与接管状态，防止原生回退使像素断言误通过。
                pipeline.renderScale = 0.5f;
                screen.gameObject.SetActive(true);
                b.GetUniversalAdditionalCameraData().renderPostProcessing = true;
                foreach (var filter in new[] { UpscalingFilterSelection.Auto, UpscalingFilterSelection.Point, UpscalingFilterSelection.FSR })
                {
                    if (filter == UpscalingFilterSelection.FSR && !FSRUtils.IsSupported())
                    {
                        report.SkippedChecks.Add("RenderScale/FinalPost/FSR 当前设备不支持 FSR。");
                        continue;
                    }
                    pipeline.upscalingFilter = filter;
                    string label = $"RenderScale/FinalPost/{filter}";
                    yield return CheckChainColor(label + "/OverlayOnScreen", new Color(0.5f, 0.5f, 0.25f));
                    // 右侧采样点在两个面板外，可识别上采样错误地只读取左半幅画面的情况。
                    yield return CheckChainColorAt(label + "/OutsidePanels", Color.blue, new Vector2(0.95f, 0.5f), 1);
                    AddLifecycleCheck(label + "/OverlaySubmitted", domain.OverlaySubmittedFrame == Time.frameCount
                        && domain.OverlayResult && domain.OverlayResult.width == (int)(Screen.width * 0.5f)
                        && domain.OverlayResult.height == (int)(Screen.height * 0.5f) && string.IsNullOrEmpty(domain.OverlayDiagnostic));
                }
                pipeline.upscalingFilter = originalFilter;
                b.GetUniversalAdditionalCameraData().renderPostProcessing = false;
                pipeline.renderScale = 1;

                // ===== 末相机关闭接管时释放屏幕批次，重新开启后按需重建 =====
                screenPanel.BlurEnabled = true;
                yield return CheckChainColor("Recovery/OverlayBeforeDisable", new Color(0.5f, 0.25f, 0.25f));
                RenderTexture oldOverlay = domain.OverlayResult;
                RenderTexture oldInput = domain.Input;
                AddLifecycleCheck("Recovery/OverlayAllocated", oldOverlay && oldInput && domain.PanelCount == 1);
                layerFeature.EnableUIBlur = false;
                yield return CheckChainColor("Recovery/OverlayNativeAfterDisable", new Color(0.5f, 0.25f, 0));
                AddLifecycleCheck("Recovery/OverlayReleased", !oldOverlay && !oldInput && !domain.OverlayResult
                    && !domain.Input && domain.PanelCount == 0 && !screenPanel.canvasRenderer.cull);
                layerFeature.EnableUIBlur = true;
                yield return CheckChainColor("Recovery/OverlayReenabled", new Color(0.5f, 0.25f, 0.25f));
                AddLifecycleCheck("Recovery/OverlayRebuilt", domain.OverlayResult && domain.Input
                    && domain.OverlaySubmittedFrame == Time.frameCount && domain.PanelCount == 1);
                screenPanel.BlurEnabled = false;

                // 先让仅发布的 Base 原生绘制屏幕 UI，再切为启用接管的 Stack 末相机。
                reset.depth = 40;
                reset.enabled = true;
                yield return CheckChainColor("Recovery/OverlayOwnerBase", new Color(1, 0.5f, 0));
                AddLifecycleCheck("Recovery/ProviderLeavesOverlayNative", !screenPanel.canvasRenderer.cull
                    && domain.OverlaySubmittedFrame != Time.frameCount);
                reset.GetUniversalAdditionalCameraData().SetRenderer(layer);
                reset.GetUniversalAdditionalCameraData().renderType = CameraRenderType.Overlay;
                b.GetUniversalAdditionalCameraData().cameraStack.Add(reset);
                yield return CheckChainColor("Recovery/OverlayOwnerStackStable", new Color(0.5f, 0.25f, 0.25f));
                AddLifecycleCheck("Recovery/OverlayOwnerTransferred", domain.RenderingCamera == reset
                    && domain.OverlaySubmittedFrame == Time.frameCount && string.IsNullOrEmpty(domain.OverlayDiagnostic));
                b.GetUniversalAdditionalCameraData().cameraStack.Remove(reset);
                reset.enabled = false;
                reset.GetUniversalAdditionalCameraData().renderType = CameraRenderType.Base;
                reset.GetUniversalAdditionalCameraData().SetRenderer(independent);
                reset.depth = 20;
                screen.gameObject.SetActive(false);

                pipeline.renderScale = 0.75f;
                b.rect = new Rect(0.5f, 0, 0.5f, 1);
                yield return CheckChainColorAt("RenderScale/PartialViewportFallsBack", new Color(0, 0.5f, 0), new Vector2(0.75f, 0.5f), 1);
                pipeline.renderScale = 1;
                yield return CheckChainColorAt("RenderScale/PartialViewportRecoversAtOne", new Color(0, 0.5f, 0.5f), new Vector2(0.75f, 0.5f), 1);
                b.rect = new Rect(0, 0, 1, 1);

                yield return ValidateCameraMsaa(a, b, overlay, panel, stackCanvas, screen, domain,
                    independentFeature, layerFeature, pipeline, offscreenTarget, postProfile);

                b.targetTexture = offscreenTarget;
                yield return CheckChainColor("Recovery/TargetTextureSeparatesChain", Color.blue);
                b.targetTexture = null;
                yield return CheckChainColor("Recovery/ScreenTargetRestored", new Color(0, 0.5f, 0.5f));
                b.cullingMask = 0;
                yield return CheckChainColor("Recovery/CullingMaskChanged", Color.blue);
                b.cullingMask = 1 << 5;
                yield return CheckChainColor("Recovery/CullingMaskRestored", new Color(0, 0.5f, 0.5f));

                Destroy(bCanvas.gameObject);
                yield return CheckChainColor("Recovery/CanvasDestroyed", Color.blue);
                bCanvas = CreateChainCanvas(fixture.transform, b, "Recreated B Canvas");
                panel = CreateChainPanel(bCanvas, new Color(0, 1, 0, 0.5f));
                yield return CheckChainColor("Recovery/CanvasRecreated", new Color(0, 0.5f, 0.5f));
                Destroy(b.gameObject);
                bCanvas.gameObject.SetActive(false);
                yield return CheckChainColor("Recovery/CameraDestroyed", Color.blue);
                b = CreateChainCamera(fixture.transform, "Recreated B", 30, layer, Color.black);
                bCanvas.worldCamera = b;
                bCanvas.gameObject.SetActive(true);
                yield return CheckChainColor("Recovery/CameraRecreated", new Color(0, 0.5f, 0.5f));

                // 故障组的画面不受支持，只检查后继相机收到的背景。
                // A 改色后立即取样，排除沿用上一帧、错误发布 B 和后继自行清红三种情况。
                overlay.enabled = true;
                stackCanvas.gameObject.SetActive(true);
                overlay.GetUniversalAdditionalCameraData().SetRenderer(missing);
                b.GetUniversalAdditionalCameraData().cameraStack.Add(overlay);
                Camera successor = CreateChainCamera(fixture.transform, "Missing Stack Successor", 40, layer, Color.red);
                a.backgroundColor = Color.magenta;
                yield return CheckChainColor("Recovery/MissingFinalOverlayKeepsPublishedBackground", Color.magenta, 1);
                Camera lastOverlay = CreateChainCamera(fixture.transform, "Final Valid Overlay", 0, independent, Color.clear);
                lastOverlay.GetUniversalAdditionalCameraData().renderType = CameraRenderType.Overlay;
                b.GetUniversalAdditionalCameraData().cameraStack.Add(lastOverlay);
                a.backgroundColor = Color.blue;
                yield return CheckChainColor("Recovery/MissingMiddleOverlayKeepsPublishedBackground", Color.blue, 1);
                successor.enabled = false;
                overlay.GetUniversalAdditionalCameraData().SetRenderer(independent);
                yield return CheckChainColor("Recovery/MissingOverlayRestored", new Color(0.5f, 0.75f, 0.75f));
                b.GetUniversalAdditionalCameraData().cameraStack.Clear();
                overlay.enabled = lastOverlay.enabled = false;
                stackCanvas.gameObject.SetActive(false);

                b.GetUniversalAdditionalCameraData().SetRenderer(duplicate);
                // 重复配置只检查调度不会重复提交，不对异常配置下的画面作保证。
                yield return null;
                yield return new WaitForEndOfFrame();
                var duplicateData = UnityEditor.AssetDatabase.LoadAssetAtPath<UniversalRendererData>("Assets/ImageProLab/Generated/CameraCompositionDuplicate.asset");
                duplicateFirst = (CameraCompositionFeature)duplicateData.rendererFeatures[0];
                duplicateSecond = (CameraCompositionFeature)duplicateData.rendererFeatures[1];
                int firstCalls = 0;
                int secondCalls = 0;
                duplicateFirst.OverrideCameraInput = (ScriptableRenderContext context, ref RenderingData data) => firstCalls++;
                duplicateSecond.OverrideCameraInput = (ScriptableRenderContext context, ref RenderingData data) => secondCalls++;
                yield return null;
                yield return new WaitForEndOfFrame();
                AddLifecycleCheck("Recovery/DuplicateSingleSubmission", firstCalls == 1 && secondCalls == 0,
                    $"First={firstCalls}; Second={secondCalls}");
                duplicateFirst.SetActive(false);
                // 等切换稳定后，单独统计一个完整帧内的提交次数。
                yield return CheckChainColor("Recovery/DuplicateSecondTakesOver", new Color(0, 0.5f, 0.5f));
                firstCalls = secondCalls = 0;
                yield return null;
                yield return new WaitForEndOfFrame();
                AddLifecycleCheck("Recovery/DuplicateOwnerChanged", CameraCompositionFeature.FindForCamera(b) == duplicateSecond
                    && firstCalls == 0 && secondCalls == 1, $"First={firstCalls}; Second={secondCalls}");
                duplicateFirst.OverrideCameraInput = duplicateSecond.OverrideCameraInput = null;
                b.GetUniversalAdditionalCameraData().SetRenderer(layer);
                duplicateFirst.SetActive(true);
                panel.color = Color.white;
                panel.BlurEnabled = true;
                panel.ImageBlending = 0;
                yield return CheckChainColor("CameraChain/BlurSamplesPreviousBase", Color.blue);
                bool recorded = domain.TryGetPanelState(panel, out UIBlurPanelState state)
                    && state.RecordedFrame == Time.frameCount && state.Output;
                AddLifecycleCheck("CameraChain/BlurRecordedCurrentFrame", recorded);
                if (recorded)
                {
                    Texture2D output = ReadTexture(state.Output);
                    // ReadTexture 返回显示编码，和屏幕检查一样转换回线性空间再比较。
                    Color sample = output.GetPixel(output.width / 2, output.height / 2).linear;
                    AddLifecycleCheck("CameraChain/BlurOutputHasPreviousBase", sample.b > 0.985f && sample.r < 0.015f && sample.g < 0.015f, sample.ToString());
                    Destroy(output);
                }
                aCanvas.gameObject.SetActive(true);
                b.rect = new Rect(0.5f, 0, 0.5f, 1);
                yield return CheckChainColorAt("Viewport/BlurAboveBackgroundEdge", new Color(red, 0, 0), new Vector2(0.75f, 0.65f));
                yield return CheckChainColorAt("Viewport/BlurBelowBackgroundEdge", Color.blue, new Vector2(0.75f, 0.35f));
                AddLifecycleCheck("Viewport/BlurRecorded", domain.TryGetPanelState(panel, out UIBlurPanelState partialBlur)
                    && partialBlur.RecordedFrame == Time.frameCount && partialBlur.Output);
                aCanvas.gameObject.SetActive(false);
                // 使用实际曝光效果，不能只打开没有任何活动 Volume 的后处理开关。
                panel.BlurEnabled = false;
                panel.ImageBlending = 1;
                panel.color = new Color(0, 1, 0, 0.5f);
                volume.enabled = true;
                b.GetUniversalAdditionalCameraData().volumeLayerMask = 1 << 8;
                b.GetUniversalAdditionalCameraData().renderPostProcessing = true;
                yield return CheckChainColorAt("Viewport/PostProcessInside", new Color(0, 1, 0.5f), new Vector2(0.75f, 0.5f));
                yield return CheckChainColorAt("Viewport/PostProcessOutside", Color.blue, new Vector2(0.25f, 0.5f));
                b.rect = new Rect(0, 0, 1, 1);
                yield return CheckChainColor("CameraChain/PostProcessCoverage", new Color(0, 1, 0.5f));
                b.GetUniversalAdditionalCameraData().renderPostProcessing = false;
                volume.enabled = false;

                panel.BlurEnabled = false;
                panel.ImageBlending = 1;
                panel.color = new Color(0, 1, 0, 0.5f);
                screen.gameObject.SetActive(true);
                b.enabled = false;
                bCanvas.gameObject.SetActive(false);
                yield return CheckChainColor("CameraChain/LastBaseDisabled", new Color(0.5f, 0, 0.5f));
                a.backgroundColor = Color.green;
                yield return CheckChainColor("CameraChain/NoStalePreviousFrame", new Color(0.5f, 0.5f, 0), 1);

                // 新增半透明图元的出生帧检查能检测原生与重放重复绘制，不能先预热几帧再截图。
                screenPanel.color = Color.clear;
                yield return CheckChainColor("CameraChain/BeforeDynamicGraphic", Color.green);
                CreateChainPanel(screen, new Color(0, 0, 1, 0.5f));
                yield return CheckChainColor("CameraChain/NewGraphicFirstFrame", new Color(0, 0.5f, 0.5f), 1);

                screen.gameObject.SetActive(false);
                for (int cycle = 0; cycle < 2; cycle++)
                {
                    yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                        "Assets/ImageProLab/Generated/CompositionAdditive.unity", new LoadSceneParameters(LoadSceneMode.Additive));
                    additiveScene = SceneManager.GetSceneByName("CompositionAdditive");
                    AddLifecycleCheck($"Recovery/Additive{cycle}/SceneLoaded", additiveScene.IsValid() && additiveScene.isLoaded);
                    Camera additiveCamera = CreateChainCamera(null, "Additive Base", 200, layer, Color.black);
                    SceneManager.MoveGameObjectToScene(additiveCamera.gameObject, additiveScene);
                    Canvas additiveCanvas = CreateChainCanvas(additiveCamera.transform, additiveCamera, "Additive Canvas");
                    ImagePro additivePanel = CreateChainPanel(additiveCanvas, new Color(1, 0, 0, 0.5f));
                    yield return CheckChainColor($"Recovery/Additive{cycle}/CameraAndCanvasLoaded", new Color(0.5f, 0.5f, 0));
                    additivePanel.BlurEnabled = true;
                    additivePanel.ImageBlending = 0;
                    additivePanel.color = Color.white;
                    yield return CheckChainColor($"Recovery/Additive{cycle}/BlurSamplesExistingScene", Color.green);
                    RenderTexture additiveOutput = domain.TryGetPanelState(additivePanel, out UIBlurPanelState additiveState) ? additiveState.Output : null;
                    AddLifecycleCheck($"Recovery/Additive{cycle}/OutputAllocated", additiveOutput);
                    yield return SceneManager.UnloadSceneAsync(additiveScene);
                    yield return CheckChainColor($"Recovery/Additive{cycle}/SceneUnloaded", Color.green);
                    AddLifecycleCheck($"Recovery/Additive{cycle}/ObjectsAndOutputReleased", !additiveCamera && !additiveCanvas && !additiveOutput);
                }
            }
            finally
            {
                if (observeOffscreen != null) RenderPipelineManager.endCameraRendering -= observeOffscreen;
                pipeline.renderScale = originalRenderScale;
                pipeline.upscalingFilter = originalFilter;
                pipeline.msaaSampleCount = originalSamples;
                if (layerFeature)
                {
                    layerFeature.SetActive(true);
                    layerFeature.EnableUIBlur = blurEnabled;
                    layerFeature.ProvideBackground = layerPublishes;
                }
                if (independentFeature)
                {
                    independentFeature.SetActive(true);
                    independentFeature.ProvideBackground = scenePublishes;
                }
                if (duplicateFirst) { duplicateFirst.SetActive(true); duplicateFirst.OverrideCameraInput = null; }
                if (duplicateSecond) { duplicateSecond.SetActive(true); duplicateSecond.OverrideCameraInput = null; }
                if (additiveScene.IsValid() && additiveScene.isLoaded) SceneManager.UnloadSceneAsync(additiveScene);
                UIBlurComposition.DestroyRuntimeInstance(true);
                fixture.SetActive(false);
                Destroy(fixture);
                if (offscreenTarget) { offscreenTarget.Release(); Destroy(offscreenTarget); }
                if (postProfile)
                {
                    foreach (VolumeComponent component in postProfile.components) Destroy(component);
                    Destroy(postProfile);
                }
                originalCamera.enabled = originalCameraEnabled;
                Probe.SourceCanvas.gameObject.SetActive(originalCanvasActive);
                Probe.enabled = originalProbeEnabled;
            }
            yield return null;
#else
            AddLifecycleCheck("CameraChain/EditorRendererSetupRequired", false, "此入口需要编辑器准备背景、UI 和故障测试 Renderer。");
            yield break;
#endif
        }

        IEnumerator CheckChainColor(string name, Color expected, int frames = 3)
        {
            for (int i = 0; i < frames; i++) yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D screen = ScreenCapture.CaptureScreenshotAsTexture();
            Color actual = screen.GetPixel(screen.width / 2, screen.height / 2).linear;
            bool passed = Mathf.Abs(actual.r - expected.r) < 0.015f && Mathf.Abs(actual.g - expected.g) < 0.015f
                && Mathf.Abs(actual.b - expected.b) < 0.015f;
            AddLifecycleCheck(name, passed, $"Linear expected={expected}; actual={actual}");
            Save(name.Replace('/', '-'), screen);
            Destroy(screen);
        }

        IEnumerator CheckChainColorAt(string name, Color expected, Vector2 viewport, int frames = 3)
        {
            for (int i = 0; i < frames; i++) yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D screen = ScreenCapture.CaptureScreenshotAsTexture();
            int x = Mathf.Clamp(Mathf.RoundToInt(viewport.x * (screen.width - 1)), 0, screen.width - 1);
            int y = Mathf.Clamp(Mathf.RoundToInt(viewport.y * (screen.height - 1)), 0, screen.height - 1);
            Color actual = screen.GetPixel(x, y).linear;
            bool passed = Mathf.Abs(actual.r - expected.r) < 0.015f && Mathf.Abs(actual.g - expected.g) < 0.015f
                && Mathf.Abs(actual.b - expected.b) < 0.015f;
            AddLifecycleCheck(name, passed, $"UV={viewport}; Linear expected={expected}; actual={actual}");
            Save(name.Replace('/', '-'), screen);
            Destroy(screen);
        }

        IEnumerator CompareNativeViewport(CameraCompositionFeature independent, CameraCompositionFeature layer)
        {
            yield return new WaitForEndOfFrame();
            Texture2D replay = ScreenCapture.CaptureScreenshotAsTexture();
            independent.SetActive(false);
            layer.SetActive(false);
            try
            {
                yield return null;
                yield return new WaitForEndOfFrame();
                Texture2D native = ScreenCapture.CaptureScreenshotAsTexture();
                int differences = 0;
                Color32[] replayPixels = replay.GetPixels32();
                Color32[] nativePixels = native.GetPixels32();
                bool sameSize = replay.width == native.width && replay.height == native.height;
                if (sameSize)
                    for (int i = 0; i < replayPixels.Length; i++)
                    {
                        Color32 a = replayPixels[i];
                        Color32 b = nativePixels[i];
                        if (Mathf.Abs(a.r - b.r) > 3 || Mathf.Abs(a.g - b.g) > 3 || Mathf.Abs(a.b - b.b) > 3) differences++;
                    }
                AddLifecycleCheck("Viewport/AdjacentNativeComparison", sameSize && differences == 0,
                    $"Size={replay.width}x{replay.height}; RGB differences above 3/255={differences}");
                Save("Viewport-AdjacentReplay", replay);
                Save("Viewport-AdjacentNative", native);
                Destroy(native);
            }
            finally
            {
                Destroy(replay);
                independent.SetActive(true);
                layer.SetActive(true);
            }
        }

        IEnumerator CompareScaledCameraEdge(string label, CameraCompositionFeature independent, CameraCompositionFeature layer)
        {
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D replay = ScreenCapture.CaptureScreenshotAsTexture();
            independent.SetActive(false);
            layer.SetActive(false);
            try
            {
                yield return null;
                yield return new WaitForEndOfFrame();
                Texture2D native = ScreenCapture.CaptureScreenshotAsTexture();
                int replayEdge = FirstGreenPixel(replay);
                int nativeEdge = FirstGreenPixel(native);
                AddLifecycleCheck(label + "/CameraCanvasEdgeMatchesNative",
                    replay.width == native.width && replay.height == native.height && nativeEdge > 0
                    && replayEdge > 0 && Mathf.Abs(replayEdge - nativeEdge) <= 1,
                    $"Size={replay.width}x{replay.height}; replay edge={replayEdge}; native edge={nativeEdge}");
                Save(label.Replace('/', '-') + "-Native", native);
                Save(label.Replace('/', '-') + "-Replay", replay);
                Destroy(native);
            }
            finally
            {
                Destroy(replay);
                independent.SetActive(true);
                layer.SetActive(true);
            }
        }

        static int FirstGreenPixel(Texture2D texture)
        {
            for (int x = 0; x < texture.width; x++)
                if (texture.GetPixel(x, texture.height / 2).g > 0.5f) return x;
            return -1;
        }

        static Camera CreateChainCamera(Transform parent, string name, int priority, int renderer, Color clear)
        {
            Camera camera = new GameObject(name, typeof(Camera), typeof(UniversalAdditionalCameraData)).GetComponent<Camera>();
            camera.transform.SetParent(parent, false);
            camera.depth = priority;
            camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = clear;
            camera.cullingMask = 1 << 5;
            camera.allowMSAA = false;
            camera.allowHDR = true;
            camera.GetUniversalAdditionalCameraData().SetRenderer(renderer);
            return camera;
        }

        static Canvas CreateChainCanvas(Transform parent, Camera camera, string name)
        {
            Canvas canvas = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster)).GetComponent<Canvas>();
            canvas.transform.SetParent(parent, false);
            canvas.gameObject.layer = 5;
            canvas.renderMode = camera ? RenderMode.ScreenSpaceCamera : RenderMode.ScreenSpaceOverlay;
            canvas.worldCamera = camera;
            canvas.planeDistance = 1;
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2 | AdditionalCanvasShaderChannels.TexCoord3;
            return canvas;
        }

        static ImagePro CreateChainPanel(Canvas canvas, Color color)
        {
            ImagePro image = new GameObject("Chain panel", typeof(RectTransform), typeof(CanvasRenderer), typeof(ImagePro)).GetComponent<ImagePro>();
            image.transform.SetParent(canvas.transform, false);
            image.gameObject.layer = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? 0 : 5;
            image.rectTransform.anchorMin = new Vector2(0.1f, 0.1f);
            image.rectTransform.anchorMax = new Vector2(0.9f, 0.9f);
            image.rectTransform.offsetMin = image.rectTransform.offsetMax = Vector2.zero;
            image.color = color;
            image.BlurEnabled = false;
            image.ImageBlending = 1;
            return image;
        }
    }
}
