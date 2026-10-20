# 照片合成的 ICC 转换测量

测量日期：2026-10-20，Windows x64、Native / Managed Release。产品基线为 `a967cce`，已包含[同尺寸圆角照片准备优化](photo-prepare-performance.md)。本轮测量并试验剩余三项颜色转换，**没有把新的 ICC 优化加入产品**。相对基线，产品的 ICC、线性 CIE XYZ 混合和像素结果保持不变。

结果支持下一步优先试验有界的双 worker 行并行。对齐复制和批量调用的收益较小；16 位输入首段 TRC、输出端有限量化域 TRC 的精确表也有明确收益，但适用条件和浮点语义需要单独守卫。本文区分真实照片放置计时、隔离合成实验和单独颜色转换组件实验，三类耗时不能直接混用或相加。

## 输入与测量范围

测量主机为 Intel Core i7-13700KF，16 核、24 逻辑处理器；工具链为 MSVC 19.44.35228、Windows x64 Release，使用仓库内 LCMS 2.19.1（编码版本号 2190）。未固定 CPU 核心亲和性，结果不代表其他硬件或 P95 延迟。

母版为 `assets/template-previews/_DSC6697.png`，3135×2351。预览代理为 1536×1152；Bury Frame / Impression Frame 的实际照片层为 RGBA16，目标画布照片区域为 RGB16。源和目标均带 3144 字节的 `sRGB IEC61966-2.1` ICC，版本 2.1，属于 matrix-shaper profile。分层缓存关闭，使用 Relative Colorimetric 和 Black Point Compensation，沿用产品已有 LCMS flags。

每次照片合成有 1116 行全不透明、36 行混合、0 行全透明。全不透明行保留 source→XYZ→destination，省去 destination→XYZ 和混合；混合行继续按原算法处理。两模板的背景不同，但照片层和行分类相同。

| 测量 | 执行方式 | 包含 | 不包含 |
| --- | --- | --- | --- |
| 真实绘制细分 | 每模板、每种细分开关各 3 个独立进程，每进程只记录首次绘制 | 产品照片合成包装器内的 LCMS、16 位对齐复制；同时保留原粗计时 | 代理创建；测量后的图像捕获 |
| 隔离合成实验 | 每模板、每 variant 各 3 个独立进程；每进程冷绘制 1 次、另预热 1 次、暖绘制 3 次 | 捕获照片与背景 ROI 的完整合成；冷测包含初始化，暖测复用资源 | 照片准备、文件解码、输入克隆、产品参考绘制、像素比较、对象销毁 |
| source 组件实验 | 3 个独立进程，各方法预热 1 次，再轮换顺序测 7 轮 | 单独 source→XYZ 的转换工作 | profile / transform 创建、输入对齐复制、查表构建；查表构建单独报告 |
| 输出组件实验 | 3 个独立进程，各方法预热 1 次，再轮换顺序测 7 轮 | 单独 XYZ→RGB16，使用重建的实际混合 XYZ | 输入重建、profile / transform 创建、逐行调用与复制；查表构建单独报告 |

真实细分的探针复制生产 compositor，仅在 source 尺寸等于照片代理时启用线程局部计时，以排除文字、logo 和填色。LCMS 与 16 位输入 / 输出暂存复制分别用纳秒累计，8 位路径没有该对齐复制。每个测量进程在首帧之后另绘制一次，才复制实际照片层和绘制前的背景 ROI，用于隔离实验；捕获不计入首帧耗时。

## 真实三项转换的分解

三独立进程首次绘制的算术均值，单位 ms：

| 模板 | 阶段 | LCMS | 对齐复制 |
| --- | --- | ---: | ---: |
| Bury Frame | source→XYZ | 67.7830 | 0.0928 |
| Bury Frame | destination→XYZ | 2.0766 | 0.0051 |
| Bury Frame | XYZ→destination | 69.8124 | 0.3022 |
| Bury Frame | 合计 | 139.6719 | 0.4002 |
| Impression Frame | source→XYZ | 67.5872 | 0.1312 |
| Impression Frame | destination→XYZ | 2.0984 | 0.0051 |
| Impression Frame | XYZ→destination | 69.5517 | 0.4990 |
| Impression Frame | 合计 | 139.2373 | 0.6353 |

