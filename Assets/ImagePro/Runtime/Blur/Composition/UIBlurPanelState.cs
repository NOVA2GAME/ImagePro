using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nova.IMGPro
{
    internal sealed class UIBlurPanelState : IDisposable
    {
        readonly DualKawaseBlur blur = new();
        readonly int[] scratchIds = new int[16];
        RenderTexture output;

        public RenderTexture Output => output;
        public int RecordedFrame { get; private set; } = -1;

        public UIBlurPanelState()
        {
            for (int i = 0; i < scratchIds.Length; i++) scratchIds[i] = Shader.PropertyToID("UICompositionScratch" + i);
        }

        internal void Record(ImagePro image, CommandBuffer commands, RenderTexture composition, RenderTexture input, int iterations, float radius, int frame = -1)
        {
            if (!output || !output.IsCreated() || output.width != composition.width || output.height != composition.height
                || output.graphicsFormat != composition.graphicsFormat)
            {
                Dispose();
            }
            CameraCompositionContext.EnsureTexture(ref output, composition.descriptor, image.name + " - Composition output");

            // 输入由合成域顺序共享，输出仍独立持有；模板不随颜色复制而改变。
            // 临时纹理在每个面板结束后释放，同一命令流的后续面板可以顺序复用相同 ID。
            commands.CopyTexture(composition, input);
            blur.Init(iterations, radius);
            RenderTextureDescriptor scratch = output.descriptor;
            for (int i = 0; i < blur.GetScratchesCount(); i++)
            {
                blur.GetScratchDescriptor(i, ref scratch);
                commands.GetTemporaryRT(scratchIds[i], scratch, FilterMode.Bilinear);
                blur.SetScratch(i, scratchIds[i]);
            }
            blur.Blur(commands, input, new Rect(0, 0, 1, 1), new Rect(0, 0, 1, 1), output);
            for (int i = 0; i < blur.GetScratchesCount(); i++) commands.ReleaseTemporaryRT(scratchIds[i]);
            RecordedFrame = frame < 0 ? Time.frameCount : frame;
        }

        public void Dispose()
        {
            CameraCompositionContext.ReleaseTexture(ref output);
            RecordedFrame = -1;
            blur.Dispose();
        }
    }
}
