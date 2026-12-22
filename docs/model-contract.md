# Parergon 模型契约

整理日期：`2026-12-21`。本文定义 V1.0.0 模板库、Gallery 与 Studio 的领域模型、样式字体、动态绑定、单位与布局规则。文件写法与仓库事务见[模板系统](template.md)，共享资源注册见[资产管理](assets.md)。

## 1. 核心原则与数据结构

1. **三方隔离**：模板库保存已发布设计，Gallery 保存照片的独立实例，Studio 保存隔离的编辑草稿，三者不共享可变集合。
2. **职责边界**：Gallery 限于选择模板及编辑由模板结构推导的开放字段；模板保存、另存、副本和结构编辑只属于 Studio。
3. **尺寸与空间**：`InfoBar` 同时持有外部放置属性（所在边、厚度、`inset`）与内容；布局和字号统一使用照片长边归一化的 `du`（`1000 du`）。
4. **节点所有权**：每个节点拥有唯一稳定 ID 且仅归属一个父容器；每个 `InfoBar` 仅属于一条边或叠加列表，复制总是生成独立内容。

```mermaid
flowchart TD
    Entry[TemplateLibraryEntry] --> Revision[TemplateRevision]
    Revision --> Snapshot[不可变 TemplateSnapshot]
    Snapshot --> Definition[TemplateDefinition]
    Definition --> Styles[根文字样式 / 共享文字样式 / 格式政策]
    Definition --> Frame[Canvas / Background / Frame 四条边]
    Definition --> Overlays[overlays 叠加列表]
    Frame -->|每条边至多一个| Bars[InfoBar]
    Overlays --> Bars
    Bars --> Root[根 Container]
    Root --> Children[ChildSlot / 子容器 / 内容节点]
    Instance[GalleryWatermarkInstance] -->|捕获完整内容| Snapshot
    Instance --> Overrides[实例字段覆盖]
    Draft[StudioDraft] -->|独立副本| Definition
```

### 1.1 聚合与节点类型

| 类型 | 核心字段与职责 |
| --- | --- |
| `TemplateLibraryEntry` | `templateId`、名称、说明、标签、派生分类、来源类型、可选 `previewSample`、当前 `revision`、`entryVersion`、时间戳、可选 `origin`（内置只读） |
| `TemplateRevision` | `templateId`、`contentRevision`、`snapshot` |
| `TemplateSnapshot` | `contentHash` 与完整 `definition`；Gallery 开放项由 `definition` 实时推导，不持久化 |
| `TemplateDefinition` | `formatVersion=10`、`canvas`、`background`、`frame`、`overlays`、`rootTextStyle`、`textStyles`、`formatting` |
| `InfoBar` | `id`、`inset`、`emptyBehavior`、可选 `styleId`/内联样式、唯一根容器；边上另含 `thickness` 与 `span`，叠加另含宽高、`reference`、`anchor`、`offset`、`clip` |
| `GalleryWatermarkInstance` | `instanceId`、`photoId`、来源、固定 `snapshot`、完整稀疏 `overrides`、内存 `editRevision` |
| `StudioDraft` | `draftId`、来源、保存目标/预期 `entryVersion`、保存基线、工作定义、条目元信息、输入缓冲、`editRevision` |

`InfoBar` 与外框边框本身始终透明，不拥有独立背景；外框与信息栏区域由画布的整体 `background`（纯色或模糊照片）统一承载。普通非根容器可按需设置局部背景、内描边与圆角（底框样式）。

| 节点 | 共有字段与自有字段 |
| --- | --- |
| 共有字段 | `nodeId`、可选作者 `displayName`、`enabled`（默认 `true`）、`visibility`（默认 `always`）、`emptyBehavior`（默认 `collapse`）、`size`（默认两轴 `content`；根容器无 `size`）、可选 `styleId`/内联文字样式 |
| `ContainerNode` | `layout`（`horizontal`/`vertical`/`grid`）、`padding`、背景/内描边/圆角、`overflow`、`children[]`（有序 `ChildSlot`）、可选 `asCard` |
| `TextNode` | `TextContent`、可选 `label { text, box: none / outline }`（字号为数值 0.8 倍，纵向带框标签按最宽对齐） |
| `LogoNode` | `source`（`auto { prefer, fallback }` / `none` / `registered(assetId)`）、着色 `tint`、透明度 `opacity`（`0..1`）；当 `source` 含 `fallback: text` 且命中厂商未知或无匹配形态时自动回退为全大写厂商名称文字排版 |

