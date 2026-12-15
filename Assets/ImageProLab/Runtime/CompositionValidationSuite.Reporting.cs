using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Nova.IMGPro.CompositionLab
{
    public sealed partial class CompositionValidationSuite
    {
        StreamWriter testLog;

        void OpenTestLog()
        {
            testLog = new StreamWriter(Path.Combine(directory, "Test.log"), false, new UTF8Encoding(true)) { AutoFlush = true };
            Application.logMessageReceived += RecordTestLog;
        }

        void RecordTestLog(string message, string stack, LogType type)
        {
            testLog?.WriteLine($"{DateTime.UtcNow:O} [{type}] {message}");
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) testLog?.WriteLine(stack);
        }

        void CloseTestLog()
        {
            Application.logMessageReceived -= RecordTestLog;
            testLog?.Dispose();
            testLog = null;
        }

        void CompleteReport(bool completed)
        {
            Application.logMessageReceived -= RecordRuntimeError;
            AddLifecycleCheck("Runtime/NoErrors", report.RuntimeErrors.Count == 0, string.Join("\n", report.RuntimeErrors));
            report.Completed = completed;
            report.Passed = completed && report.Checks.TrueForAll(check => check.Passed);
            File.WriteAllText(Path.Combine(directory, "Report.json"), JsonUtility.ToJson(report, true));
            StringBuilder summary = new();
            summary.AppendLine($"BlurUI 测试结果：{(report.Passed ? "PASS" : "FAIL")}");
            summary.AppendLine($"完成：{report.Completed}；检查：{report.Checks.FindAll(check => check.Passed).Count}/{report.Checks.Count}");
            summary.AppendLine($"开始 UTC：{report.StartedUtc}；结束 UTC：{DateTime.UtcNow:O}");
            summary.AppendLine($"Unity {report.UnityVersion}；{report.Platform}；{report.GraphicsApi}");
            summary.AppendLine($"CPU：{report.Processor}；内存：{report.SystemMemoryMb} MB");
            summary.AppendLine($"GPU：{report.Device}；显存：{report.GraphicsMemoryMb} MB；系统：{report.OperatingSystem}");
            foreach (string skipped in report.SkippedChecks) summary.AppendLine($"跳过：{skipped}");
            foreach (Check check in report.Checks)
                if (!check.Passed) summary.AppendLine($"失败：{check.Name}；{check.Detail}；最大通道差 {check.MaxChannelError}；超差比例 {check.DifferentPixelRatio}");
            foreach (string error in report.RuntimeErrors) summary.AppendLine(error);
            summary.AppendLine("报告目录：" + directory);
            File.WriteAllText(Path.Combine(directory, "Summary.txt"), summary.ToString(), new UTF8Encoding(true));
            File.WriteAllText(Path.Combine(outputRoot, "Latest.txt"), directory, new UTF8Encoding(true));
            Debug.Log(summary.ToString());
            CloseTestLog();
#if UNITY_EDITOR
            if (UnityEditor.SessionState.GetBool("BlurUICompositionLab.DomainReloadTest", false))
            {
                UnityEditor.SessionState.SetBool("BlurUICompositionLab.DomainReloadCycleCompleted", true);
                UnityEditor.SessionState.SetBool("BlurUICompositionLab.DomainReloadCyclePassed", report.Passed);
                UnityEditor.SessionState.SetString("BlurUICompositionLab.DomainReloadCycleReport", directory);
            }
#endif
            if (!Application.isEditor && quitAfterValidation) Application.Quit(report.Passed ? 0 : 1);
        }
    }
}
