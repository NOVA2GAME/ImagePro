using UnityEditor;

namespace Nova.IMGPro.Editor
{
    [InitializeOnLoad]
    static class CameraLayerCompositionEditor
    {
        static CameraLayerCompositionEditor()
        {
            CameraLayerCompositionRuntime.Initialize();
            AssemblyReloadEvents.beforeAssemblyReload += Shutdown;
            EditorApplication.quitting += Shutdown;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        static void Shutdown()
        {
            UIBlurComposition.DestroyRuntimeInstance(true);
            CameraLayerCompositionRuntime.Shutdown();
        }

        static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode || state == PlayModeStateChange.EnteredPlayMode)
                CameraLayerCompositionRuntime.Initialize();
            else Shutdown();
        }
    }
}
