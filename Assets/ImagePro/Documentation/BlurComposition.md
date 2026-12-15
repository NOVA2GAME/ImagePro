# 毛玻璃 UI 与多相机合成实现

本文记录 `ImagePro` 模糊合成链路的内部设计与渲染机制；接入步骤与常用配置见仓库根目录 [README.md](../../../README.md)。

## 1. 背景语义与相机链

- **同帧逐层背景**：模糊面板采样本次绘制中位于它之前的场景与 UI（包含先绘制的模糊面板），不包含自身及其子文字或后续 UI；顺序严格遵循实际 Canvas 排序，不使用上一帧截图。
- **跨 Base 背景链**：Base 相机执行顺序沿用 URP `Priority`。屏幕输出按 `targetDisplay` 分链，离屏输出按 `targetTexture` 实例分链。同一渲染上下文仅读取该输出目标最近一次成功发布的背景，不沿用上一帧结果；若无前序发布结果则从当前相机自身画面开始。
- **Feature 约束**：所有参与合成的 Base / Overlay 相机对应的 Renderer Data 均须启用且仅配置一个 `CameraCompositionFeature`。未知 Overlay Renderer 首次登记帧保留原生绘制，确认后恢复接管；缺失、禁用或重复 Feature 会输出诊断日志。`FindForCamera` 依赖实际回调登记，首次渲染前可能为空。

## 2. 核心模块职责

以下模块位于 `Runtime/Blur/` 与 `Editor/Blur/`：

| 模块 | 职责 |
| --- | --- |
| `CameraCompositionFeature` | 公开配置（`EnableUIBlur`、`ProvideBackground`、`Iterations`、`Radius`），在回调中登记 Renderer 并入队相机与 UI Pass |
| `CameraCompositionContext` | 维护当前 Base/Stack 关系、Feature 登记表、输出标识与纹理复用 |
| `CameraLayerCompositionRuntime` | 管理当帧背景链、能力校验、临时清屏状态与最终结果发布 |
| `CameraLayerPasses` | 执行覆盖率保存、Alpha 恢复、前序背景合成、最终输出重定向与 CoreBlit 呈现 |
| `CameraLayerState` | 保存单个 Base Stack 的背景纹理、覆盖率、临时纹理与诊断状态 |
| `UIBlurComposition` | 内部自动按需创建的运行时合成域：自动发现模糊面板、管理共享输入与每面板独立输出，并在存在前序相机背景时先组合完整背景 |
| `UIBlurCompositionRenderer` | 收集 UI 批次、保留排序与裁剪状态、抑制原生重复绘制并提交重绘命令 |
| `UIBlurPanelState` | 管理单个面板的输出纹理、模糊命令与临时纹理生命周期 |
| `DualKawaseBlur` | 执行多级降采样、升采样与最终模糊采样 |
| `UIBlurCompositionPreview` | 编辑器态临时预览代理、Game View 重绘调度与生命周期清理 |

## 3. 渲染与提交时序

1. **上下文初始化**：渲染管线上下文开始时使上次背景链失效，按实际相机回调建立本次输出链。
2. **PreCull 采集与校验**：Canvas 更新前恢复待重建图元的原生状态以保证布局和交互正常；Feature 在 `OnCameraPreCull` 登记并校验能力，运行态启用 `EnableUIBlur` 时按需自动创建隐藏的 `UIBlurComposition` 单例，自动收集当前相机的根 Canvas、网格、材质、排序、Mask 与 RectMask2D 数据。仅当启用 UI 模糊且存在前序背景时进入透明图层合成，临时清屏参数在相机结束后还原。
3. **事件 `500`（`AfterRenderingTransparents`）重绘 Camera UI**：按完整 UI 命令流顺序重绘。遇到模糊面板时捕获当前颜色；若存在前序相机背景则先与当前透明图层组合，再复制到共享输入并经 `DualKawaseBlur` 输出到该面板的独立纹理，随后绘制面板并写回相机目标；对应原生图元保持抑制避免双画。
4. **事件 `549` 保存覆盖率**：需要前序背景合成时，在后处理前保存透明图层覆盖率。
5. **事件 `600`（`AfterRenderingPostProcessing`）恢复 Alpha 与合成**：恢复覆盖率后，Stack 中间相机保留原生混合，末相机将本组颜色与前序背景组合；最后一个全屏屏幕 Stack 的末相机随后在同一事件重绘 Screen Space Overlay Canvas。局部视口在事件 `600` 发布并仅更新对应像素区域（无前序背景时跳过局部发布）。
6. **全屏发布与呈现（事件 `1002`）**：全屏发布者临时将 `CameraData.targetTexture` 重定向到背景写入纹理（不修改业务 `Camera.targetTexture`），由 URP FinalPost/FinalBlit 生成含最终后处理与抗锯齿的颜色；事件 `1002` 恢复输出目标并通过 `Hidden/Universal/CoreBlit` 呈现，同时以双缓冲发布该纹理给后续 Base，避免覆写前驱命令正在读取的纹理。

