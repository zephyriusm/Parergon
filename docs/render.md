# 托管到原生的请求约束

整理日期：`2026-11-02`。本稿定义最终计划的传输与字段，不重复模板网格、资源注册或绘制算法。分别参见[模板系统](template.md)、[资产管理](assets.md)、[栅格绘制](frame.md)和[色彩管理](color.md)。

## 职责与版本

托管端通过唯一 v8 serializer、实例/草稿与容器管线读取元数据、执行绑定与 visibility、级联样式、测量文字并求解 Stack/Grid/Placement，把字体与图形解析到注册资源。原生端只解析并绘制最终物理计划，不读取模板定义、不重新选择资源或解释语义节点、逻辑单位与布局槽位。旧格式加载和旧 InfoBar 布局器已经退役。

| 请求版本 | 当前处理 |
| --- | --- |
| `10` | 当前版本，新增独立 `logo.opacity`，在着色后的私有图层上乘 alpha，缺省为 1 |
| `9` | 接受兼容请求，支持内部矩形圆角、内描边与亚像素覆盖的 `divider.decoration` |
| `8` | 接受兼容请求，支持最终内容、照片计划、画布纯色、图形着色与自动前景色；不接受 `decoration` |
| `7` | 接受兼容请求；不得包含仅属于版本 `8/9/10` 的功能 |
| `1` 至 `6` | 拒绝；不会自动迁移早期内容模型 |

版本 `7` 不得声明 `composition.photo`、`background.solidColor`、`logo.tintColor`、自动前景色及其候选色板。版本表只描述仍保留的 Native 物理请求边界，不表示托管应用支持旧模板。当前生产 v8 模板入口要求 Native contract 10；早期版本 `3` 的网格请求已停止支持。

## 传输与所有权

`RenderRequestEnvelope` 是调用期间有效的非拥有视图：

| 字段 | 规则 |
| --- | --- |
| `contract_version` | 必须与负载内 `contractVersion` 相等 |
| `encoding` | 仅允许 `JsonUtf8` |
| `payload`、`payload_size` | 指向调用方拥有的 `UTF-8 JSON`；原生解析时复制所需字符串与集合，不修改或在调用后保留原指针 |

无效版本、编码、空负载和无效结构在相应校验边界返回错误。解析与布局错误应在像素绘制和资源文件访问前报告；文字或图形打开、解码和绘制失败通过对应操作的结构化结果返回。

预览 ABI 传输裸 `composition`，不带顶层 `contractVersion`。容器装饰入口要求 Native 版本 `9` 或以上，v8 模板预览和非默认图形透明度要求版本 `10` 或以上；入口先调用 `get_native_render_contract_version()`，旧 DLL 缺少该入口或版本不足时明确失败。C ABI 结构体保持原样。

## 顶层请求与最终几何

`NativeRenderRequest` 的顶层字段为 `contractVersion`、`input`、`output` 和 `composition`。

| 对象 | 内容 |
| --- | --- |
| `input` | 源路径、格式和应用 EXIF 方向后的像素尺寸 |
| `output` | 输出路径、格式与可选 `jpegQuality` |
| `composition.layout` | 最终 `canvasSize`、`imageBounds`、四侧 `frame` 与 `overlays` |
| `composition.background` | 背景模式、`blurIntensity`、`shadowIntensity` 与可选 `solidColor` |
| `composition.photo` | 可选照片计划，当前参数为 `cornerRadiusPx` |
| `composition.infoBarPlacements` | 按实际放置位置组织的最终绘制项目 |
| `composition.foregroundPalette` | 可选的 `dark` 与 `light` 不透明候选色 |

几何由上游提供最终物理像素，不传递模板百分比。`solidColor` 必须不透明且配合纯色背景模式；有 `photo` 时，原生以保持比例的完整照片重采样放入已确定的 `imageBounds`，应用圆角，不重新计算构图或裁剪照片。省略 `photo` 保持兼容的原尺寸放置行为。

