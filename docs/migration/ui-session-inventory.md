# 旧单页面退役：界面与会话边界清单

调查日期：2026-11-01。代码基线：`1c4bfcbb5c964fc06e76aeb6a84ffa53b3cb7e50`。本文记录第一阶段的静态依赖调查与后续动作，不表示已执行删除、移动或功能补齐。文中源码行号均对应此基线；测试的本次执行结果以阶段一主报告为准。

## 1. 当前调用关系

正式启动链已经使用新版工作区：

```text
App.OnFrameworkInitializationCompleted
  -> WorkspaceViewModel
     -> GalleryWorkspaceViewModel
        -> MainViewModel（Session：照片、元数据、视口、导出状态与旧编辑器混合）
        -> ITemplateLibraryRepository / GalleryInstanceService / IGalleryTemplateRenderService
     -> StudioWorkspaceViewModel
  -> MainWindow
     -> GalleryView（DataContext = Gallery.Session）
        -> GalleryV8LibraryView / GalleryV8InspectorView
        -> 仍然创建旧 TemplateBrowserView、旧 Inspector 与 TemplateDialogView
     -> StudioView
```

证据与迁移含义：

| 当前事实 | 源码证据 | 后续动作 |
| --- | --- | --- |
| 应用解析工作区后，仍开启旧 Content 编辑器的自动应用 | `app/App.axaml.cs:27`、`:28` | 阶段二移除此旧入口；确认新版字段提交与生命周期独立 |
| Gallery 构造函数强制要求新版仓库、实例和渲染服务，但仍接收 MainViewModel | `app/ViewModels/GalleryWorkspaceViewModel.cs:38`、`:50`、`:57`、`:63` | 阶段三保留必需的新服务依赖，替换旧宿主依赖 |
| 主窗口 Gallery 绑定旧宿主，而 Studio 直接绑定新版工作区 | `app/Views/MainWindow.axaml:124`、`:126` | Gallery 最终直接绑定新版工作区，通过明确的照片会话访问共享状态 |
| 旧模板浏览器通过 `!UsesV8Gallery` 隐藏 | `app/Views/GalleryView.axaml:56` | 阶段二删除旧视图节点和初始化分支 |
| 旧 Watermark Expander 通过 `!UsesV8Gallery` 隐藏；旧 Content 区另受 `ContentEditor.IsVisible` 控制 | `app/Views/GalleryView.axaml:151`、`:554` | 两块分别移除，不能只删除 `!UsesV8Gallery` 一处便宣称清理完成 |
| 共享 Output 与 ImageData 位于相同长文件中，当前正式 Gallery 仍使用 | `app/Views/GalleryView.axaml:1104`、`:1211` | 保留其功能与控件，将绑定改到明确的共享会话；不能整删右侧 Inspector |
| GalleryView 初始化含新版 / 旧浏览器两路 | `app/Views/GalleryView.axaml.cs:67` | 仅保留正式工作区初始化 |
| 导航可用性和订阅仍依赖旧浏览器对话框 | `app/ViewModels/WorkspaceViewModel.cs:33`、`:48`、`:142`、`:201` | 移除旧依赖；保留 Studio 模态、保存、应用草稿等协调语义 |
| 窗口关闭先检查 Studio，再提交旧 Logo / PhotoCorners 并询问旧浏览器 | `app/Views/MainWindow.axaml.cs:67` | 迁移为 Gallery / Studio 明确的关闭协调，不让旧对话框承担新版输入保护 |
| MainViewModel 即使已绑定新版 Gallery，也构造所有旧模板编辑器与浏览器 | `app/ViewModels/MainViewModel.cs:158`、`:182`、`:199` | 抽取共享职责后删除旧构造与其事件订阅 |
| 生产入口拒绝旧模板应用，预览和导出走新版分流 | `app/ViewModels/MainViewModel.cs:510`、`:1118`、`:1810` | 新版路径保留；旧分支和反向 AttachV8Gallery 桥接在阶段三结束时清除 |
| 每张照片同时有旧、新实例属性 | `app/ViewModels/ImageItemViewModel.cs:47`、`:49` | 阶段三删除旧实例属性；保留新版完整快照与覆盖 |

## 2. 功能承接矩阵

标记含义：**保留共享**是已有能力继续复用；**新版承接**是已有正式入口；**缺口阻塞**表示不能把“新模型可表达”写成“界面已完成”；**明确退役**仅指已被当前 v8 产品契约取代的旧格式或旧职责。缺口在后续删除相关实现前需要补齐，或由明确的产品范围决策调整；第一阶段不擅自视为已退役。

