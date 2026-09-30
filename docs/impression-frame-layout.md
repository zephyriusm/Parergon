# 印象边框视觉参数

预设定义在 `templates/impression_frame/template.json`，背景可选项在同目录的
`capabilities.json`。这里的坐标和尺寸会同时用于预览、导出及左侧模板缩略图。

“模糊”背景现在使用自然高斯模糊，入口及 0–100 强度滑块不变；0 表示不模糊。
默认 60 对应标准差 σ 约为最终画布短边的 3.46%，按接近旧均值模糊的尺度映射，
不额外改变饱和度、亮度或增加柔雾蒙版。纯色背景和前景照片的处理保持原样。

## 原尺寸扩展模式（当前预设）

`canvas.fixedLayout.sourceSize` 启用后，照片以 EXIF 方向校正后的原始尺寸绘制，
不再缩放进固定照片框。以下 W、H 是校正后的照片宽、高，D 是冻结的设计宽度：

```text
q = min(W, H) / max(W, H)
p = borderPercent / 100
D = H / (q - 2p)
```

比例仅用于估算区域大小。D 最大为 `maxDesignWidthToPhotoHeight × H`；当分母
不为正时也使用该上限。初始上下边框为 `p × D`，右边框按横竖图分别计算，
左侧区域取剩余宽度，再与最小信息宽度、内容测量宽度取最大值。若 Logo 和参数
需要更多高度，则对称增加上下留白。最终宽高比至少为 `minimumLandscapeRatio`。
信息完整、清晰优先于原图比例和初始边框厚度；画布补宽、撑高不会再次放大内容。

| 想调整的内容 | JSON 位置（`canvas.fixedLayout.sourceSize` 下） | 当前值与基准 |
|---|---|---|
| 基础上下边框 | `borderPercent` | `5`，占 D 的百分比 |
| 横图右边框 | `landscapeRightBorderPercent` | `6`，占 D 的百分比；正方图使用此项 |
| 竖图右边框 | `portraitRightBorderPercent` | `11`，占 D 的百分比 |
| 信息内容四周留白 | `infoPaddingPercent` | `6`，占 H 的百分比 |
| 左侧信息区最低宽度 | `minimumInfoWidthPercent` | `40`，占 H 的百分比；实际内容可继续撑宽 |
| 三行参数的最小间距 | `rowPitchPercent` | `8`，占 D 的百分比；大字号或多行内容会自动增加 |
| 图标与数值列的最小间隙 | `itemGapPercent` | `6`，占 H 的百分比 |
| 极端比例设计宽度上限 | `maxDesignWidthToPhotoHeight` | `3`，D 不超过 3H |
| 成图横向下限 | `minimumLandscapeRatio` | `1.05`，此项是最终宽/高，区别于 q 的短/长 |

Logo、图标和字号继续在 `infoBars[0].items` 内调整：

| 参数 | 当前值与作用 |
|---|---|
| Logo `logoHeightLogical` | `70`，即 D 的 7%；保持素材宽高比 |
| 图标 `heightLogical` | `80`，即 H 的 8%；保持现有 SVG 的 57:41 宽高比 |
| 文字 `font.fontSizePt` | `22`，字体、颜色和字号仍遵循现有逻辑视觉单位；文字用实际字体测量 |
| `infoLayout.logoGapMultiplier` | `2`，沿用当前模板配置；以参数图标之间的可见间隙控制 Logo 间隔 |
| `infoLayout.logoBottomInsetPercent` | `15.25`，Sony Alpha 底部透明留白补偿 |
| `infoLayout.logoCenterXPercent` | `50`，Logo 中心位于左侧 InfoBar 宽度的 50%；仅调整 Logo 水平位置 |

数值列使用最宽文本测量值，三行数值围绕共同水平中心排列，图标单独对齐。
三行数值的可见文字组独立垂直居中，Logo 在上方，不参与该居中基准。
长文字、较大字号或多行参数会扩展所需区域，不添加空格、不压缩图标或文字。
原尺寸模式的图标和数值组成一组水平居中；Logo 单独按 InfoBar 定位，默认居中。
其左边界计算为：`InfoBar 左边界 + InfoBar 宽度 × logoCenterXPercent / 100 − Logo 宽度 / 2`。
调整位置在 `canvas.fixedLayout.infoLayout.logoCenterXPercent`：`45` 向左移，
`55` 向右移，`50` 回到中心，支持小数，必须大于 0 且小于 100。
这里居中的是素材矩形；若素材左右透明留白不对称，可以用此参数微调视觉中心。
在现有空间内调整只移动 Logo，不改变图标列、数值列或垂直间距；若靠近边缘导致
空间不足，会扩展 InfoBar 容纳完整 Logo。旧子模板省略此字段时仍与图标左对齐。
每个参数行最多配置一个图标、一个文字项，允许隐藏。文字项内的换行会拆成
多条居中的原生文字行；预览缩小到接近正方形时仍按原图方向和比例计算布局。