Camera UI 与屏幕 Overlay 各自维护独立批次与提交状态；编辑态通过 Game 相机重绘编号允许同一 `Time.frameCount` 内多次更新。

## 4. 覆盖率公式与后处理

图层 RGB 表示预乘颜色贡献，Alpha 表示覆盖率：

```text
Aout = Asrc + Adst * (1 - Asrc)
Cout = Cpost + Cbackground * (1 - A)
```

- 标准直通颜色材质使用 `Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha`；预乘材质使用 `Blend One OneMinusSrcAlpha`。
- 纯加法发光可贡献 RGB 而不增加覆盖率，Bloom 外溢按加法颜色参与结果；合成会保留并恢复后处理前覆盖率，但不会自动修正业务材质错误的 Alpha 写入。
- UI 相机后处理作用于本组画面，不提供逐面板 Bloom 隔离或独立 Overlay 后处理；空间畸变、景深、运动模糊及改变透明黑的调色需结合业务单独验证。

## 5. 排序、裁剪与纹理生命周期

- **排序与裁剪**：完整保留根/嵌套 Canvas、`overrideSorting`、Graphic depth、`Mask` 写入与 POP、`RectMask2D` 与 `CanvasGroup` 语义；不支持的材质或无法确定排序的批次会输出诊断并回退原生绘制。
- **材质接管范围**：支持 `UI/Default`（重绘时映射至 `Hidden/IMGPro/CompositionUI`）、`IMGPro/ImagePro` 与 TMP Distance Field 系列；不支持多材质 `CanvasRenderer`、多子网格及其他自定义着色器。
- **MSAA 与目标格式**：Camera UI 采用 URP 实际渲染尺寸。MSAA 路径直接绘制到原多采样颜色目标并匹配模板采样数，模糊仅解析当前颜色快照；屏幕 Overlay 与模糊输出为单采样，内部合成颜色使用线性半精度浮点格式。
- **自动回收**：面板禁用、移除或失去有效归属时立即释放其输出纹理；最后一张面板退出时释放共享输入与背景组合纹理；模糊临时纹理在每个面板命令结束时释放并顺序复用；尺寸/格式变更或底层资源丢失时自动重建。
- **编辑态预览**：当场景存在配置并启用了 `CameraCompositionFeature`（`EnableUIBlur = true`）的相机且 Game View 可见时，自动启动临时预览代理。代理仅在 Game View 相机入口分配资源与执行采集；Scene View 沿用 Game View 的投影与裁剪参数采样已生成的模糊纹理，不独立抓取背景，也不向场景写入运行态纹理。

## 6. 支持边界

| 配置项 | 当前条件 |
| --- | --- |
| 管线与平台 | URP Universal Renderer、Windows、Direct3D11、Linear |
| Canvas | Screen Space Camera（正交/透视）、Screen Space Overlay 及混合模式；运行时合成域由插件自动按需创建 |
| 局部 Viewport | 需满足 `Render Scale = 1`，关闭 MSAA 与后处理抗锯齿，不接管屏幕 Overlay Canvas |
| 静态 Render Scale / MSAA | 全屏输出支持静态 Render Scale 与 MSAA；UI 模糊相机需关闭后处理抗锯齿（仅发布背景的全屏场景相机允许原生抗锯齿） |
| 离屏 `targetTexture` | 仅支持无 MSAA 的 2D RT，不接管屏幕 Overlay Canvas |
| 不支持 | XR、动态分辨率、Gamma、非 D3D11、World Space UI 模糊、场景深度遮挡 UI、粒子与单 UI 图元交错排序、渲染回调内修改配置及自定义嵌套渲染请求 |
