# 照片合成优化：按行分类 alpha

测量日期：2026-10-20，Windows x64、Managed / Native Release。本轮接续[首轮预览优化](preview-p0-performance.md)，优化前已经包含代理复用、采样计划和可见背景区域放大；这里测量的是新增行分类的增量收益。分层缓存关闭。

## 实现与适用边界

`ColorManagedCompositor::composite()` 对裁切后的每行做整数 alpha 扫描，RGB 行视为全不透明，RGBA8 / RGBA16 仅以精确的 0 和最大值分类，不使用阈值近似：

- 全透明行：保留原有输入、ICC、渲染意图、裁切与自合成校验，以及完整变换初始化；随后不读取目标颜色、不写目标像素。
- 全不透明行：保留 source → 线性 CIE XYZ → destination 两次颜色变换，省去 destination → XYZ 和 source-over 混合，直接写目标行并补满目标 alpha。
- 混合行：继续原有逐像素线性光合成、量化和复制流程。

此化简以颜色变换结果为有限 XYZ 值为前提，不把特殊 ICC 产生的 NaN / Inf 污染作为有效颜色基线；现有无效 profile 和变换创建错误检查保持。没有新增 profile 禁用策略，也没有把同 profile 当成可以直接复制的条件。本轮没有实现 identity memcpy、单次直接颜色变换、行内连续区间分割或 SIMD。

算法默认应用于现有合成调用，不依赖分层开关，不需要新配置。照片缩放、圆角准备、最终输出 ICC 转换和 Avalonia 位图复制仍存在。

## 首轮直接绘制结果

源照片为 `assets/template-previews/_DSC6697.png`，3135 × 2351，代理为长边 1536、1536 × 1152，固定 Nikon 测试元数据和项目默认配置。先准备代理，再在独立短进程中依次首次绘制六模板，新旧二进制交错运行三组。

这里的总耗时包含布局构建、序列化、Native 绘制和 Avalonia 位图复制，**不含代理创建、防抖、UI 请求提交和 GPU / 屏幕呈现**。它不是“导入新照片到屏幕显示”的完整延迟。下表每格为三次均值，单位毫秒：

| 模板 | 诊断开启：优化前 | 诊断开启：优化后 | 诊断关闭：优化前 | 诊断关闭：优化后 |
| --- | ---: | ---: | ---: | ---: |
| Minimal | 108.30 | 108.55 | 105.17 | 106.29 |
| Classic Camera | 146.51 | 146.71 | 146.32 | 146.85 |
| Bury Frame | 506.04 | 433.55 | 509.96 | 433.46 |
| Card Frame | 75.74 | 76.06 | 77.45 | 75.53 |
| Impression Frame | 580.73 | 507.20 | 580.56 | 505.61 |
| Overlay Frame | 69.18 | 69.82 | 69.37 | 69.78 |

诊断开启时，Bury / Impression 分别减少 72.48 / 73.53ms，即 14.32% / 12.66%；关闭诊断后仍分别减少 76.50 / 74.95ms，即 15.00% / 12.91%。其他模板本轮基本持平。诊断开启的六模板一轮合计从 1486.50 降到 1341.90ms。三次本机样本不能代表所有图片、硬件或 P95 延迟，诊断开关两组的小幅差异也不用于推断精确的计时开销。

## 合成热点拆分

诊断开启的三组均值，单位毫秒。`source_place` 包含照片准备和后续合成；下表各项具有包含关系，不能直接全部相加：

| 阶段 | Bury 前 | Bury 后 | Impression 前 | Impression 后 |
| --- | ---: | ---: | ---: | ---: |
| source_place | 304.962 | 229.444 | 303.126 | 230.146 |
| photo_prepare | 84.968 | 84.233 | 84.194 | 84.532 |
| PhotoComposite.profile_resolve | 0.010 | 0.011 | 0.012 | 0.010 |
| PhotoComposite.transform_create | 2.054 | 2.056 | 2.104 | 2.116 |
| PhotoComposite.alpha_scan | 0.000 | 0.142 | 0.000 | 0.097 |
| PhotoComposite.source_to_xyz | 68.443 | 67.800 | 68.156 | 67.858 |
| PhotoComposite.destination_to_xyz | 67.665 | 2.208 | 67.315 | 2.159 |
| PhotoComposite.blend | 5.986 | 0.199 | 5.899 | 0.190 |
| PhotoComposite.from_xyz | 70.254 | 70.472 | 69.896 | 70.821 |
| PhotoComposite.copy | 2.471 | 0.085 | 2.486 | 0.081 |

