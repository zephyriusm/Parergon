# 界面开发规范

整理日期：`2026-12-23`。本文定义 Parergon V1.0.0 桌面端的设计系统、三色主题引擎、度量令牌与控件规范、工作区布局与选型约定。模板业务见[模板系统](template.md)，模型推导能力见[模型契约](model-contract.md)。

## 规范分层与实现位置

| 层次 | 定义内容 | 实现落点 |
| --- | --- | --- |
| 基础视觉 | 颜色、字体、间距、圆角、动效与三色主题引擎 | `app/Themes/Colors.axaml`、`Typography.axaml`、`Controls.axaml`、`app/Services/Appearance/` |
| 复合输入 | 复合输入壳体、弹层、单值单位框、模式与颜色选择器 | `app/Themes/CompositeInputs.axaml` 与 `app/Views/` |
| 区域布局 | 工作区、照片栏、样式条、检查器与独立设置窗口 | `app/Themes/Workspace.axaml`、`Gallery.axaml`、`Studio.axaml`、`SettingsWindow.axaml` |
| Studio 子视图 | 壳层预览、左侧大纲、整体布局面板、选中对象面板 | `StudioView`、`StudioOutlinePaneView`、`StudioCanvasInspectorView`、`StudioObjectInspectorView` |
| 共享组件 | 控件几何、焦点环、反馈与选型协调器 | 共享主题、行为类与 `GalleryEditorBlockRegistry` |

## 基础视觉与三色主题

视觉层次优先使用背景明度、边界与留白，阴影仅用于浮层、弹窗与对话框。界面采用无色偏“画廊墙”原则：标题栏最暗、面板居中、照片舞台最纯净，以保证对照片和水印颜色的客观判断；每屏仅保留一个实心主按钮，其余选中态使用浅底强调色。

### 主题引擎与语义画刷

应用内置可扩展三色主题引擎（`ThemeService` + `BuiltInThemes`），每套主题由强调色（`Accent`）、背景色（`Background`）、前景色（`Foreground`）的浅色/深色两套色组推导全部派生色阶与 `Brush.*` 语义画刷（视图一律通过 `DynamicResource` 引用）：

- **内置五套主题**：`Classic Blue`（默认）、`Obsidian Monochrome`、`Darkroom Amber`、`Blue Hour Slate`、`Film Crimson`。
- **独立设置窗口**：双栏 `SettingsWindow` 支持切换明暗外观与内置主题、管理并导入/导出自定义主题 JSON（`formatVersion: 1`，最多 `50` 套），以及配置常规与日志选项；主题选择持久化在 `settings.json` 的 `appearance` 段中。

| 应用角色 | 语义资源示例 | 用途与对比度约定 |
| --- | --- | --- |
| 标题栏 / 舞台 / 面板 | `Brush.Background.Chrome` / `WorkspaceStage` / `Panel` / `Surface` | 由中性无色偏明度区分层级 |
| 文字 / 边框 / 分隔 | `Brush.Text.Primary/Secondary/Tertiary`、`Brush.Border.*`、`Brush.Divider` | 跟随深浅主题与三色配置动态计算 |
| 强调色与前景 | `Brush.Accent.Default/Hover/Pressed/Soft`、`Brush.Accent.Foreground` | 依据强调色亮度自适应白字或深色炭字，确保高对比度 |
| 状态色 | `Brush.Status.Success/Warning/Error` | 校验错误、警告提示与成功反馈 |

### 设计令牌与控件尺寸规范

面向高密度桌面生产力工具场景，以 **`4px` 基础栅格**为骨架，并显式保留有明确语义边界的 `2px` / `6px` 微调例外；语义优先于数值，基础令牌定义于 `app/Themes/Controls.axaml` 并由 `DesignTokensContractTests.cs` 契约锁定。

