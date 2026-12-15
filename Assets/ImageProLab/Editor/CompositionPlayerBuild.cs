using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nova.IMGPro.CompositionLab.Editor
{
    public static class CompositionPlayerBuild
    {
        public static void Build()
        {
            if (EditorApplication.isPlaying) return;
            string folder = Path.GetFullPath("Builds/BlurUIValidation");
            Directory.CreateDirectory(folder);
            SerializedObject graphics = new(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
            SerializedProperty included = graphics.FindProperty("m_AlwaysIncludedShaders");
            List<UnityEngine.Object> original = new();
            for (int i = 0; i < included.arraySize; i++) original.Add(included.GetArrayElementAtIndex(i).objectReferenceValue);
            bool background = PlayerSettings.runInBackground;
            bool resizable = PlayerSettings.resizableWindow;
            FullScreenMode fullscreen = PlayerSettings.fullScreenMode;
            bool automaticApi = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64);
            GraphicsDeviceType[] graphicsApis = PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
            try
            {
                // Shader.Find 的动态依赖不能由场景引用保证。仅为实验构建显式保留相关变体，完成后恢复项目设置。
                foreach (string name in new[] { ImagePro.ImageProShaderName, ShaderNames.DualKawaseBlur,
                    ShaderNames.CompositionUI, ShaderNames.CameraLayerComposition })
                {
                    Shader shader = Shader.Find(name);
                    if (!shader) throw new InvalidOperationException("缺少验证 Shader: " + name);
                    if (original.Contains(shader)) continue;
                    included.GetArrayElementAtIndex(included.arraySize++).objectReferenceValue = shader;
                }
                graphics.ApplyModifiedPropertiesWithoutUndo();
                PlayerSettings.runInBackground = true;
                PlayerSettings.resizableWindow = true;
                PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
                AssetDatabase.SaveAssets();
                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { "Assets/ImageProLab/Scenes/CompositionValidation.unity" },
                    locationPathName = Path.Combine(folder, "BlurUIValidation.exe"),
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.None
                });
                File.WriteAllText(Path.Combine(folder, "BuildResult.txt"), $"{report.summary.result}\nErrors: {report.summary.totalErrors}\nWarnings: {report.summary.totalWarnings}\nBytes: {report.summary.totalSize}\nDuration: {report.summary.totalTime}");
                if (report.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("验证 Player 构建失败");
                File.WriteAllText(Path.Combine(folder, "运行说明.txt"),
                    "将整个文件夹复制到可写目录，双击 BlurUIValidation.exe。\n" +
                    "默认运行插件集成测试，覆盖屏幕 Canvas 模式、不透明面板前缀及最后面板释放。\n" +
                    "请保持程序在前台，不最小化；不要使用 -batchmode 或 -nographics，测试需要读取真实画面。\n" +
                    "测试结束（通过或失败）写完报告后自动关闭；关闭不代表测试通过，以 Summary.txt 和 Report.json 为准。\n" +
                    "报告在 EXE 旁的 Reports/时间戳目录；Reports/Latest.txt 指向最近一次结果。\n" +
                    "请回传 Summary.txt、Report.json、Test.log；若有画面失败，可直接回传整个时间戳目录。\n" +
                    "目录不可写时回退到 Unity persistentDataPath/BlurUIReports，具体位置记录在 Unity Player.log 中。\n" +
                    "出现闪退且无完成报告时，请同时保留 Unity Player.log。\n" +
                    "可选参数：--blur-integration 运行插件集成测试；--blur-validation --blur-quit 运行完整功能及稳定性套件并退出；--blur-manual 进入生产合成预览；--blur-output 指定报告目录。\n",
                    new System.Text.UTF8Encoding(true));
                Debug.Log("验证 Player 构建完成：" + folder);
            }
            finally
            {
                graphics.Update();
                included = graphics.FindProperty("m_AlwaysIncludedShaders");
                included.arraySize = original.Count;
                for (int i = 0; i < original.Count; i++) included.GetArrayElementAtIndex(i).objectReferenceValue = original[i];
                graphics.ApplyModifiedPropertiesWithoutUndo();
                PlayerSettings.runInBackground = background;
                PlayerSettings.resizableWindow = resizable;
                PlayerSettings.fullScreenMode = fullscreen;
                PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, graphicsApis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, automaticApi);
                AssetDatabase.SaveAssets();
            }
        }
    }
}
