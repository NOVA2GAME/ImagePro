# Changelog

All notable changes to this package will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.1] - 2026-12-18

### Changed
- 程序集命名从 `Nova.IMGPro*` 统一调整为 `Nova.ImagePro*`，代码命名空间与 `rootNamespace` 保持 `Nova.IMGPro*` 不变。

### Fixed
- 修复模糊 UI 重放链路未为单 Alpha 通道纹理（`Alpha8`，如旧版 `UnityEngine.UI.Text` 动态字体图集）注入 `_TextureSampleAdd` 导致文字变黑的问题，并补充旧版 `Text` 集成与回放回归测试。

## [1.0.0] - 2026-12-16

### Added
- **程序化矢量 UI（Procedural UI）**：支持矩形（四独立圆角）、圆形（自适应短边）与六边形 2D SDF 形状，支持空心描边（`Stroke`）、独立着色外轮廓（`Outline`）、软边过渡（`Falloff`）以及线性、径向、四角三种渐变。
- **原生 Image 网格与裁剪兼容**：完整适配 `Simple`、`Filled`、`Sliced`（九宫格）、`Tiled`（平铺）分块无缝渲染，兼容 UGUI `Mask` 模板写入（含渐变透明度）与 `RectMask2D` 软裁剪。
- **共享材质体系**：支持动态材质与共享样式材质无缝切换；圆角约束按实际绘制尺寸在 Shader 端计算，支持多尺寸控件复用同一材质；材质资产只读锁定，统一样式编辑收口至组件 Inspector 并自动同步 UGUI 模板材质与 Undo/Redo。
- **同帧逐层毛玻璃 UI（Blur UI）**：基于 Dual Kawase Blur 与 URP `CameraCompositionFeature`，按真实 Canvas 绘制顺序实时采集前置场景与下层毛玻璃面板，运行时合成域自动按需创建与回收（业务无需手动挂载），支持跨 Base / Overlay 相机链背景传递、`Screen Space - Camera` 与 `Screen Space - Overlay` 混合模式、全屏 MSAA、静态 Render Scale 及编辑态自动实时预览。
- **编辑器工作流与 UPM 支持**：提供 `UI > ImagePro` 快捷创建、原生 `Image` 一键替换（`Replace with ImagePro`）、Canvas Shader Channels 缺失检测与一键修复，并支持通过 Unity Package Manager Git URL 安装。
