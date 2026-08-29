# Watermark templates

此目录保存跨 C#、C++ 与 Flutter 使用的模板定义 JSON。

模板使用 camelCase 属性名与 formatVersion: 5。任何旧版本模板均不会自动迁移；
其 Geometry、视觉尺寸、Logo 资源与 InfoBar 语义必须经人工评审后改写为 v5。

每个模板包含：

- canvas.coordinateSystem: "percent"：Geometry 使用轴向百分比。
- canvas.visualReference: "longEdge"：Border 与 logical visual size 使用 `max(width, height) / 1000` 的 visual scale；InfoBar 厚度仍按自身轴向解析。
- frame：四个 Side 始终存在，每一侧明确为 border、infoBar 或 none。
- infoBars：只描述可复用内容和风格；结构位置由 frame.*.infoBarId 决定。每个 placement 独立计算 localScale。内部使用物理坐标 Grid：row、rowSpan、column、组内唯一 order、统一 itemGapLogical 与 rowGapLogical。建议为内置 Right Group 使用 100/200/300… 等稀疏 order；最小 order 贴近右锚点，随后向左生长；Left Group 行为不变。
- infoBars.items：支持 text、logo、divider、connector 和不可嵌套的 combination。Combination 目前仅支持纵向 Text 子项，并作为一个普通外层 Grid Item；column 是水平 anchor 而非裁剪单元，内容溢出合法。
- optional / active：optional Item 可用 runtime override 启用或禁用；`active: false` 在 sizing、gap、Grid 和 Native Plan 之前即被过滤。metadata 为空仍遵从 metadataDefaults.onMissing，不能替代 optional 语义。
- text.font：使用 `fontId` 和 `fontSizePt`；`assets/fonts/fonts.json` 是唯一字体注册源。Logo 使用 `assetId` 与 `logoHeightLogical`；`assets/logos/logos.json` 是路径、格式和真实 intrinsicSize 的唯一注册源，模板不保存这些物理资源信息。
- overlays：模板定义的覆盖式 InfoBar 位置和尺寸；第一版不提供自由 Overlay 设计器。
- metadataDefaults.onMissing：未指定时为 hide。
- Text 的 metadata segment 只能绑定稳定的 MetadataField v2 名称（如 `camera.model`、`lens.model`、`exposure.focalLength`、`capture.dateTimeOriginal`）；不得直接写 `ExifIFD:*`、`XMP-*` 或旧 `capture.*` v1 名称。

minimal/ 与 classic_camera/ 的 template.json 是实际契约样例，并由自动化测试直接反序列化和验证。

## Classic Camera 视觉验收待办

当前 `brand.nikon` Registry 解析的是 `nikon.png` 的真实 `2500×2500` intrinsicSize。
正式 Classic Camera 视觉验收前，应替换或裁切为已确认的正式 Nikon Logo 资源，再由
Registry 读取其真实尺寸；不得用模板字段或 display aspect-ratio 对现有资源做假比例补偿。
