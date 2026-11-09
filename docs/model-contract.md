# Parergon 模型契约

决策日期：`2026-10-26`，构图补充：`2026-10-27`。契约版本：`8（画布比例与侧栏跨角）`。本文是新一代模板库、Gallery 与 Studio 的唯一模型规范，已合并本轮讨论确认的边界和其余评审建议。新版持久化、Studio 编辑保存、Gallery 独立实例及容器绘制链路已接入，当前范围与限制见[模板实现说明](template.md)。旧用户模板文件存储已弃用，不提供兼容或迁移。

本次是破坏性升级，不要求兼容旧模板、旧交互或旧视觉结果。当前代码说明见[旧模板系统](template.md)，资产现状见[资产管理](assets.md)；与本文冲突时，新实现以本文为准。[评审记录](model-contract-review.md)只用于追踪决策，不再提供另一套候选规则。

## 1. 范围与核心原则

1. 模板库保存已发布设计，Gallery 保存照片的独立实例，Studio 保存隔离的编辑草稿。三者不共享可变集合。
2. Gallery 的模板相关功能限于选择模板及编辑模板暴露的实例字段。模板保存、另存、保存副本和结构编辑只属于 Studio。
3. Placement 管外部空间，InfoBar 管可复用内容，容器管内部布局。根容器直接接收 Placement 分配盒，不重复声明外部尺寸。
4. 发布快照只有定义和编辑能力，不保存独立 `defaultsSnapshot`。应用默认设置只用于新建草稿，不能在打开、Reset 或渲染已有设计时补入新的设计值。
5. 相对布局使用照片长边归一化的 du；字号独立保存 du/pt 意图，在明确输出上下文后参与布局。
6. 节点采用稳定 ID 和单一树所有权；普通复制生成独立内容，关联复制才共享 InfoBar。库发布不自动更新已有实例。
7. 动态绑定、格式政策和样式意图属于设计；照片解析值、字体解析结果、几何与像素属于派生数据。
8. 普通资源按当前注册表解析，支持用户注册个人 Logo、SVG 等，不作资源哈希或版本锁定。模板卡片缩略图由开发者预设成品集合提供。
9. 首版使用 Stack / Grid、内部容器装饰和类型化绑定，不引入脚本、CSS 选择器、Grid 跨轨、Layer 或任意约束求解。

现有定义/覆盖分层、隔离快照、原子写入及托管布局到 Native 绘制计划的原则可以复用；旧类型、字段和特殊分支不构成兼容要求。

## 2. 数据结构与所有权

```mermaid
flowchart TD
    Entry[TemplateLibraryEntry] --> Revision[TemplateRevision]
    Revision --> Snapshot[不可变 TemplateSnapshot]
    Snapshot --> Definition[TemplateDefinition]
    Snapshot --> Policy[Capabilities 编辑政策]
    Definition --> Styles[根文字样式 / 共享文字样式 / 格式政策]
    Definition --> Frame[Canvas / Frame / Background]
    Definition --> Placements[Placement 列表]
    Definition --> Bars[InfoBar 列表]
    Placements -->|infoBarId| Bars
    Bars --> Root[根 Container]
    Root --> Children[ChildSlot / 子容器 / 内容节点]
    Instance[GalleryWatermarkInstance] -->|捕获完整内容| Snapshot
    Instance --> Overrides[实例字段覆盖]
    Draft[StudioDraft] -->|独立副本| Definition
    Draft --> DraftPolicy[可编辑能力定义]
```

### 2.1 聚合对象

| 类型 | 必需职责与字段 |
| --- | --- |
| `TemplateLibraryEntry` | `templateId`、名称、说明、标签/分类、来源类型、`thumbnailId`、当前 revision、`entryVersion`、时间戳、可选 origin。内置条目只读 |
| `TemplateSnapshot` | `contentHash`、完整 `definition`、完整 `capabilities`；不可变，可以来自发布内容或临时草稿 |
| `TemplateRevision` | `templateId`、`contentRevision`、snapshot；为内容增加已发布身份，发布后不原位修改 |
| `TemplateDefinition` | `formatVersion`、canvas、background、frame、placements、infoBars、rootTextStyle、textStyles、formatting；不包含条目名称、缩略图或照片值 |
| `InfoBarDefinition` | `infoBarId`、放置表面的 background、可选 styleId/内联文字样式、唯一根容器；不保存边、锚点或倍率 |
| `InfoBarPlacement` | `placementId`、`infoBarId`、`kind: frame / overlay`、外部尺寸、inset、空策略；Frame 另有沿边范围 span，Overlay 另有定位和裁切政策 |
| `GalleryWatermarkInstance` | `instanceId`、`photoId`、来源、固定 snapshot、完整稀疏 overrides、内存 editRevision |
| `StudioDraft` | `draftId`、来源、保存目标/预期 entryVersion、保存基线、工作定义与能力、条目元信息、输入缓冲、editRevision、预览上下文 |

InfoBar 的 background 绘制整个 Placement 表面，包含 inset 区；根容器及普通容器的背景只绘制各自盒。两者范围不同，不互相充当隐含默认值。

### 2.2 四侧与 Placement

`frame.top/right/bottom/left` 始终存在：`none` 不分配厚度；`border` 持有厚度与颜色；`infoBar` 只引用 placementId，厚度归被引用 Placement。

结构 Placement 必须恰好被一个 frame 侧引用，侧由该引用决定，不重复保存 side。每侧最多一个结构 Placement；放两个内容组可在一个 InfoBar 内组合。Overlay 不被 frame 引用。一个 Placement 不能同时充当结构栏与 Overlay。

一个 InfoBar 可以被多个 Placement 引用；允许保留未放置的 InfoBar 供 Studio 继续设计，它们不参与渲染。引用必须能在同一文档内解析。

结构 Placement 的 `span` 为 `photo`（默认）或 `canvas`。首版仅左/右结构栏允许 `canvas`，表示沿完整画布高度占用对应侧的两个角；上/下栏始终沿照片宽度，设置 `canvas` 返回诊断。画布可声明最小宽高比及额外宽度分配侧，具体尺寸与求值顺序见第 8.2 节。

### 2.3 节点与组合

普通节点有 `nodeId`、可选作者显示名 `displayName`、kind、enabled（默认 true）、visibility（默认 always）、emptyBehavior（默认 collapse）、size（两轴默认 content）及可选文字样式。显示名不承担身份；缺省时由编辑器自动命名。根容器没有 size，其余语义与容器一致。

| 节点 | 内容 |
| --- | --- |
| `ContainerNode` | layout、padding、背景/内描边/圆角、overflow、styleId/内联文字样式、children、可选 `asCard` |
| `TextNode` | TextContent、styleId/内联文字样式；不保存当前照片解析出的文字 |
| `LogoNode` | 原子的 `source: auto / none / registered`、设计盒和图形样式。registered 带 assetId；auto 按相机厂商解析 |
| `IconNode` | 分类模板外部图形的 assetId、设计盒和图形样式，不含 label 或跨节点字体来源 |
| `RuleNode` | 独立装饰线的方向、尺寸、描边/颜色，无前后端点引用 |
| `SpacerNode` | 显式留白或占位；不借助空字符串制造间距 |