| 维度 | Token 与数值 | 适用场景与边界约定 |
| --- | --- | --- |
| **基础间距** | `Spacing.XS=4`、`S=8`、`M=12`、`L=16`、`XL=24`、`XXL=32` | `XS` 紧凑按钮/芯片缝隙；`S` **同组控件与表单默认行距**；`M` 检查器不同内容组间距；`L` 独立设置/弹窗内容组；`XL` 大区块与预览区外留白（`Margin.Preview`）；`XXL` 空态大段分隔 |
| **微调间距** | `Spacing.Micro=2`、`Spacing.Compact=6` | `Micro` 仅限分段轨道内边距与光学微调；`Compact` 仅限图标-文字间距、成对双输入列与紧凑工具条，不用于大区块分组 |
| **控件高度（主三档）** | `Control.Compact=28`、`Control.Standard=32`、`Control.Large=40` | 不设 `36px` 档。`Compact` 用于筛选/搜索/照片信息紧凑表单/检查器图标钮/折叠头/下拉项/单层预览子栏/紧凑锚点与预设芯片；`Standard` 为常规输入、按钮与全部复合输入控件默认高度；`Large` 仅限少量主触发器或含缩略图触发器（如 `gallery-logo-trigger`） |
| **控件高度（微档）** | `Control.Micro=20`、`Control.Small=24` | `Micro` 仅限全局状态栏操作钮、顶栏 `DEV`/更新胶囊、标签删除/清除钮（**严禁**用于常规表单或主工具栏）；`Small` 仅限卡片标题栏/浮层次级微操作钮及分段轨道内胶囊下限 |
| **图标尺寸** | `Icon.Small=14`、`Standard=16`、`Large=20`、`XLarge=24` | `Small` 前缀/折叠/勾选/提示条副图标；`Standard` 工具栏与标准按钮主力图标；`Large` 标题/强调图标；`XLarge` 空态与大弹窗主图标（仅 `Micro` 级微控件内部允许 `12px` 受限微图标例外） |
| **圆角** | `Radius.None=0`、`Small=3`、`Control=6`、`Large=8`、`Window=12` | `None` 直角容器/页签；`Small` 微徽标、标签芯片、缩略图内框与九宫格单元；`Control` 按钮/输入框/卡片/弹层默认主力圆角；`Large` 画布外框与拖拽浮卡；`Window` 自绘窗口与模态对话框 |
| **面板内边距** | `Padding.Panel.Compact=12`、`Panel=16`、`Panel.Page=24,20`、`Panel.Dialog=24` | 分别对应工作区侧栏面板、次级独立抽屉、设置页滚动区/模板页头、模态对话框主体卡片 |
| **卡片主体内边距** | `Padding.Card.Compact=8`、`Card.Standard=12`、`Card.Spacious=16` | **四边等距**：分别对应小型弹层微卡片、侧栏标准卡片展开体/颜色弹层/摘要卡片、宽容器内容大卡片 |
| **标题与单行条内边距** | `Padding.Strip.Compact=8,6`、`CardHeader.Standard=12,8`、`CardHeader.Tall=12,10` | **非对称光学补偿**：`Strip.Compact` 紧凑提示条/只读备注/代码槽；`CardHeader.Standard` 单行卡片头/单行选项卡/侧栏底栏（内含 `24px` 钮总高 `40px`）；`CardHeader.Tall` 双行折叠对象卡头（满足 `MinHeight=56`） |

#### 派生几何公式与自适应规则

- **有边框内槽**：`InnerHeight = OuterHeight - 2 × BorderThickness`（`32px` 壳体内嵌控件 `30px`、`28px` 壳体内嵌控件 `26px`），不单独设立高度档位。
- **嵌套分段轨道**：内嵌选中胶囊必须满足 `InnerCapsule >= 24px`（`Control.Small`）。无边框轨道（`Padding=2`）支持 `28 → 24px` 与 `32 → 28px`；有边框轨道（`Border=1, Padding=2`）禁止降档至 `28px`，须归入 `32px`（内胶囊 `26px`）或改用无边框轨道。
- **派生圆角**：内贴合圆角取 `max(0, OuterRadius - BorderThickness/TrackPadding)`（如 `6px` 壳体内部触发钮 `5px`、`6px` 轨道内部胶囊 `4px`）；全圆角胶囊取 `Height / 2`。
- **自适应多行卡片按钮**：含两行及以上文本的按钮（`layout-edge`、`starter-option`、`studio-template`、`settings-option-card`）须显式设置 `Height="NaN"` 覆盖全局定高，仅以 `MinHeight` 控制下限。