## 信息栏与项目

每个放置计划包含 `id`、可选背景色和 `items`。每个项目共有 `id`、最终 `bounds` 与 `clipBounds`，裁切范围不会由原生网格再次生成。

| `type` | 专用参数 |
| --- | --- |
| `text` | 一行 `text`、绝对 `fontPath`、`fontSizePx`、`color`、可选字体成员、样式标记与 `fontFallbacks` |
| `logo` | 注册表解析后的 `logo` 对象 |
| `divider` | 最终几何与填充 `color`；版本 `9` 可附带 `decoration { cornerRadiusPx, strokeWidthPx, strokeColor }` |
| `connector` | 直线或字形 `renderKind`；字形路线附带 `symbol` 与最终字体输入 |

模板 `icon` 在托管端转成已解析图形；动态标签另生成普通文字项目。原生没有独立的模板图标查找、嵌套组合、内容自适应或自动换行。文字缺字回退仅使用托管端明确提供的候选字体，不搜索系统字体。

`decoration` 的半径和描边宽为非负有限物理像素；`strokeWidthPx > 0` 时必须提供 `strokeColor`。填充可透明，描边完全位于外盒内，实际半径不超过半盒宽/半盒高。绘制保留原始分数盒，按 `bounds ∩ clipBounds ∩ canvas` 求面积覆盖；省略 `decoration` 保留既有 Divider 整数绘制行为。版本 `7/8` 请求携带 `decoration` 会明确拒绝。

下面是单个信息栏计划片段，不是完整顶层请求：

```json
{
  "id": "frame.bottom",
  "backgroundColor": "#FFFFFFFF",
  "items": [
    {
      "type": "logo",
      "id": "primary-logo",
      "bounds": { "x": 470, "y": 595, "width": 100, "height": 100 },
      "clipBounds": { "x": 40, "y": 540, "width": 1000, "height": 160 },
      "logo": {
        "assetId": "brand.nikon",
        "resourcePath": "C:/app/assets/logos/Nikon-color.svg",
        "format": "svg",
        "intrinsicSize": { "widthPx": 200, "heightPx": 200 },
        "preserveColor": true
      }
    },
    {
      "type": "text",
      "id": "shooting-params",
      "bounds": { "x": 800, "y": 570, "width": 200, "height": 16 },
      "clipBounds": { "x": 40, "y": 540, "width": 1000, "height": 80 },
      "text": "50mm f/2.8",
      "fontPath": "C:/app/assets/fonts/PingFangSC-Regular.ttf",
      "color": "#FF202124",
      "fontSizePx": 16
    }
  ]
}
```

示例路径必须替换为真实部署路径；`intrinsicSize` 必须与实际注册素材一致，不能作为人为宽高比补偿。

## 出图时的文字适配

应用的渲染器（预览、Gallery 与导出共用的 `ContainerNativePlanBuilder`，由依赖注入创建时 `FitsText = true`）在布局后检查文字：若某段文字的自然尺寸超过布局分给它的盒子或其所在容器的内容区（画布边缘不算，叠加信息栏伸出照片不视为溢出），该信息栏的全部文字按同一比例缩小，二分查找能放下的最大比例，下限 `MinimumTextScale` = 80%。到下限仍放不下时，先删去镜头名中的已知冗余词（如“back triple camera”“rear dual camera”），再以省略号“…”截断仍溢出的文字。只改变本次出图的绘制内容，不修改模板。直接构造的 builder 默认不适配，按给定内容排版并照常裁剪，供布局引擎测试使用。`InspectFit` 返回某一照片尺寸下适配前的最大溢出量（du）与适配结果（缩放比例、是否精简、是否截断），Studio 溢出检查用它展示各画幅的结果。

## 字体成员与样式参数

