# 第四阶段：退役旧模板执行链

实施日期：2026-11-02。第三阶段已先整理为提交 `e219a3d`（解除 Gallery 对旧 MainViewModel 的依赖）。本阶段按[迁移计划](../legacy-retirement-plan.md)和[执行链清单](pipeline-assets-inventory.md)实施；第一阶段清单与第三阶段测试记录继续保留原调查、原执行时的事实。

## 1. 唯一执行链与保留能力

```text
Gallery / Studio
  -> v8 snapshot / Gallery 实例
  -> TemplateDefinitionEvaluator / TemplatePreviewService
  -> ContainerNativePlanBuilder / ContainerNativeRenderer

render / native-review-request
  -> V8TemplateFileRenderService（必需依赖）
  -> 正式 definition 8 + sibling capabilities 2
  -> 同一容器物理计划与 Native 绘制

generate-template-previews
  -> 全批 v8 entry / definition / capabilities 校验
  -> 现有 GenerateV8 实现、样图归一化及同一容器物理计划
  -> library-previews.json / 已登记 PNG
```

旧模板加载器、旧覆盖和有效模板模型、旧能力/编辑事务、InfoBar 布局生成器、旧预览调度与动态模板卡片缓存退出应用源码和编译。没有把它们移到测试项目、第二命名空间或兼容宿主继续执行；三个命令仍然保留，不能通过删除命令宣称统一完成。

继续复用图像加载、EXIF 与元数据覆盖、缩略图、字体/Logo/Icon 注册表、容器布局、Native 序列化、proxy/frame、文字与图片绘制、方向/ICC、输出命名及导出结果。没有修改 C++ 核心、Native ABI、模板定义 schema 或现有容器渲染算法。

## 2. 源文件与混合声明处置

第一阶段动作表中 P-D1 至 P-D4 共 **120 个源文件**已逐项删除，未扩展为目录删除：

| 范围 | 文件数 | 已退出内容 |
| --- | --- | --- |
| P-D1 | 44 | 旧 v5/v6/v7 加载/序列化、旧用户库、WatermarkTemplate / EffectiveTemplate / RuntimeTemplateOverrides / FontSpec 等模型 |
| P-D2 | 39 | 旧能力解析器、Watermark 编辑事务、旧编辑会话及实例模型 |
| P-D3 | 28 | 旧布局、InfoBar 计划、旧 Native 请求封装、旧调度与导出输入链 |
| P-D4 | 9 | 旧动态模板卡片请求、渲染器及 LRU 缓存 |

精确路径仍见 [file-actions.csv](file-actions.csv) 的 P-D1–P-D4；本轮实际集合及基线 Git blob 记录在本机 `build/legacy-retirement-phase4/deletion-inventory.json`。

混合文件原地收敛，没有批量重命名或移动：

- `TemplateEnums.cs` 保留 CanvasSide、FrameSideType、OverlayAnchor、AssetKind 和配置仍用的 MissingMetadataBehavior；旧布局专用枚举退出。留在原命名空间的几何/协议原语不构成旧模板执行器。
- `BackgroundSettings.cs` 仅保留配置和 Studio 新建模板需要的 BackgroundMode / TemplateBackgroundSettings。旧有效 BackgroundSettings 及无生产消费者的 NormalizedIntensity 退出。
- `ExportJob.cs` 移除依赖 EffectiveTemplate 的旧输入，仅保留 ExportProgress / ExportFailure / ExportResult，正式导出结果不受影响。
- 字体提示删除旧 FontSpec 重载，保留第三阶段已经接入的 resolved plan request。计时接口用源尺寸及 proxy level 记录诊断，不再接受旧 PreviewRenderRequest。
- DI 移除旧加载、能力、事务、布局、调度、卡片缓存、旧导出服务及 BuiltInTemplateDefaults 工厂；仍能解析两个正式工作区和三个工具。

settings 的字段、读取、容错备份、语言、型号符号设置与 Studio 默认值捕获继续保留。没有借清理旧默认值工厂瘦身或重写用户设置，也没有读取、转换、删除旧用户模板文件。

## 3. 工具行为及缓存边界

