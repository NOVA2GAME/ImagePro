using UnityEngine;

namespace Nova.IMGPro
{
    internal static class UIBlurCompositionResources
    {
        internal static void Destroy(Object resource)
        {
            if (!resource) return;
            if (Application.isPlaying) Object.Destroy(resource);
            else Object.DestroyImmediate(resource);
        }
    }
}
