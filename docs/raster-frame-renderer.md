# 原生栅格 Frame 与 Text 渲染器 — Phase 8.6.4 / 8.6.6

## 目标与边界

`RasterFrameRenderer` 首次把已解析的模板几何转换为真正的像素输出：

```text
DecodedImage + NativeCompositionPlan
        ↓
RasterFrameRenderer
        ↓
Rendered DecodedImage
        ↓
PngEncoder / prepare_for_jpeg() + JpegEncoder
```

它直接消费结构布局层产生的 `ResolvedLayout` 和 InfoBar plan，不重新
解析模板、不重新计算百分比，也不读取或写入文件。它绘制：源图位置、四个
Structural Side 的 Border、Structural InfoBar 的背景，以及 Phase 8.6.6 已解析
Text Item。Text 的真实宽高先由 HarfBuzz/FreeType 取得，再交给已有 InfoBar Grid
resolver 生成 bounds/clip；`RasterFrameRenderer` 不自行解释 row、column 或
rowSpan。Logo、SVG、metadata preservation、P/Invoke、UI 和通用 2D 图形框架仍不
属于本阶段。

Overlay InfoBar 在当前产品模型中是覆盖在主图上的透明内容层。因此 renderer
继续**不填充 Overlay 背景**，但 Phase 8.6.6 会在其现有的物理 bounds 中绘制 Text；
Logo 仍未实现。这不会遮挡主图以外的区域。

## 画布、Alpha 与色彩空间

画布像素格式和 ICC profile 均跟随输入：

| 输入格式 | 目标格式 | 初始画布 | Alpha 结果 |
| --- | --- | --- | --- |
| `Rgb8` / `Rgb16` | 相同 | 目标 profile 中的不透明白色 | 始终不透明 |
| `Rgba8` / `Rgba16` | 相同 | 透明黑色 | 保留主图 straight alpha |

因此“添加边框”本身不会强制丢失透明 PNG 的 Alpha：RGBA PNG 输出 PNG 时，主图
内部的透明和半透明像素仍是 RGBA；不透明 Border 和 Structural InfoBar 则覆盖为
它们定义的颜色/alpha。对 RGBA 主图的 source-over 复用
`ColorManagedCompositor`，不在 renderer 中重写 gamma、ICC 或 alpha 算法。

新增模板颜色仍沿用 Phase 8.6.2 的明确语义：模板定义的 ARGB 是 **sRGB** 颜色，
在写入目标前由 `ColorManagedCompositor::fill_srgb_rectangle()` 转换到主图的已解析
RGB ICC profile，并在线性光下进行 source-over。这样边框、InfoBar、后续文字和
Logo 在 sRGB、Adobe RGB、Display P3、ProPhoto RGB 或其他有效 RGB profile 中都
拥有同一可预期的视觉颜色；主图本身不会被先转到 sRGB 再转回。

输入没有显式 profile 时，渲染所需的色彩操作明确按 canonical sRGB 解释；返回的
`DecodedImage` 仍保留“未显式声明”的状态，随后 encoder 会嵌入 canonical sRGB。
输入存在的 ICC bytes 则原样复制到输出 `DecodedImage`，并由 encoder 写入输出容器。

对于 RGB 画布的初始不透明白色，renderer 只在“覆盖整个画布的 sRGB 不透明纯色”
这一初始化场景使用专用路径：先执行一次 `sRGB → XYZ → 目标 ICC` 转换，得到目标格式
的白色像素，再批量写满画布。该路径不读取旧 destination，也不进入逐像素
source-over；普通矩形、边框和半透明填充仍使用 `ColorManagedCompositor` 的通用路径。
这样既保留目标 ICC 下的正确白色值，又避免初始化时对整张画布重复执行颜色变换。

## JPEG 是显式的最终准备步骤

`JpegEncoder` 仍只接受 `Rgb8`，不会隐式删除 Alpha 或降低位深。需要 JPEG 输出时
调用：

```cpp
const auto jpeg_pixels = prepare_for_jpeg(rendered_image);
const auto encoded = jpeg_encoder.encode(jpeg_pixels.value(), JpegEncodeOptions {});
```

