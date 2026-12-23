# UI Design Tokens 与尺寸收口规范

整理日期：`2026-12-23`。本文是 Parergon 桌面端界面度量、Token 命名、派生公式、例外白名单与渐进式收口路线的单一事实源（Single Source of Truth）。工作区结构与控件选型见[界面开发规范](UI_Dev.md)，基础样式与令牌实现落点为 `app/Themes/Controls.axaml`。

## 1. 设计定位与基本原则

Parergon 面向**高密度桌面生产力工具**场景（`300px` 窄侧栏检查器、高密度属性表单、一体化复合输入控件与双工作区）。本规范以 **4px 基础栅格**为骨架，但**不机械套用** Fluent 2 / Material Design 的宽松尺寸，而是显式定义以下三条原则：

1. **双层度量结构**：严格区分**基础栅格（4px 倍数）**与**有明确语义边界的微调例外（`2px` / `6px` 等）**。不得为迎合 4px 栅格强行放大紧凑控件间距，破坏窄侧栏信息密度。
2. **语义优先于数值**：每个 Token 绑定明确的使用场景与禁用边界；禁止在同一档位内使用“或”字并列多组数值，防止再次漂移。
3. **禁止机械替换硬编码**：落地到 `Controls.axaml` 与各视图前，必须先判别现有硬编码属于**标准档位**、**派生内槽**、**白名单契约**还是**历史漂移值**，再决定复用 Token、归并数值或保留原状。

---

## 2. Token 定义总表

> 说明：状态列中**现有**表示已在 `app/Themes/Controls.axaml` 定义；**待增**表示待后续阶段补齐（P0 阶段已补齐全部核心与微调令牌）。

### 2.1 间距（Spacing & Micro Spacing）

| 分类 | Token 键名 | 数值 | 状态 | 适用场景 | 禁止 / 收口说明 |
| --- | --- | --- | --- | --- | --- |
| 微调 | `Spacing.Micro` | `2` | 现有 | 轨道内边距（`Border.segment-track`）、紧邻图标与标签光学微调、紧凑网格最小缝隙 | 不用于常规表单行距或控件组间距 |
| 基础 | `Spacing.XS` | `4` | 现有 | 紧凑按钮/芯片组间距、示意图四边缝隙（`StudioLayoutDiagram`）、标签与微图标间距 | — |
| 微调 | `Spacing.Compact` | `6` | 现有 | 图标与文字常规间距、成对双输入列间距（留白 X/Y、最小/最大、裁剪芯片网格）、紧凑工具条元素间距 | 仅限窄栏与高密度紧凑区域，不用于大区块分组 |
| 基础 | `Spacing.S` | `8` | 现有 | **同组控件默认间距**、检查器标准表单行距与标签列间距（`72px` 列 + `8px`）、独立导航图标与文字间距 | — |
| 基础 | `Spacing.M` | `12` | 现有 | 侧栏检查器内不同内容组间距（常配合 `1px` 分割线）、模板列表区块间距 | 现有分散的 `10px` 间距优先按语义归并至 `8` 或 `12` |
| 基础 | `Spacing.L` | `16` | 现有 | 独立内容区（设置页/对话框）内常规内容组间距 | — |
| 基础 | `Spacing.XL` | `24` | 现有 | 独立页面/弹窗大区块间距、预览区外留白（`Margin.Preview`） | — |
| 基础 | `Spacing.XXL` | `32` | 现有 | 空状态或独立全页展示区大段分隔 | — |

### 2.2 控件高度（Control Height）

核心输入与操作体系收敛为 **Compact (`28`) / Standard (`32`) / Large (`40`)** 三主档，不引入 `36px` 独立档；同时保留两个严格受限的下探微档位 **`Micro (20)` / `Small (24)`** 以承接高密度工具界面的真实刚需。