| 编号 / 功能 | 当前旧实现 / 共享实现 | 当前新版承接与差异 | 去向及验收要求 |
| --- | --- | --- | --- |
| U01 照片导入、去重、文件改变后刷新 | `MainViewModel.AddImagesAsync`，`app/ViewModels/MainViewModel.cs:1013` | 正式 Gallery 通过 Session 复用 | **保留共享**；同源不重复导入，改变文件版本后更新，失败照片不污染列表 |
| U02 选中、勾选、全选、移除、清空 | 同文件 `SelectedImage:463`、`ToggleSelectAllImages:1281`、移除与清空命令 | 新版实例从 Session 选中照片取得 | **保留共享**；当前活动照片与批量勾选目标仍是不同概念 |
| U03 图片解码、EXIF、照片元数据覆盖与剪贴板 | 同文件 `LoadSelectedImageAsync:1471`、`ApplyImageMetadataOverride:1636`；`ImageDataViewModel`、`ImageDataEditDraftViewModel`；`GalleryView.axaml.cs:171` | v8 输入捕获对应照片的 metadataOverride | **保留共享**；元数据覆盖不写模板定义，不直接改原图 |
| U04 视口适应、缩放、平移、DPI 与画布尺寸 | 同文件 `UpdatePreviewViewport:1389`；`GalleryView.axaml.cs:365` 起；`PreviewViewportTransformCalculator` | v8 回传完整画布尺寸，`MainViewModel.V8Gallery.cs:26`、`:37` | **保留共享**；几何算法、输入行为保留，去掉旧模板计划依赖 |
| U05 胶片带、原图缩略图调度和缓存 | 同文件 `UpdateFilmstripViewport:1379`、`RefreshThumbnailRequests:1516`；ThumbnailCache / ThumbnailScheduler | v8 另有实例效果缩略图调度 `GalleryWorkspaceViewModel.Thumbnails.cs` | **保留共享**；清理时不把原图缓存与效果缓存混为同一生命周期 |
| U06 输出目录、JPEG/PNG、质量、命名与不覆盖已有文件 | `OutputEditorViewModel`；旧 MainViewModel 的导出状态与取消 | `MainViewModel.V8Gallery.cs:53` 捕获输出设置，调用 GalleryTemplateRenderService | **保留共享 + 新版承接**；状态、取消、逐照片结果、格式选择继续有效 |
| U07 语言、设置、应用标题、About、窗口操作 | LocalizationService / ApplicationConfigurationService；部分在旧 MainViewModel | 主窗口与新工作区仍使用 | **保留共享**；不随旧模板格式一起移除用户偏好迁移 |
| U08 分类、搜索、展开状态与模板卡片 | 旧 TemplateBrowserViewModel 仍在应用中 | `GalleryTemplateLibraryViewModel`、`TemplateLibraryBrowserViewModel`、`GalleryV8LibraryView` 正式承接 | **新版承接**；删除旧视图与 VM；保留真实模板、搜索前展开状态和候选选中 |
| U09 选择模板仅临时预览，明确 Apply 才建立实例 | 旧浏览器选择直接调用旧宿主模板方法 | `GalleryWorkspaceViewModel.SelectionPreview.cs`；`ApplyTemplateAsync:147` | **新版承接**；候选不改照片实例，过期预览取消；批量应用先全批校验再发布 |
| U10 Gallery / Studio 库保存与结构编辑职责 | 旧模板浏览器的另存、重命名、删除、恢复保存等 | Studio 的 Persistence / Library / Composition 工作区及 Workspace 导航 | **明确退役旧 Gallery 库编辑入口**；新版库操作由 Studio 承接；不再要求旧格式文件读写兼容 |
| U11 从照片实例编辑 Studio 草稿、未保存保护、保存后库刷新 | 旧单页面未提供独立 Studio | `CreateStudioDraft:231`、WorkspaceViewModel、StudioWorkspaceViewModel | **新版承接**；快照与库定义隔离、草稿确认、保存并发和返回 Gallery 刷新继续有效 |
| U12 简单 Literal / EXIF 绑定 | 旧 ContentSectionEditor 提供内容槽与 token 编辑 | `GalleryFieldEditorViewModel.cs:246` 可切成一个 literal 或 metadata segment | **部分承接**；已有组合可“保持原样”，但不能编辑全部 segments / formatter / separator；复杂内容编辑列 G01 |
| U13 Logo 自动、无 Logo、注册 Logo | 旧 LogoEditor 的两槽、连接符等 | GalleryFieldEditor 的 `graphic.source` 支持 auto / none / registered（`:51`、`:230`） | **新版承接 source 部分**；只对发布能力开放的具体 Logo 节点有效，不等于旧双槽、连接符、整体缩放均完成 |
| U14 字号及 du/pt | 旧 TypographyTarget + FontSizeEditor 支持选中目标字号、复位 | GalleryFieldEditor 支持 DesignFontSize、inherit、du/pt 和范围（`:84`、`:202`、`:225`） | **部分承接**；切单位当前直接改单位和数值，不做保持视觉尺寸换算；旧跨槽批量 UI 未承接，列 G02 |
| U15 字体族、粗体、斜体、回退提示 | 旧 TypographyEditor、字体族列表及样式切换；`GalleryView.axaml:640`、`:711`、`:728` | 新版 familyId 仅在声明值为 string 时可普通输入；weight 是 int、slant 是 enum，未被 IsSupported 通用数值/字符串分支接纳 | **缺口阻塞 G02/G03**；不能把字段目录存在解释成字体选择器、B/I、混合值及回退提示可用 |
| U16 文字颜色与自动前景 | TextColorEditor 的颜色模式、预设、复位；`GalleryView.axaml:823` | 新版 typed ForegroundSpec 不属于现有 IsSupported 集合 | **缺口阻塞 G03**；颜色意图的选择、复位和 readonly/hidden 行为需在新入口承接 |
| U17 InfoBar 方向、Overlay 位置 | InfoBarPositionEditor / OverlayPositionEditor | frame 侧的 InfoBar 归属与 FramePlacement.span 是定义结构，只有 Studio 可改；Overlay 的 anchor / offset 等在现有发布属性目录内 | **结构控件明确退役 + 已发布字段承接**；旧换边入口由 Studio frame / placement 编辑承接，不增 Gallery side/span 字段；Overlay 已发布 typed 字段的控件列 G04 |
| U18 Logo 缩放、连接符、多 Logo 编辑 | LogoEditor / LogoConnector / PercentagePropertyEditor | v8 用独立 Logo/Text 节点；Logo 尺寸用非根 node.size.width/height，source 用 graphic.source，连接符用 text.content；增删节点和布局归 Studio | **旧整体倍率/双槽假设退役 + 已发布字段承接**；不新增 graphic.size 或旧 logoScalePercent；现有节点尺寸、文字和 source 依能力在 Gallery 编辑，G01/G04 只涵盖这些已存在的字段 |
| U19 边框、padding、侧栏尺寸、背景模糊/阴影 | SpacingEditor / BackgroundEditor；`GalleryView.axaml:428` 起 | 整体 background、InfoBar.background、frame 边框颜色/厚度是 Studio 定义；Gallery 可发布 placement.thickness、container.padding/background/border、placement.inset 等现有字段；旧 shadow 无对应 v8 属性 | **Studio 承接定义 + 已发布字段承接**；旧 Gallery 整体背景/框边结构入口退役，shadow 旧算法随旧视觉合同退役；G04 只补现有允许字段控件，不创建新的整体背景/框边/阴影 schema |
| U20 照片圆角开关和半径 | PhotoCornersEditor；旧 PhotoCornersSettings 的成组值 | 新定义字段是 canvas.photoCornerRadius，由 Studio 的模板设计检查器编辑；它不在 Gallery 能力目录。container.radius 只描述某容器圆角 | **旧 Gallery 圆角控件明确退役，Studio 承接**；使用 canvas.photoCornerRadius（0 表示无圆角），不新增 Gallery photoCornerRadius 属性，不把 container.radius 当作等价替代 |
| U21 单字段 Reset | 旧 slider / color 的默认值与模板实例快照重置语义混合 | `GalleryWorkspaceViewModel.Preview.cs:119`，候选仅移除指定 override，并校验实际照片上下文 | **新版承接**；恢复该 snapshot 的声明值，missing / inherit / 显式同默认值继续区分 |
| U22 整水印及 Content 分组 Reset | `MainViewModel.cs:876`、`:904`、`:938`；旧照片实例 Reset 恢复保存的 overrides 基线，独立旧会话走 WatermarkResetService | 新版只有逐字段 Reset；没有整实例/组 Reset 命令 | **缺口阻塞 G05**；不能以重新 Apply 同一模板代替，因为它新建 instanceId、清空覆盖并重新绑定来源 |
| U23 Undo / Redo | 旧模板应用及实例行为与新版语义不同 | `GalleryWorkspaceViewModel.cs:208` 只撤销最近一次 Apply，恢复原实例；无完整字段历史；Studio 有独立编辑历史 | **新版承接 Apply 撤销**；“完整 Gallery 字段历史”是既有未实现范围，不能声称已经支持，也不应为清旧代码顺带新建历史框架 |
| U24 勾选多张照片批量套用模板 | 旧照片会话与当前选择混合 | 新版捕获目标、逐照片验证、整批发布 | **新版承接**；选中改变、目标移除、实例修订、上下文变化不能使在途操作改目标或部分提交 |
| U25 同照片多字段提交与跨照片字段批量 | 旧 Content 多槽目标选择、Typography 批量；这是同照片内多目标，不是跨照片字段编辑 | 新版 ApplyFieldAsync 取当前照片所有 dirty 字段（`GalleryWorkspaceViewModel.Preview.cs:92`），不提供跨照片字段 UI | **部分承接 + 缺口阻塞 G02**；同照片旧批量交互需承接，跨照片字段 UI 是另列的既有未完成项；服务 CommitBatch 的存在不等于完成用户可操作的批量流程 |
| U26 未提交字段输入的切照片隔离 | 旧 ContentEditorSessionState 与 TemplateEditSession | 新版按 instanceId / revision 缓存 field editor，`GalleryWorkspaceViewModel.cs:251` | **新版承接**；移除旧会话前保留新字段缓冲测试，不将缓冲误归为库未保存状态 |
| U27 导航和关闭 | 旧浏览器 Modal / CloseConfirmed；旧 Logo / 圆角失焦提交 | 新版 Studio 关闭保护完整接入，但旧回调仍在；Workspace.RequestClose 目前只检查 Studio（`:78`） | **需迁移 G06**；当前 Gallery dirty 输入未有独立关窗确认；明确当前基线与后续政策，不能误称旧浏览器保护了新输入 |
| U28 释放、取消、失效与异步结果 | 旧 MainViewModel.Dispose 同时释放照片、bitmap、导出取消、缩略图和旧编辑器 | Gallery.Dispose 另取消新版预览；App.Exit Dispose DI 容器 | **保留共享 + 迁移 G06**；迁移对象所有权时确保一次释放、迟到结果丢弃，导出取消不因旧编辑器删除失效 |
| U29 旧格式、旧保存目录、旧预设默认值与旧截图等价 | TemplateBrowser / UserTemplate / WatermarkTemplate | v8 发布文档及独立快照已替代 | **明确退役**；保留用户文件原样不表示继续编译旧执行器，不自动删除旧用户数据 |

