# v8 内置模板集合

此目录保存生产使用的内置模板。每个直接子目录包含三个 UTF-8 JSON 文件：

- `entry.json`：稳定 `builtin.` 身份、名称、说明、标签、分类、受控缩略图标识、内容修订和创建时间。
- `template.json`：`formatVersion: 8` 的独立设计声明。
- `capabilities.json`：`formatVersion: 2` 的 Gallery 编辑政策。

`BundledTemplateLibraryRepository` 严格读取三份声明，联合校验 definition 和 capabilities 并计算 snapshot 内容 hash，再包装成 schema 2 的只读库文档。生产 Gallery 与 Studio 将其和新版用户库作为同一模板集合读取。内置修改通过 Studio 另存为用户条目；内置身份不可被用户文件冒名或覆盖。

## 内置设计与结构分类

| 目录 | 稳定 templateId | 设计 | 分类路径 | 结构要点 |
| --- | --- | --- | --- | --- |
| `minimal` | `builtin.minimal-v8` | Minimal v8 | Frame | 纯边框，没有信息栏放置 |
| `classic_camera` | `builtin.classic-camera-v8` | Classic Camera v8 | Frame / Horizontal | 底部相机、镜头、Logo 与曝光信息 |
| `card_frame` | `builtin.card-frame-v8` | Card Frame v8 | Frame / Horizontal | 底部居中的品牌卡片 |
| `bury_frame` | `builtin.bury-frame-v8` | Blur Frame v8 | Frame / Horizontal | 模糊照片背景与底部信息栏 |
| `impression_frame` | `builtin.impression-frame-v8` | Impression Frame v8 | Frame / Vertical | 左侧信息栏、最小宽高比与跨角构图 |
| `overlay_frame` | `builtin.overlay-frame-v8` | Overlay Frame v8 | Overlay | 照片上的参数覆盖层 |
| `travel_journal` | `builtin.travel-journal-v8` | Travel Journal v8 | Composite | 结构信息栏与 Overlay 共同组成设计 |

`classic_camera` 沿用首套正式 v8 模板的稳定身份。目录、显示名称和分类变化都不应无故重分配身份。

七套条目的 `thumbnailId` 使用 `v8.*` 标识，对应 `assets/template-previews/library-previews.json` 的 v4 受控卡片清单与 `assets/template-previews/v8/*.png` 成品。清单复用根目录 `sample.png`，记录每张 PNG 的实际尺寸；默认 `TemplatePreviewRegistry` 附加加载该清单，内置与用户模板共用受控引用。旧 `template-previews.json` 继续服务历史离线工具，不混入新版卡片登记。

分类依据 `frame` 的信息栏占侧与 Overlay Placement，统一由结构派生。上/下结构栏归 Horizontal，左/右结构栏归 Vertical；这两类均属于 Frame。没有结构信息栏或 Overlay 的设计直接归 Frame，只有覆盖放置归 Overlay，横竖结构栏混合或结构栏与 Overlay 共存归 Composite。同轴多个放置仍属于相应方向，普通边框、照片方向、节点数量和 Stack 方向不改变分类。未放置的 InfoBar 不参与分类。

## 从旧设计重建

六套旧模板的视觉意图已按 v8 模型独立重建，Travel Journal 补充混合结构示例。新格式使用 Placement、可嵌套 Stack/Grid、显式设计盒、类型化文字片段、共享样式和能力政策，不把旧格式的已求值坐标或 runtime overrides 写入定义。此目录不是运行时自动迁移器，也不读取旧用户模板目录。

迁移时遵循以下语义：

- 旧 `fontSizePt` 是以照片长边 1000 为基准的相对字号，保留视觉尺度时按 `旧值 × 96 / 72` 转为 du。新版真实 pt 依赖输出 PPI，不能直接替换旧数值单位。
- 图形使用显式设计盒和 contain。旧 Logo 与文字自然高度联动、素材重心修正和防碰撞缩放没有隐式继承；需要的大小和间距由新定义表达。
- Impression 保留 `minimumAspectRatio=1.05`、左侧扩宽以及左 Placement 的 `span=canvas`。比例和跨角是两项独立通用策略，不按模板 ID 特判。字号与尺寸按四舍五入后的整数 du 维护：参数字号 35、标签字号 28、参数框最小宽度 75、描边 4、圆角 13，标签上下 padding 11、左右 padding 14；宽高比保留小数。
- Overlay 的锚点、参考盒、offset、尺寸和 clip 分开声明；使用已登记的真实字体 face，不静默合成缺失斜体。当前 Oxanium 使用正体。
- 缺失元数据由片段策略和 visibility 处理，照片绑定值、自动识别的具体品牌及运行时资源路径不进入 snapshot。
- 新自然行盒、显式图形盒和旧布局存在视觉差异；验收应检查意图、完整结构、真实照片应用和预览导出一致性，不要求与旧引擎逐像素相同。

## 唯一生产目录

根 `templates/` 是唯一生产模板目录，每套必须包含 `entry.json`、v8 `template.json` 和 v2 `capabilities.json`。生产加载、构建、发布、打包与离线工具统一使用此目录，不再保留 `templates-v8/`。

目录归并不改变原 `builtin.*` templateId、contentRevision、thumbnailId 或设计内容；已有用户条目和照片实例仍使用各自捕获的身份与快照。

六套旧格式定义保存在 [`tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/`](../tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/) 中，仅供历史格式和旧渲染回归测试，不随应用发布。旧清单 `template-previews.json` 保留为历史离线工具的登记资产；生产卡片及默认离线再生成使用 `library-previews.json`，支持受控 `v8/*.png` 路径。
