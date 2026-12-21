# 性能测量与优化

整理日期：`2026-12-21`。汇总当前已接入生产管线的预览与合成优化、诊断计时开关及性能复测入口。

实现细节维护在[图像与预览生命周期](image.md#预览资源与取消)、[照片与背景绘制](frame.md#模糊背景)和[色彩合成优化](color.md#合成优化与回退)。

## 优化机制与开关

| 方案 | 状态 | 范围与说明 |
| --- | --- | --- |
| 取消期间代理复用、背景采样计划、可见背景区域放大 | 默认开启 | 完整绘制也生效；不改变采样、卷积与量化结果 |
| 按行精确分类 alpha | 默认开启 | 透明行不写；不透明行省去目标入向转换与混合；混合行保留通用路径 |
| 1:1 裁剪与圆角四路无损快路径 | 默认开启 | 8/16-bit RGB/RGBA 无圆角直接按行 `memcpy`；1:1 有圆角仅计算四角保守窗口，避免全图重采样 |
| 有界双线程行并行 | 默认开启 | 调用线程加全局唯一额外 `JoiningThread` 名额 |
| source→XYZ 精确整数域曲线表 | 默认开启 | 大图（≥ 524,288 px）、16 位及严格 `cvst→matf` pipeline；调用内共享 768 KiB 只读数组 |
| 轻量裸图预览 C ABI | 默认开启 | `create_raw_preview_frame_from_proxy` 复用现有代理直出构图裁剪原图，绕过分层缓存与 JSON 解析 |
| 分层基底缓存 | 默认开启 | 可通过 `PARERGON_PREVIEW_LAYERS=0` 关闭（每代理最多 6 项、128 MiB 上限，缓存键含规范化 `sourceCrop`）；仍返回完整位图 |
| 分阶段切换计时日志 | 诊断开关（默认关闭） | 设置 `PARERGON_PREVIEW_TIMINGS=1` 写入 `%LOCALAPPDATA%/Parergon/diagnostics/preview-timings-*.jsonl`（内存保留 128 条、单进程最多 2000 条，不记录照片路径或 EXIF）；对比正常耗时时筛选 `Outcome=committed` |

## 诊断 ABI 与计时语义

| 项目 | 约定 |
| --- | --- |
| Native 诊断 V1 / V2 | 288 / 376 字节（版本 1 / 2），入口校验缓冲大小；`TotalMilliseconds` 从请求入口计至位图提交完成 |
| 父子阶段关系 | `Native.TotalMilliseconds`、`background_blur`、`source_place`（含 `photo_prepare`）等父阶段包含子项，不可重复累加 |
| 合成子项语义 | `TimingSemantics="cumulative-worker-duration"`；累计各执行者墙钟区间，并发重叠时可大于父 wall |

## 复测入口

性能用例为 xUnit 显式用例（`Explicit = true`），不设机器速度阈值。以下 Windows 命令准备 Release 测试程序与原生库并运行测量：

```powershell
cmake --preset debug-tests
cmake --build build/cmake/debug-tests --config Release --target parergon_test_preparation -- /nr:false /m:1

$performanceTests = 'build/cmake/debug-tests/dotnet/bin/Parergon.TemplateContractTests/release/Parergon.TemplateContractTests.dll'
$env:PARERGON_PREVIEW_LAYERS = '0'
$env:PARERGON_PERFORMANCE_COLD_ONLY = '1'
$env:PARERGON_PERFORMANCE_PHOTO = (Resolve-Path assets/samples/default.png).Path
$env:PARERGON_PERFORMANCE_OUTPUT = Join-Path (Resolve-Path build).Path 'performance/recheck'

dotnet $performanceTests -method '*LayeredPreviewPerformanceTests.Measure_template_switching' -method '*LayeredPreviewPerformanceTests.Measure_rapid_template_switching' -explicit on -parallel none
dotnet $performanceTests -method '*LayeredPreviewPerformanceTests.Measure_full_and_layered_preview_edits' -explicit on -parallel none
```

- `Measure_template_switching`：测量捕获源图后的物理计划预览（`PARERGON_PERFORMANCE_COLD_ONLY=0` 时运行六轮重复切换）。
- `Measure_rapid_template_switching`：测量以 120 ms 间隔切换模板时的预览取消行为。
- `Measure_full_and_layered_preview_edits`：配对测量普通/分层、诊断开/关在初始、EXIF、字号、圆角编辑下的耗时与托管内存分配。

同一目录下可运行相关 Native 与托管诊断回归：

```powershell
ctest --test-dir build/cmake/debug-tests -C Release --output-on-failure -R '^(watermark_core_source_curve_transform_tests|watermark_core_color_compositor_tests|watermark_core_raster_frame_renderer_tests|watermark_core_layered_frame_renderer_tests|watermark_renderer_preview_frame_api_tests)$'
dotnet $performanceTests -class '*NativePreviewDiagnosticsTests' -class '*NativePreviewBitmapRendererTests' -class '*LayeredPreviewRenderingTests' -class '*GalleryCandidatePreviewTests' -class '*GalleryV8TransactionTests' -class '*PreviewPerformanceDiagnosticsTests' -noColor -parallel none
```
