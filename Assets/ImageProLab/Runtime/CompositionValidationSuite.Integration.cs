using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Nova.IMGPro.CompositionLab
{
    public sealed partial class CompositionValidationSuite
    {
        void ValidateImageProInputs()
        {
            ImagePro image = new GameObject("ImagePro inputs", typeof(RectTransform), typeof(CanvasRenderer), typeof(ImagePro)).GetComponent<ImagePro>();
            Material shared = new(Shader.Find(ImagePro.ImageProShaderName));
            Texture2D atlas = new(64, 64);
            Texture2D alphaOnly = new(16, 16, TextureFormat.Alpha8, false);
            Sprite sprite = Sprite.Create(atlas, new Rect(16, 16, 32, 32), Vector2.one * 0.5f, 100, 0, SpriteMeshType.FullRect);
            try
            {
                AddLifecycleCheck("Integration/AlphaOnlyTextureDetection",
                    UIBlurCompositionRenderer.IsAlphaOnlyTexture(alphaOnly)
                    && !UIBlurCompositionRenderer.IsAlphaOnlyTexture(atlas)
                    && !UIBlurCompositionRenderer.IsAlphaOnlyTexture(Texture2D.whiteTexture)
                    && !UIBlurCompositionRenderer.IsAlphaOnlyTexture(null));

                // ===== 动态材质不能继续改写共享参数 =====
                shared.SetInt("_GradientColorLength", 2);
                shared.SetInt("_GradientAlphaLength", 2);
                shared.SetColor("_GradientColor0", Color.clear);
                shared.SetColor("_GradientColor1", Color.white);
                shared.SetColor("_GradientAlpha0", Color.red);
                shared.SetColor("_GradientAlpha1", Color.white);
                image.ProceduralEnabled = true;
                image.MaterialMode = MaterialMode.Shared;
                image.material = shared;
                Vector4 original = shared.GetVector("_RectangleCornerRadius");
                bool wasShared = image.Rectangle.ShouldModifySharedMat;
                image.BlurEnabled = true;
                var rectangle = image.Rectangle;
                rectangle.CornerRadius = original + Vector4.one;
                image.Rectangle = rectangle;
                AddLifecycleCheck("Integration/BlurDetachesSharedMaterial", wasShared && image.material != shared
                    && !image.Circle.ShouldModifySharedMat && !image.Hexagon.ShouldModifySharedMat
                    && !image.GradientEffect.ShouldModifySharedMat && shared.GetVector("_RectangleCornerRadius") == original);

                // ===== 图集中央的子图占用 0.25 到 0.75，形状仍在完整矩形内归一化 =====
                using VertexHelper vertices = new();
                Rect rect = image.rectTransform.rect;
                foreach (Image.FillMethod method in Enum.GetValues(typeof(Image.FillMethod)))
                {
                    ImageProHelper.GenerateFilledSprite(vertices, false, null, image.rectTransform, sprite, Color.white,
                        method, 0.625f, 1, true);
                    bool valid = vertices.currentVertCount > 0;
                    UIVertex vertex = default;
                    for (int i = 0; i < vertices.currentVertCount; i++)
                    {
                        vertices.PopulateUIVertex(ref vertex, i);
                        Vector2 local = Rect.PointToNormalized(rect, vertex.position);
                        valid &= (Vector2)vertex.uv1 == local && (Vector2)vertex.uv0 == Vector2.one * 0.25f + local * 0.5f;
                    }
                    AddLifecycleCheck($"Integration/FilledAtlas/{method}", valid);
                }
            }
            finally
            {
                Destroy(image.gameObject);
                Destroy(shared);
                Destroy(sprite);
                Destroy(alphaOnly);
                Destroy(atlas);
            }
        }

        IEnumerator ValidateIntegration()
        {
            ValidateImageProInputs();
            ImagePro first = First.GetComponent<ImagePro>();
            ImagePro second = Second.GetComponent<ImagePro>();
            Probe.enabled = false;
            Destroy(First);
            Destroy(Second);
            yield return null;
            yield return new WaitForEndOfFrame();
            UIBlurComposition domain = UIBlurComposition.Active;
            AddLifecycleCheck("Integration/AutoCreatedDomain", domain && domain.IsComposing);
            if (!domain) yield break;
            ImagePro[] panels = { first, second };
            AddLifecycleCheck("Integration/NoPanelMarkers", !first.GetComponent<CompositionBlurPanel>() && !second.GetComponent<CompositionBlurPanel>());
            for (int mode = 0; mode < 3; mode++)
            {
                string prefix = "Integration-" + (mode == 0 ? "Overlay" : mode == 1 ? "CameraOrtho" : "CameraPerspective");
                Probe.SourceCanvas.renderMode = mode == 0 ? RenderMode.ScreenSpaceOverlay : RenderMode.ScreenSpaceCamera;
                if (mode != 0) Probe.SourceCanvas.worldCamera = Camera.main;
                Camera.main.orthographic = mode != 2;
                FirstText.ForceMeshUpdate();
                SecondText.ForceMeshUpdate();
                yield return ValidateOpaquePrefix(prefix + "-OpaquePrefix", domain, first, second);
                yield return CompareIntegrationCase(prefix + "-Baseline", domain, panels);
                domain.Mode = UIBlurCompositionRenderer.ProbeMode.Replay;
                for (int i = 0; i < 3; i++) yield return null;
                yield return new WaitForEndOfFrame();
                int sourceRoots = CountSourceRoots(domain, out int cameraRoots, out int overlayRoots);
                AddLifecycleCheck(prefix + "/SourceRoots", sourceRoots == 1
                    && cameraRoots == (mode == 0 ? 0 : 1) && overlayRoots == (mode == 0 ? 1 : 0));
                yield return CompareIntegrationCase(prefix + "-CurrentFrame", domain, panels, () =>
                {
                    Marker.color = new Color(0.2f, 0.5f, 0.9f);
                    Marker.rectTransform.anchoredPosition += new Vector2(23, 11);
                    SceneMarker.position += new Vector3(0.1f, 0.05f, 0);
                    FirstText.text = "Integrated foreground";
                });
                yield return CompareIntegrationCase(prefix + "-Reorder", domain, panels, () => second.transform.SetSiblingIndex(1));
                yield return CompareIntegrationCase(prefix + "-RestoreOrder", domain, panels, () => second.transform.SetAsLastSibling());
                yield return CompareIntegrationCase(prefix + "-Procedural", domain, panels, () => first.ProceduralEnabled = true);
                first.ProceduralEnabled = false;
                yield return CompareIntegrationCase(prefix + "-BlurDisabled", domain, panels, () => first.BlurEnabled = false);
                AddLifecycleCheck(prefix + "/DisabledStateReleased", !domain.TryGetPanelState(first, out _));
                yield return CompareIntegrationCase(prefix + "-BlurEnabled", domain, panels, () => first.BlurEnabled = true);
                yield return CompareIntegrationCase(prefix + "-GraphicDisabled", domain, panels, () => first.enabled = false);
                yield return CompareIntegrationCase(prefix + "-GraphicEnabled", domain, panels, () => first.enabled = true);
                RectMask2D clip = Scope.gameObject.AddComponent<RectMask2D>();
                clip.softness = new Vector2Int(15, 20);
                yield return CompareIntegrationCase(prefix + "-SoftClip", domain, panels);
                Destroy(clip);
                yield return null;
                GameObject temporary = Instantiate(first.gameObject, Scope);
                temporary.name = "Automatic temporary blur";
                ImagePro added = temporary.GetComponent<ImagePro>();
                yield return CompareIntegrationCase(prefix + "-DynamicPanel", domain, new[] { first, second, added });
                Destroy(temporary);
                yield return null;
                yield return CompareIntegrationCase(prefix + "-RemovedPanel", domain, panels);
                yield return ValidateLegacyText(prefix + "-LegacyText", domain, first, second);

                // 像素参考可能已回收面板状态，先恢复实际合成，防止对空资源的释放检查假通过。
                domain.Mode = UIBlurCompositionRenderer.ProbeMode.Replay;
                for (int i = 0; i < 3; i++) yield return null;
                yield return new WaitForEndOfFrame();
                RenderTexture sharedBefore = domain.Input;
                bool hadFirst = domain.TryGetPanelState(first, out UIBlurPanelState firstState);
                bool hadSecond = domain.TryGetPanelState(second, out UIBlurPanelState secondState);
                RenderTexture firstBefore = firstState?.Output;
                RenderTexture secondBefore = secondState?.Output;
                bool allocated = sharedBefore && sharedBefore.IsCreated() && hadFirst && hadSecond
                    && firstBefore && secondBefore && domain.PanelCount == 2;
                AddLifecycleCheck(prefix + "/AllocatedBeforeLastPanelRelease", allocated);
                first.BlurEnabled = false;
                yield return null;
                yield return new WaitForEndOfFrame();
                AddLifecycleCheck(prefix + "/SharedInputRetainedForRemainingPanel", allocated && !firstBefore
                    && domain.PanelCount == 1 && domain.Input == sharedBefore && sharedBefore && sharedBefore.IsCreated()
                    && secondState.RecordedFrame == Time.frameCount);
                second.BlurEnabled = false;
                yield return null;
                yield return new WaitForEndOfFrame();
                AddLifecycleCheck(prefix + "/SharedInputReleasedAfterLastPanelDisabled", allocated
                    && !sharedBefore && !secondBefore && !domain.Input && domain.PanelCount == 0);
                first.BlurEnabled = second.BlurEnabled = true;
                yield return CompareIntegrationCase(prefix + "-SharedInputRecreated", domain, panels);
            }
            UIBlurComposition.DestroyRuntimeInstance(true);
            yield return null;
            First = first.gameObject.AddComponent<CompositionBlurPanel>();
            Second = second.gameObject.AddComponent<CompositionBlurPanel>();
            Probe.enabled = true;
        }

        static Font GetBuiltinLegacyFont()
        {
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (!font) font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            return font;
        }

        IEnumerator ValidateLegacyText(string name, UIBlurComposition domain, ImagePro first, ImagePro second)
        {
            Font font = GetBuiltinLegacyFont();
            AddLifecycleCheck(name + "/BuiltinFontAvailable", font);
            if (!font) yield break;

            GameObject labelObject = new("Legacy UI Text", typeof(RectTransform), typeof(Text));
            labelObject.transform.SetParent(first.transform, false);
            RectTransform rect = (RectTransform)labelObject.transform;
            // 位于 B 面板中部：避开 FirstText（+75）与 C 黄条（-100），左侧为前景直显、右侧进入 D 面板模糊输入。
            rect.anchoredPosition = new Vector2(0, -10);
            rect.sizeDelta = new Vector2(500, 80);

            Text label = labelObject.GetComponent<Text>();
            label.font = font;
            label.fontSize = 48;
            label.fontStyle = FontStyle.Bold;
            label.alignment = TextAnchor.MiddleCenter;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.color = new Color(1f, 0.08f, 0.08f, 1f);
            label.text = "LEGACY TEXT 1234";
            label.raycastTarget = false;

            ImagePro[] panels = { first, second };
            Texture2D replayCapture = null;
            try
            {
                yield return null;
                yield return new WaitForEndOfFrame();
                Texture fontTexture = label.mainTexture;
                AddLifecycleCheck(name + "/UsesAlpha8FontTexture",
                    fontTexture && UIBlurCompositionRenderer.IsAlphaOnlyTexture(fontTexture),
                    fontTexture ? $"Texture={fontTexture.name}; Format={fontTexture.graphicsFormat}" : "Texture=null");

                // 同时验证前景绘制与被后方模糊面板 D 采集为前序输入时的像素一致性。
                yield return CompareIntegrationCase(name, domain, panels);

                // 显式核验重放画面内存在高亮度着色字形像素，避免缺失 _TextureSampleAdd 变黑漏检。
                domain.Mode = UIBlurCompositionRenderer.ProbeMode.Replay;
                for (int i = 0; i < 3; i++) yield return null;
                yield return new WaitForEndOfFrame();
                replayCapture = ScreenCapture.CaptureScreenshotAsTexture();
                int coloredGlyphPixels = CountColoredPixelsInRect(replayCapture, rect,
                    Probe.SourceCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : Probe.SourceCanvas.worldCamera);
                AddLifecycleCheck(name + "/ColoredGlyphPixelsPresent", coloredGlyphPixels >= 100,
                    $"ColoredPixels={coloredGlyphPixels}");

                yield return CompareIntegrationCase(name + "-DynamicUpdate", domain, panels, () =>
                {
                    label.text = "UPDATED LEGACY\nFRAME " + Time.frameCount;
                    label.color = new Color(0.25f, 0.95f, 0.45f, 0.85f);
                });
            }
            finally
            {
                if (replayCapture) Destroy(replayCapture);
                Destroy(labelObject);
            }
        }

        static int CountColoredPixelsInRect(Texture2D screen, RectTransform rect, Camera camera)
        {
            Vector3[] corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            float minX = float.MaxValue;
            float minY = float.MaxValue;
            float maxX = float.MinValue;
            float maxY = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(camera, corners[i]);
                if (screenPoint.x < minX) minX = screenPoint.x;
                if (screenPoint.y < minY) minY = screenPoint.y;
                if (screenPoint.x > maxX) maxX = screenPoint.x;
                if (screenPoint.y > maxY) maxY = screenPoint.y;
            }
            int x0 = Mathf.Clamp(Mathf.FloorToInt(minX), 0, screen.width - 1);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(minY), 0, screen.height - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt(maxX), 0, screen.width - 1);
            int y1 = Mathf.Clamp(Mathf.CeilToInt(maxY), 0, screen.height - 1);
            int count = 0;
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    Color pixel = screen.GetPixel(x, y);
                    // 目标文字为高亮纯红 (1, 0.08, 0.08)，与场景内其他颜色区分开，变黑时 r 接近 0。
                    if (pixel.r > 0.75f && pixel.g < 0.25f && pixel.b < 0.25f) count++;
                }
            }
            return count;
        }

        static int CountSourceRoots(UIBlurComposition domain, out int cameraRoots, out int overlayRoots)
        {
            cameraRoots = 0;
            overlayRoots = 0;
            // 嵌套画布由所属根统一计入。
            foreach (Canvas canvas in FindObjectsOfType<Canvas>())
            {
                if (!canvas.isRootCanvas || !canvas.isActiveAndEnabled || canvas.targetDisplay != 0) continue;
                if (canvas.renderMode == RenderMode.ScreenSpaceCamera && canvas.worldCamera == Camera.main) cameraRoots++;
                else if (canvas.renderMode == RenderMode.ScreenSpaceOverlay) overlayRoots++;
            }
            return cameraRoots + overlayRoots;
        }

        IEnumerator ValidateOpaquePrefix(string name, UIBlurComposition domain, ImagePro first, ImagePro second)
        {
            Color markerColor = Marker.color;
            Color panelColor = first.color;
            float blending = first.ImageBlending;
            bool secondEnabled = second.enabled;
            List<Texture2D> snapshots = new();
            domain.Mode = UIBlurCompositionRenderer.ProbeMode.Replay;
            first.color = new Color(panelColor.r, panelColor.g, panelColor.b, 1);
            first.ImageBlending = 0;
            try
            {
                // 取 A 与 B 的重叠内点，避开文字、C 和 D；B 完全不透明，排除透明混合透出 A 的假通过。
                // 用已知红/绿输入判断内容，不以生产输出自身作为唯一参考。
                for (int colorIndex = 0; colorIndex < 2; colorIndex++)
                {
                    Marker.color = colorIndex == 0 ? Color.red : Color.green;
                    second.enabled = true;
                    for (int i = 0; i < 3; i++) yield return null;
                    yield return new WaitForEndOfFrame();
                    bool valid = domain.TryGetPanelState(first, out UIBlurPanelState firstState)
                        && firstState.RecordedFrame == Time.frameCount && firstState.Output && domain.Input;
                    valid &= domain.TryGetPanelState(second, out UIBlurPanelState secondState)
                        && secondState.RecordedFrame == Time.frameCount && secondState.Output;
                    string prefix = name + (colorIndex == 0 ? "-Red" : "-Green");
                    AddLifecycleCheck(prefix + "/BothPanelsRecorded", valid && firstState.Output != secondState.Output);
                    if (!valid) yield break;
                    Texture2D output = ReadTexture(firstState.Output);
                    Texture2D input = ReadTexture(domain.Input);
                    Texture2D screen = ScreenCapture.CaptureScreenshotAsTexture();
                    snapshots.Add(output);
                    snapshots.Add(input);
                    snapshots.Add(screen);
                    Save(prefix + "-B-Output", output);
                    Save(prefix + "-Screen", screen);
                    Camera camera = Probe.SourceCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : Probe.SourceCanvas.worldCamera;
                    Vector2 point = RectTransformUtility.WorldToScreenPoint(camera, first.rectTransform.TransformPoint(new Vector3(-150, 0, 0)));
                    int x = Mathf.FloorToInt(point.x);
                    int y = Mathf.FloorToInt(point.y);
                    bool inside = x >= 0 && y >= 0 && x < screen.width && y < screen.height;
                    AddLifecycleCheck(prefix + "/SampleInsideScreen", inside);
                    if (!inside) yield break;
                    Color blurred = output.GetPixel(x, y);
                    Color visible = screen.GetPixel(x, y);
                    float outputSignal = colorIndex == 0 ? blurred.r - blurred.g : blurred.g - blurred.r;
                    float screenSignal = colorIndex == 0 ? visible.r - visible.g : visible.g - visible.r;
                    AddLifecycleCheck(prefix + "/EarlierUIInBlurOutput", outputSignal > 0.5f, $"Pixel=({x},{y}); Output={blurred}");
                    AddLifecycleCheck(prefix + "/EarlierUIVisibleThroughOpaqueBlur", screenSignal > 0.5f,
                        $"Alpha={first.color.a}; ImageBlending={first.ImageBlending}; Screen={visible}");

                    // D 退出后，共享输入停在 B 的前缀。输入内容应改变，但 B 的独立输出必须保持一致。
                    second.enabled = false;
                    for (int i = 0; i < 3; i++) yield return null;
                    yield return new WaitForEndOfFrame();
                    Texture2D withoutLaterPanel = ReadTexture(firstState.Output);
                    Texture2D earlierInput = ReadTexture(domain.Input);
                    snapshots.Add(withoutLaterPanel);
                    snapshots.Add(earlierInput);
                    report.Checks.Add(ComparePixels(prefix + "/LaterPanelDoesNotOverwriteEarlierOutput", output, withoutLaterPanel));
                    Check inputChanged = ComparePixels(prefix + "/SharedInputAdvancesPerPanel", earlierInput, input, false);
                    inputChanged.Passed = inputChanged.DifferentPixelRatio > 0.01;
                    inputChanged.Detail = "D 启用时共享输入包含 B、B 文字和 C；D 禁用时共享输入停在 B 绘制之前。";
                    report.Checks.Add(inputChanged);
                }
            }
            finally
            {
                Marker.color = markerColor;
                first.color = panelColor;
                first.ImageBlending = blending;
                second.enabled = secondEnabled;
                foreach (Texture2D texture in snapshots) if (texture) Destroy(texture);
            }
        }

        IEnumerator CompareIntegrationCase(string name, UIBlurComposition domain, ImagePro[] panels, Action change = null)
        {
            domain.Mode = UIBlurCompositionRenderer.ProbeMode.Replay;
            for (int i = 0; i < 3; i++) yield return null;
            change?.Invoke();
            int before = domain.ReplayCount;
            yield return new WaitForEndOfFrame();
            bool overlay = Probe.SourceCanvas.renderMode == RenderMode.ScreenSpaceOverlay;
            int submitted = overlay ? domain.OverlaySubmittedFrame : domain.SubmittedFrame;
            string diagnostic = overlay ? domain.OverlayDiagnostic : domain.Diagnostic;
            bool valid = submitted == Time.frameCount && domain.ReplayCount == before + 1 && string.IsNullOrEmpty(diagnostic);
            bool dedicatedOutputs = true;
            HashSet<RenderTexture> uniqueOutputs = new();
            foreach (ImagePro panel in panels)
                if (panel.isActiveAndEnabled && panel.BlurEnabled)
                {
                    bool hasState = domain.TryGetPanelState(panel, out UIBlurPanelState state);
                    valid &= hasState && state.RecordedFrame == Time.frameCount && domain.Input && state.Output;
                    if (hasState) dedicatedOutputs &= state.Output != domain.Input && uniqueOutputs.Add(state.Output);
                }
            AddLifecycleCheck(name + "/CurrentFrame", valid, diagnostic ?? $"Frame={Time.frameCount}; Submitted={submitted}; Count={domain.ReplayCount - before}");
            AddLifecycleCheck(name + "/SharedInputAndDedicatedOutputs", valid && dedicatedOutputs);
            if (!valid) yield break;
            Texture2D actual = ScreenCapture.CaptureScreenshotAsTexture();
            Save(name + "-Screen", actual);
            Texture2D composed = ReadTexture(overlay ? domain.OverlayResult : domain.Result);
            Save(name + "-Composition", composed);
            System.IO.File.WriteAllText(System.IO.Path.Combine(directory, name + "-State.txt"),
                $"Camera={domain.RenderingCamera}; Frame={Time.frameCount}; CameraSubmit={domain.SubmittedFrame}; OverlaySubmit={domain.OverlaySubmittedFrame}\n"
                + $"FirstCull={panels[0].canvasRenderer.cull}; Mesh={panels[0].canvasRenderer.GetMesh()?.vertexCount}\n"
                + (overlay ? domain.OverlayOrderTrace : domain.OrderTrace));
            report.Checks.Add(ComparePixels(name + "/ScreenEqualsComposition", composed, actual));
            Destroy(composed);
            List<Material> materials = new();
            List<RenderTexture> outputs = new();
            List<Texture2D> inputs = new();
            int lastPanelIndex = -1;
            int lastPanelDepth = int.MinValue;
            for (int i = 0; i < panels.Length; i++)
                if (panels[i].isActiveAndEnabled && panels[i].BlurEnabled && panels[i].depth > lastPanelDepth)
                {
                    lastPanelIndex = i;
                    lastPanelDepth = panels[i].depth;
                }
            for (int i = 0; i < panels.Length; i++)
            {
                ImagePro panel = panels[i];
                if (!panel.isActiveAndEnabled || !panel.BlurEnabled || !domain.TryGetPanelState(panel, out UIBlurPanelState state))
                {
                    materials.Add(null);
                    outputs.Add(null);
                    inputs.Add(null);
                    continue;
                }
                inputs.Add(i == lastPanelIndex ? ReadTexture(domain.Input) : null);
                RenderTexture frozen = new(state.Output.descriptor);
                frozen.Create();
                Graphics.CopyTexture(state.Output, frozen);
                outputs.Add(frozen);
                Material material = new(panel.materialForRendering);
                material.EnableKeyword("BLUR");
                material.SetTexture("_BlurTex", frozen);
                material.SetVector("_CropRegion", new Vector4(0, 0, 1, 1));
                materials.Add(material);
            }
            // 参考纹理独立冻结，隐藏原生图元触发正式状态释放时仍可验证此前面板的实际输出。
            Canvas.WillRenderCanvases bind = () =>
            {
                for (int i = 0; i < panels.Length; i++)
                    if (materials[i] && panels[i].isActiveAndEnabled) panels[i].canvasRenderer.SetMaterial(materials[i], 0);
            };
            domain.Mode = UIBlurCompositionRenderer.ProbeMode.Native;
            Canvas.willRenderCanvases += bind;
            List<Graphic> sourceGraphics = new(Probe.SourceCanvas.GetComponentsInChildren<Graphic>());
            Graphic[] graphics = sourceGraphics.ToArray();
            bool[] enabled = new bool[graphics.Length];
            for (int i = 0; i < graphics.Length; i++) enabled[i] = graphics[i].enabled;
            try
            {
                yield return null;
                yield return new WaitForEndOfFrame();
                Texture2D native = ScreenCapture.CaptureScreenshotAsTexture();
                report.Checks.Add(ComparePixels(name + "/FinalEqualsNative", native, actual));
                Save(name + "-Native", native);
                Destroy(native);
                for (int p = 0; p < panels.Length; p++)
                {
                    if (!inputs[p]) continue;
                    bool after = false;
                    for (int i = 0; i < graphics.Length; i++)
                    {
                        if (graphics[i] == panels[p]) after = true;
                        graphics[i].enabled = enabled[i] && !after;
                    }
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    Texture2D prefix = ScreenCapture.CaptureScreenshotAsTexture();
                    report.Checks.Add(ComparePixels(name + "/Input" + p + "EqualsNative", prefix, inputs[p]));
                    Destroy(prefix);
                    for (int i = 0; i < graphics.Length; i++) graphics[i].enabled = enabled[i];
                }
            }
            finally
            {
                Canvas.willRenderCanvases -= bind;
                for (int i = 0; i < graphics.Length; i++) if (graphics[i]) graphics[i].enabled = enabled[i];
                foreach (Material material in materials) if (material) Destroy(material);
                foreach (RenderTexture output in outputs) if (output) { output.Release(); Destroy(output); }
                foreach (Texture2D input in inputs) if (input) Destroy(input);
                Destroy(actual);
                foreach (ImagePro panel in panels) panel.SetMaterialDirty();
            }
        }
    }
}