### 定义字段与 Gallery 能力的准确映射

以下所有权以 `docs/model-contract.md:355` 的固定 Gallery 属性目录和 `app/Services/Templates/Documents/TemplateCapabilityValidation.cs:41`、`:110`、`:122`、`:129` 为准。模板定义支持某字段，不表示该字段可作为 Gallery override；Gallery 只编辑有效 target 上被发布为 editable 的既有属性。

| 旧交互 / 设计意图 | v8 现有字段与目标 | 编辑所有者及本次去向 |
| --- | --- | --- |
| InfoBar 换到上/下/左/右；改变结构栏关联 | `TemplateDefinition.Frame.{Top,Right,Bottom,Left}` 的 InfoBarFrameEdge.PlacementId | **Studio**；改变 frame 侧引用属于结构编辑。旧 Gallery InfoBarPositionEditor 退役，不增加 `placement.side` |
| 栏跨照片或跨整个画布 | `FramePlacement.Span` | **Studio**；Gallery PlacementProperty 没有 span，旧 Gallery 方向/布局选项不能转换为任意 setter |
| 整体画布最小比例和扩展侧 | `DesignCanvas.MinimumAspectRatio`、`WidthExpansionSide` | **Studio**；保留定义设计与渲染，不扩 Gallery 属性目录 |
| 结构信息栏厚度 | `placement.thickness`，FramePlacement target，值为 fixed/content AxisSize | **Gallery 已有能力目录**；只在模板发布时可编辑，需承接 typed AxisSize 控件；默认厚度仍由 Studio 定义 |
| Overlay 尺寸、锚点、偏移、参考和裁切 | `placement.width/height/anchor/offset/reference/clip`，OverlayPlacement target | **Gallery 已有能力目录**；发布后承接 typed 字段控件；创建/移除 Overlay、改变 kind 归 Studio |
| 放置内缩和空内容处理 | `placement.inset/emptyBehavior`，Placement target | **Gallery 已有能力目录**；发布后按 Insets/enum 编辑，不能只用普通数字框 |
| 整体背景颜色或 blurredPhoto | `TemplateDefinition.Background`，SolidBackground / BlurredPhotoBackground | **Studio**；TemplateCapabilityTarget 仅允许 formatting.*，无模板 background 覆盖，旧 Gallery 全局背景模式控件退役 |
| InfoBar 整体表面背景 | `InfoBarDefinition.Background` | **Studio**；InfoBarCapabilityTarget 只支持文字样式。不得将该背景自动映射为子容器背景 |
| 容器局部背景、内描边、padding 与圆角 | `container.background/border/padding/radius`，ContainerNode target | **Gallery 已有能力目录**；背景/描边/Insets typed 控件需承接，radius 当前可用数值编辑；局部 blurredPhoto 的当前渲染限制另有已知诊断，不借本次扩展渲染能力 |
| 画布 frame 纯边框颜色和厚度 | `BorderFrameEdge.Color/Thickness`，位于 Frame 的某侧 | **Studio**；无 frame border 的 Gallery capability。container.border 是容器内描边，不是同一层框边 |
| 照片本身圆角 | `DesignCanvas.PhotoCornerRadius` | **Studio**；0 表示无圆角。该字段无 Gallery capability，且不等于 container.radius |
| 旧全局背景 shadow 百分比 | 固定 v8 定义与能力目录无该属性 | **明确退役旧算法/旧视觉承诺**；无需新增 shadow schema。若未来需要阴影则独立设计，不作为旧代码退出的条件 |
| 单个 Logo 尺寸 | `node.size.width/height`，非根 LogoNode target，值为 AxisSize | **Gallery 已有能力目录**；根节点 size 受禁用。没有 `graphic.size` 或旧统一倍率字段，不机械恢复旧设计单位 |
| Logo source、Icon asset、图形着色/透明度 | `graphic.source/assetId/tint/opacity`，各自受 LogoNode/IconNode kind 限定 | **Gallery 已有能力目录**；source 当前有控件，tint typed 控件需承接，opacity 为数值；改节点 kind 或添加第二 Logo 归 Studio |
| 双 Logo 的连接符文字 | 独立 TextNode 的 `text.content` | **Gallery 已有能力目录**；发布后承接文字内容编辑；连接符是否存在、节点位置、两个 Logo 的组合结构归 Studio |
| 通用模板级显示/格式政策 | `formatting.locale/cameraModelSymbols/onMissing`，Template target | **Gallery 已有能力目录**；它们是 Template target 仅有的固定属性，不开放整个定义的任意字段 |

