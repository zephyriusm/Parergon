# Gallery 照片模板实例与 v8 生产渲染

当前生产入口是 `WorkspaceViewModel.Gallery`。`GalleryWorkspaceViewModel` 必须注入新版模板库、实例服务和渲染服务，缺少任一服务时构造失败，不回退旧布局；独立的 `GalleryPhotoSessionViewModel` 持有照片集合、元数据编辑、胶片带、预览视口及输出状态，复用已有图像、缩略图、配置和输出服务。旧 `MainViewModel`、浏览器与属性编辑 VM 已退出编译；旧领域执行链的后续退役见[迁移计划](legacy-retirement-plan.md)及[第三阶段结果](migration/phase-three-results.md)。领域语义以[模型契约](model-contract.md)为准，完整模板实现见[模板系统](template.md)。

## 模板入口与格式

`BundledTemplateLibraryRepository` 合并 `templates/` 与新版用户模板库。七套内置为 Minimal、Classic Camera、Card Frame、Blur Frame、Impression Frame、Overlay Frame 和 Travel Journal；每套包含三份 UTF-8 JSON：

- `entry.json`：稳定 `builtin.` 身份、显示元信息、受控缩略图引用和发布修订。
- `template.json`：`formatVersion=8` 的 `TemplateDefinition`，包含 Frame、Placement、InfoBar 与容器树。
- `capabilities.json`：`formatVersion=2` 的 Gallery 字段政策。

仓库联合校验定义与能力，计算 `contentHash`，包装为 `schemaVersion=2` 的只读库文档。内置与用户条目经过同一实例和渲染管线，不按模板 ID 选择旧布局算法。内置设计的稳定身份、重建取舍和打包规则见 [`templates/README.md`](../templates/README.md)。

旧测试夹具 `tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/` 继续供历史测试、容器成品对照和离线缩略图工具使用，不是生产库回退目录。旧 `WatermarkTemplate`、`GalleryTemplateSnapshot` 与 `RuntimeTemplateOverrides` 不会被解释成 v8 snapshot；旧用户库不自动迁移、读取或删除。这里的模板格式 v8 与 Native 绘制协议是独立版本：当前模板生产链要求 Native render contract 10，容器验证工具仍保留较早协议的专项测试。

## 照片所有权与提交行为

- 每个导入对象有独立 `PhotoId`，路径用于定位文件。照片只保留新版 `WatermarkInstance`，持有固定 snapshot、来源和独立覆盖，不借用当前库条目的可变状态。
- 导入、浏览模板、切换照片不会自动应用。显式“应用到勾选照片”捕获当时的目标集合；无目标时不可应用。应用时为各照片生成新 `InstanceId`，深复制完整快照，初始覆盖为空。
- 显式点击模板卡片可在当前照片上临时预览库快照，预览来源与照片实例分离。搜索、展开或库刷新不发起试用合成；切换照片或开始编辑实例字段时返回实例效果。工具栏和卡片右键的“在 Studio 中编辑”打开库定义，检查器原照片效果入口仍从实例物化隔离草稿。
- 全部目标按各自照片元数据和输出上下文验证后一起替换。失败、取消、目标移除、旧实例修订或上下文过期均保留原实例。选择改变不把在途操作转向其他照片。
- 字段只来自快照发布的固定能力目录；readonly 可展示，hidden 不展示，两者都不可写。字段候选经过类型、单位、范围、能力与实际渲染验证后提交，`EditRevision` 仅随已提交覆盖的语义变化增加。
- 覆盖保留显式值与 inherit 意图；Reset 移除对应覆盖，恢复固定快照声明，不读取当前应用默认或库最新版本。未提交字段缓冲按实例保存，切换照片后恢复。
- 复杂文字、字体样式、颜色、Insets、轴尺寸和 Overlay 等值使用与 Studio 共用的 typed 属性编辑树；界面操作受快照能力约束。同照片批量编辑捕获选中的同属性目标，验证全部候选后只提交一次；字段组与整实例 Reset 保留实例身份、快照和来源，并保留其他未受影响字段的输入缓冲。
- 库刷新、重命名或删除不改变已捕获实例。需要固化照片调整时，先物化 snapshot 与已提交覆盖，再在 Studio 创建隔离草稿；不绑定库保存目标，也不把照片元数据绑定冻结为当前文字。
- Gallery 不提供库保存、另存、重命名、删除或结构编辑。视图直接绑定 Gallery，通过 `Session` 访问共享照片状态；没有旧模板应用入口、旧编辑会话缓存或两套引擎间的转发。历史工具仍使用的旧领域加载、覆盖和布局服务留待第四阶段退役，不构成 Gallery 的备用路径。

## 统一渲染链路

`GalleryTemplateRenderService.ValidateAsync`、`PreviewAsync` 与逐照片导出共用以下步骤：

