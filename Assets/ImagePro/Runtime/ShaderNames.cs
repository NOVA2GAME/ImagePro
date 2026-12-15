namespace Nova.IMGPro
{
    internal static class ShaderNames
    {
        // 插件着色器，与 Shader 声明同步维护
        public const string ImagePro = "IMGPro/ImagePro";
        public const string DualKawaseBlur = "Hidden/IMGPro/DualKawaseBlur";
        public const string CompositionUI = "Hidden/IMGPro/CompositionUI";
        public const string CameraLayerComposition = "Hidden/IMGPro/CameraLayerComposition";

        // Unity 与 URP 着色器
        public const string DefaultUI = "UI/Default";
        public const string CoreBlit = "Hidden/Universal/CoreBlit";
        public const string UniversalUnlit = "Universal Render Pipeline/Unlit";
        public const string UniversalParticlesUnlit = "Universal Render Pipeline/Particles/Unlit";

        // TMP 材质识别规则
        public const string TextMeshProPrefix = "TextMeshPro/";
        public const string DistanceFieldKeyword = "Distance Field";
    }
}