`asCard: true` 将容器标记为 Gallery 组合卡片（卡片内不能再嵌套卡片），影响编辑器分组与能力推导，不改变布局与渲染。

## 2. 四侧、叠加与结构操作

- **四侧定义**：`frame.top/right/bottom/left` 每条边为 `none`、`border { thickness }` 或 `infoBar`。每条边至多一个 `InfoBar`，由所在边位置确定，不另存 `side`。左/右栏支持 `span: photo | canvas`；上/下栏始终沿照片宽度。
- **叠加列表**：`overlays` 按数组顺序绘制（后者在上），定位参考 `reference` 为 `photo`、`canvas` 或某条已存在 `InfoBar` 的边 `frame { side }`。
- **标识规则**：`templateId` 为非空小写 GUID N（内置使用稳定 `builtin.*` ID）；`InfoBar.id`、`nodeId`、`styleId` 在定义内全局唯一（`nodeId` 跨全部 `InfoBar` 唯一），使用 `Ordinal` 判等，不因重排、改名或跨容器移动改变。
- **Studio 结构命令**：同栏重排/换父保持 `nodeId`；复制节点/子树或复制 `InfoBar` 为所有新副本分配新 ID，得到独立内容树；删除 `InfoBar` 所在边置 `none`，若有以其为参考的叠加须连同删除或改指；撤销完整恢复原 ID 与引用。

## 3. 样式、字体与颜色

### 3.1 固定级联

共享样式（`textStyles`）为扁平 `TextStyle`（字体族、字重、字形、`fallbackFamilyIds`、`fontSize`、`lineHeight`、`foreground`、可选 `alignment`），无嵌套继承。级联层次固定为 `模板 rootTextStyle → InfoBar → 根容器 → 普通后代`；`rootTextStyle` 必须写全且不向应用继承。

```text
该出现的实例覆盖 > 本对象内联声明 > 本对象共享文字样式 > 上级样式
```

字段缺少表示本层不声明；`{ mode: inherit }` 表示显式继承上级该属性，跳过本对象内联/共享样式；`Reset` 移除实例覆盖，恢复模板级联。

### 3.2 字体请求

字体请求包含 `familyId`、`weight`（`light` 300、`regular` 400、`semibold` 600、`bold` 700）、`slant`（`normal` / `italic`）及有序 `fallbackFamilyIds`。

字体族只需注册 `regular`。缺少请求档位或斜体时不报错，按固定规则就近取值并通过 Native `syntheticBold` / `syntheticItalic` 合成：
- `semibold` 依次取 `semibold → bold → 加粗 regular`；`bold` 依次取 `bold → semibold → 加粗 regular`；`light` 依次取 `light → regular`；
- `italic` 优先取同档位原生斜体，缺少时由正体倾斜；
- `fallbackFamilyIds` 中的每个字体族按同一请求各自取字形；仅当字体族无任何可用字形时作为资源诊断失败。

### 3.3 颜色与图形着色