两模板三次结果均为 1116 行全不透明、0 行全透明、36 行混合，共 1152 行；96.875% 的行可以省去目标颜色转换和混合。优化前保留旧通用算法，仅接入分项计时，因此其三个分类计数为 0，表示没有执行分类，不表示没有合成。

`PhotoComposite` 仅记录照片放置阶段实际调用 `ColorManagedCompositor` 的工作。无圆角照片走原有 `copy_opaque_source` 时，这组时间和行计数均为 0，不表示没有放置照片，也不覆盖文字、Logo 等其他合成调用。

主要收益是少做约 65ms 的 destination → XYZ、约 5.7ms 的混合和约 2.4ms 的复制。source → XYZ、XYZ → destination 两项必要 ICC 变换仍约 68 / 70ms；照片准备仍约 84ms，没有将这些工作绕过或缓存掉。

逐行执行的合成分项在每行阶段结束时取整到微秒，再累加；profile 解析和 transform 创建按整次调用计时。很短的行阶段可能记为 0，因此八项之和不严格等于整个合成耗时。16 位输入为对齐而进行的暂存复制计入 source / destination 变换阶段，16 位输出暂存复制计入 from_xyz，不能把这些阶段解读为纯 ICC 计算，也不能把 `copy` 当成所有内存搬运的总量。

## 诊断 ABI 与兼容性

版本 1 的 `NativePreviewDiagnostics` 仍为 288 字节、version 1，原入口、32 字节 LayerStats 和普通预览入口保持。新增独立 `create_diagnostic_preview_frame_v2_from_proxy`，返回 376 字节、version 2；在 V1 相同布局的前缀之后补入八项合成时间和三个行计数。两入口都先校验调用方缓冲尺寸。

Managed 诊断优先使用 V2；旧 DLL 缺少 V2 入口时回退 V1，报告保留已有 Native 字段，`PhotoComposite` 为 `null`。尺寸、版本、契约及缺失 DLL 错误不会被这个能力回退隐藏。诊断关闭时仍走普通旧入口，本轮新增的合成阶段计时不会读取时钟；行分类优化本身继续生效。

当前 Managed 映射以 `PhotoComposite.TimingSemantics = "cumulative-worker-duration"` 标明八个合成子项的计时口径：分别累计执行这些操作的 worker 所测墙钟区间，串行时只有一个 worker，行并行时累计多个 worker。它不是 CPU 时间，也不是完整阶段的等待时间；并行区间可能重叠，单项或各项之和可以超过 `source_place`。V2 仍为 376 字节、version 2，原字段值不缩放、不取最大 worker 值，也不裁剪到父阶段。`Native.TotalMilliseconds` 和 `source_place` 等原有父阶段继续表示实际经过的墙钟时间，V1 回退和分层缓存命中时的零工作计数保持。本文历史性能表对应串行构建，不能把后续并行构建的累计子项当作其端到端墙钟耗时比较。

## 正确性与验证

- Raster、Layered、Preview ABI、Color Compositor 四组 Native 回归通过。新增 332 组独立旧通用 LCMS 标量参考对照，覆盖源 / 目标四种格式、无 ICC / LCMS test4 测试 ICC 交叉组合、黑色和近零值、裁切、padding、混合 alpha 和四种渲染意图；另有 16 组关闭 timing 的参考对照。未放宽像素容差。
- 完全透明和完全不透明源仍验证无效源 / 目标 ICC，失败不修改目标；检查透明行不写、满行不做目标转换 / 混合，以及源像素和 padding 不变。
- 14 项托管预览回归通过，包含 V1 / V2 布局、父子阶段映射、普通 / 分层冷 / 热输出一致性。旧 V1 DLL 的真实回退也已通过，结果位于 `build/performance/alpha-row-v1-fallback/`。
- 六模板三组前后共 18 对 BGRA 像素哈希和尺寸全部一致；关闭诊断的另 18 对同样一致。
- 8 个 PNG 格式 / profile 素材 × 默认 / 1% 模糊 × Bury / Impression 共 32 组像素矩阵全部一致，清单为 `build/alpha-probe/pixel-matrix-manifest.json`。
- 标准 `parergon` Release 构建成功并部署到 `build/release`。重新生成的六张预设 PNG 与 `build/alpha-probe/before-preview-hashes.json` 逐文件字节哈希一致；正式首轮和快速切换两项显式性能入口通过，原始输出在 `build/performance/alpha-row-official-recheck/`，TRX 为 `build/cmake/debug-tests/test-results/alpha-row-performance.trx`。