Studio 的现有编辑入口是 `app/ViewModels/StudioDesignInspectorViewModel.cs:35` 的 template 属性树（包含 Canvas、Background、Frame）、`:49` 的节点属性树、`:56` 的 placement 属性树和 Composition 工作区；模板级 Common/Template 分组实际展示 Canvas / Background / Frame（`:64`、`:73`）。以上明确归属不要求新增 schema 属性，也不要求在 Gallery 再造完整 Studio 检查器。

### 迁移缺口与独立产品待办

- **G01 复杂文本编辑**：旧内容 token、分隔符、可选字段开关及 formatter/组合编辑在新版 Gallery 的实际承接范围。已有“保持模板内容”只避免破坏原内容，不提供编辑功能。
- **G02 批量与字号交互**：旧同照片多内容目标选择、混合值、批量字号/样式不等于新“提交当前照片所有 dirty 字段”，这些旧行为需承接。跨照片字段 UI 与保持效果的 du/pt 换算是既有未完成项，不能误写成旧功能已经存在；本次不因此自动扩大阻塞范围。
- **G03 字体与颜色控件**：字体族选择/样式、颜色 typed 值与回退提示需实际控件和测试。当前 IsSupported 只有 TextContent / FontSize / LogoSource / bool / double / string，int、enum、Insets、颜色等不能自动获得完整控件。
- **G04 现有可发布字段的控件承接**：范围限于上述映射表中已有的 Gallery 属性（如 placement.thickness/anchor/offset、node.size.width/height、container.padding/background/border、graphic.tint）。只对有效 target 上明确发布的 editable 字段补齐 typed 控件。frame 换边/span、整体背景、InfoBar 背景、frame 纯边框与 canvas.photoCornerRadius 的编辑所有者明确为 Studio；旧 Gallery 对应结构控件退役，不新增 side/span/photoCornerRadius/整体 background/frame border/shadow 属性，也不将 container.radius 解释为照片圆角。
- **G05 整体/分组 Reset**：定义“清空全部实例覆盖恢复当前 snapshot”与旧“恢复保存 overrides”差异；不能用重新应用模板或逐字段按钮的集合宣称已经等价迁移。
- **G06 导航、关闭与资源所有权**：移除旧 Modal / CloseConfirmed 订阅和旧提交回调；明确 Gallery 待提交输入与导出期间关闭的既有行为和目标要求。当前关闭保护不覆盖 Gallery 字段缓冲，App 退出负责服务释放。
- **G07 整实例启用开关（独立产品待办）**：v8 的 `node.enabled` 只影响发布能力指定的节点；`GalleryWatermarkInstance` 没有整实例 Enabled 状态，当前 Inspector 也没有整实例开关。参考图中的 Watermark toggle 是产品目标缺口；不能由节点开关推断已承接，也不能误写为当前旧界面已有整实例开关。它不因为本次退役旧代码而自动成为迁移阻塞项，须另列产品任务。

