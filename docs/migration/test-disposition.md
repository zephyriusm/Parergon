# 第一阶段：测试承接与退役清单

调查日期：2026-11-01。源码基线：`1c4bfcbb5c964fc06e76aeb6a84ffa53b3cb7e50`。本文件记录静态审阅与既有报告核对，不代表执行了新一轮测试，也不授权删除测试。后续阶段须在修改生产代码的同一批次更新相关测试。

逐文件明细见 [test-disposition.csv](test-disposition.csv)。清单覆盖该基线下 `git ls-files tests/Parergon.TemplateContractTests/*.cs` 返回的全部 **193 个已跟踪 C# 文件**，其中 **186 个测试源文件、7 个辅助夹具/基础设施文件**；排除了未跟踪的 `build/obj` 生成源码。每行包含准确路径、主处置类别、实施阶段、原因、承接位置、首个场景的源码位置、前四个场景名与依赖搜索线索。

`fact_theory_declarations` 是源码中的 Fact/Theory 声明数，不是运行用例数；Theory 数据展开、动态注册和筛选后数量以运行报告为准。`literal_dependency_signals` 只是复核线索，未将字符串命中直接当作删除依据。文件主处置类别允许包含混合场景，尤其 M/H/L 类不构成整文件立即删除清单。

## 分类结论

| 代号 | 文件数 | 主处置 | 后续规则 |
| --- | ---: | --- | --- |
| S | 30 | 保持共享能力 | 保留配置、元数据、图像、字体、Native ABI/所有权、通用控件和参数解析测试；装配改变时调整调用方 |
| V | 60 | 保持 v8 产品/通用容器验收 | 保留当前仓库、Studio、Gallery、容器和 v8 工具测试；更新旧宿主及旧偏好装配，不降级为旧入口 |
| M | 56 | 迁移旧宿主或拆分混合文件 | 产品行为转至 Gallery 专用会话、v8 实例/求值/渲染；共享断言保留，旧执行合同不强行兼容 |
| H | 15 | 改造历史布局、成品对照及原型 | 通用不变量改用当前容器；必要历史成品冻结为静态对照；旧引擎实时比较不作为保留生产代码的理由 |
| L | 25 | 旧格式/旧会话专属，满足前提后退役 | 明确退役 v5/v6/v7、旧子模板及固定 InfoBar 算法的专属断言；通用失败保护先在新实现补足覆盖 |
| P | 7 | 辅助夹具单独处理 | 依据真实消费者保留/改造，不能按文件名或所在目录整批删除 |

193 个文件中，21 个直接出现 `MainViewModel`，81 个出现 `legacy_templates`。这两个数量有重叠且不能覆盖 DI、别名、文件内 fixture 的间接依赖；因此它们不是“只有这些测试受影响”的范围结论。CSV 对所有文件均给出了去向。

## 必须按场景拆分的文件

以下是已核对方法与装配后发现的关键边界，不能仅改变类型名或删除整份旧测试：

