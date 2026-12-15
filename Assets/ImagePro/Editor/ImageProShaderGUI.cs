using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Nova.IMGPro.Editor
{
    [InitializeOnLoad]
    public class ImageProShaderGUI : ShaderGUI
    {
        static ImageProShaderGUI()
        {
            Undo.undoRedoPerformed += ImagePro.RefreshSharedMaterials;
        }

        public override void ValidateMaterial(Material material) => ImageProMaterialPostprocessor.LockShaderSelection(material);

        public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] properties)
        {
            Dictionary<string, MaterialProperty> remainingProperties = new(properties.Length);
            foreach (MaterialProperty property in properties)
                remainingProperties.Add(property.name, property);

            DrawGroup("纹理与模糊", "纹理和裁剪区域由 UI 渲染与模糊合成流程提供。材质上显示的是保存的值。");
            DrawProperty("_MainTex", "当前 Sprite 或图集的纹理，由 UI 渲染器提供。");
            DrawProperty("_BlurTex", "模糊后的背景纹理，由模糊合成流程提供。");
            DrawProperty("_Color", "与顶点颜色和 Sprite 采样颜色相乘的材质色调。");
            DrawProperty("_CropRegion", "模糊纹理覆盖的屏幕 UV 区域，XY 为起点，ZW 为终点。");

            DrawGroup("程序化形状", "记录形状选择，以及矩形、圆形和六边形各自的尺寸参数。");
            DrawProperty("_DrawShape", "形状编号：0 无，1 圆形，2 矩形，3 六边形。");
            DrawProperty("_RectangleCornerRadius", "矩形四个圆角的半径，顺序为左下、右下、右上、左上。");
            DrawProperty("_CircleRadius", "未启用自动适配时使用的圆形半径。");
            DrawProperty("_CircleFitRadius", "是否用绘制区域短边的一半作为圆形半径。");
            DrawProperty("_HexagonTipSize", "六边形两端的尖端尺寸，X 为左侧，Y 为右侧。");
            DrawProperty("_HexagonTipRadius", "六边形两端尖端的圆角半径，X 为左侧，Y 为右侧。");
            DrawProperty("_HexagonCornerRadius", "六边形其余四个圆角的半径，顺序为左下、右下、右上、左上。");

            DrawGroup("描边与边缘", "控制轮廓线、空心描边，以及形状边缘的透明度过渡。");
            DrawProperty("_StrokeWidth", "空心形状的描边宽度。");
            DrawProperty("_OutlineWidth", "使用独立颜色绘制的轮廓宽度。");
            DrawProperty("_OutlineColor", "轮廓的颜色和透明度。");
            DrawProperty("_FalloffDistance", "形状边缘的透明度过渡距离。");

            DrawGroup("渐变设置", "渐变可以是线性、四角或径向；旋转角度只用于线性渐变。");
            DrawProperty("_EnableGradient", "是否启用渐变效果。");
            DrawProperty("_GradientType", "渐变类型编号：0 线性，1 四角，2 径向。");
            DrawProperty("_GradientInterpolationType", "线性和径向渐变的插值模式，0 为平滑混合，1 为阶梯切换。");
            DrawProperty("_GradientRotation", "线性渐变的方向角，单位为度。");

            DrawGroup("渐变颜色关键点", "线性和径向渐变使用这些颜色值。XYZ 为 RGB，W 为关键点位置（0 到 1）。");
            DrawProperty("_GradientColorLength", "参与插值的颜色关键点数量，最多 8 个。");
            for (int i = 0; i < 8; i++)
                DrawProperty("_GradientColor" + i, "XYZ 为 RGB，W 为关键点位置。");

            DrawGroup("渐变透明度关键点", "X 为透明度，Y 为关键点位置（0 到 1），ZW 未使用。");
            DrawProperty("_GradientAlphaLength", "参与插值的透明度关键点数量，最多 8 个。");
            for (int i = 0; i < 8; i++)
                DrawProperty("_GradientAlpha" + i, "X 为透明度，Y 为关键点位置。");

            DrawGroup("四角渐变", "在图像四个角的颜色之间插值，包含透明度。");
            DrawProperty("_CornerGradientColor0", "左上角的颜色和透明度。");
            DrawProperty("_CornerGradientColor1", "右上角的颜色和透明度。");
            DrawProperty("_CornerGradientColor2", "左下角的颜色和透明度。");
            DrawProperty("_CornerGradientColor3", "右下角的颜色和透明度。");

            DrawGroup("UI 遮罩与输出", "模板测试用于 UI 遮罩；颜色掩码和透明度裁剪决定片元如何写入。");
            DrawProperty("_StencilComp", "模板测试使用的比较函数。");
            DrawProperty("_Stencil", "模板测试和写入使用的参考值。");
            DrawProperty("_StencilOp", "通过模板和深度测试时执行的模板操作。");
            DrawProperty("_StencilReadMask", "模板比较时读取的位掩码。");
            DrawProperty("_StencilWriteMask", "模板操作可以写入的位掩码。");
            DrawProperty("_ColorMask", "允许写入的 RGBA 通道位掩码，15 表示全部通道。");
            DrawProperty("_UseUIAlphaClip", "启用后丢弃最终透明度低于 0.001 的像素。");

            if (remainingProperties.Count > 0)
            {
                DrawGroup("其他属性", "新增且尚未归类的 Shader 属性。");
                foreach (MaterialProperty property in properties)
                    if (remainingProperties.ContainsKey(property.name))
                        DrawReadOnlyProperty(property, property.displayName);
            }

            void DrawProperty(string name, string description)
            {
                if (!remainingProperties.TryGetValue(name, out MaterialProperty property)) return;
                DrawReadOnlyProperty(property, description);
                remainingProperties.Remove(name);
            }

            static void DrawGroup(string title, string description)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
                EditorGUILayout.LabelField(description, EditorStyles.wordWrappedMiniLabel);
            }
        }

        static void DrawReadOnlyProperty(MaterialProperty property, string description)
        {
            GUIContent label = new(property.name, $"{property.name}\n{description}");
            using var disabled = new EditorGUI.DisabledScope(true);
            if (property.hasMixedValue)
            {
                EditorGUILayout.LabelField(label, new GUIContent("多值"));
                return;
            }

            // 直接显示属性值，让逐渲染器属性也可见，并避免属性抽屉写入材质。
            switch (property.type)
            {
                case MaterialProperty.PropType.Texture:
                    EditorGUILayout.ObjectField(label, property.textureValue, typeof(Texture), false);
                    break;
                case MaterialProperty.PropType.Color:
                    EditorGUILayout.ColorField(label, property.colorValue, false, true,
                        (property.flags & MaterialProperty.PropFlags.HDR) != 0);
                    break;
                case MaterialProperty.PropType.Vector:
                    EditorGUILayout.Vector4Field(label, property.vectorValue);
                    break;
                case MaterialProperty.PropType.Int:
                    EditorGUILayout.IntField(label, property.intValue);
                    break;
                case MaterialProperty.PropType.Float:
                case MaterialProperty.PropType.Range:
                    EditorGUILayout.FloatField(label, property.floatValue);
                    break;
            }
        }
    }
}
