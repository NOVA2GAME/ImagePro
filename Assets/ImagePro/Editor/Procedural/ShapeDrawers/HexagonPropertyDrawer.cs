using UnityEditor;
using UnityEngine;

namespace Nova.IMGPro.Editor
{
    [CustomPropertyDrawer(typeof(Hexagon))]
    internal class HexagonPropertyDrawer : PropertyDrawer
    {
        static readonly string[] RadiusModes = { "Free", "Uniform" };
        static readonly GUIContent[] TopCornerLabels = { new("W"), new("Z") };
        static readonly GUIContent[] BottomCornerLabels = { new("X"), new("Y") };

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            SerializedProperty cornerRadius = property.FindPropertyRelative("m_CornerRadius");
            SerializedProperty uniformCornerRadius = property.FindPropertyRelative("m_UniformCornerRadius");
            SerializedProperty tipSize = property.FindPropertyRelative("m_TipSize");
            SerializedProperty uniformTipSize = property.FindPropertyRelative("m_UniformTipSize");
            SerializedProperty tipRadius = property.FindPropertyRelative("m_TipRadius");
            SerializedProperty uniformTipRadius = property.FindPropertyRelative("m_UniformTipRadius");

            Rect line = position;
            line.height = EditorGUIUtility.singleLineHeight;
            float rowHeight = EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;

            // ===== 四角半径 =====
            MPEditorUtility.CornerRadiusModeGUI(line, ref uniformCornerRadius, RadiusModes);
            line.y += rowHeight;
            Vector4 radiusValue = cornerRadius.vector4Value;
            float uniformRadius = radiusValue.x;
            float[] topCorners = { radiusValue.w, radiusValue.z };
            float[] bottomCorners = { radiusValue.x, radiusValue.y };
            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = cornerRadius.hasMultipleDifferentValues;
            if (uniformCornerRadius.boolValue)
                uniformRadius = EditorGUI.FloatField(line, "Uniform Radius", uniformRadius);
            else
            {
                EditorGUI.MultiFloatField(line, TopCornerLabels, topCorners);
                line.y += rowHeight;
                EditorGUI.MultiFloatField(line, BottomCornerLabels, bottomCorners);
            }
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck())
                cornerRadius.vector4Value = uniformCornerRadius.boolValue
                    ? Vector4.one * uniformRadius
                    : new Vector4(bottomCorners[0], bottomCorners[1], topCorners[1], topCorners[0]);

            // ===== 尖端尺寸 =====
            line.y += rowHeight;
            MPEditorUtility.CornerRadiusModeGUI(line, ref uniformTipSize, RadiusModes, "Tip Size");
            line.y += rowHeight;
            Vector2 tipSizeValue = tipSize.vector2Value;
            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = tipSize.hasMultipleDifferentValues;
            if (uniformTipSize.boolValue)
                tipSizeValue = Vector2.one * EditorGUI.FloatField(line, "Uniform Size", tipSizeValue.x);
            else
                tipSizeValue = EditorGUI.Vector2Field(line, string.Empty, tipSizeValue);
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck()) tipSize.vector2Value = tipSizeValue;

            // ===== 尖端圆角 =====
            line.y += rowHeight;
            MPEditorUtility.CornerRadiusModeGUI(line, ref uniformTipRadius, RadiusModes, "Tip Radius");
            line.y += rowHeight;
            Vector2 tipRadiusValue = tipRadius.vector2Value;
            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = tipRadius.hasMultipleDifferentValues;
            if (uniformTipRadius.boolValue)
                tipRadiusValue = Vector2.one * EditorGUI.FloatField(line, "Uniform Radius", tipRadiusValue.x);
            else
                tipRadiusValue = EditorGUI.Vector2Field(line, string.Empty, tipRadiusValue);
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck()) tipRadius.vector2Value = tipRadiusValue;
            EditorGUI.EndProperty();
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            int rows = property.FindPropertyRelative("m_UniformCornerRadius").boolValue ? 6 : 7;
            return EditorGUIUtility.singleLineHeight * rows + EditorGUIUtility.standardVerticalSpacing * (rows - 1);
        }
    }
}
