# 托管到原生的请求约束

整理日期：`2026-12-21`。本文定义 V1.0.0 托管端到原生核心（`watermark_renderer` / `watermark_text_measurement`）的物理绘制请求契约，绘制算法与色彩细节见[栅格绘制](frame.md)与[色彩管理](color.md)。

## 职责与契约版本

托管端负责模板解析、元数据读取、绑定求值、样式级联、文字测量与容器布局求解（Stack/Grid/Placement），并将字体与图形解析为绝对路径；原生端仅解析并绘制最终物理像素计划，不读取模板定义或扫描系统资源。

- **渲染请求版本**：当前正式协议为 **`contractVersion = 13`**（在 `12` 基础上将照片阴影迁入 `composition.photo.shadow { blurRadiusPx, opacity }` 物理参数，并移除旧的 `background.shadowIntensity` 与 `viewport.shadowRadiusScale`；采用破坏性单版本升级，原生与托管严格绑定 `version == 13`，拒绝 `12` 及更早版本）。
- **预览 ABI 校验**：预览、导出与轻量裸图预览入口在调用前均通过 `get_native_render_contract_version()` 严格校验动态库版本 `== 13`。

## 传输与所有权

`RenderRequestEnvelope` 为调用期间有效的非拥有视图：

| 字段 | 规则 |
| --- | --- |
| `contract_version` | 必须与负载 JSON 内 `contractVersion` 一致 |
| `encoding` | 仅允许 `JsonUtf8` |
| `payload`、`payload_size` | 指向调用方拥有的 `UTF-8 JSON`；原生解析时复制所需数据，不在调用后保留指针 |

版本号、编码、空负载或结构校验错误均在像素绘制与资源文件打开前返回结构化错误。

## 顶层结构与项目类型

`NativeRenderRequest` 顶层包含 `contractVersion`、`input`（源路径、格式与已应用 EXIF 方向的尺寸）、`output`（输出路径、格式与可选 `jpegQuality`）及 `composition`：

- `composition.layout`：最终 `canvasSize`、`imageBounds`、四侧 `frame` 与 `overlays`。
- `composition.background`：背景模式、`blurIntensity` 与可选不透明 `solidColor`。
- `composition.photo`：可选照片计划（含 `cornerRadiusPx`、可选 `sourceCrop { x, y, width, height }` 归一化裁剪矩形与可选 `shadow { blurRadiusPx, opacity }` 四向均匀解析式高斯外阴影）；存在时原生先在画布背景上绘制外阴影，再按 `sourceCrop` 裁剪/重采样放入 `imageBounds` 并应用圆角。
- `composition.infoBarPlacements`：按放置组织的最终绘制项（每个放置含 `id`、可选背景色与 `items`；每个项目均自带最终 `bounds` 与 `clipBounds`）。

| `type` | 专用参数 |
| --- | --- |
| `text` | 单行 `text`、绝对 `fontPath`、`fontSizePx`、`color`、可选 `fontFaceIndex`、`syntheticItalic`/`syntheticBold` 与有序 `fontFallbacks` |
| `logo` | 已解析 `logo` 对象（`assetId`、`resourcePath`、`format`、`intrinsicSize`、`preserveColor`、可选 `tintColor` / `opacity` / 黑白变体路径） |
| `divider` | 最终几何与填充 `color`；可附带 `decoration { cornerRadiusPx, strokeWidthPx, strokeColor }` 实现亚像素面积覆盖与内描边 |
| `connector` | 直线或字形 `renderKind`；字形模式附带 `symbol` 与字体参数 |

## 出图文字适配

应用渲染管线创建的 `ContainerNativePlanBuilder`（`FitsText = true`）在布局后检查文字溢出：当自然尺寸超过布局槽位或其容器内容区时，按信息栏全部文字同比例二分缩小（下限 `MinimumTextScale = 80%`）；到达下限仍溢出时，先精简镜头名中的已知冗余词，再以省略号 `…` 截断。适配只作用于当次绘制输出，不修改模板定义；`InspectFit` 供 Studio 溢出检查工具返回各画幅最大溢出量与适配结果。

## 字体成员、回退与图形参数

- **字体成员与样式**：`fontFaceIndex`（非负，默认 `0`）低 `16` 位为集合成员、高 `15` 位为可变字体命名实例，托管与原生共享缓存键。`syntheticItalic` / `syntheticBold` 缺省 `false`。
- **回退队列与测量**：可选 `fontFallbacks` 提供有序 `chinese` / `latin` 候选字体（含各自路径、成员与合成标记），主字体缺字簇时依次尝试，耗尽报错。文本测量正式入口为 `watermark_measure_text_fallback_v5_utf8`（同步返回成功回退的字体路径与成员 JSON），测量与绘制严格使用相同字体度量与裁切边界。
- **图形与颜色**：颜色均使用 `sRGB` 解释的 `#AARRGGBB`。自动前景色完全在托管侧由 APCA-W3 引擎单点求解后作为确定 `color` / `tintColor` 传入原生；`preserveColor: true` 的厂商彩色 Logo 保留原色不着色，详见[色彩管理](color.md#自动前景色)。
