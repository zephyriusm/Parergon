# 色彩管理与合成

整理日期：`2026-12-03`。本文定义色彩声明、转换、线性光合成及自动前景色。编解码见[图像编解码](codecs.md)，请求颜色参数见[原生请求约束](render.md)。

## 色彩声明与回退

`RgbColorProfile` 与 `ColorTransform` 基于 `Little CMS`，仅接受有效 `RGB` 图像或设备 `ICC profile`（`sRGB`、`Adobe RGB`、`Display P3`、`ProPhoto RGB` 等统一处理；拒绝 `CMYK`、`Gray`、`Lab`、`DeviceLink`）。

| 来源 | 处理 |
| --- | --- |
| `JPEG APP2 ICC` | 校验后复制为拥有型色彩配置 |
| `PNG iCCP` | 优先校验和使用 |
| 无 `iCCP` 的 `PNG sRGB` | 解析为规范 `sRGB` |
| 完整 `PNG gAMA+cHRM` | 生成等价 `RGB ICC profile` |
| 无色彩声明 | 内部保持缺省，转换或编码边界按规范 `sRGB` 解释 |
| 仅 `gAMA` 或仅 `cHRM` | 返回 `InvalidColorProfile` |

## 颜色转换与线性光合成

`ColorTransform` 支持 `Rgb8`、`Rgba8`、`Rgb16`、`Rgba16`，尊重 `row_stride`，仅转换颜色通道并保留非预乘透明度。编码器嵌入输入图像色彩配置（缺省时嵌入规范 `sRGB`），不隐式转换样本。

```text
源图层样本 + 源 ICC   ─┐
                     ├→ 线性 CIE XYZ → 非预乘 source-over → 目标 ICC 的样本
目标图层样本 + 目标 ICC ┘
```

`ColorManagedCompositor` 在线性 `CIE XYZ` 空间执行非预乘 `source-over` 合成，`fill_srgb_rectangle()` 将模板与文字 `sRGB` 颜色转入主图色彩配置。未覆盖像素、完全透明源像素与填充字节保持不变；自合成返回 `InvalidInput`。

## 合成优化与回退

下列优化均完整保留 ICC、intent、BPC、裁切及自合成校验（见[性能测量](performance.md)）：

| 优化路径 | 启用条件与行为 |
| --- | --- |
| alpha 行分类 | RGB 视为不透明；RGBA 按整数 `0`/最大值分类。透明行不写，不透明行略去目标入向与混合，混合行保留通用路径 |
| 双线程行并行 | 裁切后至少 524,288 像素、两行、硬件并发 ≥ 2、单行 scratch ≤ 4 MiB 且非阻塞获取全局唯一额外名额；调用线程与最多一个内部 `JoiningThread` 各持独立 LCMS context 与 scratch |
| source 精确曲线表 | 裁切后 ≥ 524,288 像素的 16 位格式且实际 pipeline 为三通道 `cvst→matf`；枚举每通道全部 65536 整数码值建 768 KiB 只读表，同次合成共享并在最后引用释放时回收 |

8 位、CLUT、其他 pipeline 或准备失败时无损回退标准 LCMS 路径；缺失 ICC 时直接使用新建默认 sRGB handle（不预先序列化再加载）。

## 自动前景色

`TemplateAutomaticForegroundResolver` 在布局完成后按 `photo` 或各 `placementBackground` 作用域解析 `autoContrast`：在不含容器装饰、文字与图形的合成基底上取 `8×8` 样本（透明样本按白色评分底参与评分，不填充输出），比较黑/白候选对比度的 `10%` 分位值，较强者胜出（平局取黑色）。

显式文字色与显式图形 `tint` 优先：
- 彩色 Logo 在 `tint: "none"` 下恒保留品牌原色（`PreserveColor: true`）；若品牌声明了 `onDark` 变体（如 `Fujifilm`），在深色背景解析前景色亮度偏高时自动切换至 `onDark` 彩色素材并继续保留原色；
- 纯单色 `mono` 素材在 `tint: "none"` 下自动跟随容器级联前景色（含 `autoContrast` 黑/白结果）；
- 显式 `tint: "foreground"` 时，若槽位提供 `mono` 副本则切用 `mono` 按解析前景色重着色；无 `mono` 变体的彩色 Logo 按品牌原色保护策略保持原色（`PreserveColor: true`、`TintColor: null`），若声明了 `onDark` 变体（如 `Fujifilm`）则在深色背景下自动切换至 `onDark` 彩色素材并继续保留原色；
- 显式 `tint: "solid"` 时，若槽位提供 `mono` 副本则优先切用 `mono` 进行重着色，不修改源资源缓存。

## 自动验证与人工审核

`color_management_tests.cpp` 与 `color_compositor_tests.cpp` 覆盖 ICC 校验、四像素格式、线性合成与品牌素材。人工视觉审核工具（拒绝覆盖已有目录）：

```powershell
cmake --preset debug-tests
cmake --build --preset debug-tests --target watermark_core_color_compositor_visual_review

& .\build\cmake\debug-tests\native\watermark_core\Debug\watermark_core_color_compositor_visual_review.exe `
    .\tests\Parergon.TemplateContractTests\Fixtures\raster-logos\olympus_blue_gold.png `
    .\artifacts\color-review-new `
    "srgb=<有效 sRGB 配置文件绝对路径>" `
    "adobe-rgb=<有效 Adobe RGB 配置文件绝对路径>" `
    "prophoto-rgb=<有效 ProPhoto RGB 配置文件绝对路径>"
```
