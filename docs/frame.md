# 栅格绘制与输出准备

整理日期：`2026-11-03`。本稿定义实际绘制、输出准备和审核方法；最终参数见[原生请求约束](render.md)，布局意图见[模板系统](template.md)，色彩算法见[色彩管理](color.md)。

## 绘制流程与职责

```text
DecodedImage + NativeCompositionPlan
  → 画布分配与背景生成
  → 照片放置或重采样、圆角和相关背景效果
  → Border 与结构 InfoBar 背景
  → 自动前景色取样
  → Text、Logo、Divider、Connector 绘制
  → 新 DecodedImage
  → 显式输出准备 → JPEG/PNG 编码
```

`RasterFrameRenderer` 使用已确定的几何与内容，不读取模板、不重算百分比、不解释内容 `Grid`，自身不读写文件。审核或导出入口负责源图解码与输出写入。

文字由 `InfoBarTextRenderer` 处理，图形由 `InfoBarLogoRenderer` 处理，装饰分隔线和直线连接符走基础绘制路线。当前已支持 `PNG/JPEG` 图形与 `SVG` 栅格化。这里的 InfoBar、Logo、Connector 是仍有效的 Native 物理命令名称，不表示应用仍保留旧模板布局器。生产 v8 的自动前景色在托管计划阶段确定；图中的原生取样步骤只在物理请求显式声明自动选色时执行。

## 画布、照片与背景

| 源格式 | 输出绘制格式 | 缺省初始画布 |
| --- | --- | --- |
| `Rgb8`、`Rgb16` | 与源相同 | 目标色彩配置中的不透明白色 |
| `Rgba8`、`Rgba16` | 与源相同 | 透明黑色，保留非预乘透明度 |

显式画布纯色或图像背景按请求覆盖缺省初始化。画布尺寸取最终 `canvasSize`；结构边框与信息栏背景按最终矩形绘制，不由绘制器重新决定大小。

没有 `composition.photo` 时，兼容路线要求照片矩形与源尺寸一致，按原尺寸放置；包含照片计划时，完整源图以保持比例的高质量采样进入已确定的照片范围，并应用 `cornerRadiusPx`，不改变上游构图。

不透明 `RGB` 原尺寸照片可逐行复制，仍尊重 `row_stride`；带透明度路线复用色彩管理合成。全画布不透明实色初始化可先转换一次目标像素值后批量填充，普通半透明填充继续使用通用合成器。

同尺寸且有圆角的 RGB8/RGB16 先逐行扩为 RGBA 并补满 alpha，只在四角 `ceil(radius) + 1` 的保守窗口计算遮罩，重叠窗口合并。沿用原距离、覆盖率及 `std::round`，保留源样本、位深、ICC 和奇数 padding 支持；RGBA 或缩放场景仍走通用准备，后续线性光合成不跳过。

生产模板的边框与 `InfoBar` 均为透明内容层，不额外填充独立背景，统一透出画布整体背景（纯色或模糊照片）；已解析的文字、分隔线、Logo 与非根容器装饰仍在其裁切范围内绘制。Native 层仍保留结构侧纯色协议字段以兼容独立原生绘制测试。

## 模糊背景

图像背景使用可分离高斯模糊与 `reflect-101` 边缘策略。归一化 `blurIntensity` 取值为 `0..1`，为 `0` 时跳过过滤；其他值使用以下像素标准差：

```text
sigma = max(0.5, canvasShortEdge × 0.10 × blurIntensity / sqrt(3))
```

核归一化，并在三倍标准差处截断。较大画布仅在工作图两个方向的标准差仍至少为 `2` 像素时，面积降采样到长边 `512` 像素、模糊后双线性放大；较低强度使用完整尺寸过滤。

两条路线保持 `8/16` 位通道存储，在信息内容绘制前完成；不额外调整饱和度、曝光或雾化。预览、导出和缩略图共用该实现。

