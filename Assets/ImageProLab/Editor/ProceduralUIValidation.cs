using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Nova.IMGPro.CompositionLab.Editor
{
    public static class ProceduralUIValidation
    {
        [MenuItem("Tools/Blur UI Lab/检查程序化 UI")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请在编辑态执行程序化 UI 检查。");

            Scene scene = EditorSceneManager.NewPreviewScene();
            RenderTexture previous = RenderTexture.active;
            Vector4 screenParams = Shader.GetGlobalVector("_ScreenParams");
            bool asynchronous = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            Material material = null;
            Material reference = null;
            Material exported = null;
            Texture2D texture = new(64, 16);
            Sprite sprite = Sprite.Create(texture, new Rect(0, 0, 64, 16), Vector2.one * 0.5f);
            RenderTexture target = new(128, 128, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            Texture2D readback = new(128, 128, TextureFormat.RGBAFloat, false, true);
            Mesh mesh = new();
            CommandBuffer commands = new() { name = "Procedural UI validation" };
            int checks = 0;
            try
            {
                GameObject root = new("程序化 UI 检查", typeof(RectTransform));
                SceneManager.MoveGameObjectToScene(root, scene);
                root.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                GameObject maskObject = new("遮罩", typeof(RectTransform));
                SceneManager.MoveGameObjectToScene(maskObject, scene);
                maskObject.transform.SetParent(root.transform, false);
                maskObject.AddComponent<Image>();
                maskObject.AddComponent<Mask>();
                GameObject panel = new("面板", typeof(RectTransform));
                SceneManager.MoveGameObjectToScene(panel, scene);
                panel.transform.SetParent(maskObject.transform, false);
                ImagePro image = panel.AddComponent<ImagePro>();
                image.ProceduralEnabled = true;
                image.rectTransform.sizeDelta = new Vector2(200, 200);
                using VertexHelper vertices = new();

                // ===== 亚像素及零尺寸网格 =====
                foreach (float size in new[] { 0f, 0.25f, 0.5f, 1f })
                {
                    image.rectTransform.sizeDelta = new Vector2(size, 20);
                    foreach (bool preserveAspect in new[] { false, true })
                    {
                        ImageProHelper.GenerateSimpleSprite(vertices, preserveAspect, null, image.rectTransform, null, Color.white);
                        CheckVertices(vertices);
                        checks++;
                        foreach (Image.FillMethod method in Enum.GetValues(typeof(Image.FillMethod)))
                        {
                            ImageProHelper.GenerateFilledSprite(vertices, preserveAspect, null, image.rectTransform, null,
                                Color.white, method, 0.625f, 1, true);
                            CheckVertices(vertices);
                            checks++;
                        }
                    }
                }

                // ===== 模糊参数只更新顶点通道，保留索引及共享顶点 =====
                image.rectTransform.sizeDelta = new Vector2(200, 200);
                ImageProHelper.GenerateSimpleSprite(vertices, false, null, image.rectTransform, null, Color.white);
                int vertexCount = vertices.currentVertCount;
                int indexCount = vertices.currentIndexCount;
                image.ImageBlending = 0.65f;
                image.BlurEnabled = true;
                image.ModifyMesh(vertices);
                Require(vertices.currentVertCount == vertexCount && vertices.currentIndexCount == indexCount,
                    "模糊网格处理改变了原网格拓扑。");
                UIVertex blurVertex = default;
                for (int i = 0; i < vertices.currentVertCount; i++)
                {
                    vertices.PopulateUIVertex(ref blurVertex, i);
                    Require(blurVertex.uv3.x == image.ImageBlending, "模糊混合参数未写入顶点通道。");
                }
                image.BlurEnabled = false;
                checks++;

                // ===== 导出的基础材质不能携带父 Mask 的模板配置 =====
                image.rectTransform.sizeDelta = new Vector2(200, 200);
                image.DrawShape = DrawShape.Rectangle;
                Material masked = image.materialForRendering;
                Require(masked.GetInt("_Stencil") != 0 && masked.GetInt("_StencilComp") == (int)CompareFunction.Equal,
                    "测试面板未建立有效模板材质。");
                exported = image.CreateMaterialFromComponentSettings();
                Require(exported != masked && exported.hideFlags == HideFlags.None
                    && exported.GetInt("_Stencil") == 0 && exported.GetInt("_StencilComp") == (int)CompareFunction.Always
                    && exported.GetInt("_DrawShape") == (int)DrawShape.Rectangle
                    && exported.IsKeywordEnabled("RECTANGLE"), "导出材质包含模板状态或丢失程序化参数。");
                Require(image.materialForRendering == masked, "创建基础材质改变了现有模板缓存。");
                checks++;

                Shader shader = Shader.Find(ShaderNames.ImagePro);
                Require(shader && shader.isSupported, "ImagePro Shader 不可用。");
                material = new Material(shader);
                reference = new Material(shader);
                target.Create();

                // ===== 同一裁剪区域内，软边应衰减而中心保持不透明 =====
                image.rectTransform.sizeDelta = new Vector2(128, 128);
                ImageProHelper.GenerateSimpleSprite(vertices, false, null, image.rectTransform, null, Color.white);
                vertices.FillMesh(mesh);
                material.EnableKeyword("UNITY_UI_CLIP_RECT");
                material.SetVector("_ClipRect", new Vector4(-32, -32, 32, 32));
                Draw(commands, target, mesh, material, new Vector2(128, 128));
                float hard = Read(target, readback)[64 * 128 + 34].a;
                material.SetFloat("_UIMaskSoftnessX", 16);
                material.SetFloat("_UIMaskSoftnessY", 16);
                Draw(commands, target, mesh, material, new Vector2(128, 128));
                Color[] soft = Read(target, readback);
                Require(hard > 0.99f && soft[64 * 128 + 34].a > 0.01f && soft[64 * 128 + 34].a < 0.8f
                    && soft[64 * 128 + 64].a > 0.99f && soft[64 * 128 + 20].a < 0.001f, "软裁剪边缘、中心或外部覆盖率错误。");
                material.DisableKeyword("UNITY_UI_CLIP_RECT");
                checks++;

                // ===== 渐变透明的 Mask 不应让后续模板测试通过 =====
                material.EnableKeyword("GRADIENT_CORNER");
                material.EnableKeyword("UNITY_UI_ALPHACLIP");
                material.SetInt("_ColorMask", 0);
                material.SetInt("_Stencil", 1);
                material.SetInt("_StencilOp", (int)StencilOp.Replace);
                reference.SetInt("_Stencil", 1);
                reference.SetInt("_StencilComp", (int)CompareFunction.Equal);
                foreach (float alpha in new[] { 0f, 1f })
                {
                    for (int i = 0; i < 4; i++) material.SetColor("_CornerGradientColor" + i, new Color(1, 1, 1, alpha));
                    Draw(commands, target, mesh, material, new Vector2(128, 128), reference);
                    float actual = Read(target, readback)[64 * 128 + 64].a;
                    Require(Mathf.Abs(actual - alpha) < 0.003f, "渐变透明度未正确控制模板写入。");
                    checks++;
                }

                // ===== 保持比例后的圆角与实际绘制高度一致 =====
                material.DisableKeyword("GRADIENT_CORNER");
                material.DisableKeyword("UNITY_UI_ALPHACLIP");
                material.SetInt("_ColorMask", 15);
                material.SetInt("_StencilOp", (int)StencilOp.Keep);
                reference.SetInt("_StencilComp", (int)CompareFunction.Always);
                material.EnableKeyword("RECTANGLE");
                reference.EnableKeyword("RECTANGLE");
                image.rectTransform.sizeDelta = new Vector2(200, 200);
                ImageProHelper.GenerateSimpleSprite(vertices, true, null, image.rectTransform, sprite, Color.white);
                vertices.FillMesh(mesh);
                UIVertex vertex = default;
                vertices.PopulateUIVertex(ref vertex, 0);
                Require(Mathf.Abs(vertex.uv2.y - 50) < 0.001f, "测试网格未保持图片比例。");
                material.SetVector("_RectangleCornerRadius", Vector4.one * 80);
                reference.SetVector("_RectangleCornerRadius", Vector4.one * ((vertex.uv2.y + 0.5f) * 0.5f));
                Draw(commands, target, mesh, material, new Vector2(200, 50));
                Color[] actualCorners = Read(target, readback);
                Draw(commands, target, mesh, reference, new Vector2(200, 50));
                Color[] expectedCorners = Read(target, readback);
                for (int i = 0; i < actualCorners.Length; i++)
                    Require(Mathf.Abs(actualCorners[i].a - expectedCorners[i].a) < 0.003f, "圆角未按实际绘制尺寸约束。");
                Require(actualCorners[64 * 128 + 64].a > 0.99f && actualCorners[0].a < 0.001f,
                    "圆角测试输出为空或未形成圆角。");
                checks++;
                checks += CheckSlicedTiled(scene, commands, target, readback, mesh, material);
                Debug.Log($"程序化 UI 检查通过：{checks}/{checks}。覆盖亚像素网格、模板材质导出、软裁剪、渐变模板、保持比例圆角以及九宫格和平铺的网格与像素对比。");
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = asynchronous;
                Shader.SetGlobalVector("_ScreenParams", screenParams);
                RenderTexture.active = previous;
                commands.Release();
                target.Release();
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(readback);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(reference);
                Object.DestroyImmediate(exported);
                EditorSceneManager.ClosePreviewScene(scene);
                Object.DestroyImmediate(sprite);
                Object.DestroyImmediate(texture);
            }
        }

        static int CheckSlicedTiled(Scene scene, CommandBuffer commands, RenderTexture target,
            Texture2D readback, Mesh mesh, Material material)
        {
            GameObject panel = new("九宫格和平铺检查", typeof(RectTransform));
            SceneManager.MoveGameObjectToScene(panel, scene);
            ImagePro image = panel.AddComponent<ImagePro>();
            GameObject nativePanel = new("原生对照", typeof(RectTransform));
            SceneManager.MoveGameObjectToScene(nativePanel, scene);
            Image native = nativePanel.AddComponent<Image>();
            Texture2D texture = new(32, 32);
            Sprite plain = Sprite.Create(texture, new Rect(0, 0, 32, 32), Vector2.one * 0.5f, 100);
            Sprite bordered = Sprite.Create(texture, new Rect(0, 0, 32, 32), Vector2.one * 0.5f,
                100, 0, SpriteMeshType.FullRect, Vector4.one * 8);
            MethodInfo populate = typeof(ImagePro).GetMethod("OnPopulateMesh", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(VertexHelper) }, null);
            MethodInfo populateNative = typeof(Image).GetMethod("OnPopulateMesh", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(VertexHelper) }, null);
            using VertexHelper vertices = new();
            using VertexHelper nativeVertices = new();
            Mesh nativeMesh = new();
            int checks = 0;
            try
            {
                image.ProceduralEnabled = true;
                // ===== 原生覆盖范围和贴图 UV 必须保持不变，程序化坐标只取决于整体位置 =====
                foreach (Image.Type type in new[] { Image.Type.Sliced, Image.Type.Tiled })
                foreach (TextureWrapMode wrap in new[] { TextureWrapMode.Clamp, TextureWrapMode.Repeat })
                foreach (Sprite source in new[] { null, plain, bordered })
                foreach (bool fillCenter in new[] { false, true })
                foreach (float multiplier in new[] { 1f, 2f })
                foreach (Vector2 size in new[] { new Vector2(128, 128), new Vector2(73, 51), new Vector2(8, 6), new Vector2(0, 10) })
                {
                    texture.wrapMode = wrap;
                    image.sprite = native.sprite = source;
                    image.type = native.type = type;
                    image.fillCenter = native.fillCenter = fillCenter;
                    image.pixelsPerUnitMultiplier = native.pixelsPerUnitMultiplier = multiplier;
                    image.rectTransform.sizeDelta = native.rectTransform.sizeDelta = size;
                    image.rectTransform.pivot = native.rectTransform.pivot = new Vector2(0.25f, 0.75f);
                    populate.Invoke(image, new object[] { vertices });
                    populateNative.Invoke(native, new object[] { nativeVertices });
                    Require(image.type == type && ((Image)image).type == type, "程序化类型被回退或未同步至原生类型。");
                    Require(vertices.currentVertCount == nativeVertices.currentVertCount, "程序化网格顶点数与原生不一致。");
                    Rect rect = image.GetPixelAdjustedRect();
                    for (int i = 0; i < vertices.currentVertCount; i++)
                    {
                        UIVertex actual = default;
                        UIVertex expected = default;
                        vertices.PopulateUIVertex(ref actual, i);
                        nativeVertices.PopulateUIVertex(ref expected, i);
                        Require(actual.position == expected.position && actual.uv0 == expected.uv0 && actual.color.Equals(expected.color),
                            "程序化适配改变了原生位置、贴图 UV 或颜色。");
                        Vector2 shapeUv = new(size.x == 0 ? 0 : (actual.position.x - rect.x) / size.x,
                            size.y == 0 ? 0 : (actual.position.y - rect.y) / size.y);
                        Require(Vector2.Distance(actual.uv1, shapeUv) < 0.0001f && Vector2.Distance(actual.uv2, size) < 0.0001f,
                            "程序化坐标未覆盖完整控件或包含非有限数值。");
                    }
                    vertices.FillMesh(mesh);
                    nativeVertices.FillMesh(nativeMesh);
                    int[] actualIndices = mesh.triangles;
                    int[] expectedIndices = nativeMesh.triangles;
                    Require(actualIndices.Length == expectedIndices.Length, "网格索引数量发生变化。");
                    for (int i = 0; i < actualIndices.Length; i++)
                        Require(actualIndices[i] == expectedIndices[i], "网格三角形连接发生变化。");
                    checks++;
                }

                // ===== 覆盖 overrideSprite，并检查类型切换不会丢失九宫格和平铺 =====
                image.sprite = plain;
                image.overrideSprite = bordered;
                native.sprite = bordered;
                image.fillCenter = native.fillCenter = true;
                image.rectTransform.sizeDelta = native.rectTransform.sizeDelta = new Vector2(128, 128);
                foreach (Image.Type type in new[] { Image.Type.Sliced, Image.Type.Tiled })
                {
                    image.type = native.type = type;
                    image.ProceduralEnabled = false;
                    image.ProceduralEnabled = true;
                    populate.Invoke(image, new object[] { vertices });
                    populateNative.Invoke(native, new object[] { nativeVertices });
                    Require(image.type == type && vertices.currentVertCount == nativeVertices.currentVertCount,
                        "切换程序化开关或使用 overrideSprite 后网格错误。");
                    checks++;
                }
                image.overrideSprite = null;

                // ===== 纯白贴图隔离几何差异；整幅圆角、渐变和描边应与 Simple 逐像素一致 =====
                image.rectTransform.pivot = Vector2.one * 0.5f;
                image.pixelsPerUnitMultiplier = 1;
                material.mainTexture = Texture2D.whiteTexture;
                material.SetVector("_RectangleCornerRadius", Vector4.one * 24);
                material.EnableKeyword("GRADIENT_CORNER");
                material.SetColor("_CornerGradientColor0", Color.red);
                material.SetColor("_CornerGradientColor1", Color.green);
                material.SetColor("_CornerGradientColor2", Color.blue);
                material.SetColor("_CornerGradientColor3", Color.white);
                foreach (string keyword in new[] { "", "STROKE", "OUTLINED", "OUTLINED_STROKE" })
                {
                    material.DisableKeyword("STROKE");
                    material.DisableKeyword("OUTLINED");
                    material.DisableKeyword("OUTLINED_STROKE");
                    if (keyword.Length > 0) material.EnableKeyword(keyword);
                    material.SetFloat("_StrokeWidth", 10);
                    material.SetFloat("_OutlineWidth", 3);
                    material.SetColor("_OutlineColor", Color.yellow);
                    ImageProHelper.GenerateSimpleSprite(vertices, false, null, image.rectTransform, null, Color.white);
                    vertices.FillMesh(mesh);
                    Draw(commands, target, mesh, material, new Vector2(128, 128));
                    Color[] expected = Read(target, readback);
                    foreach (Image.Type type in new[] { Image.Type.Sliced, Image.Type.Tiled })
                    {
                        image.sprite = bordered;
                        image.type = type;
                        populate.Invoke(image, new object[] { vertices });
                        vertices.FillMesh(mesh);
                        Draw(commands, target, mesh, material, new Vector2(128, 128));
                        Color[] actual = Read(target, readback);
                        for (int i = 0; i < actual.Length; i++)
                        {
                            Color delta = actual[i] - expected[i];
                            Require(Mathf.Abs(delta.r) < 0.005f && Mathf.Abs(delta.g) < 0.005f
                                && Mathf.Abs(delta.b) < 0.005f && Mathf.Abs(delta.a) < 0.005f,
                                $"{type} 的 {keyword} 分块出现形状、渐变或描边接缝。");
                        }
                        checks++;
                    }
                }
                material.DisableKeyword("OUTLINED_STROKE");
                foreach (Image.Type type in new[] { Image.Type.Sliced, Image.Type.Tiled })
                {
                    image.type = type;
                    image.fillCenter = false;
                    populate.Invoke(image, new object[] { vertices });
                    vertices.FillMesh(mesh);
                    Draw(commands, target, mesh, material, new Vector2(128, 128));
                    Color[] hollow = Read(target, readback);
                    Require(hollow[64 * 128 + 64].a < 0.001f && hollow[64 * 128 + 3].a > 0.9f,
                        "关闭 Fill Center 未保留原生的中心留空和边框覆盖。");
                    checks++;
                }
                return checks;
            }
            finally
            {
                Object.DestroyImmediate(panel);
                Object.DestroyImmediate(nativePanel);
                Object.DestroyImmediate(nativeMesh);
                Object.DestroyImmediate(plain);
                Object.DestroyImmediate(bordered);
                Object.DestroyImmediate(texture);
            }
        }

        static void CheckVertices(VertexHelper vertices)
        {
            Require(vertices.currentVertCount > 0, "非空填充未生成网格。");
            UIVertex vertex = default;
            for (int i = 0; i < vertices.currentVertCount; i++)
            {
                vertices.PopulateUIVertex(ref vertex, i);
                Require(float.IsFinite(vertex.position.x) && float.IsFinite(vertex.position.y)
                    && float.IsFinite(vertex.uv0.x) && float.IsFinite(vertex.uv0.y)
                    && float.IsFinite(vertex.uv1.x) && float.IsFinite(vertex.uv1.y), "网格包含非有限数值。");
            }
        }

        static void Draw(CommandBuffer commands, RenderTexture target, Mesh mesh, Material material, Vector2 size, Material overlay = null)
        {
            commands.Clear();
            commands.SetRenderTarget(target);
            commands.SetViewport(new Rect(0, 0, target.width, target.height));
            commands.ClearRenderTarget(true, true, Color.clear);
            commands.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(-size.x / 2, size.x / 2, -size.y / 2, size.y / 2, -1, 1));
            commands.SetGlobalVector("_ScreenParams", new Vector4(target.width, target.height, 1 + 1f / target.width, 1 + 1f / target.height));
            commands.DrawMesh(mesh, Matrix4x4.identity, material);
            if (overlay) commands.DrawMesh(mesh, Matrix4x4.identity, overlay);
            Graphics.ExecuteCommandBuffer(commands);
        }

        static Color[] Read(RenderTexture target, Texture2D readback)
        {
            RenderTexture.active = target;
            readback.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            readback.Apply();
            return readback.GetPixels();
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