`asCard: true`（默认 false，false 时不写出）把容器标为 Gallery 的一张组合卡片：容器内各对象成为卡片的行，容器自己的文字样式就是这些行共用的样式。它只影响编辑器分组，不改变布局与渲染。卡片容器内不能再有卡片容器。Studio 的“组合为卡片 / 拆分卡片 / 解散容器”维护这个标记，并同时增删容器上的 `text.font.familyId`、`text.font.weight`、`text.font.slant`、`text.foreground`、`stack.direction`、`stack.crossAlign`、`stack.gap` 七条规则。

Logo/Icon 共用设计盒、contain、着色、透明度与资源解析模型，保留品牌/装饰的语义角色；资源存储目录不决定节点 kind。Logo 不限制为两个槽位，多个 auto 来源均可显式声明。改变 source 不隐式改 enabled；希望默认无图但允许选择来源时声明 source=none，enabled 仍为 true。

`children[]` 是有序 `ChildSlot { node, layout }`。节点对象在此被拥有一次；Grid 行列、子项对齐等由父容器解释，节点身份不包含父路径。禁止环、跨树共享子节点或重复拥有节点。

首版只支持：

- Stack：horizontal / vertical，children 顺序即排列顺序，右对齐不反转顺序；有 gap、主轴/交叉轴对齐及可选自动 separator。
- Grid：显式 rows/columns，轨道为 fixed/content/fill，子项显式 row/column，每单元至多一个子项。无自动流、重叠单元和 span。

标签/值两列、独立头部、Logo 加多行文字、左中右分组属于 Studio 组合预设。横跨两列的头部使用外层纵向 Stack；Logo 跨多行效果使用水平 Stack 加右侧纵向容器。

F/S/ISO 基本标签用 Text 加容器内描边、圆角和 padding，由内部绘制完成；不依赖参数框 SVG，不保留 Icon.label/fontSourceItemId/fontSizeScale，不因此引入 Layer。特殊造型可以显式选择注册素材。

## 3. 状态归属与默认值

| 数据 | 模板库 | Gallery | Studio |
| --- | --- | --- | --- |
| 结构、样式、格式政策、能力 | 已发布内容 | 捕获快照，只读 | 独立工作副本 |
| 模板暴露字段的修改 | 不直接变化 | 实例 overrides | 从实例创建草稿时可物化 |
| 照片及元数据覆盖 | 无 | 照片对象所有 | 借用样片或隔离快照供预览 |
| 名称、分类、thumbnailId | 条目元信息 | 读取展示 | 编辑并保存 |
| 未提交输入、选择、撤销 | 无 | 实例编辑会话 | 草稿编辑会话 |
| OutputContext | 无 | 项目/导出设置 | 预览设置 |
| 文字、资源解析、几何、像素 | 不保存 | 派生结果 | 派生结果 |

Gallery 不创建、重命名、保存模板条目，不提供模板另存、保存副本或结构复制。项目持久化实例值与向模板库保存模板是不同操作。

需要固化当前调整时，由 Studio 的打开流程捕获实例 snapshot 和已提交 overrides，建立新草稿；不强制 Gallery 增加“保存为模板”按钮。来源实例默认只记 origin，不成为写回库最新内容的保存基线。

Studio 从实例创建草稿不把照片元数据值物化为模板文字：照片级元数据编辑仍通过规范字段绑定读取。只有用户明确在 Studio 改为字面量时，才产生静态文字。预览样片不进入模板。

应用偏好只初始化从零新建的设计。从库/实例打开、另存、复制或恢复即使生成了新 draftId，也沿用已有设计，不重新套用应用默认。发布内容必须有可解析的 rootTextStyle、formatting 和设计默认值，不另存 defaultsSnapshot。允许模板内部继承和格式固定的 schema 缺省；这些缺省随格式定义，不从当前用户配置读取。

脏状态比较工作内容、条目元信息与成功保存基线，并包含未提交输入。选择、折叠、缩放、资源文件变化或预览修订不构成模板修改。保存失败不推进基线。

UI 语言、窗口字体、导出路径和编码质量属于应用/任务。型号符号化、日期/数值语言、单位显示等会改变作品文字的政策属于模板/绑定；不存在全局开关隐式重解释全部既有作品的规则。

## 4. 身份、引用与结构命令

### 4.1 标识

| 标识 | 规则 |
| --- | --- |
| templateId | 永久库身份；新用户条目为非空小写 GUID N，内置保留稳定 ID；删除后不复用给另一模板 |
| placementId / infoBarId / nodeId / styleId | 各自在定义内唯一；nodeId 跨全部 InfoBar 唯一。新建默认 GUID N；文档样例可使用可读稳定 ID |
| instanceId / photoId / draftId | 工作区对象身份，不由路径、显示名或模板 ID 推导 |
| 出现身份 | Gallery 为 `(instanceId, placementId, nodeId)`；Studio 为 `(draftId, placementId, nodeId)` |

ID 使用 Ordinal 判等，不能为空或含控制字符；不因父容器、数组索引、显示名、分类或方向变化而改变。禁止跨模板节点/styleId 硬引用，不保存渲染器派生 placement 字符串。

结构引用、共享样式引用和能力目标有明确类型；素材使用 assetId/font family 标识，元数据使用规范字段，不属于节点身份。

### 4.2 移动、复制与删除

这些是 Studio 命令，Gallery 不提供对应结构接口。

| 操作 | 身份与引用结果 |
| --- | --- |
| 同 InfoBar 重排/换父容器 | nodeId 不变；ChildSlot 参数按新父布局显式转换，不携带无意义参数 |
| 跨 InfoBar 移动 | nodeId 不变，重新校验能力/样式作用域；原 placement 下的实例覆盖在显式更新时报告失效，不自动转移 |
| 复制节点/子树 | 所有复制节点新 ID；范围内引用和能力目标重写；同文档范围外合法样式可保留，跨文档外部引用必须补齐或解除 |
| 普通复制 Placement | 新 placementId、infoBarId、全部 nodeId；独立内容树，相关能力按映射复制 |
| 关联复制 Placement | 只新建 placementId，继续引用原 InfoBar/tree；只复制并改写放置专属规则，不重复全定义规则 |
| 分离共享放置 | 保留 placementId，深复制 InfoBar/tree，并重定向该放置及其专属目标 |
| 另存整个模板 | 新 templateId，局部 ID 可保持；独立条目，没有父子继承链 |
| 删除节点/容器 | 连带后代，清理其能力目标；其它硬引用须同事务解除或改指，否则阻止提交 |
| 删除 Placement | 同事务清理其专属能力；结构放置所在 frame 侧改为明确替代值（通常 none）；引用它的 Overlay 同时删除或改指，否则阻止提交 |
| 删除 InfoBar/共享样式 | 仍有引用时不能直接删除，须同事务改指或明确处理依赖 |
| 撤销 | 恢复原 ID、顺序与引用，不重新生成另一批身份 |

结构侧复制必须指定可用目标侧，不静默替换已有放置。普通复制独立的是内容树，不会复制字体/Logo 资源或自动解除模板级共享 styleId；需要独立样式时另行复制样式。

编辑共享 InfoBar 影响草稿内全部关联放置，Studio 明示共享状态并提供分离。任何结构编辑都不扫描并改写 Gallery 中的旧快照。

## 5. 样式、字体与颜色

