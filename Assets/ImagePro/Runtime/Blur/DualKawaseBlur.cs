using UnityEngine;
using UnityEngine.Rendering;

namespace Nova.IMGPro
{
    internal class DualKawaseBlur
    {
        static readonly int SpRadius = Shader.PropertyToID("_Radius");

        readonly RenderTargetIdentifier[] scratches = new RenderTargetIdentifier[16];

        Material blurMaterial;
        MaterialPropertyBlock propertyBlock;
        int iteration;
        float radius;

        Material BlurMaterial
        {
            get
            {
                if (blurMaterial == null)
                {
                    blurMaterial = new Material(Shader.Find(ShaderNames.DualKawaseBlur));
                }

                return blurMaterial;
            }
        }

        internal void Init(int iteration, float radius)
        {
            // 每次迭代占用一对临时纹理，分配和执行共用同一上限。
            this.iteration = Mathf.Clamp(iteration, 0, scratches.Length / 2);
            this.radius = Mathf.Max(0f, radius);
            propertyBlock ??= new MaterialPropertyBlock();
        }

        internal void Dispose()
        {
            UIBlurCompositionResources.Destroy(blurMaterial);
            blurMaterial = null;
        }

        internal void Blur(
            CommandBuffer cmd,
            RenderTargetIdentifier src,
            Rect srcCropRegion,
            Rect activeRegion,
            RenderTexture target)
        {
            // 以 1080 像素为基准缩放半径，并限制极小/极大分辨率的视觉差异。
            float scaleFactor = Mathf.Min(target.width * srcCropRegion.width, target.height * srcCropRegion.height) / 1080f;
            float scaledRadius = radius * Mathf.Clamp(scaleFactor, 0.5f, 2f);

            BlurMaterial.SetFloat(SpRadius, scaledRadius);

            int stepCount = iteration;
            Rect activeRegionRelative = RectUtils.Intersect(activeRegion, srcCropRegion);
            activeRegionRelative.x = (activeRegionRelative.x - srcCropRegion.x) / srcCropRegion.width;
            activeRegionRelative.y = (activeRegionRelative.y - srcCropRegion.y) / srcCropRegion.height;
            activeRegionRelative.width /= srcCropRegion.width;
            activeRegionRelative.height /= srcCropRegion.height;

            if (activeRegionRelative.width == 0 || activeRegionRelative.height == 0) return;

            // ===== 降采样 =====
            RenderTargetIdentifier lastDown = src;
            for (int i = 0; i < stepCount; i++)
            {
                RenderTargetIdentifier midDown = scratches[i * 2];
                GraphicsUtils.Blit(cmd, lastDown, midDown, BlurMaterial, 0, propertyBlock);
                lastDown = midDown;
            }

            // ===== 升采样 =====
            RenderTargetIdentifier lastUp = lastDown;
            for (int i = stepCount - 1; i >= 0; i--)
            {
                RenderTargetIdentifier midUp = scratches[i * 2 + 1];
                GraphicsUtils.Blit(cmd, lastUp, midUp, BlurMaterial, 1, propertyBlock);
                lastUp = midUp;
            }

            // ===== 最终输出 =====
            // 零层时 lastUp 仍是原图。仅这次升采样加入抖动，避免噪声沿临时纹理链累积。
            GraphicsUtils.Blit(cmd, lastUp, target, BlurMaterial, 2, propertyBlock);
        }

        internal int GetScratchesCount() => iteration * 2;

        internal void GetScratchDescriptor(int index, ref RenderTextureDescriptor descriptor)
        {
            if (index % 2 == 1) return;

            if (index == 0)
            {
                int firstDownsampleFactor = iteration > 0 ? 1 : 0;
                descriptor.width = Mathf.Max(descriptor.width >> firstDownsampleFactor, 1);
                descriptor.height = Mathf.Max(descriptor.height >> firstDownsampleFactor, 1);
                return;
            }

            descriptor.width = Mathf.Max(descriptor.width >> 1, 1);
            descriptor.height = Mathf.Max(descriptor.height >> 1, 1);
        }

        internal void SetScratch(int index, RenderTargetIdentifier value)
        {
            scratches[index] = value;
        }
    }
}
