using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UI;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Nova.IMGPro.Editor
{
    [CustomEditor(typeof(ImagePro), true)]
    [CanEditMultipleObjects]
    public class ImageProEditor : ImageEditor
    {
        static readonly GUIContent FillOriginLabel = new("Fill Origin");
        static readonly GUIContent[][] FillOrigins =
        {
            new GUIContent[] { new("Left"), new("Right") },
            new GUIContent[] { new("Bottom"), new("Top") },
            new GUIContent[] { new("BottomLeft"), new("TopLeft"), new("TopRight"), new("BottomRight") },
            new GUIContent[] { new("Bottom"), new("Left"), new("Top"), new("Right") },
            new GUIContent[] { new("Bottom"), new("Right"), new("Top"), new("Left") },
        };

        // 功能开关
        SerializedProperty spProceduralEnabled;
        SerializedProperty spBlurEnabled;
        SerializedProperty spImageBlending;

        // 图像配置
        SerializedProperty spImageType;
        SerializedProperty spFillCenter;
        SerializedProperty spPixelsPerUnitMultiplier;
        SerializedProperty spUseSpriteMesh;
        SerializedProperty spSprite;
        SerializedProperty spPreserveAspect;
        SerializedProperty spFillMethod;
        SerializedProperty spFillOrigin;
        SerializedProperty spFillAmount;
        SerializedProperty spFillClockwise;
        SerializedProperty spShape;
        SerializedProperty spStrokeWidth;
        SerializedProperty spOutlineWidth;
        SerializedProperty spOutlineColor;
        SerializedProperty spFalloffDistance;
        SerializedProperty spCircle;
        SerializedProperty spRectangle;
        SerializedProperty spHexagon;
        SerializedProperty spGradient;

        UnityEditor.Editor sharedMaterialEditor;
        readonly ImageProSharedStyleGUI sharedMaterialGUI = new();

        protected override void OnEnable()
        {
            base.OnEnable();

            spProceduralEnabled = serializedObject.FindProperty("m_ProceduralEnabled");
            spBlurEnabled = serializedObject.FindProperty("m_BlurEnabled");
            spImageBlending = serializedObject.FindProperty("imageBlending");

            spImageType = serializedObject.FindProperty("m_Type");
            spFillCenter = serializedObject.FindProperty("m_FillCenter");
            spPixelsPerUnitMultiplier = serializedObject.FindProperty("m_PixelsPerUnitMultiplier");
            spUseSpriteMesh = serializedObject.FindProperty("m_UseSpriteMesh");
            spSprite = serializedObject.FindProperty("m_Sprite");
            spPreserveAspect = serializedObject.FindProperty("m_PreserveAspect");
            spFillMethod = serializedObject.FindProperty("m_FillMethod");
            spFillOrigin = serializedObject.FindProperty("m_FillOrigin");
            spFillAmount = serializedObject.FindProperty("m_FillAmount");
            spFillClockwise = serializedObject.FindProperty("m_FillClockwise");
            spShape = serializedObject.FindProperty("m_DrawShape");
            spStrokeWidth = serializedObject.FindProperty("m_StrokeWidth");
            spOutlineWidth = serializedObject.FindProperty("m_OutlineWidth");
            spOutlineColor = serializedObject.FindProperty("m_OutlineColor");
            spFalloffDistance = serializedObject.FindProperty("m_FalloffDistance");
            spCircle = serializedObject.FindProperty("m_Circle");
            spRectangle = serializedObject.FindProperty("m_Rectangle");
            spHexagon = serializedObject.FindProperty("m_Hexagon");
            spGradient = serializedObject.FindProperty("m_GradientEffect");
        }

        protected override void OnDisable()
        {
            if (sharedMaterialEditor) DestroyImmediate(sharedMaterialEditor);
            base.OnDisable();
        }

        public override void OnInspectorGUI()
        {
            SynchronizeMaterialMode();
            serializedObject.Update();

            bool nativeImage = !spProceduralEnabled.hasMultipleDifferentValues && !spProceduralEnabled.boolValue;
            bool showMaterial = !spBlurEnabled.hasMultipleDifferentValues && !spBlurEnabled.boolValue;

            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(spSprite, new GUIContent("Source Image"));
            if (EditorGUI.EndChangeCheck())
            {
                foreach (Object obj in targets)
                    ((ImagePro)obj).DisableSpriteOptimizations();
            }

            EditorGUILayout.PropertyField(m_Color);
            if (showMaterial)
            {
                if (nativeImage) EditorGUILayout.PropertyField(m_Material);
                else if (!spProceduralEnabled.hasMultipleDifferentValues) ProceduralMaterialGUI();
            }
            RaycastControlsGUI();
            MaskableControlsGUI();
            ImageTypeGUI(nativeImage);
            NativeSizeButtonGUI();

            EditorGUILayout.Space();

            EditorGUILayout.BeginVertical("Box");

            FeatureToggleGUI(spBlurEnabled, "Blur UI", false);
            if (!spBlurEnabled.hasMultipleDifferentValues && spBlurEnabled.boolValue)
            {
                using (new EditorGUI.IndentLevelScope())
                {
                    bool anySupported = false;
                    bool anyWorldSpace = false;
                    foreach (Object obj in targets)
                    {
                        Canvas canvas = ((ImagePro)obj).canvas;
                        bool worldSpace = canvas && canvas.renderMode == RenderMode.WorldSpace;
                        anyWorldSpace |= worldSpace;
                        anySupported |= !worldSpace;
                    }

                    using (new EditorGUI.DisabledScope(!anySupported))
                        EditorGUILayout.PropertyField(spImageBlending, new GUIContent("Image Blending"));
                    if (anyWorldSpace)
                        EditorGUILayout.HelpBox("World Space Canvas 不支持 Blur UI，对应组件将按未启用模糊处理。", MessageType.Warning);
                }
            }

            EditorGUILayout.Space();
            FeatureToggleGUI(spProceduralEnabled, "Procedural UI", true);
            if (spProceduralEnabled.hasMultipleDifferentValues)
                EditorGUILayout.HelpBox("所选组件的程序化开关不同，统一开启后可编辑程序化样式。", MessageType.Info);
            else if (spProceduralEnabled.boolValue)
            {
                using (new EditorGUI.IndentLevelScope())
                    ProceduralGUI();
            }

            EditorGUILayout.EndVertical();

            if (serializedObject.ApplyModifiedProperties()) SynchronizeMaterialMode();
            FixShaderChannelGUI();
        }

        void FeatureToggleGUI(SerializedProperty property, string label, bool procedural)
        {
            Rect rect = EditorGUILayout.GetControlRect();
            GUIContent content = new(label);
            EditorGUI.BeginProperty(rect, content, property);
            EditorGUI.showMixedValue = property.hasMultipleDifferentValues;
            EditorGUI.BeginChangeCheck();
            bool enabled = EditorGUI.Toggle(rect, content, property.boolValue);
            bool changed = EditorGUI.EndChangeCheck();
            EditorGUI.showMixedValue = false;
            EditorGUI.EndProperty();
            if (!changed) return;

            // 先提交参数，再通过属性切换；离开共享模式时由组件保留材质上的最新样式。
            serializedObject.ApplyModifiedProperties();
            Undo.RecordObjects(targets, "Toggle ImagePro Feature");
            foreach (Object obj in targets)
            {
                ImagePro image = (ImagePro)obj;
                if (procedural) image.ProceduralEnabled = enabled;
                else image.BlurEnabled = enabled;
                EditorUtility.SetDirty(image);
                PrefabUtility.RecordPrefabInstancePropertyModifications(image);
            }

            SynchronizeMaterialMode();
            serializedObject.Update();
        }

        void ProceduralGUI()
        {
            bool anyShared = false;
            bool allShared = true;
            List<Object> materials = new();
            foreach (Object obj in targets)
            {
                ImagePro image = (ImagePro)obj;
                anyShared |= image.UsesSharedMaterial;
                allShared &= image.UsesSharedMaterial;
                if (image.SharedStyleMaterial && !materials.Contains(image.SharedStyleMaterial))
                    materials.Add(image.SharedStyleMaterial);
            }

            if (allShared)
            {
                CreateCachedEditor(materials.ToArray(), typeof(MaterialEditor), ref sharedMaterialEditor);
                MaterialEditor editor = (MaterialEditor)sharedMaterialEditor;
                sharedMaterialGUI.OnGUI(editor, MaterialEditor.GetMaterialProperties(editor.targets));
                return;
            }
            if (anyShared)
            {
                EditorGUILayout.HelpBox("所选组件同时使用共享材质和动态材质，请分别选择后编辑样式。", MessageType.Info);
                return;
            }

            EditorGUILayout.PropertyField(spShape, new GUIContent("Draw Shape"));
            if (!spShape.hasMultipleDifferentValues)
            {
                switch ((DrawShape)spShape.intValue)
                {
                    case DrawShape.Circle:
                        EditorGUILayout.PropertyField(spCircle);
                        break;
                    case DrawShape.Rectangle:
                        EditorGUILayout.PropertyField(spRectangle);
                        break;
                    case DrawShape.Hexagon:
                        EditorGUILayout.PropertyField(spHexagon);
                        break;
                }
            }

            if (spShape.hasMultipleDifferentValues || (DrawShape)spShape.intValue != DrawShape.None)
            {
                EditorGUILayout.PropertyField(spStrokeWidth, new GUIContent("Stroke Width"));
                EditorGUILayout.PropertyField(spOutlineWidth, new GUIContent("Outline Width"));
                EditorGUILayout.PropertyField(spOutlineColor, new GUIContent("Outline Color"));
                EditorGUILayout.PropertyField(spFalloffDistance, new GUIContent("Falloff"));
            }
            EditorGUILayout.PropertyField(spGradient);
        }

        void ImageTypeGUI(bool nativeImage)
        {
            EditorGUILayout.PropertyField(spImageType, new GUIContent("Image Type"));
            if (spImageType.hasMultipleDifferentValues)
            {
                SetShowNativeSize(false, true);
                return;
            }

            Image.Type imageType = (Image.Type)spImageType.intValue;
            bool hasSprite = !spSprite.hasMultipleDifferentValues && spSprite.objectReferenceValue != null;
            bool showNativeSize = hasSprite && (imageType == Image.Type.Simple || imageType == Image.Type.Filled);
            using (new EditorGUI.IndentLevelScope())
            {
                if (imageType == Image.Type.Filled)
                    FilledImageGUI();
                else if (imageType == Image.Type.Sliced || imageType == Image.Type.Tiled)
                    SlicedTiledImageGUI(imageType);

                if (showNativeSize)
                {
                    if (nativeImage && imageType == Image.Type.Simple) EditorGUILayout.PropertyField(spUseSpriteMesh);
                    EditorGUILayout.PropertyField(spPreserveAspect);
                }
            }
            SetShowNativeSize(showNativeSize, true);
        }

        void SlicedTiledImageGUI(Image.Type imageType)
        {
            bool allHaveBorders = true;
            bool anySpriteWithoutBorder = false;
            bool anyTiledTextureNeedsOptimization = false;
            foreach (Object obj in targets)
            {
                Image image = (Image)obj;
                if (image.hasBorder) continue;

                allHaveBorders = false;
                Sprite sprite = image.overrideSprite;
                if (!sprite) continue;

                anySpriteWithoutBorder = true;
                anyTiledTextureNeedsOptimization |= sprite.packed || (sprite.texture && sprite.texture.wrapMode != TextureWrapMode.Repeat);
            }

            if (allHaveBorders) EditorGUILayout.PropertyField(spFillCenter);
            EditorGUILayout.PropertyField(spPixelsPerUnitMultiplier);
            if (imageType == Image.Type.Sliced && anySpriteWithoutBorder)
                EditorGUILayout.HelpBox("所选 Sprite 中有未设置 Border 的图片，绘制时会使用普通网格。", MessageType.Warning);
            else if (imageType == Image.Type.Tiled && anyTiledTextureNeedsOptimization)
                EditorGUILayout.HelpBox("无 Border 的 Sprite 使用未打包且 Wrap Mode 为 Repeat 的纹理时，平铺效率更高。", MessageType.Warning);
        }

        void FilledImageGUI()
        {
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(spFillMethod);
            if (EditorGUI.EndChangeCheck()) spFillOrigin.intValue = 0;

            if (!spFillMethod.hasMultipleDifferentValues)
            {
                int method = spFillMethod.enumValueIndex;
                if (method >= 0 && method < FillOrigins.Length)
                {
                    Rect originRect = EditorGUILayout.GetControlRect();
                    EditorGUI.BeginProperty(originRect, FillOriginLabel, spFillOrigin);
                    EditorGUI.showMixedValue = spFillOrigin.hasMultipleDifferentValues;
                    EditorGUI.BeginChangeCheck();
                    int origin = EditorGUI.Popup(originRect, FillOriginLabel, spFillOrigin.intValue, FillOrigins[method]);
                    if (EditorGUI.EndChangeCheck()) spFillOrigin.intValue = origin;
                    EditorGUI.showMixedValue = false;
                    EditorGUI.EndProperty();
                }
            }

            bool anyDriven = false;
            foreach (Object obj in targets)
            {
                RectTransform rect = ((ImagePro)obj).rectTransform;
                anyDriven |= (rect.drivenByObject as Slider)?.fillRect == rect;
            }
            if (anyDriven)
                EditorGUILayout.HelpBox("The Fill amount property is driven by Slider.", MessageType.None);
            using (new EditorGUI.DisabledScope(anyDriven))
                EditorGUILayout.PropertyField(spFillAmount);

            if (!spFillMethod.hasMultipleDifferentValues && spFillMethod.enumValueIndex > (int)Image.FillMethod.Vertical)
                EditorGUILayout.PropertyField(spFillClockwise, new GUIContent("Clockwise"));
        }

        void ProceduralMaterialGUI()
        {
            Rect rect = EditorGUILayout.GetControlRect();
            Rect fieldRect = new(rect.x, rect.y, rect.width - 60, rect.height);
            EditorGUI.BeginProperty(fieldRect, new GUIContent("Material"), m_Material);
            EditorGUI.showMixedValue = m_Material.hasMultipleDifferentValues;
            EditorGUI.BeginChangeCheck();
            Material selected = (Material)EditorGUI.ObjectField(fieldRect, "Material",
                m_Material.objectReferenceValue, typeof(Material), false);
            bool changed = EditorGUI.EndChangeCheck();
            EditorGUI.showMixedValue = false;
            EditorGUI.EndProperty();
            if (changed)
            {
                if (selected && (!selected.shader || selected.shader.name != ShaderNames.ImagePro))
                    Debug.LogWarning("共享模式仅接受 ImagePro 着色器材质。", target);
                else
                {
                    serializedObject.ApplyModifiedProperties();
                    AssignProceduralMaterial(selected);
                    serializedObject.Update();
                }
            }

            using (new EditorGUI.DisabledScope(m_Material.objectReferenceValue != null || m_Material.hasMultipleDifferentValues))
            {
                if (GUI.Button(new Rect(rect.xMax - 55, rect.y, 55, rect.height), "Create"))
                {
                    serializedObject.ApplyModifiedProperties();
                    Material created = ((ImagePro)target).CreateMaterialAssetFromComponentSettings();
                    if (created) AssignProceduralMaterial(created);
                    serializedObject.Update();
                }
            }

            Material assigned = m_Material.objectReferenceValue as Material;
            if (!m_Material.hasMultipleDifferentValues && assigned && (!assigned.shader || assigned.shader.name != ShaderNames.ImagePro))
                EditorGUILayout.HelpBox("当前材质不支持程序化图像，正在使用动态材质。可指定 ImagePro 材质，或清空后创建。", MessageType.Info);
        }

        void AssignProceduralMaterial(Material material)
        {
            Undo.RecordObjects(targets, "Assign ImagePro Material");
            foreach (Object obj in targets)
            {
                ImagePro image = (ImagePro)obj;
                // 清空前先脱离共享模式，保留材质上的最新样式作为动态参数。
                image.MaterialMode = MaterialMode.Dynamic;
                image.material = material;
                image.MaterialMode = material ? MaterialMode.Shared : MaterialMode.Dynamic;
                EditorUtility.SetDirty(image);
                PrefabUtility.RecordPrefabInstancePropertyModifications(image);
            }
        }

        void SynchronizeMaterialMode()
        {
            foreach (Object obj in targets)
            {
                ImagePro image = (ImagePro)obj;
                if (!image.ProceduralEnabled) continue;
                if (image.BlurEnabled && (!image.canvas || image.canvas.renderMode != RenderMode.WorldSpace)) continue;

                SerializedObject component = new(image);
                Material assigned = component.FindProperty("m_Material").objectReferenceValue as Material;
                MaterialMode mode = assigned && assigned.shader && assigned.shader.name == ShaderNames.ImagePro
                    ? MaterialMode.Shared : MaterialMode.Dynamic;
                if (image.MaterialMode == mode) continue;
                Undo.RecordObject(image, "Synchronize ImagePro Material Mode");
                image.MaterialMode = mode;
                EditorUtility.SetDirty(image);
                PrefabUtility.RecordPrefabInstancePropertyModifications(image);
            }
        }

        void FixShaderChannelGUI()
        {
            // 多选可能跨 Canvas；同一 Canvas 合并需求，只补齐实际启用功能使用的通道。
            Dictionary<Canvas, AdditionalCanvasShaderChannels> missingChannels = new();
            foreach (Object obj in targets)
            {
                ImagePro image = (ImagePro)obj;
                Canvas canvas = image.canvas;
                if (!canvas) continue;

                AdditionalCanvasShaderChannels required = AdditionalCanvasShaderChannels.None;
                if (image.ProceduralEnabled)
                    required |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2;
                if (image.BlurEnabled && canvas.renderMode != RenderMode.WorldSpace)
                    required |= AdditionalCanvasShaderChannels.TexCoord3;
                AdditionalCanvasShaderChannels missing = required & ~canvas.additionalShaderChannels;
                if (missing == AdditionalCanvasShaderChannels.None) continue;

                missingChannels.TryGetValue(canvas, out AdditionalCanvasShaderChannels previous);
                missingChannels[canvas] = previous | missing;
            }
            if (missingChannels.Count == 0) return;

            EditorGUILayout.HelpBox("父 Canvas 缺少 ImagePro 所需的 Additional Shader Channels。", MessageType.Error);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (!GUILayout.Button("Fix", GUILayout.Width(100))) return;
                foreach (KeyValuePair<Canvas, AdditionalCanvasShaderChannels> entry in missingChannels)
                {
                    Undo.RecordObject(entry.Key, "Fix ImagePro Shader Channels");
                    entry.Key.additionalShaderChannels |= entry.Value;
                    EditorUtility.SetDirty(entry.Key);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(entry.Key);
                }
            }
        }
    }
}
