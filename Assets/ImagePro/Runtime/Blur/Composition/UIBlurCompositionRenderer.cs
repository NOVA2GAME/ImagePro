using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Nova.IMGPro
{
    [DefaultExecutionOrder(-32000)]
    internal abstract class UIBlurCompositionRenderer : MonoBehaviour
    {
        public enum ProbeMode
        {
            Native,
            Replay,
            SuppressOnly
        }

#if UNITY_EDITOR
        sealed class SceneCanvasPass : ScriptableRenderPass
        {
            public UIBlurCompositionRenderer Owner;

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                Camera camera = renderingData.cameraData.camera;
                if (!Owner || !Owner.isActiveAndEnabled || camera.cameraType != CameraType.SceneView) return;
                CommandBuffer commands = CommandBufferPool.Get("BlurUI Scene View");
                try
                {
                    foreach (ReplayBatch batch in Owner.cameraBatches.Values) Owner.DrawSceneBatch(batch, camera, commands);
                    Owner.DrawSceneBatch(Owner.overlayBatch, camera, commands);
                    context.ExecuteCommandBuffer(commands);
                }
                finally
                {
                    CommandBufferPool.Release(commands);
                }
            }
        }
#endif

        sealed class Entry : IDisposable
        {
            public Graphic Graphic;
            public Mesh Mesh;
            public Material Material;
            public Material PopMaterial;
#if UNITY_EDITOR
            public Material SceneMaterial;
            public Matrix4x4 GameClipFromCanvas;
            public float GameProjectionSign;
#endif
            public bool Culled;
            public bool Suppressed;
            public Canvas SortCanvas;
            public Canvas RootCanvas;
            public readonly MaterialPropertyBlock Properties = new();

            public void Dispose()
            {
                UIBlurCompositionResources.Destroy(Mesh);
                UIBlurCompositionResources.Destroy(Material);
                UIBlurCompositionResources.Destroy(PopMaterial);
#if UNITY_EDITOR
                UIBlurCompositionResources.Destroy(SceneMaterial);
#endif
            }
        }

        sealed class ReplayBatch
        {
            public Camera Camera;
            public RenderTextureDescriptor TargetDescriptor;
            public readonly Dictionary<Graphic, Entry> Entries = new();
            public readonly List<Entry> Ordered = new();
            public CommandBuffer Commands;
            public RenderTexture Result;
            public RenderTexture Resolved;
            public RenderTexture OverlayRaster;
            public bool WaitingForDepth;
            public string Diagnostic;
            public string PreviousDiagnostic;
            public int DrawCount;
            public string OrderTrace;
            public int CaptureFrame = -1;
            public int SubmittedFrame = -1;
        }

        [SerializeField] ProbeMode mode;
        internal static UIBlurCompositionRenderer SceneProbe { get; private set; }
        internal static void ResetSceneProbe() => SceneProbe = null;

        ReplayBatch cameraBatch = new();
        readonly Dictionary<Camera, ReplayBatch> cameraBatches = new();
        readonly List<Camera> removedCameras = new();
        readonly ReplayBatch overlayBatch = new();
        ReplayBatch activeBatch;
        ReplayBatch CurrentBatch => activeBatch ?? cameraBatch;
        protected bool IsOverlayPhase => CurrentBatch == overlayBatch;
        List<Entry> Ordered => CurrentBatch.Ordered;
        readonly List<Entry> masks = new();
        readonly List<Graphic> graphics = new();
        readonly List<Canvas> roots = new();
        readonly List<Graphic> rootGraphics = new();
        readonly List<Graphic> nativeGraphics = new();
        readonly List<Graphic> removed = new();
        readonly List<RectMask2D> rectMasks = new();
        readonly List<Vector3> vertices = new();
        readonly List<Color32> colors = new();
        Camera renderingCamera;
        Camera overlayBaseCamera;
        Canvas captureCanvas;
        bool capturing;
        bool preparing;

#if UNITY_EDITOR
        SceneCanvasPass sceneCanvasPass;
        int editorFrame;
        public bool IsEditorPreview { get; protected set; }
#endif

        public int FrameId
        {
            get
            {
#if UNITY_EDITOR
                if (IsEditorPreview) return editorFrame;
#endif
                return Time.frameCount;
            }
        }

        public ProbeMode Mode
        {
            get => mode;
            set
            {
                if (mode == value) return;
                RestoreNative();
                mode = value;
                cameraBatch.WaitingForDepth = overlayBatch.WaitingForDepth = false;
                cameraBatch.CaptureFrame = overlayBatch.CaptureFrame = -1;
            }
        }
        public RenderTexture Result => CurrentBatch.Result;
        public Camera RenderingCamera => renderingCamera ? renderingCamera : Camera.main;
        Camera OutputCamera => CameraCompositionContext.GetBaseCamera(RenderingCamera) is Camera baseCamera ? baseCamera : RenderingCamera;
        public string Diagnostic { get => CurrentBatch.Diagnostic; protected set => CurrentBatch.Diagnostic = value; }
        public int DrawCount { get => CurrentBatch.DrawCount; private set => CurrentBatch.DrawCount = value; }
        public int CaptureFrame { get => CurrentBatch.CaptureFrame; private set => CurrentBatch.CaptureFrame = value; }
        public int ReplayCount { get; private set; }
        public string OrderTrace { get => CurrentBatch.OrderTrace; private set => CurrentBatch.OrderTrace = value; }
        public int SubmittedFrame { get => CurrentBatch.SubmittedFrame; private set => CurrentBatch.SubmittedFrame = value; }
        public RenderTexture OverlayResult => overlayBatch.Result;
        public string OverlayDiagnostic => overlayBatch.Diagnostic;
        public string OverlayOrderTrace => overlayBatch.OrderTrace;
        public int OverlayDrawCount => overlayBatch.DrawCount;
        public int OverlaySubmittedFrame => overlayBatch.SubmittedFrame;

        internal bool HasPreparedBatch(bool overlay)
        {
            ReplayBatch batch = overlay ? overlayBatch : cameraBatch;
            return batch.CaptureFrame == FrameId && string.IsNullOrEmpty(batch.Diagnostic);
        }

        protected virtual void OnEnable()
        {
            CameraLayerCompositionRuntime.Initialize();
            activeBatch = cameraBatch;
            cameraBatch.CaptureFrame = overlayBatch.CaptureFrame = -1;
            SceneProbe = this;
            // 注册表先订阅，抑制回调才会在本帧布局、裁剪、网格及材质重建之后执行。
            _ = CanvasUpdateRegistry.instance;
            Canvas.preWillRenderCanvases += PrepareNativeUpdate;
            Canvas.willRenderCanvases += SuppressNative;
            RenderPipelineManager.beginCameraRendering += CompleteFrame;
        }

        protected virtual void Update()
        {
            RestoreNative();
            if (overlayBatch.Commands != null && !HasOverlayOwner()) ReleaseOverlayBatch();
            removedCameras.Clear();
            foreach (Camera camera in cameraBatches.Keys)
            {
                CameraCompositionFeature feature = CameraCompositionFeature.FindForCamera(camera);
                if (!camera || !camera.isActiveAndEnabled || !feature || !feature.EnableUIBlur
                    || !CameraLayerCompositionRuntime.Validate(camera, out _)) removedCameras.Add(camera);
            }
            foreach (Camera camera in removedCameras)
            {
                ReplayBatch batch = cameraBatches[camera];
                if (batch == cameraBatch) { cameraBatch = new ReplayBatch(); activeBatch = cameraBatch; }
                ReleaseBatch(batch);
                cameraBatches.Remove(camera);
            }
            cameraBatch.WaitingForDepth = overlayBatch.WaitingForDepth = false;
        }

        protected virtual void OnDisable()
        {
            if (SceneProbe == this) SceneProbe = null;
            Canvas.preWillRenderCanvases -= PrepareNativeUpdate;
            Canvas.willRenderCanvases -= SuppressNative;
            RenderPipelineManager.beginCameraRendering -= CompleteFrame;
            RestoreNative();
            ReleasePanelResources();
            foreach (ReplayBatch batch in cameraBatches.Values) ReleaseBatch(batch);
            cameraBatches.Clear();
            ReleaseBatch(cameraBatch);
            cameraBatch = new ReplayBatch();
            ReleaseOverlayBatch();
            activeBatch = cameraBatch;
            Ordered.Clear();
            masks.Clear();
            renderingCamera = null;
        }

        static void ReleaseBatch(ReplayBatch batch)
        {
            foreach (Entry entry in batch.Entries.Values) entry.Dispose();
            batch.Entries.Clear();
            batch.CaptureFrame = batch.SubmittedFrame = -1;
            batch.WaitingForDepth = false;
            batch.Commands?.Release();
            batch.Commands = null;
            CameraCompositionContext.ReleaseTexture(ref batch.Result);
            CameraCompositionContext.ReleaseTexture(ref batch.Resolved);
            CameraCompositionContext.ReleaseTexture(ref batch.OverlayRaster);
            batch.Ordered.Clear();
        }

        // 旧 Base 可能已改为 Overlay。确认类型后才允许读取 Stack，避免访问无效列表。
        bool HasOverlayOwner()
        {
            if (!overlayBaseCamera || !overlayBaseCamera.isActiveAndEnabled || overlayBaseCamera.targetTexture
                || overlayBaseCamera.rect != new Rect(0, 0, 1, 1)
                || !overlayBaseCamera.TryGetComponent(out UniversalAdditionalCameraData data)
                || data.renderType != CameraRenderType.Base || data.scriptableRenderer is not UniversalRenderer) return false;

            Camera lastCamera = overlayBaseCamera;
            var stack = data.cameraStack;
            if (stack == null) return false;
            foreach (Camera camera in stack)
                if (camera && camera.isActiveAndEnabled) lastCamera = camera;
            if (lastCamera != overlayBatch.Camera) return false;
            CameraCompositionFeature feature = CameraCompositionFeature.FindForCamera(lastCamera);
            return feature && feature.EnableUIBlur;
        }

        void ReleaseOverlayBatch()
        {
            RestoreBatch(overlayBatch);
            ReleaseBatch(overlayBatch);
            overlayBatch.Camera = null;
            overlayBaseCamera = null;
            overlayBatch.Diagnostic = overlayBatch.PreviousDiagnostic = overlayBatch.OrderTrace = null;
            overlayBatch.DrawCount = 0;
        }

        void SuppressNative()
        {
            if (!IsOverlayPhase && overlayBatch.Commands != null && !HasOverlayOwner()) ReleaseOverlayBatch();
            if (!preparing && !capturing && mode != ProbeMode.Native) DiscoverNativeEntries();
            Camera[] activeCameras = CameraLayerCompositionRuntime.GetCanvasPreflightCameras();
            foreach (ReplayBatch batch in cameraBatches.Values) SuppressBatch(batch, activeCameras);
            SuppressBatch(overlayBatch, activeCameras);
        }

        void DiscoverNativeEntries()
        {
            // Canvas 注册表已完成本次重建，但原生批次还未提取。在这个时间点登记新增图元，
            // 否则等到相机剔除前才发现它们，会让出生帧同时出现原生绘制和接管绘制。
            foreach (Canvas root in FindObjectsOfType<Canvas>())
            {
                if (!root.isRootCanvas || !root.isActiveAndEnabled) continue;
                ReplayBatch batch;
                if (root.renderMode == RenderMode.ScreenSpaceOverlay)
                {
                    if (!overlayBaseCamera || root.targetDisplay != overlayBaseCamera.targetDisplay) continue;
                    batch = overlayBatch;
                }
                else if (root.renderMode == RenderMode.ScreenSpaceCamera && root.worldCamera && root.worldCamera.isActiveAndEnabled)
                {
                    CameraCompositionFeature feature = CameraCompositionFeature.FindForCamera(root.worldCamera);
                    if (!feature || !feature.EnableUIBlur) continue;
                    // 已登记 Renderer 的相机重新启用时，原生批次可能早于本次相机回调建立。
                    batch = GetCameraBatch(root.worldCamera);
                }
                else continue;
                root.GetComponentsInChildren(false, nativeGraphics);
                foreach (Graphic graphic in nativeGraphics)
                {
                    if (!graphic.isActiveAndEnabled || !graphic.canvas || graphic.canvas.rootCanvas != root) continue;
                    if (batch != overlayBatch && (root.worldCamera.cullingMask & (1 << graphic.gameObject.layer)) == 0) continue;
                    CanvasRenderer renderer = graphic.canvasRenderer;
                    // 不支持的材质必须保留整个批次的原生绘制；后续采集会给出完整诊断。
                    Material material = renderer.materialCount > 0 ? renderer.GetMaterial(0) : null;
                    if (renderer.materialCount > 1 || renderer.popMaterialCount > 1
                        || material && !IsSupportedShader(material.shader.name))
                    {
                        batch.Diagnostic = $"合成不支持图元的材质配置：{graphic.name}。";
                        RestoreBatch(batch);
                        break;
                    }
                    if (!batch.Entries.ContainsKey(graphic))
                        batch.Entries.Add(graphic, new Entry { Graphic = graphic, RootCanvas = root, Culled = renderer.cull });
                }
            }
        }

        static bool IsSupportedShader(string shaderName) => shaderName == ShaderNames.DefaultUI || shaderName == ShaderNames.ImagePro
            || shaderName.StartsWith(ShaderNames.TextMeshProPrefix) && shaderName.IndexOf(ShaderNames.DistanceFieldKeyword, StringComparison.Ordinal) >= 0;

        internal static bool IsAlphaOnlyTexture(Texture texture)
        {
            if (!texture) return false;
            if (texture is Texture2D texture2D && texture2D.format == TextureFormat.Alpha8) return true;
            return texture.graphicsFormat != GraphicsFormat.None && GraphicsFormatUtility.IsAlphaOnlyFormat(texture.graphicsFormat);
        }

        void SuppressBatch(ReplayBatch batch, Camera[] activeCameras)
        {
            if (preparing && batch == CurrentBatch || mode == ProbeMode.Native
                || batch.Entries.Count == 0
                || !string.IsNullOrEmpty(batch.Diagnostic)) return;
            bool overlay = batch == overlayBatch;
            Camera camera = overlay ? overlayBatch.Camera : batch.Camera;
            if (!camera || !camera.isActiveAndEnabled || CameraCompositionContext.IsOverlayReplayDeferred(camera)
                || !CameraLayerCompositionRuntime.CanSuppressCanvas(camera, activeCameras)
                || (overlay && (CameraLayerCompositionRuntime.GetState(camera)?.Diagnostic != null
                    || activeCameras == null && !CameraCompositionContext.IsLastScreenStack(overlayBaseCamera))))
            {
                RestoreBatch(batch);
                return;
            }
            if (overlay && activeCameras != null)
            {
                // 已登记的 Overlay 批次只有在所属 Base 仍是最终屏幕输出时才能提前抑制。
                foreach (Camera candidate in activeCameras)
                    if (candidate && candidate != overlayBaseCamera && candidate.cameraType == CameraType.Game
                        && !candidate.targetTexture && candidate.targetDisplay == overlayBaseCamera.targetDisplay
                        && candidate.depth >= overlayBaseCamera.depth
                        && (!candidate.TryGetComponent(out UniversalAdditionalCameraData data) || data.renderType == CameraRenderType.Base))
                    {
                        RestoreBatch(batch);
                        return;
                    }
            }
            CameraCompositionFeature feature = CameraCompositionFeature.FindForCamera(camera);
            if (!feature || !feature.EnableUIBlur) return;
            // 后续 Canvas 更新可能恢复剔除状态，两个阶段都要重新抑制，不能让已采集的另一批次恢复原生绘制。
            foreach (Entry entry in batch.Entries.Values)
            {
                if (!entry.Graphic || !entry.Graphic.isActiveAndEnabled || !entry.RootCanvas
                    || !entry.RootCanvas.isActiveAndEnabled || !entry.Graphic.canvas
                    || entry.Graphic.canvas.rootCanvas != entry.RootCanvas
                    || entry.RootCanvas.renderMode != (batch == overlayBatch ? RenderMode.ScreenSpaceOverlay : RenderMode.ScreenSpaceCamera)) continue;
                // 图元可能在两次采集之间换根、换相机或修改输出条件，旧批次不能继续抑制新归属的原生绘制。
                if (overlay && entry.RootCanvas.targetDisplay != overlayBaseCamera.targetDisplay) continue;
                if (!overlay && (entry.RootCanvas.worldCamera != camera
                    || (camera.cullingMask & (1 << entry.Graphic.gameObject.layer)) == 0)) continue;
                entry.Graphic.canvasRenderer.cull = true;
                entry.Suppressed = true;
            }
        }

        void PrepareNativeUpdate()
        {
            // 编辑器同一帧可能发生多次布局/图元更新。每次更新前都必须解除临时剔除，
            // 否则 Graphic.Rebuild 会跳过脏网格，下一次采集仍读到旧颜色或旧几何。
            if (preparing || capturing) RestoreCurrentBatch();
            else RestoreNative();
        }

        internal void RestoreNative()
        {
            foreach (ReplayBatch batch in cameraBatches.Values) RestoreBatch(batch);
            RestoreBatch(overlayBatch);
        }

        protected void RestoreCurrentBatch() => RestoreBatch(CurrentBatch);

        static void RestoreBatch(ReplayBatch batch)
        {
            // 在 EventSystem.Update 前解除临时剔除，否则 GraphicRaycaster 会跳过所有接管图元。
            foreach (Entry entry in batch.Entries.Values)
            {
                if (!entry.Suppressed || !entry.Graphic) continue;
                entry.Graphic.canvasRenderer.cull = entry.Culled;
                entry.Suppressed = false;
                entry.Graphic.OnCullingChanged();
            }
        }

        internal virtual void PrepareFrame()
        {
            SceneProbe = this;
            if (!CameraCompositionContext.IsRegistered(RenderingCamera)) return;
            if (mode == ProbeMode.Native || preparing || capturing
                || CaptureFrame == FrameId) return;
            // 运行时按批次自动发现所属根 Canvas。
            RenderMode renderMode = IsOverlayPhase ? RenderMode.ScreenSpaceOverlay : RenderMode.ScreenSpaceCamera;
            captureCanvas = null;
            foreach (Canvas canvas in FindObjectsOfType<Canvas>())
                if (canvas.isRootCanvas && canvas.isActiveAndEnabled && canvas.renderMode == renderMode
                    && (IsOverlayPhase || canvas.worldCamera == RenderingCamera)
                    && (OutputCamera.targetTexture || canvas.targetDisplay == OutputCamera.targetDisplay))
                {
                    captureCanvas = canvas;
                    break;
                }
            if (!captureCanvas)
            {
                RestoreCurrentBatch();
                // 根退出或切换模式后释放该批次缓存，避免遗留图元在另一批次准备时再次被抑制。
                foreach (Entry entry in CurrentBatch.Entries.Values) entry.Dispose();
                CurrentBatch.Entries.Clear();
                CurrentBatch.Ordered.Clear();
                CurrentBatch.Commands.Clear();
                CameraCompositionContext.ReleaseTexture(ref CurrentBatch.Result);
                CameraCompositionContext.ReleaseTexture(ref CurrentBatch.Resolved);
                CameraCompositionContext.ReleaseTexture(ref CurrentBatch.OverlayRaster);
                CurrentBatch.Diagnostic = null;
                CurrentBatch.DrawCount = 0;
                CurrentBatch.OrderTrace = null;
                return;
            }
            // 新增图元的 absoluteDepth 在原生批处理完成前为 -1。
            // 在剔除前显式完成 Canvas 更新，既包含本帧 LateUpdate 的布局修改，也早于原生批次提取。
            preparing = true;
            try
            {
                RestoreCurrentBatch();
                Canvas.ForceUpdateCanvases();
            }
            finally
            {
                preparing = false;
            }
            CaptureAndReplay();
            // 将本帧新纹理和剔除状态同步到原生批次，不再次执行接管命令。
            Canvas.ForceUpdateCanvases();
            if (CurrentBatch.WaitingForDepth)
            {
                // 新图元第一次更新可能尚未分配深度，原生批处理完成后在同次相机提交内重试。
                CaptureAndReplay();
                Canvas.ForceUpdateCanvases();
                if (CaptureFrame != FrameId)
                {
                    CurrentBatch.WaitingForDepth = false;
                    RestoreCurrentBatch();
                }
            }
        }

        void CompleteFrame(ScriptableRenderContext context, Camera camera)
        {
#if UNITY_EDITOR
            // 两个视图共用原生 Canvas 批次。场景相机只补绘已被游戏视图剔除的图元，
            // 场景相机只负责几何投影，模糊面板读取游戏视图已生成的独立输出。
            if (camera.cameraType == CameraType.SceneView && mode == ProbeMode.Replay
                && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline)
            {
                sceneCanvasPass ??= new SceneCanvasPass
                {
                    Owner = this,
                    renderPassEvent = RenderPassEvent.AfterRenderingTransparents
                };
                pipeline.scriptableRenderer?.EnqueuePass(sceneCanvasPass);
                return;
            }
#endif
            if (camera.cameraType != CameraType.Game) return;
            renderingCamera = camera;
            cameraBatch = GetCameraBatch(camera);
            // 同一相机也可能在本帧被多个 Stack 提交，不能仅用 Time.frameCount 去重。
            cameraBatch.CaptureFrame = cameraBatch.SubmittedFrame = -1;
            overlayBatch.CaptureFrame = overlayBatch.SubmittedFrame = -1;
            cameraBatch.WaitingForDepth = overlayBatch.WaitingForDepth = false;
            activeBatch = cameraBatch;
        }

#if UNITY_EDITOR
        void DrawSceneBatch(ReplayBatch batch, Camera camera, CommandBuffer commands)
        {
            // 后续离屏相机可能已重置屏幕批次的提交帧号，按实际被抑制的图元判断。
            if (!batch.Result || !string.IsNullOrEmpty(batch.Diagnostic)) return;
            masks.Clear();
            foreach (Entry entry in batch.Ordered)
            {
                Graphic graphic = entry.Graphic;
                if (!entry.Suppressed || !graphic || !graphic.isActiveAndEnabled || !entry.RootCanvas || !entry.RootCanvas.isActiveAndEnabled
                    || !graphic.canvas || graphic.canvas.rootCanvas != entry.RootCanvas || !entry.Mesh
                    || !entry.Material || (camera.cullingMask & (1 << graphic.gameObject.layer)) == 0
                    || !UnityEditor.SceneManagement.StageUtility.IsGameObjectRenderedByCamera(graphic.gameObject, camera)
                    || UnityEditor.SceneVisibilityManager.instance.IsHidden(graphic.gameObject)) continue;

                // 退出遮罩子树时按相反顺序恢复模板，避免裁掉后面的兄弟节点。
                while (masks.Count > 0)
                {
                    Entry mask = masks[masks.Count - 1];
                    if (entry.SortCanvas == mask.SortCanvas && graphic.transform.IsChildOf(mask.Graphic.transform)) break;
                    commands.DrawMesh(mask.Mesh, mask.RootCanvas.transform.localToWorldMatrix, mask.PopMaterial, 0, 0, mask.Properties);
                    masks.RemoveAt(masks.Count - 1);
                }
                // 复用面板属性块中的 _BlurTex 和 _CropRegion，不在场景相机重新采集背景。
                Material material = entry.Material;
                if (graphic is ImagePro panel && material.IsKeywordEnabled("BLUR"))
                {
                    if (!entry.SceneMaterial || entry.SceneMaterial.shader != material.shader)
                    {
                        UIBlurCompositionResources.Destroy(entry.SceneMaterial);
                        entry.SceneMaterial = new Material(material) { hideFlags = HideFlags.HideAndDontSave };
                    }
                    else entry.SceneMaterial.CopyPropertiesFromMaterial(material);
                    if (panel.BlurEnabled && entry.Properties.GetTexture("_BlurTex") is RenderTexture output
                        && output && output.IsCreated())
                    {
                        entry.SceneMaterial.SetMatrix("_GameClipFromCanvas", entry.GameClipFromCanvas);
                        entry.SceneMaterial.SetFloat("_GameProjectionSign", entry.GameProjectionSign);
                    }
                    else entry.SceneMaterial.DisableKeyword("BLUR");
                    material = entry.SceneMaterial;
                }
                commands.DrawMesh(entry.Mesh, entry.RootCanvas.transform.localToWorldMatrix, material, 0, 0, entry.Properties);
                if (entry.PopMaterial && graphic.canvasRenderer.popMaterialCount > 0) masks.Add(entry);
            }
            for (int i = masks.Count - 1; i >= 0; i--)
            {
                Entry mask = masks[i];
                commands.DrawMesh(mask.Mesh, mask.RootCanvas.transform.localToWorldMatrix, mask.PopMaterial, 0, 0, mask.Properties);
            }
        }
#endif

        internal void PrepareCamera(Camera camera, CameraCompositionFeature feature, bool prepareOverlay, RenderTextureDescriptor targetDescriptor)
        {
            renderingCamera = camera;
            cameraBatch = GetCameraBatch(camera);
            activeBatch = cameraBatch;
            cameraBatch.TargetDescriptor = targetDescriptor;
            cameraBatch.CaptureFrame = cameraBatch.SubmittedFrame = -1;
            overlayBatch.CaptureFrame = overlayBatch.SubmittedFrame = -1;
            cameraBatch.WaitingForDepth = overlayBatch.WaitingForDepth = false;
            if (prepareOverlay && !feature.EnableUIBlur && overlayBatch.Commands != null) ReleaseOverlayBatch();
#if UNITY_EDITOR
            if (IsEditorPreview)
            {
                // 编辑态的同一 Time.frameCount 内可能多次重绘，也可能交错绘制 Scene 视图。
                // 每次 Game 相机入口独立编号，场景视图的原生绘制不占用编号。
                editorFrame++;
                Update();
            }
#endif
            if (!feature.EnableUIBlur) return;
            PrepareFrame();
            if (!prepareOverlay) return;
            activeBatch = overlayBatch;
            overlayBatch.Commands ??= new CommandBuffer { name = "BlurUI Composition - overlay replay" };
            overlayBatch.Camera = camera;
            overlayBaseCamera = OutputCamera;
            overlayBatch.TargetDescriptor = targetDescriptor;
            // 原生屏幕 Overlay 在最终 resolve 后绘制，不继承场景几何的 MSAA。
            overlayBatch.TargetDescriptor.msaaSamples = 1;
            try
            {
                PrepareFrame();
            }
            finally
            {
                activeBatch = cameraBatch;
            }
        }

        ReplayBatch GetCameraBatch(Camera camera)
        {
            if (!cameraBatches.TryGetValue(camera, out ReplayBatch batch))
            {
                batch = new ReplayBatch { Camera = camera, Commands = new CommandBuffer { name = "BlurUI Composition - camera replay" } };
                cameraBatches.Add(camera, batch);
            }
            return batch;
        }

        internal void ExecuteWithScene(ScriptableRenderContext context, RenderTargetIdentifier scene, bool overlay = false)
        {
            ReplayBatch previousBatch = CurrentBatch;
            activeBatch = overlay ? overlayBatch : cameraBatch;
            try
            {
                ExecuteBatch(context, scene);
            }
            finally
            {
                activeBatch = previousBatch;
            }
        }

        void ExecuteBatch(ScriptableRenderContext context, RenderTargetIdentifier scene)
        {
            if (!CurrentBatch.Result || !string.IsNullOrEmpty(Diagnostic) || SubmittedFrame == FrameId) return;
            bool direct = CurrentBatch.Result.antiAliasing > 1 && mode == ProbeMode.Replay;
            if (direct) RecordReplay(scene, true);
            else
            {
                if (CurrentBatch.Result.antiAliasing > 1) RecordReplay(CurrentBatch.Result, true);
                CommandBuffer background = CommandBufferPool.Get("BlurUI Composition - scene background");
                if (IsOverlayPhase) background.Blit(scene, CurrentBatch.OverlayRaster, new Vector2(1, -1), new Vector2(0, 1));
                else background.Blit(scene, CurrentBatch.Result);
                context.ExecuteCommandBuffer(background);
                CommandBufferPool.Release(background);
            }
            context.ExecuteCommandBuffer(CurrentBatch.Commands);
            if (mode == ProbeMode.Replay || IsOverlayPhase)
            {
                CommandBuffer present = CommandBufferPool.Get("BlurUI Composition - camera output");
                if (IsOverlayPhase) present.Blit(CurrentBatch.OverlayRaster, CurrentBatch.Result, new Vector2(1, -1), new Vector2(0, 1));
                if (direct) present.Blit(scene, CurrentBatch.Result);
                else if (mode == ProbeMode.Replay) present.Blit(CurrentBatch.Result, scene);
                context.ExecuteCommandBuffer(present);
                CommandBufferPool.Release(present);
            }
            SubmittedFrame = FrameId;
            ReplayCount++;
        }

        void CaptureAndReplay()
        {
            if (capturing || preparing || !captureCanvas) return;
#if UNITY_EDITOR
            if (!Application.isPlaying && !IsEditorPreview) return;
#endif
            capturing = true;
            try
            {
                RestoreCurrentBatch();
                CurrentBatch.WaitingForDepth = false;
                Diagnostic = null;
                if (mode == ProbeMode.Native) return;
                RenderMode renderMode = IsOverlayPhase ? RenderMode.ScreenSpaceOverlay : RenderMode.ScreenSpaceCamera;
                if (!captureCanvas.isRootCanvas || captureCanvas.renderMode != renderMode)
                {
                    Diagnostic = $"合成入口必须是 {renderMode} 根 Canvas。";
                    return;
                }
                Camera activeCamera = RenderingCamera;
                if (!activeCamera || activeCamera.stereoEnabled)
                {
                    Diagnostic = "UI 合成需要非 XR 的 Game 相机。";
                    return;
                }
                roots.Clear();
                foreach (Canvas other in FindObjectsOfType<Canvas>())
                {
                    if (!other.isRootCanvas || !other.isActiveAndEnabled) continue;
                    if (other.renderMode != renderMode || !IsOverlayPhase && other.worldCamera != activeCamera
                        || !OutputCamera.targetTexture && other.targetDisplay != OutputCamera.targetDisplay) continue;
                    roots.Add(other);
                }

                // ===== 收集本帧图元并移除失效缓存 =====
                graphics.Clear();
                foreach (Canvas root in roots)
                {
                    root.GetComponentsInChildren(false, rootGraphics);
                    foreach (Graphic graphic in rootGraphics)
                        if (graphic.isActiveAndEnabled && graphic.canvas && graphic.canvas.rootCanvas == root
                            && (IsOverlayPhase || (activeCamera.cullingMask & (1 << graphic.gameObject.layer)) != 0)) graphics.Add(graphic);
                }
                removed.Clear();
                foreach (Graphic graphic in CurrentBatch.Entries.Keys)
                    if (!graphic || !graphics.Contains(graphic)) removed.Add(graphic);
                foreach (Graphic graphic in removed)
                {
                    CurrentBatch.Entries[graphic].Dispose();
                    CurrentBatch.Entries.Remove(graphic);
                }

                // ===== 采集图元与原生排序 =====
                if (!TryCaptureEntries(activeCamera) || !TrySortEntries()) return;

                // ===== 独立颜色与模板目标 =====
                EnsureBatchTargets();
                int samples = Mathf.Max(1, CurrentBatch.TargetDescriptor.msaaSamples);
                // 同帧调整 sibling 后 depth 也可能尚未更新，场景合成统一在剔除前锁定。
                if (CurrentBatch.WaitingForDepth)
                {
                    SuppressNative();
                    return;
                }
                if (samples == 1) RecordReplay(IsOverlayPhase ? CurrentBatch.OverlayRaster : CurrentBatch.Result, false);
                CaptureFrame = FrameId;

                // 数据全部成功取得后才抑制原生绘制；异常时保留可见的原生 UI。
                SuppressNative();
            }
            catch (Exception exception)
            {
                RestoreCurrentBatch();
                Diagnostic = exception.ToString();
            }
            finally
            {
                if (!string.IsNullOrEmpty(Diagnostic))
                {
                    CurrentBatch.WaitingForDepth = false;
                    RestoreCurrentBatch();
                    if (Diagnostic != CurrentBatch.PreviousDiagnostic) Debug.LogWarning(Diagnostic, this);
                }
                CurrentBatch.PreviousDiagnostic = Diagnostic;
                capturing = false;
            }
        }

        bool TryCaptureEntries(Camera activeCamera)
        {
            Ordered.Clear();
            foreach (Graphic graphic in graphics)
            {
                if (!graphic.isActiveAndEnabled || !graphic.canvas) continue;
                if (!IsOverlayPhase && (activeCamera.cullingMask & (1 << graphic.gameObject.layer)) == 0) continue;
                if (graphic is ImagePro blurGraphic && blurGraphic.BlurEnabled
                    && (graphic.canvas.additionalShaderChannels & AdditionalCanvasShaderChannels.TexCoord3) == 0)
                {
                    Diagnostic = $"模糊面板所在 Canvas 缺少 TexCoord3，原生批处理会丢失混合参数：{graphic.canvas.name}。";
                    return false;
                }
                CanvasRenderer renderer = graphic.canvasRenderer;
                if (renderer.materialCount > 1 || renderer.popMaterialCount > 1)
                {
                    Diagnostic = $"尚未验证多材质 CanvasRenderer：{graphic.name}。";
                    return false;
                }
                if (!CurrentBatch.Entries.TryGetValue(graphic, out Entry entry))
                {
                    entry = new Entry
                    {
                        Graphic = graphic
                    };
                    CurrentBatch.Entries.Add(graphic, entry);
                }
                entry.Culled = renderer.cull;
                if (!entry.Culled && graphic.depth < 0) CurrentBatch.WaitingForDepth = true;
                entry.SortCanvas = MaskUtilities.FindRootSortOverrideCanvas(graphic.transform).GetComponent<Canvas>();
                entry.RootCanvas = graphic.canvas.rootCanvas;
                Mesh sourceMesh = renderer.GetMesh();
                if (entry.Culled || !sourceMesh || sourceMesh.vertexCount == 0 || renderer.materialCount == 0) continue;
                UIBlurCompositionResources.Destroy(entry.Mesh);
                entry.Mesh = Instantiate(sourceMesh);
                entry.Mesh.name = $"Replay {graphic.name}";
                entry.Mesh.hideFlags = HideFlags.HideAndDontSave;
                if (entry.Mesh.subMeshCount != 1)
                {
                    Diagnostic = $"尚未验证单 Renderer 多子网格：{graphic.name}。";
                    return false;
                }

                Material actualMaterial = renderer.GetMaterial(0);
                if (!actualMaterial) continue;
                string shaderName = actualMaterial.shader.name;
                if (shaderName.StartsWith(ShaderNames.TextMeshProPrefix)
                    && shaderName.IndexOf(ShaderNames.DistanceFieldKeyword, StringComparison.Ordinal) < 0)
                {
                    Diagnostic = $"相机合成暂只接管 TMP Distance Field 材质，其他 TMP 混合方式需单独验证：{shaderName}。";
                    return false;
                }
                if (shaderName != ShaderNames.DefaultUI && shaderName != ShaderNames.ImagePro
                    && !shaderName.StartsWith(ShaderNames.TextMeshProPrefix))
                {
                    Diagnostic = $"合成不支持此 Shader 的顶点空间与属性约定：{shaderName}。";
                    return false;
                }
                Shader replayShader = actualMaterial.shader;
                if (shaderName == ShaderNames.DefaultUI) replayShader = Shader.Find(ShaderNames.CompositionUI);
                if (!replayShader) throw new InvalidOperationException("缺少 CompositionUI Shader。");
                if (!entry.Material || entry.Material.shader != replayShader)
                {
                    UIBlurCompositionResources.Destroy(entry.Material);
                    entry.Material = new Material(replayShader) { hideFlags = HideFlags.HideAndDontSave };
                }
                entry.Material.CopyPropertiesFromMaterial(actualMaterial);
                entry.Properties.Clear();
                // TMP 直接将字体图集保存在材质上；其主文字对象的 Graphic.mainTexture 仍可能是白图。
                bool isTmp = shaderName.StartsWith(ShaderNames.TextMeshProPrefix);
                Texture texture = isTmp ? actualMaterial.mainTexture : graphic.mainTexture;
                Texture resolvedTexture = texture ? texture : Texture2D.whiteTexture;
                entry.Properties.SetTexture("_MainTex", resolvedTexture);
                if (!isTmp)
                {
                    // 原生 CanvasRenderer 会为 Alpha8（如旧版 UI.Text 字体图集）注入 _TextureSampleAdd = (1,1,1,0)，
                    // 重放路径需显式补齐，否则 RGB 通道采样为 0 会导致文字变黑。
                    entry.Properties.SetVector("_TextureSampleAdd", IsAlphaOnlyTexture(resolvedTexture) ? new Vector4(1f, 1f, 1f, 0f) : Vector4.zero);
                }
                entry.Properties.SetFloat("unity_GUIZTestMode", (float)CompareFunction.Always);
                entry.Properties.SetInt("_UIVertexColorAlwaysGammaSpace", 0);

                // 原生批处理使用 Canvas 坐标。将顶点转到根 Canvas 后，裁剪矩形和 TMP 的屏幕缩放才有统一基准。
                Matrix4x4 toCanvas = entry.RootCanvas.transform.worldToLocalMatrix * graphic.transform.localToWorldMatrix;
                entry.Mesh.GetVertices(vertices);
                for (int i = 0; i < vertices.Count; i++) vertices[i] = toCanvas.MultiplyPoint3x4(vertices[i]);
                entry.Mesh.SetVertices(vertices);
                entry.Mesh.GetColors(colors);
                Color rendererColor = renderer.GetColor();
                rendererColor.a *= renderer.GetInheritedAlpha();
                for (int i = 0; i < colors.Count; i++)
                {
                    Color color = (Color)colors[i] * rendererColor;
                    // 原生批处理最终上传的是八位顶点颜色，浮点上传会使暗色区域出现可测的量化差异。
                    colors[i] = QualitySettings.activeColorSpace == ColorSpace.Linear ? (Color32)color.linear : (Color32)color;
                }
                entry.Mesh.SetColors(colors);

                if (renderer.hasRectClipping)
                {
                    if (!(graphic is MaskableGraphic maskable) || !maskable.maskable)
                    {
                        Diagnostic = $"无法从标准 RectMask2D 恢复自定义裁剪：{graphic.name}。";
                        return false;
                    }
                    RectMask2D clipper = MaskUtilities.GetRectMaskForClippable(maskable);
                    if (!clipper)
                    {
                        Diagnostic = $"CanvasRenderer 存在无公开矩形来源的裁剪：{graphic.name}。";
                        return false;
                    }
                    MaskUtilities.GetRectMasksForClip(clipper, rectMasks);
                    Rect clip = Clipping.FindCullAndClipWorldRect(rectMasks, out bool valid);
                    if (!valid) continue;
                    entry.Material.EnableKeyword("UNITY_UI_CLIP_RECT");
                    entry.Properties.SetVector("_ClipRect", new Vector4(clip.xMin, clip.yMin, clip.xMax, clip.yMax));
                    entry.Properties.SetFloat("_UIMaskSoftnessX", renderer.clippingSoftness.x);
                    entry.Properties.SetFloat("_UIMaskSoftnessY", renderer.clippingSoftness.y);
                    // TMP 的 _MaskSoftness 属于字体材质参数，原生 RectMask2D 不会覆盖它。
                }
                else entry.Material.DisableKeyword("UNITY_UI_CLIP_RECT");

                if (renderer.popMaterialCount > 0)
                {
                    Material pop = renderer.GetPopMaterial(0);
                    if (!entry.PopMaterial || entry.PopMaterial.shader != pop.shader)
                    {
                        UIBlurCompositionResources.Destroy(entry.PopMaterial);
                        entry.PopMaterial = new Material(pop) { hideFlags = HideFlags.HideAndDontSave };
                    }
                    entry.PopMaterial.CopyPropertiesFromMaterial(pop);
                }
                Ordered.Add(entry);
            }
            return true;
        }

        bool TrySortEntries()
        {
            // Overlay 沿用 Canvas 批处理给出的 renderOrder/depth，不受相机剔除层与 worldCamera 影响。
            // Camera 先比较 Sorting Layer 的实际顺序值和 sortingOrder，再比较域内绝对深度。
            // 不同 Camera 排序域同键时缺乏已验证的公开顺序，明确拒绝，避免按层级猜测。
            Ordered.Sort((a, b) =>
            {
                if (!IsOverlayPhase && a.SortCanvas != b.SortCanvas)
                {
                    int layer = SortingLayer.GetLayerValueFromID(a.SortCanvas.sortingLayerID)
                        .CompareTo(SortingLayer.GetLayerValueFromID(b.SortCanvas.sortingLayerID));
                    if (layer != 0) return layer;
                    int sorting = a.SortCanvas.sortingOrder.CompareTo(b.SortCanvas.sortingOrder);
                    if (sorting != 0) return sorting;
                }
                int order = a.SortCanvas.renderOrder.CompareTo(b.SortCanvas.renderOrder);
                return order != 0 ? order : a.Graphic.depth.CompareTo(b.Graphic.depth);
            });
            for (int i = 1; !CurrentBatch.WaitingForDepth && i < Ordered.Count; i++)
            {
                Entry a = Ordered[i - 1];
                Entry b = Ordered[i];
                if (!IsOverlayPhase && a.SortCanvas != b.SortCanvas
                    && a.SortCanvas.sortingLayerID == b.SortCanvas.sortingLayerID
                    && a.SortCanvas.sortingOrder == b.SortCanvas.sortingOrder)
                {
                    Diagnostic = $"Camera 排序域使用相同 Sorting Layer 和 Order，尚未验证其先后：{a.SortCanvas.name} / {b.SortCanvas.name}。";
                    return false;
                }
                if (a.SortCanvas == b.SortCanvas
                    && a.SortCanvas.renderOrder == b.SortCanvas.renderOrder && a.Graphic.depth == b.Graphic.depth)
                {
                    Diagnostic = $"原生排序信息存在歧义：{a.Graphic.name} / {b.Graphic.name}。";
                    return false;
                }
            }
            return true;
        }

        void EnsureBatchTargets()
        {
            RenderTextureDescriptor targetDescriptor = CurrentBatch.TargetDescriptor;
            int width = Mathf.Max(1, targetDescriptor.width > 0 ? targetDescriptor.width : OutputCamera.pixelWidth);
            int height = Mathf.Max(1, targetDescriptor.height > 0 ? targetDescriptor.height : OutputCamera.pixelHeight);
            RenderTextureFormat colorFormat = RenderTextureFormat.ARGBHalf;
            int samples = Mathf.Max(1, targetDescriptor.msaaSamples);
            if (!CurrentBatch.Result || !CurrentBatch.Result.IsCreated() || CurrentBatch.Result.width != width || CurrentBatch.Result.height != height
                || CurrentBatch.Result.format != colorFormat || CurrentBatch.Result.antiAliasing != samples)
            {
                CameraCompositionContext.ReleaseTexture(ref CurrentBatch.Result);
                CurrentBatch.Result = new RenderTexture(width, height, 24, colorFormat, RenderTextureReadWrite.Linear)
                {
                    name = "BlurUI Composition Result",
                    antiAliasing = samples,
                    bindTextureMS = false,
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp
                };
                CurrentBatch.Result.Create();
            }
            if (samples > 1 || IsOverlayPhase)
                CameraCompositionContext.EnsureTexture(ref CurrentBatch.Resolved, CurrentBatch.Result.descriptor, "BlurUI Resolved Input");
            else CameraCompositionContext.ReleaseTexture(ref CurrentBatch.Resolved);
            if (IsOverlayPhase)
                CameraCompositionContext.EnsureTexture(ref CurrentBatch.OverlayRaster, CurrentBatch.Result.descriptor, "BlurUI Overlay Raster", true);
        }

        // 多采样路径直接绘制相机颜色，独立附件只提供 UI 模板；单采样路径保留已有离屏重放。
        void RecordReplay(RenderTargetIdentifier target, bool direct)
        {
            int width = CurrentBatch.Result.width;
            int height = CurrentBatch.Result.height;
            RenderTexture depth = IsOverlayPhase ? CurrentBatch.OverlayRaster : CurrentBatch.Result;
            CurrentBatch.Commands.Clear();
            CurrentBatch.Commands.SetRenderTarget(target, depth);
            CurrentBatch.Commands.ClearRenderTarget(true, false, Color.black);
            CurrentBatch.Commands.SetViewport(new Rect(0, 0, width, height));
            Matrix4x4 projection = Matrix4x4.identity;
            Matrix4x4 view = Matrix4x4.identity;
            Matrix4x4 model = Matrix4x4.identity;
            Vector4 oldProjectionParams = Shader.GetGlobalVector("_ProjectionParams");
            Vector4 oldScreenParams = Shader.GetGlobalVector("_ScreenParams");
            CurrentBatch.Commands.SetGlobalVector("_ScreenParams", new Vector4(width, height, 1 + 1f / width, 1 + 1f / height));
            DrawCount = 0;
            masks.Clear();
            System.Text.StringBuilder trace = new();
            Canvas currentRoot = null;

            // ===== 绘制与模板恢复 =====
            foreach (Entry entry in Ordered)
            {
                while (masks.Count > 0)
                {
                    Entry mask = masks[masks.Count - 1];
                    if (entry.SortCanvas == mask.SortCanvas && entry.Graphic.transform.IsChildOf(mask.Graphic.transform)) break;
                    CurrentBatch.Commands.DrawMesh(mask.Mesh, model, mask.PopMaterial, 0, 0, mask.Properties);
                    trace.AppendLine($"POP {mask.Graphic.name}");
                    DrawCount++;
                    masks.RemoveAt(masks.Count - 1);
                }
                if (currentRoot != entry.RootCanvas)
                {
                    currentRoot = entry.RootCanvas;
                    if (IsOverlayPhase)
                    {
                        Rect rect = ((RectTransform)currentRoot.transform).rect;
                        // 使用屏幕相同的左上填充方向，只在输入/输出纹理上翻转 Y。
                        // 几何整体偏移无法同时修正水平边和斜边恰好落在像素中心时的覆盖规则。
                        projection = GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(rect.xMin, rect.xMax, rect.yMin, rect.yMax, -1000, 1000), true);
                        view = Matrix4x4.identity;
                        model = Matrix4x4.identity;
                        CurrentBatch.Commands.SetGlobalVector("_ProjectionParams", new Vector4(-1, -1000, 1000, 0.001f));
                    }
                    else
                    {
                        // TMP 保留真实相机投影及根 Canvas 的世界缩放。
                        Camera camera = currentRoot.worldCamera;
                        Matrix4x4 cameraProjection = camera.projectionMatrix;
                        // URP Overlay 继承 Base 视口，透视投影使用同一宽高比。
                        if (camera != OutputCamera && !camera.orthographic && camera.pixelRect != OutputCamera.pixelRect)
                            cameraProjection.m00 = cameraProjection.m00 * camera.aspect / ((float)width / height);
                        projection = GL.GetGPUProjectionMatrix(cameraProjection, false);
                        view = camera.worldToCameraMatrix;
                        model = currentRoot.transform.localToWorldMatrix;
                        CurrentBatch.Commands.SetGlobalVector("_ProjectionParams", new Vector4(1, camera.nearClipPlane, camera.farClipPlane, 1 / camera.farClipPlane));
                    }
                    CurrentBatch.Commands.SetViewProjectionMatrices(view, projection);
                    trace.AppendLine($"ROOT {currentRoot.name} [{currentRoot.renderMode}]");
                }
                RenderTexture blurSource = CurrentBatch.Result;
                if (entry.Graphic is ImagePro { BlurEnabled: true } && (direct || IsOverlayPhase))
                {
                    // 仅解析模糊读取的快照；继续在原多采样颜色/模板上绘制，避免重叠边缘被重复解析。
                    if (IsOverlayPhase) CurrentBatch.Commands.Blit(target, CurrentBatch.Resolved, new Vector2(1, -1), new Vector2(0, 1));
                    else CurrentBatch.Commands.Blit(target, CurrentBatch.Resolved);
                    blurSource = CurrentBatch.Resolved;
                }
                if (entry.Graphic is ImagePro mpImage && mpImage.BlurEnabled
                    && TryRecordBlur(mpImage, CurrentBatch.Commands, blurSource, out Texture output))
                {
                    entry.Material.EnableKeyword("BLUR");
                    entry.Properties.SetTexture("_BlurTex", output);
#if UNITY_EDITOR
                    // 网格顶点已在根 Canvas 局部空间。记录生成该纹理时的完整投影，
                    // 避免切换相机、移动场景视角或修改 Stack 后使用另一套采样坐标。
                    Matrix4x4 gameViewProjection = projection * view;
                    entry.GameClipFromCanvas = gameViewProjection * model;
                    // 对齐着色器中屏幕坐标的 Y 方向，Overlay 的纹理翻转仍由 _CropRegion 处理。
                    entry.GameProjectionSign = IsOverlayPhase || gameViewProjection.m11 < 0 ? -1f : 1f;
#endif
                    // Overlay 在翻转的栅格目标绘制，模糊输出已恢复普通纹理方向，采样时需要反向映射 Y。
                    entry.Properties.SetVector("_CropRegion", IsOverlayPhase ? new Vector4(0, 1, 1, 0) : new Vector4(0, 0, 1, 1));
                    // 模糊过程切换了颜色目标；恢复合成附件并保留原有模板值。
                    CurrentBatch.Commands.SetRenderTarget(target, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store,
                        depth, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store);
                    CurrentBatch.Commands.SetViewport(new Rect(0, 0, width, height));
                    CurrentBatch.Commands.SetViewProjectionMatrices(view, projection);
                    trace.AppendLine($"CAPTURE + BLUR {entry.Graphic.name}");
                }
                CurrentBatch.Commands.BeginSample(entry.Graphic.name);
                CurrentBatch.Commands.DrawMesh(entry.Mesh, model, entry.Material, 0, 0, entry.Properties);
                CurrentBatch.Commands.EndSample(entry.Graphic.name);
                trace.AppendLine($"{entry.SortCanvas.renderOrder}:{entry.Graphic.depth} {entry.Graphic.name} [layer={SortingLayer.GetLayerValueFromID(entry.SortCanvas.sortingLayerID)}, order={entry.SortCanvas.sortingOrder}]");
                if (entry.Graphic is ImagePro)
                    trace.AppendLine($"  keywords={string.Join(",", entry.Material.shaderKeywords)}, clip={entry.Properties.GetVector("_ClipRect")}, stencil={entry.Material.GetFloat("_Stencil")}, compare={entry.Material.GetFloat("_StencilComp")}");
                DrawCount++;
                if (entry.Graphic.canvasRenderer.popMaterialCount > 0) masks.Add(entry);
            }
            for (int i = masks.Count - 1; i >= 0; i--)
            {
                Entry mask = masks[i];
                CurrentBatch.Commands.DrawMesh(mask.Mesh, model, mask.PopMaterial, 0, 0, mask.Properties);
                trace.AppendLine($"POP {mask.Graphic.name}");
                DrawCount++;
            }
            CurrentBatch.Commands.SetGlobalVector("_ScreenParams", oldScreenParams);
            CurrentBatch.Commands.SetGlobalVector("_ProjectionParams", oldProjectionParams);
            OrderTrace = trace.ToString();
        }

        protected abstract void ReleasePanelResources();

        protected abstract bool TryRecordBlur(ImagePro image, CommandBuffer buffer, RenderTexture composition, out Texture output);

    }
}
