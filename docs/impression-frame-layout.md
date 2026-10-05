# 印象边框配置

印象边框使用与经典边框相同的 `canvas`、`frame`、`infoBars` 分工。
旧 `canvas.fixedLayout` 和 `canvasLongEdge` 格式已停止支持；旧文件会明确报错，不自动转换。

## 常用配置

所有逻辑视觉单位统一使用原图长边 L：`1 logical = L / 1000 px`。
字号先按 `fontSizePt × 96 / 72` 转成逻辑单位，再乘以 L / 1000。
画布因文字变大而扩展时，L 不变，因此不会反过来继续放大文字或图标。

| 内容 | 配置位置 | 当前预设 |
|---|---|---|
| 上下边框 | `frame.top.percent` / `frame.bottom.percent` | 原图长边的 5.8% |
| 右边框 | `frame.right.percent` | 原图长边的 7% |
| 左信息区最小宽度 | `frame.left.percent` | 原图宽度的 28%；`sizing: content` 允许按内容继续扩宽 |
| 最小画布宽高比 | `canvas.minimumAspectRatio` | 1.05；省略后不再强制横向成图 |
| 照片圆角 | `canvas.photoCornerRadiusLogical` | 12 |
| 信息区留白 | `infoBars[0].layout.paddingLogical` | 40 |
| Logo 与参数组间距 | `infoBars[0].layout.headerGapLogical` | 70 |
| 图标列与数值列间距 | `infoBars[0].itemGapLogical` | 40 |
| 参数行间距 | `infoBars[0].rowGapLogical` | 40，按内容外边界间隙计算 |
| Logo 高度 | `primary-logo.logoHeightLogical` | 82 |
| 参数外框最小高度 | 各图标的 `heightLogical` | 54 |
| 参数字号 | 各文字的 `font.fontSizePt` | 26 |

照片保持经 EXIF 方向校正后的原始宽高，不缩放进固定照片框。
左右侧的 `sizing: content` 表示 `percent` 仅作为最小宽度，允许省略或设为 0；
实际宽度取该下限与内容测量宽度的最大值。高度不足时对称增加上下空间。
最小宽高比需要额外空间时补到内容侧（两侧均为内容侧时优先左侧）。

## 信息栏与样式

`infoBars[0].layout.type: labelValue` 启用两列布局：

- `headerItemId` 指定头部 Logo 或文字；省略时没有头部。
- 其余项目按 `row` 排序；`column: left` 是标签列，`column: right` 是数值列。
- 每行每列最多一个项目，`rowSpan` 必须为 1；此布局支持 Logo、Icon、Text。
- `headerAlignment`、`labelAlignment`、`valueAlignment` 分别支持 `start`、`center`、`end`。
- 数值列的实际字形整体垂直居中，头部位于其上方；留白与间隙均计入扩容。
- 普通模板省略 `layout` 时仍使用标准 Grid，支持原有 Combination、Divider、Connector。

字体、字号、颜色仍使用标准 `items[].font`，例如：

```json
"font": {
  "fontId": "font.italianno.regular",
  "fontSizePt": 30,
  "bold": true,
  "italic": false,
  "color": "#FFFF6600"
}
```

预设通过 `capabilities.json` 开放光圈、快门、ISO 各自的字体、字号、颜色。
字号编辑范围为 6–72；加粗、斜体复用字体工具栏。手工改 JSON 与界面编辑走同一渲染链路。

`autoForeground: true` 为没有明确指定颜色的文字提供自动色：所有有效水印区域统一取样，
在纯黑 `#000000` 与纯白 `#FFFFFF` 中统一选色，模糊背景也参与取样。
一张图片的全部自动文字、单色 Logo、参数标签和外框共用一个前景色。
每个区域取 64 个样本，以低对比度样本的 10% 分位值评估各候选色，优先保护最弱区域；
不添加描边或底衬。不同照片独立决定颜色，混合明暗背景仍可能存在低对比位置。
用户修改颜色优先于模板明确颜色，模板明确颜色优先于自动色。
单色品牌 Logo 自动切换深浅色并保留轮廓，彩色品牌 Logo 保留素材颜色；
参数外框和标签继续跟随对应文字的自动状态或手动颜色。
Logo1 默认选择 Auto，根据照片品牌解析素材，无法解析时使用 Nikon；Logo2 默认选择 None。
手动选择品牌后使用所选素材。切换背景不会覆盖用户指定的文字颜色。

## 动态参数图标

`F`、`S`、`ISO` 来自图标 `label.text`，通过 `label.fontSourceItemId` 绑定对应数值项。
字母的字体、粗斜体和颜色跟随该文字，字号乘以 `label.fontSizeScale`（默认 0.8）。
字母按实际墨迹居中，相同素材的三个外框统一到容纳内容所需的最大尺寸。
调整字体或字号时自动重新测量，不用修改画布坐标。

空框线宽继续在 `native/watermark_core/src/info_bar_logo_renderer.cpp` 的
`kParameterFrameStrokeWidth` 中调整，默认 1.0，有效范围为大于 0 且小于 41。
实际像素线宽为 `kParameterFrameStrokeWidth × 外框最终高度 / 41`。
修改后重新编译并重启应用；该参数不放在模板中。

预览、缩略图、导出和视口尺寸均使用相同的内容测量结果。
新版不再使用照片宽高比推导的设计宽度、横竖图专用右边距或 Sony 专用透明边补偿。
默认尺寸按统一基准重新标定，旧版构图不保证逐像素一致。
