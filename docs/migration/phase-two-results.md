# 第二阶段：清除旧界面与生命周期入口

第一阶段文档已提交为 92ef7bd（基于生产代码 1c4bfcb）。本阶段按[迁移计划](../legacy-retirement-plan.md)和[UI/会话清单](ui-session-inventory.md)实施界面与生命周期退役；第一阶段清单和基线保留历史语义，不以本阶段新状态覆盖原始调查结果。

## 1. 文件与入口处置

以下 6 个 View 文件已按清单删除，未扩展为目录删除：

| 路径 | 已完成的承接 |
| --- | --- |
| app/Views/TemplateBrowserView.axaml | 仅使用 GalleryV8LibraryView 的分类、搜索和模板卡片 |
| app/Views/TemplateBrowserView.axaml.cs | 不再创建旧模板浏览器视图 |
| app/Views/TemplateDialogView.axaml | Gallery 不再提供旧模板保存/命名/关闭对话框 |
| app/Views/TemplateDialogView.axaml.cs | 库定义操作归 Studio；退出确认归 Workspace |
| app/Views/TemplateThumbnailView.axaml | 正式库卡片使用 TemplateLibraryCardView / 已登记预览 |
| app/Views/TemplateThumbnailView.axaml.cs | 不再实例化旧模板卡片控件 |

GalleryView.axaml 删除旧模板库、旧 Watermark、旧 Content 和旧 Dialog 节点以及 UsesV8Gallery 可见性分支；新版库与 Inspector 成为唯一模板 UI。共享的 PreviewViewport、FilmstripRow、Output 和 ImageData 保留，不把输出质量滑块归为旧模板控件一起移除。

GalleryView.axaml.cs 删除旧内容槽、字体、照片圆角、百分比输入事件和闲置 GetTemplateDirectoryName 映射。InitializeAsync 仅初始化已绑定的 Gallery 工作区；缺少工作区时明确拒绝，不回退初始化旧浏览器。旧模板 ID 到目录名的映射测试改为正式工作区/新模型的行为验证，其余本地化和共享配置测试继续保留。

App 不再启用旧 Content 自动编辑。MainWindow 不再订阅旧浏览器 CloseConfirmed，不提交旧 Logo / PhotoCorners 输入，也不请求旧浏览器关闭。WorkspaceViewModel 的导航与关闭不再依赖旧浏览器的 Dialog/Close 状态。

## 2. 关闭和导航政策

| 场景 | 当前行为 |
| --- | --- |
| 普通 Gallery / Studio 切换 | 保留两个工作区；切换不应用字段、不覆盖照片、不丢弃 Studio 草稿 |
| Studio 保存、操作或模态交互进行中 | 拒绝关闭，显示/定位到 Studio 的现有反馈 |
| Gallery 应用/字段事务等忙状态，或导出进行中 | 拒绝关闭，显示 Gallery 原因；导出由已有取消按钮显式取消，完成/取消后可再次关闭 |
| Gallery 任一有效照片实例有未提交字段 | 打开全局丢弃确认；即使已切到另一张照片，也检查仍有效的缓存输入 |
| 缓存对应照片已移除、实例被替换或修订已过期 | 不把无效旧缓存计为当前待提交输入 |
| 当前 EXIF 编辑草稿处于编辑状态 | 同样纳入 Gallery 关闭确认，不自动提交元数据 |
| 仅 Studio dirty、仅 Gallery pending、两者同时存在 | 同一确认层分别展示对应中英文文案；保留 Studio 未保存保护 |
| 取消确认 / Escape | 保留所有草稿、字段及元数据缓冲，不修改实例或模板库 |
| 确认丢弃，但其他 Closing guard 拒绝关闭 | 不清理缓冲；再次请求关闭需要重新确认，不能永久绕过保护 |
| 真正收到 Window.Closed | 清理 Gallery 输入缓存并取消 EXIF 草稿，关闭 Studio draft；不把未提交字段自动应用到照片 |

HasClosePendingInputs 与原 HasPendingInputs 的用途不同：前者检查有效照片的全部缓存及元数据编辑状态，后者仍服务当前照片字段的应用命令。新增代码位于 GalleryWorkspaceViewModel.Lifecycle.cs，现有照片集合、实例、渲染和输出服务没有替换。

关闭确认保护的是未提交输入；本阶段没有新增 Gallery 项目保存或跨重启实例恢复能力。

## 3. 验证记录

验证日期：2026-11-01，Windows x64，.NET SDK 10.0.302 / CMake 4.4.0。本阶段报告写入本机被 Git 忽略的 build/legacy-retirement-phase2/；筛选条件、数量和报告 SHA-256 记录于 [phase-two-summary.json](phase-two-summary.json)。当前实施改动尚未提交，source-inventory.json 记录了相对于 92ef7bd 的源码变动及工作文件 SHA-256。

