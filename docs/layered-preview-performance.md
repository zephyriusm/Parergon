# 分层预览试验：基底缓存

测量日期：2026-10-19，Windows x64、.NET 10.0.10，托管和 Native 均为 Release。实现是默认关闭的试验路径。

## 本轮结果

缓存可以明显降低模糊背景模板的重复切换和内容编辑开销。首次进入模板仍需要绘制基底；本轮没有解决首次绘制、冷代理重复创建和过期 Native 绘制占用队列的问题。

同一版程序分别关闭/开启 `PARERGON_PREVIEW_LAYERS`，运行实际 Avalonia UI 线程、`MainViewModel.SetActiveTemplate` 和预览调度器。每种模式在两张素材上各切换六轮，共 72 次；下表为第二至第六轮的均值，每格五次。视口固定为 1100 × 800、Fit、缩放 1.0，型号符号化关闭，测试元数据固定。75ms 防抖保留在总耗时内。程序不显示窗口，未测屏幕呈现、GPU 上传或实际窗口帧率。

3135 × 2351 照片，代理长边 1536，单位毫秒：

| 模板 | 完整绘制总耗时 | 基底缓存总耗时 | 完整 Native | 缓存 Native |
| --- | ---: | ---: | ---: | ---: |
| Minimal | 142.3 | 129.5 | 58.3 | 45.3 |
| Classic Camera | 172.2 | 161.2 | 82.3 | 69.1 |
| Bury Frame | 680.4 | 150.1 | 588.9 | 64.4 |
| Card Frame | 160.1 | 149.1 | 72.4 | 60.1 |
| Impression Frame | 748.5 | 188.0 | 651.7 | 95.1 |
| Overlay Frame | 148.9 | 148.2 | 61.7 | 59.1 |

Bury Frame 和 Impression Frame 的重复切换总耗时分别下降约 78% 和 75%。普通照片的简单模板收益较小，Overlay Frame 在本轮基本没有收益。首次进入模糊模板仍约 0.7 秒，单次冷样本不能用于判断小幅回退或提升。

2500 × 2500 方形 RGBA 测试素材，代理长边 1024：

| 模板 | 完整绘制总耗时 | 基底缓存总耗时 |
| --- | ---: | ---: |
| Minimal | 296.7 | 88.5 |
| Classic Camera | 303.8 | 99.8 |
| Bury Frame | 546.3 | 93.5 |
| Card Frame | 300.0 | 95.4 |
| Impression Frame | 574.3 | 111.2 |
| Overlay Frame | 296.6 | 101.5 |

该素材也复用了较昂贵的透明源图合成，不能把它与照片的差异只归因于尺寸。

每次预览提交后采样，两种模式的进程私有内存最高值约为 277.7 / 352.0 MiB。照片的六个基底实际保留 74.36 MiB，方形素材保留 28.86 MiB。进程采样包含字体、解码及其他缓冲，未测绘制期间的瞬时峰值；缓存上限约束的是保留的基底像素，不是整个进程的内存。

配对切换测量构建 SHA-256：

```text
Parergon.dll           C5D73BBBE625DF2A5AF1EECB45774E4C870FB82E25FB2474E7F2D5EACB945512
watermark_renderer.dll 3B672B0C2DC8A120FFC870B51CD21B98E0EDA276A114D69E3806066462932D51
```

本地原始数据保留在 `build/performance/layered-ab-full-20261019/` 和 `layered-ab-cache-20261019/`，包含逐次计时、CPU 时间、进程内存及基底缓存统计；这些运行产物不进入版本控制。

## 编辑与诊断开销

另用显式性能测试测量同一张照片、六个模板的原始状态、EXIF 编辑、字号放大 1.5 倍和圆角改为 24 四种场景；每种场景组合两种绘制模式、诊断开/关，各重复三次，共 288 次。源代理已准备，计时包含构建布局、序列化、Native 绘制和 Avalonia 位图复制，不含防抖及 UI 提交。下表取诊断开启时第二、三次的均值，单位毫秒：

| 场景 | Bury 完整 | Bury 缓存 | Impression 完整 | Impression 缓存 |
| --- | ---: | ---: | ---: | ---: |
| 原始状态重复绘制 | 604.4 | 69.2 | 670.2 | 106.1 |
| EXIF 修改 | 598.1 | 69.3 | 668.1 | 105.2 |
| 字号放大 | 604.9 | 71.0 | 692.0 | 115.5 |
| 圆角修改后重复绘制 | 599.7 | 69.5 | 667.6 | 104.9 |

所有模板的首次 EXIF 修改均命中基底。Impression 的字号修改改变了内容自适应边框尺寸，所以第一次正确失效，耗时约 696ms；其后可复用新基底。其他五个模板本次字号变化没有改变基底几何。圆角修改第一次均失效，表中的收益属于重复使用已生成的新圆角基底。

EXIF 编辑时，Bury 的进程 CPU 时间约从 578ms 降到 63ms，Impression 约从 672ms 降到 102ms。短操作的进程 CPU 计数分辨率有限，这些值仅作方向性观察。

将每个模板/场景的稳定轮次分别比较诊断开/关，共 24 对：缓存路径的耗时差中位数约 +0.40ms（约 +0.53%），完整路径约 0ms；单组波动约 -6 至 +6ms。这里诊断使用内存记录，未覆盖磁盘日志写入和系统繁忙时的开销，不能据此声称诊断完全没有成本。

本地数据：`build/performance/layered-render-edits-20261019/render-edits-*.json`。该轮托管测试构建的 `Parergon.dll` 哈希为 `27D6A8DF0CB982C3E6373D07096545332C536309FF417A55AF4D91F9535ADEEC`，Native 哈希同上。

