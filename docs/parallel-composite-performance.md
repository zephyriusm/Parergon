# 照片合成的有界双线程行并行

测量日期：2026-10-20，Windows x64、Native / Managed Release。优化前基线为 `a967cce`，已包含[同尺寸圆角照片准备优化](photo-prepare-performance.md)。本轮将[ICC 转换隔离测量](icc-conversion-performance.md)中验证过的行并行接入产品；该测量报告是接入之前的实验快照，其隔离合成耗时不作为本轮产品完整预览的收益。

实现使用调用线程和最多一个额外线程处理互不重叠的行。保留原 LCMS 变换、ICC、渲染意图、BPC、线性 CIE XYZ 混合、alpha 分类和量化顺序，没有引入精确 TRC 表、合并颜色变换或像素容差。它减少大图合成的等待时间，不表示颜色转换的总计算量相应减少。

本机关闭诊断、关闭分层缓存的三次首轮直接绘制中，Bury Frame 从 353.92ms 降至 284.00ms，减少 19.76%；Impression Frame 从 429.66ms 降至 359.63ms，减少 16.30%。不含代理创建、防抖与 UI 提交，具体口径如下。

## 启用条件与并发预算

`ColorManagedCompositor::composite()` 在完成原输入、裁切、profile 和 scratch 校验后，只有同时满足以下条件才尝试双线程：

- **裁切后实际可见区域**至少 `512 * 1024`，即 524,288 像素，且至少两行；不按原始分配尺寸判断。
- `std::thread::hardware_concurrency()` 返回至少 2；返回 0 或 1 时沿用串行路径。
- 按当前源 / 目标格式计算的单行 scratch 不超过原有 4MiB 上限。
- 成功以非阻塞方式取得 renderer 全局唯一的额外线程名额。

名额只限制由 compositor 新增的辅助线程。同一 renderer 中同时最多有一个这类辅助线程；其他已有调用线程不会等待名额，而是立即走各自的串行合成。**这不表示整个进程最多只有两个调用线程**，也不串行化相互独立的现有调用。普通小图、文字、logo 等未达到阈值的合成不承担额外线程和资源初始化。

取得名额后，调用线程处理裁切区域的前半行，临时 `std::jthread` 处理后半行。按行一分为二，不跨行共享写入；每个可见行仍只走一次原有行处理流程。这个分配不按每行的 alpha 工作量做动态均衡，也没有全局任务队列或持久线程池。

## 独立资源、生命周期与失败处理

辅助路径使用自己的 LCMS context、源 / 目标 profile、四个 transform 和行 scratch。第四个 transform 是原 compositor 同样会初始化的 sRGB 装饰变换，照片合成不调用它。辅助线程不与调用线程共享 transform、可变 scratch 或行统计。

声明 ICC 时直接从原 ICC 字节在独立 context 中创建 profile；缺失 ICC 时直接调用 `cmsCreate_sRGBProfileTHR`。没有把新建默认 profile 序列化再重载，避免改变默认曲线的低位值。THR context、profile、transform 和 scratch 按依赖次序销毁，context 保持到相关 LCMS 清理结束。

辅助资源先在绘制前准备，准备完成后才创建线程并开始写入：

- profile、transform、scratch 分配或线程创建失败，且尚未开始写像素时，可以回退原串行路径。
- 一旦绘制开始，任何错误都先等待辅助线程结束，再沿原错误路径返回；不重新混合已经处理的行，避免半透明像素混合两次。
- `std::jthread` 保证异常退出路径也等待线程结束。Native 同步合成返回之前，源图、目标图、行 scratch 和统计引用都保持有效，不启动脱离调用生命周期的线程。

调用线程沿用原有最多 4MiB 的线程局部行 scratch 留存规则；辅助 scratch 为局部资源，每次合成结束释放。上述上限针对单行 scratch，不包含 LCMS 自身的 profile、transform 或全部应用内存。每次符合条件的合成都重新初始化辅助资源、创建并等待临时线程，没有复用此前隔离实验中的持久 worker。