每个进程、两模板的工作量都相同：

| 阶段 | LCMS 调用数 | 转换像素数 | 对齐复制字节数 |
| --- | ---: | ---: | ---: |
| source→XYZ | 1152 | 1,769,472 | 14,155,776 |
| destination→XYZ | 36 | 55,296 | 331,776 |
| XYZ→destination | 1152 | 1,769,472 | 10,616,832 |

LCMS 占三项包装器内「LCMS＋对齐复制」的 **99.71% / 99.55%**；这不表示占整个 `source_place` 超过 99%。相对完整照片合成占比为 97.25% / 97.11%，相对含照片准备的 `source_place` 占比为 94.53% / 94.32%。因此，消除约 25.1MB 的对齐复制不能解释为消除大块剩余耗时，当前主要工作仍在 LCMS。

| 模板 | 细分开启 source_place | 细分关闭 source_place | 开关均值差 | 开启范围 | 关闭范围 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Bury Frame | 147.7547 | 147.3393 | +0.4153（+0.28%） | 146.261–149.152 | 145.194–148.629 |
| Impression Frame | 147.6267 | 147.3733 | +0.2533（+0.17%） | 146.836–148.243 | 145.984–148.134 |

开关差异小于进程间波动，不能把这些均值差解释成精确的探针开销。原产品计时在每行先截断到微秒再累加，会丢失子微秒部分；本轮先按纳秒累计，更适合评价短复制与 LCMS 的比例。父阶段 `source_place`、合成阶段及其子项不能重复相加。

## 隔离合成：对齐直读、分块与并行

从真实绘制捕获同尺寸的照片与目标背景，使用产品 `ColorManagedCompositor::composite` 生成参考输出。隔离实验保持原变换方向、intent、BPC 和混合算式，输出逐字节比较。这里的 `baseline` 是语义等价重实现：预先扫描所有行的 alpha，并使用实验自己的 scratch 生命周期；它是各 variant 的实验对照，**不是产品完整 `source_place` 的实测时间**。

| variant | 操作 |
| --- | --- |
| baseline | 逐行转换，保留 16 位对齐暂存复制 |
| direct | 仅在 16 位地址对齐、跨行存储连续时直接传入 LCMS；不满足时回退复制 |
| chunk8 / chunk32 | 在 direct 基础上合并最多 8 / 32 行；只打包混合行做 destination→XYZ，透明行仍跳过 |
| full | 尽可能把整图合成一个批次，分配相应整图 scratch |
| parallel2 / parallel4 | direct 逐行路径，由 2 / 4 个持久 worker 处理互不重叠的行区间 |

每个 worker 独立持有 LCMS context、profile、transform 和 scratch，不共享 transform，不交叉写像素。冷绘制包含线程启动、context、profile、4 个 transform 和 scratch 初始化；第 4 个是产品同样会创建的 sRGB 装饰变换，照片绘制不调用它。暖绘制复用以上资源。冷均值来自 3 帧，暖均值及范围来自 9 帧，单位 ms：

| Bury Frame | 冷均值 | 冷范围 | 暖均值 | 暖范围 |
| --- | ---: | ---: | ---: | ---: |
| baseline | 144.07 | 143.49–145.03 | 142.26 | 141.39–143.20 |
| direct | 141.94 | 141.28–142.43 | 140.45 | 138.69–141.17 |
| chunk8 | 143.44 | 141.46–146.79 | 140.89 | 139.97–142.01 |
| chunk32 | 143.08 | 143.01–143.17 | 140.51 | 139.06–141.07 |
| full | 161.72 | 159.78–163.96 | 144.04 | 141.84–147.37 |
| parallel2 | 74.10 | 73.65–74.63 | 70.18 | 69.61–71.42 |
| parallel4 | 39.89 | 39.70–40.05 | 35.42 | 35.18–35.88 |

| Impression Frame | 冷均值 | 冷范围 | 暖均值 | 暖范围 |
| --- | ---: | ---: | ---: | ---: |
| baseline | 144.08 | 143.64–144.89 | 141.94 | 141.09–143.49 |
| direct | 143.06 | 142.85–143.32 | 140.93 | 139.84–142.55 |
| chunk8 | 143.81 | 143.04–144.31 | 140.64 | 139.11–142.19 |
| chunk32 | 144.05 | 143.53–144.60 | 141.32 | 140.56–141.99 |
| full | 165.62 | 161.69–168.52 | 143.25 | 142.03–144.53 |
| parallel2 | 73.49 | 73.33–73.66 | 69.98 | 69.48–70.45 |
| parallel4 | 44.42 | 40.16–46.82 | 35.85 | 35.35–36.87 |

