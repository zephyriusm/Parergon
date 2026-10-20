# 照片源转换的精确整数域曲线表

记录日期：2026-10-20，Windows x64、Native / Managed Release。本轮在 `b64a202` 的[有界双线程行并行](parallel-composite-performance.md)基础上接入 source→XYZ 首段曲线表。只优化照片源的入向转换，destination→XYZ 和 XYZ→destination 继续执行原 LCMS 变换；此前独立试验中的输出端逆曲线表没有接入产品。

[ICC 组件测量](icc-conversion-performance.md)与[双线程组合试验](exact-curve-combination-performance.md)保留其当时的实验范围和结果，不能作为本轮产品 A/B 数据。本轮只在同一次合成的两个执行者之间共享曲线数组，没有跨调用、跨模板或全局表缓存。

## 启用条件与回退

`ColorManagedCompositor::composite()` 在原 intent、存储、裁切、profile 和 scratch 校验之后，仅在源为 16 位、裁切后可见区域至少 `512 * 1024`（524,288）像素时尝试创建曲线表。阈值按实际裁切区域计算，不按原图分配尺寸判断。小图仍使用原路径，避免建表开销。

内部 `SourceCurveTransform` 进一步要求：

- 源格式严格为 RGB16 / RGBA16，LCMS 实际输入 formatter 也必须是对应的 `TYPE_RGB_16` / `TYPE_RGBA_16`，输出必须是 `TYPE_XYZ_FLT`。
- 实际 pipeline 恰好由独立三通道曲线 `cvst` 和三输入、三输出矩阵 `matf` 两段组成；每条曲线和曲线数据均有效。
- 没有独立 gamut-check pipeline，避免省略原 LCMS 浮点变换中的色域检查。
- 复用的数组三通道长度均为 65536；复用范围限于同一次合成、相同已验证源 profile、intent、BPC 和格式。

8 位输入、CLUT、多段或其他不支持的 pipeline，以及初始化、复制 pipeline、分配表失败时，模块返回空结果，调用者继续使用已经建立的原 `cmsDoTransform`。不会放宽 ICC 验证或将无效 profile 当作默认 sRGB。模块的空输出或不足长度输入会整次保留输出不动；正常合成仍先验证并提供完整有效行。

曲线表和并行派发分别判断。满足曲线条件时，即使辅助线程名额繁忙、硬件并发不足或线程准备失败，调用线程仍可在串行路径使用本次曲线表。原并行条件、全局唯一辅助线程名额和写入后不重跑的规则保持不变。

## 保留原颜色计算

每个 RGB 通道枚举全部 65536 个整数码值，按照原 LCMS 16 位 formatter 的顺序计算：

```cpp
float normalized = static_cast<float>(code);
normalized /= 65535.0F;
value = cmsEvalToneCurveFloat(original_curve, normalized);
```

表保存原曲线求值产生的 float，不减少采样密度，也不重新拟合曲线。每像素按各自整数码值读取这三个 float，随后由该执行者自己的剩余 LCMS pipeline 计算原矩阵，最后保留原 XYZ formatter 的缩放和转换顺序：

```cpp
static_cast<float>(pipeline_output * (1.0 + 32767.0 / 32768.0))
```

缩放常量和乘法保持 double，结果再转为 float。没有合并 source→destination、改写矩阵计算或跳过 XYZ；BPC、渲染意图、线性 CIE XYZ 混合、alpha 分类及目标量化保持原流程。16 位输入仍复制到对齐的行缓冲，未顺带删除对齐或 padding 处理。

实现使用当前 LCMS 的 `lcms2.h` 和公开插件头 `lcms2_plugin.h`，没有引入 `lcms2_internal.h` 或私有逆向量化器。所用 stage / pipeline 行为仍受当前 LCMS 构建约束，升级后应重新运行位级对照，不能仅凭 profile 名称启用。

## 调用内共享与资源生命周期