| 档位 | Token 键名 | 数值 | 状态 | 适用场景 | 严格边界 |
| --- | --- | --- | --- | --- | --- |
| 微型 | `Control.Micro` | `20` | 现有 | 全局状态栏内交互触发器/操作钮（`status-bar-*`）、顶栏 `DEV`/更新胶囊、标签删除钮（`gallery-chip-remove`）、输入框清除钮（`image-data-clear-toggle`） | **严禁**用于常规工具栏、表单或主操作区，避免点击热区过窄 |
| 小型 | `Control.Small` | `24` | 现有 | 对象卡片标题栏微操作钮（`gallery-card-action`、`gallery-field-reset`、`gallery-split-toggle`）、照片信息顶栏微操作钮（`image-data-action`）、浮层次级小按钮（`diagnostic-flyout-copy`）、**嵌套轨道内选中胶囊下限** | 仅限卡片内/浮层内辅助动作及轨道内胶囊，不作常规输入框高度 |
| 紧凑 | `Control.Compact` | `28` | 现有 | 筛选按钮（`gallery-filter` / `studio-filter`）、搜索框、照片信息紧凑表单（`image-data-input-shell` 与底栏按钮）、检查器图标操作钮（`inspector-icon-action`）、折叠头（`studio-inspector-expander`、`image-data-group`、`gallery-block-expander`）、下拉选项行、单层预览子栏钮、紧凑锚点选择器（`OverlayAnchorPicker.compact`）与裁剪预设芯片 | 高密度表单与辅助工具条主力高度 |
| 标准 | `Control.Standard` | `32` | 现有 | 常规输入框（`TextBox`）、下拉框（`ComboBox`）、`NumericUpDown`、`Slider`、常规按钮、全部一体化复合输入控件（`UnitNumberField` / `SizeModeEditor` / `FontSizeEditor` / `LogoSizeEditor` / `ColorModeEditor` / `ColorField`）、与标准表单同行的图标开关（`layout-toggle`）、主工具栏图标钮、设置窗侧栏导航项 | 检查器与主工具栏默认高度 |
| 大型 | `Control.Large` | `40` | 现有 | 少量需视觉突出的主操作触发器或内含缩略图的复合触发器（如含 `60×28` 预览块的 `gallery-logo-trigger`） | 保持克制，不用于普通文本按钮 |

#### 派生内槽与嵌套轨道公式（禁止当作独立高度档位）

以下尺寸由父壳体几何推导而来，不单独设立 Control Height 档位：

1. **有边框壳体内槽**：`InnerHeight = OuterHeight - 2 × BorderThickness`
   - `32px` 标准壳体（`Border=1`）→ 内嵌无边框 `TextBox` / 触发钮为 **`30px`**（如 `composite-input-box`、`composite-input-trigger`、`gallery-color-hex`）。
   - `28px` 紧凑壳体（`Border=1`）→ 内嵌无边框 `TextBox` 为 **`26px`**（如 `image-data-inner-input`）。
2. **嵌套分段轨道（带内嵌选中胶囊）**：内部胶囊高度必须满足 **`InnerCapsule >= 24px` (`Control.Small`)**，否则该轨道不得降档至 `28px`，必须归入 `32px`：
   - **无边框轨道**（如 `Border.segment-track`，`Border=0`、`Padding=2`）：`InnerCapsule = TrackHeight - 4`。
     - `TrackHeight = 28` → 内胶囊 **`24px`**（`Control.Small`，满足下限，可用于 Studio 预览子栏 `studio-centre-mode-track` 与 `studio-density-track`）。
     - `TrackHeight = 32` → 内胶囊 **`28px`**（`Control.Compact`，用于常规排版工具条轨道）。
   - **有边框轨道**（`Border=1`、`Padding=2`，上下共扣 `6px`）：`28px` 外框仅余 `22px`（`< 24px`，禁止），若需承载标准字号或 `14–16px` 图标，外框须归入 **`32px`**（内胶囊 `26px`）或改用无边框轨道。
3. **自适应多行卡片按钮**：包含两行及以上文本的按钮（如 `Button.layout-edge`、`Button.starter-option`、`Button.studio-template`、`Button.settings-option-card`）必须显式覆盖全局 `Button` 定高，设置 **`Height = NaN`**，仅以 `MinHeight` 控制下限。

### 2.3 图标尺寸（Icon Size）