此优化应用于达到条件的 `composite()` 调用，不依赖分层预览开关。没有新增用户设置、照片 / XYZ 缓存或私有 LCMS pipeline 依赖，也没有改变导出与预览应遵循的色彩规则。

## 诊断的 wall 与 worker 时长

Native V1 诊断保持 288 字节、version 1；V2 保持 376 字节、version 2，八个照片合成时间和三个行计数的位置不变。没有新增 C ABI 字段或函数。`ColorCompositeTiming.worker_count` 只是内部 C++ 测试元数据，不跨 C ABI 传输，也不作为新增界面配置。

Managed 的 `PhotoComposite.TimingSemantics = "cumulative-worker-duration"` 明确标记照片合成子项的口径：累计执行相应操作的 worker 所测经过时间。串行路径只有一个执行者，并行路径的区间可能重叠。这不是 CPU 时间，也不是整次调用等待时间；某个子项或子项之和可能超过父阶段 wall，不能裁剪到父阶段、取最大 worker 值或除以线程数后冒充实测 wall。

原 `source_place`、Native 总绘制时间及 Managed 总时间继续表示真实经过的墙钟时间，仍保留原有父子包含关系。行计数按裁切区域实际执行情况汇总，不因两个 worker 而翻倍。分层缓存命中、照片合成未实际执行时，合成时间和行计数继续为零。旧 Native DLL 不提供 V2 时，Managed 回退 V1，`PhotoComposite` 仍为 `null`。

诊断关闭时不读取这些合成分项时钟，行并行本身继续生效。原计时仍按每个行阶段取整到微秒后累计，不能用这些子项推算纯 LCMS 纳秒耗时；LCMS 与对齐复制的分解应参考前述独立 ICC 测量口径。

## 取消与快速切换边界

本轮保持已有取消链路，不扩大 Native ABI，也没有在运行中的 LCMS 调用里增加中断功能：

1. 新请求取消前一 token 并递增 revision；防抖和 render gate 等待可取消，取得 gate 后再次检查当前请求。
2. worker 在代理准备前后、组合构建前后、序列化后及 P/Invoke 前检查取消。已经准备好的代理仍可按完整源 key 供后续请求复用。
3. Native 调用已经开始时，调用线程和辅助线程完成本次同步绘制；所有辅助工作都在返回前结束。Managed 的 SafeHandle 引用和 pin 在此期间保持有效。
4. Native 返回后先保留诊断，再在拥有 frame 的 `using` 范围内检查 token；已过期的 frame 被释放，跳过 Avalonia 位图复制。
5. 若过期发生在位图复制过程中，UI 提交前的 revision / key 检查仍拒绝并释放旧结果，只允许当前请求接管位图。

因此双线程缩短一次已经开始的合成，但不能保证过期的 Native 绘制立即停止。全局额外线程名额也不会使其他已有请求退出；快速切换的安全性仍由同步生命周期、取消检查和最终 revision 判断共同保证。

预热代理后的独立快速切换轨迹验证了返回后的丢弃行为：旧 Bury 请求报告 `Outcome=canceled`、存在完整 Native 诊断和正确的累计 worker 时长标签，但没有 `worker.bitmap_copy`；随后 Impression 请求在进入 Native 前取消；Classic Camera 是唯一 `committed` 的请求，含 Native 和位图复制记录。它证明旧 Native 调用完成后仍不会复制、提交过期结果，**不表示 Native 中途已经被中断**。另一次正式快速切换入口中，Bury / Impression 都在进入 Native 前取消，两份证据分开记录。

## 首轮产品测量口径

测量主机为 Intel Core i7-13700KF，16 核、24 逻辑处理器，Windows x64 Release、MSVC 19.44.35228、仓库 LCMS 2.19.1。未固定 CPU 核心亲和性。

