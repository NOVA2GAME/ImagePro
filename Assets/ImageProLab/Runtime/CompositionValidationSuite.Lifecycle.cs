using System;
using System.Collections;
using UnityEngine;

namespace Nova.IMGPro.CompositionLab
{
    public sealed partial class CompositionValidationSuite
    {
        IEnumerator ValidateLifecycle(string prefix, RenderMode renderMode)
        {
            Probe.Mode = CanvasReplayProbe.ProbeMode.Native;
            Probe.SourceCanvas.renderMode = renderMode;
            Camera.main.orthographic = true;
            Scope.sizeDelta = new Vector2(1080, 570);
            yield return null;
            FirstText.ForceMeshUpdate();
            SecondText.ForceMeshUpdate();
            yield return CompareCase(prefix + "-Baseline");

            ImagePro firstGraphic = First.GetComponent<ImagePro>();
            RenderTexture oldInput = First.Input;
            RenderTexture oldOutput = First.Output;
            yield return CompareCase(prefix + "-DisableComponent", () => First.enabled = false);
            AddLifecycleCheck(prefix + "/DisabledComponentReleased", !oldInput && !oldOutput && !First.Input && !First.Output);
            yield return CompareCase(prefix + "-EnableComponent", () => First.enabled = true);

            oldInput = First.Input;
            oldOutput = First.Output;
            yield return CompareCase(prefix + "-DisableBlur", () => firstGraphic.BlurEnabled = false);
            AddLifecycleCheck(prefix + "/DisabledBlurReleased", !oldInput && !oldOutput && !First.Input && !First.Output);
            yield return CompareCase(prefix + "-EnableBlur", () => firstGraphic.BlurEnabled = true);

            oldInput = First.Input;
            oldOutput = First.Output;
            yield return CompareCase(prefix + "-DisableGraphic", () => firstGraphic.enabled = false);
            AddLifecycleCheck(prefix + "/DisabledGraphicReleased", !oldInput && !oldOutput && !First.Input && !First.Output);
            yield return CompareCase(prefix + "-EnableGraphic", () => firstGraphic.enabled = true);

            oldInput = First.Input;
            oldOutput = First.Output;
            yield return CompareCase(prefix + "-DeactivateObject", () => First.gameObject.SetActive(false));
            AddLifecycleCheck(prefix + "/InactiveObjectReleased", !oldInput && !oldOutput);
            yield return CompareCase(prefix + "-ReactivateObject", () => First.gameObject.SetActive(true));

            oldInput = First.Input;
            oldOutput = First.Output;
            yield return CompareCase(prefix + "-RemoveComponent", () => Destroy(First));
            AddLifecycleCheck(prefix + "/RemovedComponentReleased", !oldInput && !oldOutput && !First);
            yield return CompareCase(prefix + "-AddComponent", () => First = firstGraphic.gameObject.AddComponent<CompositionBlurPanel>());

            // 临时面板替代 B 的层级位置，仍由同一原生前缀对照检查出生帧；原 B 在测试后恢复。
            CompositionBlurPanel original = First;
            GameObject temporary = null;
            yield return CompareCase(prefix + "-CreatePanel", () =>
            {
                original.gameObject.SetActive(false);
                temporary = Instantiate(original.gameObject, original.transform.parent);
                temporary.name = "Lifecycle temporary panel";
                temporary.transform.SetSiblingIndex(original.transform.GetSiblingIndex());
                First = temporary.GetComponent<CompositionBlurPanel>();
                First.NativeReference = false;
                temporary.SetActive(true);
            });
            oldInput = First.Input;
            oldOutput = First.Output;
            yield return CompareCase(prefix + "-DestroyPanel", () =>
            {
                Destroy(temporary);
                First = original;
                original.gameObject.SetActive(true);
            });
            AddLifecycleCheck(prefix + "/DestroyedPanelReleased", !oldInput && !oldOutput && !temporary);

            // 禁用接管器必须恢复原生图元并释放合成 RT。
            First.NativeReference = Second.NativeReference = false;
            Probe.Mode = CanvasReplayProbe.ProbeMode.Replay;
            yield return null;
            yield return new WaitForEndOfFrame();
            RenderTexture oldResult = Probe.Result;
            oldInput = First.Input;
            oldOutput = Second.Output;
            yield return null;
            Texture2D disabled = null;
            UIBlurComposition.AutoCreateSuppressed = true;
            try
            {
                Probe.enabled = false;
                yield return new WaitForEndOfFrame();
                disabled = ScreenCapture.CaptureScreenshotAsTexture();
                AddLifecycleCheck(prefix + "/DisabledProbeReleased", !Probe.Result && !oldResult && !oldInput && !oldOutput);
                Probe.Mode = CanvasReplayProbe.ProbeMode.Native;
                Probe.enabled = true;
            }
            finally
            {
                UIBlurComposition.AutoCreateSuppressed = false;
            }
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D native = ScreenCapture.CaptureScreenshotAsTexture();
            report.Checks.Add(ComparePixels(prefix + "/DisabledProbeRestoresNative", native, disabled));
            Destroy(native);
            Destroy(disabled);
            yield return CompareCase(prefix + "-ReenableProbe");

            // 先预热再统计 Unity 原生对象，避开延迟 Destroy 尚未处理的帧。
            // 对象数量只能证明本轮未持续增长，不代表驱动显存池或托管堆的完整泄漏审计。
            First.NativeReference = Second.NativeReference = false;
            Probe.Mode = CanvasReplayProbe.ProbeMode.Replay;
            for (int i = 0; i < 4; i++) yield return null;
            int meshBaseline = Resources.FindObjectsOfTypeAll<Mesh>().Length;
            int materialBaseline = Resources.FindObjectsOfTypeAll<Material>().Length;
            int textureBaseline = CountPanelTextures();
            bool fresh = true;
            bool released = true;
            for (int cycle = 0; cycle < 24; cycle++)
            {
                oldInput = First.Input;
                oldOutput = First.Output;
                First.enabled = false;
                yield return null;
                released &= !oldInput && !oldOutput && !First.Input && !First.Output;
                First.enabled = true;
                for (int frame = 0; frame < 5; frame++)
                {
                    yield return null;
                    int before = Probe.ReplayCount;
                    yield return new WaitForEndOfFrame();
                    fresh &= First.RecordedFrame == Time.frameCount && Second.RecordedFrame == Time.frameCount
                        && Probe.SubmittedFrame == Time.frameCount && Probe.ReplayCount == before + 1;
                }
            }
            for (int i = 0; i < 4; i++) yield return null;
            int meshes = Resources.FindObjectsOfTypeAll<Mesh>().Length;
            int materials = Resources.FindObjectsOfTypeAll<Material>().Length;
            int textures = CountPanelTextures();
            AddLifecycleCheck(prefix + "/RepeatedEnableFreshFrames", fresh && released);
            AddLifecycleCheck(prefix + "/RepeatedEnableResourceCounts", meshes <= meshBaseline && materials <= materialBaseline
                && textures == textureBaseline, $"Mesh {meshBaseline}->{meshes}; Material {materialBaseline}->{materials}; PanelRT {textureBaseline}->{textures}; 24 cycles, 120 replay frames");
        }