`fontFaceIndex` 可选、非负，默认 `0`。其低 `16` 位选择集合成员，随后 `15` 位选择可变字体命名实例。托管与原生使用同一解析结果；字体缓存键同时包含路径和索引。

`syntheticItalic` 与 `syntheticBold` 是互相独立的可选布尔值，缺省为 `false`，不改变旧负载的默认绘制。实际字形变换、墨迹范围与裁切见[文字绘制](frame.md#文字图形与裁切)。直线连接符不能声明字体成员索引。

文字项目的可选 `fontFallbacks` 包含有序的 `chinese` 与 `latin` 数组。每个候选提供绝对 `fontPath`、可选 `fontFaceIndex`、`syntheticItalic` 和 `syntheticBold`，格式与主字体一致。主字体优先，只有缺失字形簇才进入对应队列；候选字体打不开或仍缺字时尝试下一项。配置的队列耗尽返回包含缺字和已尝试资源的错误。测量与绘制使用同一候选、塑形和字体度量，混排文字保持共同基线。

| 测量入口 | 可表达的样式 |
| --- | --- |
| `watermark_measure_text_utf8` | 默认字体成员与实例，无合成样式 |
| `watermark_measure_text_face_utf8` | 指定字体成员与实例，无合成样式 |
| `watermark_measure_text_styled_utf8` | 指定成员与实例及合成斜体 |
| `watermark_measure_text_styled_v3_utf8` | 指定成员与实例，分别传递合成斜体与合成粗体的 `0/1` 标记 |
| `watermark_measure_text_fallback_v4_utf8` | 接受完整文字项目 JSON，包含有序回退队列，返回相同度量及 UTF-8 错误信息 |
| `watermark_measure_text_fallback_v5_utf8` | 额外返回成功回退的 UTF-8 JSON：`fallbacks` 中包含对应 `text`、实际 `fontPath` 与 `fontFaceIndex`；诊断缓冲不足时失败，不截断 JSON |

旧测量入口保留原签名；`v3`、`v4`、`v5` 是测量接口演进名称，不是渲染请求版本。省略 `fontFallbacks` 的旧请求保留缺字占位行为；当前生产文字使用模板显式 fallbackFamilyIds 解析后的队列，缺字按同一请求测量与绘制。

自定义文本输入框下方按实际回退字体汇总轻量提示，正常显示的字符不列入提示。提示使用同一原生塑形结果，输入和字体变化后异步刷新；空输入或未发生回退时隐藏。提示不修改模板字体或文本，也不弹窗。

## 图形与颜色参数

厂商 Logo 可附带 `preserveColor: true`，保持原色且跳过自动前景投票和着色。单色造型可附带 `blackVariant`、`whiteVariant`，各版本包含自己的 `resourcePath`、`format`、`intrinsicSize`；背景对比度选择黑白后直接绘制对应文件，缺少版本时沿用单色着色。所有路径由托管资源清单解析，不在原生扫描品牌或目录。

`logo.resourcePath` 为绝对路径，`format` 为 `png`、`jpeg` 或 `svg`。`assetId` 与真实 `intrinsicSize` 用于追溯已解析资源；原生不根据逻辑标识扫描注册表。托管端已保持素材比例并确定显示范围。

颜色字段使用 `#AARRGGBB`，其样本按 `sRGB` 解释。`tintColor` 用于通过图形覆盖率重着色，保留透明轮廓。自动文字与连接符声明 `autoForeground: true`，自动图形将标记放在 `logo` 对象中。

自动色候选必须不透明；未提供色板时使用 `#FF000000` 与 `#FFFFFFFF`。选择算法与彩色图形的排除规则统一见[自动前景色](color.md#自动前景色)，避免在约束、模板和绘制文档中维护多份算法描述。

## 验证

请求解析测试覆盖版本拒绝、最终字段校验、样式布尔参数、无效字体与图形输入；测量和绘制必须使用相同成员、样式和裁切。
