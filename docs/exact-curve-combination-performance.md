# 精确曲线表与双线程的组合测量

测量日期：2026-10-20，Windows x64 Release、Intel Core i7-13700KF、MSVC 19.44.35228、仓库 LCMS 2.19.1。结果表明，在当前[有界双线程照片合成](parallel-composite-performance.md)之上，精确曲线表仍可减少首轮耗时：两方向同时启用时，完整 Native 绘制净减少约 23ms，照片放置阶段减少约 22ms。

本报告是曲线表接入产品前的实验快照：独立组合探针位于忽略目录中，**实验时产品仅接入双线程，未接入曲线表**。该实验没有改动产品源码或部署二进制，也没有重跑既有产品回归；当时的产品验证见并行合成报告。后续单独接入 source 表、共享只读数组及扩展回归见[源曲线表优化](source-curve-performance.md)，output 表仍属独立试验。本报告保留原测量数据，不改变此前[单独 ICC 组件测量](icc-conversion-performance.md)的历史结论。

## 测量口径

源为 `assets/template-previews/_DSC6697.png`，3135×2351，预先准备 1536×1152 代理。使用现有 Bury / Impression 两份 plan、母版声明的 sRGB v2.1 ICC、Relative Colorimetric / BPC，分层缓存关闭。共 24 个独立进程：2 模板 × 4 variant × 3 次，三轮变换 variant 顺序，降低固定顺序的影响。

每进程只测首次 Native 绘制一次，没有跨帧表缓存；两个 worker 各自重新建表，建表、线程和 worker 资源的初始化、释放均处于完整 Native wall 内。测量不含代理创建、Managed 组合构建 / 序列化、Avalonia 位图复制、防抖、UI 提交或 GPU 呈现，文件写入、像素比较及调用方随后释放输出 frame 也在计时外。

`baseline` 是同一探针中的当前双线程路径副本。只能在本报告内部比较各 variant；例如本轮 Impression 的 Native 314.52ms 不能与此前约 360ms 的 Managed 直接绘制结果相减，声称额外节省约 45ms。

## 实验路径

| variant | source→XYZ | destination→XYZ | XYZ→destination |
| --- | --- | --- | --- |
| baseline | 原 LCMS | 原 LCMS | 原 LCMS |
| source | 精确首段曲线表 | 原 LCMS | 原 LCMS |
| output | 原 LCMS | 原 LCMS | 精确末段采样曲线表 |
| both | 精确首段曲线表 | 原 LCMS | 精确末段采样曲线表 |

Source 只支持 RGB16 / RGBA16、严格 `cvst→matf` pipeline；每 RGB 通道覆盖全部 65536 个整数输入，保留原归一化、剩余矩阵和 XYZ formatter 的 double / float 顺序。Output 只支持 `matf→cvst` 且末段曲线 `nSegments=0`，保留原矩阵、formatter、量化器和浮点规则；不以近似 LUT 替换连续曲线。不支持的变换回退原 LCMS。

两个 worker 的 LCMS context / profile / transform / pipeline 仍独立。本轮没有共享可变 pipeline，也没有优化 destination→XYZ。逆向探针依赖当前 LCMS 私有量化器及内部布局，不能据此直接加入生产路径。

## 首轮结果

三独立进程算术均值与最小至最大值，单位 ms：

| 模板 | variant | Native wall 均值 | Native wall 范围 | source_place 均值 |
| --- | --- | ---: | ---: | ---: |
| Bury | baseline | 276.8999 | 274.6190–278.1577 | 79.4313 |
| Bury | source | 260.4582 | 259.0516–261.9090 | 63.6350 |
| Bury | output | 268.8764 | 266.8973–271.0498 | 72.4183 |
| Bury | both | 253.8134 | 252.5835–255.5926 | 56.7497 |
| Impression | baseline | 338.2232 | 334.4834–342.9802 | 79.7477 |
| Impression | source | 319.0291 | 318.3974–319.3985 | 63.7597 |
| Impression | output | 330.4117 | 324.2398–339.7654 | 72.0630 |
| Impression | both | 314.5213 | 311.5358–318.0673 | 57.5667 |