## 缓存边界与正确性

- 每个不可变的源代理拥有自己的 LRU，最多六个基底、128 MiB 基底像素。代理释放时缓存一起释放，切换照片或代理档位不会复用另一份源资源的基底。过大的单个基底直接绕过缓存。
- 基底包括背景、照片放缩和圆角、结构边框及阴影，保持源 ICC 和 8/16 位像素格式。每次从基底复制独立画布，再通过现有 Native 渲染器绘制文字、Logo、连接符和装饰线，最终仍返回完整预览位图。
- 键包含画布和照片矩形、四边类型/位置/颜色及 InfoBar 背景、背景模式/模糊/阴影、照片圆角。完整键逐字段比较，不依赖型号、模板 ID、对象地址或有碰撞风险的短哈希。
- 文本、字体、前景色、自动取色调色板和悬浮内容位置不直接进入基底键。Managed 仍先解析实际布局，内容引起的边框尺寸变化自然使基底失效。文字与自动前景色每次重新绘制，不缓存旧 EXIF 成品。
- 此步骤复用现有照片和编辑元数据快照，不写原始 EXIF，也没有新增跨重启的元数据持久化。

新增八项托管用例验证六个模板的冷/热缓存与 EXIF 修改逐字节一致、代理隔离、统计 ABI，以及界面合成限制。新增 Native 用例覆盖 RGB/RGBA × 8/16 位 × 默认色彩/ProPhoto ICC，包含源像素不变、文字/字号/颜色变化、圆角/背景/尺寸失效、悬浮位置、无效内容、LRU 内存/条数淘汰和并发调用。既有完整绘制、预览 ABI、色彩合成测试也已通过。默认关闭样机时，本轮重新生成的六张预设 PNG 与优化前版本字节一致。

扩大后的 240 项托管回归有 239 项通过。`AutoForegroundTests.Default_logo_connectors_join_the_automatic_group_and_decorative_dividers_keep_their_color(bury_frame)` 假定模板根级 Items 列表含一个旧式 Connector，当前根级列表没有该项。换用优化前构建 `49D53B6E...`（完整哈希见[基线](template-switch-performance.md)）仍复现该失败；本轮没有改动该模板和测试。配置保存及模板另存的文件权限失败在正常本机权限复核时通过。

## 为什么暂不直接使用界面透明叠层

已用应用实际 Avalonia/Skia 设置做离屏验证：黑底上覆盖 alpha=128 的白层，界面输出约 128，现有 Native 线性光合成输出约 188。抗锯齿文字、透明 Logo、圆角边缘都会受这种差异影响。直接上传透明层的方案没有通过颜色一致性门槛，因此本轮没有将其作为可替换路径，也没有宣称 GPU 上传或界面拼接已经更快。

后续可继续比较保留线性光色彩规则的界面合成、原生预合成局部补丁，以及缩放照片/背景各自的更细粒度缓存。当前路径仍每次进行完整颜色输出转换和位图复制。照片上 Native 总耗时减去基底/内容计时后，仍有约 40–60ms；这部分包含契约解析、颜色输出转换及打包，值得继续单独测量。

## 试用与复测

应用启动前设置 `PARERGON_PREVIEW_LAYERS=1` 启用样机；不设置或设为 `0` 走原有完整绘制。可同时设置 `PARERGON_PREVIEW_TIMINGS=1`，日志会增加 `Layers` 字段，记录是否命中、缓存像素字节数、条数及基底/内容绘制时间。默认仍关闭两项开关。

性能用例均为 xUnit 显式用例，普通测试不会自动跑耗时测量。Windows 下先准备现有依赖，然后：

```powershell
cmake --preset release
cmake --build build/cmake/release --config Release --target watermark_renderer watermark_text_measurement -- /nr:false /m:1
dotnet build tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj --configuration Release --artifacts-path build/cmake/debug-tests/dotnet --disable-build-servers -p:UseSharedCompilation=false -nodeReuse:false

$layerTestDir = 'build/cmake/debug-tests/dotnet/bin/Parergon.TemplateContractTests/release'
Copy-Item build/cmake/release/native/watermark_core/Release/watermark_renderer.dll $layerTestDir
Copy-Item build/cmake/release/native/watermark_core/Release/watermark_text_measurement.dll $layerTestDir
$env:PARERGON_PERFORMANCE_PHOTO = (Resolve-Path assets/template-previews/_DSC6697.png).Path
$env:PARERGON_PERFORMANCE_OUTPUT = Join-Path (Resolve-Path build).Path 'performance/layered-recheck'

$env:PARERGON_PREVIEW_LAYERS = '0'
dotnet "$layerTestDir/Parergon.TemplateContractTests.dll" -method '*LayeredPreviewPerformanceTests.Measure_template_switching' -explicit on -parallel none
$env:PARERGON_PREVIEW_LAYERS = '1'
dotnet "$layerTestDir/Parergon.TemplateContractTests.dll" -method '*LayeredPreviewPerformanceTests.Measure_template_switching' -explicit on -parallel none
dotnet "$layerTestDir/Parergon.TemplateContractTests.dll" -method '*LayeredPreviewPerformanceTests.Measure_full_and_layered_preview_edits' -explicit on -parallel none
$env:PARERGON_PREVIEW_LAYERS = '0'
```

切换用例使用同一张指定照片切六轮；编辑用例主动配对完整/缓存两种渲染器，不依赖环境开关。结果写入带唯一文件名的 JSON，不覆盖已有测量。复测结果会受素材、字体缓存、系统负载和测试元数据影响；本轮样本量用于方案比较，不作为 P95 或跨设备性能承诺。