以上是迁移前应有明确去向的能力，不要求把项目恢复、资源版本锁、条带化大图或完整 Gallery 撤销历史等所有后续产品功能一次实现。最终取舍在阶段一主报告的决策表记录；第一阶段仅确认缺口和阻塞关系。

## 3. 精确候选删除文件清单

所有动作都是后续计划。阶段二删除旧 View 时，相应 XAML 节点、事件处理器、测试和生命周期调用必须在同一阶段迁移。阶段三删除旧 VM 时，必须完成 U01–U07/U28 的共享职责提取，并处置 G01–G06；不能只修改引用后保留第二套宿主。针对声明类型的静态词法引用调查，仅用来建立候选闭包，不能代替编译和行为测试。

| 文件（逐个列明） | 计划阶段 | 先决条件 |
| --- | --- | --- |
| `app/Views/TemplateBrowserView.axaml` | 2 | 新库浏览 UI 保留；Gallery 旧视图节点与旧初始化分支移除 |
| `app/Views/TemplateBrowserView.axaml.cs` | 2 | 对应旧 View 退出；焦点/上下文菜单行为由新库测试覆盖 |
| `app/Views/TemplateDialogView.axaml` | 2 | 旧库保存/命名/删除/关闭确认入口全解除；Studio 现有模态继续保留 |
| `app/Views/TemplateDialogView.axaml.cs` | 2 | 对应 View 退出；窗口和 Workspace 不再订阅旧确认事件 |
| `app/Views/TemplateThumbnailView.axaml` | 2 | 只被旧 TemplateBrowserView 使用的卡片退出；新版 TemplateLibraryCardView 保留 |
| `app/Views/TemplateThumbnailView.axaml.cs` | 2 | 对应 View 退出；新版缩略图加载服务不被连带删除 |
| `app/ViewModels/TemplateBrowserViewModel.cs` | 3 | 旧视图、宿主和生命周期引用解除；旧保存/关闭专属测试处置 |
| `app/ViewModels/TemplateBrowserEntryViewModel.cs` | 3 | 旧浏览器闭包解除；新 StudioLibraryEntryViewModel 保留 |
| `app/ViewModels/TemplateBrowserGroupViewModel.cs` | 3 | 旧浏览器闭包解除；新分类浏览保留 |
| `app/ViewModels/InfoBarPositionEditorViewModel.cs` | 3 | frame 换边明确归 Studio，旧 Gallery 结构入口退役；MainViewModel 不再创建旧编辑器，不要求新增 Gallery side/span 能力 |
| `app/ViewModels/InfoBarPositionOptionViewModel.cs` | 3 | 对应旧编辑器与旧 XAML DataTemplate 解除 |
| `app/ViewModels/OverlayPositionEditorViewModel.cs` | 3 | U17/G04 处置；旧编辑器构造解除 |
| `app/ViewModels/OverlayPositionOptionViewModel.cs` | 3 | 对应旧编辑器与旧 DataTemplate 解除 |
| `app/ViewModels/LogoEditorViewModel.cs` | 3 | 保留现有 graphic.source 和已发布 node.size 等字段，组合结构归 Studio；旧统一倍率/双槽假设退役；关闭窗口不再访问旧 SizeEditor |
| `app/ViewModels/LogoSlotEditorViewModel.cs` | 3 | 旧 Logo 编辑器闭包解除 |
| `app/ViewModels/LogoConnectorEditorViewModel.cs` | 3 | 连接符由 TextNode.text.content 在发布能力下承接，节点增删/布局归 Studio；旧 Logo 编辑器闭包解除 |
| `app/ViewModels/LogoPickerOptionViewModel.cs` | 3 | 旧 Logo 编辑器及旧 XAML DataTemplate 解除 |
| `app/ViewModels/ContentEditorViewModel.cs` | 3 | 文件含多个内容 item/token/option/separator 类型；旧 ContentSection/Logo 依赖也全解除，G01/G02 处置 |
| `app/ViewModels/ContentSectionEditorViewModel.cs` | 3 | 同文件含 InfoBar/Slot 等类型；旧 XAML、焦点处理、旧会话状态与 Typography 互相引用全解除；G01/G02/G05 处置 |
| `app/ViewModels/TypographyEditorViewModel.cs` | 3 | 同文件含 Target/FontOption/FontFamilyOption 等类型；旧 Content 和 XAML 闭包解除；G02/G03 处置 |
| `app/ViewModels/FontSizeEditorViewModel.cs` | 3 | 旧 Typography 解除；保留字号、范围、输入错误和 Reset 的有效测试语义 |
| `app/ViewModels/TextColorEditorViewModel.cs` | 3 | G03/G05 已处置；同文件 TextColorPresetViewModel 的旧 XAML 引用解除 |
| `app/ViewModels/SpacingEditorViewModel.cs` | 3 | 已发布 placement.thickness / container.padding 等既有字段按 G04 承接；frame 纯边框及画布设计归 Studio，旧百分比假设退役 |
| `app/ViewModels/PercentagePropertyEditorViewModel.cs` | 3 | 旧 Logo/Spacing/Background 及 GalleryView 事件处理闭包解除；勿连带删除当前 Output 共用的 SliderValue 控件 |
| `app/ViewModels/BackgroundEditorViewModel.cs` | 3 | 整体 Background 与 InfoBar 背景归 Studio；旧全局背景/阴影 Gallery 控件退役；容器已发布 background 字段按 G04 承接 |
| `app/ViewModels/BackgroundModeOptionViewModel.cs` | 3 | 旧背景编辑器及旧 DataTemplate 解除 |
| `app/ViewModels/PhotoCornersEditorViewModel.cs` | 3 | canvas.photoCornerRadius 明确由 Studio 现有模板检查器承接，旧 Gallery 控件退役；关闭、切图、失焦不再调用旧 Commit，不新增 schema |
| `app/ViewModels/MainViewModel.Gallery.cs` | 3 | 旧 Gallery 实例、重置、模板会话与所有调用者退役 |
| `app/ViewModels/MainViewModel.V8Gallery.cs` | 3 | 本文件是当前生产桥接，不是纯旧代码；把尺寸预算、预览发布、导出状态与取消移交唯一新会话后才能删除 |
| `app/ViewModels/MainViewModel.cs` | 3 | U01–U07/U28 迁出到唯一会话；所有 XAML/代码/测试不再依赖旧宿主，旧执行分支和服务构造一起解除 |

