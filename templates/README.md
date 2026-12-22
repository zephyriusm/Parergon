# 内置模板集合

此目录保存生产使用的内置模板。每个直接子目录保存各自自包含的模板定义与静态预览封面：

- `template.json`：`formatVersion: 10` 的紧凑模板文件（含 `builtin.` 命名空间头部与设计体，可选 `previewSample`）。
- `preview.png`：长边 `768` px 的自包含静态预览图；若构建时缺失或无效会自动校验模板并生成。
- 语法校验与速查参考：Schema 定义见同目录 [`template.schema.json`](template.schema.json)（自动导出字段默认值、取值范围与中文说明），带完整中文注释的全字段与全变体速查样例见 [`docs/template-reference.jsonc`](../docs/template-reference.jsonc)。

`BundledTemplateLibraryRepository` 严格读取每套 `template.json` 并计算 snapshot 内容 hash，再包装成 `schemaVersion: 2` 的只读库文档，与用户模板库合并为同一集合。内置修改通过 Studio 另存为用户条目；内置身份不可被用户文件冒名或覆盖。

## 内置设计与结构分类

| 目录 | 稳定 templateId | 设计 | 分类路径 | 结构要点 |
| --- | --- | --- | --- | --- |
| `minimal` | `builtin.minimal` | Minimal | Frame | 纯边框，没有信息栏放置 |
| `classic_camera` | `builtin.classic-camera` | Classic Camera | Frame / Horizontal | 底部相机、镜头、Logo 与曝光信息 |
| `card_frame` | `builtin.card-frame` | Card Frame | Frame / Horizontal | 底部居中的品牌卡片 |
| `blur_frame` | `builtin.blur-frame` | Blur Frame | Frame / Horizontal | 模糊照片背景与底部信息栏 |
| `impression_frame` | `builtin.impression-frame` | Impression Frame | Frame / Vertical | 左侧信息栏、最小宽高比与跨角构图 |
| `overlay_frame` | `builtin.overlay-frame` | Overlay Frame | Overlay | 照片上的参数覆盖层 |
| `travel_journal` | `builtin.travel-journal` | Travel Journal | Composite | 结构信息栏与 Overlay 共同组成设计 |

目录、显示名称和分类变化都不应无故重分配身份。

名称属于条目元信息，不进入 snapshot 内容 hash，`category` 随结构自动派生；已捕获的照片实例与用户另存条目保留各自记录的名称。

内置模板的库卡片由 `LibraryThumbnailService` 直接读取同目录 `preview.png`（冷启动零渲染开销）；共享样片及其统一拍摄数据由 `assets/samples/samples.json` 登记，模板头部可通过可选 `previewSample` 指定预览所使用的样片 ID（省略时使用 `defaultSample`）。

分类依据 `frame` 的信息栏占侧与 Overlay Placement，统一由结构派生。上/下结构栏归 Horizontal，左/右结构栏归 Vertical；这两类均属于 Frame。没有结构信息栏或 Overlay 的设计直接归 Frame，只有覆盖放置归 Overlay，横竖结构栏混合或结构栏与 Overlay 共存归 Composite。同轴多个放置仍属于相应方向，普通边框、照片方向、节点数量和 Stack 方向不改变分类。未放置的 InfoBar 不参与分类。

## 设计规范与唯一生产目录

七套内置模板均基于当前格式 `10` 模型编写（`formatVersion: 10`、`schemaVersion: 2`），直接采用边信息栏、可嵌套 Stack/Grid、显式设计盒、类型化文字片段与共享样式：

- 字号以照片长边 1000 du 为基准；Gallery 中的 pt 读数按目标输出尺寸与内部 300 PPI 换算，不写回模板定义。
- 图形使用显式设计盒和 `contain` 适配，不依赖文字自然高度隐式联动或防碰撞缩放。
- Impression 启用独立通用构图策略：`canvas.minimumAspectRatio=1.05`、`canvas.widthExpansionSide=left` 与左栏 `span=canvas`；参数与标签按整数 du 维护（参数字号 35、标签字号 28、参数框最小宽度 75、描边 4、圆角 13，标签上下 padding 11、左右 padding 14），宽高比保留小数。
- Overlay 独立声明锚点、参考盒、`offset`、尺寸与 `clip`；使用已登记的真实字体 face（当前 Oxanium 使用正体）。
- 缺失元数据由片段缺失策略与 `visibility` 处理；照片绑定值、自动识别的具体品牌及运行时资源路径不进入 snapshot。

根 `templates/` 是唯一生产模板目录，每套均包含自包含的 `template.json` 与 `preview.png`；生产加载、构建、发布、打包与离线工具统一读取此目录。
