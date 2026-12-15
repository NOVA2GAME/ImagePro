using UnityEngine;

namespace Nova.IMGPro
{
    internal static class ProceduralMaterial
    {
        static readonly string[] stencilProperties =
        {
            "_Stencil", "_StencilOp", "_StencilComp", "_StencilReadMask", "_StencilWriteMask", "_ColorMask", "_UseUIAlphaClip"
        };

        internal static void UpdateKeywords(Material material)
        {
            DrawShape shape = (DrawShape)material.GetInt("_DrawShape");
            SetKeyword(material, "CIRCLE", shape == DrawShape.Circle);
            SetKeyword(material, "RECTANGLE", shape == DrawShape.Rectangle);
            SetKeyword(material, "HEXAGON", shape == DrawShape.Hexagon);
            bool hasShape = shape is DrawShape.Circle or DrawShape.Rectangle or DrawShape.Hexagon;
            bool stroke = material.GetFloat("_StrokeWidth") > 0;
            bool outline = material.GetFloat("_OutlineWidth") > 0;
            SetKeyword(material, "STROKE", hasShape && stroke && !outline);
            SetKeyword(material, "OUTLINED", hasShape && outline && !stroke);
            SetKeyword(material, "OUTLINED_STROKE", hasShape && stroke && outline);
            bool gradient = material.GetInt("_EnableGradient") != 0;
            GradientType type = (GradientType)material.GetInt("_GradientType");
            SetKeyword(material, "GRADIENT_LINEAR", gradient && type == GradientType.Linear);
            SetKeyword(material, "GRADIENT_RADIAL", gradient && type == GradientType.Radial);
            SetKeyword(material, "GRADIENT_CORNER", gradient && type == GradientType.Corner);
            material.DisableKeyword("BLUR");
        }

        internal static void CopyToStencilMaterial(Material source, Material target)
        {
            if (!target || target == source) return;

            // UGUI 缓存的模板材质只在创建时复制参数；更新样式时保留模板操作和颜色写入掩码。
            float[] stencil = new float[stencilProperties.Length];
            for (int i = 0; i < stencil.Length; i++) stencil[i] = target.GetFloat(stencilProperties[i]);
            bool alphaClip = target.IsKeywordEnabled("UNITY_UI_ALPHACLIP");
            target.CopyPropertiesFromMaterial(source);
            for (int i = 0; i < stencil.Length; i++) target.SetFloat(stencilProperties[i], stencil[i]);
            SetKeyword(target, "UNITY_UI_ALPHACLIP", alphaClip);
        }

        static void SetKeyword(Material material, string keyword, bool enabled)
        {
            if (enabled) material.EnableKeyword(keyword);
            else material.DisableKeyword(keyword);
        }
    }
}
