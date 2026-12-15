using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nova.IMGPro.Editor;
using UnityEditor;
using UnityEngine;

namespace Nova.IMGPro.CompositionLab.Editor
{
    [InitializeOnLoad]
    public static class CompositionPlayCycleValidation
    {
        [Serializable]
        sealed class CycleReport
        {
            public bool Completed;
            public bool Passed;
            public List<CompositionValidationSuite.Check> Checks = new();
            public List<string> Reports = new();
        }

        const string ActiveKey = "BlurUICompositionLab.DomainReloadTest";
        static CycleReport report;
        static string directory;
        static double deadline;
        static double editReadyAt;
        static bool waitingForEdit;
        static bool stopRequested;
        static int enteredCycles;
        static RenderTexture[] playTextures;
        static RenderTexture[] editTextures;
        static UIBlurComposition editDomain;
        static bool previewEnabled;

        static CompositionPlayCycleValidation()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.update += Update;
            AssemblyReloadEvents.beforeAssemblyReload += Abort;
            EditorApplication.quitting += Abort;
        }

        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || SessionState.GetBool(ActiveKey, false)) return;
            report = new CycleReport();
            directory = Path.GetFullPath(Path.Combine(Application.dataPath, "../BlurUIPlayCycleValidation", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")));
            Directory.CreateDirectory(directory);
            SessionState.SetBool("BlurUICompositionLab.OriginalDomainReloadEnabled", EditorSettings.enterPlayModeOptionsEnabled);
            SessionState.SetInt("BlurUICompositionLab.OriginalPlayModeOptions", (int)EditorSettings.enterPlayModeOptions);
            SessionState.SetBool(ActiveKey, true);
            EditorSettings.enterPlayModeOptionsEnabled = true;
            // 本轮只隔离 Domain Reload；Scene Reload 保持启用，完成后恢复用户原设置。
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
            previewEnabled = UIBlurCompositionPreview.Enabled;
            UIBlurCompositionPreview.Enabled = true;
            enteredCycles = 0;
            stopRequested = waitingForEdit = false;
            StartCycle();
        }

        static void StartCycle()
        {
            editDomain = UIBlurCompositionPreview.Active;
            editTextures = FindTextures();
            SessionState.SetBool("BlurUICompositionLab.DomainReloadCycleCompleted", false);
            SessionState.SetBool("BlurUICompositionLab.DomainReloadCyclePassed", false);
            SessionState.SetString("BlurUICompositionLab.DomainReloadCycleReport", "");
            deadline = EditorApplication.timeSinceStartup + 120;
            CompositionRegressionRunner.RunCameraChain();
        }

        static RenderTexture[] FindTextures() => Resources.FindObjectsOfTypeAll<RenderTexture>()
            .Where(texture => texture.name.StartsWith("Camera Layer ") || texture.name.StartsWith("Blur UI Composition ")
                || texture.name.StartsWith("BlurUI ")).ToArray();

        static void Check(string name, bool passed, string detail = null) => report.Checks.Add(new CompositionValidationSuite.Check
        {
            Name = $"Cycle{enteredCycles}/{name}", Passed = passed, Detail = detail
        });

        static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (!SessionState.GetBool(ActiveKey, false) || report == null) return;
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                enteredCycles++;
                Check("DomainReloadDisabled", EditorSettings.enterPlayModeOptionsEnabled
                    && EditorSettings.enterPlayModeOptions == EnterPlayModeOptions.DisableDomainReload);
                Check("EditDomainReleased", !editDomain);
                Check("EditTexturesReleased", editTextures.All(texture => !texture), $"Captured={editTextures.Length}");
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                Check("ChainCompleted", SessionState.GetBool("BlurUICompositionLab.DomainReloadCycleCompleted", false));
                Check("ChainPassed", SessionState.GetBool("BlurUICompositionLab.DomainReloadCyclePassed", false));
                report.Reports.Add(SessionState.GetString("BlurUICompositionLab.DomainReloadCycleReport", ""));
                waitingForEdit = true;
                editReadyAt = EditorApplication.timeSinceStartup + 2;
            }
        }

        static void Update()
        {
            if (!SessionState.GetBool(ActiveKey, false) || report == null) return;
            if (EditorApplication.timeSinceStartup > deadline)
            {
                Check("Timeout", false);
                Abort();
                return;
            }
            if (EditorApplication.isPlaying && !stopRequested && SessionState.GetBool("BlurUICompositionLab.DomainReloadCycleCompleted", false))
            {
                // 捕获退出前的真实纹理引用，不能用名称数量判断已释放，避免新预览资源掩盖旧资源泄漏。
                playTextures = FindTextures();
                Check("PlayTexturesAllocated", playTextures.Length > 0);
                stopRequested = true;
                EditorApplication.isPlaying = false;
            }
            if (!waitingForEdit || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.timeSinceStartup < editReadyAt) return;
            waitingForEdit = false;
            Check("PlayTexturesReleased", playTextures != null && playTextures.All(texture => !texture));
            UIBlurComposition preview = UIBlurCompositionPreview.Active;
            Check("EditPreviewRestored", preview && preview.IsComposing && preview.Result && preview.Input && preview.PanelCount > 0);
            // 相机链画面对照失败仍计入总结果。只有完整退出且资源检查通过时，才继续验证跨轮状态。
            if (enteredCycles == 1 && report.Checks.TrueForAll(check => check.Passed || check.Name == "Cycle1/ChainPassed"))
            {
                stopRequested = false;
                StartCycle();
            }
            else Finish(enteredCycles == 2);
        }

        static void Abort()
        {
            if (!SessionState.GetBool(ActiveKey, false)) return;
            if (report != null) Check("Aborted", false);
            Finish(false);
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
        }

        static void Finish(bool completed)
        {
            EditorSettings.enterPlayModeOptions = (EnterPlayModeOptions)SessionState.GetInt("BlurUICompositionLab.OriginalPlayModeOptions", 0);
            EditorSettings.enterPlayModeOptionsEnabled = SessionState.GetBool("BlurUICompositionLab.OriginalDomainReloadEnabled", false);
            SessionState.SetBool(ActiveKey, false);
            UIBlurCompositionPreview.Enabled = previewEnabled;
            // 准备测试用 Renderer 时会保存临时的播放设置，正常退出后也要将原值写回项目。
            if (!EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling)
                AssetDatabase.SaveAssets();
            if (report == null) return;
            report.Completed = completed;
            report.Passed = completed && report.Checks.TrueForAll(check => check.Passed);
            File.WriteAllText(Path.Combine(directory, "Report.json"), JsonUtility.ToJson(report, true));
            File.WriteAllText(Path.Combine(directory, "Summary.txt"), $"Play cycles: {(report.Passed ? "PASS" : "FAIL")}; {enteredCycles}/2; Checks {report.Checks.Count(check => check.Passed)}/{report.Checks.Count}\n"
                + string.Join("\n", report.Checks.Where(check => !check.Passed).Select(check => check.Name)));
            Debug.Log($"关闭 Domain Reload 回归：{(report.Passed ? "PASS" : "FAIL")}；编辑器设置已恢复；{directory}");
            report = null;
        }
    }
}