共 42 个独立进程，所有冷帧、预热帧及暖帧均与产品参考逐字节相同。结果表明：

- direct 暖测仅比 baseline 快约 1–2ms；分块减少调用次数，但没有带来额外稳定的大幅收益。
- full 的冷测更慢，暖测也未优于逐行 direct。整图 scratch 的分配和访问成本不能忽略。
- 两 worker 的冷合成降至约 74ms，暖合成约 70ms；四 worker 的暖合成约 35–36ms，但初始化和 CPU 资源需求更高。此处改善的是等待时间，未消除颜色转换工作。

并行时各 worker 的 LCMS 子项是其各自墙钟时间，再按工作量累加，三项总工作仍约 138ms；不能将累计子项与端到端 wall 相加或要求它们相等。JSON 中的 `std::clock` 在 MSVC 上可能接近墙钟，不能用于宣称 CPU 利用率或总 CPU 时间改善。`Commit.bytes` 按有效行估算处理量，混合行最终只提交 source alpha 大于 0 的像素，因此该字段也不是精确复制字节数。

## 单独 source 转换：首段曲线与精确整数域表

进一步检查母版的实际 source→XYZ pipeline：首段为 3 条独立、每通道 1024 点的表格曲线（`parametric_type=0`），之后是矩阵。不能把此母版归因为 `pow` 参数曲线热点。当前 LCMS 实际 transform 为 `NOCACHE=true`、`NOOPTIMIZE=false`；实验保留其剩余 pipeline，由 LCMS 继续计算。

对 16 位 RGB / RGBA 输入比较三种方式，每进程先各预热一次，再每轮轮换方法顺序，各方法共 21 个计时样本：

| source→XYZ 方法 | 均值 ms | 范围 ms |
| --- | ---: | ---: |
| 原 `cmsDoTransform` | 68.0360 | 67.0831–69.4914 |
| 显式执行原首段 TRC，再执行原剩余 LCMS pipeline | 50.7532 | 49.8468–51.4476 |
| 全整数域精确 TRC 表，再执行同一剩余 LCMS pipeline | 32.4129 | 32.0260–33.3593 |

第三种方式为每 RGB 通道的全部 65536 个整数输入，按原 `uint16→float` 归一化表达式调用原曲线求值，保存对应 float 结果。它不使用更稀疏的采样或插值近似。三张表共 786,432 字节，即 **768KiB**；构建均值 1.0969ms，范围 1.0397–1.1398ms，未包含在表中转换计时里。

查表之后仍执行原剩余 LCMS pipeline，保持原 XYZ formatter 的 double 缩放常量、float 转换顺序和精确浮点编译规则，不开启浮点收缩或 `/fp:fast`。这组结果只涉及 **source→XYZ**；不能直接套用到 float 输入的逆向转换，也不能把 source、destination 和输出合并成一次颜色变换。

三进程分别在预热后和最后一轮后核对各方法输出，每份为 1,769,472 像素、5,308,416 个 XYZ float 分量，结果逐位相同；中间计时轮次不逐轮比较。另行构造的 65536 像素测试使每个 RGB 通道分别覆盖全部 65536 个码值，结果同样逐 float 位相同；这不是穷举所有 RGB 三元组，也不证明任意 profile 或 pipeline 都适用。

组件实验另有每方法 21,233,664 字节的 XYZ 输出缓冲，以及 14,155,776 字节的输入对齐副本。这些是隔离测试的工作存储，不能把 768KiB 表大小当作实验总内存或产品内存增量结论。

## 单独输出转换：保留原量化器的采样曲线表

母版的实际 XYZ→RGB16 pipeline 为矩阵后接三条曲线；三条反向 TRC 均为 4096 点的采样曲线，`nSegments=0`、`parametric_type=0`。本地 LCMS 在此分支先用原 `_cmsQuickSaturateWord(v * 65535.0)` 将 float 输入量化为 uint16，再执行 `cmsEvalToneCurve16`，最后以原 double 除法转回 float。因此可以枚举全部 65536 个量化码值，预存原求值结果，保留原量化器而省去运行时插值。这不适用于连续参数反曲线。