`prepare_for_jpeg()` 将 RGBA 在同一 resolved ICC profile 内合成到白色背景，并把
16-bit 转换为 RGB8；输出继续携带原 ICC profile。这是透明 PNG 因 JPEG 容器没有
Alpha 而被扁平化的唯一位置，不发生在 `RasterFrameRenderer` 或 `JpegEncoder` 内。

## 安全与行为

- 输出 canvas 尺寸只取 `ResolvedLayout::canvas_size`；主图 bounds 必须完全位于
  canvas 内且宽高严格匹配输入，renderer 不缩放或裁剪主图。
- Border 与 Structural InfoBar bounds 越界、未知 InfoBar、空/重复 ID、非法
  zero-area `None` 语义、空/移动后的像素 buffer 都返回 `InvalidInput`。
- Overlay 可保留布局解析器允许的画布外 bounds；当前阶段不会对其产生像素写入。
- RGB 无 alpha 的主图走逐行 copy 快路径，仍使用每行 `row_stride`；RGBA 走现有
  compositing path。四种 `Rgb8`、`Rgba8`、`Rgb16`、`Rgba16` 均保持格式不变。
- Text 只能使用 Managed 已解析的绝对 `fontPath` 和字体成员／实例索引 `fontFaceIndex`；Native 不扫描字体目录、不调用
  系统字体。相同 `fontPath` 和 `fontFaceIndex` 在一个 renderer 生命周期内共享 FreeType Face 与
  HarfBuzz Font。缺字绘制 `.notdef` 并记录 warning，不触发 fallback。
- Text 的可选 `syntheticItalic` 在字形栅格化前向右倾斜约 12°。测量和绘制共用该处理，
  shaped advance 保持不变；Managed 根据倾斜后的 ink bounds 为伸出的笔画预留横向空间。
  倾斜只作用于当前加载的 glyph，重新加载直立字形即可恢复，不改变缓存的字体 Face。
- 文字溢出按 Grid 的横向 content bounds 与纵向 rowSpan bounds 裁剪；不自动缩放、
  换行、ellipsis 或重排。字体打开、字号、shaping、glyph raster 失败均显式返回错误。
- 输出使用新的 `PixelBuffer`，不保留 EXIF/IPTC/XMP `MetadataBundle`；这是当前
  raster 阶段的有意边界。

## 验证与人工审核

`watermark_core_raster_frame_renderer_tests` 覆盖 padded RGB8/RGB16、RGBA8/RGBA16
alpha、代表性 ProPhoto ICC bytes、None、Border、Structural InfoBar、透明 Overlay、
无效布局、PNG 和 JPEG 的 Decode → Render → Encode → Decode 链路，以及显式 JPEG
准备。

`watermark_core_info_bar_text_renderer_tests` 额外覆盖真实 FreeType/HarfBuzz 的
ASCII、数字、符号、中文 UTF-8 shaping；最终 px 字号与真实 advances/metrics；缺字
`.notdef` warning；rowSpan baseline；横/纵 overflow clip；黑/白文本在 sRGB、
Display-P3、Adobe-RGB、ProPhoto RGB profile 和 RGB/RGBA 8/16-bit 的合成。

`watermark_core_raster_frame_renderer_visual_review` 是非 CTest 的真实照片验收工具。
它只写入新建或空的输出目录，拒绝覆盖已有文件。示例：

```powershell
cmake --preset release -DBUILD_TESTING=ON
cmake --build --preset release --target watermark_core_raster_frame_renderer_visual_review

.\build\cmake\release\native\watermark_core\Release\watermark_core_raster_frame_renderer_visual_review.exe `
    .\artifacts\phase864-review `
    .\tests\TestsPhotos\DSC_0411-3.jpg `
    .\tests\TestsPhotos\_DSC9219.png `
    .\tests\TestsPhotos\_DSC9219-2.png
```

