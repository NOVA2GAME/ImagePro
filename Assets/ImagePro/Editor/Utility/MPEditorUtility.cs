using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace Nova.IMGPro.Editor
{
    internal static class MPEditorUtility
    {
        [MenuItem("GameObject/UI/ImagePro")]
        public static void AddImageProObject()
        {
            GameObject go = new() { name = "ImagePro" };
            Transform parent;
            if (Selection.activeGameObject && Selection.activeGameObject.GetComponentInParent<Canvas>())
                parent = Selection.activeGameObject.transform;
            else
            {
                StageHandle stage = StageUtility.GetCurrentStageHandle();
                Canvas canvas = stage.FindComponentOfType<Canvas>();
                if (!canvas)
                {
                    EditorApplication.ExecuteMenuItem("GameObject/UI/Canvas");
                    canvas = stage.FindComponentOfType<Canvas>();
                }
                canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1
                    | AdditionalCanvasShaderChannels.TexCoord2 | AdditionalCanvasShaderChannels.TexCoord3;
                parent = canvas.transform;
            }
            go.transform.SetParent(parent, false);
            go.AddComponent<ImagePro>();
            Selection.activeGameObject = go;

            Undo.RegisterCreatedObjectUndo(go, "ImagePro Created");
            EditorUtility.SetDirty(go);
        }

        [MenuItem("CONTEXT/Image/Replace with ImagePro")]
        public static void ReplaceWithImagePro(MenuCommand command)
        {
            if (command.context is ImagePro) return;

            Image image = (Image)command.context;
            GameObject go = image.gameObject;
            string imageData = EditorJsonUtility.ToJson(image);

            Undo.RegisterCompleteObjectUndo(go, "Replace with ImagePro");
            Undo.DestroyObjectImmediate(image);
            ImagePro imagePro = Undo.AddComponent<ImagePro>(go);
            Undo.RecordObject(imagePro, "Replace with ImagePro");
            EditorJsonUtility.FromJsonOverwrite(imageData, imagePro);

            SerializedObject serializedImagePro = new SerializedObject(imagePro);
            serializedImagePro.FindProperty("m_ProceduralEnabled").boolValue = false;
            serializedImagePro.FindProperty("m_BlurEnabled").boolValue = false;
            serializedImagePro.ApplyModifiedProperties();

            EditorUtility.SetDirty(go);
            EditorUtility.SetDirty(imagePro);
        }

        public static void CornerRadiusModeGUI(Rect rect, ref SerializedProperty property, string[] toolBarHeading,
            string label = "Corner Radius")
        {
            bool boolValue = property.boolValue;
            Rect labelRect = new(rect.x, rect.y, EditorGUIUtility.labelWidth, rect.height);
            Rect toolBarRect = new(rect.x + EditorGUIUtility.labelWidth, rect.y,
                rect.width - EditorGUIUtility.labelWidth, rect.height);

            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = property.hasMultipleDifferentValues;
            EditorGUI.LabelField(labelRect, label);
            boolValue = GUI.Toolbar(toolBarRect, boolValue ? 1 : 0, toolBarHeading) == 1;
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck())
            {
                property.boolValue = boolValue;
            }
        }
    }
}

