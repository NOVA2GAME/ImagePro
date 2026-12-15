using System;
using System.Collections;
using System.IO;
using System.Reflection;
using Nova.IMGPro.Editor;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nova.IMGPro.CompositionLab.Editor
{
    public static class CompositionRepaintValidation
    {
        static IEnumerator routine;
        static double nextStep;
        static CompositionValidationSuite.Report report;
        static string directory;
        static EditorWindow game;
        static FieldInfo gameTexture;

        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || routine != null) return;
            CompositionValidationSuite suite = Object.FindObjectOfType<CompositionValidationSuite>();
            if (!suite) return;
            foreach (EditorWindow window in Resources.FindObjectsOfTypeAll<EditorWindow>())
                if (window.GetType().FullName == "UnityEditor.GameView") game = window;
            if (!game) return;
            directory = Path.GetFullPath("BlurUIRepaintValidation/" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(directory);
            report = new CompositionValidationSuite.Report
            {
                UnityVersion = Application.unityVersion,
                IsEditor = true,
                Device = SystemInfo.graphicsDeviceName,
                StartedUtc = DateTime.UtcNow.ToString("O")
            };
            // Unity 2022 的最终 Game 画面没有公开读取接口；字段缺失时必须显式失败。
            gameTexture = game.GetType().GetField("m_RenderTexture", BindingFlags.Instance | BindingFlags.NonPublic);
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
            nextStep = EditorApplication.timeSinceStartup + 0.02;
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
            try
            {
                (routine as IDisposable)?.Dispose();
            }
            finally
            {
                routine = null;
                EditorApplication.update -= Step;
                AssemblyReloadEvents.beforeAssemblyReload -= Cancel;
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                Application.logMessageReceived -= RecordError;
                Check("NoRuntimeErrors", report.RuntimeErrors.Count == 0, string.Join("\n", report.RuntimeErrors));
                report.Passed = report.Completed && report.Checks.TrueForAll(check => check.Passed);
                File.WriteAllText(Path.Combine(directory, "Report.json"), JsonUtility.ToJson(report, true));
                File.WriteAllText(Path.Combine(directory, "Summary.txt"), $"Repaint Stress: {(report.Passed ? "PASS" : "FAIL")}\nChecks: {report.Checks.FindAll(check => check.Passed).Count}/{report.Checks.Count}\nErrors: {report.RuntimeErrors.Count}\n");
                Debug.Log($"连续重绘验证：{(report.Passed ? "PASS" : "FAIL")}；{directory}");
            }
        }

        static void OnPlayModeChanged(PlayModeStateChange state) => Cancel();

        static void RecordError(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) report.RuntimeErrors.Add(message + "\n" + stack);
        }

        static IEnumerator Validate(CompositionValidationSuite suite)
        {
            if (gameTexture == null) throw new NotSupportedException("当前 Unity 无法读取 GameView.m_RenderTexture");
            ImagePro first = suite.First.GetComponent<ImagePro>();
            Canvas canvas = suite.Probe.SourceCanvas;
            Camera camera = Camera.main;
            bool previewEnabled = UIBlurCompositionPreview.Enabled;
            Color markerColor = suite.Marker.color;
            Color panelColor = first.color;
            float blend = first.ImageBlending;
            bool blur = first.BlurEnabled;
            RenderMode mode = canvas.renderMode;
            bool orthographic = camera.orthographic;
            Texture2D read = new(128, 72, TextureFormat.RGB24, false);
            RenderTexture small = RenderTexture.GetTemporary(128, 72, 0);
            try
            {
                UIBlurCompositionPreview.Enabled = true;
                suite.Marker.color = Color.red;
                first.color = new Color(panelColor.r, panelColor.g, panelColor.b, 1);
                first.ImageBlending = 0;
                first.BlurEnabled = true;
                for (int m = 0; m < 3; m++)
                {
                    canvas.renderMode = m == 0 ? RenderMode.ScreenSpaceOverlay : RenderMode.ScreenSpaceCamera;
                    if (m != 0) canvas.worldCamera = camera;
                    camera.orthographic = m != 2;
                    suite.FirstText.ForceMeshUpdate();
                    suite.SecondText.ForceMeshUpdate();
                    string prefix = m == 0 ? "Overlay" : m == 1 ? "CameraOrtho" : "CameraPerspective";
                    double readyAt = EditorApplication.timeSinceStartup + 1;
                    while (EditorApplication.timeSinceStartup < readyAt)
                    {
                        Repaint(0);
                        yield return null;
                    }
                    UIBlurComposition domain = UIBlurCompositionPreview.Active;
                    RenderTexture target = gameTexture.GetValue(game) as RenderTexture;
                    RenderTexture original = domain ? (m == 0 ? domain.OverlayResult : domain.Result) : null;
                    string diagnostic = domain ? (m == 0 ? domain.OverlayDiagnostic : domain.Diagnostic) : "无预览域";
                    bool ready = domain && original && original.IsCreated() && target && target.IsCreated()
                        && string.IsNullOrEmpty(diagnostic) && domain.ReplayCount > 0;
                    Check(prefix + "/Ready", ready, diagnostic);
                    if (!ready) yield break;
                    Read(target, small, read);
                    Color32[] reference = read.GetPixels32();
                    File.WriteAllBytes(Path.Combine(directory, prefix + "-Reference.png"), read.EncodeToPNG());
                    int submissions = domain.ReplayCount;
                    int samples = 0;
                    int black = 0;
                    int mismatches = 0;
                    int wrongSize = 0;
                    int replacements = 0;
                    for (int i = 0; i < 180; i++)
                    {
                        Repaint(i);
                        yield return null;
                        target = gameTexture.GetValue(game) as RenderTexture;
                        if (!target || !target.IsCreated()) continue;
                        Read(target, small, read);
                        Color32[] pixels = read.GetPixels32();
                        int changed = 0;
                        int maximum = 0;
                        // 比较最终展示而非仅比较合成 RT，同时捕获全黑、原生回退及 UI 被剔除。
                        // 允许最多 0.1% 像素超过两个色阶，忽略 GPU 读回的小量舍入差异。
                        for (int p = 0; p < pixels.Length; p++)
                        {
                            Color32 a = pixels[p];
                            Color32 b = reference[p];
                            maximum = Mathf.Max(maximum, Mathf.Max(a.r, Mathf.Max(a.g, a.b)));
                            if (Mathf.Abs(a.r - b.r) > 2 || Mathf.Abs(a.g - b.g) > 2 || Mathf.Abs(a.b - b.b) > 2) changed++;
                        }
                        if (maximum < 13) black++;
                        if (changed > pixels.Length * 0.001f)
                        {
                            if (mismatches == 0) File.WriteAllBytes(Path.Combine(directory, prefix + "-FirstMismatch.png"), read.EncodeToPNG());
                            mismatches++;
                        }
                        RenderTexture result = m == 0 ? domain.OverlayResult : domain.Result;
                        if (!result || result.width != target.width || result.height != target.height) wrongSize++;
                        if (result != original) replacements++;
                        samples++;
                    }
                    File.WriteAllBytes(Path.Combine(directory, prefix + "-Final.png"), read.EncodeToPNG());
                    Check(prefix + "/SamplesAndSubmissions", samples == 180 && domain.ReplayCount > submissions,
                        $"Samples={samples}, Submissions={domain.ReplayCount - submissions}");
                    Check(prefix + "/NoBlackFrames", black == 0, $"Black={black}");
                    Check(prefix + "/FinalImageStable", mismatches == 0, $"Mismatches={mismatches}");
                    Check(prefix + "/GameSizeStable", wrongSize == 0, $"WrongSize={wrongSize}");
                    Check(prefix + "/NoUnnecessaryRTReplacement", replacements == 0, $"Replacements={replacements}");
                }
            }
            finally
            {
                if (suite && suite.Marker) suite.Marker.color = markerColor;
                if (first)
                {
                    first.color = panelColor;
                    first.ImageBlending = blend;
                    first.BlurEnabled = blur;
                }
                if (canvas) canvas.renderMode = mode;
                if (camera) camera.orthographic = orthographic;
                UIBlurCompositionPreview.Enabled = previewEnabled;
                Object.DestroyImmediate(read);
                RenderTexture.ReleaseTemporary(small);
            }
        }

        static void Repaint(int sample)
        {
            game.SendEvent(new Event { type = EventType.MouseMove, mousePosition = new Vector2(100 + sample % 100, 100) });
            game.Repaint();
            SceneView.RepaintAll();
        }

        static void Read(RenderTexture source, RenderTexture small, Texture2D read)
        {
            RenderTexture previous = RenderTexture.active;
            try
            {
                Graphics.Blit(source, small);
                RenderTexture.active = small;
                read.ReadPixels(new Rect(0, 0, small.width, small.height), 0, 0);
                read.Apply();
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        static void Check(string name, bool passed, string detail = null)
        {
            report.Checks.Add(new CompositionValidationSuite.Check { Name = name, Passed = passed, Detail = detail });
            Debug.Log($"Repaint Stress {name}: {(passed ? "PASS" : "FAIL")} {detail}");
        }
    }
}
