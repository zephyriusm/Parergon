# Gallery 照片模板实例与 v8 生产渲染

当前生产入口是 `WorkspaceViewModel.Gallery`。`GalleryWorkspaceViewModel` 必须注入新版模板库、实例服务和渲染服务，缺少任一服务时构造失败，不回退旧布局；独立的 `GalleryPhotoSessionViewModel` 持有照片集合、元数据编辑、胶片带、预览视口及输出状态，复用已有图像、缩略图、配置和输出服务。旧宿主、编辑 VM 和旧模板执行链已退出编译；应用及离线工具统一使用 v8 容器计划，见[第三阶段结果](migration/phase-three-results.md)和[第四阶段结果](migration/phase-four-results.md)。领域语义以[模型契约](model-contract.md)为准，完整模板实现见[模板系统](template.md)。

## 模板入口与格式

`BundledTemplateLibraryRepository` 合并 `templates/` 与新版用户模板库。七套内置为 Minimal、Classic Camera、Card Frame、Blur Frame、Impression Frame、Overlay Frame 和 Travel Journal；每套包含三份 UTF-8 JSON：

- `template.json` 开头的库信息头：稳定 `builtin.` 身份、显示元信息和受控缩略图引用。内置模板不写修订号。
- `template.json` 的其余部分：`formatVersion=10` 的 `TemplateDefinition`，每条边直接持有自己的 InfoBar，叠加在 `overlays` 中。
- Gallery 可编辑的字段不由模板声明，按对象类型推导（见[模型契约第 9 节](model-contract.md#9-gallery-开放项与实例覆盖)）。

仓库联合校验定义与能力，计算 `contentHash`，包装为 `schemaVersion=2` 的只读库文档。内置与用户条目经过同一实例和渲染管线，不按模板 ID 选择旧布局算法。内置设计的稳定身份、重建取舍和打包规则见 [`templates/README.md`](../templates/README.md)。

成套旧格式夹具、flat 预览和旧输出清单已退出当前源码及发布合同；旧模型、加载器、布局器与运行旧引擎的对照测试已经退役，离线工具明确拒绝旧格式。仅有的静态旧格式负向输入用于验证拒绝行为，不是兼容加载器或生产库。旧用户库不自动迁移、读取或删除。这里的模板格式 v8 与 Native 绘制协议是独立版本：当前模板生产链要求 Native render contract 10，Native 仍保留物理协议专项测试。

## 照片所有权与提交行为

- 每个导入对象有独立 `PhotoId`，路径用于定位文件。照片只保留新版 `WatermarkInstance`，持有固定 snapshot、来源和独立覆盖，不借用当前库条目的可变状态。
- 导入、选模板和切换照片通过同一实时入口使当前照片采用所选模板。按照片、模板身份和固定快照保留实例及调整；切回同一快照恢复原覆盖，首次使用则独立捕获模板。搜索与展开只改变浏览，不批量改写勾选照片。
- 当前照片的画面、字段、效果缩略图与导出共用同一生效实例；取消单张照片“应用”及“尚未应用”候选状态。字段输入短暂合并后校验并提交，有效修改实时更新；非法值保留输入和字段错误，不改变最后有效效果。工具栏和卡片右键的“在 Studio 中编辑”打开库定义，照片效果入口仍从实例物化隔离草稿。
- 全部目标按各自照片元数据和输出上下文验证后一起替换。失败、取消、目标移除、旧实例修订或上下文过期均保留原实例。选择改变不把在途操作转向其他照片。
- 字段只来自快照发布的固定能力目录；readonly 可展示，hidden 不展示，两者都不可写。对象卡片聚合稳定目标，作者 `displayName` 与自动名称仅影响展示，不代替身份。文字工具栏独立编辑字重/斜体/段落对齐；候选经过类型、单位、范围、能力与实际渲染验证后提交，`EditRevision` 仅随已提交覆盖的语义变化增加。
- 覆盖保留显式值与 inherit 意图；Reset 移除对应覆盖，恢复固定快照声明，不读取当前应用默认或库最新版本。未提交字段缓冲按实例保存，切换照片后恢复。
- 字体族通过注册字体下拉框直接选择，选择产生显式覆盖，恢复模板字体使用字段 Reset。字体族不显示“指定值”或“继承”复选框，初始化展示当前字体不会创建覆盖，readonly 仍禁止编辑；其他 typed 字段继续保留指定值和继承控件。
- 复杂文字、字体样式、颜色、Insets、轴尺寸和 Overlay 等值使用与 Studio 共用的 typed 属性编辑树；界面操作受快照能力约束。字段行不创建批量目标选择框，检查器不提供“批量调整同类对象”入口，文字工具栏不重复展示批量编辑字段列表。字段组与整实例 Reset 保留实例身份、快照和来源，并保留其他未受影响字段的输入缓冲。
- 库刷新、重命名或删除不改变已捕获实例。需要固化照片调整时，先物化 snapshot 与已提交覆盖，再在 Studio 创建隔离草稿；不绑定库保存目标，也不把照片元数据绑定冻结为当前文字。
- Gallery 不提供库保存、另存、重命名、删除或结构编辑。视图直接绑定 Gallery，通过 `Session` 访问共享照片状态；没有旧模板应用入口、旧编辑会话缓存或两套引擎间的转发。工具也通过正式 serializer 和同一容器计划执行，没有旧加载、覆盖或布局备用路径。

当前 Gallery 底栏仅有右对齐的导出按钮；导出进行中，同一个按钮切换为取消。底栏不再提供选择统计、全选、移除、撤销、重做、更多或同步入口。胶片带原有多选继续决定导出范围，普通字段输入只修改当前照片。业务层已有的批量事务及历史命令继续保留，界面简化不扩大为服务清理。输出摘要、错误、进度及导出结果放在导出设置页，请求导出时显示该页，导出前校验失败也能查看错误。

导出前等待实时校验并处理目标照片输入，捕获各自当前有效效果，不能画面已更新却输出旧候选或借用当前照片替代其他目标。

对象卡片位置说明从固定模板的放置、命名容器和结构行列生成，区分同一底栏内的左右分组及多行多项；作者展示名优先，结构序号不随可见内容变化。卡片悬停与预览点击通过当前计划保留的 `TemplateOccurrence` 映射连接对象身份和真实可见布局，支持复用与放置作用域。描边和命中共用裁剪后的设计坐标，再应用现有预览画布变换；定位、展开和滚动不触发实例编辑。

常用字号通过可输入预设下拉框编辑。用户 pt 输入先以十进制四舍五入到一位并限制为 `5–48`，然后才转换为允许的后端单位；整数不显示 `.0`。草稿在回车、失焦或选预设时提交，取消或输入非法数字不会替换已有有效效果。六套可调字号的内置能力在发布修订3中使用 pt 范围 `5–48`，去除依赖照片尺寸的旧静态 du 范围；Minimal 保留修订1。自定义模板声明的枚举和范围仍由实例校验执行，候选换算匹配使用相同的一位小数口径，内部 du 不反复按显示文本舍入。

内容选择器合并文字模式和元数据字段，继续写入同一 `DesignTextContent`，结构化片段不因打开检查器而被展平。文字外观标题的整组 Reset 复用既有 `ResetFieldsAsync` 事务，仅恢复该对象的可编辑 `text.*` 外观字段，保留 `text.content` 与其他对象，失败不部分提交，撤销/重做仍使用相同照片历史。可复用颜色弹层通过原颜色字段绑定提交，合法 HEX 和预设选择经实时校验更新预览，既有 ARGB 存储及 Gallery/Studio 数据职责不变。

## 统一渲染链路

`GalleryTemplateRenderService.ValidateAsync`、`PreviewAsync` 与逐照片导出共用以下步骤：

1. 捕获完整 snapshot、照片身份与路径、照片元数据覆盖；Gallery 内部统一提供 300 PPI，不在检查器或导出设置展示 PPI；打开真实文件并检查元数据读取诊断。
2. 以 EXIF 方向应用后的源像素尺寸构建 `ContainerOutputContext`。当前 Gallery 的目标照片尺寸等于源尺寸。
3. `TemplatePreviewService.BuildPlan` 调用 `TemplateDefinitionEvaluator` 完成绑定、visibility、样式级联及资源解析，再由 `ContainerNativePlanBuilder` 完成容器布局和物理绘制计划；自动前景色在布局后的指定背景上求值。
4. `ContainerNativeRenderer` 将同一物理计划用于预览与导出。预览只缩放已完成的计划，不用显示代理尺寸重新解释 du/pt；Native 负责方向及颜色转换。

主预览保留视口缩放与过期请求隔离。已应用照片的胶片带显示通过同一服务生成的效果缩略图，生成失败时仍可显示原图缩略图；模板库卡片继续引用开发者登记的成品。导出捕获每张勾选照片物化后的快照和元数据覆盖，逐张报告失败，取消保留已经完成的文件，不覆盖已有同名文件，也不用当前预览照片的模板替代其他照片。

视口预览可复用当前已加载的 `LoadedImage`，在使用前核对源路径、文件长度与修改时间，避免同一照片切换模板时重复读取元数据。验证与导出继续独立捕获源文件；原生代理生命周期和布局算法保持既有实现。

`GalleryV8WorkspaceIntegrationTests`、`GalleryV8TransactionTests`、`GalleryV8InstanceTests`、`GalleryV8RenderServiceTests` 和 `BundledV8TemplateTests` 分别覆盖真实工作区、异步事务、实例隔离、预览导出及内置设计；历史容器验收结果不能代替这些生产入口回归。

## 历史入口验收（2026-10-29）

以下记录及命令属于第三阶段退役之前的历史基线，不作为当前全量复测入口；当前入口与旧类型退出的验证见[第三阶段结果](migration/phase-three-results.md)。`2026-10-29` 在 Windows Debug 下构建通过，以下生产与兼容回归共 **95 项通过，0 失败、0 跳过**，打包暂存契约也通过。七套内置矩阵经实际 Gallery 应用、刷新、预览及导出命令验证，使用随包 `sample.png` 与登记元数据控制像素预算；原尺寸 JPEG/PNG、ExifTool 元数据、照片覆盖、视口、效果缩略图及 Studio 草稿仍由实拍集成用例覆盖。当时还包含旧模板旁路及加载失败回调的保护测试，相关旧入口现已退役。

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
- Gallery 历史和按照片/模板保留的调整仍属于当前内存会话，不构成跨重启项目恢复；勾选照片的批量编辑只写入各自模板公开的同一字段，不构成任意跨模板属性映射。
- 固定属性目录中的复杂值已由共用 typed 控件承接，仍须通过目标、类型、范围及真实渲染验证；这不扩展 Gallery 可编辑的结构范围。Gallery 常用文字工具栏固定显示 pt，通过当前照片输出长边、`PixelsPerDu` 与内部 300 PPI 换算；仅读不修改声明，编辑时换算为 du 保存，模板里只有 du；pt 输入范围 5–48 在换算前校验，输入缓冲保留用户 pt 原文，不以预览缩放或屏幕 DPI 换算。
- Gallery 尚无可调目标照片输出尺寸；当前保持原照片方向应用后的像素尺寸。PPI 只用于 Gallery 的 pt 读数，不参与布局，也未写入导出文件的 PPI 元数据。
- 生产共享计划目前受 6400 万像素画布限制，应用校验、预览和导出都会受此限制；尚未形成独立的预览/导出预算政策或大图条带化保证。当前按计划验证不能替代整条链路的峰值内存与缓存压力验收。
- 整体 blurredPhoto 背景可用，InfoBar/容器局部 blurredPhoto 明确报告不支持。普通字体、Logo 和图标按当前注册表解析；资源版本锁与自动打包不属于首版契约，资源更新后的完整缓存失效及大面积内部圆角图层预算仍须按实际生产场景单独验证。
