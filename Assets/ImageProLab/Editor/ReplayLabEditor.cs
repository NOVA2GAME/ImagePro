using System.IO;
using Nova.IMGPro;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Nova.IMGPro.CompositionLab.Editor
{
    public sealed class ReplayLabEditor : EditorWindow
    {
        const string ScenePath = "Assets/ImageProLab/Scenes/ReplayValidation.unity";
        const string CompositionScenePath = "Assets/ImageProLab/Scenes/CompositionValidation.unity";
        const string CameraScenePath = "Assets/ImageProLab/Scenes/CameraCompositionValidation.unity";
        const string AssetPath = "Assets/ImageProLab/Generated";
        Vector2 scrollPosition;

        [MenuItem("Tools/Blur UI Lab/打开验证面板 %&b")]
        public static void OpenLab() => GetWindow<ReplayLabEditor>("Blur UI Lab");

        public static void CreateScene()
        {
            if (EditorApplication.isPlaying) return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Directory.CreateDirectory(AssetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            AssetDatabase.Refresh();
            int rendererIndex = CompositionLabEditor.EnsureRenderer();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            Camera camera = new GameObject("Reference Camera", typeof(Camera)).GetComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.cullingMask = ~0;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            camera.GetUniversalAdditionalCameraData().SetRenderer(rendererIndex);
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            Canvas canvas = new GameObject("Source Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)).GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 2;
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2
                | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
            CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            Image background = Image("Background", canvas.transform, Vector2.zero, new Vector2(1280, 720), new Color(0.12f, 0.15f, 0.18f));
            Stretch(background.rectTransform);
            background.raycastTarget = false;

            GameObject controller = new("Validation Controller");
            CanvasReplayProbe probe = controller.AddComponent<CanvasReplayProbe>();
            probe.SourceCanvas = canvas;
            ReplayValidationSuite suite = controller.AddComponent<ReplayValidationSuite>();
            suite.Probe = probe;
            string[] names = { "Basic", "NestedCanvas", "OverrideSorting", "MaskPop", "NestedMask", "RectMask", "RectSoftness", "CanvasGroup", "TMPSubmesh", "ProceduralImage", "LayoutAndButton" };
            suite.Cases = new GameObject[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                RectTransform group = Rect(names[i], canvas.transform, Vector2.zero, new Vector2(1280, 720));
                Stretch(group);
                suite.Cases[i] = group.gameObject;
            }

            // ===== 几何、纹理与网格修改链 =====
            Transform basic = suite.Cases[0].transform;
            Image("A - opaque", basic, new Vector2(-220, 60), new Vector2(380, 270), new Color(0.92f, 0.23f, 0.27f));
            Image moving = Image("B - translucent", basic, new Vector2(-20, 5), new Vector2(360, 240), new Color(0.12f, 0.67f, 0.89f, 0.55f));
            suite.MovingRect = moving.rectTransform;
            suite.MovingImage = moving;
            suite.MovingText = Text("Dynamic Text", basic, new Vector2(-70, -180), new Vector2(700, 65), "Current frame 1357", 36);
            Image rotated = Image("Rotated", basic, new Vector2(390, 100), new Vector2(140, 140), new Color(0.96f, 0.78f, 0.18f));
            rotated.rectTransform.localRotation = Quaternion.Euler(0, 0, 23);
            rotated.gameObject.AddComponent<Outline>().effectColor = Color.black;
            RawImage raw = new GameObject("Raw checker", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            raw.transform.SetParent(basic, false);
            raw.rectTransform.anchoredPosition = new Vector2(360, -130);
            raw.rectTransform.sizeDelta = new Vector2(180, 100);
            string checkerPath = AssetPath + "/Checker.asset";
            Texture2D checker = AssetDatabase.LoadAssetAtPath<Texture2D>(checkerPath);
            if (!checker)
            {
                checker = new Texture2D(64, 64, TextureFormat.RGBA32, false) { name = "Checker", filterMode = FilterMode.Point };
                for (int y = 0; y < 64; y++)
                    for (int x = 0; x < 64; x++)
                        checker.SetPixel(x, y, ((x / 8 + y / 8) & 1) == 0 ? Color.white : new Color(0.1f, 0.65f, 0.35f));
                checker.Apply();
                AssetDatabase.CreateAsset(checker, checkerPath);
            }
            raw.texture = checker;

            // ===== Canvas 边界与覆盖排序 =====
            Transform nested = suite.Cases[1].transform;
            Image("Before nested", nested, new Vector2(-160, 30), new Vector2(400, 260), Color.red);
            RectTransform nestedRect = Rect("Nested Canvas", nested, Vector2.zero, new Vector2(1280, 720));
            nestedRect.gameObject.AddComponent<Canvas>();
            Image("Nested child", nestedRect, new Vector2(0, 0), new Vector2(400, 220), new Color(0, 1, 0, 0.65f));
            Image("After nested", nested, new Vector2(160, -30), new Vector2(400, 180), new Color(0, 0.4f, 1, 0.65f));
            Transform sorted = suite.Cases[2].transform;
            Image("Root first", sorted, new Vector2(-150, 0), new Vector2(400, 260), Color.red);
            RectTransform overrideRect = Rect("Override Canvas", sorted, Vector2.zero, new Vector2(1280, 720));
            Canvas sortCanvas = overrideRect.gameObject.AddComponent<Canvas>();
            sortCanvas.overrideSorting = true;
            sortCanvas.sortingOrder = 5;
            suite.SortingCanvas = sortCanvas;
            Image("Override green", overrideRect, Vector2.zero, new Vector2(400, 220), new Color(0, 1, 0, 0.65f));
            Image("Root last blue", sorted, new Vector2(150, -30), new Vector2(400, 180), new Color(0, 0.4f, 1, 0.65f));

            // ===== 模板写入、嵌套与退出恢复 =====
            Transform maskGroup = suite.Cases[3].transform;
            Image mask = Image("Left mask", maskGroup, new Vector2(-230, 0), new Vector2(280, 240), Color.white);
            mask.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            Image("Masked red", mask.transform, new Vector2(60, 0), new Vector2(400, 320), new Color(0.9f, 0.2f, 0.25f));
            Image secondMask = Image("Right mask", maskGroup, new Vector2(200, 0), new Vector2(260, 200), Color.white);
            secondMask.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            Image("Masked green", secondMask.transform, new Vector2(-60, 0), new Vector2(500, 320), new Color(0.1f, 0.85f, 0.4f));
            Image("After masks", maskGroup, new Vector2(0, -165), new Vector2(750, 45), new Color(0.2f, 0.55f, 1));
            Transform nestedMaskGroup = suite.Cases[4].transform;
            Image outer = Image("Outer mask", nestedMaskGroup, Vector2.zero, new Vector2(560, 330), new Color(0.15f, 0.3f, 0.5f));
            outer.gameObject.AddComponent<Mask>();
            Image inner = Image("Inner mask", outer.transform, new Vector2(-80, 30), new Vector2(230, 190), Color.white);
            inner.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            Image("Inside inner", inner.transform, Vector2.zero, new Vector2(700, 400), new Color(1, 0.6f, 0.1f));
            Image("After inner", outer.transform, new Vector2(200, -65), new Vector2(340, 100), new Color(0.2f, 0.9f, 0.6f));

            // ===== 矩形裁剪与软边 =====
            for (int i = 5; i <= 6; i++)
            {
                RectTransform clipRect = Rect("Clip viewport", suite.Cases[i].transform, Vector2.zero, new Vector2(460, 240));
                RectMask2D clip = clipRect.gameObject.AddComponent<RectMask2D>();
                clip.padding = new Vector4(12, 8, 20, 16);
                clip.softness = i == 6 ? new Vector2Int(24, 18) : Vector2Int.zero;
                Image("Clipped image", clipRect, new Vector2(150, 20), new Vector2(520, 310), new Color(0.9f, 0.25f, 0.3f));
                Text("Clipped TMP", clipRect, new Vector2(-40, -20), new Vector2(780, 100), "RectMask2D clipping 123456789", 38);
            }

            // ===== 透明继承 =====
            Transform alphaGroup = suite.Cases[7].transform;
            RectTransform alphaRect = Rect("Alpha group", alphaGroup, Vector2.zero, new Vector2(1000, 600));
            alphaRect.gameObject.AddComponent<CanvasGroup>().alpha = 0.45f;
            Image("Group red", alphaRect, new Vector2(-120, 0), new Vector2(400, 260), new Color(1, 0.2f, 0.2f, 0.6f));
            Image("Group cyan", alphaRect, new Vector2(120, -20), new Vector2(400, 240), new Color(0.15f, 0.8f, 1, 0.8f));
            Text("Group text", alphaRect, new Vector2(0, 100), new Vector2(650, 80), "CanvasGroup alpha 0.45", 34);
            RectTransform ignored = Rect("Ignore parent alpha", alphaRect, new Vector2(0, -200), new Vector2(500, 60));
            CanvasGroup ignoredGroup = ignored.gameObject.AddComponent<CanvasGroup>();
            ignoredGroup.ignoreParentGroups = true;
            ignoredGroup.alpha = 0.8f;
            Image("Independent alpha", ignored, Vector2.zero, new Vector2(500, 60), new Color(0.1f, 1, 0.4f));

            // ===== TMP 多材质子对象 =====
            TMP_Text tmp = Text("TMP mixed materials", suite.Cases[8].transform, Vector2.zero, new Vector2(1000, 350),
                "TextMeshPro <b>bold</b> <color=#45D590>color</color>\nSprite <sprite=0> and <sprite=1>\n<size=52>Size 52</size>", 36);
            tmp.spriteAsset = AssetDatabase.LoadAssetAtPath<TMP_SpriteAsset>("Assets/TextMesh Pro/Resources/Sprite Assets/EmojiOne.asset");

            // ===== 原插件的普通与程序化图形 =====
            Transform mpGroup = suite.Cases[9].transform;
            ImagePro plain = new GameObject("ImagePro plain", typeof(RectTransform), typeof(ImagePro)).GetComponent<ImagePro>();
            plain.transform.SetParent(mpGroup, false);
            plain.rectTransform.anchoredPosition = new Vector2(-200, 0);
            plain.rectTransform.sizeDelta = new Vector2(300, 240);
            plain.ProceduralEnabled = false;
            plain.BlurEnabled = false;
            plain.color = new Color(0.8f, 0.2f, 0.4f, 0.7f);
            ImagePro procedural = new GameObject("ImagePro procedural", typeof(RectTransform), typeof(ImagePro)).GetComponent<ImagePro>();
            procedural.transform.SetParent(mpGroup, false);
            procedural.rectTransform.anchoredPosition = new Vector2(170, 0);
            procedural.rectTransform.sizeDelta = new Vector2(320, 240);
            procedural.ProceduralEnabled = true;
            procedural.BlurEnabled = false;
            procedural.color = new Color(0.15f, 0.8f, 0.6f, 0.8f);

            // ===== 布局与交互 =====
            RectTransform layout = Rect("Horizontal layout", suite.Cases[10].transform, Vector2.zero, new Vector2(800, 150));
            HorizontalLayoutGroup layoutGroup = layout.gameObject.AddComponent<HorizontalLayoutGroup>();
            layoutGroup.spacing = 24;
            layoutGroup.childControlWidth = true;
            layoutGroup.childControlHeight = true;
            for (int i = 0; i < 3; i++)
            {
                Image item = Image("Layout item " + i, layout, Vector2.zero, new Vector2(240, 150), new Color(0.15f + i * 0.2f, 0.6f, 0.75f));
                LayoutElement element = item.gameObject.AddComponent<LayoutElement>();
                element.preferredWidth = 240;
                element.preferredHeight = 150;
                if (i == 1)
                {
                    suite.TestButton = item.gameObject.AddComponent<Button>();
                    suite.TestButton.targetGraphic = item;
                    suite.TestButton.transition = Selectable.Transition.None;
                    suite.ButtonLabel = Text("Button text", item.transform, Vector2.zero, new Vector2(230, 100), "Clicks: 0", 30);
                }
            }

            suite.SelectCase(0);
            EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), ScenePath);
            AssetDatabase.SaveAssets();
            Selection.activeGameObject = controller;
            Debug.Log("Blur UI Lab 对照场景已创建。使用 Tools/Blur UI Lab/打开验证面板 运行验证。");
        }

        void OnGUI()
        {
            scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);
            EditorGUILayout.LabelField("Blur UI Lab", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("插件当前功能验证与人工观察入口。回归报告写入项目根目录下对应目录。", MessageType.Info);

            EditorGUILayout.LabelField("验证场景", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("创建模糊合成场景") && !EditorApplication.isPlayingOrWillChangePlaymode) CompositionLabEditor.CreateScene();
            if (GUILayout.Button("打开模糊合成场景")) OpenScene(CompositionScenePath);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("创建多相机人工场景") && !EditorApplication.isPlayingOrWillChangePlaymode) CameraCompositionLabEditor.CreateScene();
            if (GUILayout.Button("打开多相机人工场景")) OpenScene(CameraScenePath);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("创建绘制回放场景") && !EditorApplication.isPlayingOrWillChangePlaymode) CreateScene();
            if (GUILayout.Button("打开绘制回放场景")) OpenScene(ScenePath);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("当前合成路径回归", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("完整合成回归") && !EditorApplication.isPlayingOrWillChangePlaymode) CompositionRegressionRunner.RunComposition();
            if (GUILayout.Button("插件集成回归") && !EditorApplication.isPlayingOrWillChangePlaymode) CompositionRegressionRunner.RunIntegration();
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("多相机链回归") && !EditorApplication.isPlayingOrWillChangePlaymode) CompositionRegressionRunner.RunCameraChain();
            if (GUILayout.Button("关闭域重载 Play 循环") && !EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if (EnsureCompositionScene()) CompositionPlayCycleValidation.Run();
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("编辑态预览回归") && !EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if (EnsureCompositionScene()) CompositionEditPreviewValidation.Run();
            }
            if (GUILayout.Button("连续重绘回归") && !EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if (EnsureCompositionScene()) CompositionRepaintValidation.Run();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("专项检查与兼容夹具", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("GPU 合成公式检查") && !EditorApplication.isPlayingOrWillChangePlaymode) CameraLayerCompositionValidation.Run();
            if (GUILayout.Button("检查当前相机配置") && !EditorApplication.isPlayingOrWillChangePlaymode) Nova.IMGPro.Editor.CameraCompositionConfigurationCheck.Check();
            EditorGUILayout.EndHorizontal();
            if (GUILayout.Button("绘制回放与交互回归") && !EditorApplication.isPlayingOrWillChangePlaymode) CompositionRegressionRunner.RunReplay();
            EditorGUILayout.HelpBox("绘制回放是旧原生绘制兼容夹具，用于检查材质、遮罩、排序和交互，不代表当前生产合成路径。", MessageType.None);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("验证构建", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("构建验证程序")) CompositionPlayerBuild.Build();
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("当前画面与诊断", EditorStyles.boldLabel);
            CompositionValidationSuite compositionSuite = FindObjectOfType<CompositionValidationSuite>();
            UIBlurCompositionRenderer probe = !Application.isPlaying && Nova.IMGPro.Editor.UIBlurCompositionPreview.Active
                ? Nova.IMGPro.Editor.UIBlurCompositionPreview.Active
                : Application.isPlaying && UIBlurComposition.Active ? UIBlurComposition.Active : FindObjectOfType<CanvasReplayProbe>();
            if (compositionSuite && probe)
                EditorGUILayout.HelpBox(!Application.isPlaying && Nova.IMGPro.Editor.UIBlurCompositionPreview.Active
                    ? "当前为编辑态 Game 合成预览，复用生产渲染路径。"
                    : Application.isPlaying && UIBlurComposition.Active
                    ? "当前为生产合成预览：共享输入、逐面板独立输出。"
                    : !Application.isPlaying ? "打开 Game 视图即可自动预览毛玻璃。普通 Play 自动按需启用生产合成。"
                    : "当前为自动验证夹具。", MessageType.Info);
            Canvas labCanvas = compositionSuite && compositionSuite.Probe ? compositionSuite.Probe.SourceCanvas
                : FindObjectOfType<CanvasReplayProbe>() is CanvasReplayProbe replayProbe ? replayProbe.SourceCanvas : null;
            if (probe && labCanvas)
            {
                EditorGUILayout.HelpBox("实验范围：多根屏幕 Canvas、单相机、D3D11、Linear、无后处理。Camera UI 须位于场景前方；场景遮挡和透明物体交错尚未支持。World Space 不支持。", MessageType.Info);
                EditorGUI.BeginChangeCheck();
                RenderMode canvasMode = (RenderMode)EditorGUILayout.EnumPopup("画布模式", labCanvas.renderMode);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(labCanvas, "Change Canvas mode");
                    probe.RestoreNative();
                    labCanvas.renderMode = canvasMode;
                    labCanvas.worldCamera = Camera.main;
                    EditorUtility.SetDirty(labCanvas);
                }
            }
            if (probe)
            {
                EditorGUI.BeginChangeCheck();
                CanvasReplayProbe.ProbeMode selectedMode = (CanvasReplayProbe.ProbeMode)EditorGUILayout.EnumPopup("绘制模式", probe.Mode);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(probe, "Change replay mode");
                    probe.Mode = selectedMode;
                    EditorUtility.SetDirty(probe);
                }
                EditorGUILayout.LabelField("绘制命令数", probe.DrawCount.ToString());
                if (!string.IsNullOrEmpty(probe.Diagnostic)) EditorGUILayout.HelpBox(probe.Diagnostic, MessageType.Warning);
            }
            ReplayValidationSuite suite = probe ? probe.GetComponent<ReplayValidationSuite>() : null;
            if (suite)
                for (int i = 0; i < suite.Cases.Length; i++)
                {
                    string label = suite.Cases[i].name switch
                    {
                        "Basic" => "基础绘制",
                        "NestedCanvas" => "嵌套画布",
                        "OverrideSorting" => "覆盖排序",
                        "MaskPop" => "遮罩恢复",
                        "NestedMask" => "嵌套遮罩",
                        "RectMask" => "矩形裁剪",
                        "RectSoftness" => "软边裁剪",
                        "CanvasGroup" => "画布组透明度",
                        "TMPSubmesh" => "TMP 多材质文本",
                        "ProceduralImage" => "程序化图形",
                        "LayoutAndButton" => "布局与按钮交互",
                        _ => $"测试用例 {i + 1}"
                    };
                    if (GUILayout.Button(label)) suite.SelectCase(i);
                }
            string report = SessionState.GetString("BlurUICompositionLab.LastReport", "");
            if (!string.IsNullOrEmpty(report)) EditorGUILayout.SelectableLabel(report, GUILayout.Height(45));
            EditorGUILayout.EndScrollView();
        }

        static void OpenScene(string path)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !File.Exists(path)) return;
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(path);
        }

        static bool EnsureCompositionScene()
        {
            if (FindObjectOfType<CompositionValidationSuite>()) return true;
            if (!File.Exists(CompositionScenePath))
            {
                Debug.LogError("请先创建模糊合成场景。");
                return false;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
            EditorSceneManager.OpenScene(CompositionScenePath);
            return FindObjectOfType<CompositionValidationSuite>();
        }

        static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
        {
            RectTransform rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        static Image Image(string name, Transform parent, Vector2 position, Vector2 size, Color color)
        {
            Image image = Rect(name, parent, position, size).gameObject.AddComponent<Image>();
            image.color = color;
            return image;
        }

        static TMP_Text Text(string name, Transform parent, Vector2 position, Vector2 size, string content, float fontSize)
        {
            TextMeshProUGUI text = Rect(name, parent, position, size).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
            text.text = content;
            text.fontSize = fontSize;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Color.white;
            text.raycastTarget = false;
            return text;
        }

        static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