### 5.1 固定级联

共享样式为扁平 TextStyle：字体族、字重、字形、fallback 家族列表、FontSize、lineHeight、foreground，以及可选 alignment（left/center/right）。alignment 缺省向上级继承，根缺省 left；段落对齐在最终文字盒内调整各行，不改变文字对象在父容器中的位置。共享样式不 extends、不引用其它 styleId 或节点，无条件表达式；每个对象最多引用一个 styleId。

rootTextStyle 完整且不能向应用继承。级联层次固定为 `模板 rootTextStyle → 当前出现的 InfoBar → 根容器 → 普通后代`；InfoBar 自己的 styleId、内联样式和出现级覆盖不能被跳过。每层属性按以下优先级独立求值：

```text
该出现的实例覆盖 > 本对象内联声明 > 本对象共享文字样式 > 上级样式
```

字段缺少表示本层不声明；`{ mode: inherit }` 表示直接采用上级该属性，跳过本对象内联/共享样式；显式值使用其类型值。InfoBar 的显式 inherit 取模板根样式，根容器的显式 inherit 取该出现的 InfoBar 解析值；rootTextStyle 本身不能声明 inherit。null 不承担多种含义。

父容器上的实例字体族覆盖可以被未声明字体族的后代继承，不能越过子节点自己的明确族声明。子节点字号覆盖只影响字号，不冻结其它继承属性。Reset 删除实例覆盖，恢复整个模板级联，不等于显式 inherit、None 或清空。

级联先解析意图，再结合 OutputContext、最终盒和注册资源求实际字号、颜色及字体。背景、padding、gap、边框和尺寸不自动继承。参数标签共享样式使用普通继承/styleId，不借另一个内容节点的字体。

### 5.2 字体请求

字体以 familyId、weight、slant（normal/italic）及有序 fallbackFamilyIds 表达，各字段可独立级联。weight 为 1..1000 的整数请求，实际可用组合由注册表提供。解析出的 faceId、路径、字形回退与度量不写回定义。

首版使用注册表支持的真实字重/字形组合，不同时保存完整 faceId 和附加 bold/italic 布尔，也不暗中合成另一套样式。主字体请求不可满足时作为资源诊断；缺字按声明的 fallback 顺序及同一 weight/slant 请求解析，不擅自猜最近字重或降级正体，仍不可满足时明确失败。资源更新不改写设计请求。

字号使用独立 FontSize，见第 7 节。字号是字体 em 大小，不是字形可见高度；自然行盒和墨迹来自字体度量。

### 5.3 颜色与图形着色

文字 foreground 为 `solid { color } / autoContrast { reference }`，继承使用上节的声明状态。颜色使用 `#AARRGGBB`，透明 solid 合法。不再组合可空颜色、autoForeground、tintWithForeground 等可能冲突的开关。

autoContrast 的 reference 为 photo 或 placementBackground，不依赖 UI 主题：photo 使用整张已应用方向的照片基底（不含边框和任何信息内容），同一实例的 photo 引用共用一组；placementBackground 使用该 Placement 外盒与画布的交集，按整体背景/照片/结构底图及该 InfoBar 表面合成，同一 placementId 的此类引用共用一组。

placementBackground 不采样容器子树装饰、文字/图形或其它 Overlay 内容，避免自引用和绘制顺序反馈；复杂局部背景可显式选色，首版不承诺逐节点局部对比度。每个参考盒取 8×8 样本，按色彩配置转换后比较黑白候选的对比度 10% 分位值，较强者胜出、平局取深色；仍透明样本以白色评分底合成，仅用于选色，不填充输出。只复用[颜色规则](color.md)的颜色转换与评分思想，不沿用旧的“整张作品全部自动项目一组”或按项目裁切框取样规则。最终 RGBA 为派生结果。

Logo/Icon 的 tint 单独为 `none / solid { color } / foreground`；none 保留素材颜色，foreground 使用该出现最终文字前景意图。图形 opacity 为 0..1。容器的背景、内描边、圆角画在已确定外盒内，不额外扩张测量尺寸，留白由 padding 设置。

## 6. 动态内容与可见性

### 6.1 表达与解析

TextContent 只有有序 Literal / MetadataBinding 片段和片段间 separator。Binding 持有规范 MetadataField v2、类型化 formatter、prefix/suffix 及可选缺失政策；规范字段范围见[元数据说明](image.md)，不直接绑定原始 EXIF 标签、物理文件路径或脚本。

formatting 保存模板的明确默认政策，包括作品文字 locale、型号符号化及默认 onMissing；Binding 的显式格式/缺失声明覆盖相应模板默认值。formatter 的参数由固定类型校验，不接受任意表达式。UI 的“标准/自定义”或内容预设只负责生成同一种 TextContent，不产生第二种渲染模式。

```text
字段取值 → 类型化格式化 → 缺失政策 → 添加前后缀
→ 只连接存活片段 → TextNode 空判断 → 容器空策略
```

字段读取与格式化结果都区分 Value / Missing / Error。onMissing 为 hideSegment、hideNode 或 fallback { text }；Error 不能当 Missing 隐藏。未知字段、错误 formatter 或类型不匹配产生有路径的诊断。参与求值的任一片段 Error 令该实例本次上下文构建失败，不跳过错误片段输出残缺文字；同一 TextContent 的 Error 优先于 hideNode，不因较早的 Missing 提前结束而漏报后续错误。

enabled=false 或 visibility=false 的子树不做运行时内容/资源求值，但其声明仍通过文档/schema 校验。全部片段无 Error 后才执行 hideNode 结果；一个片段触发 hideNode 时整个文字节点不绘制。

前后缀依附于最终存活片段；ISO 缺失且 hideSegment 时，其附属 `ISO ` 前缀也消失。独立 Literal 保持独立语义。连接符只插入存活、非空片段之间；最终全空白视为空。所有数值/日期格式由已捕获政策决定，不从 UI 语言或当前系统区域设置猜测。

照片对象的元数据覆盖与 TextContent 覆盖分开：前者改变该照片的规范字段值，后者改变本实例的展示表达。两者都不改原模板；Studio 从实例创建草稿只物化模板覆盖，不把规范字段当前值替换为 Literal。

### 6.2 最小可见性条件

visibility 仅有 always（默认）与 `{ when: metadataPresent, field }`，后者可用于包含静态标签和动态数值的共同容器。它在 fallback 前检查规范字段的原始存在性；0 和 false 不是缺失，读取错误仍是 Error。

条件只读规范元数据，不引用其它节点计算值，无脚本、AND/OR 或任意表达式。希望缺失时显示占位，应使用 always 加 Binding fallback；希望整个 F/S/ISO 组随字段缺失隐藏，使用共同容器的 metadataPresent。仅让值节点 hide，不会自动隐藏独立的 F 字面量。

## 7. 单位、字号与输出上下文

### 7.1 设计空间

使用应用方向后的照片宽高 W/H，`L = max(W,H)`：

```text
photoWidthDu  = W × 1000 / L
photoHeightDu = H × 1000 / L
```

照片长边恒为 1000 du，这是格式规则，不作为每模板可切换的 coordinateSystem/visualReference。画布扩容、系统 DPI、预览代理尺寸不改变设计空间。宽幅照片可能需要专门设计盒和上限，不隐式改用短边或缩字号。

