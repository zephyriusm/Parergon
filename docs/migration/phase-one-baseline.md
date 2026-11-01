# 第一阶段验证基线

日期：2026-11-01。代码基线：1c4bfcbb5c964fc06e76aeb6a84ffa53b3cb7e50。本轮只新增调查文档与 README 索引，未修改生产代码、模板、现存测试或构建规则。以下报告位于被 Git 忽略的 build/legacy-retirement-baseline/；版本库保留本摘要和复测命令，不能把本机报告视为随检出交付的文件。

## 1. 环境与输入

| 项目 | 当前实测 |
| --- | --- |
| 主机 | Windows x64；本轮不代表 Linux/macOS 实机通过 |
| .NET | 实际 SDK 10.0.302；global.json 要求 10.0.100 并允许 latestFeature |
| CMake | 4.4.0；使用现有 debug 预设和本机 MSVC 工具链 |
| 随包模板 | templates/ 七套目录、21 个 JSON，definition 格式 8、capabilities 格式 2；entry 身份未改 |
| 实拍素材 | 本机 tests/TestsPhotos/ 有 6 个文件；该目录不随 Git 检出提供 |
| Native | 本轮从完整 Debug 构建得到 watermark_renderer.dll 和 watermark_text_measurement.dll；复制同一份 DLL 到直接构建的测试输出后运行 |
| 元数据工具 | 测试使用现有随包 Windows ExifTool 部署，在可正常执行本机工具的环境运行 |
| 应用输出 | build/debug/templates-v8 与 fixtures/legacy_templates 均不存在；旧 flat 预览 catalog 仍存在，已记录为阶段五清理对象 |

inventory.json 记录上述输入、7 套模板的 entry 与 JSON SHA-256、Native DLL SHA-256 和调查时的源码修订。不要用“模板目录已合并”推断所有旧代码/资产已退出发布。

## 2. 本轮执行与结果

| 检查 | 当前结果 | 本机报告 |
| --- | --- | --- |
| 完整 Debug 应用构建 | 通过，退出码 0 | app-build.log |
| 托管测试项目构建 | 通过，0 错误，2 个 NU1900 警告 | tests-build.log |
| Gallery / Studio / 工作区 / v8 库与工具 / 部分共享照片链筛选回归 | 587 项：586 通过、0 失败、1 跳过，0 错误/未运行；728.231 秒，退出码 0 | managed-results.xml、managed-tests.log、class-filters.json |
| CMake 打包暂存契约 | 通过，退出码 0 | packaging.log |
| 文件/测试清单静态核对 | 195 个候选路径唯一且存在；测试 CSV 覆盖全部 193 个已跟踪 C# 源文件 | static-checks.json；最终检查记录见文末 |
| 自动布局截图 | 本轮布局用例重新生成中英文、1280×800 和 980×620 的 Gallery / 候选预览 / Studio 截图 | screenshots/ 中 12 张工作区截图 |

NU1900 表示无法联网读取 NuGet 漏洞审计源，本轮编译成功；不将该告警当作源码错误。打包检查验证 Windows/macOS 的部署与清单规则，其中 macOS 签名只核对录制命令，没有运行 codesign，也没有生成/安装完整安装包。

唯一跳过项是 TemplateLibraryProcessWorkerTests.Run_isolated_store_operation，原因是它仅由跨进程库测试以子进程模式启动；直接 runner 不单独执行。该跳过不能计为通过，也不意味着跨进程测试整体未运行。XML 的 assembly 汇总和源报告 SHA-256 另存于 [baseline-summary.json](baseline-summary.json)。

本轮查看了中文版 1280×800 的 Gallery 和 Studio 两张渲染截图，作为当前视觉基线；它们反映现有新界面，并不表示尚未补齐的字体/颜色等编辑能力已经可用。截图由现有控件测试离屏渲染，不替代鼠标、焦点、拖拽、原生标题栏和跨平台桌面手工验收。

## 3. 可复现命令

以下从仓库根目录在 Windows PowerShell 执行；输出目录可改为新的独立 build 子目录。先进行完整构建，再构建托管测试并部署匹配的 Native DLL。正常 CMake 测试工作流会自动准备 Native，本轮为明确筛选范围使用直接 runner。

