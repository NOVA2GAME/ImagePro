using System;
using UnityEditor;
using UnityEngine;

namespace Nova.IMGPro.Editor
{
    internal sealed class ImageProSharedStyleGUI : ShaderGUI
    {
        static readonly string[] CornerColorLabels = { "Top Left", "Top Right", "Bottom Left", "Bottom Right" };

        public override void OnGUI(MaterialEditor editor, MaterialProperty[] properties)
        {
            EditorGUI.BeginChangeCheck();
            MaterialProperty shapeProperty = FindProperty("_DrawShape", properties);
            DrawShape shape = DrawEnum(editor, shapeProperty, "Draw Shape", (DrawShape)(int)shapeProperty.floatValue);
            if (!shapeProperty.hasMixedValue)
            {
                switch (shape)
                {
                    case DrawShape.Circle:
                        bool fit = DrawToggle(editor, FindProperty("_CircleFitRadius", properties), "Fit To Rect");
                        using (new EditorGUI.DisabledScope(fit))
                            DrawFloat(editor, FindProperty("_CircleRadius", properties), "Radius");
                        break;
                    case DrawShape.Rectangle:
                        DrawVector(editor, FindProperty("_RectangleCornerRadius", properties), "Corner Radius", false);
                        break;
                    case DrawShape.Hexagon:
                        DrawVector(editor, FindProperty("_HexagonTipSize", properties), "Tip Size", true, 1);
                        DrawVector(editor, FindProperty("_HexagonTipRadius", properties), "Tip Radius", true, 1);
                        DrawVector(editor, FindProperty("_HexagonCornerRadius", properties), "Corner Radius", false, 1);
                        break;
                }
            }

            if (shape != DrawShape.None || shapeProperty.hasMixedValue)
            {
                DrawFloat(editor, FindProperty("_StrokeWidth", properties), "Stroke Width");
                DrawFloat(editor, FindProperty("_OutlineWidth", properties), "Outline Width");
                editor.ColorProperty(FindProperty("_OutlineColor", properties), "Outline Color");
                DrawFloat(editor, FindProperty("_FalloffDistance", properties), "Falloff");
            }

            EditorGUILayout.Space();
            MaterialProperty gradientEnabledProperty = FindProperty("_EnableGradient", properties);
            if (DrawToggle(editor, gradientEnabledProperty, "Gradient") && !gradientEnabledProperty.hasMixedValue)
                DrawGradient(editor, properties);

            if (!EditorGUI.EndChangeCheck()) return;
            foreach (UnityEngine.Object obj in editor.targets)
            {
                Material material = (Material)obj;
                ImagePro.NotifySharedMaterialChanged(material);
                EditorUtility.SetDirty(material);
            }
            SceneView.RepaintAll();
        }

        static void DrawGradient(MaterialEditor editor, MaterialProperty[] properties)
        {
            MaterialProperty typeProperty = FindProperty("_GradientType", properties);
            GradientType type = DrawEnum(editor, typeProperty, "Type", (GradientType)(int)typeProperty.floatValue);
            if (typeProperty.hasMixedValue) return;

            if (type == GradientType.Corner)
            {
                for (int i = 0; i < CornerColorLabels.Length; i++)
                    editor.ColorProperty(FindProperty("_CornerGradientColor" + i, properties), CornerColorLabels[i]);
                return;
            }

            Material source = (Material)editor.target;
            GradientEffect effect = new();
            effect.InitValuesFromMaterial(ref source);
            bool mixed = false;
            foreach (MaterialProperty property in properties)
            {
                if (property.name.StartsWith("_GradientColor", StringComparison.Ordinal)
                    || property.name.StartsWith("_GradientAlpha", StringComparison.Ordinal)
                    || property.name == "_GradientInterpolationType")
                    mixed |= property.hasMixedValue;
            }

            EditorGUI.showMixedValue = mixed;
            EditorGUI.BeginChangeCheck();
            Gradient gradient = EditorGUILayout.GradientField("Colors", effect.Gradient);
            if (EditorGUI.EndChangeCheck())
            {
                editor.RegisterPropertyChangeUndo("Gradient");
                foreach (UnityEngine.Object obj in editor.targets)
                {
                    Material material = (Material)obj;
                    GradientEffect current = new();
                    current.InitValuesFromMaterial(ref material);
                    current.Gradient = gradient;
                    current.ModifyMaterial(ref material);
                }
            }
            EditorGUI.showMixedValue = false;
            if (type == GradientType.Linear)
                editor.FloatProperty(FindProperty("_GradientRotation", properties), "Rotation");
        }

        static T DrawEnum<T>(MaterialEditor editor, MaterialProperty property, string label, T value) where T : struct, Enum
        {
            EditorGUI.showMixedValue = property.hasMixedValue;
            EditorGUI.BeginChangeCheck();
            T result = (T)EditorGUILayout.EnumPopup(label, value);
            if (EditorGUI.EndChangeCheck())
            {
                editor.RegisterPropertyChangeUndo(label);
                property.floatValue = Convert.ToInt32(result);
            }
            EditorGUI.showMixedValue = false;
            return result;
        }

        static bool DrawToggle(MaterialEditor editor, MaterialProperty property, string label)
        {
            EditorGUI.showMixedValue = property.hasMixedValue;
            EditorGUI.BeginChangeCheck();
            bool value = EditorGUILayout.Toggle(label, property.floatValue != 0);
            if (EditorGUI.EndChangeCheck())
            {
                editor.RegisterPropertyChangeUndo(label);
                property.floatValue = value ? 1 : 0;
            }
            EditorGUI.showMixedValue = false;
            return value;
        }

        static void DrawFloat(MaterialEditor editor, MaterialProperty property, string label)
        {
            EditorGUI.showMixedValue = property.hasMixedValue;
            EditorGUI.BeginChangeCheck();
            float value = EditorGUILayout.FloatField(label, property.floatValue);
            if (EditorGUI.EndChangeCheck())
            {
                editor.RegisterPropertyChangeUndo(label);
                property.floatValue = Mathf.Max(0, value);
            }
            EditorGUI.showMixedValue = false;
        }

        static void DrawVector(MaterialEditor editor, MaterialProperty property, string label, bool twoComponents, float minimum = 0)
        {
            EditorGUI.showMixedValue = property.hasMixedValue;
            EditorGUI.BeginChangeCheck();
            Vector4 value = twoComponents
                ? (Vector4)EditorGUILayout.Vector2Field(label, (Vector2)property.vectorValue)
                : EditorGUILayout.Vector4Field(label, property.vectorValue);
            if (EditorGUI.EndChangeCheck())
            {
                editor.RegisterPropertyChangeUndo(label);
                property.vectorValue = Vector4.Max(value, Vector4.one * minimum);
            }
            EditorGUI.showMixedValue = false;
        }
    }
}