它通过同一个 `LayoutResolver` 生成 2% 上/左/右白边和 14% 底部白色 Structural
InfoBar，再按输入容器输出 JPEG 或 PNG。最终 PNG 导出默认把 16-bit RGB/RGBA
量化为带有序抖动的 8-bit RGB/RGBA，以减小交付文件；渲染和颜色管理仍以原始位深
完成，嵌入 ICC profile 继续保留。应在颜色管理已启用的专业软件中检查：输出可打开、
尺寸、主图位置、三侧边框、底部 InfoBar、嵌入 ICC profile，以及整体视觉效果。
Overlay 本阶段透明，因而不会出现额外的覆盖色块。

Phase 8.6.6 的真实 Exif/Text 验收改用两步无窗口入口：

```powershell
cmake --workflow --preset debug
cmake --preset debug-tests
cmake --build --preset debug-tests --target watermark_core_native_text_rasterization_visual_review

dotnet .\build\debug\Parergon.dll native-review-request `
    --input .\tests\TestsPhotos\DSC_0411-3.jpg `
    --template .\templates\classic_camera\template.json `
    --output .\tests\TestsOutput\phase866\DSC_0411-3.classic-camera.jpg `
    --request .\tests\TestsOutput\phase866\DSC_0411-3.classic-camera.request.json

.\build\cmake\debug-tests\native\watermark_core\Debug\watermark_core_native_text_rasterization_visual_review.exe `
    .\tests\TestsOutput\phase866\DSC_0411-3.classic-camera.request.json `
    --timing .\tests\TestsOutput\phase866\DSC_0411-3.classic-camera.timing.json
```

第一个命令运行 ExifTool、`MetadataTextResolver`、FontRegistry、LogoRegistry 与 v6
request builder；第二个命令解析同一份 JSON，完成 Native Decode → Text/Logo
Rasterization → ColorManagedCompositor → Encode。两者都拒绝覆盖已有的 request/output
路径。第二个命令的 `--timing` 是可选参数，要求新的 JSON 路径；报告会记录请求读取、
解析、解码、渲染、量化、编码、文件写入、CPU 时间与峰值工作集。报告新增的
`render_timings_ms` 会进一步拆分 Canvas 分配/清空、主图放置、边框、文本、Logo 与
Connector；`render_diagnostics` 说明主图是 copy 还是 composite、处理的像素与字节数；
`buffer_diagnostics` 与 `cpu_diagnostics` 用于判断全帧内存和 CPU 饱和度。`infobar_layout`
恒为 0，因为布局在 Managed request builder 中完成，不会被伪归因到 Native raster。
人工检查文字是否清晰、
Right Group 的反向顺序和 Combination 两行 X 基准是否自然、长文本是否按 clip 裁剪、
PNG/SVG Logo、中文与不同 ICC；对于 16-bit PNG 输入，还应确认输出为带抖动的 8-bit
PNG，且渐变无明显色带。

如需取得可复现的优化基线，可在新的 request/output/timing 路径上追加：

```powershell
.\build\cmake\debug-tests\native\watermark_core\Debug\watermark_core_native_text_rasterization_visual_review.exe `
    .\tests\TestsOutput\phase866\DSC_0411-3.classic-camera.request.json `
    --timing .\tests\TestsOutput\phase866\DSC_0411-3.classic-camera.benchmark.json `
    --benchmark
```

Review executable 的 PNG delivery 使用枚举策略，而非独立的位深/dither 布尔开关：
`--png-bit-depth-policy default-8bit|follow-source`。默认 `default-8bit` 对 8-bit
输入原样编码，对 16-bit 输入只执行一次 `ordered_bayer_8x8` 量化；它使用
compression level 1 和 `average` filter。`follow-source` 则保留 8→8、16→16，完全
不量化。timing JSON 会记录实际解析的位深策略、compression level 和 filter，供未来 UI
接入前验证行为。

`--benchmark` 只接受 `default-8bit` PNG delivery，并复用正式导出刚生成的同一
RGB8/RGBA8 prepared buffer（包括 row stride 和 ICC）。它对 level 1/3 与
default/average/none 的六个组合各运行 6 次、丢弃首轮预热，把剩余 5 次的
encoding min/median/max 与 encoded bytes 写入同一份 JSON。benchmark 不重跑
quantization，也不测试 PNG16 压缩策略；它必须与 `--timing` 一起使用。