| Token 键名 | 数值 | 状态 | 适用场景 |
| --- | --- | --- | --- |
| `Icon.Small` | `14` | 现有 | 紧凑表单前缀图标、折叠箭头、下拉勾选标记、卡片内副图标、提示条图标 |
| `Icon.Standard` | `16` | 现有 | 工具栏图标、标准按钮图标、下拉展开箭头（`ChevronDown`）、检查器图标操作钮、导航图标 |
| `Icon.Large` | `20` | 现有 | 标题/面板强调图标、主入口图标 |
| `Icon.XLarge` | `24` | 现有 | 空状态图标、大尺寸对话框或展示卡片主图标 |

> 说明：现有零散的 `13px` / `15px` 图标在 P3 阶段归并至 `14px`（`Icon.Small`）或 `16px`（`Icon.Standard`）；`22px` 归并至 `20px` 或 `24px`。仅 `Micro (20px)` 级微控件内部（如状态栏 11px 图标、分裂钮 11px 小箭头、小复位钮 12px 图标）允许保留 `12px` 作为受限微图标例外（现有 `11px` 建议在 P3 收口至 `12px`）。

### 2.4 圆角（Corner Radius）

| Token 键名 | 数值 | 状态 | 适用场景 |
| --- | --- | --- | --- |
| `Radius.None` | `0` | 现有 | 直角贴边容器、最大化/原生边框窗口根、主工作区页签 |
| `Radius.Small` | `3` | 现有 | 微徽标、标签芯片（`gallery-chip`）、缩略图内框、溢出检查格、九宫格单元 |
| `Radius.Control` | `6` | 现有 | 按钮、输入框、复合输入壳体、卡片、弹层容器（默认主力圆角） |
| `Radius.Large` | `8` | 现有 | 预览画布外框、拖拽提示浮卡、中等圆角胶囊徽标 |
| `Radius.Window` | `12` | 现有 | 非 BorderOnly 平台自绘窗口外框、模态对话框卡片 |

> 派生圆角公式（不单设 Token）：
> - **内贴合圆角**：`InnerRadius = max(0, OuterRadius - BorderThickness)` 或 `OuterRadius - TrackPadding`，例如 `6px` 壳体（`1px` 边框）内贴合触发钮取 `5px`，`6px` 轨道（`2px` 内边距）内嵌分段胶囊取 `4px`。
> - **全圆角胶囊**：`CornerRadius = Height / 2`（如 `20px` 徽标取 `10px`，`18px` 计数胶囊取 `9px`）。

### 2.5 面板与卡片内边距（Panel / Card / Header Padding）

严格拆分**容器四边等距 Body** 与 **标题栏/单行条非对称光学补偿**，杜绝同一 Token 下写“或”造成分叉。

#### A. 面板内边距（Panel Padding）

| Token 键名 | 数值 | 状态 | 适用场景 |
| --- | --- | --- | --- |
| `Padding.Panel.Compact` | `12` | 现有 | 主工作区侧栏面板（大纲栏、裁剪面板、导出设置、Gallery 预览页签） |
| `Padding.Panel` | `16` | 现有 | 中等独立容器或次级抽屉内容区 |
| `Padding.Panel.Page` | `24,20` | 现有 | 独立设置窗口右侧滚动内容区、模板浏览页头部主体 |
| `Padding.Panel.Dialog` | `24` | 现有 | 模态对话框主体卡片 |

> 说明：原 `Controls.axaml` 中未被引用的 `Padding.Inspector (20,24)` 已在 P0 阶段移除，侧栏双轨布局改由 2.6 节 `Inspector.*` 令牌承接。

#### B. 卡片主体内边距（Card Body Padding，四边等距）

| Token 键名 | 数值 | 状态 | 适用场景 |
| --- | --- | --- | --- |
| `Padding.Card.Compact` | `8` | 现有 | 小型弹出面板与微卡片主体（`gallery-anchor-panel`、`gallery-logo-panel`） |
| `Padding.Card.Standard` | `12` | 现有 | 侧栏标准卡片展开体（`GalleryObjectCardView` 内容区）、颜色弹层体（`BlockColorPicker`）、标准摘要卡片（归并现有 `10,8` / `10,7` / `12,8` / `12,9`） |
| `Padding.Card.Spacious` | `16` | 现有 | 独立页面或宽容器内的内容大卡片主体 |