~~~powershell
New-Item -ItemType Directory -Path build/legacy-retirement-baseline -Force | Out-Null
cmake --build --preset debug --target parergon
dotnet build tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj --no-restore --nologo -v:minimal
Copy-Item -LiteralPath build/debug/watermark_renderer.dll,build/debug/watermark_text_measurement.dll -Destination build/bin/Parergon.TemplateContractTests/debug

$baselineClasses = @(
    '*Gallery*', '*Studio*', '*Workspace*', '*V8*',
    '*TemplateLibrary*', '*TemplateDocument*',
    '*TemplateDefinitionEvaluatorTests', '*TemplateDirectoryUnificationTests',
    '*TemplateCategoryClassifierTests', '*ImageImportSelectionTests',
    '*ImageMetadataOverrideTests', '*ImageDataEditorTests', '*OutputExportTests',
    '*PreviewViewportInteractionTests', '*PreviewCancellationTests',
    '*RenderCommandOptionsTests', '*NativeReviewRequestCommandOptionsTests',
    '*LegacyApplicationDataMigrationTests'
)
$baselineArgs = @(
    'build/bin/Parergon.TemplateContractTests/debug/Parergon.TemplateContractTests.dll',
    '-noLogo', '-parallel', 'none',
    '-xml', 'build/legacy-retirement-baseline/managed-results.xml'
)
foreach ($class in $baselineClasses) { $baselineArgs += @('-class', $class) }
& dotnet @baselineArgs

$baselineSource = (Get-Location).Path.Replace('\', '/')
cmake "-DPARERGON_TEST_SOURCE_DIR=$baselineSource" "-DPARERGON_TEST_BINARY_DIR=$baselineSource/build/legacy-retirement-baseline/packaging" -P tests/packaging/PackageStagingTests.cmake
~~~

最终以 XML 内展开后的实际用例数、退出码和失败明细为准。筛选模式之间有交集，runner 对用例去重；测试文件/Fact/Theory 声明数不能与实际用例数相加。

## 4. 覆盖与边界

筛选包含正式七套模板 Gallery 应用/预览/导出、候选与已应用实例隔离、批量事务/撤销、字段输入、库分类搜索、Studio 编辑保存/并发/历史/草稿应用、导航及未保存保护、目录唯一性、CLI 与离线预览，以及照片导入、元数据覆盖、视口和取消等共享或待迁移行为。包含旧装配的测试用于记录退役前行为基线，并不要求后续保留旧类型或旧 UI。

本次没有执行整个托管测试库、全部 C++/Python 专项、Release/self-contained 发布、安装器实机安装、完整桌面交互或性能压力测试。阶段六仍需完整验收；G1–G6 等真实缺口也不会因为这些现有测试通过而自动消失。

193 个测试源码的分类与精确处置见 [test-disposition.md](test-disposition.md) 和 [test-disposition.csv](test-disposition.csv)。每次代码迁移同时保留有效行为断言，不能用删掉测试降低总数来达到表面全绿。

## 5. 历史结果单列

build/template-unification-final-results.xml 与 build/template-unification-gallery-results.xml 是 2026-10-31 的历史筛选报告，分别为 196 和 1 项通过。它们不是本轮复测，也不是全量测试。本阶段不重复计入通过总数；详细范围及 XML 的源码修订证据限制已记入测试处置说明。

## 6. 清单核对

- 应用退役候选 150 个；旧预览资产 7 个；历史模板夹具 13 个；旧合同测试 25 个；合计 195 个条件候选，无重复路径。
- 每个候选均为当前实际存在的已跟踪文件；所有路径限于应用源码、指定旧预览资产和测试工程。
- 测试 CSV 对全部已跟踪 C# 文件逐项覆盖，无遗漏或重复；S/V/M/H/L/P 分别为 30/60/56/15/25/7。
- TemplateEnums.cs、BackgroundSettings.cs、ExportJob.cs 为混合文件，未列入整文件删除候选；登记资源及 Native 共用类型明确保留。
- 未计划批量移动或重命名；最终实施前按主报告及逐文件先决条件核对授权范围。
