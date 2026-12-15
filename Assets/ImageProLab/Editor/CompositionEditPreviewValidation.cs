using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Nova.IMGPro.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nova.IMGPro.CompositionLab.Editor
{
    public static class CompositionEditPreviewValidation
    {
        static IEnumerator routine;
        static double nextStep;
        static CompositionValidationSuite.Report report;
        static string directory;

        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || routine != null) return;
            CompositionValidationSuite suite = Object.FindObjectOfType<CompositionValidationSuite>();
            if (!suite) return;
            directory = Path.GetFullPath("BlurUIEditPreviewValidation/" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(directory);
            report = new CompositionValidationSuite.Report
            {
                UnityVersion = Application.unityVersion,
                IsEditor = true,
                Device = SystemInfo.graphicsDeviceName,
                StartedUtc = DateTime.UtcNow.ToString("O")
            };
            routine = Validate(suite);
            nextStep = 0;
            Application.logMessageReceived += RecordError;
            EditorApplication.update += Step;
            AssemblyReloadEvents.beforeAssemblyReload += Cancel;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        static void Step()
        {
            if (EditorApplication.timeSinceStartup < nextStep) return;
            nextStep = EditorApplication.timeSinceStartup + 0.3;
            try
            {
                if (routine.MoveNext()) return;
                report.Completed = true;
                Cancel();
            }
            catch (Exception exception)
            {
                report.RuntimeErrors.Add(exception.ToString());
                Cancel();
            }
        }

        static void Cancel()
        {
            if (routine == null) return;
            (routine as IDisposable)?.Dispose();
            routine = null;
            EditorApplication.update -= Step;
            AssemblyReloadEvents.beforeAssemblyReload -= Cancel;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            Application.logMessageReceived -= RecordError;
            Check("NoRuntimeErrors", report.RuntimeErrors.Count == 0, string.Join("\n", report.RuntimeErrors));
            report.Passed = report.Completed && report.Checks.TrueForAll(check => check.Passed);
            File.WriteAllText(Path.Combine(directory, "Report.json"), JsonUtility.ToJson(report, true));
            File.WriteAllText(Path.Combine(directory, "Summary.txt"), $"Edit Preview: {(report.Passed ? "PASS" : "FAIL")}\nChecks: {report.Checks.FindAll(check => check.Passed).Count}/{report.Checks.Count}\nErrors: {report.RuntimeErrors.Count}\n");
            Debug.Log($"编辑态合成验证：{(report.Passed ? "PASS" : "FAIL")}，{report.Checks.FindAll(check => check.Passed).Count}/{report.Checks.Count}；{directory}");
        }

        static void OnPlayModeChanged(PlayModeStateChange state) => Cancel();

        static void RecordError(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) report.RuntimeErrors.Add(message + "\n" + stack);
        }

        static IEnumerator Validate(CompositionValidationSuite suite)
        {
            ImagePro first = suite.First.GetComponent<ImagePro>();
            ImagePro second = suite.Second.GetComponent<ImagePro>();
            Canvas canvas = suite.Probe.SourceCanvas;
            Camera camera = Camera.main;
            bool previewEnabled = UIBlurCompositionPreview.Enabled;
            Color markerColor = suite.Marker.color;
            Color panelColor = first.color;
            float blend = first.ImageBlending;
            RenderMode mode = canvas.renderMode;
            bool orthographic = camera.orthographic;
            CameraCompositionFeature feature = CameraCompositionFeature.FindForCamera(camera);
            int featureIterations = feature ? feature.Iterations : 3;
            float featureRadius = feature ? feature.Radius : 3;
            bool firstBlur = first.BlurEnabled;
            bool secondBlur = second.BlurEnabled;
            int sibling = first.transform.GetSiblingIndex();
            string fixture = EditorJsonUtility.ToJson(suite.Probe);
            bool dirty = canvas.gameObject.scene.isDirty;
            List<Texture2D> snapshots = new();
            try
            {
                Check("RendererFeatureAvailable", feature);
                if (!feature) yield break;
                // 编辑器工具可能持有同名纹理；记录关闭预览后的实例集合，检查不能误计这些外部资源。
                UIBlurCompositionPreview.Enabled = false;
                HashSet<int> externalTextures = CollectTextures(out string textureDetails);
                Debug.Log("编辑态验证资源基线：" + textureDetails);
                UIBlurCompositionPreview.Enabled = true;
                yield return null;
                yield return null;
                Check("PreviewDoesNotDirtyScene", canvas.gameObject.scene.isDirty == dirty);
                first.color = new Color(panelColor.r, panelColor.g, panelColor.b, 1);
                first.ImageBlending = 0;
                first.BlurEnabled = second.BlurEnabled = true;
                for (int m = 0; m < 3; m++)
                {
                    canvas.renderMode = m == 0 ? RenderMode.ScreenSpaceOverlay : RenderMode.ScreenSpaceCamera;
                    if (m != 0) canvas.worldCamera = camera;
                    camera.orthographic = m != 2;
                    suite.FirstText.ForceMeshUpdate();
                    suite.SecondText.ForceMeshUpdate();
                    string prefix = m == 0 ? "Overlay" : m == 1 ? "CameraOrtho" : "CameraPerspective";
                    for (int c = 0; c < 2; c++)
                    {
                        suite.Marker.color = c == 0 ? Color.red : Color.green;
                        yield return null;
                        yield return null;
                        UIBlurComposition domain = UIBlurCompositionPreview.Active;
                        bool valid = domain && domain.ReplayCount > 0 && string.IsNullOrEmpty(m == 0 ? domain.OverlayDiagnostic : domain.Diagnostic)
                            && (m == 0 ? domain.OverlaySubmittedFrame : domain.SubmittedFrame) == domain.FrameId
                            && domain.TryGetPanelState(first, out _) && domain.PanelCount == 2;
                        Check(prefix + $"/Color{c}/Submitted", valid, domain ? domain.Diagnostic : "无预览域");
                        if (!valid) yield break;
                        domain.TryGetPanelState(first, out UIBlurPanelState state);
                        Texture2D output = Read(state.Output);
                        Texture2D result = Read(m == 0 ? domain.OverlayResult : domain.Result);
                        snapshots.Add(output);
                        snapshots.Add(result);
                        Vector2 point = RectTransformUtility.WorldToScreenPoint(m == 0 ? null : camera,
                            first.rectTransform.TransformPoint(new Vector3(-150, 0, 0)));
                        Color blurred = output.GetPixel((int)point.x, (int)point.y);
                        Color composed = result.GetPixel((int)point.x, (int)point.y);
                        Check(prefix + $"/Color{c}/OpaqueOutputContainsA", (c == 0 ? blurred.r - blurred.g : blurred.g - blurred.r) > 0.5f, blurred.ToString());
                        Check(prefix + $"/Color{c}/OpaqueCompositionContainsA", (c == 0 ? composed.r - composed.g : composed.g - composed.r) > 0.5f, composed.ToString());
                        File.WriteAllBytes(Path.Combine(directory, prefix + $"-Color{c}.png"), result.EncodeToPNG());
                        int submissions = domain.ReplayCount;
                        yield return null;
                        Check(prefix + $"/Color{c}/RepaintAdvancesSubmission", domain.ReplayCount > submissions);
                    }
                    first.transform.SetSiblingIndex(0);
                    yield return null;
                    yield return null;
                    UIBlurComposition reordered = UIBlurCompositionPreview.Active;
                    reordered.TryGetPanelState(first, out UIBlurPanelState reorderedState);
                    Texture2D reorderedOutput = Read(reorderedState.Output);
                    snapshots.Add(reorderedOutput);
                    Vector2 sample = RectTransformUtility.WorldToScreenPoint(m == 0 ? null : camera,
                        first.rectTransform.TransformPoint(new Vector3(-150, 0, 0)));
                    Color beforeA = reorderedOutput.GetPixel((int)sample.x, (int)sample.y);
                    Check(prefix + "/ReorderExcludesLaterA", beforeA.g - beforeA.r < 0.3f, beforeA.ToString());
                    first.transform.SetSiblingIndex(sibling);
                    yield return null;
                }
                UIBlurComposition active = UIBlurCompositionPreview.Active;
                RenderTexture input = active.Input;
                first.BlurEnabled = second.BlurEnabled = false;
                yield return null;
                yield return null;
                Check("LastPanelReleasesResources", !input && !active.Input && active.PanelCount == 0);
                first.BlurEnabled = second.BlurEnabled = true;
                yield return null;
                yield return null;
                Check("PanelsRecreateResources", active.Input && active.PanelCount == 2);
                RenderTexture resultBefore = active.Result;
                input = active.Input;
                UIBlurCompositionPreview.Enabled = false;
                Canvas.ForceUpdateCanvases();
                Check("StopReleasesDomain", !UIBlurCompositionPreview.Active && !UIBlurComposition.Active && !resultBefore && !input);
                Check("StopRestoresNativeUI", !first.canvasRenderer.cull && !second.canvasRenderer.cull);
                Check("FixtureSerializationUnchanged", EditorJsonUtility.ToJson(suite.Probe) == fixture);
                UIBlurCompositionPreview.Enabled = true;
                yield return null;
                yield return null;
                Check("RestartRecreatesPreview", UIBlurCompositionPreview.Active && UIBlurCompositionPreview.Active.ReplayCount > 0);

                feature.Iterations = 1;
                feature.Radius = 1;
                yield return null;
                yield return null;
                UIBlurComposition previewDomain = UIBlurCompositionPreview.Active;
                UIBlurPanelState featureState = null;
                bool hasPreviewOutput = previewDomain && previewDomain.TryGetPanelState(first, out featureState) && featureState.Output;
                Texture2D lowBlur = hasPreviewOutput ? Read(featureState.Output) : null;
                if (lowBlur) snapshots.Add(lowBlur);
                feature.Iterations = 5;
                feature.Radius = 7;
                yield return null;
                yield return null;
                previewDomain = UIBlurCompositionPreview.Active;
                featureState = null;
                hasPreviewOutput &= previewDomain && previewDomain.TryGetPanelState(first, out featureState) && featureState.Output;
                Texture2D highBlur = hasPreviewOutput ? Read(featureState.Output) : null;
                if (highBlur) snapshots.Add(highBlur);
                Check("FeatureParametersRefreshPreview", hasPreviewOutput && TexturePixelsDiffer(lowBlur, highBlur),
                    hasPreviewOutput ? $"Iterations={feature.Iterations}; Radius={feature.Radius}" : "预览输出不可用");
                feature.Iterations = featureIterations;
                feature.Radius = featureRadius;
                string copy = Path.Combine(directory, "PreviewScene.unity");
                bool saved = EditorSceneManager.SaveScene(canvas.gameObject.scene, copy, true);
                Check("SceneCopySaved", saved);
                if (saved)
                {
                    string yaml = File.ReadAllText(copy);
                    Check("SceneCopyExcludesPreviewObjects", !yaml.Contains("BlurUI Edit Preview"));
                }
                yield return null;
                yield return null;
                Check("PreviewResumesAfterSave", UIBlurCompositionPreview.Active && UIBlurCompositionPreview.Active.ReplayCount > 0);
                HashSet<int> activeTextures = CollectTextures(out textureDetails);
                // 合成批次按实际活动模式分配，不能把旧单批次的四张纹理写死为所有模式的契约。
                int expectedTextureCount = externalTextures.Count + UIBlurCompositionPreview.Active.PanelCount
                    + (UIBlurCompositionPreview.Active.Input ? 1 : 0) + (UIBlurCompositionPreview.Active.Result ? 1 : 0)
                    + (UIBlurCompositionPreview.Active.OverlayResult ? 1 : 0);
                Check("ActiveTextureCount", activeTextures.Count == expectedTextureCount && externalTextures.IsSubsetOf(activeTextures), textureDetails);
                for (int i = 0; i < 8; i++)
                {
                    UIBlurComposition current = UIBlurCompositionPreview.Active;
                    RenderTexture currentInput = current.Input;
                    RenderTexture currentResult = current.Result;
                    current.TryGetPanelState(first, out UIBlurPanelState currentFirst);
                    current.TryGetPanelState(second, out UIBlurPanelState currentSecond);
                    RenderTexture firstOutput = currentFirst.Output;
                    RenderTexture secondOutput = currentSecond.Output;
                    UIBlurCompositionPreview.Enabled = false;
                    HashSet<int> remainingTextures = CollectTextures(out textureDetails);
                    Check($"Cycle{i}/ReleasesTextures", remainingTextures.SetEquals(externalTextures)
                        && !currentInput && !currentResult && !firstOutput && !secondOutput, textureDetails);
                    UIBlurCompositionPreview.Enabled = true;
                    yield return null;
                    yield return null;
                    activeTextures = CollectTextures(out textureDetails);
                    Check($"Cycle{i}/StableTextureCount", activeTextures.Count == expectedTextureCount && externalTextures.IsSubsetOf(activeTextures), textureDetails);
                }

                UIBlurComposition recovery = UIBlurCompositionPreview.Active;
                recovery.TryGetPanelState(first, out UIBlurPanelState recoveringPanel);
                RenderTexture lostInput = recovery.Input;
                RenderTexture lostResult = recovery.Result;
                RenderTexture lostOutput = recoveringPanel.Output;
                lostInput.Release();
                lostResult.Release();
                lostOutput.Release();
                yield return null;
                yield return null;
                Check("LostTexturesRecreated", !lostInput && !lostResult && !lostOutput
                    && recovery.Input.IsCreated() && recovery.Result.IsCreated() && recoveringPanel.Output.IsCreated());
                Texture2D recoveredOutput = Read(recoveringPanel.Output);
                snapshots.Add(recoveredOutput);
                Vector2 recoveredSample = RectTransformUtility.WorldToScreenPoint(camera,
                    first.rectTransform.TransformPoint(new Vector3(-150, 0, 0)));
                Color recoveredColor = recoveredOutput.GetPixel((int)recoveredSample.x, (int)recoveredSample.y);
                Check("LostTexturesRestorePrefix", recoveredColor.g - recoveredColor.r > 0.5f, recoveredColor.ToString());
                activeTextures = CollectTextures(out textureDetails);
                Check("RecoveryTextureCount", activeTextures.Count == expectedTextureCount && externalTextures.IsSubsetOf(activeTextures), textureDetails);
            }
            finally
            {
                UIBlurCompositionPreview.Enabled = false;
                suite.Marker.color = markerColor;
                first.color = panelColor;
                first.ImageBlending = blend;
                first.BlurEnabled = firstBlur;
                second.BlurEnabled = secondBlur;
                first.transform.SetSiblingIndex(sibling);
                canvas.renderMode = mode;
                camera.orthographic = orthographic;
                if (feature)
                {
                    feature.Iterations = featureIterations;
                    feature.Radius = featureRadius;
                }
                UIBlurCompositionPreview.Enabled = previewEnabled;
                foreach (Texture2D texture in snapshots) Object.DestroyImmediate(texture);
            }
        }

        static Texture2D Read(RenderTexture source)
        {
            RenderTexture previous = RenderTexture.active;
            bool srgbWrite = GL.sRGBWrite;
            RenderTexture display = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try
            {
                // 与屏幕截图使用相同的显示编码，不能直接比较线性 HDR 字节值。
                GL.sRGBWrite = true;
                Graphics.Blit(source, display);
                RenderTexture.active = display;
                Texture2D result = new(source.width, source.height, TextureFormat.RGB24, false);
                result.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
                result.Apply();
                return result;
            }
            finally
            {
                GL.sRGBWrite = srgbWrite;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(display);
            }
        }

        static HashSet<int> CollectTextures(out string detail)
        {
            HashSet<int> instances = new();
            List<string> textures = new();
            foreach (RenderTexture texture in Resources.FindObjectsOfTypeAll<RenderTexture>())
                if (texture.name == "Blur UI Composition Shared Input" || texture.name == "BlurUI Composition Result"
                    || texture.name.EndsWith(" - Composition output"))
                {
                    instances.Add(texture.GetInstanceID());
                    textures.Add($"{texture.name}, id={texture.GetInstanceID()}, created={texture.IsCreated()}, flags={texture.hideFlags}");
                }
            detail = $"Count={textures.Count}\n" + string.Join("\n", textures);
            return instances;
        }

        static bool TexturePixelsDiffer(Texture2D first, Texture2D second)
        {
            if (!first || !second || first.width != second.width || first.height != second.height) return false;
            Color32[] firstPixels = first.GetPixels32();
            Color32[] secondPixels = second.GetPixels32();
            int differentPixels = 0;
            for (int i = 0; i < firstPixels.Length; i++)
            {
                if (Mathf.Abs(firstPixels[i].r - secondPixels[i].r) > 4
                    || Mathf.Abs(firstPixels[i].g - secondPixels[i].g) > 4
                    || Mathf.Abs(firstPixels[i].b - secondPixels[i].b) > 4) differentPixels++;
            }
            return differentPixels > firstPixels.Length / 1000;
        }

        static void Check(string name, bool passed, string detail = null)
        {
            report.Checks.Add(new CompositionValidationSuite.Check { Name = name, Passed = passed, Detail = detail });
            Debug.Log($"Edit Preview {name}: {(passed ? "PASS" : "FAIL")} {detail}");
        }
    }
}