#### C. 标题栏与单行条光学补偿内边距（Header / Strip Padding，固定写死）

| Token 键名 | 数值 | 状态 | 适用场景与几何核算 |
| --- | --- | --- | --- |
| `Padding.Strip.Compact` | `8,6` | 现有 | 紧凑单行提示条、只读备注条、代码槽（`studio-summary`、`image-data-readonly-note`、`diagnostic-code-well`，归并现有 `8,5`） |
| `Padding.CardHeader.Standard` | `12,8` | 现有 | 单行卡片标题栏、独立单行选项卡（`settings-option-card`）、侧栏底栏（`GalleryCropPanelView` 底栏）。内含 `24px` (`Small`) 图标钮时总高恰好 **`40px`**（对齐 `Control.Large`） |
| `Padding.CardHeader.Tall` | `12,10` | 现有 | 双行折叠卡片头（`GalleryObjectCardView` 与 `GalleryCropSummaryCard` 的 `ExpanderHeaderPadding`，满足对象卡片头 `MinHeight=56` 契约） |

### 2.6 检查器双轨布局规则（Inspector Track Layout）

检查器（默认宽 `300px`，`260–420px`）采用**正向双轨光学出血模型**，正式升格为一等布局规范（已被 `StudioInteractionViewTests` 与 `GalleryLiveInspectorLayoutTests` 契约锁定）：

| Token 键名 | 数值 | 状态 | 职责说明 |
| --- | --- | --- | --- |
| `Inspector.TrackBleed` | `6` | 现有 | 外层滚动容器水平边距，也是折叠标题条（`ExpanderHeader`）与右侧 `28px` 图标按钮（`inspector-icon-action`，内含 `16px` 图标，左右留白恰为 `6px`）向主轴外侧的光学出血量 |
| `Inspector.ContentInset` | `12` | 现有 | 表单正文、分割线、卡片的视觉左右边距（由外层 `6px` + 子项 `Margin="6,0"` 合成） |
| `Inspector.ScrollPadding` | `6,12,6,12` | 现有 | 检查器主滚动内容容器外边距（替代当前零散的 `6,12,6,14` 与 `6,10,6,14`，收口底部 `14px` 漂移值） |
| `Inspector.LabelColumn` | `72` | 现有 | 标准检查器单列表单标签列宽（配 `ColumnSpacing=8`）；`244px` 窄弹层用 `52px`（配 `ColumnSpacing=6`） |

---

## 3. 允许的例外白名单（一等契约，禁止机械改写）

下列非 4px 或非常规数值具有明确的几何与视觉必然性，**永久保留在白名单内，不属于 P0–P3 清理对象**：

| 例外项 | 当前数值 | 保留理由与关联契约 |
| --- | --- | --- |
| **全局底部状态栏高度** | `27px` | `27 = 1px 顶线 + 26px 偶数内容区`。内部承载 `20px` (`Control.Micro`) 控件时上下严格各 **`3px`** 整数对称居中；若强改 `28px` 会导致内容区变 `27px` 奇数产生 `3/4px` 错位。契约锁定于 `WorkspaceDiagnosticStatusBarTests.cs` 与 `StatusBarAspectRatioTests.cs` |
| **内槽与嵌套派生尺寸** | `30px` / `26px` / `5px` / `4px` | 按 2.2 / 2.4 节公式由父壳体扣除 `BorderThickness` 或 `TrackPadding` 严格派生 |
| **检查器 `6px` 光学出血双轨** | `6px` | 保证 `28px` 热区图标钮内的 `16px` 图标右缘与下方表单正文精确对齐，契约锁定于 `StudioInteractionViewTests.cs` 与 `GalleryLiveInspectorLayoutTests.cs` |
| **四边布局图窄列水平内边距** | 水平 `4px` | `StudioLayoutDiagram` 左、右两列仅 `64px` 宽，保持水平 `Padding=4`（单边净宽 `54px`）可防止“边框 20”等短摘要提前折行 |
| **非交互几何装饰件** | `1px` 线、`3px` 强调竖条、`4px`/`6px` 圆点、`5px` 分隔条热区 | 视觉分割线、卡片左缘选中条、脏数据圆点、状态指示灯、`GridSplitter` 命中热区，非间距/控件高度体系 |
| **工作区骨架尺寸与特殊复合高度** | 页签/子栏 `42px`、主工具栏 `44px`、对象卡头 `MinHeight=56`、样式条 `160px`、颜色弹层宽 `220px`、抽屉宽 `560px` | 属于窗口级布局骨架与特定业务容器尺寸，已与产品信息密度及契约测试绑定 |

