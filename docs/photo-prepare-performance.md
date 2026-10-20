# 同尺寸圆角照片准备优化

测量日期：2026-10-20，Windows x64、Managed / Native Release。优化前为 `e6ae6e5`，已包含[按行分类 alpha 的照片合成优化](alpha-composite-performance.md)。本轮只优化 `source_place` 内的 `photo_prepare`，分层缓存关闭（`PARERGON_PREVIEW_LAYERS=0`）。

## 实现与边界

RGB8 / RGB16 照片的目标尺寸与源像素完全相同、且圆角半径大于 0 时，按行把原 RGB 字节扩展为 RGBA，先补满 alpha，再只在四角 `ceil(radius) + 1` 的保守窗口中计算遮罩。沿用原距离函数、覆盖率和 `std::round` 量化；重叠窗口合并，兼容 1×1、窄图、分数半径及最大允许半径。16 位样本通过 `memcpy` 处理，允许源行带奇数 padding。

这省去整张照片的通用采样、预乘 / 反预乘和圆角距离计算。源像素、位深、源格式和 ICC 数据保留，之后的线性 CIE XYZ 合成与输出转换继续执行。RGBA 或需要缩放的照片仍走通用准备路径。RGB 同尺寸且无圆角时，原本就绕过 `photo_prepare`，因此其他模板基本持平。

优化默认生效，不增加配置、缓存或并行任务，不改变背景可见区域、诊断 ABI 或色彩管理规则。

## 首轮直接绘制结果

源为 `assets/template-previews/_DSC6697.png`，3135×2351，准备好的代理为 1536×1152，固定 Nikon 测试元数据和项目默认配置。新旧二进制在独立短进程中交错运行三组，每组首次依次绘制六模板；表中为三次算术均值，单位毫秒。

总耗时包含布局构建、序列化、Native 绘制及 Avalonia 位图复制，**不含代理创建、防抖、UI 请求提交和 GPU / 屏幕呈现**。诊断开、关分别测量，不能用两组的小幅差异推断精确计时开销。

| 模板 | 诊断开启：前 | 诊断开启：后 | 诊断关闭：前 | 诊断关闭：后 |
| --- | ---: | ---: | ---: | ---: |
| Minimal | 109.55 | 109.98 | 107.82 | 107.44 |
| Classic Camera | 148.82 | 149.59 | 149.28 | 148.70 |
| Bury Frame | 433.94 | 353.34 | 434.77 | 352.10 |
| Card Frame | 77.85 | 77.27 | 75.66 | 76.08 |
| Impression Frame | 509.83 | 429.81 | 506.16 | 424.56 |
| Overlay Frame | 70.71 | 71.16 | 69.63 | 69.81 |

诊断开启时，Bury / Impression 分别减少 80.60 / 80.02ms，即 18.57% / 15.69%；关闭诊断时分别减少 82.66 / 81.60ms，即 19.01% / 16.12%。其余模板变化小于 1%。这是本机三个样本的首轮结果，不代表所有照片、硬件或 P95 延迟。

## source_place 分项

诊断开启的三次均值，单位毫秒。`source_place` 包含 `photo_prepare` 和随后合成，不能把父阶段与子项重复相加。

| 阶段 | Bury 前 | Bury 后 | Impression 前 | Impression 后 |
| --- | ---: | ---: | ---: | ---: |
| source_place | 229.293 | 149.282 | 228.918 | 149.035 |
| photo_prepare | 85.001 | 4.462 | 85.506 | 4.390 |
| PhotoComposite.source_to_xyz | 67.438 | 67.596 | 67.013 | 67.502 |
| PhotoComposite.destination_to_xyz | 2.112 | 2.108 | 2.072 | 2.156 |
| PhotoComposite.from_xyz | 70.039 | 70.373 | 69.640 | 70.305 |
| 三项转换合计 | 139.589 | 140.077 | 138.726 | 139.962 |