`designWidth/designHeight`、`photoBounds`、`infoBounds` 以及
`iconColumnXPercent/valueColumnCenterXPercent` 仅供旧固定模式使用，
原尺寸模式由实际内容测量确定区域。旧子模板快照没有 `sourceSize` 时仍保持旧布局；
从当前预设保存的新子模板会保存上述参数。

## 旧固定照片框模式

下面参数只对没有 `sourceSize` 的旧模板快照生效。

| 想调整的内容 | JSON 位置 | 当前值与作用 |
|---|---|---|
| 画布比例 | `canvas.fixedLayout.designWidth/designHeight` | `1200/800`，固定 3:2 |
| 照片区域 | `canvas.fixedLayout.photoBounds` | `x=46,y=6,width=42,height=88`，照片完整 contain，不裁剪 |
| 左侧排版区域 | `canvas.fixedLayout.infoBounds` | `x=8,y=12,width=30,height=76`，均为画布百分比，也限定内容裁剪范围 |
| 参数组居中起点 | `canvas.fixedLayout.infoLayout.parameterStartRow` | `1`；第 0 行是 Logo，第 1～3 行是光圈、快门、ISO |
| Logo 到首行的间距倍数 | `canvas.fixedLayout.infoLayout.logoGapMultiplier` | 以快照保存值为准；以相邻两行小图标的可见垂直间距为基准 |
| Logo 底部透明边补偿 | `canvas.fixedLayout.infoLayout.logoBottomInsetPercent` | `15.25`；Sony Alpha PNG 底部约 15.25% 是透明像素，不计入可见间距 |
| 小图标左边界 | `canvas.fixedLayout.infoLayout.iconColumnXPercent` | `20`；相对 `infoBounds` 左侧的百分比；未设置独立 Logo 位置时也用于 Logo |
| Logo 独立水平中心 | `canvas.fixedLayout.infoLayout.logoCenterXPercent` | 可选；`50` 为 `infoBounds` 水平中心，省略时沿用图标左边界；固定区域不会自动扩展 |
| 三个参数值的共同水平中心 | `canvas.fixedLayout.infoLayout.valueColumnCenterXPercent` | `60`；相对 `infoBounds` 左侧的百分比 |
| 参数行距 | `infoBars[0].rowGapLogical` | `20`；逻辑视觉单位，调整后 Logo 间距继续按配置的倍数计算 |
| Logo 与小图标大小 | `infoBars[0].items` 的 `logoHeightLogical` / `heightLogical` | `120` / `34` |
| 参数值字号 | `infoBars[0].items` 的 `font.fontSizePt` | 三行均为 `22` pt |
| 默认背景 | `background.mode` | `blurry`；白色、模糊、黑色的可选范围在 `capabilities.json` 的 `background.mode.allowedValues` |

`infoBounds` 的垂直中心是 `y + height / 2 = 50%` 画布高度，**只有三行拍摄参数**围绕此线居中。
Logo 位于参数组上方，不参与参数组的居中计算。现在三个小图标的左边界为
`8% + 30% × 20% = 14%` 画布宽度，三个数值的水平中心为
`8% + 30% × 60% = 26%` 画布宽度。数值使用测量后的实际文字宽度居中；
`2.8`、`1/125`、`400` 与各自图标之间自然形成不同空隙，无需在文本中添加空格。

需要整体上下移动参数组时，调整 `infoBounds.y` 和 `infoBounds.height`，以二者的
`y + height / 2` 控制中心线；同时确认区域上下边界仍能容纳 Logo 和最后一行。
需要整体左右移动时，优先调整 `infoBounds.x`；需要单独改变两列距离时，调整
`iconColumnXPercent` 或 `valueColumnCenterXPercent`。调整行距后，Logo 间距按当前
可见行距重新计算。`itemGapLogical` 不控制这个固定布局的两列位置。

更换 Logo 素材后，如果它的底部透明留白不同，调整 `logoBottomInsetPercent`：
透明边越宽，数值越大；没有透明边的素材设为 `0`。这个设置只改变 Logo 的
垂直位置，不改变参数组的中心线。

白色背景下 Logo、三个 SVG 小图标和参数值自动使用深色；模糊与黑色背景使用
预设中的白色前景。纯色背景填满整个固定画布，不只填左侧信息区域。