        static int CountPanelTextures()
        {
            int count = 0;
            foreach (RenderTexture texture in Resources.FindObjectsOfTypeAll<RenderTexture>())
                if (texture.name.EndsWith(" - Before panel")
                    || texture.name.EndsWith(" - Composition output") || texture.name == "Blur UI Composition Shared Input") count++;
            return count;
        }

        void AddLifecycleCheck(string name, bool passed, string detail = null)
        {
            report.Checks.Add(new Check { Name = name, Passed = passed, Detail = detail });
            Debug.Log($"Composition {name}: {(passed ? "PASS" : "FAIL")} {detail}");
        }

        IEnumerator ValidateResolutionChanges()
        {
#if UNITY_EDITOR
            using LabGameViewSize sizes = new();
#endif
            Vector2Int original = new(Screen.width, Screen.height);
            foreach (RenderMode mode in new[] { RenderMode.ScreenSpaceCamera })
            {
                Probe.SourceCanvas.renderMode = mode;
                yield return null;
                FirstText.ForceMeshUpdate();
                SecondText.ForceMeshUpdate();
                Vector2Int[] targets = Application.isEditor
                    ? new[] { new Vector2Int(1280, 720), new Vector2Int(1024, 768), new Vector2Int(900, 1600), original }
                    : new[] { new Vector2Int(960, 540), new Vector2Int(1024, 768), new Vector2Int(640, 900), original };
                foreach (Vector2Int size in targets)
                {
                    string name = $"Resize-{mode}-{size.x}x{size.y}";
                    First.NativeReference = Second.NativeReference = false;
                    Probe.Mode = CanvasReplayProbe.ProbeMode.Replay;
                    RenderTexture oldResult = Probe.Result;
                    RenderTexture oldInput = First.Input;
                    bool resized = oldResult && (oldResult.width != size.x || oldResult.height != size.y);
#if UNITY_EDITOR
                    sizes.Select(size.x, size.y);
#else
                    Screen.SetResolution(size.x, size.y, FullScreenMode.Windowed);
#endif
                    bool arrived = false;
                    for (int frame = 0; frame < 60; frame++)
                    {
                        yield return null;
                        yield return new WaitForEndOfFrame();
                        if (Screen.width != size.x || Screen.height != size.y) continue;
                        arrived = true;
                        break;
                    }
                    AddLifecycleCheck(name + "/ActualSizeAndCurrentFrame", arrived && Probe.Result
                        && Probe.Result.width == size.x && Probe.Result.height == size.y
                        && First.Input && First.Input.width == size.x && First.Input.height == size.y
                        && Second.Output && Second.Output.width == size.x && Second.Output.height == size.y
                        && Probe.CaptureFrame == Time.frameCount && Probe.SubmittedFrame == Time.frameCount
                        && First.RecordedFrame == Time.frameCount && Second.RecordedFrame == Time.frameCount,
                        $"Screen {Screen.width}x{Screen.height}");
                    yield return null;
                    AddLifecycleCheck(name + "/TargetLifetime", resized ? !oldResult && !oldInput
                        : oldResult == Probe.Result && oldInput == First.Input,
                        resized ? "尺寸变化后释放旧目标。" : "尺寸未变时复用已创建的目标。");
                    if (arrived) yield return CompareCase(name);
                }
            }
        }
    }
}