照片准备从约 85ms 降至 4.4ms，减少约 80–81ms、94.75% / 94.87%；`source_place` 减少约 34.9%。这验证了此前约 84ms 的照片准备热点确有可消除工作，并非能把整个照片放置阶段省掉。

后续三项颜色转换合计变化小于 1%，仍是剩余主要耗时。两模板每次优化前后的行分类均为 1116 行全不透明、0 行全透明、36 行混合，共 1152 行。16 位变换阶段还包含对齐暂存复制，不能将表中转换耗时全部解读为纯 ICC 计算。

## 正确性与验证

- 四组 Native 回归通过：Raster、Layered、Preview ABI、Color Compositor。
- 新增 216 组独立原通用准备算法参考对照：196 组 RGB8 / RGB16 同尺寸圆角，20 组 RGBA / 缩放回退。覆盖无 ICC / 声明 ICC、1×1 与窄图、半像素 / 分数 / 接近整数 / 最大半径、奇数 padding、黑色 / 近零 / 最大样本，并检查源存储和 profile 保留；输出逐字节一致。
- 14 项托管预览回归通过。
- 带诊断六模板三组共 18 对、关闭诊断另 18 对 BGRA 像素哈希和尺寸全部一致。
- 8 个 PNG 格式 / profile 素材 × 默认 / 1% 模糊 × Bury / Impression 共 32 组像素矩阵全部一致，清单为 `build/photo-prepare-probe/pixel-matrix-manifest.json`。
- 标准 `parergon` Release 构建成功并部署至 `build/release`；六张预设 PNG 与 `build/photo-prepare-probe/before-preview-hashes.json` 逐文件字节哈希一致。构建报告两条 `CS1668` 警告，指向 `LIB` 环境中的无效 `lib\um\x64` 路径；本轮 Native 代码编译无警告。
- 正式首轮与快速切换两项显式性能入口通过，输出为 `build/performance/photo-prepare-official-recheck/`，TRX 为 `build/cmake/debug-tests/test-results/photo-prepare-performance.trx`。最终 `build/release` 配套托管 / Native 二进制另行复核六模板，像素全部一致，输出为 `build/performance/photo-prepare-final-build-verify/`。

## 原始数据与构建身份

以下本地测量产物在忽略的 `build/` 中，不作为源码资产提交：

- 诊断开启：`build/performance/photo-prepare-{before,after}-master-ab-{1,2,3}/results.json`。
- 诊断关闭：`build/performance/photo-prepare-{before,after}-no-diag-ab-{1,2,3}/results.json`。
- 基线二进制及源快照：`build/photo-prepare-probe/before-e6ae6e5/`；优化后 Native：`build/photo-prepare-probe/after/`。

直接绘制测量的 SHA-256：

```text
Parergon.dll          95F0C58A7BD4B31564FFA6009C11D3B66AF1492A5050055818A9D8135A2DC8A6
优化前 Native         1FEDFD8F987F41F2D49C0F7842C3B3FB72E84762E896539B16F915FF4317315D
优化后 Native         C97CBE5674BFB367BC714D91DE6E3072B16623ACC37A31C746666A59A398174C
```

最终标准 Release 构建的 SHA-256 单独记录如下；上表直接绘制测量始终使用实验托管二进制，不与最终构建身份混用：

```text
Parergon.dll          195B983C95F89CA04DF0C969031B0ADC6F0D64E7E5FCB6826A864E279889C593
watermark_renderer.dll C97CBE5674BFB367BC714D91DE6E3072B16623ACC37A31C746666A59A398174C
```

Native 回归与正式首轮 / 快速切换显式入口沿用[照片合成报告的复测入口](alpha-composite-performance.md#复测入口)。比较二进制时应隔离运行目录、交错测量并保留构建身份；真实界面调度入口包含防抖和 UI 提交，不能与本文直接绘制表格混用。
