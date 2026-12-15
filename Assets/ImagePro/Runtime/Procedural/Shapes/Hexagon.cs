using System;
using UnityEngine;

namespace Nova.IMGPro
{
    /// <summary>
    /// 具有一组平行且等长对边的六边形。
    /// 以矩形为基础，将左右两边分别从中点向外拉出，
    /// 形成左右两个三角形尖端。
    /// </summary>
    [Serializable]
    public struct Hexagon : IMPUIComponent
    {
        static readonly int spHexagonTipSizes = Shader.PropertyToID("_HexagonTipSize");
        static readonly int spHexagonTipRadius = Shader.PropertyToID("_HexagonTipRadius");
        static readonly int spHexagonRectCornerRadius = Shader.PropertyToID("_HexagonCornerRadius");

        [SerializeField] Vector4 m_CornerRadius;
        [SerializeField] bool m_UniformCornerRadius;
        [SerializeField] Vector2 m_TipSize;
        [SerializeField] bool m_UniformTipSize;
        [SerializeField] Vector2 m_TipRadius;
        [SerializeField] bool m_UniformTipRadius;

        /// <summary>
        /// 两个尖端的尺寸，即突出矩形部分的三角形尺寸。
        /// <para>x => 左侧尖端，y => 右侧尖端</para>
        /// </summary>
        public Vector2 TipSize
        {
            get => m_TipSize;
            set
            {
                m_TipSize = Vector2.Max(value, Vector2.one);
                if (ShouldModifySharedMat)
                {
                    SharedMat.SetVector(spHexagonTipSizes, m_TipSize);
                }
                OnComponentSettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// 两个尖端的圆角半径。
        /// <para>x => 左侧尖端圆角，y => 右侧尖端圆角</para>
        /// </summary>
        public Vector2 TipRadius
        {
            get => m_TipRadius;
            set
            {
                m_TipRadius = Vector2.Max(value, Vector2.one);
                if (ShouldModifySharedMat)
                {
                    SharedMat.SetVector(spHexagonTipRadius, m_TipRadius);
                }
                OnComponentSettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// <para>矩形部分四个角的圆角半径，
        /// 从左下角开始按逆时针顺序排列。</para>
        /// <para>x => 左下角，y => 右下角</para>
        /// <para>z => 右上角，w => 左上角</para>
        /// </summary>
        public Vector4 CornerRadius
        {
            get => m_CornerRadius;
            set
            {
                m_CornerRadius = Vector4.Max(value, Vector4.one);
                if (ShouldModifySharedMat)
                {
                    SharedMat.SetVector(spHexagonRectCornerRadius, m_CornerRadius);
                }
                OnComponentSettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public Material SharedMat { get; set; }
        public bool ShouldModifySharedMat { get; set; }
        public RectTransform RectTransform { get; set; }

        public void Init(Material sharedMat, Material renderMat, RectTransform rectTransform)
        {
            SharedMat = sharedMat;
            ShouldModifySharedMat = sharedMat && sharedMat == renderMat;
            RectTransform = rectTransform;

            // 绑定组件不写入共享材质，只有显式参数编辑才修改资产。
            m_TipRadius = Vector2.Max(m_TipRadius, Vector2.one);
            m_TipSize = Vector2.Max(m_TipSize, Vector2.one);
        }

        public event EventHandler OnComponentSettingsChanged;

        public void OnValidate()
        {
            CornerRadius = m_CornerRadius;
            TipSize = m_TipSize;
            TipRadius = m_TipRadius;
        }

        public void InitValuesFromMaterial(ref Material material)
        {
            m_CornerRadius = material.GetVector(spHexagonRectCornerRadius);
            m_TipRadius = material.GetVector(spHexagonTipRadius);
            m_TipSize = material.GetVector(spHexagonTipSizes);
        }

        public void ModifyMaterial(ref Material material, params object[] otherProperties)
        {
            material.SetVector(spHexagonTipSizes, m_TipSize);
            material.SetVector(spHexagonTipRadius, m_TipRadius);
            material.SetVector(spHexagonRectCornerRadius, m_CornerRadius);
        }
    }
}
