# 模板切换性能基线

测量日期：2026-10-19。此步骤只增加可关闭的诊断，建立优化前基线。

## 测量方式

- Windows x64、.NET 10.0.10，托管与原生组件均为 Release 构建。
- 使用实际 Avalonia UI 线程、`MainViewModel.SetActiveTemplate`、预览调度器及原生绘制；不显示窗口，因此未包含屏幕呈现和真实窗口的绘制负载。
- 固定预览视口 `1100 × 800`，缩放比例 `1.0`，Fit 模式，型号符号化关闭。使用固定的相机、镜头、曝光和时间测试值。
- 六个预设按 Minimal、Classic Camera、Bury Frame、Card Frame、Impression Frame、Overlay Frame 的顺序切换三轮。每次等待当前结果提交后再切换。
- 素材分别为 `2500 × 2500` 方形 PNG 测试素材和 `3135 × 2351` 照片，共 36 次切换。第二、三轮的均值称为“再次切换”；每项仅两个样本，不用于推断 P95 或跨设备性能。
- “首轮”表示该素材上模板首次出场，包含当时的 JIT、资源初始化等影响，不表示每次都重新启动进程。

对应本次构建的 SHA-256：

```text
Parergon.dll           49D53B6EA2C883D0101DB79727138FE7AA293C8CBB8DFEEB8C26BA8022ABF550
watermark_renderer.dll FC390F275F1B5039C5C35DCD83496367068EC3E007186F7DB10C8D034741B806
```

## 3135 × 2351 照片

图像代理档位为长边 1536。单位均为毫秒；“界面准备”只统计 `ui.commit_edits/session/build_template/refresh_editors/canvas_geometry/prepare_request` 六个互不重叠的阶段。

| 模板 | 首轮总耗时 | 再次切换总耗时 | 再次切换原生绘制 | 再次切换界面准备 |
| --- | ---: | ---: | ---: | ---: |
| Minimal | 456.7 | 149.5 | 59.8 | 0.2 |
| Classic Camera | 180.6 | 175.2 | 84.9 | 0.5 |
| Bury Frame | 697.3 | 694.0 | 599.0 | 0.4 |
| Card Frame | 159.0 | 169.2 | 75.1 | 0.3 |
| Impression Frame | 754.2 | 763.5 | 663.8 | 5.2 |
| Overlay Frame | 157.0 | 155.2 | 62.3 | 0.3 |

再次切换均复用了原图代理。设定的 75ms 防抖实际等待约 79–87ms。Bury Frame 和 Impression Frame 使用模糊背景，原生绘制分别占再次切换总耗时约 86% 和 87%；这个阶段包含背景、阴影、照片及文字等绘制，当前计时尚未拆分其内部占比。Impression Frame 的文字和布局在界面准备阶段约占 5ms。

## 2500 × 2500 方形测试素材

图像代理档位为长边 1024。这是栅格图形测试素材，不能将其与照片的差异仅归因于尺寸。

| 模板 | 首轮总耗时 | 再次切换总耗时 | 再次切换原生绘制 |
| --- | ---: | ---: | ---: |
| Minimal | 554.6 | 289.6 | 210.7 |
| Classic Camera | 394.4 | 305.9 | 213.3 |
| Bury Frame | 545.7 | 538.8 | 454.8 |
| Card Frame | 310.4 | 295.1 | 209.2 |
| Impression Frame | 588.9 | 577.2 | 477.2 |
| Overlay Frame | 295.9 | 293.4 | 207.2 |

## 连续快速切换

在照片上以 120ms 间隔选择 Bury Frame → Impression Frame → Classic Camera，另测了两个小样本场景：

- 尚未准备图像代理时，前两个请求被取消，最后的 Classic Camera 从其切换入口至提交耗时 540.9ms。已取消请求的代理创建约 322.5ms，最后请求又创建代理约 317.4ms：相同原图的准备工作存在重复。
- 先生成一次预览以准备好代理后，Bury Frame 的绘制仍会完成但被标记过期，Impression Frame 在排队期间取消，Classic Camera 最终提交耗时 524.8ms。过期的原生绘制会占用串行渲染队列。

取消和过期结果均未覆盖最后选择的模板。上述数据是各一次快速切换场景的观察，不是稳定延迟承诺。

## 后续优化优先级

1. 为当前照片的完整模板预览建立有内存上限的缓存，使用照片版本、元数据版本、模板编辑状态、符号化设置和清晰度区分结果。切回已有结果可避开当前主要的原生绘制开销。
2. 分离原图代理准备和模板请求的取消语义；相同原图仍被最新请求需要时，尽量复用已经完成的代理准备。
3. 细分模糊背景、阴影与其余原生绘制的耗时，再决定缓存或算法优化的位置。
4. 保留界面计算移出 UI 线程的方向，但本轮重复切换的界面准备主要为 0.2–5.2ms，应结合真实窗口与更多字体/编辑内容场景继续确认优先级。

等待提示与短淡入淡出可以作为独立的交互改进；计时应继续覆盖请求的实际完成，避免将动画时间视为绘制时间。

## 诊断数据与复测

默认诊断开关和日志说明见[构建文档](building.md#调试与发布构建)。数据结构为每行一个 `PreviewTimingReport`，按 `OperationId` 关联阶段；记录按完成顺序写入，连续切换时顺序不一定与操作编号一致。`worker.text_measurement` 包含在 `worker.composition` 内，`ui.text_measurement` 包含在相应界面阶段内，`font_hint.text_measurement` 是异步提示工作，不能重复累加。

本工作区保留以下未纳入 Git 的原始记录与复现工具：

- `build/performance/template-switch-baseline-20261019/results.json` 和 `timings.jsonl`：36 次顺序切换。
- `build/performance/template-switch-rapid-20261019/`：代理尚未准备时的连续切换。
- `build/performance/template-switch-rapid-warm-20261019/`：复用已准备代理的连续切换。
- `build/preview-performance-probe/Program.cs`：本轮测量入口，实际视图模型和调度器在后台 UI 线程运行，照片加载及 EXIF 读取不计入模板切换耗时。
