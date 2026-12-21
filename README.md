<div align="center">

<img src="docs/media/banner.png" alt="Nova ImagePro Banner" width="100%" />

<br />

![Unity](https://img.shields.io/badge/Unity-2022.3%2B-000000?style=flat-square&logo=unity&logoColor=white)
![URP](https://img.shields.io/badge/URP-14.0.11-2563EB?style=flat-square)
![UPM](https://img.shields.io/badge/UPM-v1.0.1-16A34A?style=flat-square)
![Blur Backend](https://img.shields.io/badge/Blur%20UI-Windows%20%7C%20D3D11%20%7C%20Linear-7C3AED?style=flat-square)

**面向 Unity URP 与 UGUI 的 `Image` 扩展插件**
<br />
在一个组件（`ImagePro`）内集成 **程序化矢量 UI（Procedural UI）** 与 **同帧逐层毛玻璃 UI（Blur UI）**，两项能力彼此独立，可分别开关或组合使用。

<p>
  <a href="#核心特性">核心特性</a> ·
  <a href="#环境与依赖要求">环境要求</a> ·
  <a href="#安装方式upm-via-git">UPM 安装</a> ·
  <a href="#功能一程序化-ui-与共享材质">程序化 UI</a> ·
  <a href="#功能二毛玻璃-uiblur-ui配置">毛玻璃配置</a> ·
  <a href="#常用代码-api-速查">代码 API</a> ·
  <a href="#构建与打包配置player-checklist">打包清单</a> ·
  <a href="#支持范围与已知边界">支持边界</a>
</p>

</div>

---

## 效果预览

<table>
  <tr>
    <td align="center" valign="top" width="50%">
      <img src="docs/media/procedural-showcase.png" alt="程序化 2D SDF 形状、描边与渐变效果" width="100%" />
      <br />
      <sub><strong>程序化 UI</strong>：2D SDF 圆角矩形 / 圆形 / 六边形、描边、外轮廓与渐变</sub>
    </td>
    <td align="center" valign="top" width="50%">
      <img src="docs/media/blur-showcase.gif" alt="同帧逐层毛玻璃与实时叠加模糊效果" width="100%" />
      <br />
      <sub><strong>同帧逐层毛玻璃 UI</strong>：实时叠加模糊前置场景与下层毛玻璃面板</sub>
    </td>
  </tr>
</table>

---

## 核心特性

- **程序化 2D SDF 形状**：支持矩形（四独立圆角）、圆形（支持自适应控件短边）与六边形，支持空心描边（`Stroke`）、独立着色外轮廓（`Outline`）与边缘软化（`Falloff`）。
- **多种渐变叠加**：支持线性渐变（含任意角度旋转）、径向渐变与四角渐变，兼容平滑/阶梯插值，且渐变透明度正确参与 UGUI `Mask` 模板写入。
- **完整兼容原生 Image 网格与裁剪**：支持 `Simple`、`Filled`、`Sliced`（九宫格）、`Tiled`（平铺），分块网格自动消除圆角/描边/渐变接缝；兼容 `Mask`、`RectMask2D`（含软裁剪）及 `CanvasGroup`。
- **共享材质与多尺寸复用**：支持动态材质与共享样式材质无缝切换；圆角约束在 Shader 中按实际绘制尺寸计算，不同尺寸的 UI 可复用同一份材质且支持组件侧统一样式编辑与 Undo/Redo。
- **同帧逐层毛玻璃背景模糊**：基于 Dual Kawase Blur，按真实 Canvas 绘制顺序实时采集前置场景与 UI（包含先绘制的模糊面板，不包含自身及子内容），无需为每个面板拆分 Canvas 或新增相机。
- **多相机背景合成与编辑态预览**：通过 URP `CameraCompositionFeature` 支持跨 Base / Overlay 相机链背景传递、Screen Space Camera（正交/透视）与 Screen Space Overlay 混合模式、全屏 MSAA 与静态 Render Scale，以及编辑态 Game View / Scene View 预览。

---

## 环境与依赖要求

| 项目 | 要求 / 验证基准 |
| --- | --- |
| Unity 版本 | `2022.3`（验证基准：`2022.3.53f1c1`） |
| 渲染管线 | URP `14.0.11`（Universal Renderer） |
| UI 系统 | UGUI `1.0.0`；使用 TMP 文本时验证基准为 TextMesh Pro `3.0.7` |
| 平台与色彩空间 | 毛玻璃 UI 合成要求 **Windows / Direct3D11 / Linear**（仅使用程序化 UI 时不依赖毛玻璃合成链路） |

---

## 安装方式（UPM via Git）

本仓库以整个工程为 Git 根目录，插件包位于子目录 `Assets/ImagePro`，可通过 UPM 的 `?path=` 参数直接按包安装，不会将仓库内的验证工程（`ImageProLab`）引入业务项目。提供 **GitHub 主仓库** 与 **Gitee 镜像仓库**，可按网络环境任选其一。

### 方式一：通过 Unity Package Manager 界面安装

1. 打开 `Window > Package Manager`。
2. 点击左上角 `+` → `Add package from git URL...`。
3. 输入以下任意仓库地址（附带插件子目录路径）：

**GitHub：**

```text
https://github.com/NOVA2GAME/ImagePro.git?path=/Assets/ImagePro
```

**Gitee 镜像：**

```text
https://gitee.com/NOVA2GAME/ImagePro.git?path=/Assets/ImagePro
```

如需锁定特定版本标签、分支或提交，在末尾追加 `#<tag-or-branch>`：

**GitHub：**

```text
https://github.com/NOVA2GAME/ImagePro.git?path=/Assets/ImagePro#v1.0.1
```

**Gitee 镜像：**

```text
https://gitee.com/NOVA2GAME/ImagePro.git?path=/Assets/ImagePro#v1.0.1
```

### 方式二：编辑 `Packages/manifest.json`

在目标 Unity 工程的 `Packages/manifest.json` 的 `dependencies` 中添加（GitHub 与 Gitee 镜像二选一）：

**GitHub：**

```json
{
  "dependencies": {
    "cn.nova2.imgpro": "https://github.com/NOVA2GAME/ImagePro.git?path=/Assets/ImagePro#v1.0.1"
  }
}
```

**Gitee 镜像：**

```json
{
  "dependencies": {
    "cn.nova2.imgpro": "https://gitee.com/NOVA2GAME/ImagePro.git?path=/Assets/ImagePro#v1.0.1"
  }
}
```

### 程序集与命名空间

- 业务运行时程序集（`.asmdef`）按需引用 `Nova.ImagePro`，代码命名空间为 `Nova.IMGPro`。
- 编辑器扩展程序集按需引用 `Nova.ImagePro.Editor`，代码命名空间为 `Nova.IMGPro.Editor`。
- 未划分 `.asmdef` 的默认工程（`Assembly-CSharp`）会自动引用上述程序集。

---

## 快速开始：创建与迁移

- **新建组件**：在 Hierarchy 中右键选择 `UI > ImagePro`，或在对象上通过 `Add Component > UI > ImagePro` 添加。
- **一键替换原生 Image**：在已有原生 `Image` 组件右上角菜单（或右键组件标题）点击 `Replace with ImagePro`，将保留原有图片、颜色、尺寸与填充配置，默认不自动开启模糊和程序化开关。
- **Shader 通道检查**：
  - 启用 `Procedural UI` 需要父 Canvas 开启 `TexCoord1`、`TexCoord2`。
  - 启用 `Blur UI` 需要父 Canvas 开启 `TexCoord3`。
  - 组件初始化及配置变更时会自动补齐；如场景已有 Canvas 缺失通道，Inspector 底部会提示并提供一键 `Fix` 按钮。

---

## 功能一：程序化 UI 与共享材质

在 `ImagePro` 的 Inspector 中勾选 **`Procedural UI`** 即可启用程序化渲染。

### 形状、描边与渐变

<details>
<summary><strong>展开查看：程序化形状、描边与渐变参数速查表</strong></summary>

<br />

| 分组 | 参数 | 说明 |
| --- | --- | --- |
| 形状（`Draw Shape`） | `None` / `Circle` / `Rectangle` / `Hexagon` | 选择 2D SDF 裁剪形状；选 `None` 时仅叠加渐变或保持矩形图元 |
| 圆形参数 | `Fit To Rect` / `Radius` | 开启自适应时取绘制区域短边一半作为半径，否则使用指定半径 |
| 矩形参数 | `Corner Radius` | 四角圆角半径（左下、右下、右上、左上），Shader 内按实际尺寸自动约束比例 |
| 六边形参数 | `Tip Size` / `Tip Radius` / `Corner Radius` | 左右尖端尺寸、尖端圆角与矩形四角圆角 |
| 描边与边缘 | `Stroke Width` / `Outline Width` / `Outline Color` / `Falloff` | 支持单独空心描边、单独外轮廓、描边+外轮廓组合，以及抗锯齿软边过渡距离 |
| 渐变（`Gradient`） | `Linear`（含 `Rotation`）/ `Radial` / `Corner` | 支持最多 8 个颜色/透明度关键点（线性/径向）或四角独立颜色插值 |

</details>

### 动态材质与共享材质

组件 Inspector 不单独提供 Dynamic / Shared 模式切换按钮，而是根据 **`Material`** 槽位自动判断：

- **动态材质（`Material = None`）**：组件维护私有动态材质，样式参数仅影响当前组件。
- **共享材质（指定 `IMGPro/ImagePro` 着色器材质）**：多个 `ImagePro` 共享同一份样式参数（形状、圆角、描边、轮廓、软边、渐变）；`Sprite`、`Color` / Alpha、`Image Type`、`Fill Amount` 与 `RectTransform` 仍由各组件独立配置。
- **一键创建**：在动态模式下点击材质槽右侧 **`Create`**，会将当前组件样式导出为 `.mat` 资产并自动切换为共享模式。
- **模式切换语义**：
  - 清空 `Material` 槽位时，会复制当前共享样式到组件自身，之后独立编辑。
  - 赋值已有 `ImagePro` 材质时，直接采用材质现有参数，不会用组件旧缓存覆盖材质。
- **材质只读保护与统一编辑**：项目内 `IMGPro/ImagePro` 材质资产会被锁定以防止误改 Shader，其材质 Inspector 仅以只读方式展示底层参数说明；**所有共享样式的修改均直接在任意使用该材质的 `ImagePro` 组件 Inspector 中完成**，支持多选编辑、Undo/Redo，并自动同步普通图元与 UGUI `Mask` 模板材质。
- **与 Blur UI 共存规则**：勾选 **`Blur UI`** 时会隐藏材质区并自动使用动态材质；取消勾选 **`Blur UI`** 后，Inspector 会根据保留的材质引用自动恢复对应模式。

---

## 功能二：毛玻璃 UI（Blur UI）配置

### 同帧多相机与逐层渲染流程

```mermaid
flowchart LR
    A["场景 Base 相机<br/>ProvideBackground = true"] --> B["前置场景与 UI 颜色<br/>按真实 Canvas 顺序捕获"]
    B --> C["Dual Kawase Blur<br/>输出每面板独立模糊纹理"]
    C --> D["绘制当前毛玻璃面板<br/>随后继续绘制子文字与后续 UI"]
    D --> E["输出到相机目标 / 屏幕 Overlay<br/>最终呈现"]
```

### 接入步骤

1. **配置 Renderer Feature**
   - 为所有参与渲染的 Base 与 Overlay 相机所使用的 `Universal Renderer Data` 添加 **`CameraCompositionFeature`**。
   - 每个参与合成的 Renderer Data **必须且仅启用一个** `CameraCompositionFeature`（同一 Renderer Data 下的相机共享配置；需要不同开关或模糊参数时请使用不同的 Renderer Data）。
2. **设置相机开关**
   - 根据场景架构配置 Feature 上的两个开关（Base 相机执行顺序沿用 URP `Priority`）：

   | `EnableUIBlur` | `ProvideBackground` | Base Stack 行为 |
   | --- | --- | --- |
   | 关闭 | 关闭 | 原生渲染，不消费也不发布背景 |
   | 开启 | 关闭 | 消费可用的前序背景；若无前序背景则从当前相机自身画面开始 |
   | 关闭 | 开启 | 发布当前 Stack 的最终画面供后续 Base 使用，自身 UI 保持原生绘制 |
   | 开启 | 开启 | 消费可用前序背景，同时将本组最终画面发布给后续 Base |

   > [!TIP]
   > **常用多相机配置**：场景主相机开启 `ProvideBackground`（关闭 `EnableUIBlur`），UI 相机开启 `EnableUIBlur`（关闭 `ProvideBackground`）。`ProvideBackground` 仅对 Base 相机生效；Overlay 相机通过 `EnableUIBlur` 控制其 UI 接管。

3. **启用面板模糊与调参**
   - `Screen Space - Camera` 模式的 Canvas 需将 `worldCamera` 绑定到实际 UI 相机；`Screen Space - Overlay` 模式的 Canvas 由对应显示器最后一个全屏屏幕 Stack 的末相机接管（该相机需开启 `EnableUIBlur`）。
   - 在目标 `ImagePro` 上勾选 **`Blur UI`** 即可生效——运行时合成域（`UIBlurComposition`）会在相机启用 `EnableUIBlur` 时自动按需创建与回收，**业务无需手动挂载任何管理器组件**。
   - 在组件和对应 UI 相机的 `CameraCompositionFeature` 上调节效果参数：

   | 参数 | 所在位置 | 说明 |
   | --- | --- | --- |
   | `Iterations` | `CameraCompositionFeature` | 模糊迭代层数（`0`–`8`，默认 `3`）；每层执行一次降采样和一次升采样，`0` 层仍保留最终模糊采样 |
   | `Radius` | `CameraCompositionFeature` | 采样半径（`>= 0`，默认 `3`），随目标分辨率自动缩放 |
   | `Image Blending` | `ImagePro` | `0` 为纯模糊背景，`1` 为纯面板图像颜色（默认 `0.4`） |
   | `Color.a` | `ImagePro` | 控制面板整体透明度；设为 `1` 时依然可以透出模糊背景 |

### 编辑态预览

当场景中存在启用了 `CameraCompositionFeature`（且开启 `EnableUIBlur`）的相机时，打开 **Game View** 即可自动实时预览毛玻璃效果，无需额外配置。Scene View 复用 Game View 已生成的面板模糊纹理，不单独抓取背景。预览使用临时代理，不会向场景序列化运行态纹理，进入/退出 Play、保存场景或脚本重载时会自动管理与恢复资源。

---

## 常用代码 API 速查

> [!NOTE]
> 形状（`Rectangle`、`Circle`、`Hexagon`）与渐变（`GradientEffect`）均为**结构体**，运行时修改请遵循 **读取 → 修改 → 赋回** 的模式，以确保共享材质同步及 UI 刷新。

<details open>
<summary><strong>展开 / 收起：C# 运行时调用示例</strong></summary>

```csharp
using Nova.IMGPro;
using UnityEngine;

public class ImageProExample : MonoBehaviour
{
    [SerializeField] ImagePro panel;

    void Start()
    {
        // 1. 开关程序化 UI 与毛玻璃 UI
        panel.ProceduralEnabled = true;
        panel.BlurEnabled = true;
        panel.ImageBlending = 0.25f;

        // 2. 设置形状与描边
        panel.DrawShape = DrawShape.Rectangle;
        panel.StrokeWidth = 0f;
        panel.OutlineWidth = 2f;
        panel.OutlineColor = new Color(1f, 1f, 1f, 0.6f);
        panel.FalloffDistance = 0.5f;

        // 3. 修改结构体参数（读取 -> 修改 -> 赋回）
        Rectangle rect = panel.Rectangle;
        rect.CornerRadius = new Vector4(16f, 16f, 16f, 16f); // 左下、右下、右上、左上
        panel.Rectangle = rect;

        // 4. 修改渐变效果
        GradientEffect gradient = panel.GradientEffect;
        gradient.Enabled = true;
        gradient.GradientType = GradientType.Linear;
        gradient.Rotation = 45f;
        panel.GradientEffect = gradient;
    }
}
```

</details>

运行时切换材质模式可通过 `panel.MaterialMode = MaterialMode.Shared;`（需先赋予有效的 `IMGPro/ImagePro` 材质，且未开启屏幕 Canvas 下的 `BlurEnabled`）。

---

## 构建与打包配置（Player Checklist）

为避免运行时动态查找着色器丢失变体，请在 **`Project Settings > Graphics > Always Included Shaders`** 中保留以下着色器：

- `IMGPro/ImagePro`
- `Hidden/IMGPro/DualKawaseBlur`
- `Hidden/IMGPro/CompositionUI`
- `Hidden/IMGPro/CameraLayerComposition`

> [!IMPORTANT]
> 若使用全屏跨相机背景发布，渲染路径还会调用 URP 内置的 `Hidden/Universal/CoreBlit`，请确保打包配置未将其裁剪，并在目标 Player 中完成实机画面验收。

---

## 支持范围与已知边界

| 项目 | 支持情况与限制 |
| --- | --- |
| 管线与平台（Blur UI） | 仅支持 **URP Universal Renderer / Windows / Direct3D11 / Linear**；暂不支持 Gamma、XR、动态分辨率及非 D3D11 图形 API |
| Canvas 模式 | Blur UI 支持 `Screen Space - Camera`（正交/透视）、`Screen Space - Overlay` 及混合模式；**不支持 `World Space` Canvas 模糊**（组件会保留配置并按未启用模糊处理） |
| 接管的 UI 着色器 | Blur UI 重绘流程支持 `UI/Default`、`IMGPro/ImagePro` 与 TMP `Distance Field` 系列；多材质 `CanvasRenderer`、多子网格及其他自定义 UI Shader 不在接管范围内 |
| 深度与排序 | Camera UI 需整体位于场景物体前方，不支持场景深度遮挡 UI 或粒子与单个 UI 图元交错排序 |
| 抗锯齿与缩放 | 全屏屏幕输出支持 MSAA（1×–8×）与静态 Render Scale；UI 模糊相机需关闭后处理抗锯齿（仅发布背景的全屏场景相机允许开启原生后处理抗锯齿） |
| 局部 Viewport / 离屏 RT | 局部 Viewport 要求 `Render Scale = 1` 且关闭 MSAA 与后处理抗锯齿；离屏 `targetTexture` 仅支持无 MSAA 的 2D RT，且不接管屏幕 Overlay Canvas |
| 显存与性能特征 | 模糊面板输出目前为全屏尺寸，无局部区域裁剪输出或跨帧模糊缓存，显存占用随分辨率、活动模糊面板数量及采样数增长；所有面板关闭后自动释放共享输入与临时纹理 |

---

## 详细文档

- [程序化 UI 与共享材质实现](Assets/ImagePro/Documentation/ProceduralUI.md)：顶点通道约定、九宫格/平铺网格适配、Shader 圆角约束及共享材质同步机制。
- [毛玻璃 UI 与多相机合成实现](Assets/ImagePro/Documentation/BlurComposition.md)：同帧逐层背景语义、核心模块职责、URP Pass 提交时序、覆盖率公式及支持边界。