产品 A/B 使用同一份 Managed、配置和模板，只替换基线 / 优化后的 Native DLL。源为 `assets/template-previews/_DSC6697.png`，3135×2351，预先准备 1536×1152 代理，固定 Nikon 测试元数据，关闭分层缓存。新旧版本在独立短进程中交错运行三组，第 2 组反转 before / after 顺序，每进程首次依次访问六模板；诊断开启和关闭分别测量，共 12 个独立进程。

直接绘制总耗时包括组合构建、序列化、Native 绘制和 Avalonia 位图复制，**不含代理创建、现有 75ms 防抖、UI 请求提交和 GPU / 屏幕呈现**。它与“导入照片直到屏幕显示”的完整延迟不同；首轮 / 快速切换的正式调度测试另记录防抖、等待和 UI 提交，不能混入直接绘制均值。诊断开关间的小幅差异不用于推断精确计时开销。

此前隔离实验的两 worker 暖合成约 70ms 使用持久 worker，不能直接替代本轮每次创建辅助线程、完整 Native 绘制与位图复制的产品结果。性能比较以相同构建身份和本轮原始数据为准，不对其他硬件或 P95 延迟作外推。

三次算术均值，单位 ms：

| 模板 | 诊断开启：优化前 | 诊断开启：优化后 | 诊断关闭：优化前 | 诊断关闭：优化后 |
| --- | ---: | ---: | ---: | ---: |
| Minimal | 111.56 | 109.40 | 107.41 | 107.67 |
| Classic Camera | 150.81 | 148.39 | 148.35 | 148.46 |
| Bury Frame | 355.73 | 286.77 | 353.92 | 284.00 |
| Card Frame | 77.36 | 76.85 | 76.22 | 76.37 |
| Impression Frame | 427.85 | 358.74 | 429.66 | 359.63 |
| Overlay Frame | 70.76 | 71.06 | 70.87 | 69.95 |

诊断开启时，Bury / Impression 分别减少 68.96 / 69.11ms，即 19.39% / 16.15%；关闭诊断时分别减少 69.92 / 70.03ms，即 19.76% / 16.30%。其余模板关闭诊断的变化约在 ±1.3% 以内，没有显示稳定的大幅收益，不能将小幅波动归因为行并行。

三次样本的最小至最大值，单位 ms：

| 模板与诊断 | 优化前范围 | 优化后范围 |
| --- | ---: | ---: |
| Bury Frame，开启 | 350.65–359.73 | 284.91–289.54 |
| Bury Frame，关闭 | 352.05–356.36 | 283.23–284.61 |
| Impression Frame，开启 | 424.19–433.03 | 354.34–361.45 |
| Impression Frame，关闭 | 426.46–432.97 | 357.47–361.56 |

这里是每模板三个独立进程的首轮样本，不是持续运行的延迟分布；第 2 / 3 组间的小幅变化不能外推为 P95、调度公平性或其他硬件上的速度保证。

## source_place 与累计 worker 子项

诊断开启的三次均值，单位 ms。前两行是实际 wall，其余八行为 `PhotoComposite` 的累计执行时长；不能把整列各项与 `source_place` 相加：

| 阶段与口径 | Bury 前 | Bury 后 | Impression 前 | Impression 后 |
| --- | ---: | ---: | ---: | ---: |
| source_place，wall | 150.6573 | 81.6757 | 149.1950 | 81.7480 |
| photo_prepare，wall | 4.0547 | 3.9550 | 4.0183 | 4.7620 |
| profile_resolve，累计时长 | 0.0127 | 0.0263 | 0.0120 | 0.0170 |
| transform_create，累计时长 | 2.0767 | 4.1177 | 2.0813 | 4.1633 |
| alpha_scan，累计时长 | 0.1087 | 0.1577 | 0.0807 | 0.1173 |
| source_to_xyz，累计时长 | 68.4240 | 68.7457 | 67.7620 | 68.2830 |
| destination_to_xyz，累计时长 | 2.0973 | 2.1097 | 2.1073 | 2.1303 |
| blend，累计时长 | 0.1827 | 0.1833 | 0.1820 | 0.1870 |
| from_xyz，累计时长 | 71.3910 | 71.4013 | 70.6363 | 70.7347 |
| copy，累计时长 | 0.0727 | 0.0770 | 0.0743 | 0.0743 |

