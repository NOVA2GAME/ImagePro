using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Nova.IMGPro
{
    public sealed class CameraCompositionFeature : ScriptableRendererFeature
    {
        // 仅供验证夹具临时覆盖相机颜色输入，不序列化，也不作为业务配置公开到 Inspector。
        internal delegate void CameraInputOverride(ScriptableRenderContext context, ref RenderingData renderingData);

        sealed class CompositionPass : ScriptableRenderPass
        {
            public CameraCompositionFeature Feature;
            public UIBlurCompositionRenderer Probe;
            public bool OverlayCanvas;

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                if (!OverlayCanvas) Feature.OverrideCameraInput?.Invoke(context, ref renderingData);
                if (!Feature.EnableUIBlur || !Probe || !Probe.isActiveAndEnabled || Probe.Mode == UIBlurCompositionRenderer.ProbeMode.Native
                    || !Probe.HasPreparedBatch(OverlayCanvas)) return;
                Probe.ExecuteWithScene(context, renderingData.cameraData.renderer.cameraColorTargetHandle.nameID, OverlayCanvas);
                // 接管命令修改了矩阵及屏幕参数，返回 URP 前恢复本次 CameraData 中的状态。
                CommandBuffer restore = CommandBufferPool.Get("BlurUI Composition - restore camera state");
                restore.SetRenderTarget(renderingData.cameraData.renderer.cameraColorTargetHandle.nameID,
                    renderingData.cameraData.renderer.cameraDepthTargetHandle.nameID);
                Camera camera = renderingData.cameraData.camera;
                ScriptableRenderer.SetCameraMatrices(restore, ref renderingData.cameraData, true);
                restore.SetGlobalVector("_ProjectionParams", new Vector4(renderingData.cameraData.IsCameraProjectionMatrixFlipped() ? -1 : 1,
                    camera.nearClipPlane, camera.farClipPlane, 1 / camera.farClipPlane));
                // 与 URP 的 _ScreenParams 一致，缩放后的颜色目标尺寸只用于 UI 重绘。
                int width = camera.pixelWidth;
                int height = camera.pixelHeight;
                restore.SetGlobalVector("_ScreenParams", new Vector4(width, height, 1 + 1f / width, 1 + 1f / height));
                context.ExecuteCommandBuffer(restore);
                CommandBufferPool.Release(restore);
            }
        }

        [Tooltip("启用逐层 UI 背景模糊。有已发布的前序背景时自动继承，否则从当前相机自身画面开始。")]
        public bool EnableUIBlur = true;
        [FormerlySerializedAs("BlendPreviousBase")]
        [Tooltip("仅对 Base 生效：将当前 Stack 的渲染结果提供给后续 Base 相机。")]
        public bool ProvideBackground;

        [Header("模糊参数")]
        [Tooltip("每增加 1 层，执行一次降采样和一次升采样。0 层仍保留最终模糊采样。")]
        [Range(0, 8)] public int Iterations = 3;
        [Tooltip("模糊采样半径，会根据目标分辨率缩放。")]
        [Min(0)] public float Radius = 3;

        internal CameraInputOverride OverrideCameraInput { get; set; }

        CompositionPass pass;
        CompositionPass overlayPass;
        CameraLayerPasses layerPasses;

        // 首次剔除前回调后可查询；渲染入口直接使用回调登记的配置，不依赖历史缓存。
        internal static CameraCompositionFeature FindForCamera(Camera camera)
        {
            return CameraCompositionContext.FindForCamera(camera);
        }

        public override void Create()
        {
            layerPasses?.Dispose();
            CameraLayerCompositionRuntime.Initialize();
            pass = new CompositionPass { Feature = this, renderPassEvent = RenderPassEvent.AfterRenderingTransparents };
            pass.ConfigureInput(ScriptableRenderPassInput.Color);
            // URP 14 对同一事件稳定排序。先入队的 FinishPass 发布背景，再绘制屏幕 UI，
            // 最后由 Renderer 入队的 FinalPost 输出。若延后一个事件，部分上采样路径已写完屏幕。
            overlayPass = new CompositionPass
            {
                Feature = this,
                OverlayCanvas = true,
                renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing
            };
            overlayPass.ConfigureInput(ScriptableRenderPassInput.Color);
            layerPasses = new CameraLayerPasses();
        }

        public override void OnCameraPreCull(ScriptableRenderer renderer, in CameraData cameraData)
        {
            Camera camera = cameraData.camera;
            if (camera.cameraType != CameraType.Game) return;
            CameraLayerCompositionRuntime.PrepareCamera(camera);
            // 未知 Overlay Renderer 的确认帧保留原生批次，不能在原生批次已经建立后又开始接管。
            if (cameraData.renderType == CameraRenderType.Overlay && !FindForCamera(camera))
                CameraCompositionContext.DeferOverlayReplay(camera);
            if (!CameraCompositionContext.Register(renderer, camera, this)) return;
            CameraLayerCompositionRuntime.ConfigureCamera(camera, this);
            UIBlurCompositionRenderer probe = UIBlurCompositionRenderer.SceneProbe;
            if (EnableUIBlur && Application.isPlaying && (!probe || !probe.isActiveAndEnabled))
                probe = UIBlurComposition.EnsureRuntimeInstance();
            CameraLayerState state = CameraLayerCompositionRuntime.GetState(camera);
            if (EnableUIBlur && probe && probe.isActiveAndEnabled && state != null && state.Diagnostic == null
                && !CameraCompositionContext.IsOverlayReplayDeferred(camera))
            {
                // 有效图层链保证 600 的发布 Pass 存在，URP 才会保留后处理后的中间颜色目标。
                bool prepareOverlay = cameraData.resolveFinalTarget && CameraCompositionContext.IsLastScreenStack(camera);
                probe.PrepareCamera(camera, this, prepareOverlay, cameraData.cameraTargetDescriptor);
            }
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            UIBlurCompositionRenderer probe = UIBlurCompositionRenderer.SceneProbe;
            Camera camera = renderingData.cameraData.camera;
            if (camera.cameraType != CameraType.Game) return;
            if (!CameraCompositionContext.IsRegistered(camera) || FindForCamera(camera) != this) return;
            CameraLayerState state = CameraLayerCompositionRuntime.GetState(camera);
            if (state == null || state.Diagnostic != null) return;
            if (!EnableUIBlur && !state.PublishBackground && !state.Composite && OverrideCameraInput == null) return;
            layerPasses.AddRenderPasses(renderer, ref renderingData);
            if (!EnableUIBlur && OverrideCameraInput == null) return;
            if (probe && probe.RenderingCamera != camera) return;
            if (OverrideCameraInput == null && (!probe || !probe.isActiveAndEnabled
                || probe.Mode == UIBlurCompositionRenderer.ProbeMode.Native)) return;
            pass.Probe = probe;
            renderer.EnqueuePass(pass);
            if (EnableUIBlur && probe && probe.HasPreparedBatch(true))
            {
                overlayPass.Probe = probe;
                renderer.EnqueuePass(overlayPass);
            }
        }

        protected override void Dispose(bool disposing)
        {
            layerPasses?.Dispose();
            CameraCompositionContext.Unregister(this);
        }
    }
}