| 检查 | 最终结果 | 本机报告 |
| --- | --- | --- |
| 完整 Debug 应用构建 | 通过，退出码 0 | app-build.log |
| 托管测试项目构建 | 通过，0 错误；保留 NU1900 审计源网络告警 | tests-build-final.log |
| 关闭/导航、本地化、共享滑块 | 74 项全部通过，12.534 s | lifecycle-final-results.xml |
| Gallery/Studio、照片、视口、输出和布局 | 181 项全部通过，514.583 s | workspace-results.xml |
| 七套随包模板的正式 Gallery 命令链 | 1 项矩阵测试通过，内部逐套应用/预览/导出，75.843 s | bundled-gallery-results.xml |
| 精确删除、旧入口消除、共享子树、本地化键 | 9 项静态检查全部通过 | static-checks.json |
| 中英文 Gallery / 候选预览 / Studio 布局 | 本轮新生成的 12 张截图与第一阶段基线逐字节一致，覆盖 1280×800 与 980×620 | screenshots/、screenshot-comparison.json |

三份最终 XML 共 **256 项通过、0 失败、0 跳过、0 错误**，已核对用例名称无重复。没有将七套模板矩阵中的循环次数再加为 7 项测试，也没有把重跑结果重复计数。初次构建的 C# 14 field 名称冲突已修正；初轮测试中仍要求六个旧滑块的用例已迁移为真实输出质量滑块绑定与复位验证。原诊断日志保留，不计入最终通过总数。

新增 WorkspaceLifecycleTests 的 12 个展开用例覆盖唯一初始化入口、旧 View 类型不再进入应用程序集、跨照片有效缓存、实例/修订过期、EXIF 草稿、两工作区确认、外部 Closing guard、确认后才开始的事务、导出显式取消等。调整 WorkspaceNavigationTests、CameraModelSymbolsSettingsTests、LocalizationTests、SliderResetBehaviorTests 中的旧页面专属断言，保留其共享配置、Studio 所有权、语言和输出行为验证。

本轮没有执行整个托管/Native/Python 测试库、Release/self-contained 发布、安装器或跨平台实机验收；截图来自实际控件的离屏渲染，不代表完整桌面指针/焦点手工验收。

复测可从仓库根目录执行以下 PowerShell；本机需具备现有实拍集和 ExifTool 部署：

~~~powershell
cmake --build --preset debug --target parergon
dotnet build tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj --no-restore --nologo -v:minimal
Copy-Item -LiteralPath build/debug/watermark_renderer.dll,build/debug/watermark_text_measurement.dll -Destination build/bin/Parergon.TemplateContractTests/debug

$phase2Summary = Get-Content docs/migration/phase-two-summary.json -Raw | ConvertFrom-Json
New-Item -ItemType Directory -Path build/legacy-retirement-phase2 -Force | Out-Null
foreach ($suite in $phase2Summary.managedSuites) {
    $phase2Args = @(
        'build/bin/Parergon.TemplateContractTests/debug/Parergon.TemplateContractTests.dll',
        '-noLogo', '-parallel', 'none', '-xml', $suite.report
    )
    foreach ($testClass in $suite.classFilters) { $phase2Args += @('-class', $testClass) }
    if ($suite.methodFilter) { $phase2Args += @('-method', $suite.methodFilter) }
    & dotnet @phase2Args
    if ($LASTEXITCODE -ne 0) { throw "Regression failed: $($suite.name)" }
}
~~~

复测范围包括新关闭政策、正式控件树中旧类型不存在、唯一初始化入口、Studio 脏状态/保存/模态、照片切换与缓存输入、共享输出/EXIF/视口/滑块、中英文本地化和 1280×800 工作区布局。未修改图像处理核心、模板渲染逻辑或旧文件兼容政策。

## 4. 与后续阶段的边界

六个整文件动作和旧 UI/生命周期引用属于本阶段。旧 MainViewModel、旧编辑 VM、双实例属性和旧加载/布局/CLI 分支尚在代码中，按第三、四阶段的前置条件继续处理。阶段一列出的复杂字段编辑、分组/整体 Reset 等缺口也未由本次删除隐藏 UI 自动解决。

完成本阶段不能等同于整套旧执行链已经退役；后续仍须把照片共享职责迁出旧宿主，并迁移对应有效行为测试。

阶段二完成标准已满足：界面只有一套模板库和实例 Inspector；旧浏览器不再参与初始化、导航或关闭；共享功能及当前生命周期政策已通过上述验收。本阶段未继续删除第三、四阶段的旧模型或服务。
