# Watermark templates

此目录保存跨 C#、C++ 与 Flutter 使用的模板定义 JSON。

模板使用 camelCase 属性名。新模板使用 `formatVersion: 6`；现有 v5 模板仍可读取和
序列化。v1–v4 不会自动迁移，其 Geometry、视觉尺寸、Logo 资源与 InfoBar 语义必须
经人工评审后改写为 v5 或 v6。

每个模板包含：

- canvas.coordinateSystem: "percent"：Geometry 使用轴向百分比。
- canvas.visualReference: 普通 v5 布局使用 `"longEdge"`；v6 固定画布使用 `"canvasLongEdge"`。原尺寸扩展模式的视觉尺度使用补宽前的设计宽度，图标使用照片高度，避免画布越大内容也越大的循环。
- canvas.fixedLayout（v6，可选）：默认声明固定设计宽高、照片区域、信息区域和 infoBarId，照片按 contain 完整缩放。可选 `sourceSize` 启用印象边框的原尺寸扩展：照片 1:1，信息区按内容测量扩宽，必要时对称增加上下留白，成图保持横向。旧子模板快照仍沿用原模式。
- frame：四个 Side 始终存在，每一侧明确为 border、infoBar 或 none。
- infoBars：只描述可复用内容和风格；结构位置由 frame.*.infoBarId 决定。每个 placement 独立计算 localScale。内部使用物理坐标 Grid：row、rowSpan、column、组内唯一 order、统一 itemGapLogical 与 rowGapLogical。建议为内置 Right Group 使用 100/200/300… 等稀疏 order；最小 order 贴近右锚点，随后向左生长；Left Group 行为不变。
- infoBars.items：支持 text、logo、divider、connector、v6 固定装饰 icon 和不可嵌套的 combination。Combination 目前仅支持纵向 Text 子项，并作为一个普通外层 Grid Item；column 是水平 anchor 而非裁剪单元，内容溢出合法。
- optional / active：optional Item 可用 runtime override 启用或禁用；`active: false` 在 sizing、gap、Grid 和 Native Plan 之前即被过滤。metadata 为空仍遵从 metadataDefaults.onMissing，不能替代 optional 语义。
- text.font：使用 `fontId` 和 `fontSizePt`；`assets/fonts/fonts.json` 是唯一字体注册源。Logo 使用 `assetId`、`logoHeightLogical`，v6 可附加 `tintColor`；`assets/logos/logos.json` 是 Logo 的资源注册源。Icon 使用 `assets/icons/icons.json` 中独立注册的稳定 ID。
- overlays：模板定义的覆盖式 InfoBar 位置和尺寸；第一版不提供自由 Overlay 设计器。
- metadataDefaults.onMissing：未指定时为 hide。
- Text 的 metadata segment 只能绑定稳定的 MetadataField v2 名称（如 `camera.model`、`lens.model`、`exposure.focalLength`、`capture.dateTimeOriginal`）；不得直接写 `ExifIFD:*`、`XMP-*` 或旧 `capture.*` v1 名称。

minimal/ 与 classic_camera/ 的 template.json 是实际契约样例，并由自动化测试直接反序列化和验证。
印象边框的视觉参数和调整方法见 `docs/impression-frame-layout.md`。

## Classic Camera 视觉验收待办

当前 `brand.nikon` Registry 解析的是 `nikon.png` 的真实 `2500×2500` intrinsicSize。
正式 Classic Camera 视觉验收前，应替换或裁切为已确认的正式 Nikon Logo 资源，再由
Registry 读取其真实尺寸；不得用模板字段或 display aspect-ratio 对现有资源做假比例补偿。
