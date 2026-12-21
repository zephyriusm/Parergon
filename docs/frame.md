# 栅格绘制与输出准备

整理日期：`2026-12-21`。本文定义原生栅格绘制、输出准备与视觉审核工具；请求字段见[原生请求约束](render.md)，布局契约见[模型契约](model-contract.md)，色彩算法见[色彩管理](color.md)。

## 绘制流程与职责

```text
DecodedImage + NativeCompositionPlan
  → 画布分配与背景生成
  → 照片放置或重采样、圆角和相关背景效果
  → Text、Logo、Divider、Connector 绘制
  → 新 DecodedImage → 显式输出准备 → JPEG/PNG 编码
```

`RasterFrameRenderer` 使用上游已求值的物理像素几何与内容，不读取模板或解释布局。文字由 `InfoBarTextRenderer` 处理，图形由 `InfoBarLogoRenderer` 处理，装饰矩形/分隔线与直线连接符走基础绘制路线（支持 `PNG`/`JPEG` 与 `SVG` 栅格化）。

## 画布、照片与背景

| 源格式 | 输出绘制格式 | 缺省初始画布 |
| --- | --- | --- |
| `Rgb8`、`Rgb16` | 与源相同 | 目标色彩配置中的不透明白色 |
| `Rgba8`、`Rgba16` | 与源相同 | 透明黑色，保留非预乘透明度 |

显式画布纯色或图像背景覆盖缺省初始化。`imageBounds` 内依据可选 `photo.sourceCrop` 划定子矩形 `[crop_begin, crop_end)`，所有面积积分与双线性采样坐标均夹紧在裁剪窗口内，防止裁剪区外像素渗色。当目标尺寸与裁后物理像素 1:1 匹配时走四路位级无损快路径（8/16-bit RGB/RGBA 无圆角按行 `memcpy`；1:1 有圆角 RGB 扩为 RGBA 后仅在四角 `ceil(radius) + 1` 保守窗口计算遮罩，1:1 有圆角 RGBA 仅对四角窗口将原 `alpha` 乘以圆角 `coverage`，保持 RGB 原值不变）。

生产模板的边框与 `InfoBar` 本身始终透明，统一透出画布整体背景；非根容器装饰与各内容项在各自 `clipBounds` 内绘制。

## 模糊背景

图像背景使用可分离高斯模糊与 `reflect-101` 边缘策略（`blurIntensity` ∈ `[0, 1]`，为 `0` 时跳过）：

```text
sigma = max(0.5, canvasShortEdge × 0.10 × blurIntensity / sqrt(3))
```

当工作图两轴标准差均至少为 `2` 像素时，面积降采样到长边 `512` 像素、模糊后再双线性放大；较低强度使用全尺寸过滤。Cover 与放大复用预计算采样计划（上限 256 KiB，超限回退标量路径）；最终放大跳过必被不透明照片覆盖的内部区域（无圆角跳过完整照片矩形，同尺寸 RGB 圆角四边内缩 `ceil(radius) + 1`）。详见[性能测量](performance.md)。

## 文字、图形与裁切

`FreeType` 提供真实字体度量与灰度覆盖率，`HarfBuzz` 完成 `UTF-8` 塑形，缓存以 `fontPath` 与 `fontFaceIndex` 为键：

- **合成样式**：`syntheticItalic` 向右倾斜约 `12°`；`syntheticBold` 调用 `FT_Outline_EmboldenXY`（强度 `fontSizePx / 48`，最小 `1/64` px，先加粗再倾斜）。不改写 `HarfBuzz` 前进量与行度量。
- **缺字回退**：按托管端解析提供的有序 `fontFallbacks` 逐项尝试，参与混排字体共享基线；队列耗尽或字号无效返回错误。文字按 `clipBounds` 硬裁切。
- **图形绘制**：`PNG`/`JPEG` 复用原生解码，`SVG` 使用 `LunaSVG 3.5.0`；着色与自动对比度见[色彩管理](color.md#自动前景色)。

## 输出准备与交付策略

| 输出路线 | 明确行为 |
| --- | --- |
| `JpegEncoder` | 仅接受 `Rgb8` |
| `prepare_for_jpeg()` | 在相同色彩配置内将透明图合成到白底并转换为 `Rgb8` |
| `PngEncoder` | 保留输入 `RGB`/`RGBA` 与 `8/16` 位像素，默认压缩等级 `6` |
| `default-8bit` | `8` 位直接编码；`16` 位做一次 `ordered_bayer_8x8` 量化，保留 ICC |
| `follow-source` | 保持 `8→8`、`16→16`，不量化 |

## 安全与自动验证

无效画布、越界矩形、空/重复标识或空像素存储返回 `InvalidInput`。整数坐标舍入共用 `rounded_int64_conversion.h`（校验 `finite` 与 `[-2^63, 2^63)` 上下界），并配套宽高与 `row_stride` 溢出守卫。单元测试位于 `raster_frame_renderer_tests.cpp` 与 `info_bar_text_renderer_tests.cpp`。

## 真实输入审核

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

`native-review-request` 要求源图 EXIF Orientation 为空或 `1`（需应用旋转的照片使用 `render` 命令），且输出与请求路径须为新路径；追加 `--benchmark` 可运行 PNG 压缩等级/过滤器基准。