独立探针保留原矩阵、LCMS 输入 / 输出 formatter 和浮点顺序，只替换最后的三通道采样曲线求值。根据捕获的照片、背景和生产 `source_over` 表达式重建实际输入，包含圆角混合和 alpha 为 0 时的背景回填，共 1,769,472 个 XYZ；提交时继续对 alpha 为 0 的像素不写。原逆向变换的重建结果先与产品 compositor 的最终 RGB16 核对一致，再用于组件测量。

三进程各方法预热一次，再轮换测量 7 轮，共 21 个计时样本，单位 ms：

| XYZ→RGB16 方法 | 均值 | 范围 |
| --- | ---: | ---: |
| 原 `cmsDoTransform` | 70.3046 | 69.3017–71.6162 |
| 显式执行原 pipeline 和原 formatter | 71.2200 | 70.1252–72.1237 |
| 原量化器＋全整数域精确采样曲线表 | 52.3753 | 51.4788–53.7666 |

精确表减少约 17.93ms、25.50%；三张表共 768KiB，构建均值 0.7148ms，范围 0.6748–0.7417ms，单独计时。单纯拆出原 pipeline 没有收益。以上为连续缓冲区的单独输出转换，不含逐行 API、复制、输入重建和表构建，不能直接作为完整预览的收益。

正确性检查独立于性能计时：

- 每进程在性能前预热后检查一次原 / split / table 的最终编码，各 5,308,416 个 RGB16 分量一致；另行执行原 / table pipeline，5,308,416 个 float 分量逐位一致。按原提交规则得到的像素与产品 compositor 一致。21 次计时没有逐轮比较。
- 对曲线本身检查全部 65535 个半格量化阈值及其相邻 float，并补充有限负值、正负零及饱和值，共 589,848 个 float 分量，逐位一致。NaN / ±Inf 的 9 个分量也一致，仅作为本 LCMS / MSVC 构建的诊断，不承诺跨平台非有限值行为。
- 性能后额外验证 1000 个有限 XYZ 笛卡尔组合，覆盖负值、接近零、正负零及极值；原 / split / table 的最终 RGB16 和原 / table 的 pipeline float 均一致。
- Impression Frame 另以一轮计时完成相同校验，全部一致；不混入以上 Bury 的 21 个性能样本。

该探针直接复用了当前 vendored LCMS 的私有量化器，仅证明此曲线类型存在优化空间。接入产品前仍需限定支持的 pipeline、输出格式、intent 和编译浮点语义，处理 LCMS 升级及非适用路径回退；尚未验证其他目标 ICC 的反向表。

## 正确性扩展与探针边界

- 真实细分开 / 关共 12 个独立进程，输出 BGRA 均与产品一致，测量后捕获的绘制也保持相同像素。
- 隔离合成另覆盖 8 个 601×419 的 RGB / RGBA、8 / 16 位、缺失 / 声明 ICC 的跨格式组合，每个组合运行全部 7 个 variant；`build/icc-conversion-probe/validation-manifest.json` 全部为 `AllEqual=true`。
- 修正默认 profile 构造后，母版也重新运行全部 7 个 variant，各自冷帧、预热帧和一帧正式输出仍逐字节相同，记录为 `build/performance/icc-variant-validation-v2-master-all.json`；该次校验不混入 42 组正式性能均值。
- 精确 TRC 表另覆盖 RGB16 / RGBA16 的缺失 / 声明 ICC 共 4 个 fixture，并重新核对母版；`icc-components-v2-*.json` 的实际照片及每通道全整数码值对照均逐 float 位相同。
- fixture 的声明 ICC 来自 LCMS 测试集 `third_party/lcms2-2.19.1/testbed/test4.icc`，描述为 `Test profile, not suitable for real use`；没有将其确认为 ProPhoto，不能用本结果宣称已覆盖 ProPhoto。

