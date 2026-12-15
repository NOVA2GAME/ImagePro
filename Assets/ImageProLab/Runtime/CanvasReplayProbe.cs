using UnityEngine;
using UnityEngine.Rendering;

namespace Nova.IMGPro.CompositionLab
{
    internal sealed class CanvasReplayProbe : UIBlurCompositionRenderer
    {
        [SerializeField] Canvas sourceCanvas;

        internal Canvas SourceCanvas { get => sourceCanvas; set => sourceCanvas = value; }

        protected override void ReleasePanelResources()
        {
            foreach (CompositionBlurPanel panel in FindObjectsOfType<CompositionBlurPanel>()) panel.ReleaseResources();
        }

        protected override bool TryRecordBlur(ImagePro image, CommandBuffer buffer, RenderTexture composition, out Texture output)
        {
            output = null;
            CameraCompositionFeature feature = CameraCompositionFeature.FindForCamera(RenderingCamera);
            if (!feature || !image.TryGetComponent(out CompositionBlurPanel panel) || !panel.isActiveAndEnabled) return false;
            panel.Record(buffer, composition, feature.Iterations, feature.Radius);
            output = panel.Output;
            return true;
        }
    }
}
