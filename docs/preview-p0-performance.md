# 首轮预览优化：代理生命周期与背景采样

测量日期：2026-10-20，Windows x64、.NET 10.0.10，Managed / Native 均为 Release。此前的分层缓存试验已独立提交为 `3eca2ea`。本轮优化在完整绘制路径也生效，测量时关闭 `PARERGON_PREVIEW_LAYERS`。

后续“仅放大可见背景区域”的实现与增量结果见本文末节；前面的表格保留采样计划优化时的测量结果。

## 实现与边界

- 调度器已有串行渲染 gate，无需另建共享 Task。代理创建完成后先按完整 ProxyKey 保留，再响应旧请求的取消；后续同键请求复用代理。图片、版本、方向、清晰度或色彩配置变化仍隔离，代理随替换或调度器释放。
- 组成布局、序列化、进入 Native 前及 Native 返回后检查取消。已开始的 Native 绘制仍会完成，过期结果不复制到 Avalonia 位图、不提交界面。
- Cover 预计算每列采样坐标，每行计算一次纵轴坐标；模糊缩放预计算横轴采样范围与权重。保留原运算顺序、量化、高斯核、512 工作边长、透明度和 ICC 规则。每次采样计划最多 256 KiB，超限或分配失败回退标量路径。
- `PARERGON_PREVIEW_TIMINGS=1` 时增加版本 1、288 字节的尺寸校验诊断 ABI，旧入口和 32 字节 LayerStats 不变。正常关闭诊断时继续使用旧入口。

## 首次绘制对照

源照片为 `assets/template-previews/_DSC6697.png`，3135 × 2351，代理长边 1536，固定 Nikon 测试元数据和项目默认配置。每次启动独立进程，依次首次绘制六个模板；新旧采样实现交错运行，各三次。此表包含布局、序列化、Native 和 Avalonia 位图复制，**不含源代理创建、75ms 防抖和界面提交**。两边都使用本轮诊断，差异仅为采样算法。

| 模板 | 原采样 / ms | 预计算采样 / ms | 变化 |
| --- | ---: | ---: | ---: |
| Minimal | 106.8 | 106.7 | 基本持平 |
| Classic Camera | 146.4 | 147.8 | 基本持平 |
| Bury Frame | 594.1 | 544.0 | -8.4% |
| Card Frame | 75.2 | 75.6 | 基本持平 |
| Impression Frame | 669.8 | 614.3 | -8.3% |
| Overlay Frame | 69.1 | 69.6 | 基本持平 |

主要收益来自 Cover 和模糊后的放大，而非基底缓存命中。Bury 的 Cover 从 91.3 降到 65.5ms，放大从 79.3 降到 56.0ms；Impression 分别从 113.1 降到 81.3ms、95.6 降到 68.8ms。高斯两次卷积本轮基本持平。

未优化的照片准备仍约 83–86ms，包含它的 source_place 约 300ms。最终 `output_icc` 约 41–49ms、BGRA 打包约 5–7ms；因此剩余输出时间主要不能归为内存复制。普通 Avalonia 透明叠层仍不满足既有线性光合成规则。

原始数据在 `build/performance/p0-sampling-{before,after}-master-ab-{1,2,3}/results.json`。测量二进制 SHA-256：

```text
Parergon.dll            BA8C996CC3E8A8D98D29137EC739B9868005B84FE03AC5FACD22045832B5B066
采样前 Native           DD858C14CDEA18A39B52097B34D9F4A956448464C5B230657E24AAD20A2781D8
采样后 Native           985B98E456DDFFDC5C9B184A350CB55B9017F2BD36ABF1AFF13A79770339ACA9
```

长时间连续测量中，新旧二进制都出现过中途变慢，包括完全未改的代理创建。因此采用独立短进程交错测量，未把这些波动归因于本轮代码，也不能从三次本机样本推断所有硬件的收益。

## 快速切换

另用实际 Avalonia UI 线程、MainViewModel 和调度器，1100 × 800 视口、缩放 1.0，从冷代理开始每 120ms 切换 Bury → Impression → Classic。75ms 防抖保留。`3eca2ea` 与本轮代码各交错运行三次，统计最后一次 Classic 请求发出到提交的时间：

| 版本 | 三次 / ms | 均值 / ms |
| --- | --- | ---: |
| `3eca2ea` | 526.3、505.7、521.8 | 517.9 |
| 本轮 | 202.1、210.4、204.0 | 205.5 |

旧版最后请求三次均重新创建代理，本轮三次均复用已完成代理，均值下降约 60%。这是取消期间的代理复用收益，不代表单次未取消解码更快，也不代表已经开始的 Native 绘制可被中断。

原始数据在 `build/performance/p0-rapid-{before,after}-paired-{1,2,3}/`。旧版哈希见[分层试验](layered-preview-performance.md)，本轮哈希同上。测试未显示窗口，未覆盖 GPU 上传或屏幕呈现。

## 正确性与回归