both 相对 baseline 的完整 Native 净收益为 Bury **23.0865ms / 8.34%**、Impression **23.7019ms / 7.01%**；`source_place` 分别减少 **22.6817ms / 28.55%**、**22.1810ms / 27.81%**。这些结果已扣除本次重新建表的成本，不依赖先前帧的预热表。

source 单独启用的照片放置收益约 15.8–16.0ms，output 约 7.0–7.7ms；both 是实际联合测量，不能把两个独立 variant 的完整 Native 收益直接相加。每组只有三个样本，尤其 Impression output 的完整 Native 范围较宽，结果不代表 P95 或其他照片与硬件。

## 建表和内存

| variant | Bury 建表合计 ms | Impression 建表合计 ms | 两 worker 表数组峰值 |
| --- | ---: | ---: | ---: |
| baseline | 0 | 0 | 0 |
| source | 2.0987 | 2.0396 | 1.5MiB |
| output | 1.4324 | 1.4024 | 1.5MiB |
| both | 3.4404 | 3.4934 | 3MiB |

每个方向每 worker 为 3×65536 个 float，即 768KiB；both 当前有两方向、两 worker，共 3MiB。表随 transform 创建，在合成结束释放，全部 24 轮的 `live_table_bytes_at_end=0`。表数组峰值不包含 LCMS 资源、pipeline 副本和原有 scratch，不能作为总内存增量。

本次各方向的 RGB 三通道表字节相同，事件中 `three_channels_byte_identical=true`；探针仍保留三张独立表，没有通道去重，也没有在两个 worker 间共享表。未来两个 worker 共享只读表数组时，both 理论上可降至每配置 1.5MiB，但尚未测量该实现及其建表收益。

## 像素验证与限制

`cold-manifest.json` 的 24 个完整 BGRA 哈希全部等于当前产品对应 golden，包括探针 baseline 与三个曲线 variant：

```text
Bury       E8187D8867333B6CD86C5ABF7DBFE0711AA8B7FD446F1353984A864774AD5FA2
Impression 0187D32DE4993A5282D6317C8308F3F5466F3837DAEA978C22F0C07D6BA7AA4B
```

本轮验证范围只有这张母版、实际 profile / intent 和两份 plan。此前单独组件实验包含 float 位对照，本次组合测量检查的是最终完整 BGRA，未重新穷举任意 ICC、所有 float 或新的矩阵组合，不能替代产品接入前的扩展回归。

## 建议与复测

建议先接入受 pipeline 守卫的 source 精确表，并在两个 worker 间共享**只读数组**，保留各自的 LCMS pipeline。之后再单独评估 output 表对私有量化器、LCMS 版本及浮点语义的耦合。不适用时继续回退原 LCMS。

若增加有界缓存，key 需要完整 ICC 身份并区分声明 profile 与新建默认 sRGB，包含 intent / BPC、格式、LCMS / pipeline 与浮点语义；设置内存预算和失效规则。共享或缓存能再节省多少建表时间尚未实测，不能叠加为收益承诺。

原始数据为 `build/performance/exact-curve-combination-{bury-frame,impression-frame}-{baseline,source,output,both}-{1,2,3}/results.json`；汇总、清单、源码、CMake 和 `run-cold.ps1` 均在 `build/exact-curve-combination-probe/`，不随新检出提供。已有探针可用新目录复测单进程，例如：

```powershell
& .\build\exact-curve-combination-probe\cmake\Release\exact_curve_combination.exe `
    assets/template-previews/_DSC6697.png `
    build/icc-conversion-probe/plans/master/bury-frame.json `
    build/performance/exact-curve-combination-recheck both 1
```

完整轮换顺序见 `run-cold.ps1`；脚本拒绝已存在目录，复测应改用新输出标签。探针 SHA-256：`88AA2B3B38AC757C5E485C10B3F411D66CCB254DA77E3A2B3CFC256238DEBDF4`。实验时产品 Native 为 `4D81A17A...FBEDC35`、Managed 为 `5559AC0A...870709EA`，完整身份见并行合成报告；后续接入版本的身份见源曲线表优化报告。
