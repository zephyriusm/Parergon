# 性能测量与优化

整理日期：`2026-10-21`。汇总 `2026-10-19..20` 的预览基线、产品优化及独立实验。本次只整理文档，以下数值和回归结果均为历史实测，没有重新执行性能测量。

实现规则分别维护在[图像与预览生命周期](image.md#预览资源与取消)、[照片与背景绘制](frame.md#画布照片与背景)和[色彩合成优化](color.md#合成优化与回退)。构建及日志开关见[构建指南](building.md)，本文集中保留测量口径、代表结果、限制和复测入口。

旧 Managed 调度器和旧模板布局已退役。下列数值保留原二进制、旧设计与代理尺寸的历史身份，不要求恢复旧实现，也不能与当前 v8 基准直接比较；Native 算法中仍保留的能力另按现有专项测试验证。当前复测入口已迁到 v8 物理计划，见[复测入口](#复测入口)。

## 实现状态

| 方案 | 状态 | 范围与取舍 |
| --- | --- | --- |
| 取消期间代理复用、背景采样计划、可见背景区域放大 | 已接入 | 完整绘制也生效；不改变采样、卷积与量化结果 |
| 按行精确分类 alpha | 已接入 | 透明行不写；不透明行省去目标入向转换和混合；混合行保留通用路径 |
| 同尺寸 RGB 圆角照片准备 | 已接入 | RGB8/RGB16 不缩放时直接扩为 RGBA，只计算保守角部窗口 |
| 有界双线程行并行 | 已接入 | 调用线程加最多一个辅助线程；全 renderer 共用一个额外名额 |
| source→XYZ 精确整数域曲线表 | 已接入 | 仅大图、16 位及支持的实际 pipeline；调用内共享 768 KiB 只读数组 |
| 分层基底缓存 | 默认关闭的试验 | `PARERGON_PREVIEW_LAYERS=1` 启用；不是界面透明叠层 |
| 输出端逆曲线表、source/output 双表组合 | 独立实验 | 输出探针依赖 LCMS 私有量化器，尚未接入产品 |
| 对齐直读、整图批量转换、四 worker | 独立实验 | 尚未作为产品默认路径；收益或资源成本不足以直接推广 |

产品 source 表在 `b33f141` 接入，建立在双线程 `b64a202` 之上。早期实验中的“尚未接入曲线表”仅描述当时状态；目前仍未接入的是输出方向。source 表没有跨调用、跨模板或全局缓存。

## 测量口径

共同条件为 Windows x64、托管与 Native Release、.NET 10.0.10。后期 ICC、并行和曲线表实验记录的主机为 Intel Core i7-13700KF、MSVC 19.44.35228、LCMS 2.19.1，未固定核心亲和性。

主要输入为 `assets/template-previews/_DSC6697.png`，3135×2351，预览代理 1536×1152；模板、默认配置和 Nikon 测试元数据固定。UI 调度实验使用实际 Avalonia UI 线程、1100×800 视口、Fit、缩放 1.0，型号符号化关闭。除专门的缓存对照外，分层缓存关闭。

| 口径 | 包含 | 排除或限制 |
| --- | --- | --- |
| 模板切换总时间 | `SetActiveTemplate` 入口到位图提交，含约 75ms 防抖、等待与界面准备 | 不显示窗口，未测 GPU 上传和屏幕呈现 |
| 准备好代理后的直接绘制 | 组合构建、序列化、Native、Avalonia 位图复制 | 不含代理创建、防抖和 UI 提交 |
| 独立组合探针的 Native wall | 完整 Native 绘制，含本次建表、线程及 worker 资源准备/释放 | 不含 Managed 构建/序列化、位图复制和调用方随后释放 frame |
| 隔离合成、单项 ICC 组件 | 捕获 ROI 合成或单方向转换 | 各自排除项不同，不能替代完整预览耗时 |

“首轮”是每个独立进程首次访问模板，不保证操作系统文件缓存冷启动。大多数产品 A/B 每格仅三个样本，重复切换基线每格仅两个样本，不推断 P95、跨设备表现或所有图片的收益。

## 产品优化的配对结果

以下为各阶段独立 A/B 的直接绘制均值，诊断开启，单位 ms。每一行的“前”都已含此前阶段的优化；不同批次存在环境波动，不能串联为一次总对照，也不能将百分比相加。

| 新增优化 | Bury Frame 前 → 后 | Impression Frame 前 → 后 | 主要变化 |
| --- | ---: | ---: | --- |
| 预计算采样计划 | 594.1 → 544.0 | 669.8 → 614.3 | 约减少 8.4% / 8.3%；高斯卷积基本持平 |
| 只放大可见背景 | 550.5 → 506.4 | 626.8 → 578.2 | 最终放大 57.5→14.0 / 69.3→26.1ms |
| 按行分类 alpha | 506.04 → 433.55 | 580.73 → 507.20 | 省去绝大多数行的目标转换与混合 |
| 同尺寸圆角准备 | 433.94 → 353.34 | 509.83 → 429.81 | `photo_prepare` 约 85→4.4ms |
| 双线程行并行 | 355.73 → 286.77 | 427.85 → 358.74 | `source_place` wall 约 150→82ms |
| source 精确曲线表 | 279.60 → 263.90 | 350.49 → 334.88 | `source_place` wall 79.42→63.48 / 79.46→62.73ms |

源表接入时还独立测量了诊断关闭的产品路径，三次直接绘制均值如下。这里记录的是该轮快照，不是当前提交重新测得的数据：

| 模板 | 已有双线程 / ms | 再接入 source 表 / ms |
| --- | ---: | ---: |
| Minimal | 106.19 | 105.33 |
| Classic Camera | 147.32 | 145.32 |
| Bury Frame | 282.15 | 264.78 |
| Card Frame | 75.46 | 74.59 |
| Impression Frame | 353.18 | 335.85 |
| Overlay Frame | 69.28 | 68.76 |

Bury / Impression 分别减少 17.37 / 17.33ms，约 6.16% / 4.91%；其余模板约在 ±1.4% 内，没有显示稳定的大幅收益。入向阶段的累计 worker 时长约 67.4→31.2ms；准备变换的累计时长增加约 1.1–1.5ms，已计入总时间。输出方向仍约 70–71ms，尚未被源表优化。

上述照片每次为 1116 行全不透明、36 行混合、0 行全透明。该分布解释了 alpha 分类的收益，不能外推到透明素材。源表与并行开关各自判断，串行回退也可使用满足条件的源表。

## 模板切换与缓存

优化前的照片再次切换总时间：Minimal 149.5ms、Classic 175.2ms、Bury 694.0ms、Card 169.2ms、Impression 763.5ms、Overlay 155.2ms。Bury / Impression 原生绘制为 599.0 / 663.8ms，界面准备通常仅 0.2–5.2ms；这促成了优先优化原生绘制和代理生命周期的选择。

另测 2500×2500 方形 RGBA 测试素材，代理长边 1024；普通模板也有较贵的透明合成，不能把它与照片的差异仅归因于尺寸。

冷代理开始、每 120ms 切换 Bury→Impression→Classic 的三组配对实验中，最终 Classic 从请求到提交的均值由 517.9 降至 205.5ms，约减少 60%。收益来自保留已完成代理供最新请求复用；并不表示未取消解码更快。已经进入 Native 的旧请求仍同步完成，随后丢弃；预热代理轨迹确认过期结果没有位图复制，也不会覆盖最后选择。

分层缓存是另一份 `2026-10-19` 历史对照：同一二进制完整/缓存两种路径，每格取第二至第六轮的五次切换均值，含防抖及 UI 提交：

| 模板 | 照片完整 → 缓存 / ms | 方形 RGBA 完整 → 缓存 / ms |
| --- | ---: | ---: |
| Bury Frame | 680.4 → 150.1 | 546.3 → 93.5 |
| Impression Frame | 748.5 → 188.0 | 574.3 → 111.2 |

缓存不会免除首次基底绘制。EXIF 修改可命中基底；字号改变实际几何或修改圆角时先失效，后续才能复用。照片六个基底保留约 74.36 MiB，方形素材约 28.86 MiB；提交后采样的进程私有内存最高值约 277.7 / 352.0 MiB，未测绘制期间瞬时峰值。128 MiB 上限只约束缓存像素。

实际 Avalonia/Skia 离屏验证中，黑底叠加 alpha=128 白层约输出 128，Native 线性光合成约输出 188。普通界面透明叠层尚不能替代现有色彩链路，当前试验仍返回完整预览位图。

## ICC 独立实验

照片准备优化后、双线程接入前，真实 source / destination / output 三项 LCMS 工作合计约 139ms，对齐复制仅约 0.40–0.64ms。源入向与输出各约 68–70ms，目标入向因仅处理混合行而约 2.1ms。主要热点是颜色计算，不能把约 25.1MB 的对齐搬运当成主要耗时。

| 实验 | 代表结果 | 适用限制与结论 |
| --- | --- | --- |
| 对齐直读与分块 | 隔离暖合成仅改善约 1–2ms | full 整图批次冷测更慢；保留对齐/padding 退路 |
| 持久双/四 worker | 隔离暖合成约 142→70 / 35–36ms | 不是产品临时线程的完整绘制结果；不据此采用四线程默认值 |
| source 单组件表 | 68.0360→32.4129ms；建表约 1.0969ms | 转换计时不含建表和对齐复制；每方向三表合计 768 KiB |
| output 单组件表 | 70.3046→52.3753ms；建表约 0.7148ms | 仅已验证的采样逆曲线及原量化器；仍为本地探针 |
| 双线程加 source/output 双表 | Bury Native 276.8999→253.8134ms；Impression 338.2232→314.5213ms | 24 个首帧独立进程；含本次建表，最终 BGRA 一致；不含 Managed 与位图复制 |

组合探针当时每方向、每 worker 各建 768 KiB 表，双向双 worker 的表数组峰值为 3 MiB，结束时均归零；不包含 LCMS 和 scratch。后续产品仅接入 source，两个执行者共享一份 768 KiB 数组，不能将两个实现的内存数字混用。

实验还发现：缺失 ICC 时，新建默认 sRGB handle 与将其序列化再加载并非位级等价。初版探针曾有 982 个字节差异，改为与产品一致的 fresh handle 后扩展验证通过；产品没有该问题。LCMS `test4.icc` 是测试 profile，不能将其写成已覆盖真实 ProPhoto。跨模板 XYZ 缓存仍未实测，1536×1152 的三通道 float 层约 20.25 MiB，不能据此承诺收益。

## 诊断与正确性

| 项目 | 约定 |
| --- | --- |
| Native 诊断 V1 / V2 | 288 / 376 字节，版本分别为 1 / 2；原 LayerStats 为 32 字节；入口校验缓冲大小 |
| 旧 DLL | 缺少 V2 入口时回退 V1，`PhotoComposite=null`；不吞尺寸、版本或缺失 DLL 错误 |
| 父阶段 | `Native.TotalMilliseconds`、`source_place` 是经过的 wall；父阶段包含子项，不重复相加 |
| 合成八个子项 | `TimingSemantics="cumulative-worker-duration"`；累计执行者各自墙钟区间，重叠时可大于父 wall，不是 CPU 时间 |
| 分项精度 | 原产品逐行截断到微秒再累计；16 位转换还包含对齐复制；源表启用后入向时间包含查表及剩余 pipeline |
| 关闭诊断或命中缓存 | 关闭时不读取新增分项时钟，算法优化仍生效；缓存未实际执行的合成子项与行计数为零 |

历史正确性证据覆盖：

- 采样计划及可见区域：四格式、两种 ICC、默认/低模糊的 32 组逐字节对照，另有独立标量参考与预算回退。
- alpha 分类：332 组旧 LCMS 标量参考及 16 组无计时对照；照片准备：216 组通用算法参考，覆盖窄图、奇数 padding、分数半径及回退。
- 并行：16 种达到派发阈值的大图格式组合、并发竞争唯一名额、裁切及源存储保持；写入后不重跑。
- source 表：默认/声明 sRGB、RGB16/RGBA16、四种 intent，共 16 组，每组含全部 65536 个通道码值及边界组合，逐 XYZ float 位比较；另有独立 context 共享与释放生命周期验证、CLUT/8 位/异常表回退。
- source 接入时五组 Native、37 项托管回归通过，12 个进程的 36 对完整 BGRA 与六张生成 PNG 均一致；首轮/快速切换显式入口也通过。

这些是各阶段的历史验证，不是本次统一重跑，也不穷举全部 RGB 三元组、ICC 或平台。分层阶段曾记录旧 Connector 假设失败，后续轮次也有素材/文件权限复核；不得将分组通过数拼成一份全量验收。桌面呈现、跨平台、整图吞吐和瞬时峰值内存仍需独立验证。

## 复测入口

性能用例为 xUnit 显式用例，不设机器速度阈值。以下 Windows 多配置命令从仓库根目录准备相匹配的 Release 测试、原生库和预览资产：

```powershell
cmake --preset debug-tests
cmake --build build/cmake/debug-tests --config Release --target parergon_test_preparation -- /nr:false /m:1

$performanceTests = 'build/cmake/debug-tests/dotnet/bin/Parergon.TemplateContractTests/release/Parergon.TemplateContractTests.dll'
$env:PARERGON_PREVIEW_LAYERS = '0'
$env:PARERGON_PERFORMANCE_COLD_ONLY = '1'
$env:PARERGON_PERFORMANCE_PHOTO = (Resolve-Path assets/template-previews/_DSC6697.png).Path
$env:PARERGON_PERFORMANCE_OUTPUT = Join-Path (Resolve-Path build).Path 'performance/recheck'

dotnet $performanceTests -method '*LayeredPreviewPerformanceTests.Measure_template_switching' -method '*LayeredPreviewPerformanceTests.Measure_rapid_template_switching' -explicit on -parallel none
dotnet $performanceTests -method '*LayeredPreviewPerformanceTests.Measure_full_and_layered_preview_edits' -explicit on -parallel none
```

当前首轮入口测量捕获源图后的 v8 物理计划预览；快速切换测量 v8 预览生产者取消，均不包含已退役 UI scheduler 的防抖与提交。编辑入口使用 v8 计划及全尺寸源代理配对普通/分层、诊断开/关，不依赖上述分层开关。重复切换六轮时将 `PARERGON_PERFORMANCE_COLD_ONLY` 设为 `0`；试验基底缓存时将 `PARERGON_PREVIEW_LAYERS` 设为 `1`。输出 JSON 采用唯一文件名并记录哈希与参数。平台、素材、输出预算和物理代理尺寸会改变结果。当前入口的 JSON 记录 MeasurementBoundary，不将结果并入上面的旧 1536 代理历史表。

同一准备目录下运行相关正式回归：

```powershell
ctest --test-dir build/cmake/debug-tests -C Release --output-on-failure -R '^(watermark_core_source_curve_transform_tests|watermark_core_color_compositor_tests|watermark_core_raster_frame_renderer_tests|watermark_core_layered_frame_renderer_tests|watermark_renderer_preview_frame_api_tests)$'
dotnet $performanceTests -class '*NativePreviewDiagnosticsTests' -class '*NativePreviewBitmapRendererTests' -class '*LayeredPreviewRenderingTests' -class '*GalleryCandidatePreviewTests' -class '*GalleryV8TransactionTests' -class '*PreviewPerformanceDiagnosticsTests' -noColor -parallel none
```

比较版本时固定 Managed、配置、源图和代理，隔离 Native 运行目录，交错运行，记录二进制 SHA-256，测量期间避免同时构建或运行其他性能任务。独立曲线组合探针和 ICC 探针不随新检出提供；不得把它们的历史命令当作正式仓库测试入口。

## 历史数据索引

原始 JSON、TRX、探针及保存二进制位于被忽略的 `build/`，不保证新检出可用。下表保留定位入口；完整参数、逐次样本和构建身份以对应结果为准。

| 阶段 | 本地产物 |
| --- | --- |
| 切换基线、快速切换 | `build/performance/template-switch-{baseline,rapid,rapid-warm}-20261019/` |
| 分层缓存、编辑 | `build/performance/layered-ab-{full,cache}-20261019/`、`layered-render-edits-20261019/` |
| 代理/采样、可见背景 | `build/performance/p0-*`、`roi-*` |
| alpha 分类、照片准备 | `build/performance/alpha-row-*`、`photo-prepare-*`；对应 `build/{alpha,photo-prepare}-probe/` |
| ICC 组件/隔离实验 | `build/icc-conversion-probe/`、`build/performance/icc-*` |
| 双线程 | `build/parallel-composite-probe/summary.json`、`build/performance/parallel-composite-*` |
| 双向曲线组合 | `build/exact-curve-combination-probe/`、`build/performance/exact-curve-combination-*` |
| 产品 source 表 | `build/source-curve-probe/{summary,manifest-diag,manifest-no-diag}.json`、`build/performance/source-curve-*` |

source 产品 A/B 的固定身份为：

```text
共同 Managed  D335A31FBEA7BD7CC244CB7C360406F57FABB320109C096C8E3F40F6221450F6
双线程 Native 4D81A17A97273DCCA480A11567A4A9884A03FB9E77A71B038F4150B99FBEDC35
source Native F72FD69BABA9AF4A0955F4426917C86D329E5B93D3F6EDCDD4C5119AB683D79E
```

完整九份原报告保存在文档整合前提交 `3249ba97181736142437ef1ddcb4e647f221922a` 的 `docs/`：`template-switch-performance.md`、`layered-preview-performance.md`、`preview-p0-performance.md`、`alpha-composite-performance.md`、`photo-prepare-performance.md`、`icc-conversion-performance.md`、`parallel-composite-performance.md`、`exact-curve-combination-performance.md`、`source-curve-performance.md`。例如：

```sh
git show 3249ba9:docs/source-curve-performance.md
```