扩展测试发现了**探针默认 profile 的构造差异**：产品在缺失 ICC 时直接使用新建的 `cmsCreate_sRGBProfile`；初版实验先把生成的默认 profile 序列化，再重新加载。在 fixture 上，这会引入低位差异，首次发现 982 个字节不同。实验已改成新建 `cmsCreate_sRGBProfile` / `cmsCreate_sRGBProfileTHR` 的相同语义，v2 验证全部通过。产品没有该问题。母版 42 组正式合成实验和 3 组组件实验一直走显式 ICC 路径，此修正不改变它们的路径和性能数据。

这些验证只覆盖本次素材、LCMS 构建、intent 与浮点设置；不以像素容差放宽结果，也不据此默认跳过 ICC、合并变换或替换为普通 UI 透明叠层。

## 后续实现优先级

1. **优先做有界双 worker 行并行。** 三项转换都可受益，不需要改动 ICC 计算模型。先验证完整 preview 首轮耗时、线程初始化与复用、取消点、连续快速切换、CPU 占用和小图启用阈值；并发预算应覆盖整个应用，避免多个过期请求各自产生一组 worker。四 worker 结果是本机实验上界之一，不直接作为全局默认值。
2. **其次评估首段与输出端精确表。** source 只接受明确支持的 16 位输入和首段独立三通道曲线；输出端另守卫已验证的采样曲线类型和原量化器。保留其余 LCMS pipeline，不支持时回退。缓存 key 需要包含完整 ICC 内容、intent、BPC、格式以及影响结果的 LCMS / pipeline / 浮点语义，设置缓存预算并测量构建摊销。不能只按相机、品牌或 profile 描述名称复用表。destination→XYZ 已被行分类压缩到 36 行、约 2.1ms，单独优化优先级低；可评估复用入向曲线实现。
3. **对齐直读与批量转换后置。** 可作为必要的复制削减，但当前独立收益较小，且仍需保留未对齐、padding 和不连续行的回退。整图批量路径暂不值得加入。

跨模板缓存照片的 source XYZ 是另一个尚未实测的候选：本张 1536×1152 照片的三通道 float 层约 20.25MiB。它只改善复用同一采样结果的后续切换，不能减少首次转换，且必须以实际 RGB 采样身份、完整 profile、intent / BPC 等语义确定缓存身份并设置预算。

并行、source 精确表和输出端精确表尚未联合测试，不能把独立收益直接相加。本轮证明仍有优化空间；尚未给出产品完整预览端到端的新收益承诺。

## 原始数据、构建身份与复测

以下产物均在忽略的 `build/` 中，未加入正式源码。新检出仓库不会包含这些探针、捕获输入或 JSON，需要重新建立等价探针及捕获输入，再复测；不能把以下命令视为新检出后直接可用的正式测试入口。

| 数据 | 本地路径 |
| --- | --- |
| 真实首帧开 / 关细分 | `build/performance/icc-detail-{on,off}-{bury-frame,impression-frame}-{1,2,3}/detail.json` |
| 真实模板 plan | `build/icc-conversion-probe/plans/master/{bury-frame,impression-frame}.json` |
| 隔离合成捕获输入 | `build/performance/icc-detail-master-{bury-frame,impression-frame}-1/{source,destination}.png` |
| 42 组合成实验 | `build/performance/icc-experiments-{bury-frame,impression-frame}-{baseline,direct,chunk8,chunk32,full,parallel2,parallel4}-{1,2,3}.json` |
| 三组母版组件计时 | `build/performance/icc-components-master-{1,2,3}.json` |
| 三组母版输出组件计时 | `build/performance/icc-reverse-master-v2-{1,2,3}.json` |
| 输出组件结构与补充验证 | `build/performance/icc-reverse-structure.json`、`build/performance/icc-reverse-impression-v2-check.json` |
| 跨格式合成验证清单 | `build/icc-conversion-probe/validation-manifest.json`，指向 `build/performance/icc-variant-validation-v2-*.json`；另有 `icc-variant-validation-v2-master-all.json` |
| 组件扩展验证 | `build/performance/icc-components-v2-{rgb16-default,rgb16-icc,rgba16-default,rgba16-icc,master-check}.json` |
| 探针与实验源码 | `build/icc-conversion-probe/` |

正式母版计时的独立实验可执行文件已保留为 `icc_experiments-master-measured.exe` / `icc_components-master-measured.exe`，与后续修正缺失 ICC 的验证构建区分。SHA-256：

