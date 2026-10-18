# 色彩管理与合成

整理日期：`2026-10-10`。本稿统一定义色彩解释、转换、合成及自动前景色。编解码支持见[图像编解码](codecs.md)，请求颜色字段见[原生请求约束](render.md)。

## 色彩声明与回退

`RgbColorProfile` 与 `ColorTransform` 基于 `Little CMS`，仅接受可解析、与当前像素模型匹配的有效 `RGB` 图像或设备 `ICC profile`。常见的 `sRGB`、`Adobe RGB`、`Display P3`、`ProPhoto RGB` 及其他有效 `RGB profile` 使用同一路径。

| 来源 | 处理 |
| --- | --- |
| `JPEG APP2 ICC` | 校验后复制为拥有型色彩配置 |
| `PNG iCCP` | 优先校验和使用 |
| 无 `iCCP` 的 `PNG sRGB` | 解析为规范 `sRGB` |
| 无前述声明的完整 `PNG gAMA+cHRM` | 建立可序列化的等价 `RGB ICC profile` |
| 完全没有声明 | 在渲染与编码需要解释样本时明确回退到规范 `sRGB` |
| 无有效上级声明且只有 `gAMA` 或只有 `cHRM` | 返回 `InvalidColorProfile`，不猜测完整色彩空间 |

无效或非 `RGB` 声明不隐式转换；当前不接受 `CMYK`、`Gray`、`Lab` 或 `DeviceLink` 作为该模型的色彩配置。解码不转换样本，像素格式也不能代替色彩声明。

## 颜色转换与输出色彩配置

`ColorTransform` 支持 `Rgb8`、`Rgba8`、`Rgb16`、`Rgba16`，尊重 `row_stride`，只转换颜色通道，原样保留非预乘透明度。

`JPEG` 与 `PNG` 编码器校验并嵌入输入图像的色彩配置；缺省时嵌入规范 `sRGB`。嵌入色彩配置不会自动转换样本，调用方必须保证样本与声明匹配。

绘制保持主图已有 `ICC` 字节。没有显式声明的图像在内部按规范 `sRGB` 解释，模型仍可保持缺省状态，由编码边界写入默认色彩配置。

不在此层实现显示器校准、软打样、`HDR`、元数据旁路复制或任意色彩空间的界面呈现。

## 线性光与透明度合成

`ColorManagedCompositor` 接收已准备的栅格图层，不承担布局、字体解析、文件读写或重采样。

```text
源图层样本 + 源 ICC   ─┐
                     ├→ 线性 CIE XYZ → 非预乘 source-over → 目标 ICC 的样本
目标图层样本 + 目标 ICC ┘
```

`composite()` 分别解释源与目标的色彩配置，把透明度按原始位深参与 `source-over`。混色在线性光中完成，避免对经过伽马编码的样本直接求平均。

`fill_srgb_rectangle()` 将模板实色、文字色等按 `sRGB` 解释，再转换进主图色彩配置。边框、文字和图形复用同一合成器，主图无需先整体转换到 `sRGB` 再转回。

合成结果继续附着目标色彩配置。未覆盖像素、完全透明源像素和填充字节保持不变；越界图层安全裁切，完全在画布外返回成功且不写像素。自合成返回 `InvalidInput`，调用方需先建立源快照。

`RGB` 画布默认使用目标色彩配置中的不透明白色，`RGBA` 画布默认透明，显式背景规则另行覆盖。输出 `JPEG` 的白底扁平化在 `prepare_for_jpeg()` 中完成，见[输出准备](frame.md#输出准备与交付策略)。

## 自动前景色

模板或运行时显式文字色和单色图形着色优先于自动色；声明 `preserveColor` 的厂商 Color 版本始终保留原色。启用自动色的每张输出图像构成一个颜色组，包含全部可见放置中的自动文字、连接符和单色图形；批量图像各自独立选择。

原生在照片、模糊、边框与阴影绘制完成后、任何信息内容绘制前取样：

1. 对每个可见自动项目的实际裁切范围取 `8 × 8` 个背景样本。
2. 仅把小样本网格从主图色彩配置转到 `sRGB`，保留原始 `8/16` 位精度。
3. 分别计算深、浅候选色的对比度，每个项目以样本对比度的 `10%` 分位值评分。
4. 以最弱项目的分数作为整组分数，较强候选应用于所有自动项目。
5. 平局比较项目总分，再优先深色。默认候选由 `AutoForegroundPalette.Default` 定义为黑色与白色。

隐藏或未放置项目、彩色品牌图形不参与投票。显式文字色、显式图形着色、边框和装饰分隔线保持其配置。

单色图形保留透明覆盖率；有均匀黑白底的单色图形使用相对底色的亮度差提取覆盖率，避免产生整块着色矩形。彩色图形保持原样。厂商清单明确提供黑白版本时，按取样结果选择对应文件；Color 版本通过 `preserveColor` 保持原色，不参与投票或着色。图形缓存按实际版本文件保存未着色栅格及单色分类，背景变化可复用已有版本，不重复解码或分类。

此算法不增加描边或底衬，也不保证混合明暗背景的每个像素都具有高对比度。实现复用于预览、缩略图和导出，不重新解码整图或做全图亮度扫描。

## 自动验证与人工色彩审核

`color_management_tests.cpp` 覆盖有效与无效色彩配置、真实 `ProPhoto RGB`、声明优先级、四种像素格式、填充行、透明度保持和编码后的色彩配置精确回读。

`color_compositor_tests.cpp` 覆盖线性光混色、跨色彩配置合成、极端裁切、透明无操作、自合成拒绝与真实品牌素材。自动测试验证数值规则，最终视觉仍需在启用颜色管理的软件中检查。

人工审核工具仅创建新输出，拒绝覆盖已有文件。示例中的色彩配置路径需替换为本机真实有效文件：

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

可增加其他安全标签与有效色彩配置的组合。检查输出色彩配置、深蓝与金色品牌颜色、中性灰、半透明边缘和整体视觉；画布与照片的真实输入审核见[栅格绘制](frame.md)。