| 文件及证据 | 当前内容 | 承接动作与退出条件 |
| --- | --- | --- |
| [OutputExportTests.cs](../../tests/Parergon.TemplateContractTests/OutputExportTests.cs:17) | Native/托管导出 ABI、OutputEditor 显隐/复位，以及依赖旧 ExportJob 的真实导出 | ABI/控件断言保留；Auto 格式、编号、防覆盖转 `GalleryTemplateRenderService`，通过后移除旧导出装配 |
| [LogoContentAlignmentTests.cs](../../tests/Parergon.TemplateContractTests/LogoContentAlignmentTests.cs:23) | 资源可见边界/缓存/Native 参数校验，以及旧 InfoBar 行布局、预览导出一致性 | 前一组保留；后一组改用 v8 图形节点和 contain/clip；不要求旧行布局数值原样保留 |
| [ExifToolPortableMetadataTests.cs](../../tests/Parergon.TemplateContractTests/ExifToolPortableMetadataTests.cs:17) | Unicode 路径、JPEG/PNG XMP 与通过旧模板装配验证文本填充 | 元数据测试保留；文本填充改用 `TemplateDefinitionEvaluator`，继续验证真实随包 ExifTool |
| [LegacyApplicationDataMigrationTests.cs](../../tests/Parergon.TemplateContractTests/LegacyApplicationDataMigrationTests.cs:17) | 语言偏好迁移、新库读取及旧模板目录保持原字节/不扫描 | 保留；旧用户文件不读取、不自动转换、不删除是升级边界，类名中的 Legacy 不能作为删除理由 |
| [GalleryV8TransactionTests.cs](../../tests/Parergon.TemplateContractTests/GalleryV8TransactionTests.cs:31) | 必需 v8 服务缺失拒绝构造、原子应用、过期结果；同时调用旧模板回调验证隔离 | 前者保留；旧回调 API 删除后，将该隔离场景改为唯一入口/实例不受库选择影响的验收，不为测试保留旧 API |
| [TemplateLibraryRegistrationTests.cs](../../tests/Parergon.TemplateContractTests/TemplateLibraryRegistrationTests.cs:20) | 新库唯一注册与旧目录隔离，同时要求旧快照序列化器存在、主动初始化旧浏览器 | 后两项是过渡期断言，应移除；新库唯一注册和用户旧文件不变继续验证，改初始化正式 Gallery 库 |
| [WorkspaceNavigationTests.cs](../../tests/Parergon.TemplateContractTests/WorkspaceNavigationTests.cs:28) | 正式导航/Studio 草稿保护、旧 Gallery 对话框退出及双实例属性断言 | 保留导航与草稿保护；改为 Gallery 当前输入/任务保护；移除旧对话框和旧实例字段后，不保留无效历史入口 |
| [TemplateDirectoryUnificationTests.cs](../../tests/Parergon.TemplateContractTests/TemplateDirectoryUnificationTests.cs:20) | 生产七套 v8、旧定义夹具隔离、非发布保证 | v8 唯一生产目录及打包边界保留；若历史夹具在阶段五获准删除，其“必须存在”断言相应退役 |
| [V8CommandRenderTests.cs](../../tests/Parergon.TemplateContractTests/V8CommandRenderTests.cs:21) | v8 渲染/审查请求、PPI、安全写入与格式探测错误诊断 | 保留真实 v8 输出、坏文件/路径诊断；探测器旧加载器分支被删除时，改验收 v8-only 加载器的明确错误 |

## 有效行为与旧合同的分界

1. 照片导入、切换、勾选、元数据覆盖、视口缩放/平移、代理替换不跳动、过期任务不提交和资源释放都属于保留行为。`ImageImportSelectionTests`、`PreviewViewportInteractionTests`、`PreviewCancellationTests`、`PreviewRenderSchedulerTests` 当前使用旧宿主/旧预览请求，应迁移到正式 Gallery 与共享图像基础设施。
2. 深隔离、稀疏覆盖意图、失败不写入、批量事务完整性、并发版本冲突、取消/提交时序应在新领域规则下继续验收。旧 saved-child 的层级、v6 字节向量、默认值归一化和特定 InfoBar 网格坐标属于可退役合同。`UserTemplate*`、`TemplateEditSession*`、`Watermark*` 不得因名称相近直接改名复用全部断言。
3. 旧 Content 多选工具栏、颜色、复杂内容、字体样式与整组 Reset 的测试中有产品价值，但当前 v8 界面覆盖不完全。迁移前先对照功能承接表；尚无入口的保留能力先成为阻塞项，不能通过删除测试掩盖缺口。v8 固定能力声明有效，不等于界面可编辑全部类型。
4. v8 完整快照不依赖库条目持续存在；旧预设/子版本的静态与动态缩略图策略并不等于当前 `thumbnailId` 策略。迁移缩略图测试时保留路径边界、样图不被覆盖、force 更新、并发去重、缓存租约和取消释放规则；按现行设计决定变化后的卡片刷新，不强留旧库层级。
5. `ContainerStructureFixtureTests` 直接构造通用树，虽然设计名是 Classic/Impression/Overlay，但并不加载旧执行器，应继续保留。`BundledContainerValidationTests` 则实际生成旧引擎基线，必须改造；二者不可按名称归为同一处置。
6. 历史像素比较只说明当时的方案取舍。新契约不要求旧截图相同；正式七套设计改用 `BundledV8CatalogTests`、`BundledV8TemplateTests` 和 Gallery/Studio 真实链路验收。确需保存旧图时，冻结输入说明和成品即可，不把旧业务执行器搬进新测试工程。

