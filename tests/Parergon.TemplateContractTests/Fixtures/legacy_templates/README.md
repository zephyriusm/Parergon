# 旧模板测试夹具

此目录保留六套旧格式模板的原始 JSON，仅供历史序列化、布局和渲染回归。它不属于生产模板库，不随应用发布；新模板一律使用根 `templates/` 中的 v8 定义。以下保留旧格式说明供测试维护参考。

# Watermark templates

此目录保存跨 C#、C++ 与 Flutter 使用的模板定义 JSON。

模板使用 camelCase 属性名。新模板使用 `formatVersion: 7`；现有 v5/v6 模板仍可读取和
序列化。v1–v4 不会自动迁移，其 Geometry、视觉尺寸、Logo 资源与 InfoBar 语义必须
经人工评审后改写为支持的版本。

每个模板包含：

- canvas.coordinateSystem: "percent"：Geometry 使用轴向百分比。
- canvas.visualReference: 统一使用 `"longEdge"`，文字、Logo、图标和逻辑间距均以原图长边为基准；画布扩容不会再次放大内容。
- canvas.photoCornerRadiusLogical / minimumAspectRatio（v6，可选）：照片圆角和最小画布宽高比，后者用于内容扩容边框。`fixedLayout` / `canvasLongEdge` 已停止支持，旧格式会明确报错。
- frame：四个 Side 始终存在，每一侧明确为 border、infoBar 或 none。
- frame.left / right 的 `sizing: "content"`（v6）：InfoBar 的 percent 作为最小宽度，按实际内容继续扩宽，必要时增加上下空间；内容测量和预览、导出、视口保持一致。
- infoBars：只描述可复用内容和风格；结构位置由 frame.*.infoBarId 决定。每个 placement 独立计算 localScale。内部使用物理坐标 Grid：row、rowSpan、column、组内唯一 order、统一 itemGapLogical 与 rowGapLogical。建议为内置 Right Group 使用 100/200/300… 等稀疏 order；最小 order 贴近右锚点，随后向左生长；Left Group 行为不变。
- infoBars.items：支持 text、logo、divider、connector、v6 固定装饰 icon 和不可嵌套的 combination。Combination 目前仅支持纵向 Text 子项，并作为一个普通外层 Grid Item；column 是水平 anchor 而非裁剪单元，内容溢出合法。
- infoBars.layout（v6，可选）：`type: "labelValue"` 使用左右两列和可选 headerItemId，支持 Logo/Icon/Text；标准 itemGapLogical、rowGapLogical 与 layout 内的 paddingLogical、headerGapLogical 控制间距。该布局仅配合左右内容扩容侧使用；省略 layout 沿用普通 Grid。
- infoBars.autoForeground（v6，可选）：只为未指定颜色的文字按背景提供默认色，用户色与模板明确色优先。Logo 使用 tintWithForeground 单独加入，显式 tintColor 优先。
- optional / active：`optional: true` 的 Item 可用 runtime override 启用或禁用；配合 `active: false` 默认关闭，在 sizing、gap、Grid 和 Native Plan 之前即被过滤。省略两项时分别按 false / true，非 optional 项不能默认关闭。metadata 为空仍遵从 metadataDefaults.onMissing，不能替代 optional 语义。
- text.font：使用 `fontId` 和 `fontSizePt`；`fontId` 可填完整字体 ID 覆盖 InfoBar 的 `defaultFontId`，也可填 `regular`、`medium`、`bold` 等变体名，继承该默认 ID 的字体族（普通 Text 和 Combination Text leaf 均支持）。`defaultFontId` 仍填写完整 ID，例如 `font.source-han-sans-sc.regular`。`assets/fonts/fonts.json` 是唯一字体注册源。
- Logo 使用 `assetId`，v6 起可附加 `tintColor`。v7 通过 `infoBars[].logoBaseScale` 声明正数设计倍率，缺省为 `1`，未声明时序列化省略；`infoBars[].logoScalePercent`（整数 `-75..75`，默认 `0`）保存相对设计尺寸的用户调整。处理顺序为 `sizingRules 容器等比适配 → logoBaseScale → (1 + logoScalePercent / 100) → 照片长边 / 1000 × localScale → 布局边界适配`，同栏连接符随 Logo 目标高度调整。当前清单宽高比小于 `1.8` 使用 `48×48`，其余使用 `80×20`。经典相机设计倍率为 `1`，印象边框为 `1.5`，两者滑动条默认均为 `0%`。旧 v5/v6 的 Logo 保留 `logoHeightLogical`。`assets/logos/logos.json` 是 Logo 的资源注册源。Icon 使用 `assets/icons/icons.json` 中独立注册的稳定 ID。
- overlays：模板定义的覆盖式 InfoBar 位置和尺寸；第一版不提供自由 Overlay 设计器。
- metadataDefaults.onMissing：未指定时继承应用 `templateDefaults.metadataDefaults.onMissing`，标准值为 hide。
- Text 的 metadata segment 只能绑定稳定的 MetadataField v2 名称（如 `camera.model`、`lens.model`、`exposure.focalLength`、`capture.dateTimeOriginal`）；不得直接写 `ExifIFD:*`、`XMP-*` 或旧 `capture.*` v1 名称。