| 类型 | 规则 |
| --- | --- |
| Length | 非负有限 du；普通布局裸数值统一采用它 |
| RelativeLength | `{ ratio, reference }`，reference 为 parent.width/parent.height/photo.width/photo.height；尺寸 ratio 非负，可大于 1 |
| Offset | 有符号有限 du 或显式相对长度，正方向向右/下 |
| Weight | 正有限数，只分配 fill 剩余空间，不乘字号 |
| FontSize | `{ value, unit: du / pt }`，value 为正有限数 |

长边 3% 可规范化为 30 du；UI 百分比输入必须转成 du 或带 reference 的相对长度。字体、颜色、透明度和比例均有独立类型，不因使用数字就混同。长度允许小数，不把滑动条整数步长固化为模型约束。

### 7.2 字号意图

`24 du` 保持相对照片比例；`24 pt` 保持标准排版磅值。两者不能只改标签互换。lineHeight 为 natural 或正倍数，倍数作用于解析后的 em，只改变行盒。

Studio 统一显示“字号”并标单位；Gallery 仅在模板暴露该字段时显示相应控件。改变保持单位的命令先用当前输出上下文折算数值以保持当前效果，未来换照片按新单位生效；只切换辅助读数不修改模板意图。输入框自身仍使用 UI 字体/DIP，不随模板字号改变。

Windows UI 的 pt→DIP 使用 96/72 是合法界面转换，不属于照片字号解析。文档/输出 PPI、屏幕真实 PPI 与系统缩放不可互相代替。

### 7.3 OutputContext

布局前捕获目标照片像素宽高（不含边框，默认原图）与输出 PPI（有参与布局的 pt 字号时必需）。目标宽高为正整数，保持原照片方向后的比例，仅允许最终像素取整误差；PPI 为正有限数。不隐式裁切或拉伸。

```text
k = 目标输出中照片长边像素 / 1000
相对字号 emDu = valueDu
固定字号 emDu = valuePt × outputPpi / 72 / k
最终作品像素 = du × k
```

长边 6000 px 时 24 du 对应 144 px；长边 3000 px 时对应 72 px。同为 300 PPI 时 24 pt 在两种输出中均对应 100 px。以上均为 em，不是可见字高。

先确定照片目标尺寸/PPI，再解析字号、测量内容和求最终画布。可选最小画布宽高比只增加构图留白，不改变照片尺寸或 k。首版不通过尚未确定的含边框画布反求 k；指定最终画布尺寸、裁剪和固定印刷页面另属后续构图协议。

上下文归项目、Studio 预览或导出任务。Gallery 不展示 PPI 控件，内部为预览和导出统一提供 300 PPI；Studio 和命令入口仍可显式提供上下文。缺少它不把 pt 值改存 du，也不读取屏幕设置补造。改变目标尺寸/PPI需重新布局；作品预览和 Gallery 照片缩略图只缩放该布局显示，不用代理位图分辨率重新解释 pt。

固定 pt 布局完成后，不可整体缩小最终文件、保留相同 PPI，却仍声称磅值不变。输出支持 PPI 时记录该值。开发者生成模板成品缩略图也可提供显式上下文；运行时读取成品图不进入上述布局。

## 8. 布局与绘制行为

### 8.1 轴尺寸和盒模型

普通后代节点与 Grid 轨道使用 AxisSize：fixed 的 value 是 du 或显式相对长度；content 取自然尺寸并 clamp；fill 在确定空间内分配，默认 weight=1。min 默认 0，max 默认无上限，每张照片求值后须满足 `0 <= min <= max`，fixed 值须在范围内。

AxisSize 约束外盒，包含 padding；自然内容先加 padding，再受约束。扣除父 padding/inset 后的内容尺寸下限为零。背景、内描边和圆角不额外扩大盒；实际圆角不超过半盒宽/半盒高，不反写设计值。零间距、零边框合法，分配或裁切得到零面积时不绘制。

parent 对普通 Stack 子项指父内容盒，对 Grid 子项指已分配 cell，对 Grid 轨道指 Grid 内容盒，对根的后代指根已知轴上的内容盒。不能拿整个 Grid 代替未知 cell。Overlay 自身 parent 为其显式定位参考框。

Measure 每轴输入区分 Definite 与 Intrinsic(min,max)。父轴仅有 max 不算已确定；后代不能在同轴靠 parent ratio/fill 决定父 content 尺寸。静态或运行时发现依赖环时报告路径，不反复测量直至稳定。photo 引用可先行求值。

### 8.2 根与四侧

根没有 size、不是布局中的竞争子项。Placement 是外部尺寸唯一来源：Measure 给根沿边约束，求法向自然尺寸；Arrange 将完整内盒交给根，再由其 layout 对齐子项。需要独立定宽的内容，包一层普通容器。

结构 Placement 四侧厚度均支持 fixed/content，不提供未知最终画布上的 fill；厚度及 min/max 仅允许 du 或 photo.width/photo.height 相对长度，不允许 parent 或最终画布参考。border 侧只接受非负 du/照片相对厚度，不接受 content/fill。上/下沿边长度为 photoWidthDu；左/右在 `span=photo` 时为 photoHeightDu，在 `span=canvas` 时为 canvasHeightDu，扣除沿边 inset 后为 Definite。content 厚度法向为 Intrinsic，即使有 max 或声明画布比例也不能提前当作确定轴。

```text
contentThickness  = clamp(根自然法向尺寸 + 法向两侧 inset, min, max)
canvasHeightDu    = photoHeightDu + topThickness + bottomThickness
baseCanvasWidthDu = photoWidthDu + leftThickness + rightThickness
```

先求上/下厚度并确定 canvasHeightDu，再以各自 span 的沿边长度求左/右厚度；每侧只测量一次。左右跨角只依赖已确定的高度，不建立对另一侧自然尺寸或最终画布宽度的测量依赖。不用反复测量直到稳定。换侧不旋转内容坐标。

默认 span=photo 时，四侧内容区只贴照片对应边，四角归整体画布背景。左栏 span=canvas 时外盒从画布顶到画布底，左上/左下角归左栏；右栏同理。其表面背景、根分配盒与硬裁切均使用该完整范围，Measure 也必须接收同一沿边范围，不能只在绘制阶段拉长。上下栏保持照片宽，因此不与左右跨角区重叠。内容按容器自己的对齐规则在最终内盒中排列；上下边框不等高时，画布中心与照片中心可以不同。

`canvas.minimumAspectRatio` 为可选正有限数，约束最终整数像素画布的宽/高；未声明时不增加比例留白。`canvas.widthExpansionSide` 为 `left / right`，默认 left，指定全部额外宽度的分配侧。该侧必须引用厚度为 content 的结构 Placement；即使当前比例已满足，也不接受 none、border 或 fixed 目标。照片尺寸、字号和 du 比例保持不变，画布高度不因内容或比例联动增长。

比例检查在四侧自然厚度确定后执行：先按目标照片整数像素及上/下厚度求向上取整后的画布像素高，再计算 `ceil(minimumAspectRatio × canvasHeightPx)` 所需像素宽。只有当前向上取整后的像素宽不足时，才向选定侧分配必要增量。不得只比较 du 比例，以免最终像素取整后低于声明下限；计算超出有限值或支持像素范围时返回可定位诊断。

