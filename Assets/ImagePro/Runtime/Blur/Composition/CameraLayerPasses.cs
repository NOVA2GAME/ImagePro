using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Nova.IMGPro
{
    internal sealed class CameraLayerPasses
    {
        sealed class CoveragePass : ScriptableRenderPass
        {
            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                CameraLayerState state = CameraLayerCompositionRuntime.GetState(renderingData.cameraData.camera);
                if (state == null || !state.Composite || state.Diagnostic != null) return;
                RenderTextureDescriptor descriptor = renderingData.cameraData.cameraTargetDescriptor;
                descriptor.graphicsFormat = GraphicsFormat.R16G16B16A16_SFloat;
                descriptor.sRGB = false;
                CameraCompositionContext.EnsureTexture(ref state.Coverage, descriptor, "Camera Layer Coverage");
                CommandBuffer commands = CommandBufferPool.Get("Camera Layer - preserve coverage");
                commands.Blit(renderingData.cameraData.renderer.cameraColorTargetHandle.nameID, state.Coverage);
                commands.SetRenderTarget(renderingData.cameraData.renderer.cameraColorTargetHandle.nameID,
                    renderingData.cameraData.renderer.cameraDepthTargetHandle.nameID);
                context.ExecuteCommandBuffer(commands);
                CommandBufferPool.Release(commands);
            }
        }

        sealed class FinishPass : ScriptableRenderPass
        {
            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                CameraLayerState state = CameraLayerCompositionRuntime.GetState(renderingData.cameraData.camera);
                if (state == null || state.Diagnostic != null) return;
                ref CameraData cameraData = ref renderingData.cameraData;
                RenderTargetIdentifier target = cameraData.renderer.cameraColorTargetHandle.nameID;
                CommandBuffer commands = CommandBufferPool.Get("Camera Layer - finish camera");
                if (state.Composite && (cameraData.resolveFinalTarget || cameraData.postProcessEnabled))
                {
                    Material material = CameraLayerCompositionRuntime.Material;
                    if (!material || !state.Coverage)
                    {
                        state.Diagnostic = "相机图层合成缺少覆盖率或 CameraLayerComposition Shader。";
                        CameraLayerCompositionRuntime.Report(state.Diagnostic);
                        CommandBufferPool.Release(commands);
                        return;
                    }
                    RenderTextureDescriptor descriptor = cameraData.cameraTargetDescriptor;
                    descriptor.graphicsFormat = GraphicsFormat.R16G16B16A16_SFloat;
                    descriptor.sRGB = false;
                    CameraCompositionContext.EnsureTexture(ref state.Scratch, descriptor, "Camera Layer Post Color");
                    commands.Blit(target, state.Scratch);
                    commands.SetGlobalTexture("_CameraLayerCoverage", state.Coverage);
                    commands.SetGlobalTexture("_CameraLayerBackground", state.Background ? (Texture)state.Background : Texture2D.blackTexture);
                    commands.SetGlobalFloat("_CameraLayerHasBackground", state.Background ? 1 : 0);
                    commands.SetGlobalVector("_CameraLayerViewport", new Vector4(state.Viewport.x, state.Viewport.y, state.Viewport.width, state.Viewport.height));
                    // 中间相机只恢复 Alpha，让后续 Overlay 继续原生混合；组末才叠加前序 Base。
                    commands.Blit(state.Scratch, target, material, cameraData.resolveFinalTarget ? 1 : 0);
                }
                if (cameraData.resolveFinalTarget && state.PublishBackground)
                {
                    if (state.Viewport == new Rect(0, 0, 1, 1))
                    {
                        Shader shader = Shader.Find(ShaderNames.CoreBlit);
                        if (!shader || !shader.isSupported)
                        {
                            state.Diagnostic = "缺少 URP CoreBlit Shader，无法呈现已发布的最终相机画面。";
                            CameraLayerCompositionRuntime.Report(state.Diagnostic);
                            state.PublishBackground = false;
                        }
                        else
                        {
                            // 仅重定向最终输出，不修改 Camera.targetTexture、投影或 TAA 历史。
                            // 原生 FinalPost/FinalBlit 将全部后处理和抗锯齿直接写入这张可采样纹理。
                            RenderTextureDescriptor descriptor = cameraData.cameraTargetDescriptor;
                            descriptor.width = cameraData.camera.pixelWidth;
                            descriptor.height = cameraData.camera.pixelHeight;
                            descriptor.graphicsFormat = GraphicsFormat.R16G16B16A16_SFloat;
                            descriptor.sRGB = false;
                            state.FinalColor = CameraLayerCompositionRuntime.PrepareFinalTexture(state, descriptor);
                            state.OriginalTarget = cameraData.targetTexture;
                            state.FinalTargetRedirected = true;
                            cameraData.targetTexture = state.FinalColor;
                        }
                    }
                    else CameraLayerCompositionRuntime.Publish(state, commands, target, cameraData.cameraTargetDescriptor);
                }
                commands.SetRenderTarget(target, cameraData.renderer.cameraDepthTargetHandle.nameID);
                context.ExecuteCommandBuffer(commands);
                CommandBufferPool.Release(commands);
            }
        }

        sealed class CompletePass : ScriptableRenderPass
        {
            Material finalBlit;

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                CameraLayerState state = CameraLayerCompositionRuntime.GetState(renderingData.cameraData.camera);
                if (state == null || !state.FinalTargetRedirected) return;
                ref CameraData cameraData = ref renderingData.cameraData;
                cameraData.targetTexture = state.OriginalTarget;
                state.FinalTargetRedirected = false;
                if (!finalBlit) finalBlit = CoreUtils.CreateEngineMaterial(Shader.Find(ShaderNames.CoreBlit));
                int pass = finalBlit ? finalBlit.FindPass("BilinearDebugDraw") : -1;
                if (pass < 0)
                {
                    state.Diagnostic = "URP CoreBlit Shader 缺少最终输出 Pass。";
                    CameraLayerCompositionRuntime.Report(state.Diagnostic);
                    return;
                }
                CommandBuffer commands = CommandBufferPool.Get("Camera Layer - present final color");
                int displayIndex = cameraData.camera.targetDisplay;
                bool requiresSrgbConversion = !state.OriginalTarget && displayIndex >= 0
                    && displayIndex < Display.displays.Length && Display.displays[displayIndex].requiresSrgbBlitToBackbuffer;
                CoreUtils.SetKeyword(finalBlit, "_LINEAR_TO_SRGB_CONVERSION", requiresSrgbConversion);
                RenderTargetIdentifier destination = state.OriginalTarget
                    ? new RenderTargetIdentifier(state.OriginalTarget) : BuiltinRenderTextureType.CameraTarget;
                commands.SetRenderTarget(destination, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store);
                commands.SetViewport(cameraData.camera.pixelRect);
                bool flip = !state.OriginalTarget && SystemInfo.graphicsUVStartsAtTop;
                Blitter.BlitTexture(commands, new RenderTargetIdentifier(state.FinalColor),
                    flip ? new Vector4(1, -1, 0, 1) : new Vector4(1, 1, 0, 0),
                    finalBlit, pass);
                // 发布直接引用原生最终输出，不为模糊源再做一次全屏复制。
                CameraLayerCompositionRuntime.PublishFinal(state);
                context.ExecuteCommandBuffer(commands);
                CommandBufferPool.Release(commands);
            }

            internal void Dispose() => CoreUtils.Destroy(finalBlit);
        }

        readonly CoveragePass coverage;
        readonly FinishPass finish;
        readonly CompletePass complete;

        public CameraLayerPasses()
        {
            coverage = new CoveragePass { renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing - 1 };
            finish = new FinishPass { renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing };
            // URP 14 的 FinalBlit 位于 1001，必须在其后恢复并呈现最终颜色纹理。
            complete = new CompletePass { renderPassEvent = RenderPassEvent.AfterRendering + 2 };
            // URP 14 看见此输入与后处理后 Pass 时会保留可读取的中间颜色目标。
            finish.ConfigureInput(ScriptableRenderPassInput.Color);
        }

        internal void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            Camera camera = renderingData.cameraData.camera;
            if (camera.cameraType != CameraType.Game) return;
            CameraLayerState state = CameraLayerCompositionRuntime.GetState(camera);
            if (state == null || state.Diagnostic != null) return;
            if (!CameraLayerCompositionRuntime.Validate(camera, out string diagnostic))
            {
                state.Diagnostic = diagnostic;
                CameraLayerCompositionRuntime.Report(diagnostic);
                return;
            }
            if (state.Composite)
            {
                // 剔除前回调发生在 CameraData 初始化之后，必须同步其已复制的背景色。
                if (renderingData.cameraData.renderType == CameraRenderType.Base)
                    renderingData.cameraData.backgroundColor = Color.clear;
                // DefaultHDR 可能选择无 Alpha 的 RGB 格式，此路径显式要求四通道浮点颜色。
                RenderTextureDescriptor descriptor = renderingData.cameraData.cameraTargetDescriptor;
                descriptor.graphicsFormat = GraphicsFormat.R16G16B16A16_SFloat;
                descriptor.sRGB = false;
                renderingData.cameraData.cameraTargetDescriptor = descriptor;
                renderer.EnqueuePass(coverage);
            }
            renderer.EnqueuePass(finish);
            if (state.PublishBackground && renderingData.cameraData.resolveFinalTarget)
                renderer.EnqueuePass(complete);
        }

        internal void Dispose() => complete?.Dispose();
    }
}
