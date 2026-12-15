# 程序化 UI 与共享材质实现

本文记录 `ImagePro` 程序化 2D SDF 渲染、网格适配及共享材质体系的内部设计；日常使用与代码调用见仓库根目录 [README.md](../../../README.md)。

## 1. 顶点通道与网格适配

`ImagePro` 继承自 UGUI `Image` 并实现 `IMeshModifier`，通过额外的 Canvas 顶点通道向 `IMGPro/ImagePro` 传递数据：

| 通道 | 用途 | 所需功能 |
| --- | --- | --- |
| `TEXCOORD0` | 原生 Sprite / 图集采样 UV | 通用 |
| `TEXCOORD1` | 按完整控件区域归一化的形状与渐变坐标（`0..1`） | `ProceduralEnabled` |
| `TEXCOORD2` | 控件的实际绘制尺寸（宽、高） | `ProceduralEnabled` |
| `TEXCOORD3` | `x` 通道传递 `ImageBlending`（模糊背景与前景混合比） | `BlurEnabled`（非 World Space） |

- **`Simple` / `Filled`**：由 `ImageProHelper` 生成网格并直接填充 `UV1`、`UV2`，保留 `Preserve Aspect` 与各类填充方式；亚像素及零尺寸时防止除零产生非有限值。
- **`Sliced` / `Tiled`**：复用原生 `Image.OnPopulateMesh` 保留九宫格、平铺与 `Fill Center` 拓扑和 `UV0`，再统一将所有顶点的 `UV1` 按 `GetPixelAdjustedRect()` 归一化、`UV2` 设为整体控件尺寸，确保分块网格在圆角、描边与渐变上无接缝。
- **`ModifyMesh`**：开启毛玻璃时仅写入 `UV3`，不改动原有顶点数量与三角形拓扑。

## 2. Shader 形状、渐变与遮罩顺序

`Resources/Shaders/ImagePro.shader` 使用局部多编译变体（`multi_compile_local`）按需组合形状（`CIRCLE` / `RECTANGLE` / `HEXAGON`）、描边（`STROKE` / `OUTLINED` / `OUTLINED_STROKE`）、渐变（`GRADIENT_LINEAR` / `GRADIENT_RADIAL` / `GRADIENT_CORNER`）与模糊（`BLUR`）：

- **尺寸无关的圆角约束**：矩形圆角在片元阶段依据 `UV2` 实际绘制尺寸实时计算，相邻边圆角和超过边长时按统一比例缩放。因此支持保持比例（`Preserve Aspect`）、图集裁边以及**不同尺寸的控件共享同一份材质**而不产生独立实例。
- **Mask 与软裁剪**：片元阶段先计算形状与描边覆盖率、叠加 `RectMask2D` 软裁剪因子，再乘以渐变颜色与透明度，最后执行 `UNITY_UI_ALPHACLIP`（`clip(color.a - 0.001)`），确保渐变透明度正确控制 `Mask` 模板写入。

## 3. 动态材质与共享材质

`ImagePro` 支持 `MaterialMode.Dynamic` 与 `MaterialMode.Shared` 两种材质模式（由 `ProceduralMaterial` 辅助维护关键字与模板材质同步）：

- **单一真源（Single Source of Truth）**：在 `Shared` 模式下，形状、圆角、描边、轮廓、软边与渐变参数完全由共享材质保存。组件启用、尺寸变化、`OnValidate` 或 UI 重建都不会把组件本地缓存反写到材质。
- **独立与共享的边界**：`Sprite`、`Color` / Alpha、`Image Type`、`Fill Amount`、`RectTransform` 等仍为组件独立属性；共享样式仅接受 `IMGPro/ImagePro` 着色器材质，无效时自动回退至私有动态材质。
- **UGUI 模板材质同步**：UGUI `Mask` 会在首次渲染时复制并缓存模板写入、子物体测试及 POP 材质。通过 `ImagePro` 属性或 `NotifySharedMaterialChanged` 修改共享材质时，会同步刷新所有活动使用者的关键字以及 `Mask` 写入/子物体/POP 材质的样式属性，同时保留原有模板比较、操作与颜色掩码参数。
- **导出材质**：通过 `Create` 导出的基础材质不包含父级 `Mask` 的模板状态，也不会污染 UGUI 模板缓存。

## 4. 编辑器交互与材质保护

- **组件侧统一编辑（`ImageProEditor` + `ImageProSharedStyleGUI`）**：组件 Inspector 隐藏显式的 Dynamic/Shared 切换按钮。仅开启 `Procedural UI` 时，`Material = None` 即为动态模式，指定 `IMGPro/ImagePro` 材质即进入共享模式；清空材质时复制当前共享样式回组件独立编辑，赋值已有材质时直接采用材质现有配置。多选与 Undo/Redo 均会自动刷新关联使用者。
- **材质资产只读锁定（`ImageProMaterialPostprocessor` + `ImageProShaderGUI`）**：工程内 `Assets/` 下的 `IMGPro/ImagePro` 材质资产会被标记 `HideFlags.NotEditable` 以防止误改 Shader 或破坏关键字一致性；选中 `.mat` 资产时，材质 Inspector 通过 `ImageProShaderGUI` 以中文分组只读展示所有底层属性说明。
- **与 Blur UI 共存**：开启屏幕 Canvas 下的 `Blur UI` 时，Inspector 隐藏材质区并强制使用动态材质；关闭 `Blur UI` 后按保留的材质引用恢复对应模式（运行时代码仍可通过 `MaterialMode` 显式控制）。