---

## 4. P0–P3 分阶段收口路线图

遵循“**先建 Token → 逐项判别 → 同步测试**”的节奏，不一次性扫荡全仓：

### 阶段前置（已完成）
- **修复四边布局图上、下卡片文字贴底 Bug**：
  - 落点：`app/Themes/Studio.axaml`（`Button.layout-edge` 新增 `Height="NaN"`，`Padding` 改为 `4,6`）与 `app/Views/Studio/StudioCanvasInspectorView.axaml`（`StudioLayoutEdgeTop` / `StudioLayoutEdgeBottom` 设 `MinHeight="48"`）。
  - 验证：在 `StudioInteractionViewTests.cs` 补充上、下卡片高度覆盖内部 `StackPanel` 且不溢出的几何断言。

### P0：补齐 Token 并统一独立控件高度（`28 / 32px` 收口，已完成）
1. 在 `app/Themes/Controls.axaml` 落地 `Control.Micro (20)`、`Control.Compact (28)`、`Control.Large (40)`、`Spacing.Micro (2)`、`Spacing.Compact (6)`、`Icon.XLarge (24)`、`Padding.Panel.*`、`Padding.Card.*`、`Padding.CardHeader.*`、`Padding.Strip.Compact` 与 `Inspector.*` 令牌，并移除未使用的 `Padding.Inspector`。
2. **仅处理独立外框 `30px` 与零散 `26px` 控件**（保持 `32px` 壳体内部的 `30px` 派生内槽与 `28px` 壳体内部的 `26px` 派生内槽不动）：
   - **归入 `32px` (`Control.Standard`)**：`ToggleButton.layout-toggle`（`Studio.axaml`，与同行 `UnitNumberField` 齐平）。
   - **归入 `28px` (`Control.Compact`)**：
     - 单层控件：`Button.studio-sample-pill`、`Button.studio-sample-menu-item`、`Button.gallery-crop-preset-chip`、`Button.gallery-chip-option`、`TextBox.gallery-inline-number`、`Button.gallery-appearance-reset`、`Button.gallery-crop-pending-pill`、`OverlayAnchorPicker.compact`、`Theme.ImageDataGroupExpanderHeader`、`GalleryEnterCropModeButton`、`GalleryCropDoneButton`、`CopyUpdateCommandButton`。
     - 有边框壳体 / 分裂钮：`Border.studio-guides-split`（外框 `28px`，内按钮由 `Height - 2` 派生为 `26px`）、`Border.block-color-input-well`（外框 `28px`，内嵌 `TextBox.block-color-well-input` 派生为 `26px`）。
     - 无边框分段轨道：`Border.studio-centre-mode-track`、`Border.studio-density-track`（无边框 `Padding=2`，外框 `28px` → 内胶囊 **`24px` = `Control.Small`**，满足 `>= 24px` 硬约束）。
   - **归入 `24px` (`Control.Small`)**：`Button.image-data-action`（匹配 `14px` 图标，并在 `MinHeight=40` 顶栏中上下严格对称留白 `8px`）。
   - **保留原状（非独立条形控件）**：`Button.gallery-anchor-cell (38×30)`（九宫格空间网格单元）、`Border.gallery-chip (26px)`（`36px` 芯片框内嵌标签）、`Border.image-data-notice-bar (MinHeight=26)`（非交互只读提示条，留待 P1/P2 随提示条内边距评估）。
