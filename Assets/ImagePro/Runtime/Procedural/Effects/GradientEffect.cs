using System;
using UnityEngine;

namespace Nova.IMGPro
{
    /// <summary>
    /// 图像的渐变叠加效果。
    /// </summary>
    [Serializable]
    public struct GradientEffect : IMPUIComponent
    {
        // 材质参数
        static readonly int spGradientType = Shader.PropertyToID("_GradientType");
        static readonly int spGradientColorsLength = Shader.PropertyToID("_GradientColorLength");
        static readonly int spGradientAlphasLength = Shader.PropertyToID("_GradientAlphaLength");
        static readonly int spGradientInterpolationType = Shader.PropertyToID("_GradientInterpolationType");
        static readonly int spEnableGradient = Shader.PropertyToID("_EnableGradient");
        static readonly int spGradientRotation = Shader.PropertyToID("_GradientRotation");

        // 序列化配置
        [SerializeField] bool m_Enabled;
        [SerializeField] GradientType m_GradientType;
        [SerializeField] Gradient m_Gradient;
        [SerializeField] Color[] m_CornerGradientColors;
        [SerializeField] float m_Rotation;

        /// <summary>
        /// 启用或禁用渐变叠加。
        /// </summary>
        public bool Enabled
        {
            get => m_Enabled;
            set
            {
                m_Enabled = value;
                if (ShouldModifySharedMat)
                {
                    SharedMat.SetInt(spEnableGradient, m_Enabled ? 1 : 0);
                }
                OnComponentSettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// 渐变类型：线性渐变、径向渐变或四角渐变。
        /// </summary>
        public GradientType GradientType
        {
            get => m_GradientType;
            set
            {
                m_GradientType = value;
                if (ShouldModifySharedMat)
                {
                    SharedMat.SetInt(spGradientType, (int)m_GradientType);
                }
                OnComponentSettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// 渐变的旋转角度，仅对线性渐变生效。
        /// </summary>
        public float Rotation
        {
            get => m_Rotation;
            set
            {
                m_Rotation = value;
                if (ShouldModifySharedMat)
                {
                    SharedMat.SetFloat(spGradientRotation, m_Rotation);
                }
                OnComponentSettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public Gradient Gradient
        {
            get
            {
                EnsureGradient();
                return m_Gradient;
            }
            set
            {
                m_Gradient = value ?? new Gradient();
                if (ShouldModifySharedMat) WriteGradientKeys(SharedMat);
                OnComponentSettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// 四角渐变使用的四个颜色。
        /// <para>[0] => 左上角，[1] => 右上角</para>
        /// <para>[2] => 左下角，[3] => 右下角</para>
        /// </summary>
        public Color[] CornerGradientColors
        {
            get
            {
                EnsureCornerGradientColors();
                return m_CornerGradientColors;
            }
            set
            {
                EnsureCornerGradientColors();

                if (value != null)
                {
                    for (int i = 0; i < value.Length && i < 4; i++)
                    {
                        m_CornerGradientColors[i] = value[i];
                    }
                }

                if (ShouldModifySharedMat)
                {
                    for (int i = 0; i < m_CornerGradientColors.Length; i++)
                    {
                        SharedMat.SetColor("_CornerGradientColor" + i, m_CornerGradientColors[i]);
                    }
                }
                OnComponentSettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        // 组件绑定
        public Material SharedMat { get; set; }
        public bool ShouldModifySharedMat { get; set; }
        public RectTransform RectTransform { get; set; }

        public void Init(Material sharedMat, Material renderMat, RectTransform rectTransform)
        {
            SharedMat = sharedMat;
            ShouldModifySharedMat = sharedMat && sharedMat == renderMat;
            RectTransform = rectTransform;

            EnsureCornerGradientColors();
            EnsureGradient();
        }

        public event EventHandler OnComponentSettingsChanged;

        public void OnValidate()
        {
            EnsureCornerGradientColors();
            EnsureGradient();
            Enabled = m_Enabled;
            GradientType = m_GradientType;
            Gradient = m_Gradient;
            CornerGradientColors = m_CornerGradientColors;
            Rotation = m_Rotation;
        }

        void EnsureCornerGradientColors()
        {
            if (m_CornerGradientColors != null && m_CornerGradientColors.Length == 4) return;

            m_CornerGradientColors = new Color[4];
            for (int i = 0; i < 4; i++)
            {
                m_CornerGradientColors[i] = Color.white;
            }
        }

        void EnsureGradient()
        {
            m_Gradient ??= new Gradient();
        }

        public void InitValuesFromMaterial(ref Material material)
        {
            m_Enabled = material.GetInt(spEnableGradient) == 1;
            m_GradientType = (GradientType)material.GetInt(spGradientType);
            m_Rotation = material.GetFloat(spGradientRotation);
            int colorLength = Mathf.Clamp(material.GetInt(spGradientColorsLength), 0, 8);
            int alphaLength = Mathf.Clamp(material.GetInt(spGradientAlphasLength), 0, 8);
            Gradient gradient = new();
            GradientColorKey[] colorKeys = new GradientColorKey[colorLength];
            GradientAlphaKey[] alphaKeys = new GradientAlphaKey[alphaLength];
            for (int i = 0; i < colorLength; i++)
            {
                Color colorValue = material.GetColor("_GradientColor" + i);
                colorKeys[i].color = new Color(colorValue.r, colorValue.g, colorValue.b);
                colorKeys[i].time = colorValue.a;
            }

            if (colorLength > 0) gradient.colorKeys = colorKeys;
            for (int i = 0; i < alphaLength; i++)
            {
                Color alphaValue = material.GetColor("_GradientAlpha" + i);
                alphaKeys[i].alpha = alphaValue.r;
                alphaKeys[i].time = alphaValue.g;
            }

            if (alphaLength > 0) gradient.alphaKeys = alphaKeys;
            gradient.mode = (GradientMode)material.GetInt(spGradientInterpolationType);
            m_Gradient = gradient;

            m_CornerGradientColors = new Color[4];
            for (int i = 0; i < m_CornerGradientColors.Length; i++)
                m_CornerGradientColors[i] = material.GetColor("_CornerGradientColor" + i);
        }

        public void ModifyMaterial(ref Material material, params object[] otherProperties)
        {
            EnsureCornerGradientColors();
            EnsureGradient();
            material.SetInt(spEnableGradient, m_Enabled ? 1 : 0);
            material.SetInt(spGradientType, (int)m_GradientType);
            material.DisableKeyword("GRADIENT_LINEAR");
            material.DisableKeyword("GRADIENT_RADIAL");
            material.DisableKeyword("GRADIENT_CORNER");
            if (m_Enabled)
            {
                switch (m_GradientType)
                {
                    case GradientType.Linear:
                        material.EnableKeyword("GRADIENT_LINEAR");
                        break;
                    case GradientType.Radial:
                        material.EnableKeyword("GRADIENT_RADIAL");
                        break;
                    case GradientType.Corner:
                        material.EnableKeyword("GRADIENT_CORNER");
                        break;
                    default:
                        throw new ArgumentOutOfRangeException();
                }
            }

            // 所有渐变配置均保存到材质，关闭效果或切换类型时不丢失另一种渐变的数据。
            for (int i = 0; i < m_CornerGradientColors.Length; i++)
                material.SetColor("_CornerGradientColor" + i, m_CornerGradientColors[i]);
            material.SetFloat(spGradientRotation, m_Rotation);
            WriteGradientKeys(material);
        }

        void WriteGradientKeys(Material material)
        {
            // Unity 返回关键点数组的副本，每次上传只读取一次；未使用的槽位也要清空。
            GradientColorKey[] colors = m_Gradient.colorKeys;
            GradientAlphaKey[] alphas = m_Gradient.alphaKeys;
            material.SetInt(spGradientColorsLength, colors.Length);
            material.SetInt(spGradientAlphasLength, alphas.Length);
            material.SetInt(spGradientInterpolationType, (int)m_Gradient.mode);
            for (int i = 0; i < 8; i++)
            {
                material.SetColor("_GradientColor" + i, i < colors.Length
                    ? new Color(colors[i].color.r, colors[i].color.g, colors[i].color.b, colors[i].time) : Color.clear);
                material.SetColor("_GradientAlpha" + i, i < alphas.Length
                    ? new Color(alphas[i].alpha, alphas[i].time, 0, 0) : Color.clear);
            }
        }
    }
}