## 辅助夹具与数据清理依赖

| 准确路径 | 当前消费者/用途 | 去向与先决条件 |
| --- | --- | --- |
| `tests/Parergon.TemplateContractTests/AvaloniaTestRuntime.cs` | UI 线程所有权、同步/异步调度；66 个已跟踪文件出现其名称（含自身） | 保留。独立 `AvaloniaTestRuntimeTests` 继续验收，不能作为旧页面基础设施移除 |
| `tests/Parergon.TemplateContractTests/AvaloniaTestStartup.cs` | 测试进程统一启动/停止 Avalonia | 保留，由真实控件和渲染测试使用 |
| `tests/Parergon.TemplateContractTests/StudioTestFixtures.cs` | v8 文档与 `ControlledStudioRepository`；34 个文件引用前者、16 个引用后者（含定义文件） | 保留，新 Gallery 会话装配调整仍使用相同 v8 领域对象 |
| `tests/Parergon.TemplateContractTests/StubTextMeasurementService.cs` | 测量调用录制、确定性字形指标；14 个文件出现其名称（含自身） | 根据迁移后的实际消费者继续保留/精简；共享 `ITextMeasurementService` 边界有效，不因旧布局消费者减少而删除生产测量能力 |
| `tests/Parergon.TemplateContractTests/BundledClassicContainerFixture.cs` | `BundledClassicContainerValidationTests.cs`、`BundledContainerValidationTests.cs` | 改为 v8 设计或静态几何输入，移除旧文档适配后才能退役旧字段/类型 |
| `tests/Parergon.TemplateContractTests/BundledImpressionContainerFixture.cs` | `BundledContainerValidationTests.cs` | 同上；迁出有效 sidebar/span/canvas 几何断言 |
| `tests/Parergon.TemplateContractTests/BundledOverlayContainerFixture.cs` | `BundledContainerValidationTests.cs` | 同上；迁出 overlay anchor/clip/缺失字段不变量 |
| `tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/` | 81 个 C# 文件有该路径字面量，另有上述夹具间接消费者 | 作为阶段五待决历史数据，不能现在删除。先迁完旧加载器/工具测试和成品对照，再决定保留最小静态输入还是删除，动作列入统一授权清单 |
| `tests/Parergon.TemplateContractTests/Fixtures/template_v8_minimal.json` | Studio/v8 文档与故障注入测试 | 保留；是真实契约测试数据，不是为 UI 填充的虚假生产模板 |
| `tests/Parergon.TemplateContractTests/Fixtures/raster-logos/`、`tests/TestsPhotos/` | 图像/Logo/ExifTool/真实照片端到端 | 保留。后者被忽略，不随新检出提供；必须在基线报告中说明本机是否具备，不能把缺失数据当成功 |

表中计数均为静态文件出现数，包含定义文件，不是运行调用数。

## L 类候选退出文件与关闭条件

以下路径均相对 `tests/Parergon.TemplateContractTests/`，每个完整路径和原因同时列在 CSV。阶段二至五确认通用不变量已有新测试、受影响调用方已迁出后，这 25 个旧合同文件可进入准确删除清单；当前未执行删除，也不以“全部移入 Legacy 工程”作为完成方式。