| 入口 | 当前行为与保持的限制 |
| --- | --- |
| render | 仅通过正式 serializer 加载 v8 定义及 sibling capabilities；JPEG、质量、有效 PPI、方向和原图/输出不覆盖规则保留 |
| native-review-request | 同一物理计划；PNG/JPEG 请求、PPI 和路径校验保留。请求先写同目录临时文件再无覆盖发布，失败不发布部分目标。standalone Native review 仍不支持非 null/1 的 EXIF 方向，明确提示使用 render |
| generate-template-previews | 只执行既有 v8 生成主体；先捕获并验证全批，再写图片、最后发布清单；非 force 可复用，force 真实重绘；thumbnailId、登记尺寸、样图元数据及布局参考尺寸保持 |
| 固定卡片 registry | 默认只读正式 library-previews.json，接受 v4 catalog；移除旧请求键匹配、动态请求入口及隐式旧清单合并；返回位图仍由调用者持有与释放 |
| CMake 生成/暂存 | 缓存命中之前也检查所有模板为 v8，并具有 entry/capabilities 和有效唯一身份；旧、混合或不完整目录不能靠已完成缓存绕过校验。实际存在的正式 catalog 优先，通用 sources.json 配置也能找到新生成的正式输出 |

SourceMap 的 1/2/3/4 是照片来源配置版本，独立于模板定义格式。现有 `--source`、`--source-manifest`、`--source-map`、`--exiftool` 的有效 v8 用法保留；没有把原图/sidecar 导入误当作旧模板解释器删除。v1 只读导入到独立输出目录，禁止原位生成或 Stage 覆盖作者配置；v2 及以上的既有原位更新继续保留 authored 字段。JSON/UTF-8 解码和 IO 失败保留文件路径上下文，schema 诊断仍来自正式 serializer。

旧 flat PNG/catalog 尚留在源码和既有双清单发布合同中，待第五阶段按资产清单清理。此阶段没有偷偷放宽旧清单的打包校验：PackageCommon 的旧清单校验改为显式文件参数，正式库另行校验；它们不再让应用加载旧模板或运行旧布局。

## 4. 测试处置与验证

本轮逐文件处置见 [phase-four-test-disposition.csv](phase-four-test-disposition.csv)。退出旧编译类型会使旧模型专属测试无法继续执行，因此本阶段同步处理必需的测试依赖；第五阶段仍负责剩余历史资源、文档和测试体系收敛。

条件退役清单的 **62 份旧执行链测试/辅助源码**已由根代理审阅后逐文件删除，其中包括 3 份没有测试声明的历史对照 fixture。它们验证旧模型、旧布局、旧事务、旧动态卡片或实时调用旧引擎的像素对照，不要求新设计继续遵守旧对象图和旧像素结果。源码声明数及具体方法以本轮 CSV 为准；不等于展开后的运行用例数。

混合测试保留真实产品和共享语义：输出/命名/取消、元数据/ExifTool/格式化、字体测量与回退、Native 像素/分层/诊断、计时、固定卡片所有权及工具路径保护。它们改用 v8 snapshot、正式物理计划和仍保留的 Native API，没有将旧布局实现复制进测试。旧宿主的无用偏好注册也从正式工作区 fixture 移除。

第三阶段完整扫描曾发现的 55 项既有失败仍有原始记录；随旧执行合同退出的项目按本轮清单说明，不能称为修复了旧算法。共享资源断言如仍失败，另列基线证据，不以删除无关用例消除结果。

最终命令、数量、文件与报告 SHA-256 见 [phase-four-summary.json](phase-four-summary.json)，本机原始记录位于 Git 忽略的 `build/legacy-retirement-phase4/`。测试处置表共 103 份源码：62 份退役、41 份保留/迁移/新增；前者 553 个声明，后者当前 248 个声明。混合文件的旧语义退出、重命名与新增承接均在 CSV 单独标明。

| 检查 | 最终结果 | 本机报告 |
| --- | --- | --- |
| 完整 Debug 应用组装 | 最后数据保护修正后通过，退出码 0 | full-build-guard.log |
| Debug / Release 测试构建 | 均通过，0 错误；Release 显式基准分支也完成编译 | tests-build-final-guard.log、release-build-guard.log |
| Native 像素、分层缓存与诊断 | 11 项全部通过；其后仅修改生成器 IO 保护和测试夹具，物理管线、辅助方法及这两类源码未再改动 | focus-results.xml 中两个明确的 Native 测试类 |
| 其余完整托管库 | 1498 项：1491 通过、3 失败、1 跳过、3 未运行；750.518 s。包含一项随后修正的 v1 原位保护失败 | remaining-results.xml |
| 最后源映射修正 | 2 项全部通过，退出码 0；替换上一批同一 Theory 的两个旧结果 | source-map-final-results.xml |
| 分批完整覆盖 | **1509 项：1503 通过、2 项既有失败、1 跳过、3 个显式基准未运行、0 错误**；907 个当前发现的方法均有对应结果，无漏项 | validation-coverage.json |
| 打包/缓存/路径边界 | 完整 PackageStaging 包装通过；含 24 次旧/混合/不完整库缓存拒绝、新 v1 规范路径别名保护及独立目录成功 | source-protection-package-final.log |
| 删除与依赖静态审计 | 18 项通过；没有额外应用源码删除、生产副本或 Native/资产/schema/settings/依赖改动 | static-checks.json |
| 工作区布局 | 本轮新生成的 12 张中英文 Gallery / 候选预览 / Studio 截图与第三阶段逐字节相同，覆盖 1280×800、980×620 | screenshots/、screenshot-comparison.json |

