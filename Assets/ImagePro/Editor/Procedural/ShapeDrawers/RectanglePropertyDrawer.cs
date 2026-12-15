using UnityEditor;
using UnityEngine;

namespace Nova.IMGPro.Editor
{
    [CustomPropertyDrawer(typeof(Rectangle))]
    internal class RectanglePropertyDrawer : PropertyDrawer
    {
        static readonly string[] RadiusModes = { "Free", "Uniform" };
        static readonly GUIContent[] TopCornerLabels = { new("W"), new("Z") };
        static readonly GUIContent[] BottomCornerLabels = { new("X"), new("Y") };

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            Rect labelRect = new(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            Rect radiusRect = new(position.x,
                position.y + EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing,
                position.width, EditorGUIUtility.singleLineHeight);

            SerializedProperty uniform = property.FindPropertyRelative("m_UniformCornerRadius");
            SerializedProperty radius = property.FindPropertyRelative("m_CornerRadius");
            MPEditorUtility.CornerRadiusModeGUI(labelRect, ref uniform, RadiusModes);

            Vector4 radiusValue = radius.vector4Value;
            float uniformRadius = radiusValue.x;
            float[] topCorners = { radiusValue.w, radiusValue.z };
            float[] bottomCorners = { radiusValue.x, radiusValue.y };

            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = radius.hasMultipleDifferentValues;
            if (uniform.boolValue)
                uniformRadius = EditorGUI.FloatField(radiusRect, "Uniform Radius", uniformRadius);
            else
            {
                EditorGUI.MultiFloatField(radiusRect, TopCornerLabels, topCorners);
                radiusRect.y += EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
                EditorGUI.MultiFloatField(radiusRect, BottomCornerLabels, bottomCorners);
            }
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck())
                radius.vector4Value = uniform.boolValue
                    ? Vector4.one * uniformRadius
                    : new Vector4(bottomCorners[0], bottomCorners[1], topCorners[1], topCorners[0]);
            EditorGUI.EndProperty();
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            int rows = property.FindPropertyRelative("m_UniformCornerRadius").boolValue ? 2 : 3;
            return EditorGUIUtility.singleLineHeight * rows + EditorGUIUtility.standardVerticalSpacing * (rows - 1);
        }
    }
}