```text
icc_detail.exe
F3B9ED6CB1B9CAF5AA32E8A77C8AE7DFDEE7D79D374599776411D463B56638CE
icc_experiments-master-measured.exe
EA5F6157A90D8313E3A7E0DC16E3BA7D9A1ECA0447BD1C7B7D8E2E470EF3FFA9
icc_components-master-measured.exe
8BAC95E949E5FA052FC94B3F5242768DF3357A18C5AD7BDB9F07437A688268FB
修正默认 ICC 后的 icc_experiments.exe（扩展验证）
C3654B1725216134271124CCD95CAD6E0688B3C5BD7A16AC8D90E51CB46DBAED
修正默认 ICC 后的 icc_components.exe（扩展验证）
88E9633F9374E11A0BFDB2F98A3B0800CD8A632FA4A00D62D0A80EEB5DA6BEB8
icc_reverse.exe（输出组件正式计时与验证）
2F38C936F9E091664A9F9868EB3B9DB90BBC86B38CD1C4A5AF67F0A361C9E2EF
产品 watermark_renderer.dll
C97CBE5674BFB367BC714D91DE6E3072B16623ACC37A31C746666A59A398174C
产品 Parergon.dll
195B983C95F89CA04DF0C969031B0ADC6F0D64E7E5FCB6826A864E279889C593
```

产品二进制来自基线完整 Release 构建，探针另行链接同一 Native core，不部署到 `build/release`。本地探针仍存在时，从仓库根目录使用新的输出目录复测，例如：

```powershell
# 真实首帧；最后一个参数 off 只关闭细分，保留产品原粗计时。
& .\build\icc-conversion-probe\cmake\Release\icc_detail.exe `
    assets/template-previews/_DSC6697.png `
    build/icc-conversion-probe/plans/master/bury-frame.json `
    build/performance/icc-recheck-detail-on 1
& .\build\icc-conversion-probe\cmake\Release\icc_detail.exe `
    assets/template-previews/_DSC6697.png `
    build/icc-conversion-probe/plans/master/bury-frame.json `
    build/performance/icc-recheck-detail-off 1 off

# 每次进程只选择一个 variant；cold 1 帧、另预热 1 帧、warm 3 帧。
& .\build\icc-conversion-probe\icc_experiments-master-measured.exe `
    build/performance/icc-detail-master-bury-frame-1/source.png `
    build/performance/icc-detail-master-bury-frame-1/destination.png `
    build/performance/icc-recheck-parallel2.json --variant parallel2 --repeats 3

# source 组件：每个方法各预热一次，再轮换测量 7 轮。
& .\build\icc-conversion-probe\icc_components-master-measured.exe `
    build/performance/icc-detail-master-bury-frame-1/source.png `
    build/performance/icc-recheck-components.json 7

# 输出组件：保留原量化器的反向采样曲线表，7 轮。
& .\build\icc-conversion-probe\cmake\Release\icc_reverse.exe `
    build/performance/icc-detail-master-bury-frame-1/source.png `
    build/performance/icc-detail-master-bury-frame-1/destination.png `
    build/performance/icc-recheck-reverse.json 7
```

将模板替换为 `impression-frame`，交错运行每个 variant 三个独立进程，并保持测量时不并行构建或运行其他性能任务。扩展验证应使用修正缺失 ICC 语义后的 `cmake/Release/icc_experiments.exe` / `icc_components.exe`，不要用保留的母版计时二进制测试缺失 ICC。

如需重新编译本地探针，先构建产品 Native Release，再使用现存的独立探针 CMake 项目；不会修改产品 CMake：

```powershell
cmake --build build/cmake/release --config Release --target watermark_renderer -- /nr:false /m:1 /verbosity:minimal
cmake -S build/icc-conversion-probe -B build/icc-conversion-probe/cmake -G "Visual Studio 17 2022" -A x64
cmake --build build/icc-conversion-probe/cmake --config Release --target icc_detail icc_experiments icc_components icc_reverse -- /nr:false /m:1 /verbosity:minimal
```

重新构建会产生新的二进制身份，应重新记录 SHA-256，不将其结果混入上述已保存测量。正式产品 Native / Managed 回归和真实界面调度性能入口继续使用[照片合成报告](alpha-composite-performance.md#复测入口)中的入口。