#### 例外白名单（一等契约，禁止机械改写）

- **全局底部状态栏 `27px`**：`1px` 顶线 + `26px` 偶数内容区，确保内部 `20px`（`Control.Micro`）控件上下严格对称 `3px`。
- **派生内槽/圆角与 `12px` 微图标**：由上述公式派生的 `30/26px`、`5/4px` 与 `Micro` 级控件内 `12px` 受限微图标。
- **检查器 `6px` 光学出血双轨**：保证 `28px` 图标按钮内 `16px` 图标右缘与下方表单正文精确对齐。
- **四边布局图窄列水平内边距 `4px`**：`StudioLayoutDiagram` 左右 `64px` 窄列保持 `Padding` 水平 `4px`，防止短摘要提前折行。
- **非交互几何装饰件与工作区骨架尺寸**：`1px` 分割线、`3px` 选中竖条、`4/6px` 圆点、`5px` `GridSplitter` 热区；页签/子栏 `42px`、主工具栏 `44px`、对象卡头 `MinHeight=56`、样式条 `160px`、颜色弹层宽 `220px`、抽屉宽 `560px`。

### 图标、窗口、字体与动效

| 类别 | 规范约定 |
| --- | --- |
| 图标规范 | 使用 [Lucide](https://lucide.dev)（`lucide-static 1.61.0`），存为 `app/Themes/Icons.axaml` 的 24×24 `Geometry.*` 绝对路径，通过 `<PathIcon Classes="lucide" />` 引用（2 单位描边），不污染全局 `PathIcon` 模板 |
| 窗口外框 | Windows 使用 `BorderOnly` 原生边框与系统阴影；macOS/Linux 使用圆角 `12` 自绘外框（最大化方角） |
| 字体与字重 | 三族静态 TrueType 体系：`Font.UI`（`Inter 4.1` 4 字重 + 内嵌 `Noto Sans SC` 4 字重子集回退系统 CJK）、`Font.DisplaySerif`（原版 `Source Serif 4` 600 + 内嵌 `Noto Serif SC` 600 子集，**严格限 5 处展示白名单**：顶栏 `brand-title` `16px`、Gallery/Studio 空态 `preview-empty-title` `20px`、Studio 开始页与关于页 `display-title` `22px`，禁止用于任何功能控件与模板卡片名）、`Font.Monospace`；字号规范 `22/20/16`（展示/词标）、`15`（面板/页签，600）、`13`（分区标题 600 / 正文 400 / 数值 500）、`12`（标签/辅助 400，含中文文案底线），仅备案纯西文/数字微徽标允许 `11px`；全部数值控件、计数徽标、状态栏进度/尺寸、溢出表与 Studio 自绘标注层统一启用 `tnum` 等宽数字 |
| 文本渲染 | `:is(TopLevel)` 统一挂载 `UiRenderingOptions.IsEnabled="True"`（`TextHintingMode.Light` + `BaselinePixelAlignment.Aligned` + `EdgeMode.Antialias`），Windows 浅色且 `RenderScaling <= 1.25` 自适应切换 `SubpixelAntialias`，深色/高分屏/macOS/Linux 统一灰度 `Antialias`；普通子控件本地 `TextRenderingMode` 保持 `Unspecified` 不遮蔽父级；5 处展示衬线通过 `UseDisplaySerifRendering="True"` 本地锁定灰度 `Antialias` 零彩边 |
| 动效时长 | 仅传达状态变化：快/中/慢为 `80/120/160 ms`，浮层 `160..200 ms`，主题切换 `200 ms`，展开箭头 `250 ms`；缩放与拖动即时响应 |

## 共享工作区框架

- **双行 Header（高 `74`）**：`32` 标题栏（品牌、文档标题、窗口控制与设置入口；开启开发者模式时在设置旁显示 `20` 高 `DEV` 胶囊徽标直达日志设置）+ `42` 页签栏（Gallery / Studio 切换，保留双方会话状态）。
- **上下文工具栏（高 `44`）**：Gallery 左侧为上一张/下一张与序号路径，右侧为撤销/重做/恢复与唯一实心主按钮“导出已选 N 张”（`Ctrl+Z`、`Ctrl+Shift+Z`/`Ctrl+Y`、`Ctrl+←/→`）；Studio 承接模板抽屉、新建、标题原地改名、状态指示、撤销/重做与保存。
- **全局诊断状态栏（高 `27`）**：窗口底部常驻 `WorkspaceStatusBar`，统一汇总 Gallery 与 Studio 的运行状态、校验提示与异常报告；错误摘要旁提供一键复制排障报告（以及 Studio 字段“定位到字段”按钮），点击可展开等宽详情 `Flyout`。底层通过 `IDiagnosticReporter` 对齐 C#/C++ 六级严重度（`Trace`..`Critical`），输入抖动归为 `Trace` 不落盘。

## Gallery 照片工作区

### 布局尺寸与三栏职责

参考窗口 `1280 × 800`（最小 `980 × 620`），三栏间以可拖动 `1px` 分隔线划分：

```text
┌────────────┬──────────────────────────────────┬──────────────────┐
│ 照片栏     │            照片预览舞台            │ 效果调整│信息│导出 │
│ 200–360    │          (吸收剩余空间)            │     260–420      │
│ 默认 240   ├──────────────────────────────────┤     默认 300     │
│            │ 样式条（高 160：分类搜索 + 卡片）   │                  │
└────────────┴──────────────────────────────────┴──────────────────┘
```

- **照片栏**：两列网格，预留 `12px` 滚动槽；显示原图缩略图（高 `72`，不逐张预渲染水印），区分“已选照片”（左上角勾选徽标）与“当前预览照片”（强调色外圈）；支持单击切换、Ctrl/Cmd 多选、Shift 连续选。
- **样式条**：分类标签（全部 / 我的 / 上下栏 / 左右栏 / 叠加 / 组合 / 边框）与搜索框，横向滚动卡片（`112` 宽、缩略图高 `74`），悬停竖向滚轮自动转为横向滚动；末尾及右键菜单提供“在 Studio 定制”（跳过开始页直接以当前照片作样片打开副本）。
- **检查器三页签**：
  - **效果调整**：顶部为模板名与“⋯ → 从照片效果创建 Studio 草稿”菜单；按区域分组并单卡手风琴展开（左缘 `3px` 强调色竖条），标题行显示对象名、修改圆点、实时摘要、悬停结构路径、重置与显示开关；卡片由 `GalleryEditorBlockRegistry` 按属性动态组合编辑块：
    - **显示**（`node.enabled` 进标题栏眼睛开关）→ **内容**（`text.content`、`formatting.*`）→ **图形**（`graphic.*`）→ **文字外观**（`text.*` 紧凑工具栏）→ **容器**（`container.*`、`stack.*`，默认折叠）→ **尺寸**（`node.size.*`，默认折叠）→ **位置**（`placement.anchor`，默认折叠）→ **其他**（未登记属性兜底）。
  - **照片信息**：只读拍摄元数据（可双击复制）与手动编辑表单（多选时批量补齐）。
  - **导出设置**：目录、格式（JPEG/PNG）、JPEG 质量（默认 `95%`，支持双击复位）、导出摘要与结果；请求导出时自动切换至此页签。

### 核心交互与控件规则

- **字段标签（文字卡）**：`text.content` 呈现为可增删、拖拽排序的有序字段/自定义文字标签行与分隔符轨道，保持原有格式化器与缺失策略。
- **两级 Logo 选择器（`graphic.source`）**：触发钮展示当前 `LogoThumbnail`（界面层 SVG 矢量预览，随主题适应单色/黑白款）与名称；弹出 `264` 宽三列磁贴面板（自动 / 无 / 各品牌磁贴，多款品牌点击进入二级选款）。
- **组合卡片（`asCard`）与品牌组**：容器内子项聚合为单张卡片的行，共用的字体/字重/斜体/颜色作用在容器上；字号显示第一行并按比例缩放全卡各行（支持“分别调整”展开子卡片）。多 Logo 横向品牌组聚合为主 Logo、固定分隔符（`|`、`×`、空格、`·`）、副 Logo 与对调按钮。
- **段落对齐显隐条件**：仅当 `ParagraphAlignmentRoom` 判定文字盒可能宽于单行内容（固定/填满/最小宽度、纵向容器撑满、Grid 水平撑满、独立信息栏或含手动换行）时才显示对齐切换行。
- **批量编辑与空状态**：修改实时校验并同步到全部已选照片（每张独立校验，不同值显示“多个值”，撤销/重做为单步）；导出范围恒等于已选集合。空集合时预览区与照片栏提供整块虚线导入区，全工作区支持拖放 JPEG/PNG（及文件夹第一层）导入。

## Studio 编辑工作区

- **模板入口**：未打开草稿时显示开始页（五种起始布局“上下栏 / 左右栏 / 叠加 / 边框 / 组合” + 我的模板 + 内置模板）；编辑中可通过顶栏“模板”按钮滑出 `560` 宽模板抽屉。内置模板一律打开为用户副本；标题支持原地改名。
- **三栏编辑区**：
  - **左栏（大纲）**：树状显示“整体布局”、各信息栏与对象（按 Gallery 命名，不露代码标识），支持多选、拖拽排序/入组及右键菜单（新增、复制、删除、组合为卡片、拆分卡片、解散容器、上下移）。
  - **中栏（预览）**：切换“信息栏”（局部裁切放大，支持 6px 拖拽重排/与目标组合/Alt 强制同级插入/容器间距与内边距手柄拖动/对齐三等分吸附，Overlay 支持方向键 1 du / Shift 10 du 微调）与“成片”（整体查看、各边参考线与可开关的右侧“Gallery 视图”实时试改）。未选样片时自动加载 `assets/samples/default.png` 与 `samples.json` 预设元数据。
  - **右栏（检查器）**：
    - 选中**整体布局**时：四条边示意图（切换无 / 边框 `厚度+四边联动` / 信息栏 `SizeModeEditor` 厚度+成对留白+左右栏 `span` 与竖图加宽）、画布背景（纯色 / 模糊照片 `0–100%`）与照片圆角、叠加信息栏列表（弹层编辑参考/锚点/偏移/宽高/留白/裁切）、文字显示（缺失策略与型号符号开关）与“开始检查”多画幅溢出表格。
    - 选中**对象或信息栏**时：仅显示该对象类型简短面板（文字、Logo、容器含分隔符与按需展开的“底框样式”、信息栏背景与跳转整体布局摘要）。文字样式采用向下统一模型：始终展示层层叠加后的最终值，修改容器样式自动同步清除后代显式覆盖（保留字号与字符分隔品牌组）。
- **实时事务与错误反馈**：输入停顿约 `250ms`、Enter 或失焦自动提交，同字段连续修改合为一步撤销；无效输入原位显示 `studio-invalid` 红框并在底栏提供“定位到字段”，保持上一次有效预览不跳动焦点。

## 共享组件与基础控件选型

键盘焦点统一使用 `2px` 强调色外焦点环（`FocusAdorner`），表单下拉统一右侧 `29px` 槽位与 Lucide `16×16` `ChevronDown` 箭头。数值输入按整 `du` 提交，仅细线线宽允许最多 1 位小数。

| 控件 / 样式家族 | 适用场景 | 交互与校验约定 | 明确排除（勿误用） |
| --- | --- | --- | --- |
| `ColorField` | 纯色字段（画布纯色、文字颜色、线条颜色、卡片颜色、分隔线颜色） | 色块打开 `220px` `BlockColorPicker` 弹层；支持 `#RGB`/`#RRGGBB`/`#AARRGGBB`；窄宽自动收起文本只留色块 | 极窄空间内紧邻线宽输入框的小色块保留 `BlockColorPicker` |
| `ColorModeEditor` | 模式下拉 + 条件色值一体控件（Logo 着色、信息栏/容器底框背景） | 非纯色显示模式名；切为纯色原位展开色块 + HEX 输入 | 需展开独立滑块行的两态切换（画布背景）改用 `segment-track` + 同位参数行 |
| `SizeModeEditor` | 尺寸模式（随内容 / 固定）一体控件（信息栏厚度、覆盖层宽高） | 切入“固定”优先按当前布局回填实测整 `du` 并全选 | 不带“随内容”模式的纯单值尺寸不使用本控件 |
| `UnitNumberField` | 单值带单位（圆角、厚度、留白、不透明度 `%`、线宽、间距、内边距、字号） | 复用 `composite-input-shell`，支持前置图标/短文字；Enter/失焦按 `WholeDu`/`StrokeDu`/`Percentage`/`None` 归一化 | 窄浮层内的双值对（`Offset`/`Inset`）与无单位行高倍率保留简洁 `TextBox` |
| `FontSizeEditor` | 含预设下拉的字号框（Studio 与 Gallery 共用） | `du` 整数 `1–999`；Enter/失焦或选预设提交，非法输入回退；支持接入 `FontSizeDisplay.Unit`（`pt` 换算公式见[模型契约](model-contract.md#5-单位字号与输出上下文)） | 不需要预设列表的尺寸字段使用 `UnitNumberField` |
| `LogoSizeEditor` | 支持“自动”档位与预设切换的 Logo 大小（`[16, 240] du`） | 显示 `AutoLabel` 时隐藏 `du` 单位 | 其他尺寸不使用本控件 |
| `Border.segment-track` + `RadioButton.inspector-segment` | `2–4` 个互斥选项（背景模式、对齐、线条方向、标签模式、导出格式） | 胶囊 `Muted` 轨道包裹无边框分段按钮；选中态浅底强调色 + 半粗 | 不在轨道外使用散落孤立按钮 |
| `Slider` + `SliderValueEditor` | 连续百分比细调（画布模糊 `0–100%`、JPEG 质量） | `SliderResetBehavior` 支持双击滑块复位默认值（`50%`/`95%`）；右侧支持输入整数 | 离散或精细尺寸使用输入框 |

### 检查器双轨布局与表单列宽

检查器（默认宽 `300px`，`260–420px`）采用**正向双轨光学出血模型**，统一由以下令牌控制：

- `Inspector.ScrollPadding = 6,12,6,12`：主滚动内容容器外边距（Gallery、Studio 与照片信息检查器统一复用）。
- `Inspector.TrackBleed = 6`：外层滚动容器水平边距，即折叠标题条与右侧 `28px` 图标按钮（`inspector-icon-action`，内含 `16px` 图标）向主轴外侧的光学出血量。
- `Inspector.ContentInset = 12`：表单正文、分割线与卡片的视觉左右边距（由外层 `6px` + 子项 `Margin="6,0"` 合成）。

| 表单列宽分档 | 适用范围 | 网格定义与间距 |
| --- | --- | --- |
| **标准检查器单列** | `300px` 检查器常规单行标签 + 控件 | `ColumnDefinitions="72,*"`（`Inspector.LabelColumn`）、`ColumnSpacing="8"` |
| **窄弹层表单** | `244px` 覆盖层 `Flyout` 表单（`StudioOverlayEditor`） | `ColumnDefinitions="52,*"`、`ColumnSpacing="6"` |
| **成对双列区块** | 一行并列两个等权属性（文字样式、堆叠排列、分隔线、底框样式组合） | 上行 `panel-subtitle`，下行 `ColumnDefinitions="*,*"`、`ColumnSpacing="8"` |

## 对话框、语言与桌面验收

- **对话框与多语言**：模态框限制焦点并保持操作按钮可见，破坏性操作默认聚焦取消，`Escape` 取消并恢复焦点；支持简体中文与英文实时切换。
- **验收范围**：自动化测试覆盖三栏几何、主题配色、批量同步、输入生命周期与离线深浅色截屏；真实桌面高 DPI 缩放、焦点导航、拖拽落点与跨平台（macOS/Linux）实机表现需结合对应主机验证。
