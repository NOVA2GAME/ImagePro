using System;
using UnityEngine;

namespace Nova.IMGPro
{
    /// <summary>
    /// 基础矩形，宽高与 RectTransform 一致。
    /// </summary>
    [Serializable]
    public struct Rectangle : IMPUIComponent
    {
        static readonly int spRectangleCornerRadius = Shader.PropertyToID("_RectangleCornerRadius");

        [SerializeField] Vector4 m_CornerRadius;
#if UNITY_EDITOR
        [SerializeField] bool m_UniformCornerRadius;
#endif

        /// <summary>
        /// <para>四个角的圆角半径，从左下角开始按逆时针顺序排列。</para>
        /// <para>x => 左下角，y => 右下角</para>
        /// <para>z => 右上角，w => 左上角</para>
        /// </summary>
        public Vector4 CornerRadius
        {
            get => m_CornerRadius;
            set
            {
                m_CornerRadius = Vector4.Max(value, Vector4.zero);
                if (ShouldModifySharedMat)
                {
                    SharedMat.SetVector(spRectangleCornerRadius, m_CornerRadius);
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
        }

        public event EventHandler OnComponentSettingsChanged;

        public void OnValidate()
        {
            CornerRadius = m_CornerRadius;
        }

        public void InitValuesFromMaterial(ref Material material)
        {
            m_CornerRadius = material.GetVector(spRectangleCornerRadius);
        }

        public void ModifyMaterial(ref Material material, params object[] otherProperties)
        {
            material.SetVector(spRectangleCornerRadius, Vector4.Max(m_CornerRadius, Vector4.zero));
        }
    }
}