三个通道的数组载荷为 `3 * 65536 * sizeof(float)`，即 **786,432 字节（768KiB）**。调用线程成功创建后，辅助路径只复制 `shared_ptr<const SourceCurveTables>`，不再计算第二份数组。三个通道没有因当前素材曲线相同而合并；768KiB 也不包含容器、引用计数、LCMS profile / transform / pipeline 和原有 scratch。

共享的仅是不可变数组。两个执行者继续持有独立 LCMS context / profile / transform、独立复制的剩余 pipeline 和各自行 scratch。辅助资源使用同一个源图声明和相同 intent / BPC / 格式；模块检查数组形状，语义身份由本次合成的调用者保证。没有按相机型号、profile 描述或图像文件名复用。

缺失 ICC 时，调用和辅助路径分别保留原生新建 sRGB handle；声明 ICC 时从原始字节打开。不会把默认 profile 序列化再加载，也不会将新建默认 sRGB 与声明为 sRGB 的 ICC 当作等价身份共享。

每个曲线实例独占其剩余 pipeline，数组由本次实例的共享引用保持有效；辅助线程在 Native 合成返回前 join。最后一个引用释放时数组随本次调用结束回收，不增加跨请求留存。辅助路径单独初始化曲线实例失败时，可继续使用它自己的原 LCMS 变换；调用线程不因此重新混合已绘制像素。

## 诊断与接口

建表和准备剩余 pipeline 位于原 transform 创建范围，计入 `transform_create` 及父 `source_place` / Native 总 wall。启用后，`source_to_xyz` 仍表示源入向阶段，包含原对齐复制、曲线查表、剩余 pipeline 和 XYZ 缩放，不再能解读为纯 `cmsDoTransform` 时间。

沿用已有累计 worker 时长口径，两个执行者的转换子项可重叠，不能与父 wall 相加或当作 CPU 时间。新增 `source_curve_workers` 仅为内部 C++ 验证元数据，表明本次使用曲线路径的执行者数；没有增加 Native V1 / V2 ABI 字段、Managed 映射或用户设置。现有缓存命中、取消后丢弃与同步资源生命周期保持原规则。

## 已完成的正确性与构建验证

- 新增 `watermark_core_source_curve_transform_tests`：原生 fresh 默认 sRGB / 显式声明公共 API 序列化 sRGB 两种身份，RGB16 / RGBA16 和四种 intent，共 16 组。每组 67,733 像素，包含每通道全部 65536 个码值及 13³ 个跨颜色边界组合，与独立原 `cmsDoTransform` 逐 XYZ float 位比较。RGBA 包含 alpha 为 0、1、65534、65535 的隐藏 RGB，不改写源输入。
- 第二个独立 context / profile / transform 复用同一数组指针，并发计算后分别与自身原 LCMS 结果对照。销毁第一个实例及其全部 LCMS 资源后，第二个实例继续计算仍一致，检查共享数组没有借用首实例的 pipeline 或句柄生命周期。
- 模块另验证实际 8 位 formatter（包括传入伪装的 16 位 enum）、LCMS `test4.icc` CLUT、空句柄、空或长度差一的共享数组，以及短输入不部分写入。两种 sRGB 身份分别创建和核对，不通过序列化假定默认 handle 等价。
- Color Compositor 现有独立旧 XYZ 合成参考继续覆盖大图实际派发、16 种源 / 目标格式组合、四种 intent、缺失 / 声明 ICC、裁切、padding、profile、行计数和源存储，并新增曲线路径执行者断言。并发竞争辅助名额时，支持的源仍使用调用内表，不支持的 CLUT 路径回退。
- 五组 Native 回归通过：Source Curve Transform、Color Compositor、Raster、Layered、Preview Frame ABI；测试记录在 `build/cmake/debug-tests/Testing/Temporary/LastTest.log`。
- 37 项 Managed 预览、诊断、取消、调度和分层回归全部通过，TRX 为 `build/cmake/debug-tests/test-results/source-curve-regressions.trx`。
- 标准 `parergon` Release 构建成功，六张模板 PNG 已重新生成，文件哈希全部与上一阶段保存基线相同。该六图对照不代替后续首轮产品 A/B 的像素与性能检查。