Cover 与缩放复用预计算的采样坐标/权重，每次计划最多 256 KiB，超预算或分配失败回退标量路径，保持原浮点累加与量化顺序。

最终放大仅跳过必被后续不透明照片覆盖的内部：RGB 无圆角可跳过完整照片矩形；RGB 有圆角且不缩放时，四边保守内缩 `ceil(radius) + 1`。RGBA、缩放加圆角或无安全内部时完整放大。完整 Cover、降采样与两遍卷积保持原样，低强度全尺寸卷积不受此优化影响。增量测量与像素验证见[性能记录](performance.md#产品优化的配对结果)。

## 文字、图形与裁切

`FreeType` 提供真实字体度量与灰度字形覆盖率，`HarfBuzz` 完成 `UTF-8` 字形塑形。测量与绘制使用相同 `fontPath`、`fontFaceIndex` 和样式，缓存按路径与成员索引区分字体。

合成斜体以约 `12°` 向右倾斜当前字形轮廓，包括定位标记偏移；合成粗体调用 `FT_Outline_EmboldenXY`，横纵强度为 `fontSizePx / 48`，按 `1/64` 像素取整且至少为 `1/64` 像素，先加粗再倾斜。

这些变换不改写 `HarfBuzz` 前进量、字距或字体行度量。底层测量与绘制共用变换；缓存字体不保留被修改的字形轮廓。这些是 Native 显式样式参数的能力，当前 v8 定义求值仍要求注册的真实字体 face，不以合成样式修复缺失的粗体或斜体。

原生不搜索系统字体。文字项目可声明由托管字体库解析的有序 `fontFallbacks`，缺失字形簇按文字脚本尝试对应候选；打不开或仍缺字的候选继续下一项，队列耗尽返回错误。参与混排的字体共享基线，测量与绘制使用相同字形及真实度量。省略队列的旧请求仍绘制 `.notdef` 并给出非致命警告。无效字号、塑形或栅格化失败返回错误。文字按最终 `clipBounds` 裁切，不自动换行、缩小、添加省略号或重排。

图形使用注册表解析的真实文件与尺寸，`PNG/JPEG` 复用原生解码，`SVG` 使用 `LunaSVG 3.5.0`。显式着色和自动单色处理见[自动前景色](color.md#自动前景色)。

已登记的参数框 SVG 仍可由用户模板引用，其原生描边参数 `kParameterFrameStrokeWidth` 为 `3.0`，有效范围为大于 `0` 且小于 `41`。实际线宽等于该参数乘以最终外框高度再除以 `41`；它是该 SVG 的绘制常量，不属于模板字段。当前内置印象模板使用普通容器的内描边与圆角装饰，不依赖这条 SVG 特殊处理路线。

## 输出准备与交付策略

绘制输出使用新的 `PixelBuffer`，保留源像素格式与已有 `ICC` 字节，不复制 `EXIF/IPTC/XMP` 不透明元数据。

| 输出路线 | 明确行为 |
| --- | --- |
| 原生 `JpegEncoder` | 仅接受 `Rgb8`，不自行扁平化或降位深 |
| `prepare_for_jpeg()` | 在相同已解析色彩配置内把透明图合成到白底，再将 `16` 位转换为 `RGB8` |
| 原生 `PngEncoder` | 保留调用方提供的 `RGB/RGBA` 与 `8/16` 位像素，默认压缩等级 `6` |
| 交付策略 `default-8bit` | `8` 位直接编码；`16` 位只做一次 `ordered_bayer_8x8` 量化，保留色彩配置 |
| 交付策略 `follow-source` | 保持 `8→8`、`16→16`，不量化 |

审核入口的默认 `PNG` 交付使用 `default-8bit`、压缩等级 `1` 与 `average` 过滤器。编码器默认压缩等级和交付入口的策略不同，不能把原生编码支持误写成仅支持 `8` 位。界面与审核使用同一位深策略语义。

## 安全与自动验证

无效画布、结构矩形越界、未知放置、空或重复标识、错误零面积语义、空或移动后的像素存储返回 `InvalidInput`。覆盖层可保留上游允许的画布外范围，按最终裁切安全绘制。

文本、Logo 和栅格几何共用私有 `rounded_int64_conversion.h`：先检查 finite，按各入口的 floor/ceil/round 舍入，再要求结果位于 `[-2^63, 2^63)`，成功才写出。排他上界使用 `constexpr double two_pow_63 = 0x1p63;`，因为 binary64 的 `double(INT64_MAX)` 会舍入到 2^63。后续宽高、加法和 stride 溢出守卫仍须保留；修复与共享是两个独立步骤，历史验证见[重构记录](refactoring.md)。

`raster_frame_renderer_tests.cpp` 覆盖四种格式、填充行、照片放置、透明度、真实色彩配置、结构背景、覆盖层、错误布局及解码到编码回读。`info_bar_text_renderer_tests.cpp` 覆盖真实字形塑形、中文、墨迹度量、缺字、溢出、行跨度裁切与不同色彩配置的文字合成。

## 真实输入审核

以下命令在仓库根目录执行，输出位置必须是新路径。示例使用多配置 `Windows` 构建目录；其他生成器的工具路径按实际目标产物调整。

```powershell
cmake --workflow --preset debug
cmake --preset debug-tests
cmake --build --preset debug-tests --target watermark_core_native_text_rasterization_visual_review

dotnet .\build\debug\Parergon.dll native-review-request `
    --input .\tests\TestsPhotos\_DSC9219.png `
    --template .\templates\classic_camera\template.json `
    --output .\artifacts\frame-review-new\result.png `
    --request .\artifacts\frame-review-new\request.json

& .\build\cmake\debug-tests\native\watermark_core\Debug\watermark_core_native_text_rasterization_visual_review.exe `
    .\artifacts\frame-review-new\request.json `
    --timing .\artifacts\frame-review-new\timing.json `
    --png-bit-depth-policy default-8bit
```

第一步使用真实 `ExifTool` 元数据、资源注册和 v8 定义/容器管线生成版本 `10` 请求；第二步解码、绘制并编码。审核工具不传递 EXIF 方向，第一步会拒绝方向不是空值或 `1` 的源图；这类照片使用正式 `render` 命令导出。示例中的请求和输出文件必须不存在，但它们的父目录须预先创建。检查照片位置、边框、文字清晰度、节点顺序与对齐、长文本裁切、中文、图形及输出色彩配置；对 `16` 位输入检查量化后渐变无明显色带。

仅检查结构边框时，也可构建 `watermark_core_raster_frame_renderer_visual_review` 并提供新的或空的输出目录与照片路径。该工具拒绝覆盖，按源容器生成审核结果。

## 性能报告与编码基准

`--timing` 接受新的报告路径，记录读取、解析、解码、绘制、量化、编码、写入、处理器时间与峰值工作集。`render_timings_ms` 分解画布、照片、边框、文字、图形和连接符；`render_diagnostics`、`buffer_diagnostics`、`cpu_diagnostics` 记录复制或合成路线、像素、字节及工作负载。

报告中的 `infobar_layout` 为 `0`，因为内容布局由托管端完成。报告同时记录实际位深策略、压缩等级与过滤器，不能把托管布局时间归因到原生绘制。

需要压缩基准时，为一次新的 `PNG` 审核运行追加 `--benchmark` 与 `--timing`。基准只接受 `default-8bit`，复用正式输出已准备的同一 `RGB8/RGBA8` 缓冲、行跨度与色彩配置，不重新量化。

压缩等级 `1/3` 与 `default/average/none` 过滤器形成六组，每组运行 `6` 次、丢弃首轮预热，以余下 `5` 次的最小、中位、最大编码时间和字节数写入报告。不覆盖既有输出；重复运行需生成声明新输出路径的新请求。

