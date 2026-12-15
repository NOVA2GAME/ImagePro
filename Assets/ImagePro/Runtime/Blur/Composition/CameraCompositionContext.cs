using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Nova.IMGPro
{
    // 配置由公开的剔除前回调登记，不访问 Renderer 的内部 Feature 列表。
    internal static class CameraCompositionContext
    {
        static readonly Dictionary<ScriptableRenderer, CameraCompositionFeature> features = new();
        static readonly List<ScriptableRenderer> removed = new();
        static readonly HashSet<Camera> deferredOverlays = new();
        static Camera currentBase;
        static Camera registeredCamera;
        static List<Camera> contextCameras;

        // URP 在 BeginContextRendering 之后原地排序此列表；剔除前读取即可沿用其实际顺序。
        internal static void SetContextCameras(List<Camera> cameras) => contextCameras = cameras;

        internal static bool IsLastScreenStack(Camera camera)
        {
            Camera baseCamera = GetBaseCamera(camera);
            // 局部颜色目标只覆盖 Base 的视口，屏幕 Overlay Canvas 交给 URP 按整屏绘制。
            if (!baseCamera || baseCamera.targetTexture || baseCamera.rect != new Rect(0, 0, 1, 1) || contextCameras == null) return false;
            for (int i = contextCameras.Count - 1; i >= 0; i--)
            {
                Camera candidate = contextCameras[i];
                if (!candidate || !candidate.isActiveAndEnabled || candidate.cameraType != CameraType.Game
                    || candidate.targetTexture || candidate.targetDisplay != baseCamera.targetDisplay
                    || candidate.TryGetComponent(out UniversalAdditionalCameraData data) && data.renderType != CameraRenderType.Base) continue;
                return candidate == baseCamera;
            }
            return false;
        }

        internal static void ResetContext()
        {
            currentBase = null;
            registeredCamera = null;
            contextCameras = null;
            deferredOverlays.Clear();
        }

        internal static void DeferOverlayReplay(Camera camera) => deferredOverlays.Add(camera);
        internal static bool IsOverlayReplayDeferred(Camera camera) => deferredOverlays.Contains(camera);

        internal static void ClearFeatures() => features.Clear();

        internal static (int Display, RenderTexture Target) GetOutputKey(Camera camera)
        {
            // targetTexture 存在时 URP 不向显示器输出，相同 RT 必须归入同一条链。
            return (camera.targetTexture ? -1 : camera.targetDisplay, camera.targetTexture);
        }

        internal static void BeginCamera(Camera camera)
        {
            registeredCamera = null;
            if (camera && camera.cameraType == CameraType.Game
                && (!camera.TryGetComponent(out UniversalAdditionalCameraData data) || data.renderType == CameraRenderType.Base))
                currentBase = camera;
        }

        internal static bool Register(ScriptableRenderer renderer, Camera camera, CameraCompositionFeature feature)
        {
            if (registeredCamera == camera)
            {
                CameraLayerCompositionRuntime.Report($"相机 {camera.name} 的 Renderer 启用了多个 CameraCompositionFeature，不支持此配置。请只保留一个并保持启用。");
                return false;
            }
            registeredCamera = camera;
            features[renderer] = feature;
            return true;
        }

        internal static bool IsRegistered(Camera camera) => registeredCamera == camera;

        internal static void ForgetCameraRenderer(Camera camera)
        {
            if (!camera.TryGetComponent(out UniversalAdditionalCameraData data)) return;
            ScriptableRenderer renderer = data.scriptableRenderer;
            if (renderer != null) features.Remove(renderer);
        }

        internal static void Unregister(CameraCompositionFeature feature)
        {
            removed.Clear();
            foreach (var entry in features)
                if (!entry.Value || entry.Value == feature) removed.Add(entry.Key);
            foreach (ScriptableRenderer renderer in removed) features.Remove(renderer);
        }

        internal static CameraCompositionFeature FindForCamera(Camera camera)
        {
            if (!camera || GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset) return null;
            if (!camera.TryGetComponent(out UniversalAdditionalCameraData data)) return null;
            ScriptableRenderer renderer = data.scriptableRenderer;
            return renderer != null && features.TryGetValue(renderer, out CameraCompositionFeature feature)
                && feature && feature.isActive ? feature : null;
        }

        internal static Camera GetBaseCamera(Camera camera)
        {
            if (!camera) return null;
            if (!camera.TryGetComponent(out UniversalAdditionalCameraData data)) return null;
            if (data.renderType == CameraRenderType.Base) return camera;
            // 同一个 Overlay 可被多个 Stack 引用，所属 Base 必须取本次执行上下文。
            return currentBase && currentBase.TryGetComponent(out UniversalAdditionalCameraData baseData)
                && baseData.renderType == CameraRenderType.Base && baseData.cameraStack?.Contains(camera) == true ? currentBase : null;
        }

        internal static void EnsureTexture(ref RenderTexture texture, RenderTextureDescriptor descriptor, string name, bool depth = false)
        {
            descriptor.msaaSamples = 1;
            descriptor.bindMS = false;
            descriptor.depthBufferBits = depth ? 24 : 0;
            descriptor.useMipMap = descriptor.autoGenerateMips = false;
            descriptor.useDynamicScale = false;
            // Unity 创建纹理时会规范化描述符的内部标记，不能用整个结构体相等判断复用。
            if (texture && texture.IsCreated())
            {
                RenderTextureDescriptor actual = texture.descriptor;
                if (actual.width == descriptor.width && actual.height == descriptor.height
                    && actual.volumeDepth == descriptor.volumeDepth && actual.dimension == descriptor.dimension
                    && actual.graphicsFormat == descriptor.graphicsFormat && actual.depthStencilFormat == descriptor.depthStencilFormat
                    && actual.msaaSamples == descriptor.msaaSamples && actual.enableRandomWrite == descriptor.enableRandomWrite
                    && actual.vrUsage == descriptor.vrUsage && actual.memoryless == descriptor.memoryless) return;
            }
            ReleaseTexture(ref texture);
            texture = new RenderTexture(descriptor)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.Create();
        }

        internal static void ReleaseTexture(ref RenderTexture texture)
        {
            if (!texture) return;
            texture.Release();
            UIBlurCompositionResources.Destroy(texture);
            texture = null;
        }
    }
}