厚度约束包含整个 Placement，不只约束内部内容。比例追加留白后的最终侧厚仍须遵守 content max；max 不足时报告约束不可满足，不静默突破上限、改投另一侧或缩小照片。被 collapse 的目标不因比例要求恢复：已满足比例时保持折叠，需要扩宽时报告目标不可用。keep 的有效空栏可以接收留白。

最终 `canvasWidthDu = photoWidthDu + leftThickness + rightThickness`，其中选定侧厚度包含比例追加留白。追加宽度通过 Arrange 分配给根并按其对齐规则使用，不重新解析或测量文字。fixed 厚度时两轴均可确定；content 法向上的后代在测量阶段仍不得依赖同轴 parent ratio/fill。根在 Arrange 时填充分配盒不属于此类测量循环。沿边过长仍按硬边界裁切；跨角只利用既有上下边框高度，不保证所有比例都能完整显示内容。

### 8.3 Stack / Grid 分配

先过滤禁用、visibility=false 和应 collapse 的空节点，再测量并分配。padding 是容器内部留白，gap 仅在相邻参与项之间，无首尾额外 gap，无 margin 折叠。

Stack 主轴默认 start，交叉轴默认 center；支持主轴 start/center/end、交叉轴 start/center/end/stretch。stretch 改盒，不拉伸字形/图片；无自动换行、space-between 或隐式基线对齐。

Stack 主轴与 Grid 轨道先扣 fixed/content、间隙和 fill 最小尺寸；非负剩余量按权重分配。达到 max 的项冻结，再分给其它 fill。空间不足不把项压到 min 以下，也不缩小 fixed/content，按 overflow 处理。所有 fill 达到 max 后，余白由对齐决定。

weight 只属于上述分配组。Stack 交叉轴、Grid cell 内子项的 fill 各自填满分配轴，不再次与兄弟竞争。Grid content 轨道取参与单元子项最大自然尺寸，空 content 轨道可为零；只有保留的非零轨道间产生 gap。fixed/fill/min 表示显式保留轨道空间。

### 8.4 自动分隔与独立线

Stack.separator 声明相邻可见普通内容之间的线或字形。生成结果不是节点，不分配持久 nodeId，不可作为能力/样式引用目标；诊断标识可以临时派生。

collapse/隐藏项先移除；Spacer、Rule、keep 空盒作为结构屏障。只在直接相邻且均有语义可见内容的普通项之间生成分隔，不跨越留白或装饰线连接。存在性在 Measure 前根据解析后非空 Text、有效 Graphic 后代判定，不以背景/空盒冒充内容，也不读取裁切、视口或绘制后的像素；透明度/着色只改变绘制，不反过来改变分隔判定。

分隔符居中占用两项之间的主轴槽，槽长为 `max(gap, separatorNaturalMainSize)`，不再额外叠加两份 gap。线的主轴自然尺寸为描边宽，字形按容器文字样式度量；线交叉长度按最终内容盒的显式长度/比例求值，不建立父交叉轴自然尺寸。分隔符不使空父容器变为非空。

RuleNode 是独立装饰线，使用自己的尺寸与描边，无端点引用。只需分隔品牌组与参数组时，先组合成两个子容器，再由外层 Stack 插入分隔。

### 8.5 Overlay

定位 reference 为有类型的 `photo / canvas / framePlacement { placementId }`；后者只能引用结构 Placement。定位参考与裁切独立：clip 为 reference 或 canvas（默认），最终画布始终硬裁切。

先确定画布、四侧和照片框，再计算 Overlay；Overlay 永不参与画布撑开，不引用其它 Overlay 来求尺寸。reference 缺失、被折叠或无有效面积时返回目标不可用，不偷偷回退到照片框。

Overlay width/height 用 AxisSize，fill 使用参考轴，content 按自然尺寸和 min/max 求值；它的根同样不声明 size。锚点对齐最终外盒，再加有符号 offset，正向始终右/下；inset 只控制盒内留白。

绘制阶段为整体背景、照片/结构区域、结构内容、Overlay；同级 Overlay 按 placements 中的相对数组顺序绘制，后者在上，命中逆序，不再加另一份竞争 zIndex。

### 8.6 图形、裁切与空内容

Logo/Icon 使用设计盒和 contain，真实比例完整适配、默认居中。两轴确定时换品牌不改占位；一轴确定、另一轴 content 时按真实比例求值。两轴均靠资源自然像素 content 无效，不能让源文件分辨率决定显示大小。

资源注册表不选择隐式设计容器；取消 logoBaseScale/logoScalePercent/logoHeightLogical/contentScale 倍率链，不为避让邻项二次缩 Logo。需要整组变换时另立协议，首版不持久化 scale。

容器 overflow 为 clip（默认）或 visible；clip 与祖先相交，visible 不越过仍裁切的祖先。结构 Placement 外盒、Overlay 声明裁切及最终画布是硬边界；Grid 单元本身不额外裁切，需要时放入 clip 容器。超出空间不缩字号、不重排，center/end 仍按带符号剩余空间定位。

| 情况 | 行为 |
| --- | --- |
| enabled=false、visibility=false、Logo source=none | 测量前移除，无尺寸/gap |
| 空 Text/Container，collapse | 不占盒、padding 或背景 |
| 空 Text，keep | 保留显式/min 尺寸及行盒，自然横向宽度为零，无墨迹 |
| 空 Container，keep | 保留显式轨道/min 尺寸和 padding；轨道间 gap 按实际非零轨道计算 |
| 非零 Spacer | 保留布局，且是分隔屏障 |
| Placement keep（默认） | 保留固定厚度或 content 下限、inset 和背景；三者均为零时允许零厚度 |
| Placement collapse | 无布局内容时取消这次放置，不删除其定义/身份 |

keep 空盒/Spacer 可以让祖先保留布局，但不使分隔端点可见。根可为空，Placement 自己决定是否保留表面；空内容不是渲染错误。缺失条件先于空策略，Error 不借空策略隐藏。

布局保持 du 精度，最终画布宽高向上取整；相邻区域共用转换边界，避免各自舍入出缝。允许亚像素字形和线条，不强补一像素。相同输入与 OutputContext 的作品预览、照片缩略图、导出共用布局，只改变显示栅格映射。

## 9. Gallery 编辑能力与实例覆盖

属性类型、底层范围和支持的 node kind 由固定 schema/属性目录决定，不接受任意 JSON 路径或反射式 setter。模板 capabilities 只声明 target、property、mode（editable/readonly/hidden）、允许值、范围/单位及可选显示分组，不携带默认值或已解析字体/内容。

首版核心属性目录如下，表中的分组键逐项为固定键，不代表允许客户端拼接任意路径；发布时校验键与目标 kind 的组合：

