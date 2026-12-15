using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Nova.IMGPro.CompositionLab
{
    public sealed partial class CompositionValidationSuite : MonoBehaviour
    {
        [Serializable]
        public sealed class Check
        {
            public string Name;
            public bool Passed;
            public int MaxChannelError;
            public double DifferentPixelRatio;
            public string Detail;
        }

        [Serializable]
        public sealed class Report
        {
            public string UnityVersion;
            public string Device;
            public string GraphicsApi;
            public string StartedUtc;
            public string Platform;
            public bool IsEditor;
            public string Processor;
            public string OperatingSystem;
            public int SystemMemoryMb;
            public int GraphicsMemoryMb;
            public List<string> RuntimeErrors = new();
            public List<string> SkippedChecks = new();
            public List<SoakResult> SoakResults = new();
            public List<Check> Checks = new();
            public bool Completed;
            public bool Passed;
        }

        [SerializeField] internal CanvasReplayProbe Probe;
        public CompositionBlurPanel First;
        public CompositionBlurPanel Second;
        public TMP_Text FirstText;
        public TMP_Text SecondText;
        public Image Marker;
        public Image Middle;
        public RectTransform Scope;
        public Transform SceneMarker;

        bool running;
        bool integrationRun;
        bool cameraChainRun;
        bool quitAfterValidation;
        string outputRoot;
        string directory;
        Report report;

        void Start()
        {
#if UNITY_EDITOR
            cameraChainRun = UnityEditor.SessionState.GetBool("BlurUICompositionLab.RunCameraChain", false);
            if (cameraChainRun)
            {
                UnityEditor.SessionState.SetBool("BlurUICompositionLab.RunCameraChain", false);
                RunValidation();
                return;
            }
            integrationRun = UnityEditor.SessionState.GetBool("BlurUICompositionLab.RunIntegration", false);
            if (integrationRun)
            {
                UnityEditor.SessionState.SetBool("BlurUICompositionLab.RunIntegration", false);
                RunValidation();
                return;
            }
            if (UnityEditor.SessionState.GetBool("BlurUICompositionLab.RunComposition", false))
            {
                UnityEditor.SessionState.SetBool("BlurUICompositionLab.RunComposition", false);
                RunValidation();
                return;
            }
#endif
            string[] arguments = Environment.GetCommandLineArgs();
            if (!Application.isEditor && Array.IndexOf(arguments, "--blur-manual") < 0)
            {
                integrationRun = Array.IndexOf(arguments, "--blur-integration") >= 0
                    || Array.IndexOf(arguments, "--blur-validation") < 0;
                quitAfterValidation = integrationRun || Array.IndexOf(arguments, "--blur-quit") >= 0;
                Application.runInBackground = true;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                RunValidation();
                return;
            }
            EnableProductionPreview();
        }

        void EnableProductionPreview()
        {
            Probe.enabled = false;
            First.NativeReference = Second.NativeReference = false;
        }

        public void RunValidation()
        {
            if (!Application.isPlaying || running) return;
            UIBlurComposition.DestroyRuntimeInstance(true);
            Probe.enabled = true;
            StartCoroutine(ValidateWithSynchronousShaders());
        }

        IEnumerator ValidateWithSynchronousShaders()
        {
#if UNITY_EDITOR
            // 编辑器异步编译首次出现的关键字组合时可能跳过绘制，截图验收需要等待真实变体。
            bool asynchronous = UnityEditor.ShaderUtil.allowAsyncCompilation;
            UnityEditor.ShaderUtil.allowAsyncCompilation = false;
            try
            {
                yield return Validate();
            }
            finally
            {
                UnityEditor.ShaderUtil.allowAsyncCompilation = asynchronous;
                running = false;
            }
#else
            // 显式遍历子协程，确保截图、尺寸切换等嵌套流程抛错后也能写出失败报告并退出。
            Stack<IEnumerator> pending = new();
            pending.Push(Validate());
            try
            {
                while (pending.Count > 0)
                {
                    object current = null;
                    Exception failure = null;
                    try
                    {
                        IEnumerator routine = pending.Peek();
                        if (!routine.MoveNext())
                        {
                            (pending.Pop() as IDisposable)?.Dispose();
                            continue;
                        }
                        current = routine.Current;
                    }
                    catch (Exception exception)
                    {
                        failure = exception;
                    }
                    if (failure != null)
                    {
                        Debug.LogException(failure);
                        if (report != null && Directory.Exists(directory)) CompleteReport(false);
                        else Application.Quit(1);
                        yield break;
                    }
                    if (current is IEnumerator nested) pending.Push(nested);
                    else yield return current;
                }
            }
            finally
            {
                while (pending.Count > 0) (pending.Pop() as IDisposable)?.Dispose();
                CloseTestLog();
                running = false;
            }
#endif
        }

        IEnumerator Validate()
        {
            running = true;
            outputRoot = Application.isEditor
                ? Path.GetFullPath(Path.Combine(Application.dataPath, "../BlurUICompositionValidation"))
                : Path.GetFullPath(Path.Combine(Application.dataPath, "../Reports"));
            string[] arguments = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < arguments.Length; i++)
                if (arguments[i] == "--blur-output") outputRoot = Path.GetFullPath(arguments[i + 1]);
            directory = Path.Combine(outputRoot, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
            try
            {
                Directory.CreateDirectory(directory);
            }
            catch (Exception exception) when (!Application.isEditor && (exception is IOException || exception is UnauthorizedAccessException))
            {
                outputRoot = Path.Combine(Application.persistentDataPath, "BlurUIReports");
                directory = Path.Combine(outputRoot, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
                Directory.CreateDirectory(directory);
                Debug.LogWarning("构建目录不可写，报告改存到：" + directory);
            }
            report = new Report
            {
                UnityVersion = Application.unityVersion,
                Device = SystemInfo.graphicsDeviceName,
                GraphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                StartedUtc = DateTime.UtcNow.ToString("O"),
                Platform = Application.platform.ToString(),
                IsEditor = Application.isEditor,
                Processor = SystemInfo.processorType,
                OperatingSystem = SystemInfo.operatingSystem,
                SystemMemoryMb = SystemInfo.systemMemorySize,
                GraphicsMemoryMb = SystemInfo.graphicsMemorySize
            };
            if (!Application.isEditor) OpenTestLog();
            Debug.Log("测试开始，报告目录：" + directory);
            Application.logMessageReceived += RecordRuntimeError;
            // Player 启动画面结束前渲染管线可能尚未提交相机，黑图互相比对会产生假通过。
            if (!Application.isEditor)
            {
                while (!UnityEngine.Rendering.SplashScreen.isFinished) yield return null;
                for (int i = 0; i < 10; i++) yield return null;
            }
            yield return null;
            if (cameraChainRun)
            {
                yield return ValidateCameraChain();
            }
            else if (integrationRun)
            {
                yield return ValidateIntegration();
            }
            else
            {
                yield return ValidateMode("Camera-Orthographic", RenderMode.ScreenSpaceCamera, true);
                yield return ValidateMode("Camera-Perspective", RenderMode.ScreenSpaceCamera, false);
                yield return ValidateRoots("MultiCanvas-Orthographic", RenderMode.ScreenSpaceCamera, RenderMode.ScreenSpaceCamera, true);
                yield return ValidateRoots("MultiCanvas-Perspective", RenderMode.ScreenSpaceCamera, RenderMode.ScreenSpaceCamera, false);
                yield return ValidateLifecycle("Lifecycle-Camera", RenderMode.ScreenSpaceCamera);
                yield return ValidateResolutionChanges();
                File.WriteAllText(Path.Combine(directory, "BeforeSoak.json"), JsonUtility.ToJson(report, true));
                if (!Application.isEditor)
                {
                    yield return ValidateSoak(RenderMode.ScreenSpaceCamera);
                }
            }

            CompleteReport(true);
            Probe.Mode = CanvasReplayProbe.ProbeMode.Replay;
            First.NativeReference = Second.NativeReference = false;
            running = false;
        }

        void RecordRuntimeError(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                report.RuntimeErrors.Add(message + "\n" + stack);
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= RecordRuntimeError;
            CloseTestLog();
        }

        IEnumerator ValidateMode(string prefix, RenderMode renderMode, bool orthographic)
        {
            Probe.Mode = CanvasReplayProbe.ProbeMode.Native;
            Probe.SourceCanvas.renderMode = renderMode;
            Probe.SourceCanvas.worldCamera = Camera.main;
            Camera.main.orthographic = orthographic;
            Marker.rectTransform.anchoredPosition = new Vector2(-280, 70);
            Marker.color = new Color(0.95f, 0.18f, 0.25f);
            Scope.sizeDelta = new Vector2(1080, 570);
            Middle.rectTransform.sizeDelta = new Vector2(440, 75);
            FirstText.text = "B foreground 1234";
            SecondText.text = "D foreground 5678";
            SceneMarker.localPosition = Vector3.zero;
            yield return null;

            // 先验证模式切换后的普通绘制，避免模糊掩盖文字和几何投影误差。
            First.GetComponent<ImagePro>().BlurEnabled = Second.GetComponent<ImagePro>().BlurEnabled = false;
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D native = ScreenCapture.CaptureScreenshotAsTexture();
            Probe.Mode = CanvasReplayProbe.ProbeMode.Replay;
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D replay = ScreenCapture.CaptureScreenshotAsTexture();
            Save(prefix + "-NoBlur-Native", native);
            Save(prefix + "-NoBlur-Replay", replay);
            report.Checks.Add(ComparePixels(prefix + "/NoBlurEqualsNative", native, replay));
            Destroy(native);
            Destroy(replay);
            First.GetComponent<ImagePro>().BlurEnabled = Second.GetComponent<ImagePro>().BlurEnabled = true;

            yield return CompareCase(prefix + "-Initial");
            yield return CompareCase(prefix + "-CurrentFrame", () =>
            {
                Marker.rectTransform.anchoredPosition += new Vector2(137, -51);
                Marker.color = new Color(0.15f, 0.4f, 0.95f);
                FirstText.text = "B frame " + Time.frameCount;
                SecondText.text = "D frame " + Time.frameCount;
                SceneMarker.localPosition = new Vector3(0.6f, 0.3f, 0);
            });
            yield return CompareCase(prefix + "-Reorder", () => Second.transform.SetSiblingIndex(1));
            yield return CompareCase(prefix + "-RestoreOrder", () => Second.transform.SetAsLastSibling());
            yield return CompareCase(prefix + "-MaskBoundary", () =>
            {
                Scope.sizeDelta = new Vector2(700, 330);
                Middle.rectTransform.sizeDelta = new Vector2(1200, 100);
            });
            yield return CompareCase(prefix + "-DisableEarlierUI", () => Marker.enabled = false);
            yield return CompareCase(prefix + "-ReenableEarlierUI", () => Marker.enabled = true);
            Image added = null;
            yield return CompareCase(prefix + "-AddEarlierUI", () =>
            {
                added = new GameObject("Runtime earlier UI", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                added.transform.SetParent(Scope, false);
                added.transform.SetSiblingIndex(1);
                added.rectTransform.sizeDelta = new Vector2(450, 120);
                added.rectTransform.anchoredPosition = new Vector2(-120, 70);
                added.color = Color.magenta;
            });
            yield return CompareCase(prefix + "-RemoveEarlierUI", () => Destroy(added.gameObject));

            RectMask2D clip = null;
            yield return CompareCase(prefix + "-RectMaskAcrossBlur", () =>
            {
                clip = Scope.gameObject.AddComponent<RectMask2D>();
                clip.padding = new Vector4(40, 20, 60, 30);
            });
            yield return CompareCase(prefix + "-SoftClipAcrossBlur", () => clip.softness = new Vector2Int(24, 18));
            yield return CompareCase(prefix + "-RemoveClip", () => Destroy(clip));

            // 排序覆盖的原生前缀由场景语义显式列出，不复用实验后端的排序算法。
            // B 高于根域时：B 前面是全部根域；D 前面只有 Mask、A、C。
            // B 低于根域时：B 前面只有场景；D 前面另含 B 与其子文字。
            List<Graphic> rootPrefix = new();
            foreach (Graphic graphic in Probe.SourceCanvas.GetComponentsInChildren<Graphic>())
                if (!graphic.transform.IsChildOf(First.transform)) rootPrefix.Add(graphic);
            Graphic scopeGraphic = Scope.GetComponent<Graphic>();
            Canvas sorted = null;
            yield return CompareCase(prefix + "-BlurSortingAbove", () =>
            {
                sorted = First.gameObject.AddComponent<Canvas>();
                sorted.additionalShaderChannels = Probe.SourceCanvas.additionalShaderChannels;
                sorted.overrideSorting = true;
                sorted.sortingOrder = 5;
            }, new[] { rootPrefix.ToArray(), new Graphic[] { scopeGraphic, Marker, Middle } });
            List<Graphic> belowPrefix = new(First.GetComponentsInChildren<Graphic>());
            belowPrefix.AddRange(new Graphic[] { scopeGraphic, Marker, Middle });
            yield return CompareCase(prefix + "-BlurSortingBelow", () => sorted.sortingOrder = -5,
                new[] { Array.Empty<Graphic>(), belowPrefix.ToArray() });
            yield return CompareCase(prefix + "-RemoveBlurSorting", () => Destroy(sorted));

            // 固定输入连续运行，后续结果应稳定；错误读取上一帧通常会逐帧变深或逐渐扩散。
            Probe.Mode = CanvasReplayProbe.ProbeMode.Replay;
            First.NativeReference = Second.NativeReference = false;
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D baseline = ScreenCapture.CaptureScreenshotAsTexture();
            bool stable = true;
            for (int i = 0; i < 8; i++)
            {
                yield return null;
                int before = Probe.ReplayCount;
                yield return new WaitForEndOfFrame();
                Texture2D current = ScreenCapture.CaptureScreenshotAsTexture();
                stable &= ComparePixels(prefix + "/StableFrame", baseline, current, false).Passed
                    && Probe.SubmittedFrame == Time.frameCount && Probe.ReplayCount - before == 1;
                Destroy(current);
            }
            Destroy(baseline);
            report.Checks.Add(new Check { Name = prefix + "/EightFramesWithoutFeedback", Passed = stable });
        }

        IEnumerator ValidateRoots(string prefix, RenderMode firstMode, RenderMode secondMode, bool orthographic)
        {
            Probe.Mode = CanvasReplayProbe.ProbeMode.Native;
            Canvas firstRoot = Probe.SourceCanvas;
            firstRoot.renderMode = firstMode;
            firstRoot.sortingOrder = 0;
            Camera.main.orthographic = orthographic;
            Scope.sizeDelta = new Vector2(1080, 570);
            Transform originalParent = Second.transform.parent;
            Vector3 originalScale = Second.transform.localScale;
            Vector2 originalPosition = ((RectTransform)Second.transform).anchoredPosition;
            Canvas secondRoot = CreateRoot(prefix + " second root", secondMode, 10);
            Image secondMask = new GameObject("Second root mask", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            secondMask.transform.SetParent(secondRoot.transform, false);
            secondMask.rectTransform.sizeDelta = new Vector2(850, 450);
            secondMask.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            Second.transform.SetParent(secondMask.transform, false);
            Second.transform.localScale = originalScale;
            ((RectTransform)Second.transform).anchoredPosition = originalPosition;
            RectMask2D clip = secondMask.gameObject.AddComponent<RectMask2D>();
            clip.softness = new Vector2Int(13, 21);
            yield return null;
            // TMP 3.0.7 切换 Canvas 模式只按 lossyScale 比例更新旧 UV，跨模式需要完整重建距离场尺度。
            // 在对照开始前统一重建，避免原生前缀隐藏/恢复文字时重建出另一套参考网格。
            FirstText.ForceMeshUpdate();
            SecondText.ForceMeshUpdate();

            First.GetComponent<ImagePro>().BlurEnabled = Second.GetComponent<ImagePro>().BlurEnabled = false;
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D native = ScreenCapture.CaptureScreenshotAsTexture();
            Probe.Mode = CanvasReplayProbe.ProbeMode.Replay;
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D replay = ScreenCapture.CaptureScreenshotAsTexture();
            Save(prefix + "-NoBlur-Native", native);
            Save(prefix + "-NoBlur-Replay", replay);
            report.Checks.Add(ComparePixels(prefix + "/NoBlurEqualsNative", native, replay));
            Destroy(native);
            Destroy(replay);
            First.GetComponent<ImagePro>().BlurEnabled = Second.GetComponent<ImagePro>().BlurEnabled = true;

            // 固定场景语义：第一根含 Mask/A/B/文字/C/尾条，第二根含独立 Mask/D/文字。
            // 同模式改变 Order 会交换整根；混合模式不受跨模式 Order 大小影响，Camera 始终先画。
            Graphic[] firstAll = firstRoot.GetComponentsInChildren<Graphic>();
            Graphic[] secondAll = secondRoot.GetComponentsInChildren<Graphic>();
            Graphic[] beforeFirst = { Scope.GetComponent<Graphic>(), Marker };
            List<Graphic> beforeSecond = new(firstAll) { secondMask };
            Graphic[][] forward = { beforeFirst, beforeSecond.ToArray() };
            List<Graphic> reversedFirst = new(secondAll);
            reversedFirst.AddRange(beforeFirst);
            Graphic[][] backward = { reversedFirst.ToArray(), new Graphic[] { secondMask } };
            yield return CompareCase(prefix + "-AcrossRoots", null, forward);
            yield return CompareCase(prefix + "-CurrentFrame", () =>
            {
                Marker.color = new Color(0.85f, 0.3f, 0.65f);
                FirstText.text = "Cross Canvas frame " + Time.frameCount;
                secondMask.rectTransform.sizeDelta = new Vector2(740, 390);
            }, forward);
            yield return CompareCase(prefix + "-ReverseOrder", () => secondRoot.sortingOrder = -10,
                firstMode == secondMode ? backward : forward);
            yield return CompareCase(prefix + "-RestoreOrder", () => secondRoot.sortingOrder = 10, forward);

            Canvas earlierRoot = null;
            Image earlier = null;
            // 新根在当前帧创建，前缀数组也在变更回调中补齐，验证动态发现而不是预注册快照。
            Graphic[][] withEarlier = { null, null };
            yield return CompareCase(prefix + "-AddRoot", () =>
            {
                earlierRoot = CreateRoot("Runtime earlier root", firstMode, -20);
                earlier = new GameObject("Runtime root marker", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                earlier.transform.SetParent(earlierRoot.transform, false);
                earlier.rectTransform.sizeDelta = new Vector2(900, 220);
                earlier.color = new Color(0.1f, 0.8f, 0.4f);
                List<Graphic> b = new(beforeFirst) { earlier };
                List<Graphic> d = new(beforeSecond) { earlier };
                withEarlier[0] = b.ToArray();
                withEarlier[1] = d.ToArray();
            }, withEarlier);
            yield return CompareCase(prefix + "-DisableRoot", () => earlierRoot.gameObject.SetActive(false), forward);
            yield return CompareCase(prefix + "-EnableRoot", () => earlierRoot.gameObject.SetActive(true), withEarlier);
            yield return CompareCase(prefix + "-RemoveRoot", () => Destroy(earlierRoot.gameObject), forward);

            Probe.Mode = CanvasReplayProbe.ProbeMode.Native;
            First.NativeReference = Second.NativeReference = false;
            Second.transform.SetParent(originalParent, false);
            Second.transform.localScale = originalScale;
            ((RectTransform)Second.transform).anchoredPosition = originalPosition;
            Destroy(secondRoot.gameObject);
            yield return null;
        }

        Canvas CreateRoot(string rootName, RenderMode renderMode, int order)
        {
            Canvas root = new GameObject(rootName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)).GetComponent<Canvas>();
            root.renderMode = renderMode;
            root.worldCamera = Camera.main;
            root.planeDistance = 2;
            root.sortingOrder = order;
            root.additionalShaderChannels = Probe.SourceCanvas.additionalShaderChannels;
            CanvasScaler scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 0.5f;
            return root;
        }

        IEnumerator CompareCase(string name, Action change = null, Graphic[][] explicitPrefixes = null)
        {
            if (First) First.NativeReference = false;
            Second.NativeReference = false;
            Probe.Mode = CanvasReplayProbe.ProbeMode.Replay;
            for (int i = 0; i < 3; i++)
            {
                yield return null;
                yield return new WaitForEndOfFrame();
            }
            yield return null;
            change?.Invoke();
            int beforeSubmissions = Probe.ReplayCount;
            yield return new WaitForEndOfFrame();
            bool firstActive = First && First.isActiveAndEnabled && First.GetComponent<ImagePro>().isActiveAndEnabled
                && First.GetComponent<ImagePro>().BlurEnabled;
            bool currentFrame = Probe.SubmittedFrame == Time.frameCount && Probe.CaptureFrame == Time.frameCount
                && (!firstActive || First.RecordedFrame == Time.frameCount) && Second.RecordedFrame == Time.frameCount;
            bool valid = currentFrame && string.IsNullOrEmpty(Probe.Diagnostic) && (!firstActive || First.Input) && Second.Input;
            report.Checks.Add(new Check
            {
                Name = name + "/CurrentFrameAndSingleSubmission",
                Passed = valid && Probe.ReplayCount - beforeSubmissions == 1,
                Detail = Probe.Diagnostic ?? $"Frame {Time.frameCount}, submitted {Probe.SubmittedFrame}, count {Probe.ReplayCount - beforeSubmissions}, B {(First ? First.RecordedFrame : -1)}, D {Second.RecordedFrame}"
            });
            if (!valid) yield break;

            Texture2D final = ScreenCapture.CaptureScreenshotAsTexture();
            Texture2D firstInput = firstActive ? ReadTexture(First.Input) : null;
            Texture2D secondInput = ReadTexture(Second.Input);
            Texture2D firstOutput = firstActive ? ReadTexture(First.Output) : null;
            Texture2D secondOutput = ReadTexture(Second.Output);
            Save(name + "-Replay", final);
            Save(name + "-B-Input", firstInput);
            Save(name + "-D-Input", secondInput);
            Save(name + "-B-Blurred", firstOutput);
            Save(name + "-D-Blurred", secondOutput);
            File.WriteAllText(Path.Combine(directory, name + "-Order.txt"), Probe.OrderTrace);
            Check changed = ComparePixels(name + "/BlurChangesInput", secondInput, secondOutput, false);
            changed.Passed = changed.DifferentPixelRatio > 0.01
                && (!firstActive || (First.Input != Second.Input && First.Output != Second.Output
                    && ComparePixels(name + "/FirstBlurChangesInput", firstInput, firstOutput, false).DifferentPixelRatio > 0.01));
            changed.Detail = "模糊输入输出应存在显著差异，两个面板的输入/输出纹理必须独立。";
            report.Checks.Add(changed);

            // 原生 UGUI 是像素参考。仅隐藏目标及其之后的图元，保留前方模糊面板已验证的本帧纹理。
            // 普通场景使用层级前缀；排序覆盖场景使用调用方指定的已知前缀。
            Probe.Mode = CanvasReplayProbe.ProbeMode.Native;
            if (First) First.NativeReference = true;
            Second.NativeReference = true;
            List<Graphic> sourceGraphics = new();
            foreach (Canvas root in FindObjectsOfType<Canvas>())
                if (root.isRootCanvas && root.renderMode == RenderMode.ScreenSpaceCamera && root.worldCamera == Probe.RenderingCamera)
                    sourceGraphics.AddRange(root.GetComponentsInChildren<Graphic>());
            // 单根默认前缀保留层级枚举；多根用场景显式前缀，不依赖 FindObjectsOfType 的顺序。
            Graphic[] graphics = sourceGraphics.ToArray();
            bool[] enabled = new bool[graphics.Length];
            for (int i = 0; i < graphics.Length; i++) enabled[i] = graphics[i].enabled;
            CompositionBlurPanel[] panels = { First, Second };
            Texture2D[] inputs = { firstInput, secondInput };
            for (int p = 0; p < panels.Length; p++)
            {
                if (!inputs[p]) continue;
                bool afterBoundary = false;
                for (int i = 0; i < graphics.Length; i++)
                {
                    if (graphics[i].gameObject == panels[p].gameObject) afterBoundary = true;
                    graphics[i].enabled = enabled[i] && (explicitPrefixes == null ? !afterBoundary
                        : Array.IndexOf(explicitPrefixes[p], graphics[i]) >= 0);
                }
                yield return null;
                yield return new WaitForEndOfFrame();
                Texture2D reference = ScreenCapture.CaptureScreenshotAsTexture();
                Save(name + (p == 0 ? "-B-NativePrefix" : "-D-NativePrefix"), reference);
                report.Checks.Add(ComparePixels(name + (p == 0 ? "/BInputEqualsNativePrefix" : "/DInputEqualsNativePrefix"), reference, inputs[p]));
                Destroy(reference);
                for (int i = 0; i < graphics.Length; i++) graphics[i].enabled = enabled[i];
            }

            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D nativeFinal = ScreenCapture.CaptureScreenshotAsTexture();
            Save(name + "-NativeFinal", nativeFinal);
            report.Checks.Add(ComparePixels(name + "/FinalAndStencilEqualNative", nativeFinal, final));
            Destroy(nativeFinal);
            Destroy(final);
            Destroy(firstInput);
            Destroy(secondInput);
            Destroy(firstOutput);
            Destroy(secondOutput);
        }

        Texture2D ReadTexture(RenderTexture source)
        {
            RenderTexture previous = RenderTexture.active;
            bool srgbWrite = GL.sRGBWrite;
            RenderTexture display = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try
            {
                // 合成 RT 统一为线性 HDR，读回像素与屏幕截图比较前需完成显示颜色编码。
                GL.sRGBWrite = true;
                Graphics.Blit(source, display);
                RenderTexture.active = display;
                Texture2D texture = new(source.width, source.height, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
                texture.Apply();
                return texture;
            }
            finally
            {
                GL.sRGBWrite = srgbWrite;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(display);
            }
        }

        static Check ComparePixels(string name, Texture2D expected, Texture2D actual, bool log = true)
        {
            Check check = new() { Name = name };
            if (expected.width != actual.width || expected.height != actual.height)
            {
                check.Detail = "分辨率不匹配。";
                return check;
            }
            Color32[] a = expected.GetPixels32();
            Color32[] b = actual.GetPixels32();
            int different = 0;
            int minRed = 255;
            int maxRed = 0;
            for (int i = 0; i < a.Length; i++)
            {
                minRed = Math.Min(minRed, a[i].r);
                maxRed = Math.Max(maxRed, a[i].r);
                int difference = Math.Max(Math.Abs(a[i].r - b[i].r), Math.Max(Math.Abs(a[i].g - b[i].g), Math.Abs(a[i].b - b[i].b)));
                check.MaxChannelError = Math.Max(check.MaxChannelError, difference);
                if (difference > 2) different++;
            }
            check.DifferentPixelRatio = different / (double)a.Length;
            // 本套件所有有效前缀均含高反差棋盘背景，纯色参考说明屏幕尚未正常渲染。
            check.Passed = check.DifferentPixelRatio <= 0.001 && maxRed - minRed > 8;
            if (maxRed - minRed <= 8) check.Detail = "原生参考缺少棋盘背景，拒绝空白画面的假通过。";
            if (log) Debug.Log($"Composition {name}: {(check.Passed ? "PASS" : "FAIL")}, {check.DifferentPixelRatio:P4}, max {check.MaxChannelError}");
            return check;
        }

        void Save(string name, Texture2D image)
        {
            if (image) File.WriteAllBytes(Path.Combine(directory, name + ".png"), image.EncodeToPNG());
        }
    }
}
