using UnityEngine;
using UnityEngine.Rendering;

namespace Nova.IMGPro.CompositionLab
{
    [RequireComponent(typeof(ImagePro))]
    public sealed class CompositionBlurPanel : MonoBehaviour
    {
        public bool NativeReference;

        readonly UIBlurPanelState state = new();
        ImagePro graphic;
        Material referenceMaterial;
        RenderTexture input;

        public RenderTexture Input => input;
        public RenderTexture Output => state.Output;
        public int RecordedFrame => state.RecordedFrame;

        void OnEnable()
        {
            graphic = GetComponent<ImagePro>();
            Canvas.willRenderCanvases += BindNativeReference;
        }

        void OnDisable()
        {
            Canvas.willRenderCanvases -= BindNativeReference;
            ReleaseResources();
        }

        void LateUpdate()
        {
            // 原生像素参考会临时隐藏 Graphic，必须保留它所引用的已验证纹理。
            // 正常运行中关闭图形或模糊功能则回收资源，下次参与合成时按需重建。
            if (!NativeReference && graphic && (!graphic.isActiveAndEnabled || !graphic.BlurEnabled)) ReleaseResources();
        }

        public void ReleaseResources()
        {
            if (input) { input.Release(); Destroy(input); }
            state.Dispose();
            if (referenceMaterial)
            {
                // CanvasRenderer 可能仍持有原生参考材质；销毁前请求重建，恢复 Graphic 自己的材质链。
                if (graphic) graphic.SetMaterialDirty();
                Destroy(referenceMaterial);
            }
            input = null;
            referenceMaterial = null;
        }

        void BindNativeReference()
        {
            if (!NativeReference || !Output || !graphic.isActiveAndEnabled) return;
            Material original = graphic.materialForRendering;
            if (!referenceMaterial) referenceMaterial = new Material(original) { hideFlags = HideFlags.HideAndDontSave };
            referenceMaterial.CopyPropertiesFromMaterial(original);
            // 原生 ImagePro 不启用模糊，参考夹具必须显式绑定纹理和采样关键字。
            referenceMaterial.EnableKeyword("BLUR");
            referenceMaterial.SetTexture("_BlurTex", Output);
            // 参考纹理按当前合成方向映射到原生屏幕 UV。
            referenceMaterial.SetVector("_CropRegion", new Vector4(0, 0, 1, 1));
            graphic.canvasRenderer.SetMaterial(referenceMaterial, 0);
        }

        public void Record(CommandBuffer commands, RenderTexture composition, int iterations, float radius)
        {
            if (!input || input.width != composition.width || input.height != composition.height)
            {
                if (input) { input.Release(); Destroy(input); }
                RenderTextureDescriptor descriptor = composition.descriptor;
                descriptor.depthBufferBits = 0;
                input = new RenderTexture(descriptor)
                {
                    name = name + " - Before panel", filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
                };
                input.Create();
            }

            // 各面板保留输入快照用于独立前缀断言；模糊命令和输出生命周期复用插件实现。
            // 快照用于逐面板前缀对照；生产合成域直接复用一张共享输入。
            state.Record(graphic, commands, composition, input, iterations, radius);
        }
    }
}
