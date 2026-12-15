using UnityEditor;
using UnityEngine;

namespace Nova.IMGPro.Editor
{
    [CustomPropertyDrawer(typeof(GradientEffect))]
    internal class GradeintEffectPropertyDrawer : PropertyDrawer
    {
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            SerializedProperty enabled = property.FindPropertyRelative("m_Enabled");
            SerializedProperty gradientType = property.FindPropertyRelative("m_GradientType");
            Rect line = position;
            line.height = EditorGUIUtility.singleLineHeight;
            float rowHeight = EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;

            // 各字段分别提交，切换总开关时保留多选对象原有的渐变类型。
            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = enabled.hasMultipleDifferentValues;
            bool gradientEnabled = EditorGUI.Toggle(line, "Gradient", enabled.boolValue);
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck()) enabled.boolValue = gradientEnabled;
            if (!gradientEnabled)
            {
                EditorGUI.EndProperty();
                return;
            }

            line.y += rowHeight;
            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = gradientType.hasMultipleDifferentValues;
            GradientType type = (GradientType)EditorGUI.EnumPopup(line, "Type", (GradientType)gradientType.enumValueIndex);
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck()) gradientType.enumValueIndex = (int)type;
            if (gradientType.hasMultipleDifferentValues)
            {
                EditorGUI.EndProperty();
                return;
            }

            line.y += rowHeight;
            if (type == GradientType.Corner)
            {
                SerializedProperty cornerColors = property.FindPropertyRelative("m_CornerGradientColors");
                if (cornerColors.arraySize != 4) cornerColors.arraySize = 4;

                float colorWidth = line.width / 2f - 5f;
                Rect colorRect = new(line.x, line.y, colorWidth, line.height);
                EditorGUI.PropertyField(colorRect, cornerColors.GetArrayElementAtIndex(0), GUIContent.none);
                colorRect.x += colorWidth + 10;
                EditorGUI.PropertyField(colorRect, cornerColors.GetArrayElementAtIndex(1), GUIContent.none);
                colorRect.x = line.x;
                colorRect.y += rowHeight;
                EditorGUI.PropertyField(colorRect, cornerColors.GetArrayElementAtIndex(2), GUIContent.none);
                colorRect.x += colorWidth + 10;
                EditorGUI.PropertyField(colorRect, cornerColors.GetArrayElementAtIndex(3), GUIContent.none);
            }
            else
            {
                EditorGUI.PropertyField(line, property.FindPropertyRelative("m_Gradient"), false);
                if (type == GradientType.Linear)
                {
                    line.y += rowHeight;
                    EditorGUI.PropertyField(line, property.FindPropertyRelative("m_Rotation"), new GUIContent("Rotation"));
                }
            }
            EditorGUI.EndProperty();
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            int rows = 1;
            if (property.FindPropertyRelative("m_Enabled").boolValue)
            {
                SerializedProperty type = property.FindPropertyRelative("m_GradientType");
                rows = type.enumValueIndex == (int)GradientType.Radial ? 3 : 4;
                if (type.hasMultipleDifferentValues) rows = 2;
            }
            return EditorGUIUtility.singleLineHeight * rows + EditorGUIUtility.standardVerticalSpacing * (rows - 1);
        }
    }
}