- 六模板照片输出的新旧原始 BGRA 哈希全部一致；重新生成的六张预设 PNG 与 `3eca2ea` 的文件字节一致。
- 601 × 419 非恒定测试图，RGB/RGBA × 8/16 位 × 无 ICC/LCMS test4 测试 ICC，在 Bury/Impression、默认模糊/1% 低模糊下共 32 组输出逐字节一致，覆盖透明、部分透明、降采样及全尺寸卷积路径。数据在 `build/performance/p0-pixels-*`，不用于性能结论。
- 新增独立标量参考测试覆盖 Cover 的四种格式、ICC、padding、透明度、非整数裁切、窄边及 256 KiB 预算回退；四组 Native 回归通过：Raster、Layered、Preview ABI、Color Compositor。
- 新增九项取消/代理回归及三项诊断回归。扩大后的托管回归共 376 项：372 通过、两项显式性能用例未运行、两项资产读取/模板另存失败；刷新生成资产并以正常本机权限单独复核，相关七项全部通过。新增首轮/快速切换两项显式性能入口也已运行通过。
- Debug 和 Release 托管构建均为零警告、零错误。诊断字段的父项包含子项，例如 `background_blur` 包含四个阶段、`source_place` 包含 `photo_prepare`；不可直接累加所有 Native 字段。

## 复测入口

先按[分层试验](layered-preview-performance.md#试用与复测)准备 Release 测试程序和 Native DLL，再执行：

```powershell
$env:PARERGON_PREVIEW_LAYERS = '0'
$env:PARERGON_PERFORMANCE_COLD_ONLY = '1'
$env:PARERGON_PERFORMANCE_PHOTO = (Resolve-Path assets/template-previews/_DSC6697.png).Path
$env:PARERGON_PERFORMANCE_OUTPUT = Join-Path (Resolve-Path build).Path 'performance/p0-recheck'
dotnet build/cmake/debug-tests/dotnet/bin/Parergon.TemplateContractTests/release/Parergon.TemplateContractTests.dll -method '*LayeredPreviewPerformanceTests.Measure_template_switching' -method '*LayeredPreviewPerformanceTests.Measure_rapid_template_switching' -explicit on -parallel none
```

首轮入口记录完整界面请求耗时及 Native 分项，口径与上表的直接绘制时间不同。移除 `PARERGON_PERFORMANCE_COLD_ONLY` 可恢复六轮重复切换测量。输出 JSON 保留参数、报告和二进制哈希；不按机器速度设置测试通过阈值。全部运行产物位于被忽略的 `build/`，不进入源码提交。

## 可见背景区域放大

此后增加了最终放大区域裁剪：只跳过必被不透明照片覆盖的内部，完整 Cover、降采样和两遍高斯卷积仍保持原样。跳过区域保留已经初始化的 Cover 像素，随后仍通过原来的照片放置与色彩合成流程覆盖。

- RGB 无圆角时，后续整块照片复制保证覆盖，可跳过完整照片矩形，包含缩放场景。
- RGB 有圆角且不缩放时，四边内缩 `ceil(radius) + 1` 后才允许跳过，保留抗锯齿、圆角和阴影相关区域。
- RGBA、缩放加圆角、没有安全内部的窄图继续完整放大。低强度全尺寸卷积路径没有最终放大，因此不受此优化影响。
- 没有新增配置或 ABI；完整和分层绘制均自动应用上述条件，ICC、位深、卷积及浮点累加顺序保持。

同一照片、元数据、长边 1536 代理和直接绘制口径，关闭分层缓存。新旧二进制交错各运行三个独立进程，每个进程仅绘制各模板一轮，均值如下。此处的“优化前”已经包含前面的 P0 采样计划优化；不能把不同批次的小幅波动当成回退或收益。

| 阶段 / ms | Bury 优化前 | Bury 优化后 | Impression 优化前 | Impression 优化后 |
| --- | ---: | ---: | ---: | ---: |
| 最终背景放大 | 57.5 | 14.0 | 69.3 | 26.1 |
| background_blur（含缩小、卷积、放大） | 104.3 | 60.3 | 111.9 | 67.9 |
| 整次绘制 | 550.5 | 506.4 | 626.8 | 578.2 |

最终放大分别减少约 76% / 62%，整次绘制分别减少约 8.0% / 7.8%。其他四个模板基本持平。照片准备与合成仍约 303–305ms，是当前更大的剩余开销。整次绘制不含代理创建、防抖和 UI 提交，也不代表 GPU 呈现时间。

原始结果在 `build/performance/roi-{before,after}-master-ab-{1,2,3}/results.json`，同一 `Parergon.dll` 为上文 `BA8C996C...`，Native SHA-256 为：

```text
ROI 前  3ACA82FD3BC1B02D5A23971F3F3420D4886C46CA39B1F6344597B8549A7613A4
ROI 后  E3056CDD021F84FBD06427D70B30CF8C5F82224D4ACA145D7AF8E09C89CDA7AC
```

六模板照片的新旧 BGRA 哈希全部一致；再次运行四格式、两种 ICC、默认/低模糊的 32 组对照均一致，数据在 `build/performance/roi-pixels-*`。新增 Native 回归用不走 ROI 的不透明 RGBA 路径精确对照 RGB 的可见背景和圆角结果；无圆角照片的内部以独立 Solid 场景的 RGB 复制结果对照。覆盖半像素/分数圆角、半径上限附近、非整数缩放、贴边、全画布覆盖、透明竖缝、padding 和源数据不变；没有放宽像素容差。两种参考场景按背景模式对齐结构底色绘制规则。

四组 Native 回归、14 项托管预览回归通过，完整边界场景更新后 Raster 回归再次通过。重新生成的六张预设 PNG 与 ROI 前逐字节一致。已通过标准 `parergon` 目标更新 `build/release`；本节算法不依赖分层缓存开启。
