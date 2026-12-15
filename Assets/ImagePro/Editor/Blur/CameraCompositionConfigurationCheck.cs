using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Nova.IMGPro.Editor
{
    internal static class CameraCompositionConfigurationCheck
    {
        public static void Check()
        {
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline)
            {
                Debug.LogWarning("相机合成配置检查：当前渲染管线不是 URP。");
                return;
            }

            // 只在编辑器读取序列化配置，不依赖上一帧运行时登记，也不修改 Renderer 的特性列表。
            SerializedObject pipelineSettings = new(pipeline);
            SerializedProperty rendererList = pipelineSettings.FindProperty("m_RendererDataList");
            SerializedProperty defaultRenderer = pipelineSettings.FindProperty("m_DefaultRendererIndex");
            if (rendererList == null || defaultRenderer == null)
            {
                Debug.LogWarning("相机合成配置检查：当前 URP 的 Renderer 序列化结构不受支持。", pipeline);
                return;
            }

            int checkedCameras = 0;
            int issues = 0;
            foreach (Camera camera in Object.FindObjectsOfType<Camera>(true))
            {
                if (camera.cameraType != CameraType.Game || !camera.gameObject.scene.IsValid()) continue;
                checkedCameras++;
                UniversalAdditionalCameraData data = camera.GetComponent<UniversalAdditionalCameraData>();
                if (!data)
                {
                    Debug.LogWarning($"相机 {camera.name}：缺少 UniversalAdditionalCameraData，请先完成 URP 相机配置。", camera);
                    issues++;
                    continue;
                }
                int index = -1;
                if (data)
                {
                    SerializedProperty rendererIndex = new SerializedObject(data).FindProperty("m_RendererIndex");
                    if (rendererIndex == null)
                    {
                        Debug.LogWarning($"相机 {camera.name}：无法读取 Renderer 选择。", camera);
                        issues++;
                        continue;
                    }
                    index = rendererIndex.intValue;
                }
                if (index < 0) index = defaultRenderer.intValue;
                ScriptableRendererData renderer = index >= 0 && index < rendererList.arraySize
                    ? rendererList.GetArrayElementAtIndex(index).objectReferenceValue as ScriptableRendererData : null;
                if (renderer is not UniversalRendererData)
                {
                    Debug.LogWarning($"相机 {camera.name}：Renderer 索引 {index} 缺失或不是 Universal Renderer。", camera);
                    issues++;
                    continue;
                }

                int total = 0;
                int active = 0;
                foreach (ScriptableRendererFeature item in renderer.rendererFeatures)
                    if (item is CameraCompositionFeature feature)
                    {
                        total++;
                        if (feature.isActive) active++;
                    }
                if (total != 1 || active != 1)
                {
                    Debug.LogWarning($"相机 {camera.name} / Renderer {renderer.name} 发现 {total} 个 CameraCompositionFeature，其中 {active} 个启用，不支持此配置。请只保留一个并保持启用，关闭功能请使用内部开关。", camera);
                    issues++;
                }
                if (!CameraLayerCompositionRuntime.Validate(camera, out string diagnostic))
                {
                    Debug.LogWarning($"Renderer {renderer.name}：{diagnostic}", camera);
                    issues++;
                }
                if (data && data.renderType == CameraRenderType.Base && data.cameraStack != null)
                    foreach (Camera overlay in data.cameraStack)
                        if (!overlay || !overlay.TryGetComponent(out UniversalAdditionalCameraData overlayData)
                            || overlayData.renderType != CameraRenderType.Overlay)
                        {
                            Debug.LogWarning($"相机 {camera.name}：Stack 包含空引用或非 Overlay 相机。", camera);
                            issues++;
                        }
            }
            Debug.Log($"相机合成配置检查完成：检查 {checkedCameras} 台相机，发现 {issues} 项问题。此检查不替代图形验收，也不会自动修改场景。", pipeline);
        }
    }
}
