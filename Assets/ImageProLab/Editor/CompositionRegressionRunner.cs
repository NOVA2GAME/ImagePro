using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Nova.IMGPro.CompositionLab.Editor
{
    public static class CompositionRegressionRunner
    {
        public static void RunIntegration() => Run("BlurUICompositionLab.RunIntegration", "CompositionValidation");

        public static void RunComposition() => Run("BlurUICompositionLab.RunComposition", "CompositionValidation");

        public static void RunReplay() => Run("BlurUICompositionLab.RunCameraSuite", "ReplayValidation");

        public static void RunCameraChain()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            UniversalRenderPipelineAsset pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (!pipeline) return;
            SessionState.SetInt("BlurUICompositionLab.IndependentRenderer", CameraCompositionLabEditor.EnsureRenderer(pipeline, false));
            SessionState.SetInt("BlurUICompositionLab.LayerRenderer", CameraCompositionLabEditor.EnsureRenderer(pipeline, true));
            SessionState.SetInt("BlurUICompositionLab.MissingRenderer", CameraCompositionLabEditor.EnsureFaultRenderer(pipeline, false));
            SessionState.SetInt("BlurUICompositionLab.DuplicateRenderer", CameraCompositionLabEditor.EnsureFaultRenderer(pipeline, true));
            const string additivePath = "Assets/ImageProLab/Generated/CompositionAdditive.unity";
            if (!System.IO.File.Exists(additivePath))
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                EditorSceneManager.SaveScene(scene, additivePath);
                EditorSceneManager.CloseScene(scene, true);
            }
            Run("BlurUICompositionLab.RunCameraChain", "CompositionValidation");
        }

        static void Run(string key, string scene)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene($"Assets/ImageProLab/Scenes/{scene}.unity");
            int renderer = CompositionLabEditor.EnsureRenderer();
            SessionState.SetInt("BlurUICompositionLab.CameraRenderer", renderer);
            SessionState.SetBool(key, true);
            // 保证 WaitForEndOfFrame 有 Game 视图提交，避免切到 Scene 视图后测试无声暂停。
            EditorApplication.ExecuteMenuItem("Window/General/Game");
            EditorApplication.isPlaying = true;
        }
    }
}
