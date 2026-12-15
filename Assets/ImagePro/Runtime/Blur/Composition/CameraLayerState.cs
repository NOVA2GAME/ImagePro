using System;
using UnityEngine;

namespace Nova.IMGPro
{
    internal sealed class CameraLayerState : IDisposable
    {
        public Camera BaseCamera;
        public RenderTexture Background;
        public RenderTexture Coverage;
        public RenderTexture Scratch;
        public RenderTexture FinalColor;
        public RenderTexture OriginalTarget;
        public bool FinalTargetRedirected;
        public bool Composite;
        public bool PublishBackground;
        public Rect Viewport;
        public int ContextId;
        public string Diagnostic;

        public void Dispose()
        {
            CameraCompositionContext.ReleaseTexture(ref Coverage);
            CameraCompositionContext.ReleaseTexture(ref Scratch);
            FinalColor = null;
            FinalTargetRedirected = false;
            Background = null;
        }
    }
}