3. **契约锁定**：新增 `tests/Parergon.TemplateContractTests/DesignTokensContractTests.cs` 锁定全部 Token 与 P0 控件高度/派生内槽契约，并同步更新 `GalleryObjectCardLayoutTests.cs` 紧凑锚点高度断言与 `GalleryWorkspaceLayoutTests.cs` Studio 预览子栏控件高度断言。

### P1：统一卡片内边距 & 提升 Spacing Token 复用率（已完成）
1. **同类卡片 Padding 归并**：
   - 将多行卡片主体 `gallery-crop-info-card (10,8)`、`aspect-detail-neighbor (10,8)` 与弹窗滚动卡（`UpdateDialogReleaseNotes` / `GalleryImportErrorDialogListBorder`）统一归并至 `Padding.Card.Standard (12)`；将单行摘要/反馈条与画幅详情卡 `export-summary-card (10,8)`、`gallery-batch-hint (10,7)`、`settings-feedback (10,8)`、`AspectFlyoutRulerCard (12,9)`、画幅明细卡 `(12,8)` 与 `UpdateManualCommandBorder` / `UpdateErrorBanner` 统一归并至 `Padding.CardHeader.Standard (12,8)`。
   - 将 `Border.diagnostic-code-well` 默认内边距统一设为 `Padding.Strip.Compact (8,6)`（`DiagnosticDetailCardView` 移除 `8,5 / 8,6` 硬编码），并让 `studio-summary`、`image-data-readonly-note` 与设置页主题三色摘要条统一引用 `Padding.Strip.Compact (8,6)`。
   - 将 `Button.settings-option-card`（清除主题预设卡上的局部 `10,8` 覆写）、`AboutUpdatesBar` 与 `GalleryCropPanelView` 底部栏（`GalleryCropFooterBar`）统一至 `Padding.CardHeader.Standard (12,8)`；将双行对象卡头 `ExpanderHeaderPadding` 收口至 `Gallery.axaml` 中 `Expander.gallery-object-expander` 的 `<Style.Resources>` 统一绑定 `Padding.CardHeader.Tall (12,10)`（清理三处视图重复声明）。
2. **提升 Spacing / Padding Token 复用率**：
   - 逐文件核查并改造 `Controls.axaml`、`Gallery.axaml`、`Workspace.axaml`、`GalleryInspectorView`、`GalleryObjectCardView`、`GalleryFieldEditorView`、`GalleryCropPanelView`、`ExportSettingsFormView`、`GalleryView`、`StudioCanvasInspectorView`、`StudioObjectInspectorView`、`StudioOutlinePaneView`、`StudioView`、`SettingsWindow`、`BlockColorPicker`，统一复用 `{DynamicResource Spacing.*}` 与 `{DynamicResource Padding.*}`（`14px`、`5px` 与底部 `14px` 边距等漂移值保留给 P2 集中收口）。
3. **契约锁定**：在 `DesignTokensContractTests.cs` 新增 P1 卡片/提示条/代码槽/折叠头内边距契约测试，并在 `SettingsWindowTests.cs` 补充 `settings-option-card`、`settings-feedback` 与 `AboutUpdatesBar` 的 `Padding.CardHeader.Standard` 断言。

