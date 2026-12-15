using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Nova.IMGPro
{
    internal static class CameraLayerCompositionRuntime
    {
        sealed class OutputState
        {
            public RenderTexture Texture;
            public RenderTexture WriteTexture;
            public bool Valid;
        }

        sealed class CameraRestore
        {
            public Camera Camera;
            public CameraClearFlags Flags;
            public Color Color;
        }

        static readonly Dictionary<(int Display, RenderTexture Target), OutputState> outputs = new();
        static readonly Dictionary<Camera, CameraLayerState> groups = new();
        static readonly Dictionary<Camera, CameraRestore> restores = new();
        static readonly HashSet<(int Display, RenderTexture Target)> trackedOutputs = new();
        static readonly HashSet<string> diagnostics = new();
        static readonly List<Camera> staleCameras = new();
        static Material compositionMaterial;
        static bool initialized;
        static int contextId;
        static bool contextActive;
        static Camera preparedCamera;

        internal static Material Material
        {
            get
            {
                if (!compositionMaterial)
                {
                    Shader shader = Shader.Find(ShaderNames.CameraLayerComposition);
                    if (!shader || !shader.isSupported) return null;
                    compositionMaterial = CoreUtils.CreateEngineMaterial(shader);
                }
                return compositionMaterial;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            Shutdown();
            Initialize();
        }

        internal static void Initialize()
        {
            if (initialized) return;
            initialized = true;
            RenderPipelineManager.beginContextRendering += BeginContext;
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
            RenderPipelineManager.endContextRendering += EndContext;
            Application.quitting += Shutdown;
        }

        // 每次管线提交独立建链，编辑器同一 Time.frameCount 的多次重绘也不会沿用旧背景。
        static void BeginContext(ScriptableRenderContext context, List<Camera> cameras)
        {
            RestoreCameras();
            CameraCompositionContext.ResetContext();
            CameraCompositionContext.SetContextCameras(cameras);
            contextActive = true;
            preparedCamera = null;
            contextId++;
            staleCameras.Clear();
            foreach (Camera camera in groups.Keys)
                if (!camera || !cameras.Contains(camera)) staleCameras.Add(camera);
            foreach (Camera camera in staleCameras)
            {
                groups[camera].Dispose();
                groups.Remove(camera);
            }
            foreach (OutputState output in outputs.Values)
                output.Valid = false;
            trackedOutputs.Clear();
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
            {
                Shutdown();
                return;
            }

            foreach (Camera camera in cameras)
            {
                if (!camera || camera.cameraType != CameraType.Game || !camera.isActiveAndEnabled) continue;
                // URP 将缺少附加数据的相机当作默认 Base。保留其输出归属，让后续校验整链回退。
                if (!camera.TryGetComponent(out UniversalAdditionalCameraData data) || data.renderType == CameraRenderType.Base)
                    trackedOutputs.Add(CameraCompositionContext.GetOutputKey(camera));
            }

            staleCameras.Clear();
            foreach (Camera camera in groups.Keys)
                if (!trackedOutputs.Contains(CameraCompositionContext.GetOutputKey(camera))) staleCameras.Add(camera);
            foreach (Camera camera in staleCameras)
            {
                groups[camera].Dispose();
                groups.Remove(camera);
            }

            List<(int Display, RenderTexture Target)> staleOutputs = new();
            foreach (var pair in outputs)
                if (!trackedOutputs.Contains(pair.Key)) staleOutputs.Add(pair.Key);
            foreach (var key in staleOutputs)
            {
                CameraCompositionContext.ReleaseTexture(ref outputs[key].Texture);
                CameraCompositionContext.ReleaseTexture(ref outputs[key].WriteTexture);
                outputs.Remove(key);
            }
            if (trackedOutputs.Count == 0 && compositionMaterial)
            {
                CoreUtils.Destroy(compositionMaterial);
                compositionMaterial = null;
            }
        }

        static void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            PrepareCamera(camera);
        }

        internal static void PrepareCamera(Camera camera)
        {
            if (!contextActive || !camera || camera.cameraType != CameraType.Game || preparedCamera == camera) return;
            // Feature 的剔除前回调也可调用；每次实际相机入口只准备一次。
            preparedCamera = camera;
            CameraCompositionContext.BeginCamera(camera);
            if (!camera.TryGetComponent(out UniversalAdditionalCameraData data) || data.renderType != CameraRenderType.Base
                || !trackedOutputs.Contains(CameraCompositionContext.GetOutputKey(camera))) return;
            var key = CameraCompositionContext.GetOutputKey(camera);
            if (!outputs.TryGetValue(key, out OutputState output)) outputs.Add(key, output = new OutputState());
            if (!groups.TryGetValue(camera, out CameraLayerState state))
                groups.Add(camera, state = new CameraLayerState { BaseCamera = camera });
            state.Background = output.Valid ? output.Texture : null;
            state.Composite = false;
            state.PublishBackground = false;
            state.FinalColor = null;
            state.OriginalTarget = null;
            state.FinalTargetRedirected = false;
            state.Viewport = camera.rect;
            state.ContextId = contextId;
            state.Diagnostic = null;
        }

        internal static void ConfigureCamera(Camera camera, CameraCompositionFeature feature)
        {
            if (!camera.TryGetComponent(out UniversalAdditionalCameraData data) || data.renderType != CameraRenderType.Base) return;
            CameraLayerState state = GetState(camera);
            if (state == null) return;
            state.PublishBackground = feature.ProvideBackground;
            if (!feature.EnableUIBlur && !feature.ProvideBackground)
            {
                state.Dispose();
                return;
            }
            if (!Validate(camera, out string diagnostic))
            {
                state.Diagnostic = diagnostic;
                Report(diagnostic);
                return;
            }
            state.Composite = feature.EnableUIBlur && state.Background;
            if (!state.Composite) return;
            if (!Material)
            {
                state.Composite = false;
                state.Diagnostic = "缺少 CameraLayerComposition Shader，当前相机使用原生渲染。";
                Report(state.Diagnostic);
                return;
            }
            // 清透明前必须确认 Stack 的每个活动 Overlay 都有已登记的 Renderer。
            // URP 14 不公开 Feature 列表；未知 Renderer 先运行独立帧，实际剔除回调登记后下帧自动恢复。
            // 共享 Renderer 可直接复用本帧登记。禁用或重建 Renderer 会使查询失效，不能继续沿用旧背景。
            foreach (Camera overlay in data.cameraStack)
                if (overlay && overlay.isActiveAndEnabled && !CameraCompositionContext.FindForCamera(overlay))
                {
                    state.Composite = false;
                    return;
                }
            restores[camera] = new CameraRestore { Camera = camera, Flags = camera.clearFlags, Color = camera.backgroundColor };
            // 此处已初始化 CameraData；只控制天空盒/清屏模式，背景色在 AddRenderPasses 同步为透明。
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
        }

        static void EndCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera && camera.cameraType == CameraType.Game && !CameraCompositionContext.IsRegistered(camera))
            {
                CameraCompositionContext.ForgetCameraRenderer(camera);
                CameraLayerState state = GetState(camera);
                if (state != null)
                {
                    // 首次使用的 Renderer 在剔除前才登记。等相机结束后再判断，避免误报合法的首次登记。
                    // 当前组没有发布权限时，保留同一输出目标在本次提交内最近一次成功发布的背景。
                    if (UIBlurCompositionRenderer.SceneProbe || state.PublishBackground || state.Composite || state.Background)
                        Report($"相机 {camera.name}（Base 为 {state.BaseCamera.name}）的 Renderer 缺少或禁用了 CameraCompositionFeature，不支持此配置。请添加并启用一个 Feature，关闭功能请使用内部开关。");
                    state.Dispose();
                    state.PublishBackground = state.Composite = false;
                    state.OriginalTarget = null;
                    state.FinalTargetRedirected = false;
                }
            }
            if (preparedCamera == camera) preparedCamera = null;
            if (!restores.TryGetValue(camera, out CameraRestore restore)) return;
            camera.clearFlags = restore.Flags;
            camera.backgroundColor = restore.Color;
            restores.Remove(camera);
        }

        static void EndContext(ScriptableRenderContext context, List<Camera> cameras)
        {
            RestoreCameras();
            CameraCompositionContext.ResetContext();
            contextActive = false;
            // 本次提交没有发布者时释放旧背景，开关全关后不常驻全屏纹理。
            foreach (OutputState output in outputs.Values)
                if (!output.Valid)
                {
                    CameraCompositionContext.ReleaseTexture(ref output.Texture);
                    CameraCompositionContext.ReleaseTexture(ref output.WriteTexture);
                }
            preparedCamera = null;
        }

        static void RestoreCameras()
        {
            foreach (CameraRestore restore in restores.Values)
                if (restore.Camera)
                {
                    restore.Camera.clearFlags = restore.Flags;
                    restore.Camera.backgroundColor = restore.Color;
                }
            restores.Clear();
        }

        internal static bool Validate(Camera camera, out string diagnostic)
        {
            if (!camera)
            {
                diagnostic = "相机引用为空。";
                return false;
            }

            List<string> reasons = new();
            UniversalRenderPipelineAsset pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            UniversalAdditionalCameraData data = camera.GetComponent<UniversalAdditionalCameraData>();
            if (!pipeline) reasons.Add("当前渲染管线不是 URP");
            if (!data) reasons.Add("缺少 UniversalAdditionalCameraData");
            else if (data.scriptableRenderer is not UniversalRenderer) reasons.Add("相机未使用 URP Universal Renderer");
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11) reasons.Add("图形 API 不是 D3D11");
            if (QualitySettings.activeColorSpace != ColorSpace.Linear) reasons.Add("项目色彩空间不是 Linear");
            if (camera.stereoEnabled) reasons.Add("XR/立体相机不受支持");
            Rect rect = camera.rect;
            if (rect.width <= 0 || rect.height <= 0 || rect.xMin < 0 || rect.yMin < 0 || rect.xMax > 1 || rect.yMax > 1)
                reasons.Add("相机 viewport 尺寸无效或超出输出范围");
            if (camera.allowDynamicResolution) reasons.Add("相机启用了动态分辨率");
            if (pipeline && !Mathf.Approximately(pipeline.renderScale, 1) && rect != new Rect(0, 0, 1, 1))
                reasons.Add("URP Render Scale 不等于 1 时仅支持全屏 viewport");
            if (camera.allowMSAA && pipeline && pipeline.msaaSampleCount != 1 && rect != new Rect(0, 0, 1, 1))
                reasons.Add("MSAA 仅支持全屏 viewport");
            CameraCompositionFeature feature = CameraCompositionFeature.FindForCamera(camera);
            if (data && data.antialiasing != AntialiasingMode.None && feature && feature.EnableUIBlur)
                reasons.Add("UI 模糊相机需关闭后处理抗锯齿；背景提供相机可启用抗锯齿");
            if (data && data.antialiasing != AntialiasingMode.None && rect != new Rect(0, 0, 1, 1))
                reasons.Add("抗锯齿背景发布仅支持全屏 viewport");
            if (camera.targetTexture)
            {
                if (camera.targetTexture.dimension != TextureDimension.Tex2D) reasons.Add("targetTexture 不是 2D RenderTexture，XR 纹理不受支持");
                if (camera.targetTexture.antiAliasing != 1) reasons.Add("targetTexture 启用了 MSAA");
            }
            diagnostic = reasons.Count == 0 ? null : $"相机 {camera.name} 不满足图层合成条件：{string.Join("；", reasons)}。";
            return reasons.Count == 0;
        }

        internal static CameraLayerState GetState(Camera camera)
        {
            if (!contextActive) return null;
            Camera baseCamera = CameraCompositionContext.GetBaseCamera(camera);
            return baseCamera && groups.TryGetValue(baseCamera, out CameraLayerState state)
                && state.ContextId == contextId ? state : null;
        }

        internal static bool CanSuppressCanvas(Camera camera, Camera[] activeCameras)
        {
            CameraCompositionFeature feature = CameraCompositionFeature.FindForCamera(camera);
            if (!feature || !feature.EnableUIBlur) return false;
            if (contextActive)
            {
                CameraLayerState state = GetState(camera);
                return state != null && state.Diagnostic == null && Validate(camera, out _);
            }
            if (!Validate(camera, out _)) return false;
            // Unity 可能先提取原生 Canvas 批次，再通知 URP 开始提交，提前检查当前 Stack。
            bool overlay = camera.GetComponent<UniversalAdditionalCameraData>().renderType == CameraRenderType.Overlay;
            foreach (Camera baseCamera in activeCameras ?? Camera.allCameras)
            {
                if (!baseCamera || baseCamera.cameraType != CameraType.Game) continue;
                if (!baseCamera.TryGetComponent(out UniversalAdditionalCameraData data) || data.renderType != CameraRenderType.Base
                    || (overlay ? data.cameraStack?.Contains(camera) != true : baseCamera != camera)) continue;
                CameraCompositionFeature baseFeature = CameraCompositionFeature.FindForCamera(baseCamera);
                if (!baseFeature || !baseFeature.EnableUIBlur) return false;
                if (!Validate(baseCamera, out _)) return false;
                if (data.cameraStack != null)
                    foreach (Camera stackCamera in data.cameraStack)
                        if (stackCamera && stackCamera.isActiveAndEnabled
                            && (!CameraCompositionFeature.FindForCamera(stackCamera)
                                || !Validate(stackCamera, out _))) return false;
                return true;
            }
            return !overlay && Validate(camera, out _);
        }

        internal static Camera[] GetCanvasPreflightCameras() => contextActive ? null : Camera.allCameras;

        internal static RenderTexture PrepareFinalTexture(CameraLayerState state, RenderTextureDescriptor descriptor)
        {
            OutputState output = outputs[CameraCompositionContext.GetOutputKey(state.BaseCamera)];
            CameraCompositionContext.EnsureTexture(ref output.WriteTexture, descriptor, "Camera Layer Final Color");
            return output.WriteTexture;
        }

        internal static void PublishFinal(CameraLayerState state)
        {
            OutputState output = outputs[CameraCompositionContext.GetOutputKey(state.BaseCamera)];
            (output.Texture, output.WriteTexture) = (output.WriteTexture, output.Texture);
            output.Valid = true;
        }

        internal static void Publish(CameraLayerState state, CommandBuffer commands, RenderTargetIdentifier source, RenderTextureDescriptor descriptor)
        {
            var key = CameraCompositionContext.GetOutputKey(state.BaseCamera);
            OutputState output = outputs[key];
            // 局部视口无法重建缺失前驱在视口外写过的画面。等全屏 Base 重建累计结果。
            bool fullViewport = state.Viewport == new Rect(0, 0, 1, 1);
            if (!fullViewport && !state.Background) return;
            // 全屏链沿用 URP 的渲染尺寸，避免跨 Base 反复缩放。局部视口使用输出像素坐标拼接。
            if (!fullViewport)
            {
                RenderTexture target = state.BaseCamera.targetTexture;
                int display = state.BaseCamera.targetDisplay;
                if (target)
                {
                    descriptor.width = target.width;
                    descriptor.height = target.height;
                }
                else if (display == 0)
                {
                    descriptor.width = Screen.width;
                    descriptor.height = Screen.height;
                }
                else if (display < Display.displays.Length)
                {
                    descriptor.width = Display.displays[display].renderingWidth;
                    descriptor.height = Display.displays[display].renderingHeight;
                }
                else return;
                if (descriptor.width <= 0 || descriptor.height <= 0)
                {
                    Report($"相机 {state.BaseCamera.name} 的输出目标尺寸无效，无法发布图层结果。");
                    return;
                }
            }
            Material material = fullViewport ? null : Material;
            if (!fullViewport && !material) return;
            descriptor.graphicsFormat = GraphicsFormat.R16G16B16A16_SFloat;
            descriptor.sRGB = false;
            // 当前 Texture 仍可能被本组命令作为背景读取。写入另一张纹理后再交换，
            // 即使输出尺寸或格式发生变化，也不会在命令提交前释放前驱背景。
            CameraCompositionContext.EnsureTexture(ref output.WriteTexture, descriptor, "Camera Layer Accumulated Color");
            if (fullViewport) commands.Blit(source, output.WriteTexture);
            else
            {
                // 局部视口保留已发布背景在视口外的像素，入口已排除缺少背景的情况。
                commands.Blit(state.Background, output.WriteTexture);
                Rect viewport = state.Viewport;
                commands.SetGlobalVector("_CameraLayerViewport", new Vector4(viewport.x, viewport.y, viewport.width, viewport.height));
                commands.Blit(source, output.WriteTexture, material, 3);
            }
            (output.Texture, output.WriteTexture) = (output.WriteTexture, output.Texture);
            output.Valid = true;
        }

        internal static void Report(string message)
        {
            if (diagnostics.Add(message)) Debug.LogWarning(message);
        }

        internal static void Shutdown()
        {
            RestoreCameras();
            CameraCompositionContext.ResetContext();
            CameraCompositionContext.ClearFeatures();
            contextActive = false;
            preparedCamera = null;
            foreach (CameraLayerState state in groups.Values) state.Dispose();
            groups.Clear();
            foreach (OutputState state in outputs.Values)
            {
                CameraCompositionContext.ReleaseTexture(ref state.Texture);
                CameraCompositionContext.ReleaseTexture(ref state.WriteTexture);
            }
            outputs.Clear();
            CoreUtils.Destroy(compositionMaterial);
            compositionMaterial = null;
            trackedOutputs.Clear();
            diagnostics.Clear();
            if (!initialized) return;
            RenderPipelineManager.beginContextRendering -= BeginContext;
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
            RenderPipelineManager.endContextRendering -= EndContext;
            Application.quitting -= Shutdown;
            initialized = false;
        }
    }
}