`source_place` 等待时间分别减少约 68.98 / 67.45ms；source→XYZ 与 XYZ→destination 的累计转换工作仍约 68–71ms，未被跳过。transform 创建从约 2.08ms 增至约 4.14ms，反映了额外的独立变换集；这部分准备成本已包含在产品首轮总耗时内。

两模板每轮前后均为 1116 行全不透明、36 行混合、0 行全透明，共 1152 行。照片准备仍约 4ms，本轮没有修改准备算法；Impression 后测 4.7620ms 属于这一批测量的波动，不能宣称行并行优化了 `photo_prepare`。

## 正确性与构建验证

- 四组 Native 回归通过：Color Compositor、Raster、Layered、Preview Frame ABI。
- 新增 16 个达到真实派发阈值的大图格式组合，与独立旧 XYZ 合成参考逐字节一致；分布覆盖 RGB / RGBA、8 / 16 位、缺失 / 声明 ICC、四种渲染意图和负偏移裁切，并检查源存储、padding、目标 profile 和行计数。独立运行时检查实际使用的 worker 数，另验证裁切后不足阈值的串行路径和全裁掉时零 worker。
- 三个独立大图调用同时开始，竞争唯一辅助名额；每个结果均与独立参考一致，源数据、profile、padding 和行计数不变。不依赖哪一个请求取得名额，也不以线程调度巧合断言特定回退次数。
- 37 项 Managed 回归通过，覆盖诊断 ABI / 映射、普通与分层像素一致、代理生命周期、取消和调度行为。诊断明确允许累计 worker 时长超过父 wall，同时继续检查真实父子 wall、缓存零工作和旧接口布局；TRX 为 `build/cmake/debug-tests/test-results/parallel-composite-regressions.trx`。
- 诊断开启的 18 对及关闭诊断的另 18 对 BGRA 像素哈希和尺寸全部一致，共 36 对；标准构建生成的六张预设 PNG 与基线文件哈希逐文件一致。
- 标准 `parergon` Release 构建成功，产物部署至 `build/release`。首次完整构建有两条 Managed `CS1668` 警告，指向 `LIB` 环境中的无效路径，后续增量构建为零警告；新增 Native 产品代码没有编译警告，测试构建的 vendored LCMS `C5033` 为既有提示。
- 正式首轮与快速切换两项显式性能入口通过，结果为 `build/performance/parallel-composite-official/{template-switch-*,rapid-template-switch-*}.json`，TRX 为 `build/cmake/debug-tests/test-results/parallel-composite-performance.trx`。这些入口包含真实调度流程，与直接绘制 A/B 分开记录。

## 原始产物与构建身份

以下本地产物位于忽略的 `build/`，不作为源码资产提交：

- 基线二进制与 compositor 源快照：`build/parallel-composite-probe/before-a967cce/`。
- 优化后测量 Native：`build/parallel-composite-probe/after/watermark_renderer.dll`。
- 独立运行目录与 A/B 脚本：`build/parallel-composite-probe/runner/`、`build/parallel-composite-probe/run-direct.ps1`。
- 诊断开启数据：`build/performance/parallel-composite-{before,after}-diag-{1,2,3}/results.json`。
- 关闭诊断数据：`build/performance/parallel-composite-{before,after}-no-diag-{1,2,3}/results.json`。
- 12 个独立进程的性能、36 对像素、六张生成 PNG 与二进制身份汇总：`build/parallel-composite-probe/summary.json`。
- 正式调度性能输出：`build/performance/parallel-composite-official/`；另有独立的预热代理快速切换轨迹 `build/performance/parallel-composite-rapid-warm/results.json`，不混入直接绘制 A/B 均值。