| 子集 | 文件 | 必须先满足的条件 |
| --- | --- | --- |
| 旧格式/默认值/能力 | `CapabilityTests.cs`、`FixedCanvasTemplateContractTests.cs`、`SourceSizeTemplateContractTests.cs`、`TemplateDefaultsInheritanceTests.cs`、`TemplateFontInheritanceTests.cs`、`TemplateFontIdResolverTests.cs`、`TemplateJsonContractTests.cs`、`TemplateLoaderTests.cs`、`TemplateLogoSourceTests.cs` | 新文档序列化、能力校验、格式/未知字段错误、字体资源解析仍有有效覆盖；确认无 v8 生产引用后退役旧 resolver |
| 旧布局/生效模板 | `EffectiveTemplateBuilderTests.cs`、`InfoBarGridResolverTests.cs`、`InfoBarPlanBuilderTests.cs`、`MinimalTemplateRendererTests.cs`、`NativeRenderRequestBuilderTests.cs`、`TemplateGeometryResolverTests.cs` | 通用几何/Native 计划与一致性已由容器和 v8 渲染验收；不误删共享 Native contract/字体测量测试 |
| 旧覆盖与快照 | `RuntimeTemplateOverridesComparerTests.cs`、`SnapshotDefaultsTests.cs`、`WatermarkOverrideReducerOwnershipTests.cs` | v8 字段覆盖、快照深隔离/显式 inherit/false/0/空串和失败原子性验收通过；旧错误顺序/归一化不作兼容 |
| 旧库/会话/退出 | `UserTemplateSerializerTests.cs`、`UserTemplateRepositoryTests.cs`、`UserTemplatePersistenceIntegrationTests.cs`、`TemplateEditSessionTests.cs`、`TemplateBrowserTests.cs`、`TemplateExitConfirmationTests.cs`、`TemplateExitPreferencesTests.cs` | Studio 保存/冲突/未保存保护和当前工作区关闭保护通过；旧文件不触碰保障保留；旧库 UI/DI/偏好依赖全部解除 |

## 原生、打包及工程外测试

本 CSV 的计数范围限定为托管契约项目。`tests/packaging/PackageStagingTests.cmake`、`tests/packaging/UnifiedTemplateStagingTests.cmake` 必须继续验证唯一 v8 模板目录、嵌套预览、发布清单和路径边界；历史 catalog/文件名退役时同步改成当前资产合同，不能取消打包检查。Native/C++、发布脚本与第三方测试不因托管旧类型名称变化整批删除；共享导出 ABI、图像解码、色彩与文本绘制仍需保留相应专项覆盖。该阶段未声明对全部 C++/Python 测试逐文件完成分类。

## 历史基线证据与当前复测的区别

已读取本机以下两份 xUnit XML 的 `assembly` 属性，均为 **2026-10-31** 的筛选执行报告：

| 本机报告（被 Git 忽略） | 总数 | 通过 | 失败/跳过 | 耗时 | 范围 |
| --- | ---: | ---: | --- | ---: | --- |
| `build/template-unification-final-results.xml` | 196 | 196 | 0 / 0 | 118.092 s | 目录迁移、v8 库/命令/缩略图，以及部分旧格式兼容和 Studio 仓库等 14 类筛选 |
| `build/template-unification-gallery-results.xml` | 1 | 1 | 0 / 0 | 69.756 s | `GalleryV8WorkspaceIntegrationTests.Every_bundled_template_applies_previews_and_exports_through_gallery_without_library_selection_changing_the_photo` |

两份报告合计 197 个通过用例，但不是整个测试项目，更不是本阶段当前复测。XML 未内嵌 Git SHA，只有源码路径和时间；其来源提交关联由前次工作记录支持，不能仅凭报告推断源码未变。本阶段新执行结果、工具链、数据条件、命令和退出码以迁移总报告记录为准。

阶段二至五应运行对应受影响测试后再推进；阶段六在准备真实照片和随包工具后执行整体回归，并核对新应用程序集/DI/生产源码不再依赖已退役类型。不能只用“旧测试不再被发现”作为成功指标。