### P2：奇数值与中间漂移值逐项清理 + 双轨布局显式化（已完成）
1. **漂移值归并**（`StatusBar = 27px` 保留在白名单内，不修改）：
   - `14px` 间距/边距：`GalleryCropPanelView`、`StudioObjectInspectorView` 与 `StudioQuickProperties`（`Spacing=14` → `Spacing.M (12)`）、检查器底部边距（`6,12,6,14` / `6,10,6,14` → `Inspector.ScrollPadding (6,12,6,12)`）、状态栏与顶栏品牌区水平边距（`14,0` → `12,0`）、照片栏头/尾边距（`14,12,12,10` → `12,12,12,8`，`14,8,8,10` → `Padding.CardHeader.Standard (12,8)`）、设置页卡片行边距与间距（`14,12` / `14,10` → `16,12`，`ColumnSpacing=14` → `Spacing.M (12)`，关于页头部 `Spacing=14` → `Spacing.L (16)`）。
   - `19px` / `3.5px`：`Border.aspect-unit-track` 与 `Button.aspect-unit-segment` 改为无边框 `24px (Control.Small)` 轨道（`Padding=2`、`CornerRadius=5`）+ `20px (Control.Micro)` 内段 + `3px (Radius.Small)` 圆角。
   - `7px` / `9px` / `11px` 内边距：`OverlayAnchorPicker.compact` 触发钮（`7,0,0,0` → `6,0,0,0`）、`BlockColorPicker` 输入槽 `ColorInputWell`（`7,0,6,0` → `6,0`）、`studio-centre-mode-segment`（`9,0` → `8,0`）、`SettingsActiveThemeBadgeHost`（`6,0,9,0` → `6,0,8,0`）、`image-data-footer-secondary`（`11,0` → `12,0`）。
   - `5px` 间距与微内边距：`AspectRatioDetailCardView`、`AspectRatioStatusBarView`、`DiagnosticDetailCardView`、`MainWindow` 顶栏徽标与 `TemplateLibraryCardView` 的 `Spacing=5` 收口至 `Spacing.XS (4)` 或 `Spacing.Compact (6)`；`Button.outline-canvas`（`8,5`）收口至 `Padding.Strip.Compact (8,6)`。
   - 零散 `22px` 按钮：`Button.image-data-add-make` 与 `SettingsActiveThemeBadgeHost` 归并至 `Control.Small (24)`（徽章圆角同步为 `12`），`Button.theme-preset-delete` 归并至 `Control.Micro (20)`。
2. **双轨布局显式化**：`GalleryView`（`GalleryInspector`）、`StudioView`（`StudioInspectorContent`）与 `ImageDataPanelView`（`ImageDataScrollContent`）统一引用 `{DynamicResource Inspector.ScrollPadding}`（`6,12,6,12`），并在 `DesignTokensContractTests.cs` 新增 P2 漂移值与双轨布局契约测试。

### P3：图标、圆角与剩余微组件收口（已完成）
- **图标**：将全仓 `15px` 图标（裁剪模式头、Studio 标尺按钮）归并至 `Icon.Standard (16)`；将 `13px` 图标（`image-data-affix-icon`、照片信息编辑头、裁剪方向翻转、检查更新、诊断复制按钮）归并至 `Icon.Small (14)`；将 `22px` 图标（`BlockColorPicker` 自动对比预览图标）归并至 `Icon.Large (20)`；将零散 `11px` 微图标（自定义主题删除钮、批量提示禁写图标、画幅详情与状态栏微图标、顶栏更新徽标、Studio 标注密度小箭头、`ColorInputAutoIcon`）统一归并至 `12px` 受限微图标档。
- **圆角**：核验全仓 `4px / 5px / 9px / 10px / 12px` 派生圆角均符合 2.4 节内贴合或胶囊公式；将无公式依据的独立圆角收口——`Border.block-color-input-well (5)` 归并至 `Radius.Control (6)`，`Border.composite-dropdown-item (5)`、`studio-sample-menu-item` 模板圆角 (`4`)、`Border.gallery-anchor-stage (4)`、状态栏微按钮与 `diagnostic-flyout-copy` / `diagnostic-code-well (4)`、`ColorPreviewAlphaBadge (4 / Padding 5,1 → 6,2)`、`SettingsLogLevelBadge (4)`、深浅色外观缩略框 (`4`) 与 `TemplateLibraryCardView` 缩略图内框 (`4`) 统一收口至 `Radius.Small (3)`。
- **剩余微组件**：将 P0 阶段留待评估的 `Border.image-data-notice-bar`（原 `MinHeight=26`、`Padding=8,4`）收口至 `Control.Compact (28)` 与 `Padding.Strip.Compact (8,6)`，并清理其内部 `Spacing=3` 至 `Spacing.XS (4)`。
- **契约锁定**：在 `DesignTokensContractTests.cs` 新增 P3 图标、圆角与微组件契约测试，并通过 `Parergon.TemplateContractTests` 回归验证。
