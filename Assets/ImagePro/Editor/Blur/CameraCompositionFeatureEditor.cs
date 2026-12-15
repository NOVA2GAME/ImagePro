using UnityEditor;

namespace Nova.IMGPro.Editor
{
    [CustomEditor(typeof(CameraCompositionFeature))]
    [CanEditMultipleObjects]
    internal sealed class CameraCompositionFeatureEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            SerializedProperty blur = serializedObject.FindProperty("EnableUIBlur");
            EditorGUILayout.PropertyField(blur);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("ProvideBackground"));
            if (blur.boolValue || blur.hasMultipleDifferentValues)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("Iterations"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("Radius"));
            }
            EditorGUILayout.HelpBox("两个开关均关闭时不入队插件渲染 Pass。UI Blur 可使用前序已发布背景，也可从当前相机自身画面开始。Provide Background 仅对 Base 生效。", MessageType.Info);
            serializedObject.ApplyModifiedProperties();
        }
    }
}