这些验证使用当前素材、LCMS、平台和精确浮点构建，不声明穷举全部 RGB 三元组或所有 ICC profile。其他平台仍需按原项目条件验证。

## 产品性能测量

测量主机和工具链与[并行照片合成](parallel-composite-performance.md#首轮产品测量口径)相同：Intel Core i7-13700KF、Windows x64、MSVC Release、LCMS 2.19.1。固定同一份 Managed、模板和配置，仅替换 Native。每个版本、每种诊断开关各运行三个独立短进程，交错执行，第 2 组反转顺序，共 12 个进程。没有使用上轮单组件或 source / output 双表探针代替产品实现。

源为 `assets/template-previews/_DSC6697.png`（3135×2351），先准备 1536×1152 代理，再首次依次绘制六个模板；关闭分层缓存。直接绘制时间包含组合构建、序列化、Native 和 Avalonia 位图复制，包含本轮每次重新建表的开销，排除代理准备、75ms 防抖和 UI 提交，也不包含屏幕呈现。这里的“首轮”表示每个独立进程首次访问各模板，不表示操作系统文件缓存冷启动。

三次算术均值，单位 ms：

| 模板 | 诊断开启：优化前 | 诊断开启：优化后 | 诊断关闭：优化前 | 诊断关闭：优化后 |
| --- | ---: | ---: | ---: | ---: |
| Minimal | 107.99 | 108.15 | 106.19 | 105.33 |
| Classic Camera | 146.06 | 146.04 | 147.32 | 145.32 |
| Bury Frame | 279.60 | 263.90 | 282.15 | 264.78 |
| Card Frame | 74.49 | 74.69 | 75.46 | 74.59 |
| Impression Frame | 350.49 | 334.88 | 353.18 | 335.85 |
| Overlay Frame | 69.28 | 68.82 | 69.28 | 68.76 |

关闭诊断时，Bury / Impression 分别减少 **17.37 / 17.33ms（6.16% / 4.91%）**；开启诊断时分别减少 15.70 / 15.60ms（5.62% / 4.45%）。其他模板的变化约在 ±1.4% 以内，没有显示稳定的大幅收益。诊断开关间的小幅差异不作为精确计时开销，不将三次样本外推为 P95。

两个主要模板的三次最小至最大范围，单位 ms；全部模板的逐次样本保留在汇总 JSON：

| 模板 | 诊断开启：优化前 | 诊断开启：优化后 | 诊断关闭：优化前 | 诊断关闭：优化后 |
| --- | ---: | ---: | ---: | ---: |
| Bury Frame | 278.55–280.96 | 262.28–264.91 | 281.74–282.96 | 263.96–265.46 |
| Impression Frame | 349.03–351.90 | 332.74–339.09 | 351.90–355.36 | 332.84–337.49 |

诊断开启时的分项均值，单位 ms：

| 分项及口径 | Bury 前 → 后 | Impression 前 → 后 |
| --- | ---: | ---: |
| Native 总 wall | 274.83 → 259.18 | 331.24 → 315.51 |
| `source_place` wall | 79.42 → 63.48 | 79.46 → 62.73 |
| `transform_create` worker 累计 | 4.11 → 5.60 | 4.15 → 5.22 |
| `source_to_xyz` worker 累计 | 67.36 → 31.27 | 67.60 → 31.20 |
| `destination_to_xyz` worker 累计 | 2.08 → 2.12 | 2.12 → 2.11 |
| `from_xyz` worker 累计 | 70.05 → 70.95 | 70.08 → 70.59 |

`source_place` 实际等待时间减少 20.07% / 21.05%，已包含首次建表。入向转换的累计 worker 时长减少约 54%，而变换准备增加约 1.49 / 1.08ms；后者包括建表和剩余 pipeline 准备，不是单独测得的纯建表耗时。两线程子项不能按数值直接相加推算 wall 收益。未修改的 destination / output 转换没有呈现稳定收益，输出方向仍是下一步可研究的较大分项。

12 个进程产生 36 对 before / after 完整 BGRA 位图，像素 SHA-256 和尺寸全部相同；六张离线 PNG 文件也与保存基线完全相同。Bury / Impression 每次仍为 1116 行 opaque、36 行 mixed、0 行 transparent，统计没有因并行重复。没有放宽像素容差。

正式调度入口另运行两个显式测试并全部通过：首轮六模板均提交成功；快速切换的旧 Bury / Impression 在 Native 前取消，仅 Classic Camera 提交。它验证现有取消和提交链路，不能说明运行中的 Native 能被中途终止。此入口包含代理、防抖等阶段，使用其独立 Managed 构建（`1B1C0FC4FDECDAA3B3EF594F6E56E92415C8A7F239824B08D12554503BB560ED`），不与直接绘制 A/B 混算。

原始证据均位于被 Git 忽略的本地 `build/` 下：

- `build/performance/source-curve-{before,after}-{diag,no-diag}-{1,2,3}/results.json`：12 份首轮结果、诊断与完整位图哈希。
- `build/source-curve-probe/summary.json`：全部模板的均值、范围、逐次样本、分项及 36 对校验。
- `build/source-curve-probe/manifest-{diag,no-diag}.json`：固定 Managed 和两个 Native 的构建身份。
- `build/source-curve-probe/generated-preview-hashes.json`：六张生成 PNG 的文件校验。
- `build/performance/source-curve-official/`：首轮、快速切换的正式调度记录；对应 TRX 为 `build/cmake/debug-tests/test-results/source-curve-official.trx`。

用于本轮对照的构建身份：

```text
共同 Managed Parergon.dll
D335A31FBEA7BD7CC244CB7C360406F57FABB320109C096C8E3F40F6221450F6
优化前 Native（b64a202，已有双线程）
4D81A17A97273DCCA480A11567A4A9884A03FB9E77A71B038F4150B99FBEDC35
source 曲线表 Native
F72FD69BABA9AF4A0955F4426917C86D329E5B93D3F6EDCDD4C5119AB683D79E
```

## 回归入口

新增模块测试是正式 CMake / CTest 目标，不依赖忽略目录中的性能探针：

```powershell
cmake --build build/cmake/debug-tests --config Release --target watermark_core_source_curve_transform_tests watermark_core_color_compositor_tests watermark_core_raster_frame_renderer_tests watermark_core_layered_frame_renderer_tests watermark_renderer_preview_frame_api_tests -- /nr:false /m:1 /verbosity:minimal
ctest --test-dir build/cmake/debug-tests -C Release --output-on-failure -R '^(watermark_core_source_curve_transform_tests|watermark_core_color_compositor_tests|watermark_core_raster_frame_renderer_tests|watermark_core_layered_frame_renderer_tests|watermark_renderer_preview_frame_api_tests)$'
```

准备相匹配的 Managed 测试与 Native 后，预览、诊断、取消和调度回归入口沿用[并行照片合成](parallel-composite-performance.md#复测入口)。性能复测也应固定 Managed 和配置、记录 Native 身份，并保持测量期间不同时构建或运行其他性能任务。

本机忽略目录保留了 `build/source-curve-probe/run-direct.ps1` 和 `summarize.py`。固定 `runner/` 中的 Managed 和配套依赖，将基线及新版 Native 分别放入 `before-b64a202/`、`after/` 后，可以按以下顺序重测；脚本拒绝覆盖已有输出，复测前应为新一批结果改用独立输出目录和 manifest 名称，保留现有证据，不删除或复用本批目录：

```powershell
& build/source-curve-probe/run-direct.ps1
& build/source-curve-probe/run-direct.ps1 -NoDiagnostics
python build/source-curve-probe/summarize.py
```