| 属性键 | 目标与类型 |
| --- | --- |
| text.content | Text 节点，原子 TextContent |
| text.font.familyId / text.font.weight / text.font.slant / text.font.fallbackFamilyIds | InfoBar 或支持文字样式的节点，分别为注册族 ID、整数、枚举、有序 ID 列表 |
| text.fontSize / text.lineHeight / text.foreground | InfoBar 或支持文字样式的节点，分别为 FontSize、自然/倍数行高、颜色意图 |
| node.enabled | 节点，布尔；不修改源定义的可编辑规则 |
| node.size.width / node.size.height | 非根普通节点，原子 AxisSize |
| graphic.source | Logo，原子的 auto/none/registered 联合 |
| graphic.assetId | Icon，注册资源 ID |
| graphic.tint / graphic.opacity | Logo/Icon，着色联合与 0..1 数值 |
| container.padding / container.background / container.border / container.radius | 容器，分别为四侧长度、背景、内描边、圆角 |
| stack.gap / stack.separator | Stack 容器，长度或自动分隔声明 |
| stack.direction / stack.crossAlign | Stack 容器，排列方向（horizontal / vertical）与交叉轴对齐（start / center / end / stretch） |
| placement.thickness | 结构放置，仅 fixed/content 厚度 |
| placement.width / placement.height / placement.anchor / placement.offset / placement.reference / placement.clip | Overlay，分别按其尺寸、锚点、有符号偏移、参考和裁切类型校验 |
| placement.inset / placement.emptyBehavior | 放置，四侧长度与 keep/collapse |
| formatting.locale / formatting.cameraModelSymbols / formatting.onMissing | template，本实例的作品格式政策 |

结构、node kind、styleId、共享样式列表、能力定义、Grid 轨道和 children 不在 Gallery 可写目录中。节点尺寸等即使受 schema 支持，也仅在模板明确发布对应字段时出现，不自动生成完整设计检查器。其它属性需随固定 schema 扩展，不能靠模板自定义新 setter。

默认不暴露未声明字段。readonly 可展示不可编辑，hidden 不显示；两者均不允许 Gallery 写入。Studio 可编辑完整定义与能力，受 schema/结构不变量约束，不被 Gallery 隐藏策略锁死。

target 是 template、infoBar、placement 或 node 的有类型联合。定义级 node 规则可省略 placementId，表示所有出现；限定某放置则带 placementId。展开后同目标同属性的重复/冲突规则拒绝，不设置隐含优先级。

实例 overrides 持有该实例相对固定 snapshot 的完整稀疏配置，不是相对上次覆盖的另一个补丁。节点目标为 placementId+nodeId+property，节点必须属于该放置引用的 InfoBar；InfoBar 样式覆盖同样限定出现，Placement 属性只用 placementId，template 格式字段作用于本实例。

每个覆盖值携带该属性完整类型值；Logo source、FontSize、TextContent 等联合值原子替换。字体族、字重、字形等样式属性各自独立覆盖；不克隆整份解析样式。缺少表示无覆盖，false/0/空串均保留各自语义。显式 inherit 仅允许用于可继承样式属性，载荷为 inherit 或 typedValue，不把 inherit 当成缺少 value/unit 的非法 FontSize。

重复目标/属性、同一目标内父对象/子属性重叠的写入键或非法目标拒绝；父容器和子节点各自合法的样式覆盖不属于重复。归一化按声明意图判等，不能只因当前照片的已解析值相同就删除显式值或 inherit。

FontSize 能力的 allowedUnits 与每单位范围分别声明，不能用一份无单位范围混约束 pt/du。范围和 allowedUnits 校验用户提交的显式业务值，不套用到 inherit 标记；最终级联值仍需满足领域合法性。父样式继承传播不算对每个叶节点的直接编辑，不额外套叶节点的编辑范围。Reset 只删除指定覆盖；业务 Clear/None/关闭不是 Reset。

命令捕获具体目标集合与预期 editRevision，选择改变不改变在途目标。逐实例验证能力、值和对应渲染上下文，全部候选成功后原子发布；失败全批不变，不能静默跳过不支持的照片。逐目标诊断与用户显式筛选可以独立进行。

## 10. 操作语义与异步保存

### 10.1 命令方向

| 命令 | 归属 | 结果 |
| --- | --- | --- |
| ApplyTemplate | Gallery 模板选择 | 将指定已发布 snapshot 应用到照片，新 instanceId、空覆盖；替换旧调整可撤销，不写库 |
| EditFields / ResetFields | Gallery | 只写/移除允许的实例字段覆盖，不修改定义或照片元数据来源 |
| OpenInStudio | Studio | 从库捕获草稿，或从实例创建已物化候选；打开不改来源 |
| ApplyDraft | Studio 跨工作区 | 校验后捕获临时 snapshot 应用到照片，来源记 draftId，不冒充发布 revision |
| Save | Studio | 新草稿命名创建，用户条目按预期 entryVersion 原位保存；内置只读，走 SaveAs |
| SaveAs | Studio | 新 templateId、contentRevision=1，成功后草稿保存目标改绑新条目，基线接受实际写入内容 |
| SaveCopy | Studio | 写独立新条目；来源草稿保存目标、基线、脏状态均不变 |
| Rename / DeleteEntry | Studio 模板管理 | 修改/删除指定库条目；不改 Gallery 快照，不连带删除资源 |
| UpdateInstance | 领域服务 / Studio 流程 | 显式迁移到新发布内容，保留 instanceId，迁移覆盖后增加 editRevision；Gallery 不另设版本管理界面 |

Gallery 单纯浏览只改变候选选择；写照片由 Apply 命令完成。UI 可以点击即应用，但必须遵守同一命令结果。无照片目标或失败时不创建隐形实例。

### 10.2 从实例固化

Studio 捕获固定定义、能力和已提交模板覆盖，生成完整设计候选，不串联 savedOverrides 继承链。若同一 InfoBar 的不同放置已有不同配置，先按配置分离内容树、重写 ID/引用和能力，再物化；相同配置可继续共享。

保留动态字段、字体/颜色意图、分隔与 Auto/None；不保存当前照片文字或解析品牌。返回 ID 映射供 Studio 选择/诊断使用，不回写来源实例。相同输入下物化前后应渲染等价。

### 10.3 保存基线与并发回调

保存前捕获独立候选、draftId、保存目标/其绑定代次、预期 entryVersion。库写操作在同一草稿内串行；写盘期间可继续编辑内容或切换工作区，但不能由另一并行保存随意重定向同一目标。

成功 Save 接受实际写入的定义、能力及条目元信息为基线；成功 SaveAs 改绑新条目并用这些实际写入值建立新基线。未被用户更新的名称、thumbnailId、origin 等随新目标采用已写值；写盘期间较新的内容或元信息输入保留，与已写基线比较后仍可为脏。成功 SaveCopy 不接受来源基线，也不改来源元信息。

用户已切换草稿时，回调只能更新原草稿仍有效的会话，不能把当前界面切回。来源保存绑定已变或会话已关闭时，不让过期回调覆盖新状态；已提交文件仍按成功操作记录。写入失败不改保存目标/基线，提交前取消终止，提交后不能误报未保存。

SaveAs/SaveCopy 继承来源 thumbnailId，无来源取默认；origin 只记来源（templateId、可选 templateName 与 contentRevision），不形成继承或自动更新。templateName 是取得设计时来源的名称，用于显示“基于 …”，须同时有 templateId。它们均不改原库文件或来源 Gallery 实例。普通 Save 无变化为 no-op；名称等元信息改变仍需存储提交。

### 10.4 显式更新

同一 templateId 内按稳定 placementId/nodeId 及所属 InfoBar 映射；同栏换父容器可保留覆盖。跨模板局部 ID 相等不构成身份相同，使用重新 Apply 或明确映射。

