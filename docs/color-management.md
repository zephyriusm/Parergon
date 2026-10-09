# 色彩管理与合成 — Phase 8.6.1 / 8.6.2

## 目标

Phase 8.6.1 建立原生图像核心的 RGB ICC 色彩管理基础；Phase 8.6.2 在其上
提供水印边框、文字和 Logo 所需的色彩管理合成。8.6.1 本身不绘制像素或实现
alpha 合成；两个阶段都不改变 .NET 或 Flutter 调用链。

```text
JPEG APP2 ICC ─┐
PNG iCCP ─────┼─> RgbColorProfile ─> ColorTransform ─> prepared pixels
PNG sRGB ─────┤                                      |
PNG gAMA+cHRM ┘                                      v
                                           JPEG APP2 ICC / PNG iCCP
```

## 已实现规则

- 支持 Little CMS 可解析的有效 RGB image/device ICC profile，包括常见的
  sRGB、Adobe RGB、Display P3、ProPhoto RGB，以及其他有效 RGB profile。
  非 RGB（例如 CMYK、Lab）或无效 profile 会返回 `InvalidColorProfile`。
- JPEG 读取验证 APP2 ICC；PNG 优先使用并验证 `iCCP`，其次识别 `sRGB`，
  或把完整的 `gAMA+cHRM` 声明生成等价 RGB ICC profile。
- 没有任何色彩声明的图像在需要渲染或编码时明确回退到 canonical sRGB。
  这是一项可见的默认策略，不把 `PixelFormat` 错当作色彩空间。
- `ColorTransform` 支持 `Rgb8`、`Rgba8`、`Rgb16`、`Rgba16`，尊重每行
  stride，且原样拷贝 straight alpha。它仅变换 RGB 采样值。
- JPEG 和 PNG 编码器在输出容器中写入已验证 profile；无 profile 的输入
  写入 canonical sRGB。编码器不会为了写 profile 而重编码像素。

## 当前边界

- 当前像素模型是 RGB/RGBA，因此只接受与其相符的 RGB ICC profile；CMYK、
  Gray、Lab 和 DeviceLink profile 不会被隐式转换。
- PNG 只有 `gAMA` 或只有 `cHRM` 时不足以准确地定义完整 RGB 色彩空间，
  因此没有 iCCP 的此类文件会明确失败，而不是猜测。
- 不做 ICC profile 的 EXIF/XMP 旁路复制、显示器校准、软打样、HDR 或
  任意色彩空间之间的 UI 呈现。
- 8.6.2 不做布局、缩放、重采样、字体栅格化、文件 I/O 或 UI 接线；这些工作
  保留给后续水印模板/渲染阶段。

## Phase 8.6.2：色彩管理合成器

`ColorManagedCompositor` 是供后续边框、文字和 Logo 图层共用的原生栅格
合成器：

```text
已栅格化 Logo/文字/边框（各自 ICC） ─┐
                                     ├─> 线性 CIE XYZ ─> straight source-over
主图像素（主图 ICC） ───────────────────┘                         │
                                                                  v
                                                   主图原 ICC 编码的输出像素
```

- `composite()` 接受任意已解码的 RGB/RGBA 8/16-bit 图层，并把图层与主图
  分别依其已验证 ICC profile 解释；无 profile 的层明确按 sRGB 解释。
- `fill_srgb_rectangle()` 供后续边框使用。实色边框、文字栅格结果等按 sRGB
  输入，再转换为主图色彩空间，而不是把 sRGB 数值直接写入主图样本。
- 计算使用未预乘 alpha 的 source-over，且在 CIE XYZ 的线性光值中进行；因此
  半透明边缘不会采用错误的 gamma 编码混色。`Rgba8` 和 `Rgba16` alpha 都按
  原始位深处理。
- 输出 `DecodedImage` 继续携带主图原有 ICC bytes；随后 JPEG/PNG encoder 会
  将同一 profile 写入输出容器。未被覆盖的主图像素、完全透明源像素和 padding
  bytes 均不改写。
- 图层越出画布时会安全裁剪；图层完全在画布外是成功的 no-op。自合成必须由调用
  方先建立快照，因此返回 `InvalidInput`，避免顺序读写污染源图层。

这意味着后续“多种水印边框”不需要另写一套色彩逻辑：模板层负责决定画布、位置、
尺寸和字体/Logo 的栅格化，所有已经准备好的层都复用此合成器。

Phase 8.6.4 的 `RasterFrameRenderer` 已将此原则用于实际 Border 和 Structural
InfoBar：模板 ARGB 仍按 sRGB 解释，再转入主图 profile；RGB 主图使用白色不透明
canvas，RGBA PNG 使用透明 canvas 保留 Alpha。有关 JPEG 最终白底扁平化与真实
照片人工验收，见 [raster-frame-renderer.md](raster-frame-renderer.md)。

## 验收

- Debug 与 Release CTest 覆盖有效/无效 RGB ICC、真实 ProPhoto RGB profile、
  `sRGB`、完整 `gAMA+cHRM`、8/16 位及 padded stride、alpha 原样保留，和
  JPEG/PNG 的 ICC 精确回读。
- 8.6.2 自动测试补充了线性光混合、跨 ProPhoto 主图合成、RGBA 8/16-bit、
  transparent no-op、极端裁剪及 `assets/logos/olympus_blue_gold.png` 的真实
  Logo 图层。自动测试能验证 profile 路径和像素规则，不能替代人的视觉判断。
- `watermark_core_color_compositor_visual_review` 是非 CTest 的人工审核工具。它
  仅创建尚不存在的输出文件，不能覆盖已有文件：

  ```powershell
  cmake --preset debug-tests
  cmake --build --preset debug-tests --target watermark_core_color_compositor_visual_review

  .\build\cmake\debug-tests\native\watermark_core\Debug\watermark_core_color_compositor_visual_review.exe `
      .\assets\logos\olympus_blue_gold.png `
      .\artifacts\phase862-review-new `
      "srgb=C:\Windows\System32\spool\drivers\color\sRGB Color Space Profile.icm" `
      "adobe-rgb-1998=C:\Windows\System32\spool\drivers\color\AdobeRGB1998.icc" `
      "prophoto-rgb=C:\Windows\System32\spool\drivers\color\ProPhoto.icm"
  ```

  可增加任意 `安全标签=有效 ICC 文件路径` 参数，例如实际的 Display P3 profile。
  请在颜色管理已启用的专业软件中逐张检查输出所嵌 profile、Logo 的深蓝/金色、
  中性灰和半透明边缘；此人工核验是 8.6.2 的最终视觉验收。