标准 Release 与产品测量使用的二进制 SHA-256：

```text
共同 Managed Parergon.dll
5559AC0A11000F5F5D2F6B61364790274106E9BD596DD3A4ED169933870709EA
优化前 Native（a967cce）
C97CBE5674BFB367BC714D91DE6E3072B16623ACC37A31C746666A59A398174C
优化后 Native
4D81A17A97273DCCA480A11567A4A9884A03FB9E77A71B038F4150B99FBEDC35
```

上述共同 Managed 用于直接 A/B 和预热代理快速切换轨迹，也是最终 `build/release` 的 Managed 身份。正式两项显式性能入口使用独立 `debug-tests` artifacts 中的 Managed，其 JSON 记录的 `AssemblyHash` 为：

```text
CBB7D1304F327B90B1606418890B61909BC8142D2627371C913F67D64C5266E2
```

正式入口的 Native 仍为上表优化后 `4D81A17A...FBEDC35`。独立测试缓存的构建路径和资源不同，不能把该 Managed 身份与共同 Managed 混用；各次结果均以对应 JSON / TRX 和哈希为准。

## 复测入口

Native 回归继续使用正式测试目标，无需本地性能探针：

```powershell
cmake --build build/cmake/debug-tests --config Release --target watermark_core_color_compositor_tests watermark_core_raster_frame_renderer_tests watermark_core_layered_frame_renderer_tests watermark_renderer_preview_frame_api_tests -- /nr:false /m:1 /verbosity:minimal
ctest --test-dir build/cmake/debug-tests -C Release --output-on-failure -R '^(watermark_core_color_compositor_tests|watermark_core_raster_frame_renderer_tests|watermark_core_layered_frame_renderer_tests|watermark_renderer_preview_frame_api_tests)$'
```

准备匹配的 Managed Release 测试和 Native DLL 后，诊断、取消与调度回归可用以下入口；原测试数随后续新增用例变化，不设机器速度阈值：

```powershell
$parallelTests = 'build/cmake/debug-tests/dotnet/bin/Parergon.TemplateContractTests/release/Parergon.TemplateContractTests.dll'
dotnet $parallelTests -class '*NativePreviewDiagnosticsTests' -class '*NativePreviewBitmapRendererTests' -class '*LayeredPreviewRenderingTests' -class '*PreviewCancellationTests' -class '*PreviewRenderSchedulerTests' -class '*PreviewPerformanceDiagnosticsTests' -noColor -parallel none
```

正式首轮 / 快速切换入口使用真实调度器，含防抖与 UI 提交：

```powershell
$env:PARERGON_PREVIEW_LAYERS = '0'
$env:PARERGON_PERFORMANCE_COLD_ONLY = '1'
$env:PARERGON_PERFORMANCE_PHOTO = (Resolve-Path assets/template-previews/_DSC6697.png).Path
$env:PARERGON_PERFORMANCE_OUTPUT = Join-Path (Resolve-Path build).Path 'performance/parallel-composite-recheck'
dotnet $parallelTests -method '*LayeredPreviewPerformanceTests.Measure_template_switching' -method '*LayeredPreviewPerformanceTests.Measure_rapid_template_switching' -explicit on -parallel none
```

本地直接绘制探针不随新检出提供；现存探针可按照 `run-direct.ps1` 的顺序在新的输出目录中复测，以免覆盖已有数据。该脚本固定拒绝已存在的测量目录，复测前应修改输出标签；不要删除既有对照数据或混入历史进程。比较时保持共同 Managed、隔离运行目录、相同代理和源图，记录哈希，并避免同时构建或运行其他性能任务。
