using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Nova.IMGPro.CompositionLab
{
    sealed class ReplayValidationEnvironment : IDisposable
    {
        readonly CanvasReplayProbe probe;
        readonly Camera camera;
        readonly CameraCompositionFeature feature;
        readonly int uiLayer;
        readonly int cullingMask;
        readonly Color backgroundColor;
        readonly CameraClearFlags clearFlags;
        readonly Vector3 cameraPosition;
        readonly Quaternion cameraRotation;
        readonly bool orthographic;
        readonly float orthographicSize;
        readonly float fieldOfView;
        readonly RenderMode canvasMode;
        readonly Camera canvasCamera;
        readonly float planeDistance;
        readonly UIBlurCompositionRenderer.ProbeMode probeMode;
        readonly bool probeEnabled;
        readonly Dictionary<GameObject, int> layers = new();
        readonly List<ShaderTagId> shaderTags = new()
        {
            new ShaderTagId("SRPDefaultUnlit"), new ShaderTagId("UniversalForward"), new ShaderTagId("UniversalForwardOnly")
        };
        readonly List<Material> materials = new();
        GameObject sceneMarkers;
        bool disposed;

        public bool OverrideEnabled
        {
            get => feature && feature.OverrideCameraInput == OverrideInput;
            set
            {
                if (!feature) return;
                feature.OverrideCameraInput = value ? OverrideInput : null;
            }
        }

        internal ReplayValidationEnvironment(CanvasReplayProbe probe)
        {
            this.probe = probe;
            camera = Camera.main;
            feature = CameraCompositionFeature.FindForCamera(camera);
            if (!feature) throw new InvalidOperationException("绘制对照测试需要 MainCamera 的 Renderer 启用 CameraCompositionFeature，并至少完成一次相机配置登记。");
            if (feature.OverrideCameraInput != null) throw new InvalidOperationException("相机输入覆盖已被占用，不能同时运行绘制对照测试。");
            int usedLayers = 1;
            foreach (Renderer renderer in UnityEngine.Object.FindObjectsOfType<Renderer>(true)) usedLayers |= 1 << renderer.gameObject.layer;
            uiLayer = 31;
            while (uiLayer > 0 && (usedLayers & (1 << uiLayer)) != 0) uiLayer--;
            if (uiLayer == 0) throw new InvalidOperationException("没有可用于原生 Camera UI 对照的独立图层。");
            cullingMask = camera.cullingMask;
            backgroundColor = camera.backgroundColor;
            clearFlags = camera.clearFlags;
            cameraPosition = camera.transform.position;
            cameraRotation = camera.transform.rotation;
            orthographic = camera.orthographic;
            orthographicSize = camera.orthographicSize;
            fieldOfView = camera.fieldOfView;
            canvasMode = probe.SourceCanvas.renderMode;
            canvasCamera = probe.SourceCanvas.worldCamera;
            planeDistance = probe.SourceCanvas.planeDistance;
            probeMode = probe.Mode;
            probeEnabled = probe.enabled;
            try
            {
                // 故意使用非黑背景及不透明、透明场景物体，避免只在空黑场景下通过覆盖检查。
                camera.cullingMask |= (1 << uiLayer) | 1;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.8f, 0.1f, 0.6f);
                sceneMarkers = new GameObject("Replay validation scene markers");
                for (int i = 0; i < 2; i++)
                {
                    GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    marker.name = i == 0 ? "Opaque scene marker" : "Transparent scene marker";
                    marker.transform.SetParent(sceneMarkers.transform, false);
                    marker.transform.position = camera.transform.position + camera.transform.forward * (8 - i);
                    marker.transform.rotation = camera.transform.rotation;
                    marker.transform.localScale = new Vector3(i == 0 ? 20 : 4, 10, 1);
                    Material material = new(Shader.Find(ShaderNames.UniversalUnlit));
                    materials.Add(material);
                    material.SetColor("_BaseColor", i == 0 ? new Color(0.1f, 0.7f, 0.3f) : new Color(0.2f, 0.3f, 1, 0.6f));
                    if (i == 1)
                    {
                        material.SetFloat("_Surface", 1);
                        material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                        material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                        material.SetFloat("_ZWrite", 0);
                        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                        material.renderQueue = (int)RenderQueue.Transparent;
                    }
                    marker.GetComponent<Renderer>().sharedMaterial = material;
                    UnityEngine.Object.Destroy(marker.GetComponent<Collider>());
                }
                RenderPipelineManager.beginCameraRendering += PrepareCamera;
                PrepareCamera(default, camera);
                OverrideEnabled = true;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        void PrepareCamera(ScriptableRenderContext context, Camera renderingCamera)
        {
            if (renderingCamera != camera || !probe || !probe.SourceCanvas) return;
            // 动态新增图元也必须在相机剔除前进入独立图层；不修改项目 Layer 设置或场景物体。
            foreach (Transform child in probe.SourceCanvas.GetComponentsInChildren<Transform>(true))
            {
                GameObject item = child.gameObject;
                if (!layers.ContainsKey(item)) layers.Add(item, item.layer);
                item.layer = uiLayer;
            }
        }

        void OverrideInput(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            if (renderingData.cameraData.camera != camera) return;
            CommandBuffer commands = CommandBufferPool.Get("BlurUI Validation - black camera input");
            CoreUtils.SetRenderTarget(commands, renderingData.cameraData.renderer.cameraColorTargetHandle,
                renderingData.cameraData.renderer.cameraDepthTargetHandle, ClearFlag.Color, Color.black);
            context.ExecuteCommandBuffer(commands);
            CommandBufferPool.Release(commands);
            // 原生 Camera UI 已在透明阶段绘制，清色会一并擦除；使用与 URP 相同的原生绘制接口补画。
            // 独立图层只包含被测 UI，因此不会把刚覆盖的场景物体重新画回去。
            // Replay/SuppressOnly 已接管 UI，无需补画；Overlay UI 在本 Pass 之后由 Unity 原生绘制。
            if (probe && probe.isActiveAndEnabled && probe.Mode != UIBlurCompositionRenderer.ProbeMode.Native
                && probe.CaptureFrame == probe.FrameId && string.IsNullOrEmpty(probe.Diagnostic)) return;
            DrawingSettings drawing = RenderingUtils.CreateDrawingSettings(shaderTags, ref renderingData, SortingCriteria.CommonTransparent);
            FilteringSettings filtering = new(RenderQueueRange.transparent, 1 << uiLayer);
            context.DrawRenderers(renderingData.cullResults, ref drawing, ref filtering);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            RenderPipelineManager.beginCameraRendering -= PrepareCamera;
            if (feature && feature.OverrideCameraInput == OverrideInput) feature.OverrideCameraInput = null;
            foreach (KeyValuePair<GameObject, int> item in layers)
                if (item.Key) item.Key.layer = item.Value;
            if (camera)
            {
                camera.cullingMask = cullingMask;
                camera.backgroundColor = backgroundColor;
                camera.clearFlags = clearFlags;
                camera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
                camera.orthographic = orthographic;
                camera.orthographicSize = orthographicSize;
                camera.fieldOfView = fieldOfView;
            }
            if (probe && probe.SourceCanvas)
            {
                probe.SourceCanvas.renderMode = canvasMode;
                probe.SourceCanvas.worldCamera = canvasCamera;
                probe.SourceCanvas.planeDistance = planeDistance;
            }
            if (probe)
            {
                probe.Mode = probeMode;
                probe.enabled = probeEnabled;
                probe.RestoreNative();
            }
            if (sceneMarkers) UnityEngine.Object.Destroy(sceneMarkers);
            foreach (Material material in materials) if (material) UnityEngine.Object.Destroy(material);
        }
    }
}
