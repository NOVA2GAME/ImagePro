using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Nova.IMGPro.CompositionLab.Editor
{
    public static class SharedMaterialValidation
    {
        [MenuItem("Tools/Blur UI Lab/检查共享材质")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请在编辑态执行共享材质检查。");
            int checks = Validate();
            Debug.Log($"共享材质检查通过：{checks}/{checks}。覆盖参数传播、模板缓存、模式切换、Undo 和不同尺寸共享。");
        }

        internal static int Validate()
        {
            Scene scene = EditorSceneManager.NewPreviewScene();
            Material shared = new(Shader.Find(ShaderNames.ImagePro));
            Material exported = null;
            int checks = 0;
            try
            {
                GameObject root = new("共享材质检查", typeof(RectTransform));
                SceneManager.MoveGameObjectToScene(root, scene);
                root.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                ImagePro first = CreateImage(scene, root.transform, "共享 A", shared);
                ImagePro second = CreateImage(scene, root.transform, "共享 B", shared);
                first.rectTransform.sizeDelta = new Vector2(40, 40);
                second.rectTransform.sizeDelta = new Vector2(400, 100);
                ImagePro masking = CreateImage(scene, root.transform, "共享 Mask", shared);
                masking.gameObject.AddComponent<Mask>();
                ImagePro child = CreateImage(scene, masking.transform, "共享 Mask 子物体", shared);
                Material writeMask = masking.materialForRendering;
                Material childMask = child.materialForRendering;

                // ===== 材质参数是唯一来源，组件重绘不能覆盖共享值 =====
                first.DrawShape = DrawShape.Rectangle;
                first.StrokeWidth = 6;
                first.OutlineWidth = 2;
                first.OutlineColor = Color.magenta;
                first.FalloffDistance = 1.5f;
                Require(second.DrawShape == DrawShape.Rectangle && second.StrokeWidth == 6
                    && second.OutlineWidth == 2 && second.OutlineColor == Color.magenta && second.FalloffDistance == 1.5f,
                    "组件未读取共享基础参数。");
                for (int i = 0; i < 3; i++)
                {
                    Require(first.materialForRendering == shared && second.materialForRendering == shared,
                        "普通共享组件创建了独立渲染材质。");
                    second.SetAllDirty();
                }
                Require(shared.GetFloat("_StrokeWidth") == 6 && shared.IsKeywordEnabled("OUTLINED_STROKE"),
                    "组件旧数据覆盖了共享材质。");
                checks++;

                var rectangle = first.Rectangle;
                rectangle.CornerRadius = Vector4.one * 80;
                first.Rectangle = rectangle;
                Require(second.Rectangle.CornerRadius == Vector4.one * 80 && shared.GetVector("_RectangleCornerRadius") == Vector4.one * 80,
                    "圆角被组件尺寸截断或未共享。");
                var circle = first.Circle;
                circle.Radius = 17;
                circle.FitToRect = true;
                first.Circle = circle;
                Require(second.Circle.Radius == 17 && second.Circle.FitToRect, "圆形参数未共享。");
                var hexagon = first.Hexagon;
                hexagon.TipSize = new Vector2(13, 19);
                first.Hexagon = hexagon;
                Require(second.Hexagon.TipSize == new Vector2(13, 19), "六边形参数未共享。");
                checks++;

                GradientEffect gradient = first.GradientEffect;
                gradient.Enabled = true;
                gradient.GradientType = GradientType.Linear;
                gradient.Rotation = 45;
                gradient.Gradient = new Gradient
                {
                    colorKeys = new[] { new GradientColorKey(Color.red, 0), new GradientColorKey(Color.blue, 1) },
                    alphaKeys = new[] { new GradientAlphaKey(0.25f, 0), new GradientAlphaKey(1, 1) }
                };
                first.GradientEffect = gradient;
                Require(second.GradientEffect.Enabled && second.GradientEffect.Rotation == 45
                    && second.GradientEffect.Gradient.colorKeys[0].color == Color.red
                    && shared.IsKeywordEnabled("GRADIENT_LINEAR"), "渐变内容或关键字未共享。");
                gradient = second.GradientEffect;
                gradient.Enabled = false;
                second.GradientEffect = gradient;
                Require(!first.GradientEffect.Enabled && shared.GetInt("_EnableGradient") == 0
                    && !shared.IsKeywordEnabled("GRADIENT_LINEAR"), "关闭渐变未同步。");
                checks++;

                // ===== 模板材质保留裁剪状态，同时更新共享样式 =====
                childMask = child.materialForRendering;
                writeMask = masking.materialForRendering;
                Require(childMask.GetFloat("_StrokeWidth") == 6 && childMask.GetInt("_StencilComp") == (int)CompareFunction.Equal,
                    "模板子物体样式未更新或模板测试被覆盖。");
                Require(writeMask.GetFloat("_StrokeWidth") == 6 && writeMask.GetInt("_StencilOp") == (int)StencilOp.Replace,
                    "Mask 写入材质未同步。");
                Material pop = masking.canvasRenderer.GetPopMaterial(0);
                Require(pop.GetFloat("_StrokeWidth") == 6 && pop.GetInt("_StencilOp") == (int)StencilOp.Zero,
                    "Mask POP 材质未同步。");
                checks++;

                // ===== 编辑器改组件缓存、启停及尺寸变化都不能回写材质 =====
                SerializedObject serialized = new(second);
                serialized.FindProperty("m_StrokeWidth").floatValue = 99;
                serialized.FindProperty("m_Rectangle").FindPropertyRelative("m_CornerRadius").vector4Value = Vector4.one;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                second.enabled = false;
                first.StrokeWidth = 9;
                second.enabled = true;
                second.rectTransform.sizeDelta = new Vector2(10, 10);
                Require(second.materialForRendering == shared && second.StrokeWidth == 9
                    && shared.GetVector("_RectangleCornerRadius") == Vector4.one * 80, "校验或重新启用覆盖了共享参数。");
                checks++;

                // ===== 离开共享模式时复制最新参数，后续修改保持独立 =====
                second.MaterialMode = MaterialMode.Dynamic;
                Require(second.StrokeWidth == 9 && second.Rectangle.CornerRadius == Vector4.one * 80
                    && second.GradientEffect.Gradient.colorKeys[0].color == Color.red, "动态模式未继承最新共享样式。");
                second.StrokeWidth = 25;
                Require(shared.GetFloat("_StrokeWidth") == 9, "动态模式仍修改共享材质。");
                second.MaterialMode = MaterialMode.Shared;
                Require(second.StrokeWidth == 9 && second.materialForRendering == shared, "返回共享模式覆盖了共享材质。");
                second.BlurEnabled = true;
                Require(second.StrokeWidth == 9 && second.material != shared && !second.Rectangle.ShouldModifySharedMat,
                    "模糊模式未正确脱离共享材质。");
                second.BlurEnabled = false;
                second.MaterialMode = MaterialMode.Shared;
                checks++;

                // ===== 直接材质编辑与 Undo 更新所有使用者 =====
                Undo.IncrementCurrentGroup();
                int undoGroup = Undo.GetCurrentGroup();
                Undo.RecordObject(shared, "共享材质检查");
                shared.SetFloat("_StrokeWidth", 12);
                ImagePro.NotifySharedMaterialChanged(shared);
                Undo.FlushUndoRecordObjects();
                Require(first.StrokeWidth == 12 && child.materialForRendering.GetFloat("_StrokeWidth") == 12,
                    "直接材质编辑未传播。");
                Undo.RevertAllDownToGroup(undoGroup);
                ImagePro.RefreshSharedMaterials();
                Require(first.StrokeWidth == 9 && child.materialForRendering.GetFloat("_StrokeWidth") == 9,
                    "Undo 未恢复共享样式。");
                checks++;

                exported = first.CreateMaterialFromComponentSettings();
                Require(exported != shared && exported.GetFloat("_StrokeWidth") == 9
                    && exported.GetVector("_RectangleCornerRadius") == Vector4.one * 80, "共享样式导出丢失材质参数。");
                checks++;

                // ===== 空渐变回退到默认配置，并同步到共享材质 =====
                gradient = first.GradientEffect;
                gradient.Gradient = null;
                first.GradientEffect = gradient;
                Gradient resetGradient = second.GradientEffect.Gradient;
                Require(resetGradient != null && resetGradient.colorKeys.Length > 0
                    && shared.GetInt("_GradientColorLength") == resetGradient.colorKeys.Length
                    && shared.GetInt("_GradientAlphaLength") == resetGradient.alphaKeys.Length,
                    "空渐变未恢复默认配置或未同步到共享材质。");
                checks++;

                // ===== 未提供材质时不能获得共享写入权限 =====
                Circle emptyCircle = new();
                emptyCircle.Init(null, null, first.rectTransform);
                emptyCircle.Radius = 5;
                Rectangle emptyRectangle = new();
                emptyRectangle.Init(null, null, first.rectTransform);
                emptyRectangle.CornerRadius = Vector4.one;
                Hexagon emptyHexagon = new();
                emptyHexagon.Init(null, null, first.rectTransform);
                emptyHexagon.TipSize = Vector2.one;
                GradientEffect emptyGradient = new();
                emptyGradient.Init(null, null, first.rectTransform);
                emptyGradient.Gradient = null;
                Require(!emptyCircle.ShouldModifySharedMat && !emptyRectangle.ShouldModifySharedMat
                    && !emptyHexagon.ShouldModifySharedMat && !emptyGradient.ShouldModifySharedMat,
                    "空材质被识别为可写共享材质。");
                checks++;
                return checks;
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                Object.DestroyImmediate(exported);
                Object.DestroyImmediate(shared);
            }
        }

        static ImagePro CreateImage(Scene scene, Transform parent, string name, Material material)
        {
            GameObject gameObject = new(name, typeof(RectTransform));
            SceneManager.MoveGameObjectToScene(gameObject, scene);
            gameObject.transform.SetParent(parent, false);
            ImagePro image = gameObject.AddComponent<ImagePro>();
            image.ProceduralEnabled = true;
            image.MaterialMode = MaterialMode.Shared;
            image.material = material;
            return image;
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
