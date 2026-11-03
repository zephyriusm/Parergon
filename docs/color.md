# 色彩管理与合成

整理日期：`2026-10-21`。本稿统一定义色彩解释、转换、合成及自动前景色。编解码支持见[图像编解码](codecs.md)，请求颜色字段见[原生请求约束](render.md)。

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

## 合成优化与回退

下列优化均保留输入、ICC、intent、BPC、裁切及自合成校验，不依赖分层缓存开关，也不把相同 profile 当成可以跳过线性 XYZ 的条件：

| 路径 | 启用与行为 |
| --- | --- |
| alpha 行分类 | RGB 视为不透明；RGBA 仅按整数 0/最大值分类。透明行不写，不透明行保留 source→XYZ→目标、略去目标入向与混合，混合行保留原算法 |
| 双线程行并行 | 裁切后至少 524,288 像素、两行、硬件并发至少 2、单行 scratch 不超过 4 MiB，且非阻塞取得 renderer 唯一额外线程名额 |
| source 精确曲线表 | 裁切后至少 524,288 像素的 RGB16/RGBA16；实际 formatter 为对应 16 位输入→XYZ float，pipeline 严格为三通道 `cvst→matf`，无独立 gamut-check pipeline |

行分类的化简以前后颜色变换产生有限 XYZ 为前提，不将异常 ICC 产生的 NaN/Inf 污染当作有效颜色基线；原无效 profile 与变换创建错误检查保留。

并行按行平分，调用线程与最多一个临时 `std::jthread` 各持独立 LCMS context/profile/transform 和 scratch。名额繁忙或写入前资源/线程准备失败即回退串行；开始写入后发生错误先等待辅助线程结束再返回，不重跑已混合的行。辅助线程在同步调用返回前结束；这一预算不限制进程已有调用线程总数。

source 表枚举每通道全部 65536 个整数码值，保留 `float(code) / 65535.0F` 后的原曲线求值；查表后仍执行原剩余矩阵和 XYZ formatter 的 double/float 顺序。三个 float 数组共 768 KiB，仅在同次合成、相同已验证 profile/intent/BPC/格式的执行者之间共享只读数组，LCMS pipeline 仍各自独占。最后引用释放即回收，没有跨调用表缓存。

8 位、CLUT、其他 pipeline、初始化或分配失败沿用原 LCMS；源表与并行独立判断，串行也可用表。实现使用 `lcms2.h` 和公开插件头 `lcms2_plugin.h`，升级 LCMS 后须重新做位级回归。destination→XYZ 与输出方向仍走原变换，输出逆曲线表仅是[独立实验](performance.md#icc-独立实验)。

缺失 ICC 时直接使用新建默认 sRGB handle，不能先序列化再加载并假定位级等价，也不能将默认 handle 与声明 sRGB 的字节身份混用。产品测量、计时包含关系、回归与复测入口统一见[性能记录](performance.md)。

## 自动前景色

当前生产自动色由托管 TemplateAutomaticForegroundResolver 在布局完成后解析。typed AutoContrast 按 photo 或各 placementBackground 作用域分组，在不含容器装饰、文字和图形的基底上取 8×8 样本；以黑白对比度的 10% 分位值评分，平局取黑色。InfoBar 表面参与 placementBackground，嵌套容器背景不参与，透明样本按白色评分而不改变输出底色。结果写入最终物理计划，预览和导出共用，见[颜色与图形着色契约](model-contract.md#53-颜色与图形着色)。

显式文字色和显式图形 tint 优先；声明保持原色的厂商 Color 版本不被自动变色。单色素材保留覆盖率，按最终颜色选择对应黑/白版本或着色路径；源图形缓存保存未着色素材，不因自动色选择修改注册资源。

Native 物理协议还保留自动前景字段及旧请求的整组评分行为，供独立绘制/协议测试使用；它不读取模板，不意味着旧模板解释器仍被编译。历史旧单页面的“整张照片所有自动项目一组”不是当前 v8 设计的作用域规则。自动色不增加描边或底衬，也不保证混合背景每个像素的对比度。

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
