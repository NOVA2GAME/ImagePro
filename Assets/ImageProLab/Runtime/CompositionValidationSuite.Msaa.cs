using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Nova.IMGPro.CompositionLab
{
    public sealed partial class CompositionValidationSuite
    {
        IEnumerator ValidateCameraMsaa(Camera a, Camera b, Camera overlay, ImagePro panel, Canvas stackCanvas,
            Canvas screen, UIBlurComposition domain, CameraCompositionFeature independent, CameraCompositionFeature layer,
            UniversalRenderPipelineAsset pipeline, RenderTexture offscreen, VolumeProfile profile)
        {
            int observedSamples = 0;
            int observedDescriptorSamples = 0;
            bool scenePublishes = independent.ProvideBackground;
#if UNITY_EDITOR
            bool asynchronous = UnityEditor.ShaderUtil.allowAsyncCompilation;
            UnityEditor.ShaderUtil.allowAsyncCompilation = false;
#endif
            Canvas backgroundCanvas = CreateChainCanvas(b.transform.parent, a, "MSAA background pattern");
            ImagePro upper = CreateChainPanel(backgroundCanvas, Color.red);
            upper.rectTransform.anchorMin = new Vector2(0, 0.5f);
            upper.rectTransform.anchorMax = Vector2.one;
            backgroundCanvas.gameObject.SetActive(false);
            ImagePro stackPanel = stackCanvas.GetComponentInChildren<ImagePro>(true);
            ImagePro screenPanel = screen.GetComponentInChildren<ImagePro>(true);
            ImagePro foreground = CreateChainPanel(panel.canvas, new Color(1, 0, 0, 0.5f));
            foreground.transform.SetParent(panel.transform, false);
            foreground.rectTransform.anchorMin = Vector2.zero;
            foreground.rectTransform.anchorMax = Vector2.one;
            foreground.rectTransform.localRotation = Quaternion.Euler(0, 0, -23);
            foreground.gameObject.SetActive(false);
            Mask mask = panel.gameObject.AddComponent<Mask>();
            mask.enabled = false;
            Bloom bloom = profile.Add<Bloom>();
            bloom.threshold.Override(0.7f);
            bloom.intensity.Override(1);
            bloom.scatter.Override(0.7f);
            bloom.active = false;
            GameObject emitter = GameObject.CreatePrimitive(PrimitiveType.Quad);
            emitter.name = "MSAA zero coverage emission";
            emitter.transform.SetParent(b.transform, false);
            emitter.transform.localPosition = new Vector3(0, 0, 2);
            emitter.transform.localScale = new Vector3(3, 3, 1);
            emitter.layer = 9;
            emitter.SetActive(false);
            Material emissionMaterial = new(Shader.Find(ShaderNames.UniversalParticlesUnlit));
            emissionMaterial.SetColor("_BaseColor", new Color(4, 0, 0, 0));
            emissionMaterial.SetFloat("_Surface", 1);
            emissionMaterial.SetFloat("_ZWrite", 0);
            emissionMaterial.SetFloat("_Cull", 0);
            emissionMaterial.SetFloat("_SrcBlend", (float)BlendMode.One);
            emissionMaterial.SetFloat("_DstBlend", (float)BlendMode.One);
            emissionMaterial.SetFloat("_SrcBlendAlpha", (float)BlendMode.Zero);
            emissionMaterial.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
            emissionMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            emissionMaterial.renderQueue = (int)RenderQueue.Transparent;
            emitter.GetComponent<Renderer>().sharedMaterial = emissionMaterial;
            int originalMask = b.cullingMask;
            b.cullingMask |= 1 << 9;
            layer.OverrideCameraInput = (ScriptableRenderContext context, ref RenderingData data) =>
            {
                if (data.cameraData.camera != b) return;
                observedSamples = data.cameraData.renderer.cameraColorTargetHandle.rt.antiAliasing;
                observedDescriptorSamples = data.cameraData.cameraTargetDescriptor.msaaSamples;
            };
            try
            {
                a.allowMSAA = b.allowMSAA = overlay.allowMSAA = true;
                foreach (int samples in new[] { 1, 2, 4, 8 })
                {
                    pipeline.msaaSampleCount = samples;
                    string label = $"MSAA/{samples}x";
                    a.backgroundColor = Color.blue;
                    panel.color = new Color(0, 1, 0, 0.5f);
                    yield return CheckChainColor(label + "/CrossBase", new Color(0, 0.5f, 0.5f), 1);
                    AddLifecycleCheck(label + "/ActualSamples", observedSamples == samples && observedDescriptorSamples == samples
                        && domain.Result && domain.Result.antiAliasing == samples,
                        $"Requested={samples}; descriptor={observedDescriptorSamples}; camera={observedSamples}; replay={domain.Result?.antiAliasing}");
                    RenderTexture result = domain.Result;
                    a.backgroundColor = Color.red;
                    yield return CheckChainColor(label + "/CurrentFrameAndReuse", new Color(0.5f, 0.5f, 0), 1);
                    AddLifecycleCheck(label + "/Reuse", result == domain.Result);
                    a.backgroundColor = Color.blue;
                    overlay.enabled = true;
                    stackCanvas.gameObject.SetActive(true);
                    screen.gameObject.SetActive(true);
                    yield return CheckChainColor(label + "/StackAndOverlayCanvas", new Color(0.75f, 0.375f, 0.375f));
                    AddLifecycleCheck(label + "/OverlayReplay", domain.OverlaySubmittedFrame == Time.frameCount);
                    screen.gameObject.SetActive(false);
                    stackCanvas.gameObject.SetActive(false);
                    overlay.enabled = false;

                    panel.BlurEnabled = true;
                    panel.ImageBlending = 0;
                    panel.color = Color.white;
                    yield return CheckChainColor(label + "/BlurBackground", Color.blue);
                    AddLifecycleCheck(label + "/BlurSingleSample", domain.TryGetPanelState(panel, out UIBlurPanelState state)
                        && state.RecordedFrame == Time.frameCount && state.Output.antiAliasing == 1 && domain.Input.antiAliasing == 1);
                    backgroundCanvas.gameObject.SetActive(true);
                    yield return CheckChainColorAt(label + "/BlurUpperDirection", Color.red, new Vector2(0.5f, 0.7f));
                    yield return CheckChainColorAt(label + "/BlurLowerDirection", Color.blue, new Vector2(0.5f, 0.3f));
                    panel.BlurEnabled = false;
                    panel.ImageBlending = 1;
                    panel.color = Color.clear;
                    screenPanel.BlurEnabled = true;
                    screenPanel.ImageBlending = 0;
                    screenPanel.color = Color.white;
                    screen.gameObject.SetActive(true);
                    yield return CheckChainColorAt(label + "/OverlayBlurUpperDirection", Color.red, new Vector2(0.5f, 0.7f));
                    yield return CheckChainColorAt(label + "/OverlayBlurLowerDirection", Color.blue, new Vector2(0.5f, 0.3f));
                    screen.gameObject.SetActive(false);
                    screenPanel.BlurEnabled = false;
                    screenPanel.ImageBlending = 1;
                    screenPanel.color = new Color(1, 0, 0, 0.5f);
                    backgroundCanvas.gameObject.SetActive(false);
                    panel.BlurEnabled = false;
                    panel.ImageBlending = 1;
                    panel.color = new Color(0, 1, 0, 0.5f);
                    b.GetUniversalAdditionalCameraData().renderPostProcessing = true;
                    yield return CheckChainColor(label + "/PostCoverage", new Color(0, 1, 0.5f));
                    overlay.enabled = true;
                    stackCanvas.gameObject.SetActive(true);
                    yield return CheckChainColor(label + "/IntermediatePostCoverage", new Color(0.5f, 1, 0.75f));
                    stackCanvas.gameObject.SetActive(false);
                    overlay.enabled = false;
                    b.GetUniversalAdditionalCameraData().renderPostProcessing = false;

                    // 旋转产生真实几何斜边；不混合前序 Base 时可直接与原生 URP 逐像素比较。
                    panel.rectTransform.localRotation = Quaternion.Euler(0, 0, 17);
                    panel.rectTransform.anchorMin = new Vector2(0.25f, 0.25f);
                    panel.rectTransform.anchorMax = new Vector2(0.75f, 0.75f);
                    yield return CompareNativeMsaa(label + "/CrossBaseDiagonal", independent, layer, b, Color.blue);
                    // 关闭上游发布，保证接管与原生对照都从 B 的黑色背景开始。
                    independent.ProvideBackground = false;
                    yield return CompareNativeMsaa(label + "/Diagonal", independent, layer);
                    foreground.gameObject.SetActive(true);
                    mask.enabled = true;
                    yield return CompareNativeMsaa(label + "/StencilOverlap", independent, layer);
                    mask.enabled = false;
                    foreground.gameObject.SetActive(false);
                    overlay.enabled = true;
                    stackCanvas.gameObject.SetActive(true);
                    stackPanel.rectTransform.localRotation = Quaternion.Euler(0, 0, -13);
                    yield return CompareNativeMsaa(label + "/StackDiagonal", independent, layer);
                    b.GetUniversalAdditionalCameraData().renderPostProcessing = true;
                    yield return CompareNativeMsaa(label + "/PostStackDiagonal", independent, layer);
                    b.GetUniversalAdditionalCameraData().renderPostProcessing = false;
                    screen.gameObject.SetActive(true);
                    screenPanel.rectTransform.localRotation = Quaternion.Euler(0, 0, 11);
                    yield return CompareNativeMsaa(label + "/ScreenOverlayDiagonal", independent, layer);
                    screenPanel.rectTransform.localRotation = Quaternion.identity;
                    screen.gameObject.SetActive(false);
                    stackPanel.rectTransform.localRotation = Quaternion.identity;
                    stackCanvas.gameObject.SetActive(false);
                    overlay.enabled = false;
                    independent.ProvideBackground = scenePublishes;
                    emitter.SetActive(true);
                    yield return CompareNativeMsaa(label + "/EmissionAndUI", independent, layer, b, Color.blue);
                    panel.color = Color.clear;
                    yield return CheckChainColor(label + "/ZeroCoverageEmission", new Color(1, 0, 1));
                    CheckMsaaEmission(label, domain.Result);
                    bloom.active = true;
                    b.GetUniversalAdditionalCameraData().renderPostProcessing = true;
                    yield return CheckChainColor(label + "/BloomCenterKeepsBackground", new Color(1, 0, 1));
                    Texture2D bloomPixels = ScreenCapture.CaptureScreenshotAsTexture();
                    Color halo = bloomPixels.GetPixel((int)(bloomPixels.width * 0.63f), bloomPixels.height / 2).linear;
                    AddLifecycleCheck(label + "/BloomHaloKeepsBackground", halo.r > 0.005f && halo.b > 0.98f && halo.g < 0.01f,
                        $"Linear halo={halo}");
                    Save(label.Replace('/', '-') + "-Bloom", bloomPixels);
                    Destroy(bloomPixels);
                    bloom.active = false;
                    b.GetUniversalAdditionalCameraData().renderPostProcessing = false;
                    emitter.SetActive(false);
                    panel.color = new Color(0, 1, 0, 0.5f);
                    panel.rectTransform.localRotation = Quaternion.identity;
                    panel.rectTransform.anchorMin = new Vector2(0.1f, 0.1f);
                    panel.rectTransform.anchorMax = new Vector2(0.9f, 0.9f);
                    // 原生对照禁用了 Feature，先完成其重新登记，再单独测试下一次采样数切换。
                    yield return null;
                    yield return new WaitForEndOfFrame();
                }

                // 8 倍切回单采样只验证切换本身，避免覆盖首轮单采样的截图和报告。
                pipeline.msaaSampleCount = 1;
                observedSamples = observedDescriptorSamples = 0;
                yield return CheckChainColor("MSAA/Restore1x/CrossBase", new Color(0, 0.5f, 0.5f), 1);
                RenderTexture restored = domain.Result;
                AddLifecycleCheck("MSAA/Restore1x/ActualSamples", observedSamples == 1 && observedDescriptorSamples == 1
                    && restored && restored.antiAliasing == 1);
                yield return null;
                yield return new WaitForEndOfFrame();
                AddLifecycleCheck("MSAA/Restore1x/Reuse", restored && restored == domain.Result);
                pipeline.msaaSampleCount = 4;
                foreach (float scale in new[] { 0.75f, 1.25f, 1f })
                {
                    pipeline.renderScale = scale;
                    yield return CheckChainColor($"MSAA/Scaled/{scale}/CrossBase", new Color(0, 0.5f, 0.5f));
                    independent.ProvideBackground = false;
                    yield return CompareNativeMsaa($"MSAA/Scaled/{scale}", independent, layer);
                    independent.ProvideBackground = scenePublishes;
                }
                b.allowMSAA = false;
                yield return CheckChainColor("MSAA/CameraDisabled", new Color(0, 0.5f, 0.5f));
                b.allowMSAA = true;
                yield return CheckChainColor("MSAA/CameraReenabled", new Color(0, 0.5f, 0.5f), 1);
                b.rect = new Rect(0.5f, 0, 0.5f, 1);
                yield return CheckChainColorAt("MSAA/PartialViewportNative", new Color(0, 0.5f, 0), new Vector2(0.75f, 0.5f), 1);
                AddLifecycleCheck("MSAA/PartialViewportNoReplay", domain.SubmittedFrame != Time.frameCount && !panel.canvasRenderer.cull);
                b.rect = new Rect(0, 0, 1, 1);
                yield return CheckChainColor("MSAA/PartialViewportRecovered", new Color(0, 0.5f, 0.5f), 1);
                // 在被检查的 UI 相机上触发回退，上游发布失败时 UI 仍可用本机画面。
                b.allowDynamicResolution = true;
                if (b.allowDynamicResolution)
                {
                    yield return CheckChainColor("MSAA/DynamicResolutionNative", new Color(0, 0.5f, 0), 1);
                    AddLifecycleCheck("MSAA/DynamicResolutionNoReplay", domain.SubmittedFrame != Time.frameCount && !panel.canvasRenderer.cull);
                    b.allowDynamicResolution = false;
                    yield return CheckChainColor("MSAA/DynamicResolutionRecovered", new Color(0, 0.5f, 0.5f), 1);
                }
                else report.SkippedChecks.Add("MSAA/DynamicResolution 当前设备无法启用动态分辨率，未验证回退与恢复。");
                b.targetTexture = offscreen;
                offscreen.Release();
                offscreen.antiAliasing = 4;
                offscreen.Create();
                yield return null;
                yield return new WaitForEndOfFrame();
                AddLifecycleCheck("MSAA/TargetTextureRejected", !CameraLayerCompositionRuntime.Validate(b, out string diagnostic)
                    && diagnostic.Contains("targetTexture") && !panel.canvasRenderer.cull);
                Texture2D pixels = ReadTexture(offscreen);
                Color center = pixels.GetPixel(pixels.width / 2, pixels.height / 2).linear;
                AddLifecycleCheck("MSAA/TargetTextureNativeColor", Mathf.Abs(center.g - 0.5f) < 0.02f && center.b < 0.02f, center.ToString());
                Destroy(pixels);
                b.targetTexture = null;
                offscreen.Release();
                offscreen.antiAliasing = 1;
                offscreen.Create();
                yield return CheckChainColor("MSAA/TargetTextureRecovered", new Color(0, 0.5f, 0.5f), 1);
            }
            finally
            {
                layer.OverrideCameraInput = null;
#if UNITY_EDITOR
                UnityEditor.ShaderUtil.allowAsyncCompilation = asynchronous;
#endif
                bloom.active = false;
                emitter.SetActive(false);
                Destroy(emitter);
                Destroy(emissionMaterial);
                b.cullingMask = originalMask;
                backgroundCanvas.gameObject.SetActive(false);
                Destroy(backgroundCanvas.gameObject);
                foreground.gameObject.SetActive(false);
                Destroy(foreground.gameObject);
                mask.enabled = false;
                Destroy(mask);
                stackPanel.rectTransform.localRotation = Quaternion.identity;
                screenPanel.rectTransform.localRotation = Quaternion.identity;
                screenPanel.BlurEnabled = false;
                screenPanel.ImageBlending = 1;
                screenPanel.color = new Color(1, 0, 0, 0.5f);
                layer.SetActive(true);
                independent.SetActive(true);
                independent.ProvideBackground = scenePublishes;
                pipeline.msaaSampleCount = 1;
                pipeline.renderScale = 1;
                a.allowMSAA = b.allowMSAA = overlay.allowMSAA = false;
                b.allowDynamicResolution = false;
                b.GetUniversalAdditionalCameraData().renderPostProcessing = false;
                b.targetTexture = null;
                b.rect = new Rect(0, 0, 1, 1);
                overlay.enabled = false;
                stackCanvas.gameObject.SetActive(false);
                screen.gameObject.SetActive(false);
                panel.BlurEnabled = false;
                panel.ImageBlending = 1;
                panel.rectTransform.localRotation = Quaternion.identity;
                panel.rectTransform.anchorMin = new Vector2(0.1f, 0.1f);
                panel.rectTransform.anchorMax = new Vector2(0.9f, 0.9f);
            }
        }

        void CheckMsaaEmission(string label, RenderTexture source)
        {
            RenderTexture previous = RenderTexture.active;
            bool srgbWrite = GL.sRGBWrite;
            RenderTexture resolved = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            Texture2D sample = new(1, 1, TextureFormat.RGBAFloat, false, true);
            try
            {
                // 直接读取线性浮点值，避免屏幕编码/裁剪把 HDR RGB 与零覆盖率的错误掩盖掉。
                GL.sRGBWrite = false;
                Graphics.Blit(source, resolved);
                RenderTexture.active = resolved;
                sample.ReadPixels(new Rect(source.width / 2, source.height / 2, 1, 1), 0, 0);
                sample.Apply();
                Color color = sample.GetPixel(0, 0);
                // URP 粒子 _BaseColor 是 Color 属性，上传时会把编码值 4 转为约 21.112 的线性 HDR 值。
                AddLifecycleCheck(label + "/LinearHdrAndCoverage", Mathf.Abs(color.r - Mathf.GammaToLinearSpace(4)) < 0.01f
                    && Mathf.Abs(color.g) < 0.001f && Mathf.Abs(color.b) < 0.001f && Mathf.Abs(color.a) < 0.001f, color.ToString());
            }
            finally
            {
                GL.sRGBWrite = srgbWrite;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(resolved);
                Destroy(sample);
            }
        }

        IEnumerator CompareNativeMsaa(string label, CameraCompositionFeature independent, CameraCompositionFeature layer,
            Camera nativeCamera = null, Color nativeClear = default)
        {
            yield return null;
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D replay = ScreenCapture.CaptureScreenshotAsTexture();
            Color originalClear = nativeCamera ? nativeCamera.backgroundColor : default;
            if (nativeCamera) nativeCamera.backgroundColor = nativeClear;
            independent.SetActive(false);
            layer.SetActive(false);
            try
            {
                yield return null;
                yield return null;
                yield return null;
                yield return new WaitForEndOfFrame();
                Texture2D native = ScreenCapture.CaptureScreenshotAsTexture();
                Color32[] actual = replay.GetPixels32();
                Color32[] expected = native.GetPixels32();
                int differences = 0;
                int maxError = 0;
                bool sameSize = replay.width == native.width && replay.height == native.height;
                if (sameSize)
                    for (int i = 0; i < actual.Length; i++)
                    {
                        int error = Mathf.Max(Mathf.Abs(actual[i].r - expected[i].r), Mathf.Abs(actual[i].g - expected[i].g), Mathf.Abs(actual[i].b - expected[i].b));
                        if (error > 3) differences++;
                        maxError = Mathf.Max(maxError, error);
                    }
                AddLifecycleCheck(label + "/NativePixels", sameSize && differences == 0,
                    $"Size={replay.width}x{replay.height}; RGB differences above 3/255={differences}; max error={maxError}/255");
                Save(label.Replace('/', '-') + "-Native", native);
                Save(label.Replace('/', '-') + "-Replay", replay);
                Destroy(native);
            }
            finally
            {
                Destroy(replay);
                independent.SetActive(true);
                layer.SetActive(true);
                if (nativeCamera) nativeCamera.backgroundColor = originalClear;
            }
        }
    }
}