本清单共 **30 个源文件**（旧 View 6 个、旧浏览器与编辑器 VM 21 个、旧 MainViewModel partial 3 个）。不预定批量重命名或移动这些文件到 Legacy/Compatibility 目录；目标是功能承接后退出应用工程，不是改变路径后继续编译旧实现。

## 4. 必须原地编辑或保留的文件

| 文件 / 类型 | 处理边界 |
| --- | --- |
| `app/App.axaml.cs` | 保留应用与 DI 生命周期；移除旧 EnableLiveContentEditing 调用 |
| `app/Views/MainWindow.axaml` | 保留工作区头部、两个正式工作区、设置、窗口控件及全局确认层；更新 Gallery DataContext 路径 |
| `app/Views/MainWindow.axaml.cs` | 保留窗口行为、About 和 Studio 关闭保护协调；移除旧浏览器 CloseConfirmed 与旧编辑器 Commit 调用 |
| `app/ViewModels/WorkspaceViewModel.cs` | 保留两个工作区、草稿应用、保存与关闭协调、库刷新；移除旧浏览器的模态与事件依赖 |
| `app/Views/GalleryView.axaml` | 保留画布、三栏、胶片带、Output、ImageData、底部导出与应用；删除旧浏览器、Watermark、Content、旧模板对话框节点和双路开关 |
| `app/Views/GalleryView.axaml.cs` | 保留原生交互职责：文件夹/文件选择、视口、指针捕获、胶片带、剪贴板；删除旧内容/字体/圆角/比例字段事件处理并替换绑定类型 |
| `app/ViewModels/GalleryWorkspaceViewModel.cs` 及其 Inspector / Library / Presentation / Preview / SelectionPreview / Thumbnails partial | 正式 v8 实现保留；替换 Session 类型和旧桥接调用、补齐明确保留的能力；无需再增加一套 v8 工作区 |
| `app/ViewModels/ImageItemViewModel.cs` | 保留照片身份、版本、源图缩略图与效果缩略图；删除旧 WatermarkInstance 属性，保留唯一新实例 |
| `app/ViewModels/ImageDataViewModel.cs` | 共享 EXIF 显示与覆盖能力保留；回调接入新会话 |
| `app/ViewModels/ImageDataEditDraftViewModel.cs` | 共享元数据输入状态保留；不归旧模板编辑器退役范围 |
| `app/ViewModels/OutputEditorViewModel.cs`、`app/ViewModels/OutputFormatOptionViewModel.cs` | 当前输出设置与格式 UI 保留复用 |
| `app/Views/SliderValueEditor.axaml`、`app/Views/SliderValueEditor.axaml.cs`、`app/Views/SliderValueInput.cs`、`app/Views/SliderResetBehavior.cs` | 当前 Output JPEG 质量仍真实使用（GalleryView:1175、:1183），不能随旧 Inspector 删除 |
| `app/ViewModels/ViewModelBase.cs` | Gallery / Studio 共用基础能力保留 |
| `app/ViewModels/StudioWorkspaceViewModel*.cs`、`Studio*ViewModel.cs`、`app/Views/Studio*.axaml(.cs)` | 新版工作区保留；仅更改被共享会话提取影响的边界，不重做结构编辑器 |
| `GalleryFieldEditorViewModel`、`GalleryFieldEditorView`、`GalleryV8InspectorView`、`GalleryV8LibraryView`、`TemplateLibraryCardView`、`TemplateLibraryFiltersView`、`TemplateLibraryBrowserViewModel`、`GalleryTemplateLibraryViewModel`、`StudioLibraryEntryViewModel` | 新版库与实例 UI 保留并完成能力承接，名称中的 V8 不是旧架构证据；是否后续单独统一命名不作为本阶段批量移动授权 |