文字 `foreground` 为 `solid { color }`（`#AARRGGBB`）或 `autoContrast { reference: photo | placementBackground }`：
- `photo` 作用域基于整张已应用方向的照片基底采样；`placementBackground` 基于该 `InfoBar` 外盒与画布的交集在画布背景与照片合成底图上采样，不采样容器装饰、文字、图形或其他 `Overlay`。
- 每个参考盒取 `8×8` 样本，按色彩配置转换后比较黑/白候选对比度的 `10%` 分位值，较强者胜出（平局取黑色）；透明样本以白色评分底合成（不填充输出）。详情见[色彩管理](color.md#自动前景色)。

`Logo.tint` 为 `none`（保留原色）、`solid { color }` 或 `foreground`（跟随最终文字前景意图）；`opacity` 为 `0..1`。

## 4. 动态内容与可见性

`TextContent` 由有序片段（`Literal` / `MetadataBinding`）及片段间 `separator` 组成，通过 `formatting` 声明模板默认 `locale`、`cameraModelSymbols` 与 `onMissing`（`hideSegment` / `hideNode` / `fallback { text }`）。

- **五类格式化器**：`text`、`number`（`format`、`unit`）、`dateTime`（`format`）、`shutterSpeed`（`precision`）、`gpsCoordinates`。
- **求值流水线**：`字段取值 → 类型化格式化 → 缺失政策 → 前后缀 → 仅连接存活且非空片段 → TextNode 空判断 → 容器空策略`。
- **状态区分**：严格区分 `Value` / `Missing` / `Error`；`0` 与 `false` 不是 `Missing`，任一求值片段发生 `Error`（如非法字段或格式化错误）优先于 `hideNode` 使本次构建失败。
- **最小可见性**：`visibility` 为 `always` 或 `{ when: metadataPresent, field }`（仅检查原始字段存在性），用于整组标签与数值联动显隐。

## 5. 单位、字号与输出上下文

设计空间以应用 EXIF 方向后的照片尺寸 $W \times H$ 为基准，长边 $L = \max(W, H)$ 恒为 `1000 du`：

```text
photoWidthDu  = W × 1000 / L
photoHeightDu = H × 1000 / L
k             = 目标输出照片长边像素 / 1000
最终作品像素  = du × k
```

- **长度与字号**：普通布局长度支持数值（`du`）或相对长度 `{ ratio, reference }`（`parent.width` / `parent.height` / `photo.width` / `photo.height`）；`FontSize` 在模板中恒以正有限 `du` 保存，`lineHeight` 为 `natural` 或正倍数。
- **`OutputContext`**：布局前捕获目标照片像素尺寸与输出 PPI。Gallery 内部统一提供 `300 PPI`（不依赖屏幕 DPI 或预览代理尺寸），仅用于向用户展示及输入换算 `pt` 读数（`pt = du × k × 72 / PPI`），写入模板与覆盖仍恒为 `du`。

## 6. 布局与绘制行为

### 6.1 盒模型与四侧测量顺序

- 节点与 Grid 轨道使用 `AxisSize`（`fixed` / `content` / `fill` + `min` / `max`）；`Measure` 区分 `Definite` 与 `Intrinsic(min, max)`，同轴禁止循环依赖。根容器无 `size`，直接接收 `InfoBar` 扣除 `inset` 后的分配盒。
- 测量顺序：先求上/下厚度确定 `canvasHeightDu`，再以各自 `span`（`photo` 或 `canvas`）的沿边高度求左/右厚度，每侧只测量一次；`span=canvas` 时外盒与硬裁切跨越完整画布高度。
- 最小画布比例与外装裱对称补白（四步画布管线与二选一规则）：
  1. 先依据照片裁剪规格（`PhotoCropSpec`）从 EXIF 纠偏原图求得裁后像素尺寸作为 `1000 du` 基准；
  2. 完成四侧 `InfoBar` 测量并检查模板 `canvas.minimumAspectRatio`：若实际触发模板自带扩宽（`pixelWidth < requiredWidth`），则向 `canvas.widthExpansionSide` 指定的 `content` 侧栏追加留白并标记 `TemplateMinimumAspect`，此时跳过外装裱对称补白；
  3. 若未触发模板补白且用户开启成片对称补白（`CanvasAspectPadMode.FollowPhotoCrop`），则在调用 `Arrange` 之前计算目标画布整数像素尺寸与对称偏移 `(OuterPadLeftPx, OuterPadTopPx)`，以平移后的内画布一次性完成放置并标记 `OuterMatSymmetric`；
  4. 最终画布同时受 `128,000,000 px`（128MP）面积预算与单边 `<= 32,768 px` 长度守卫约束。

### 6.2 容器排版、分隔符与裁切

- **Stack**：支持 `horizontal` / `vertical`、主轴 `start`/`center`/`end`/`spaceBetween`、交叉轴 `start`/`center`/`end`/`stretch`、`gap` 与自动 `separator`。剩余空间扣除固定项、`gap` 与 `fill` 下限后按 `weight` 分配，触及 `max` 冻结后继续分给其他 `fill` 项。
- **Grid**：显式 `rows`/`columns`（`fixed`/`content`/`fill`）与 `rowGap`/`columnGap`，每单元至多一个子项，无跨轨或自动流。
- **自动分隔**：`Stack.separator`（`glyph` / `line` / `cross` / `dot`）仅在相邻且均有语义可见内容的直接子项之间生成，不跨越 `keep` 空盒，左右均保留完整主轴 `gap` 槽位（`2 × gap + mainSize`）。
- **Overlay**：先确定画布与四侧，再以 `reference` 求位置、锚点与 `offset`；`clip` 支持 `reference` 或 `canvas`，永不撑大画布，按数组顺序绘制。
- **空内容与裁切**：`enabled=false`、`visibility=false`、`Logo source=none` 测量前移除；`collapse` 不占空间，`keep` 保留自身尺寸与 `inset`。容器 `overflow` 默认 `clip`，超界按放置外盒与画布硬边界裁切，不重排或自动缩小布局。

## 7. Gallery 开放项与实例覆盖

Gallery 可编辑字段由 `TemplateCapabilityCatalog.Derive(definition)` 按对象类型固定推导：

| 对象 | 开放的属性 |
| --- | --- |
| 模板画布与外框（`TemplateCapabilityTarget`，对应“边框与外观”卡片） | `frame.borderThickness`（存在纯边框边时开放，按原比例联动）、`frame.{top\|right\|bottom\|left}BarThickness`（存在可调结构信息栏边时开放）、`canvas.photoCornerRadius`、`canvas.photoShadow` |
| 文字（`TextNode`） | `text.content`、`text.fontSize`、`text.align`、`text.font.familyId`、`text.font.weight`、`text.font.slant`、`text.foreground` |
| 图形（`LogoNode`） | `graphic.source` |
| 卡片容器（`asCard` 的 Stack） | 共用的 `text.font.familyId` / `text.font.weight` / `text.font.slant` / `text.foreground`，以及 `stack.direction`、`stack.crossAlign`、`stack.gap`（`0–40`） |
| 带分隔符的 Stack、纯多 Logo 横向品牌组、含 Logo 的横向 `asCard` 卡片 | `stack.separator` |
| 叠加 InfoBar | `placement.anchor` |

实例 `overrides` 保存相对固定 `snapshot` 的稀疏键值对（`nodeId + property` 或 `placementId + property`）；`Reset` 移除对应覆盖并恢复模板声明，`inherit` 与与默认相等的显式值均保留各自语义意图。批量提交先逐照片校验上下文，全部通过后原子发布，失败则全批不变。

## 8. 持久化版本与内容哈希

| 标识或字段 | 职责与规则 |
| --- | --- |
| `definition.formatVersion` | `10`（现行唯一模板定义格式） |
| `library.schemaVersion` | `2`（模板库条目文档包装版本） |
| `contentRevision` | 用户条目同 `templateId` 从 `1` 起，仅在 `contentHash` 变化时加 `1`；内置条目不写入文件，固定为 `1` |
| `contentHash` | 对补齐缺省后的完整 `{ definition }` 规范 JSON（键按 `Ordinal` 排序、UTF-8 无 BOM）计算 SHA-256；条目元信息、缩略图与 `previewSample` 不参与计算 |
| `entryVersion` | 每次修改库文档单调递增 `1`（含重命名与元信息更新），用于并发比较并交换 |
| `editRevision` | 实例/草稿内存编辑修订，保护异步预览与批量命令不提交过期状态 |

## 9. 最小模板文件示例

下面是一个完整可读入且与程序规范输出逐字一致的最小模板文件，详细写法规则见[模板文件格式](template.md#模板文件格式版本-10)：

```json
{
    "$schema": "../template.schema.json",
    "formatVersion": 10,
    "id": "builtin.sample",
    "name": "Sample",
    "background": "#FFFFFFFF",
    "textStyle": {
        "font": "montserrat",
        "weight": "regular",
        "slant": "normal",
        "fallbackFonts": ["source-han-sans-sc"],
        "fontSize": 16,
        "lineHeight": "natural",
        "color": "#FF111111"
    },
    "frame": {
        "bottom": {
            "kind": "infoBar",
            "id": "camera-info",
            "inset": { "x": 24, "y": 16 },
            "thickness": { "kind": "content", "min": 92 },
            "root": {
                "kind": "container",
                "id": "root",
                "layout": "horizontal",
                "gap": 24,
                "children": [
                    {
                        "kind": "text",
                        "id": "model",
                        "content": [{ "kind": "field", "field": "camera.model" }]
                    },
                    {
                        "kind": "text",
                        "id": "aperture",
                        "content": [
                            {
                                "kind": "field",
                                "field": "exposure.aperture",
                                "formatter": { "kind": "number", "format": "0.#" }
                            }
                        ],
                        "label": { "text": "F", "box": "outline" }
                    }
                ]
            }
        }
    }
}
```
