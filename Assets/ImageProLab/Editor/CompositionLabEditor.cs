using System.IO;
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
    public static class CompositionLabEditor
    {
        const string Folder = "Assets/ImageProLab/Generated";

        public static void CreateScene()
        {
            if (EditorApplication.isPlaying || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Directory.CreateDirectory(Folder);
            Directory.CreateDirectory("Assets/ImageProLab/Scenes");
            AssetDatabase.Refresh();
            int rendererIndex = EnsureRenderer();
            CreateCompositionScene(rendererIndex);
        }

        public static int EnsureRenderer()
        {
            Directory.CreateDirectory(Folder);
            UniversalRenderPipelineAsset pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            SerializedObject pipelineData = new(pipeline);
            SerializedProperty renderers = pipelineData.FindProperty("m_RendererDataList");
            string rendererPath = Folder + "/CompositionRenderer.asset";
            UniversalRendererData renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
            if (!renderer)
            {
                renderer = Object.Instantiate((UniversalRendererData)renderers.GetArrayElementAtIndex(0).objectReferenceValue);
                renderer.name = "CompositionRenderer";
                renderer.rendererFeatures.Clear();
                AssetDatabase.CreateAsset(renderer, rendererPath);
            }
            renderer.rendererFeatures.RemoveAll(feature => !feature);
            foreach (ScriptableRendererFeature existing in renderer.rendererFeatures)
                if (existing is CameraCompositionFeature composition)
                {
                    composition.SetActive(true);
                    composition.EnableUIBlur = true;
                    composition.ProvideBackground = false;
                }
            if (!renderer.rendererFeatures.Exists(feature => feature is CameraCompositionFeature))
            {
                CameraCompositionFeature feature = ScriptableObject.CreateInstance<CameraCompositionFeature>();
                feature.name = "CameraCompositionFeature";
                AssetDatabase.AddObjectToAsset(feature, renderer);
                renderer.rendererFeatures.Add(feature);
            }
            renderer.SetDirty();
            EditorUtility.SetDirty(renderer);
            int rendererIndex = -1;
            for (int i = 0; i < renderers.arraySize; i++)
                if (renderers.GetArrayElementAtIndex(i).objectReferenceValue == renderer) rendererIndex = i;
            if (rendererIndex < 0)
            {
                rendererIndex = renderers.arraySize++;
                renderers.GetArrayElementAtIndex(rendererIndex).objectReferenceValue = renderer;
                pipelineData.ApplyModifiedPropertiesWithoutUndo();
            }
            return rendererIndex;
        }

        static void CreateCompositionScene(int rendererIndex)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Camera camera = new GameObject("Composition Camera", typeof(Camera)).GetComponent<Camera>();
            camera.tag = "MainCamera";
            camera.transform.position = new Vector3(0, 0, -10);
            camera.orthographic = true;
            camera.orthographicSize = 3.6f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.09f, 0.12f, 0.15f);
            camera.allowHDR = camera.allowMSAA = false;
            camera.GetUniversalAdditionalCameraData().SetRenderer(rendererIndex);
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            // 真实场景几何作为背景，保留清晰的高频纹理与可移动色块用于检查模糊及当前帧。
            Material sceneMaterial = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/CompositionScene.mat");
            if (!sceneMaterial)
            {
                sceneMaterial = new Material(Shader.Find(ShaderNames.UniversalUnlit));
                sceneMaterial.SetColor("_BaseColor", Color.white);
                sceneMaterial.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/Checker.asset"));
                AssetDatabase.CreateAsset(sceneMaterial, Folder + "/CompositionScene.mat");
            }
            GameObject backdrop = GameObject.CreatePrimitive(PrimitiveType.Quad);
            backdrop.name = "Scene checker";
            backdrop.transform.localScale = new Vector3(12.8f, 7.2f, 1);
            backdrop.GetComponent<Renderer>().sharedMaterial = sceneMaterial;

            Canvas canvas = new GameObject("Composition Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)).GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 2;
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2
                | AdditionalCanvasShaderChannels.TexCoord3 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
            CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 0.5f;

            GameObject controller = new("Composition Validation");
            CanvasReplayProbe probe = controller.AddComponent<CanvasReplayProbe>();
            probe.SourceCanvas = canvas;
            CompositionValidationSuite suite = controller.AddComponent<CompositionValidationSuite>();
            suite.Probe = probe;
            suite.SceneMarker = backdrop.transform;

            Image maskImage = MakeImage("Shared mask", canvas.transform, Vector2.zero, new Vector2(1080, 570), Color.white);
            Mask mask = maskImage.gameObject.AddComponent<Mask>();
            mask.showMaskGraphic = false;
            suite.Scope = maskImage.rectTransform;
            suite.Marker = MakeImage("A - moving UI", suite.Scope, new Vector2(-280, 70), new Vector2(400, 280), new Color(0.95f, 0.18f, 0.25f));
            suite.First = MakePanel("B - first blur", suite.Scope, new Vector2(-140, 10), new Vector2(550, 390), new Color(0.2f, 0.7f, 0.95f, 0.9f));
            suite.FirstText = MakeText("B child text", suite.First.transform, new Vector2(0, 75), "B foreground 1234");
            suite.Middle = MakeImage("C - between panels", suite.Scope, new Vector2(0, -100), new Vector2(440, 75), new Color(1, 0.8f, 0.1f));
            suite.Second = MakePanel("D - second blur", suite.Scope, new Vector2(180, -20), new Vector2(540, 350), new Color(0.7f, 0.3f, 0.9f, 0.85f));
            suite.SecondText = MakeText("D child text", suite.Second.transform, new Vector2(0, 65), "D foreground 5678");
            MakeImage("After mask - stencil restored", canvas.transform, new Vector2(0, -320), new Vector2(1180, 32), new Color(0.1f, 0.8f, 0.95f));
            EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), "Assets/ImageProLab/Scenes/CompositionValidation.unity");
            AssetDatabase.SaveAssets();
            Selection.activeGameObject = controller;
        }

        static Image MakeImage(string name, Transform parent, Vector2 position, Vector2 size, Color color)
        {
            Image image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.transform.SetParent(parent, false);
            image.rectTransform.anchoredPosition = position;
            image.rectTransform.sizeDelta = size;
            image.color = color;
            return image;
        }

        static CompositionBlurPanel MakePanel(string name, Transform parent, Vector2 position, Vector2 size, Color tint)
        {
            ImagePro image = new GameObject(name, typeof(RectTransform), typeof(ImagePro)).GetComponent<ImagePro>();
            image.transform.SetParent(parent, false);
            image.rectTransform.anchoredPosition = position;
            image.rectTransform.sizeDelta = size;
            image.ProceduralEnabled = false;
            image.BlurEnabled = true;
            image.ImageBlending = 0.15f;
            image.color = tint;
            return image.gameObject.AddComponent<CompositionBlurPanel>();
        }

        static TMP_Text MakeText(string name, Transform parent, Vector2 position, string content)
        {
            TextMeshProUGUI text = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            text.transform.SetParent(parent, false);
            text.rectTransform.anchoredPosition = position;
            text.rectTransform.sizeDelta = new Vector2(460, 90);
            text.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
            text.text = content;
            text.fontSize = 32;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
            return text;
        }
    }
}
