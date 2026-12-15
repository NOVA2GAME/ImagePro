using UnityEditor;
using UnityEngine;

namespace Nova.IMGPro.Editor
{
    [CustomPropertyDrawer(typeof(Circle))]
    internal class CirclePropertyDrawer : PropertyDrawer
    {
        static readonly string[] RadiusModes = { "Free", "Fit" };

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            Rect radiusRect = new(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            Rect toolbarRect = new(position.x + EditorGUIUtility.labelWidth,
                position.y + EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing,
                position.width - EditorGUIUtility.labelWidth, EditorGUIUtility.singleLineHeight);

            SerializedProperty fitRadius = property.FindPropertyRelative("m_FitRadius");
            bool fitCircle = fitRadius.boolValue;
            using (new EditorGUI.DisabledScope(fitCircle && !fitRadius.hasMultipleDifferentValues))
                EditorGUI.PropertyField(radiusRect, property.FindPropertyRelative("m_Radius"), new GUIContent("Radius"));

            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = fitRadius.hasMultipleDifferentValues;
            fitCircle = GUI.Toolbar(toolbarRect, fitCircle ? 1 : 0, RadiusModes) == 1;
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck())
            {
                fitRadius.boolValue = fitCircle;
            }
            EditorGUI.EndProperty();
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) =>
            EditorGUIUtility.singleLineHeight * 2 + EditorGUIUtility.standardVerticalSpacing;
    }
}