## 原始数据与构建身份

以下本地测量产物位于忽略的 `build/`，不作为源码资产提交：

- 带细分诊断：`build/performance/alpha-row-{before,after}-master-ab-{1,2,3}/results.json`，旁边有 `timings.jsonl`。
- 关闭诊断：`build/performance/alpha-row-{before,after}-no-diag-ab-{1,2,3}/results.json`。
- 旧算法计时基线：`build/alpha-probe/baseline-instrumented/`；优化后 Native：`build/alpha-probe/optimized/`。

本文直接绘制测量与标准生产 Release 构建的二进制 SHA-256：

```text
Parergon.dll          95F0C58A7BD4B31564FFA6009C11D3B66AF1492A5050055818A9D8135A2DC8A6
优化前 Native         F530FA42062AED9347B1B8BDFCD1353635027155D437A670EBC7D3FCA3536E48
优化后 Native         1FEDFD8F987F41F2D49C0F7842C3B3FB72E84762E896539B16F915FF4317315D
```

正式显式测试使用独立 `debug-tests` 缓存的 Release 构建，其输出路径等构建信息不同，结果文件中的二进制哈希可能不同；应以各次结果的构建身份为准，不能与上面的直接绘制样本视为同一份二进制。

## 复测入口

先按[分层试验](layered-preview-performance.md#试用与复测)准备 Release 托管测试及匹配 Native DLL。Native 回归可串行构建并执行：

```powershell
cmake --build build/cmake/debug-tests --config Release --target watermark_core_color_compositor_tests watermark_core_raster_frame_renderer_tests watermark_core_layered_frame_renderer_tests watermark_renderer_preview_frame_api_tests -- /m:1 /nr:false
ctest --test-dir build/cmake/debug-tests -C Release --output-on-failure -R '^(watermark_core_color_compositor_tests|watermark_core_raster_frame_renderer_tests|watermark_core_layered_frame_renderer_tests|watermark_renderer_preview_frame_api_tests)$'
```

现有显式入口可以重新记录首轮界面请求、快速切换，以及准备好代理后的直接绘制 / 编辑对照，不设置机器速度阈值：

```powershell
$env:PARERGON_PREVIEW_LAYERS = '0'
$env:PARERGON_PERFORMANCE_COLD_ONLY = '1'
$env:PARERGON_PERFORMANCE_PHOTO = (Resolve-Path assets/template-previews/_DSC6697.png).Path
$env:PARERGON_PERFORMANCE_OUTPUT = Join-Path (Resolve-Path build).Path 'performance/alpha-row-recheck'
$alphaTests = 'build/cmake/debug-tests/dotnet/bin/Parergon.TemplateContractTests/release/Parergon.TemplateContractTests.dll'
dotnet $alphaTests -method '*LayeredPreviewPerformanceTests.Measure_template_switching' -method '*LayeredPreviewPerformanceTests.Measure_rapid_template_switching' -explicit on -parallel none
dotnet $alphaTests -method '*LayeredPreviewPerformanceTests.Measure_full_and_layered_preview_edits' -explicit on -parallel none
```

首轮 / 快速切换入口使用真实调度器，含防抖与 UI 提交，口径与本文直接绘制表格不同。编辑入口会预热并配对普通 / 分层、诊断开 / 关及 EXIF / 字号 / 圆角变化，不能把其稳定轮次当成首次绘制。要比较两个二进制，应分别准备隔离运行目录并交错运行，保留结果中的哈希和参数，避免把不同批次或缓存状态混作一组。
