using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Nova.IMGPro.CompositionLab
{
    public sealed class ReplayValidationSuite : MonoBehaviour
    {
        [Serializable]
        public sealed class CaseResult
        {
            public string Name;
            public bool Passed;
            public string Diagnostic;
            public int Width;
            public int Height;
            public int MaxChannelError;
            public double MeanChannelError;
            public double DifferentPixelRatio;
            public int DrawCount;
        }

        [Serializable]
        public sealed class Report
        {
            public string UnityVersion;
            public string Device;
            public string GraphicsApi;
            public string ColorSpace;
            public string StartedUtc;
            public string Scope = "一个 Screen Space Camera 根 Canvas；固定背景；无模糊；RGB 每通道容差 2，超差像素比例不超过 0.001。";
            public List<CaseResult> Cases = new();
            public bool SuppressionPassed;
            public bool NewGraphicSuppressionPassed;
            public bool RaycastPassed;
            public bool ClickPassed;
            public bool RaycastFilterPassed;
            public bool ClippedRaycastPassed;
            public bool NativeRestorePassed;
            public bool BackgroundOverridePassed;
            public bool SingleSubmissionPassed = true;
            public bool ContinuousFramesPassed = true;
            public bool Completed;
            public bool Passed;
        }

        [SerializeField] internal CanvasReplayProbe Probe;
        public GameObject[] Cases;
        public Button TestButton;
        public TMP_Text ButtonLabel;
        public RectTransform MovingRect;
        public Image MovingImage;
        public TMP_Text MovingText;
        public Canvas SortingCanvas;

        int clicks;
        bool running;
        string outputDirectory;
        ReplayValidationEnvironment environment;
        IEnumerator validationRoutine;

        public bool Running => running;
        public int ClickCount => clicks;
        bool IsOverlay => Probe.SourceCanvas.renderMode == RenderMode.ScreenSpaceOverlay;
        string ReplayDiagnostic => IsOverlay ? Probe.OverlayDiagnostic : Probe.Diagnostic;
        int ReplayFrame => IsOverlay ? Probe.OverlaySubmittedFrame : Probe.CaptureFrame;
        string ReplayOrder => IsOverlay ? Probe.OverlayOrderTrace : Probe.OrderTrace;

        void Awake()
        {
            TestButton.onClick.AddListener(CountClick);
        }

        void Start()
        {
#if UNITY_EDITOR
            if (UnityEditor.SessionState.GetBool("BlurUICompositionLab.RunCameraSuite", false))
            {
                UnityEditor.SessionState.SetBool("BlurUICompositionLab.RunCameraSuite", false);
                Camera.main.GetUniversalAdditionalCameraData().SetRenderer(UnityEditor.SessionState.GetInt("BlurUICompositionLab.CameraRenderer", -1));
                RunCameraValidation();
                return;
            }
            if (UnityEditor.SessionState.GetBool("BlurUICompositionLab.RunSuite", false))
            {
                UnityEditor.SessionState.SetBool("BlurUICompositionLab.RunSuite", false);
                Camera.main.GetUniversalAdditionalCameraData().SetRenderer(UnityEditor.SessionState.GetInt("BlurUICompositionLab.CameraRenderer", -1));
                RunValidation();
            }
#endif
        }

        void CountClick()
        {
            clicks++;
            ButtonLabel.text = $"Clicks: {clicks}";
        }

        [ContextMenu("Run Validation")]
        public void RunValidation()
        {
            if (!Application.isPlaying || running) return;
            validationRoutine = ValidateWithEnvironment(false);
            StartCoroutine(validationRoutine);
        }

        public void RunCameraValidation()
        {
            if (!Application.isPlaying || running) return;
            validationRoutine = ValidateWithEnvironment(true);
            StartCoroutine(validationRoutine);
        }

        IEnumerator ValidateWithEnvironment(bool cameraModes)
        {
            // 配置由首次剔除前回调登记，Start 中启动测试时先让相机完成一帧。
            yield return new WaitForEndOfFrame();
            running = true;
            Stack<IEnumerator> pending = new();
            try
            {
                environment = new ReplayValidationEnvironment(Probe);
                pending.Push(cameraModes ? ValidateCameraModes() : Validate());
                // 显式遍历嵌套协程，使异常和主动停止都能释放测试覆盖及恢复图层、相机配置。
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
                        yield break;
                    }
                    if (current is IEnumerator nested) pending.Push(nested);
                    else yield return current;
                }
            }
            finally
            {
                while (pending.Count > 0) (pending.Pop() as IDisposable)?.Dispose();
                environment?.Dispose();
                environment = null;
                running = false;
            }
        }

        void OnDisable()
        {
            StopAllCoroutines();
            (validationRoutine as IDisposable)?.Dispose();
            validationRoutine = null;
            environment?.Dispose();
            environment = null;
            running = false;
        }

        IEnumerator ValidateCameraModes()
        {
            // 三种 Canvas 模式使用相同起始数据，防止前一轮修改掩盖后一轮差异。
            Vector2 position = MovingRect.anchoredPosition;
            Vector2 size = MovingRect.sizeDelta;
            Color color = MovingImage.color;
            string text = MovingText.text;
            int sibling = MovingRect.GetSiblingIndex();
            int order = SortingCanvas.sortingOrder;
            Camera camera = Camera.main;
            Probe.SourceCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            Probe.SourceCanvas.worldCamera = camera;
            camera.cullingMask = -1;
            camera.transform.position = new Vector3(0, 0, -10);
            for (int mode = 0; mode < 3; mode++)
            {
                Probe.Mode = CanvasReplayProbe.ProbeMode.Native;
                Probe.SourceCanvas.renderMode = mode == 0 ? RenderMode.ScreenSpaceOverlay : RenderMode.ScreenSpaceCamera;
                camera.orthographic = mode != 2;
                camera.orthographicSize = 3.6f;
                camera.fieldOfView = 60;
                Probe.SourceCanvas.planeDistance = 2;
                MovingRect.anchoredPosition = position;
                MovingRect.sizeDelta = size;
                MovingRect.SetSiblingIndex(sibling);
                MovingImage.color = color;
                MovingText.text = text;
                SortingCanvas.sortingOrder = order;
                foreach (TMP_Text label in Probe.SourceCanvas.GetComponentsInChildren<TMP_Text>(true)) label.ForceMeshUpdate();
                yield return Validate(mode == 0 ? "Overlay" : mode == 1 ? "Camera-Orthographic" : "Camera-Perspective");
            }
        }

        public void SelectCase(int index)
        {
            Probe.RestoreNative();
            for (int i = 0; i < Cases.Length; i++) Cases[i].SetActive(i == index);
        }

        IEnumerator Validate(string modeName = "Camera")
        {
            outputDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "../BlurUIValidation", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + modeName));
            Directory.CreateDirectory(outputDirectory);
            Report report = new()
            {
                UnityVersion = Application.unityVersion,
                Device = SystemInfo.graphicsDeviceName,
                GraphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                ColorSpace = QualitySettings.activeColorSpace.ToString(),
                StartedUtc = DateTime.UtcNow.ToString("O"),
                Scope = $"一个 {modeName} 根 Canvas；固定背景；无模糊；RGB 每通道容差 2，超差像素比例不超过 0.001。"
            };

            // 固定所有时间相关输入，并先等待字体、Canvas 与着色器完成初始化。
            yield return null;
            yield return new WaitForEndOfFrame();
            yield return ValidateBackgroundOverride(report);
            for (int i = 0; i < Cases.Length; i++)
            {
                SelectCase(i);
                yield return Compare(Cases[i].name, report);
            }

            // ===== 更新与排序变化 =====
            SelectCase(0);
            MovingRect.anchoredPosition += new Vector2(117, -43);
            MovingRect.sizeDelta = new Vector2(190, 90);
            MovingImage.color = new Color(0.12f, 0.82f, 0.31f, 0.63f);
            MovingText.text = "Updated this frame 2468";
            yield return Compare("DynamicGeometryAndText", report);
            MovingRect.SetAsLastSibling();
            yield return Compare("SiblingReorder", report);
            MovingRect.gameObject.SetActive(false);
            yield return Compare("DisableGraphic", report);
            MovingRect.gameObject.SetActive(true);
            yield return Compare("ReenableGraphic", report);

            // 连续接管后修改数据，先捕获接管结果，再切回原生取得同状态参考，避免参考模式提前替实验修复数据。
            yield return Compare("ContinuousGeometryAndText", report, () =>
            {
                MovingRect.anchoredPosition = new Vector2(-200, 100);
                MovingRect.sizeDelta = new Vector2(350, 190);
                MovingImage.color = new Color(0.8f, 0.4f, 0.95f, 0.7f);
                MovingText.text = "Continuous frame " + Time.frameCount;
            });
            yield return Compare("ContinuousSiblingReorder", report, () => MovingRect.SetSiblingIndex(1));
            yield return Compare("ContinuousDisable", report, () => MovingRect.gameObject.SetActive(false));
            yield return Compare("ContinuousEnable", report, () => MovingRect.gameObject.SetActive(true));
            SelectCase(2);
            yield return Compare("ContinuousCanvasSorting", report, () => SortingCanvas.sortingOrder = -5);
            SelectCase(0);
            GameObject added = null;
            yield return Compare("ContinuousAdd", report, () =>
            {
                added = new GameObject("Runtime image", typeof(RectTransform), typeof(Image));
                added.transform.SetParent(Cases[0].transform, false);
                RectTransform rect = (RectTransform)added.transform;
                rect.sizeDelta = new Vector2(220, 260);
                rect.anchoredPosition = new Vector2(210, 25);
                added.GetComponent<Image>().color = new Color(0.9f, 0.2f, 0.4f, 0.5f);
            });
            yield return Compare("ContinuousRemove", report, () => Destroy(added));

            // ===== 旧版 UnityEngine.UI.Text（Alpha8 动态字体图集）=====
            Font legacyFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (!legacyFont) legacyFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
            if (legacyFont)
            {
                GameObject legacyContainer = new("LegacyTextCase", typeof(RectTransform));
                legacyContainer.transform.SetParent(Cases[0].transform, false);
                RectTransform containerRect = (RectTransform)legacyContainer.transform;
                containerRect.anchorMin = Vector2.zero;
                containerRect.anchorMax = Vector2.one;
                containerRect.offsetMin = Vector2.zero;
                containerRect.offsetMax = Vector2.zero;

                GameObject backdropObject = new("Legacy backdrop", typeof(RectTransform), typeof(Image));
                backdropObject.transform.SetParent(legacyContainer.transform, false);
                RectTransform backdropRect = (RectTransform)backdropObject.transform;
                backdropRect.sizeDelta = new Vector2(860, 320);
                Image backdrop = backdropObject.GetComponent<Image>();
                backdrop.color = new Color(0.12f, 0.14f, 0.18f, 1f);
                backdrop.raycastTarget = false;

                GameObject primaryObject = new("Legacy primary text", typeof(RectTransform), typeof(Text));
                primaryObject.transform.SetParent(legacyContainer.transform, false);
                RectTransform primaryRect = (RectTransform)primaryObject.transform;
                primaryRect.anchoredPosition = new Vector2(0, 65);
                primaryRect.sizeDelta = new Vector2(820, 140);
                Text primaryText = primaryObject.GetComponent<Text>();
                primaryText.font = legacyFont;
                primaryText.fontSize = 60;
                primaryText.fontStyle = FontStyle.Bold;
                primaryText.alignment = TextAnchor.MiddleCenter;
                primaryText.color = new Color(1f, 0.9f, 0.2f, 1f);
                primaryText.text = "LEGACY TEXT 1234";
                primaryText.raycastTarget = false;

                GameObject translucentObject = new("Legacy translucent text", typeof(RectTransform), typeof(Text));
                translucentObject.transform.SetParent(legacyContainer.transform, false);
                RectTransform translucentRect = (RectTransform)translucentObject.transform;
                translucentRect.anchoredPosition = new Vector2(0, -65);
                translucentRect.sizeDelta = new Vector2(820, 140);
                Text translucentText = translucentObject.GetComponent<Text>();
                translucentText.font = legacyFont;
                translucentText.fontSize = 54;
                translucentText.fontStyle = FontStyle.Bold;
                translucentText.alignment = TextAnchor.MiddleCenter;
                translucentText.color = new Color(0.2f, 0.9f, 1f, 0.65f);
                translucentText.text = "ALPHA8 TRANSLUCENT";
                translucentText.raycastTarget = false;

                try
                {
                    yield return Compare("LegacyText", report);
                    yield return Compare("ContinuousLegacyTextUpdate", report, () =>
                    {
                        primaryText.text = "UPDATED LEGACY " + Time.frameCount;
                        primaryText.color = new Color(0.3f, 1f, 0.45f, 0.9f);
                        translucentText.text = "DYNAMIC FONT " + Time.frameCount;
                    });
                }
                finally
                {
                    Destroy(legacyContainer);
                }
            }

            if (Probe.SourceCanvas.renderMode == RenderMode.ScreenSpaceCamera)
            {
                yield return Compare("CameraPlaneDistance", report, () => Probe.SourceCanvas.planeDistance = 4);
                yield return Compare("CameraProjectionChange", report, () =>
                {
                    Camera.main.orthographicSize = 5.2f;
                    Camera.main.fieldOfView = 43;
                });
                SelectCase(6);
                RectMask2D clip = Cases[6].GetComponentInChildren<RectMask2D>();
                Vector4 padding = clip.padding;
                Vector2Int softness = clip.softness;
                yield return Compare("CameraDynamicSoftClip", report, () =>
                {
                    clip.padding = new Vector4(40, 30, 50, 20);
                    clip.softness = new Vector2Int(40, 30);
                });
                clip.padding = padding;
                clip.softness = softness;
                SelectCase(0);
            }

            // ===== 原生绘制抑制 =====
            Probe.Mode = CanvasReplayProbe.ProbeMode.SuppressOnly;
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D suppressed = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(outputDirectory, "Suppressed.png"), suppressed.EncodeToPNG());
            int nonBlack = 0;
            foreach (Color32 color in suppressed.GetPixels32())
                if (color.r > 2 || color.g > 2 || color.b > 2) nonBlack++;
            report.SuppressionPassed = nonBlack == 0 && string.IsNullOrEmpty(ReplayDiagnostic);
            Destroy(suppressed);

            yield return null;
            GameObject suppressionMarker = new GameObject("Suppression marker", typeof(RectTransform), typeof(Image));
            suppressionMarker.transform.SetParent(Cases[0].transform, false);
            ((RectTransform)suppressionMarker.transform).sizeDelta = new Vector2(180, 180);
            yield return new WaitForEndOfFrame();
            Texture2D newGraphicSuppressed = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(outputDirectory, "NewGraphicSuppressed.png"), newGraphicSuppressed.EncodeToPNG());
            nonBlack = 0;
            foreach (Color32 color in newGraphicSuppressed.GetPixels32())
                if (color.r > 2 || color.g > 2 || color.b > 2) nonBlack++;
            report.NewGraphicSuppressionPassed = nonBlack == 0 && string.IsNullOrEmpty(ReplayDiagnostic)
                && ReplayFrame == Time.frameCount;
            Destroy(newGraphicSuppressed);
            Destroy(suppressionMarker);

            Probe.Mode = CanvasReplayProbe.ProbeMode.Replay;
            for (int i = 0; i < 8; i++)
            {
                yield return null;
                int beforeReplay = Probe.ReplayCount;
                yield return new WaitForEndOfFrame();
                report.SingleSubmissionPassed &= Probe.ReplayCount - beforeReplay == 1;
                report.ContinuousFramesPassed &= ReplayFrame == Time.frameCount && string.IsNullOrEmpty(ReplayDiagnostic);
            }

            // ===== 交互与禁用恢复 =====
            SelectCase(Cases.Length - 1);
            Probe.Mode = CanvasReplayProbe.ProbeMode.Replay;
            yield return null;
            yield return new WaitForEndOfFrame();
            yield return null;
            Camera eventCamera = IsOverlay ? null : Probe.SourceCanvas.worldCamera;
            Vector2 position = RectTransformUtility.WorldToScreenPoint(eventCamera, TestButton.transform.position);
            PointerEventData pointer = new(EventSystem.current) { position = position };
            List<RaycastResult> hits = new();
            EventSystem.current.RaycastAll(pointer, hits);
            GameObject hitButton = hits.Count > 0 ? ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject) : null;
            report.RaycastPassed = hitButton == TestButton.gameObject;
            int before = clicks;
            if (hitButton) ExecuteEvents.Execute(hitButton, pointer, ExecuteEvents.pointerClickHandler);
            report.ClickPassed = clicks == before + 1;

            // 保留真实 GraphicRaycaster 的过滤路径，验证接管恢复不会绕过 CanvasGroup 或矩形裁剪。
            CanvasGroup blocked = TestButton.gameObject.AddComponent<CanvasGroup>();
            blocked.blocksRaycasts = false;
            hits.Clear();
            EventSystem.current.RaycastAll(pointer, hits);
            report.RaycastFilterPassed = !hits.Exists(hit => ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit.gameObject) == TestButton.gameObject);
            Destroy(blocked);
            RectMask2D buttonClip = TestButton.gameObject.AddComponent<RectMask2D>();
            buttonClip.padding = new Vector4(TestButton.image.rectTransform.rect.width * 0.75f, 0, 0, 0);
            yield return null;
            hits.Clear();
            EventSystem.current.RaycastAll(pointer, hits);
            report.ClippedRaycastPassed = !hits.Exists(hit => ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit.gameObject) == TestButton.gameObject);
            Destroy(buttonClip);
            yield return null;
            UIBlurComposition.AutoCreateSuppressed = true;
            try
            {
                Probe.enabled = false;
                yield return new WaitForEndOfFrame();
                report.NativeRestorePassed = !TestButton.image.canvasRenderer.cull && !Probe.Result && !Probe.OverlayResult;
                Probe.enabled = true;
            }
            finally
            {
                UIBlurComposition.AutoCreateSuppressed = false;
            }

            report.Completed = true;
            report.Passed = report.Cases.TrueForAll(result => result.Passed) && report.SuppressionPassed
                && report.NewGraphicSuppressionPassed && report.RaycastPassed && report.ClickPassed
                && report.RaycastFilterPassed && report.ClippedRaycastPassed
                && report.NativeRestorePassed && report.SingleSubmissionPassed && report.ContinuousFramesPassed
                && report.BackgroundOverridePassed;
            File.WriteAllText(Path.Combine(outputDirectory, "Report.json"), JsonUtility.ToJson(report, true));
            File.WriteAllText(Path.Combine(Application.dataPath, "../BlurUIValidation/Latest.txt"), outputDirectory);
            Probe.Mode = CanvasReplayProbe.ProbeMode.Native;
            SelectCase(0);
            Debug.Log($"Blur UI Lab {modeName} 验证完成：{(report.Passed ? "PASS" : "FAIL")} {outputDirectory}");