minimal/ 与 classic_camera/ 的 template.json 是实际约束样例，并由自动化测试直接反序列化和验证。
印象边框的视觉参数和调整方法见[印象边框说明](../../../../docs/template.md#当前预设与独有取舍)。

应用默认配置来自仓库 `config/defaults.json`，随包放在 `AppContext.BaseDirectory/config/defaults.json`；用户覆盖位于 `%LOCALAPPDATA%/Parergon/settings.json`（其他平台使用 `LocalApplicationData`）。`templateDefaults` 只为白名单中的可选属性提供默认值，模板显式值优先；必需结构仍须声明。显式 `false`、`0` 保持有效，`null` 沿用字段既有可空或继承语义。部分 `background` 对象可补缺失子字段，整体背景和边框继续通过 `BuiltInTemplateDefaults` 延迟解析。范围与优先级见[应用配置与模板默认值](../../../../docs/template.md#应用配置与模板默认值)。

`global.cameraModelSymbols` 是默认关闭的全局开关，界面在圆角控件同一行提供“型号符号化”。它作用于所有模板的 `camera.model` 水印显示，独立于模板和已保存用户模板的 `defaultsSnapshot`；切换不会标脏模板。旧 `valueFormat: "stylized"` 仅兼容读取，不再控制启用，新模板不必添加该字段。离线注册预览固定关闭此开关并忽略用户设置；运行时开启后动态重绘缩略图。

已保存的用户模板保留自身定义快照和 Logo 百分比覆盖，不自动补写设计倍率或将旧 `+50%` 改成 `0%`。缺少 `logoBaseScale` 的快照按 `1` 处理；复位沿用自身快照的默认值。重新启动更新后的程序并打开内置模板，可双击 Logo 大小滑动条恢复其 `0%` 默认值。

Logo 默认来源复用 `optional` / `active`，不使用模板项 `source` 字段：激活的 Logo1 为 Auto，无需 `assetId`；激活的 Logo2 使用其必填的 `assetId`。若要默认两个都不显示但保留调整控件，给两个 Logo 项分别声明 `"optional":true,"active":false`，保留对应的 editable 来源能力并允许 None；Logo1 需要自动识别选项时继续允许 Auto。关闭项即使保留 `assetId` 也默认 None，用户可在界面选择 Auto 或注册资源重新启用。来源复位回到模板激活状态推导的默认值，用户手选结果以覆盖保存。完整规则见[模板来源说明](../../../../docs/template.md#字体图形与颜色引用)。

卡片边框使用 `card_frame/`：三边默认 `2% × 图片长边`，底部单行信息栏默认
`10% × 图片长边`，Logo 和厂商简名整体居中，文字使用普惠体 2 Bold。
它通过 v6 的 `canvas.infoBarSizeReference: "longEdge"` 声明信息栏厚度基准，
并通过 `camera.make` 的 `valueFormat: "friendlyName"` 声明简名显示。
详细参数、内容编辑和可选第二 Logo/连接符见[卡片边框说明](../../../../docs/template.md#当前预设与独有取舍)。

模糊边框使用 `bury_frame/`，作为与经典相机同级的独立父模板。
底部信息栏第一行居中显示厂商简名，并保留默认关闭的 Logo 槽位，第二行居中显示拍摄参数；
默认使用强度 `50%` 的模糊背景，其余尺寸和编辑范围沿用经典相机。
参数及宽幅横图的尺寸取舍见[模糊边框说明](../../../../docs/template.md#当前预设与独有取舍)。

层叠边框使用 `overlay_frame/`，作为与经典相机同级的独立父模板。
四边为 `none`，侧边宽度为零；信息栏以透明底白字覆盖照片。
提供九宫格位置选择，并随所在列左对齐、居中或右对齐；Select 中选中的参数按顺序
逐项分行，默认右下，距照片边缘为长边的 `3%`，信息栏随可见文字自动测量。
布局、裁切和字段编辑说明见[层叠边框说明](../../../../docs/template.md#当前预设与独有取舍)。

## Classic Camera 视觉验收待办

当前 `brand.nikon` Registry 解析的是 `nikon.png` 的真实 `2500×2500` intrinsicSize。
正式 Classic Camera 视觉验收前，应替换或裁切为已确认的正式 Nikon Logo 资源，再由
Registry 读取其真实尺寸；不得用模板字段或 display aspect-ratio 对现有资源做假比例补偿。
