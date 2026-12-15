using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Nova.IMGPro
{
    [AddComponentMenu("UI/ImagePro")]
    public class ImagePro : Image, IMeshModifier
    {
        public const string ImageProShaderName = ShaderNames.ImagePro;

        static readonly int SpDrawShape = Shader.PropertyToID("_DrawShape");
        static readonly int SpStrokeWidth = Shader.PropertyToID("_StrokeWidth");
        static readonly int SpOutlineWidth = Shader.PropertyToID("_OutlineWidth");
        static readonly int SpOutlineColor = Shader.PropertyToID("_OutlineColor");
        static readonly int SpFalloffDistance = Shader.PropertyToID("_FalloffDistance");

        [SerializeField] bool m_ProceduralEnabled;
        [SerializeField] bool m_BlurEnabled;

        [SerializeField, Range(0, 1)] float imageBlending = 0.4f;

        [SerializeField] DrawShape m_DrawShape = DrawShape.None;
        [SerializeField] MaterialMode m_MaterialMode;

        [SerializeField] float m_StrokeWidth;
        [SerializeField] float m_OutlineWidth;
        [SerializeField] Color m_OutlineColor = Color.black;
        [SerializeField] float m_FalloffDistance = 0.5f;
        [SerializeField] Rectangle m_Rectangle = new();
        [SerializeField] Circle m_Circle = new();
        [SerializeField] Hexagon m_Hexagon = new();

        [SerializeField] GradientEffect m_GradientEffect = new();

        Material dynamicMaterial;
        bool componentChangesListening;
        static readonly HashSet<ImagePro> activeImages = new();

        // 合成仅支持屏幕 Canvas；World Space 保留配置，但按未启用模糊处理。
        bool BlurEnabledForCurrentCanvas => m_BlurEnabled && (!canvas || canvas.renderMode != RenderMode.WorldSpace);

        bool UsesCustomMaterial => m_ProceduralEnabled || BlurEnabledForCurrentCanvas;

        internal bool UsesSharedMaterial => m_ProceduralEnabled && !BlurEnabledForCurrentCanvas
            && m_MaterialMode == MaterialMode.Shared && m_Material && m_Material.shader.name == ImageProShaderName;

        internal Material SharedStyleMaterial => UsesSharedMaterial ? m_Material : null;

        Sprite ActiveSprite => overrideSprite != null ? overrideSprite : sprite;

        Material DynamicMaterial
        {
            get
            {
                if (dynamicMaterial == null)
                {
                    Shader shader = Shader.Find(ImageProShaderName);
                    dynamicMaterial = shader != null ? new Material(shader) : new Material(base.defaultMaterial);
                    dynamicMaterial.name += " [Dynamic]";
                    dynamicMaterial.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild | HideFlags.NotEditable;
                }
#if UNITY_EDITOR
                else
                {
                    // 脚本重载后可能复用旧实例，补上只读标记并保留其他标记。
                    HideFlags flags = dynamicMaterial.hideFlags;
                    if ((flags & HideFlags.NotEditable) == 0)
                        dynamicMaterial.hideFlags = flags | HideFlags.NotEditable;
                }
#endif

                return dynamicMaterial;
            }
        }

        public bool ProceduralEnabled
        {
            get => m_ProceduralEnabled;
            set
            {
                if (m_ProceduralEnabled == value) return;

                if (UsesSharedMaterial) InitValuesFromSharedMaterial();
                m_ProceduralEnabled = value;
                if (m_ProceduralEnabled)
                {
                    InitializeComponents();
                    FixAdditionalShaderChannelsInCanvas();
                }

                base.SetAllDirty();
            }
        }

        public bool BlurEnabled
        {
            get => m_BlurEnabled;
            set
            {
                if (m_BlurEnabled == value) return;

                if (UsesSharedMaterial) InitValuesFromSharedMaterial();
                m_BlurEnabled = value;
                if (BlurEnabledForCurrentCanvas)
                {
                    m_MaterialMode = MaterialMode.Dynamic;
                }

                UpdateBlurState();
                FixAdditionalShaderChannelsInCanvas();
                base.SetAllDirty();
            }
        }

        public float ImageBlending
        {
            get => imageBlending;
            set
            {
                float blending = Mathf.Clamp01(value);
                if (imageBlending == blending) return;

                imageBlending = blending;
                base.SetVerticesDirty();
            }
        }

        public DrawShape DrawShape
        {
            get => NormalizeDrawShape(UsesSharedMaterial ? (DrawShape)m_Material.GetInt(SpDrawShape) : m_DrawShape);
            set
            {
                m_DrawShape = NormalizeDrawShape(value);
                if (UsesSharedMaterial)
                {
                    m_Material.SetInt(SpDrawShape, (int)m_DrawShape);
                    NotifySharedMaterialChanged(m_Material);
                }

                base.SetMaterialDirty();
            }
        }

        public float StrokeWidth
        {
            get => UsesSharedMaterial ? m_Material.GetFloat(SpStrokeWidth) : m_StrokeWidth;
            set
            {
                m_StrokeWidth = Mathf.Max(value, 0f);
                if (UsesSharedMaterial)
                {
                    m_Material.SetFloat(SpStrokeWidth, m_StrokeWidth);
                    NotifySharedMaterialChanged(m_Material);
                }

                base.SetMaterialDirty();
            }
        }

        public float OutlineWidth
        {
            get => UsesSharedMaterial ? m_Material.GetFloat(SpOutlineWidth) : m_OutlineWidth;
            set
            {
                m_OutlineWidth = Mathf.Max(value, 0f);
                if (UsesSharedMaterial)
                {
                    m_Material.SetFloat(SpOutlineWidth, m_OutlineWidth);
                    NotifySharedMaterialChanged(m_Material);
                }

                base.SetMaterialDirty();
            }
        }

        public Color OutlineColor
        {
            get => UsesSharedMaterial ? m_Material.GetColor(SpOutlineColor) : m_OutlineColor;
            set
            {
                m_OutlineColor = value;
                if (UsesSharedMaterial)
                {
                    m_Material.SetColor(SpOutlineColor, m_OutlineColor);
                    NotifySharedMaterialChanged(m_Material);
                }

                base.SetMaterialDirty();
            }
        }

        public float FalloffDistance
        {
            get => UsesSharedMaterial ? m_Material.GetFloat(SpFalloffDistance) : m_FalloffDistance;
            set
            {
                m_FalloffDistance = Mathf.Max(value, 0f);
                if (UsesSharedMaterial)
                {
                    m_Material.SetFloat(SpFalloffDistance, m_FalloffDistance);
                    NotifySharedMaterialChanged(m_Material);
                }

                base.SetMaterialDirty();
            }
        }

        public MaterialMode MaterialMode
        {
            get => BlurEnabledForCurrentCanvas ? MaterialMode.Dynamic : m_MaterialMode;
            set
            {
                if (BlurEnabledForCurrentCanvas)
                {
                    value = MaterialMode.Dynamic;
                }

                if (m_MaterialMode == value) return;

                if (UsesSharedMaterial) InitValuesFromSharedMaterial();
                m_MaterialMode = value;

                InitializeComponents();
                base.SetMaterialDirty();
            }
        }

        public override Material material
        {
            get
            {
                if (!UsesCustomMaterial)
                {
                    return base.material;
                }

                if (UsesSharedMaterial)
                {
                    ProceduralMaterial.UpdateKeywords(m_Material);
                    return m_Material;
                }

                return DynamicMaterial;
            }
            set
            {
                if (!UsesCustomMaterial)
                {
                    base.material = value;
                    return;
                }

                m_Material = value;

                if (UsesSharedMaterial)
                {
                    InitValuesFromSharedMaterial();
                }

                InitializeComponents();
                base.SetMaterialDirty();
            }
        }

        public Rectangle Rectangle
        {
            get => ReadComponent(ref m_Rectangle);
            set => ReplaceComponent(ref m_Rectangle, value);
        }

        public Circle Circle
        {
            get => ReadComponent(ref m_Circle);
            set => ReplaceComponent(ref m_Circle, value);
        }

        public Hexagon Hexagon
        {
            get => ReadComponent(ref m_Hexagon);
            set => ReplaceComponent(ref m_Hexagon, value);
        }

        public GradientEffect GradientEffect
        {
            get => ReadComponent(ref m_GradientEffect);
            set => ReplaceComponent(ref m_GradientEffect, value);
        }

        protected override void Awake()
        {
            base.Awake();
            InitializeComponents();
            FixAdditionalShaderChannelsInCanvas();
            ListenToComponentChanges(true);
            base.SetAllDirty();
        }


        protected override void OnEnable()
        {
            base.OnEnable();
            activeImages.Add(this);
            InitializeComponents();
            ListenToComponentChanges(true);
            UpdateBlurState();
            base.SetVerticesDirty();
            base.SetMaterialDirty();
        }

        protected override void OnDisable()
        {
            activeImages.Remove(this);
            if (UIBlurComposition.Active) UIBlurComposition.Active.ReleasePanel(this);
            base.SetVerticesDirty();
            base.OnDisable();
        }

        protected override void OnDestroy()
        {
            activeImages.Remove(this);
            ListenToComponentChanges(false);
            if (UIBlurComposition.Active) UIBlurComposition.Active.ReleasePanel(this);
            DestroyDynamicMaterial();
            base.OnDestroy();
        }

        protected override void OnTransformParentChanged()
        {
            base.OnTransformParentChanged();
            UpdateBlurState();
            FixAdditionalShaderChannelsInCanvas();
        }

        protected override void OnCanvasHierarchyChanged()
        {
            base.OnCanvasHierarchyChanged();
            UpdateBlurState();
            FixAdditionalShaderChannelsInCanvas();
        }

        protected override void OnRectTransformDimensionsChange()
        {
            base.OnRectTransformDimensionsChange();
            base.SetMaterialDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            if (!m_ProceduralEnabled)
            {
                base.OnPopulateMesh(vh);
                return;
            }

            switch (type)
            {
                case Type.Filled:
                    ImageProHelper.GenerateFilledSprite(vh, preserveAspect, canvas, rectTransform, ActiveSprite, color,
                        fillMethod, fillAmount, fillOrigin, fillClockwise);
                    break;
                case Type.Sliced:
                case Type.Tiled:
                    base.OnPopulateMesh(vh);

                    // 原生网格保留九宫格、平铺及 Fill Center 的覆盖范围，UV0 仍用于采样 Sprite。
                    // UV1 按完整控件区域归一化，UV2 在所有顶点上传递相同尺寸，
                    // 避免每个分块重复圆角、描边和渐变；零尺寸使用 0，防止除零。
                    Rect rect = GetPixelAdjustedRect();
                    UIVertex vertex = default;
                    for (int i = 0; i < vh.currentVertCount; i++)
                    {
                        vh.PopulateUIVertex(ref vertex, i);
                        vertex.uv1 = new Vector2(rect.width == 0 ? 0 : (vertex.position.x - rect.x) / rect.width,
                            rect.height == 0 ? 0 : (vertex.position.y - rect.y) / rect.height);
                        vertex.uv2 = rect.size;
                        vh.SetUIVertex(vertex, i);
                    }
                    break;
                case Type.Simple:
                default:
                    ImageProHelper.GenerateSimpleSprite(vh, preserveAspect, canvas, rectTransform, ActiveSprite, color);
                    break;
            }
        }

        protected override void OnDidApplyAnimationProperties()
        {
            base.OnDidApplyAnimationProperties();
            base.SetVerticesDirty();
        }

        public void ModifyMesh(Mesh mesh)
        {
            if (!BlurEnabledForCurrentCanvas) return;

            using VertexHelper vertexHelper = new(mesh);
            ModifyMesh(vertexHelper);
            vertexHelper.FillMesh(mesh);
        }

        public void ModifyMesh(VertexHelper verts)
        {
            if (!BlurEnabledForCurrentCanvas) return;

            UIVertex vertex = default;
            for (int i = 0; i < verts.currentVertCount; i++)
            {
                verts.PopulateUIVertex(ref vertex, i);
                vertex.uv3 = new Vector2(imageBlending, 0);
                verts.SetUIVertex(vertex, i);
            }
        }

        public override Material GetModifiedMaterial(Material baseMaterial)
        {
            if (!UsesCustomMaterial)
            {
                return base.GetModifiedMaterial(baseMaterial);
            }

            Material mat = base.GetModifiedMaterial(baseMaterial);
            if (UsesSharedMaterial)
            {
                ProceduralMaterial.UpdateKeywords(m_Material);
                ProceduralMaterial.CopyToStencilMaterial(m_Material, mat);
                return mat;
            }
            ApplyProceduralMaterialProperties(mat);
            return mat;
        }

        void ApplyProceduralMaterialProperties(Material mat)
        {
            mat.DisableKeyword("BLUR");
            mat.DisableKeyword("CIRCLE");
            mat.DisableKeyword("RECTANGLE");
            mat.DisableKeyword("HEXAGON");
            mat.DisableKeyword("STROKE");
            mat.DisableKeyword("OUTLINED");
            mat.DisableKeyword("OUTLINED_STROKE");
            mat.DisableKeyword("ROUNDED_CORNERS");
            mat.DisableKeyword("GRADIENT_LINEAR");
            mat.DisableKeyword("GRADIENT_CORNER");
            mat.DisableKeyword("GRADIENT_RADIAL");

            if (!m_ProceduralEnabled)
            {
                return;
            }

            DrawShape drawShape = DrawShape;
            if (drawShape != DrawShape.None)
            {
                mat.SetFloat(SpOutlineWidth, m_OutlineWidth);
                mat.SetFloat(SpStrokeWidth, m_StrokeWidth);
                mat.SetColor(SpOutlineColor, OutlineColor);
                mat.SetFloat(SpFalloffDistance, FalloffDistance);

                if (m_StrokeWidth > 0 && m_OutlineWidth > 0)
                {
                    mat.EnableKeyword("OUTLINED_STROKE");
                }
                else if (m_StrokeWidth > 0)
                {
                    mat.EnableKeyword("STROKE");
                }
                else if (m_OutlineWidth > 0)
                {
                    mat.EnableKeyword("OUTLINED");
                }
            }

            m_Circle.ModifyMaterial(ref mat);
            m_Rectangle.ModifyMaterial(ref mat);
            m_Hexagon.ModifyMaterial(ref mat);
            m_GradientEffect.ModifyMaterial(ref mat);

            switch (drawShape)
            {
                case DrawShape.Circle:
                    mat.EnableKeyword("CIRCLE");
                    break;
                case DrawShape.Rectangle:
                    mat.EnableKeyword("RECTANGLE");
                    break;
                case DrawShape.Hexagon:
                    mat.EnableKeyword("HEXAGON");
                    break;
            }

            mat.SetInt(SpDrawShape, (int)drawShape);
        }

        internal void InitValuesFromSharedMaterial()
        {
            if (m_Material == null) return;

            Material mat = m_Material;
            m_DrawShape = NormalizeDrawShape((DrawShape)mat.GetInt(SpDrawShape));
            m_StrokeWidth = mat.GetFloat(SpStrokeWidth);
            m_FalloffDistance = mat.GetFloat(SpFalloffDistance);
            m_OutlineWidth = mat.GetFloat(SpOutlineWidth);
            m_OutlineColor = mat.GetColor(SpOutlineColor);

            m_Circle.InitValuesFromMaterial(ref mat);
            m_Rectangle.InitValuesFromMaterial(ref mat);
            m_Hexagon.InitValuesFromMaterial(ref mat);
            m_GradientEffect.InitValuesFromMaterial(ref mat);
        }

#if UNITY_EDITOR
        internal Material CreateMaterialAssetFromComponentSettings()
        {
            string path = EditorUtility.SaveFilePanelInProject("Create Material for ImagePro", "IMGProMaterial", "mat", "Choose location");
            if (string.IsNullOrEmpty(path)) return null;

            Material matAsset = CreateMaterialFromComponentSettings();
            AssetDatabase.CreateAsset(matAsset, path);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return matAsset;
        }

        internal Material CreateMaterialFromComponentSettings()
        {
            Shader shader = Shader.Find(ImageProShaderName);
            if (!shader) throw new InvalidOperationException($"缺少着色器：{ImageProShaderName}");

            // 导出基础材质，不携带当前层级的模板状态，也不进入 UGUI 的临时材质缓存。
            if (UsesSharedMaterial) return new Material(m_Material);
            Material material = new(shader);
            ApplyProceduralMaterialProperties(material);
            return material;
        }

        protected override void Reset()
        {
            base.Reset();
            InitializeComponents();
        }

        protected override void OnValidate()
        {
            if (BlurEnabledForCurrentCanvas)
            {
                if (m_MaterialMode == MaterialMode.Shared) InitValuesFromSharedMaterial();
                m_MaterialMode = MaterialMode.Dynamic;
            }

            imageBlending = Mathf.Clamp01(imageBlending);
            if (UsesSharedMaterial)
            {
                // Inspector、反序列化及布局校验不能将组件缓存反写到共享材质。
                InitializeComponents();
                FixAdditionalShaderChannelsInCanvas();
                base.OnValidate();
                base.SetAllDirty();
                return;
            }
            DrawShape = m_DrawShape;
            StrokeWidth = m_StrokeWidth;
            OutlineWidth = m_OutlineWidth;
            OutlineColor = m_OutlineColor;
            FalloffDistance = m_FalloffDistance;

            // 子组件校验会通过属性写材质，先同步本次切换后的共享写入权限。
            InitializeComponents();
            m_Circle.OnValidate();
            m_Rectangle.OnValidate();
            m_Hexagon.OnValidate();
            m_GradientEffect.OnValidate();

            UpdateBlurState();
            base.OnValidate();
            base.SetAllDirty();
        }
#else
        void Reset()
        {
            InitializeComponents();
        }
#endif

        static DrawShape NormalizeDrawShape(DrawShape shape) =>
            shape is DrawShape.Circle or DrawShape.Rectangle or DrawShape.Hexagon ? shape : DrawShape.None;

        void ReplaceComponent<T>(ref T component, T value) where T : struct, IMPUIComponent
        {
            component.OnComponentSettingsChanged -= OnComponentSettingsChanged;
            component = value;

            // 结构体副本可能携带本组件的订阅；赋回时先移除，避免重复通知。
            component.OnComponentSettingsChanged -= OnComponentSettingsChanged;
            component.SharedMat = m_Material;
            component.ShouldModifySharedMat = false;
            component.RectTransform = rectTransform;
            if (UsesSharedMaterial)
            {
                component.ModifyMaterial(ref m_Material);
                NotifySharedMaterialChanged(m_Material);
            }
            if (m_ProceduralEnabled)
            {
                component.Init(m_Material, material, rectTransform);
            }

            if (componentChangesListening)
            {
                component.OnComponentSettingsChanged += OnComponentSettingsChanged;
            }

            SetMaterialDirty();
        }

        void ListenToComponentChanges(bool toggle)
        {
            if (toggle == componentChangesListening) return;

            componentChangesListening = toggle;
            if (toggle)
            {
                m_Circle.OnComponentSettingsChanged += OnComponentSettingsChanged;
                m_Rectangle.OnComponentSettingsChanged += OnComponentSettingsChanged;
                m_Hexagon.OnComponentSettingsChanged += OnComponentSettingsChanged;
                m_GradientEffect.OnComponentSettingsChanged += OnComponentSettingsChanged;
            }
            else
            {
                m_Circle.OnComponentSettingsChanged -= OnComponentSettingsChanged;
                m_Rectangle.OnComponentSettingsChanged -= OnComponentSettingsChanged;
                m_Hexagon.OnComponentSettingsChanged -= OnComponentSettingsChanged;
                m_GradientEffect.OnComponentSettingsChanged -= OnComponentSettingsChanged;
            }
        }

        void OnComponentSettingsChanged(object sender, EventArgs e)
        {
            if (UsesSharedMaterial) NotifySharedMaterialChanged(m_Material);
            base.SetMaterialDirty();
        }

        T ReadComponent<T>(ref T component) where T : struct, IMPUIComponent
        {
            if (UsesSharedMaterial) component.InitValuesFromMaterial(ref m_Material);
            component.SharedMat = m_Material;
            component.ShouldModifySharedMat = UsesSharedMaterial;
            component.RectTransform = rectTransform;
            return component;
        }

        internal static void NotifySharedMaterialChanged(Material material)
        {
            if (!material || material.shader.name != ImageProShaderName) return;
            ProceduralMaterial.UpdateKeywords(material);
            foreach (ImagePro image in activeImages)
            {
                if (!image || image.SharedStyleMaterial != material) continue;
                // 普通图元复用共享材质；Mask 自身的写入及 POP 材质也必须更新样式。
                if (image.TryGetComponent(out Mask mask) && mask.IsActive())
                {
                    ProceduralMaterial.CopyToStencilMaterial(material, mask.GetModifiedMaterial(material));
                    for (int i = 0; i < image.canvasRenderer.popMaterialCount; i++)
                        ProceduralMaterial.CopyToStencilMaterial(material, image.canvasRenderer.GetPopMaterial(i));
                }
                image.SetMaterialDirty();
            }
        }

        internal static void RefreshSharedMaterials()
        {
            HashSet<Material> materials = new();
            foreach (ImagePro image in activeImages)
                if (image && image.UsesSharedMaterial) materials.Add(image.m_Material);
            foreach (Material material in materials) NotifySharedMaterialChanged(material);
        }

        void DestroyDynamicMaterial()
        {
            if (dynamicMaterial == null) return;

            if (Application.isPlaying)
            {
                Destroy(dynamicMaterial);
            }
            else
            {
                DestroyImmediate(dynamicMaterial);
            }

            dynamicMaterial = null;
        }

        void InitializeComponents()
        {
            m_Circle.ShouldModifySharedMat = false;
            m_Rectangle.ShouldModifySharedMat = false;
            m_Hexagon.ShouldModifySharedMat = false;
            m_GradientEffect.ShouldModifySharedMat = false;
            if (!m_ProceduralEnabled) return;

            if (UsesSharedMaterial) InitValuesFromSharedMaterial();

            Material renderMaterial = material;
            m_Circle.Init(m_Material, renderMaterial, rectTransform);
            m_Rectangle.Init(m_Material, renderMaterial, rectTransform);
            m_Hexagon.Init(m_Material, renderMaterial, rectTransform);
            m_GradientEffect.Init(m_Material, renderMaterial, rectTransform);
        }

        void FixAdditionalShaderChannelsInCanvas()
        {
            if (!UsesCustomMaterial || canvas == null) return;

            AdditionalCanvasShaderChannels additionalShaderChannels = canvas.additionalShaderChannels;
            if (m_ProceduralEnabled)
            {
                additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1;
                additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord2;
            }

            if (BlurEnabledForCurrentCanvas)
            {
                additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord3;
            }

            canvas.additionalShaderChannels = additionalShaderChannels;
        }

        void UpdateBlurState()
        {
            // 模糊开关和 Canvas 模式都可能改变实际渲染材质，避免继续改写旧共享材质。
            if (m_ProceduralEnabled && m_Circle.ShouldModifySharedMat != (material == m_Material))
                InitializeComponents();

            if ((!BlurEnabledForCurrentCanvas || !isActiveAndEnabled) && UIBlurComposition.Active)
            {
                UIBlurComposition.Active.ReleasePanel(this);
            }

            base.SetMaterialDirty();
        }

    }
}