#if UNITY_EDITOR
            UnityEditor.SessionState.SetString("BlurUICompositionLab.LastReport", outputDirectory);
            UnityEditor.SessionState.SetBool("BlurUICompositionLab.Completed", true);
#endif
        }

        IEnumerator ValidateBackgroundOverride(Report report)
        {
            Probe.Mode = CanvasReplayProbe.ProbeMode.SuppressOnly;
            for (int i = 0; i < 3; i++) yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D black = ScreenCapture.CaptureScreenshotAsTexture();
            bool suppressedBlack = IsBlack(black);
            Destroy(black);
            environment.OverrideEnabled = false;
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D scene = ScreenCapture.CaptureScreenshotAsTexture();
            bool sceneVisible = !IsBlack(scene);
            SaveBackground("SceneWithoutOverride", scene);
            Destroy(scene);
            environment.OverrideEnabled = true;
            Probe.Mode = CanvasReplayProbe.ProbeMode.Native;
            bool active = Probe.SourceCanvas.gameObject.activeSelf;
            try
            {
                Probe.SourceCanvas.gameObject.SetActive(false);
                yield return null;
                yield return new WaitForEndOfFrame();
                Texture2D native = ScreenCapture.CaptureScreenshotAsTexture();
                report.BackgroundOverridePassed = suppressedBlack && sceneVisible && IsBlack(native);
                SaveBackground("NativeBlackBackground", native);
                Destroy(native);
            }
            finally
            {
                Probe.SourceCanvas.gameObject.SetActive(active);
                environment.OverrideEnabled = true;
            }
            Debug.Log($"Blur UI Lab 背景覆盖：{(report.BackgroundOverridePassed ? "PASS" : "FAIL")}");
        }

        static bool IsBlack(Texture2D image)
        {
            foreach (Color32 color in image.GetPixels32())
                if (color.r > 2 || color.g > 2 || color.b > 2) return false;
            return true;
        }

        void SaveBackground(string name, Texture2D image) => File.WriteAllBytes(Path.Combine(outputDirectory, name + ".png"), image.EncodeToPNG());

        IEnumerator Compare(string caseName, Report report, Action change = null)
        {
            Texture2D native;
            Texture2D replay;
            string diagnostic;
            bool currentFrame;
            string order;
            if (change == null)
            {
                Probe.Mode = CanvasReplayProbe.ProbeMode.Native;
                yield return null;
                yield return new WaitForEndOfFrame();
                native = ScreenCapture.CaptureScreenshotAsTexture();
                Probe.Mode = CanvasReplayProbe.ProbeMode.Replay;
                yield return null;
                yield return new WaitForEndOfFrame();
                replay = ScreenCapture.CaptureScreenshotAsTexture();
                diagnostic = ReplayDiagnostic;
                currentFrame = ReplayFrame == Time.frameCount;
                order = ReplayOrder;
            }
            else
            {
                Probe.Mode = CanvasReplayProbe.ProbeMode.Replay;
                for (int i = 0; i < 3; i++)
                {
                    yield return null;
                    yield return new WaitForEndOfFrame();
                }
                yield return null;
                change();
                yield return new WaitForEndOfFrame();
                replay = ScreenCapture.CaptureScreenshotAsTexture();
                diagnostic = ReplayDiagnostic;
                currentFrame = ReplayFrame == Time.frameCount;
                order = ReplayOrder;
                Probe.Mode = CanvasReplayProbe.ProbeMode.Native;
                yield return null;
                yield return new WaitForEndOfFrame();
                native = ScreenCapture.CaptureScreenshotAsTexture();
            }

            CaseResult result = new()
            {
                Name = caseName,
                Diagnostic = diagnostic,
                Width = native.width,
                Height = native.height,
                DrawCount = IsOverlay ? Probe.OverlayDrawCount : Probe.DrawCount
            };
            Color32[] expected = native.GetPixels32();
            Color32[] actual = replay.GetPixels32();
            Color32[] differences = new Color32[expected.Length];
            if (native.width != replay.width || native.height != replay.height)
            {
                result.Diagnostic = "截图期间分辨率发生变化，不能进行像素对照。";
            }
            else
            {
                long sum = 0;
                int changed = 0;
                int minChannel = 255;
                int maxChannel = 0;
                for (int i = 0; i < expected.Length; i++)
                {
                    int r = Math.Abs(expected[i].r - actual[i].r);
                    int g = Math.Abs(expected[i].g - actual[i].g);
                    int b = Math.Abs(expected[i].b - actual[i].b);
                    int maximum = Math.Max(r, Math.Max(g, b));
                    minChannel = Math.Min(minChannel, Math.Min(expected[i].r, Math.Min(expected[i].g, expected[i].b)));
                    maxChannel = Math.Max(maxChannel, Math.Max(expected[i].r, Math.Max(expected[i].g, expected[i].b)));
                    sum += r + g + b;
                    if (maximum > 2) changed++;
                    result.MaxChannelError = Math.Max(result.MaxChannelError, maximum);
                    differences[i] = new Color32((byte)Math.Min(r * 8, 255), (byte)Math.Min(g * 8, 255), (byte)Math.Min(b * 8, 255), 255);
                }
                result.MeanChannelError = sum / (expected.Length * 3.0);
                result.DifferentPixelRatio = changed / (double)expected.Length;
                // TMP Sprite 不在支持范围，改为检查明确诊断与完整原生回退；不能用两张黑图当作成功。
                bool rejectedSprite = caseName == "TMPSubmesh" && diagnostic != null && diagnostic.Contains("TextMeshPro/Sprite");
                result.Passed = result.DifferentPixelRatio <= 0.001 && maxChannel - minChannel > 8
                    && (rejectedSprite ? !currentFrame : string.IsNullOrEmpty(result.Diagnostic) && currentFrame);
                if (rejectedSprite) result.Name = "UnsupportedTMPSpriteRestoresNative";
            }
            Texture2D diff = new(native.width, native.height, TextureFormat.RGBA32, false);
            diff.SetPixels32(differences);
            diff.Apply();
            File.WriteAllBytes(Path.Combine(outputDirectory, caseName + "-Native.png"), native.EncodeToPNG());
            File.WriteAllBytes(Path.Combine(outputDirectory, caseName + "-Replay.png"), replay.EncodeToPNG());
            File.WriteAllBytes(Path.Combine(outputDirectory, caseName + "-Diff8x.png"), diff.EncodeToPNG());
            File.WriteAllText(Path.Combine(outputDirectory, caseName + "-Order.txt"), order ?? "");
            report.Cases.Add(result);
            Debug.Log($"Blur UI Lab {caseName}: {(result.Passed ? "PASS" : "FAIL")}, 差异比例 {result.DifferentPixelRatio:P4}, 最大差值 {result.MaxChannelError}");
            Destroy(native);
            Destroy(replay);
            Destroy(diff);
        }
    }
}