完整覆盖按不相交的 Native 类、其余类，以及最后替换的两项源映射结果核对，没有将首轮已重复执行的其它成功用例累加。参数化用例以实际 XML 展开结果计数；发现清单另核对 907 个方法。它是分批验证汇总，不是一份单次全绿报告。

两项保留失败为 LogoRegistryTests 的 Sony 形状数量和自动选择预期，和阶段二独立基线一致；这两个方法体相对第三阶段提交未改。此前 55 项既有失败中，53 项随明确退役的旧执行合同退出，另 2 项继续保留，逐项对应见 `prior-failure-disposition.json`。不能把退役旧合同称为修复了旧布局，也没有通过改 Sony 预期消除共享失败。

首轮迁移回归保留诊断记录，修正了旧缩略图名称/ID 假设、非法样图比例、无实际 camera.model 绑定的格式化夹具，以及 ImmutableArray 引用判等。实际安全问题另行修复：Windows 混合分隔符路径比较现在先规范化，真实源文件碰撞在读取元数据和写入前拒绝；v1 原位写入会丢失作者字段，现由 managed 生成和 CMake Stage 两个入口提前拒绝，独立导入仍可用。没有降低像素、路径保护或源字节不变的断言。

独立进程 worker 在普通测试入口跳过，由跨进程库测试调用；三项性能基准是 Explicit，本轮只构建 Debug / Release，没有运行基准。构建保留 NU1900 审计源网络告警和 CMake 宿主的 CS1668 LIB 搜索路径告警。未执行 Release/self-contained 发布、真实安装器、完整 Native/Python 测试库或跨平台实机验收；截图是实际控件的离屏渲染。

当前源码的完整分批复测可从仓库根目录执行（需既有实拍集、ExifTool 和匹配 Native DLL）：

```powershell
cmake --build --preset debug --target parergon
dotnet build tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj --no-restore --nologo -v:minimal
dotnet build tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj -c Release --no-restore --nologo -v:minimal
Copy-Item -LiteralPath build/debug/watermark_renderer.dll,build/debug/watermark_text_measurement.dll -Destination build/bin/Parergon.TemplateContractTests/debug

$phase4Dll = 'build/bin/Parergon.TemplateContractTests/debug/Parergon.TemplateContractTests.dll'
& dotnet $phase4Dll -noLogo -parallel none -class Parergon.TemplateContractTests.LayeredPreviewRenderingTests -class Parergon.TemplateContractTests.NativePreviewDiagnosticsTests -xml build/legacy-retirement-phase4/native-recheck.xml
& dotnet $phase4Dll -noLogo -parallel none -class- Parergon.TemplateContractTests.LayeredPreviewRenderingTests -class- Parergon.TemplateContractTests.NativePreviewDiagnosticsTests -xml build/legacy-retirement-phase4/remaining-recheck.xml
```

当前代码重新执行第二批时已包含最终源映射保护；两个 Sony 既有断言仍预期报告失败。CMake 包装检查的独立执行方式及本轮数据路径记录在机器摘要与原始日志中。

## 5. 完成标准与后续边界

第四阶段完成标准已满足：应用和三个工具不再解释旧模板格式；旧加载、覆盖、编辑事务、布局和调度类型不再编译进应用；无用 DI 注册已移除。真实共享能力、正式工作区及唯一 v8 物理计划有上述构建、行为、像素和架构回归承接。仍保留的通用颜色、几何、协议枚举、默认配置声明和导出结果已逐项区分，不属于旧执行链残留。

第五阶段继续整理旧 flat 预览、历史 JSON、双清单打包要求及文档。第六阶段承担干净发布、安装器、完整桌面交互及跨平台验收。项目恢复、完整 Gallery 字段撤销/重做、跨照片字段 UI、视觉尺寸保持的单位换算、输出 PPI 元数据和大图预算等既有待办没有因旧引擎退出而自动完成。

本阶段实施改动尚未提交。用户照片、设置、个人字体/Logo 和旧用户模板目录均未清理。