逐项检查目标、节点/属性类型、新能力和允许值。兼容覆盖继续覆盖新默认，与新默认语义相同的值可归一化删除。删除、跨栏移动、类型改变或能力收紧造成冲突时，默认阻止整个更新；明确丢弃/改指后才能重新提交，不猜测名称或位置。

先给出默认效果与覆盖迁移报告，通过目标上下文校验后原子替换 snapshot+overrides；任何失败或过期 editRevision 保持原实例。来源库缺失仍可渲染/编辑快照，并由 Studio 捕获新草稿；无来源更新入口。临时草稿实例不能隐式升级成发布身份。

## 11. 普通资源与模板缩略图

### 11.1 开放注册资源

字体、Logo、分类模板素材按当前有效注册表解析。支持用户注册个人 Logo、SVG 等；只持久化注册 ID，不存物理路径、资源内容 hash、不可变版本或 Auto 匹配表锁定修订。正常资源更新不被模板拒绝。

注册 ID 唯一性、格式、路径边界、可读性、素材格式和真实尺寸仍校验。资源暂缺是资源诊断，不是模板格式不兼容；Studio 可打开有效设计并补注册。实际渲染按资源类型的明确回退/失败政策处理，不静默换另一 Logo。

快照固定设计和资源引用，不冻结字节或未来渲染器。同 ID 更新可改变效果，不递增模板内容版本或把草稿标脏；识别变化后清理资源/度量/作品缓存。内部可用 hash/修订号做缓存失效，不变成模板加载门槛。不新增热重载承诺，不保证跨机器逐像素归档。

assets/icons 按 `<categoryKey>/<templateKey>/` 组织外部装饰，shared 放共享素材；目录不自动注册、不决定节点类型，也不是 UI 图标目录。分类用非本地化键，改分类/文件位置不改已分配 assetId。Logo、字体、模板 JSON 与受控缩略图分别管理。

当前印象边框仍有 parameter-frame.svg 及 Icon.label 引用，属于旧实现；新规则将基本标签内部化。本次不移动/删除旧 SVG、清单或模板引用，后续实现验证后处理。

### 11.2 受控模板卡片

开发者预先指定 thumbnailId 和成品集合，随应用分发，可复用 assets/template-previews。只控制模板库卡片，主预览、Gallery 照片缩略图和 Studio 样片仍动态渲染。

条目只保存 thumbnailId，不保存用户图片路径/URL。内置由开发者指定，另存沿用来源，新建取默认。若提供选择也限集合内；不开放任意上传、自注册或编辑卡片图，不要求按用户参数动态截图。卡片是识别示意，不保证反映自定义 Logo 或工作草稿。

运行时解码/缩放成品，不构造模板布局请求。缺失/无效图回退默认项，再失败用内置占位，不阻止模板编辑与导出。格式、解码、尺寸、路径和引用仍校验。

thumbnailId 属条目元信息，不进 contentHash/contentRevision；显式改绑定推进 entryVersion。同 ID 成品图更新刷新卡片缓存。普通设计资源注册不得覆盖该集合。

## 12. 持久化、版本与验证

### 12.1 文档边界

| 文档 | 保存 | 不保存 |
| --- | --- | --- |
| 库模板 schemaVersion=2 | 条目元信息、当前完整 revision、entryVersion、时间戳、origin | 照片值、实例、UI状态、资源路径、defaultsSnapshot、渲染结果 |
| Gallery 项目 schemaVersion=1 | 照片身份/项目资源定位、元数据覆盖、实例完整 snapshot 与 overrides、输出设置 | 文字/几何缓存、像素和原生句柄 |
| Studio 恢复 schemaVersion=1 | 来源、保存目标/基线、候选、输入缓冲、条目元信息、预览上下文 | 不冒充发布条目；撤销历史首版不承诺跨重启恢复 |

项目可以按 contentHash 去重，但必须自带完整内容，不能只存库 ID。照片文件定位属于项目资源，不混进模板。恢复数据重新校验，不直接当有效 Native 输入。

### 12.2 版本和完整性

| 字段 | 职责 |
| --- | --- |
| 本文契约版本 8 | 讨论整合版本，不参与文件解析 |
| definition.formatVersion=8 | 新结构、样式、绑定和单位格式；不支持旧 v5/v6/v7 |
| capabilities.formatVersion=2 | 只含编辑政策的新目标格式 |
| 各文档 schemaVersion | 外部包装版本，分别校验 |
| contentRevision | 同 templateId 从 1 起，定义/样式/格式/能力实际变化时单调加 1 |
| contentHash | SHA-256 内容校验及去重，不是计数器或并发锁 |
| entryVersion | 每次成功修改库文档单调加 1，含重命名/缩略图绑定；写入 compare-and-swap |
| editRevision | 实例/草稿内存编辑修订，保护命令与过期预览；不当模板版本 |
| createdAt/updatedAt | 审计时间，不承担内容判等或并发锁 |

hash 输入仅 `{ definition, capabilities }` 的规范 JSON。对象键按 Ordinal 排序，UTF-8 无 BOM；数组顺序保留；数字使用无冗余尾零/指数的十进制形式，负零为 0；字符串保留原 Unicode，固定转义引号/反斜杠，控制字符用小写六字符 Unicode 转义，不接受孤立代理项。格式固定缺省按同一规则补齐，不能读取应用配置。

名称、说明、标签/分类、thumbnailId、时间、origin、templateId 和版本计数不入内容 hash；定义中的节点/资源 ID 字符串参与，资源及缩略图字节不参与。重命名不改 contentRevision/hash；同内容另存可同 hash，但 ID 和内容计数独立。

首版库只需当前头版本，不承诺历史版本浏览；旧内容由实例/恢复快照保有。旧 presetRevision/updatedAt 不复用为新内容版本或并发令牌。

### 12.3 验证与提交

- 文档校验：版本、未知/重复字段、必需值、ID/树/引用、样式级联、能力和内容 hash；非法文档报告字段路径，不静默修复。格式内未知字段拒绝。
- 上下文就绪校验：具体照片、元数据、OutputContext、参与资源、尺寸依赖和允许值；缺 PPI/资源等状态不混报为格式损坏。Studio 可保存结构有效但尚不可渲染的设计，不能冒称其已渲染成功。
- 渲染校验：最终数值、画布/内存预算与 Native 边界。超限明确失败，不改小设计。Gallery 应用、字段事务和导出使用对应目标上下文；预览失败不撤销已成功的库保存。

发布前解析设计默认值，保证有完整根样式和格式政策；固定 schema 缺省合法，独立 defaultsSnapshot 与来自当前应用的隐含补值均不写入新格式。

写入捕获独立候选，校验/序列化后写同目录唯一临时文件，刷新磁盘并原子提交。新建不覆盖，更新在同一存储门控内核对 entryVersion；对同一存储位置使用跨进程互斥，不能只靠仓库实例的 SemaphoreSlim。冲突返回最新版本，不自动合并结构树。

单个坏条目不阻止其它有效条目加载。删除条目只针对指定身份，不清理用户素材或已应用快照。文件迁移/删除另按明确授权执行，不因破坏性格式升级默认删除旧数据。

### 12.4 缓存与请求