## 5. 本范围的测试迁移接口

下表给测试总清单提供具体功能归属；实际执行报告及整个测试工程的逐文件分类由阶段一主报告索引。不能把所有引用 MainViewModel 的测试一概删除。

| 测试文件 / 组 | 应保留的行为 / 应修改的旧依赖 |
| --- | --- |
| `GalleryWorkspaceLayoutTests.cs`、`GalleryTemplateLibraryTests.cs`、`GalleryInspectorGroupingTests.cs` | 保留正式工作区布局、搜索、选择与输入缓冲；最终断言旧控件不存在，而不是不可见 |
| `GalleryCandidatePreviewTests.cs`、`GalleryV8WorkspaceIntegrationTests.cs`、`GalleryV8TransactionTests.cs`、`GalleryV8InstanceTests.cs`、`GalleryFieldEditorTests.cs`、`GalleryMissingFieldTests.cs` | 保留 v8 实例隔离、候选预览、事务、取消与 typed 值；用新会话替换测试夹具中的 MainViewModel；旧旁路拒绝用例在 API 删除后改为唯一生产入口的结构/行为验证 |
| `WorkspaceNavigationTests.cs`、`WorkspaceLibraryRefreshTests.cs`、`StudioPhotoEffectOpenTests.cs` | 保留 Studio 未保存、保存并发、导航及库刷新；`Exit_guard_reveals_a_gallery_dialog_even_when_it_locks_navigation` 依赖旧浏览器，需要替换而不是恢复旧对话框 |
| `ImageDataTests.cs`、`ImageDataEditorTests.cs`、`PreviewViewportInteractionTests.cs`、`PreviewViewportTransformCalculatorTests.cs` | 保留元数据、复制、缩放/平移；前者宿主依赖迁移，后者纯规则继续原样复用 |
| `ContentEditingTests.cs`、`ContentDraftSessionTests.cs`、`ContentBatchSelectionTests.cs`、`ContentApplyToDropdownTests.cs`、`ContentToolbarBatchIntegrationTests.cs`、`ContentInspectorRefreshContractTests.cs`、`ContentFontFallbackHintTests.cs` | 提取待承接的 token/批量/样式/焦点/缓冲等用户行为作为 G01–G03 验收；旧 WatermarkTemplate/ContentSection 类型断言可退役，不以删除测试代替承接功能 |
| `TypographyTests.cs`、`TypographyToolbarTests.cs`、`TypographyBatchEditorTests.cs`、`BackgroundPropertyTests.cs`、`SpacingEditorViewModelTests.cs`、`PhotoCornersTests.cs` | 对照 G02–G04 与所有权映射表迁移有效语义；整体背景、frame 纯边框、照片圆角的编辑验收归 Studio，只有固定可发布字段验收归 Gallery；旧 Gallery 结构控件/阴影算法专属合同随旧实现退役，不机械搬旧单位、旧预设 ID 和布局断言 |
| `GalleryContentResetTests.cs`、`GalleryOverrideResetServiceTests.cs`、`WatermarkResetTests.cs`、`SliderPropertyResetTests.cs` | 与 G05 新 Reset 定义核对；旧保存 overrides 基线语义的去向需写清，不能用同模板 Apply 通过测试 |
| `SliderValueEditorTests.cs`、`SliderResetBehaviorTests.cs` | 当前 Output 在用，继续保留和运行 |
| `TemplateBrowserTests.cs`、旧用户库保存与模板会话测试 | 旧 UI/旧文件格式专属合同随其明确退役；Studio 的新仓库保存、失败原子性、冲突和未保存保护继续作为独立正式验收 |

## 6. 阶段二至三的核对顺序

1. 先确认功能表 U12–U22/U25 的承接范围与 G01–G06 的决策责任；当前缺口保持可见。G07 及字号换算、跨照片字段 UI 独立排期，不冒充旧能力迁移阻塞。
2. 阶段二移除旧视图节点、旧对话框、旧初始化回退和窗口/Workspace 的旧生命周期引用；共享 Output、ImageData、Slider 控件保留。
3. 阶段三把照片、元数据、视口、输出/取消、语言及资源所有权迁入唯一 Gallery 会话，直接由 Gallery 工作区持有，不再创建旧模板编辑器。
4. 处置 30 个候选文件及其测试依赖；移除 ImageItem 双实例属性和 UsesV8Gallery/AttachV8Gallery 桥接；不建立永久 Legacy 运行时路径。
5. 按正式入口验证照片切换、导出、异步过期、关闭、Studio dirty 保护和共享资源释放。只有编译消除旧依赖且行为验收通过，才将候选状态改为“已退役”。