1. 捕获完整 snapshot、照片身份与路径、照片元数据覆盖、输出 PPI；打开真实文件并检查元数据读取诊断。
2. 以 EXIF 方向应用后的源像素尺寸构建 `ContainerOutputContext`。当前 Gallery 的目标照片尺寸等于源尺寸。
3. `TemplatePreviewService.BuildPlan` 调用 `TemplateDefinitionEvaluator` 完成绑定、visibility、样式级联及资源解析，再由 `ContainerNativePlanBuilder` 完成容器布局和物理绘制计划；自动前景色在布局后的指定背景上求值。
4. `ContainerNativeRenderer` 将同一物理计划用于预览与导出。预览只缩放已完成的计划，不用显示代理尺寸重新解释 du/pt；Native 负责方向及颜色转换。

主预览保留视口缩放与过期请求隔离。已应用照片的胶片带显示通过同一服务生成的效果缩略图，生成失败时仍可显示原图缩略图；模板库卡片继续引用开发者登记的成品。导出捕获每张勾选照片物化后的快照和元数据覆盖，逐张报告失败，取消保留已经完成的文件，不覆盖已有同名文件，也不用当前预览照片的模板替代其他照片。

视口预览可复用当前已加载的 `LoadedImage`，在使用前核对源路径、文件长度与修改时间，避免同一照片切换模板时重复读取元数据。验证与导出继续独立捕获源文件；原生代理生命周期和布局算法保持既有实现。

`GalleryV8WorkspaceIntegrationTests`、`GalleryV8TransactionTests`、`GalleryV8InstanceTests`、`GalleryV8RenderServiceTests` 和 `BundledV8TemplateTests` 分别覆盖真实工作区、异步事务、实例隔离、预览导出及内置设计；历史容器验收结果不能代替这些生产入口回归。

## 历史入口验收（2026-10-29）

以下是第三阶段退役之前的历史记录；当前入口与旧类型退出的验证见[第三阶段结果](migration/phase-three-results.md)。`2026-10-29` 在 Windows Debug 下构建通过，以下生产与兼容回归共 **95 项通过，0 失败、0 跳过**，打包暂存契约也通过。七套内置矩阵经实际 Gallery 应用、刷新、预览及导出命令验证，使用随包 `sample.png` 与登记元数据控制像素预算；原尺寸 JPEG/PNG、ExifTool 元数据、照片覆盖、视口、效果缩略图及 Studio 草稿仍由实拍集成用例覆盖。当时还包含旧模板旁路及加载失败回调的保护测试，相关旧入口现已退役。

```powershell
dotnet build tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj --no-restore --nologo
$env:PATH = (Resolve-Path 'build/cmake/debug-tests/native/watermark_core/Debug').Path + [IO.Path]::PathSeparator + $env:PATH
& '.\build\bin\Parergon.TemplateContractTests\debug\Parergon.TemplateContractTests.exe' -class '*Gallery*' -class '*BundledV8*' -class '*StudioApplyDraftTests' -class '*WorkspaceNavigationTests' -class '*WorkspaceLibraryRefreshTests' -noLogo -xml 'build/gallery-v8-final-results.xml'
ctest --test-dir build/cmake/debug-tests -C Debug --output-on-failure -R '^parergon_package_staging$'
```

需要先构建匹配的 Native DLL 并准备 `tests/TestsPhotos/` 实拍数据和随包 ExifTool；完整准备步骤见[构建文档](building.md#测试入口与数据条件)。本次构建只有 NuGet 漏洞审计网络不可用的 `NU1900` 警告。此结果覆盖上述筛选用例，不表示整个测试库或跨平台实机验收完成。

## 尚未覆盖的契约边界

- Gallery 项目保存与恢复、Studio 恢复文件、跨重启实例与输入缓冲恢复尚未实现。当前实例和 Gallery 输入缓冲只在内存中保持。
- 显式 `UpdateInstance`、新旧发布快照间的身份映射及不兼容覆盖迁移尚未实现；库变化不会自动更新照片。
- Gallery 只有最近一次模板应用的撤销入口，尚无完整的字段编辑撤销/重做历史。服务具备带预期修订的批量提交，界面字段编辑仍针对当前照片，不构成完整跨照片字段编辑流程。
- 固定能力目录中的复杂值已由共用 typed 控件承接，仍须通过目标、类型、范围、允许值及真实渲染验证；这不扩展 Gallery 可编辑的结构范围。字号 du/pt 选择目前直接提交数值与单位，尚未实现按输出上下文换算、保持当前效果的单位切换。
- Gallery 尚无可调目标照片输出尺寸；当前保持原照片方向应用后的像素尺寸。PPI 参与真实 pt 几何，未写入导出文件的 PPI 元数据，不能宣称完整的固定磅值文件交付。
- 生产共享计划目前受 6400 万像素画布限制，应用校验、预览和导出都会受此限制；尚未形成独立的预览/导出预算政策或大图条带化保证。当前按计划验证不能替代整条链路的峰值内存与缓存压力验收。
- 整体 blurredPhoto 背景可用，InfoBar/容器局部 blurredPhoto 明确报告不支持。普通字体、Logo 和图标按当前注册表解析；资源版本锁与自动打包不属于首版契约，资源更新后的完整缓存失效及大面积内部圆角图层预算仍须按实际生产场景单独验证。