实际作品缓存包含 contentHash、完整 overrides、照片/元数据版本、OutputContext、当次资源失效标记与渲染器版本。格式政策已在定义/覆盖内，不再另读全局型号符号化设置。模板卡片使用独立成品图缓存。

异步请求捕获输入和目标修订，过期/取消结果不能替换新预览。导出批次固定其输入和输出设置，照片级成功/失败属任务结果，不与字段批量事务混同。Native 只接收解析后的物理绘制计划及资源信息，不承接编辑器草稿、绑定表达式或容器编辑逻辑。

## 13. 首版范围与升级

本版纳入全部已确认评审调整：单一默认来源、固定样式级联、类型化内容/缺失、仅政策能力、Placement 根入口、Stack 自动分隔、Studio SaveAs/SaveCopy 和复制语义、Overlay 参考/裁切分离、可选最小画布比例及左右结构栏跨角，以及用户明确修订的开放资源、受控缩略图、分类素材与内部参数标签。

明确不纳入：旧格式执行器/无损导入承诺、任意脚本、富文本逐字样式、CSS 选择器/样式继承链、Grid span、Layer/自由画布、任意变换、固定打印页面/最终画布反求、资源版本锁和自动打包、跨进程结构合并、库历史浏览。以后有明确需求再扩展，不留下本版必须猜测的行为。

随包模板与能力按新格式重建，以新不变量及明确几何结果验收，不要求旧截图相同。旧导入器可另立需求；不兼容文件保留并报告，不自动清理用户目录。内置参数标签已采用内部绘制；现有 assets/icons 参数框文件及登记 ID 仍可由用户设计引用，继续保留，不因内置模板未使用而删除。

## 14. 发布内容示例

以下是当前 v8 snapshot 中定义与能力的完整最小示例，依赖所示字体族已登记；不含外层条目 ID/时间及需要计算的 contentHash。它由当前文档编解码器校验，应用不再保留旧格式加载器。schema 固定缺省适用于省略的普通节点/布局可选属性，根未声明 size。

```json
{
    "definition": {
        "formatVersion": 8,
        "canvas": { "photoCornerRadius": 0 },
        "background": { "mode": "solid", "color": "#FFFFFFFF" },
        "rootTextStyle": {
            "font": {
                "familyId": "montserrat",
                "weight": 400,
                "slant": "normal",
                "fallbackFamilyIds": []
            },
            "fontSize": { "value": 24, "unit": "du" },
            "lineHeight": "natural",
            "foreground": { "mode": "solid", "color": "#FF111111" }
        },
        "textStyles": [],
        "formatting": {
            "locale": "invariant",
            "cameraModelSymbols": false,
            "onMissing": { "mode": "hideSegment" }
        },
        "frame": {
            "top": { "type": "none" },
            "right": { "type": "none" },
            "bottom": { "type": "infoBar", "placementId": "bottom-placement" },
            "left": { "type": "none" }
        },
        "placements": [
            {
                "placementId": "bottom-placement",
                "kind": "frame",
                "infoBarId": "camera-info",
                "thickness": { "mode": "content", "min": 64, "max": 160 },
                "inset": { "top": 12, "right": 20, "bottom": 12, "left": 20 },
                "emptyBehavior": "keep"
            }
        ],
        "infoBars": [
            {
                "infoBarId": "camera-info",
                "background": { "mode": "solid", "color": "#FFFFFFFF" },
                "root": {
                    "nodeId": "camera-root",
                    "kind": "container",
                    "layout": {
                        "type": "stack",
                        "direction": "horizontal",
                        "gap": 18,
                        "mainAlign": "center",
                        "crossAlign": "center"
                    },
                    "children": [
                        {
                            "layout": {},
                            "node": {
                                "nodeId": "camera-model",
                                "kind": "text",
                                "content": {
                                    "segments": [
                                        { "type": "metadata", "field": "camera.model" }
                                    ],
                                    "separator": " "
                                }
                            }
                        }
                    ]
                }
            }
        ]
    },
    "capabilities": {
        "formatVersion": 2,
        "rules": [
            {
                "target": { "kind": "node", "nodeId": "camera-model" },
                "property": "text.content",
                "mode": "editable"
            },
            {
                "target": { "kind": "node", "nodeId": "camera-model" },
                "property": "text.fontSize",
                "mode": "editable",
                "allowedUnits": ["du", "pt"],
                "ranges": {
                    "du": { "min": 8, "max": 72 },
                    "pt": { "min": 6, "max": 72 }
                }
            }
        ]
    }
}
```

## 15. 实现验收清单

- 发布/打开/Reset 不依赖当前应用默认，快照没有 defaultsSnapshot；改应用新建偏好不改变已有设计。
- Gallery 只选模板/编辑允许字段，项目保存不写模板库；实例固化先创建 Studio 草稿。
- 同 InfoBar 两次放置的实例覆盖独立，Studio 共享编辑/分离、普通/关联复制符合身份表。
- 同栏移动保 ID；跨栏更新冲突、复制内部引用重写、删除依赖处理与撤销原 ID 恢复正确。
- 样式按固定优先级独立解析，父覆盖可继承、子显式值优先，Reset 与 inherit/None 不混淆。
- 字体族/字重/字形只有一份请求真值，真实 face 为派生；颜色意图与最终色分开，不采样自身前景。
- 元数据 Value/Missing/Error、prefix/suffix、fallback、hideNode、片段分隔与最小 visibility 均有明确结果；静态 F 不在隐藏值旁留下孤立空框。
- du/pt 保存往返保留意图，换照片/输出 PPI 结果正确，代理尺寸和屏幕 DPI 不参与照片字号求值。
- 根无 size，四侧按已声明依赖顺序用 Definite/Intrinsic 约束各测量一次；content 法向即使有 max 或画布比例也不能错误接受子 fill/ratio。
- 最小画布比例按最终整数像素验收，只扩指定 content 左/右栏并遵守 max；折叠目标不复活，照片/字号不变；左右跨角的测量、对齐、表面与 clip 一致，四角归属明确。
- Stack 分隔在隐藏/留白/keep 空盒时正确生成或中断，gap 只计一次；无持久端点引用。
- Grid 空轨道、固定/填充空间不足、padding/inset 扣减、裁切、零面积和亚像素边界确定。
- Overlay 分别以照片/画布/结构框定位，clip 独立，缺失或折叠参考明确失败，不撑大画布，绘制/命中顺序唯一。
- SaveAs 改绑新目标、SaveCopy 不改来源基线，异步新编辑保持脏，切草稿后回调不抢回界面；失败/冲突不覆盖旧文档。
- 发布/重命名/删除库条目不自动修改 Gallery；显式更新不猜测身份，不丢失不兼容覆盖。
- 普通资源可注册和替换，同 ID 变更不触发模板兼容拒绝；资源变化使相关作品缓存失效。
- 分类模板素材使用注册 ID，F/S/ISO 基本框内部绘制；Logo、字体及卡片集合职责分开。
- 卡片只用开发者集合，缺失回退默认/占位；照片缩略图与作品预览仍动态渲染。
- 不同 contentHash/覆盖/元数据/OutputContext/资源状态不会误用缓存；相同输入的实际预览和导出布局一致。
- 文档未知字段、ID/引用/循环、过期命令、预算超限均有明确诊断，不通过丢字段、静默缩小或混用旧格式修复。
