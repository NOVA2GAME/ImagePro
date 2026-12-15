using System;
using UnityEngine;

namespace Nova.IMGPro
{
    /// <summary>
    /// 基础圆形。
    /// </summary>
    [Serializable]
    public struct Circle : IMPUIComponent
    {
        static readonly int spRadius = Shader.PropertyToID("_CircleRadius");
        static readonly int spFitRadius = Shader.PropertyToID("_CircleFitRadius");

        [SerializeField] float m_Radius;
        [SerializeField] bool m_FitRadius;

        /// <summary>
        /// 圆的半径，启用 FitToRect 时不生效。
        /// </summary>
        public float Radius
        {
            get => m_Radius;
            set
            {
                m_Radius = Mathf.Max(value, 0f);
                if (ShouldModifySharedMat)
                {
                    SharedMat.SetFloat(spRadius, m_Radius);
                }
                OnComponentSettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// 使圆形适配 RectTransform 的尺寸。
        /// </summary>
        public bool FitToRect
        {
            get => m_FitRadius;
            set
            {
                m_FitRadius = value;
                if (ShouldModifySharedMat)
                {
                    SharedMat.SetInt(spFitRadius, m_FitRadius ? 1 : 0);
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
            Radius = m_Radius;
            FitToRect = m_FitRadius;
        }

        public void InitValuesFromMaterial(ref Material material)
        {
            m_Radius = material.GetFloat(spRadius);
            m_FitRadius = material.GetInt(spFitRadius) == 1;
        }

        public void ModifyMaterial(ref Material material, params object[] otherProperties)
        {
            material.SetFloat(spRadius, m_Radius);
            material.SetInt(spFitRadius, m_FitRadius ? 1 : 0);
        }
    }
}
