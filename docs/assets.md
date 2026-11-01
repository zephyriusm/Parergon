# 资产管理与注册

整理日期：`2026-10-10`。本稿说明共享资源的目录、稳定标识、注册格式、选择规则与部署。模板引用见[模板系统](template.md)，最终原生资源参数见[请求约束](render.md)。

本文记录当前已实现流程；新模型统一以[完整模型契约](model-contract.md)为准。普通 Logo、SVG 等设计资源保持用户自注册能力，不采用模板资源哈希/版本锁定；assets/icons 定位为分类模板外部素材根，基本参数标签使用内部 Text 与容器装饰；模板卡片使用开发者成品集合，用户模板沿用来源或默认项。下文旧字体样式、Icon 标签和保存版本动态卡片等实现不构成新契约的兼容要求。

## 目录与唯一注册源

| 目录 | 注册文件 | 管理对象 |
| --- | --- | --- |
| `assets/fonts/` | `fonts.json`，版本 `2` | 字体族、字重、物理文件、成员与命名实例 |
| `assets/icons/` | `icons.json`，版本 `2` | 固定模板图标与参数外框 |
| `assets/logos/` | `logos.json`，版本 `3` | 品牌、Logo 造型、颜色版本、相机厂商匹配和回退资源 |
| `assets/template-previews/` | `library-previews.json`，版本 `4` | v8 样图、拍摄元数据与受控模板卡片；旧清单仅供历史工具 |

目录名仅组织文件，不自动注册资源。模板存储 `fontId` 或 `assetId`，不存物理路径、格式或伪造的素材尺寸。托管注册表负责解析和校验，原生接收已解析绝对路径。

`branding/` 保存应用品牌素材，通过项目链接嵌入 `Assets/Branding/`，与水印素材目录分开管理。模板定义实际位于根 `templates/`，不是 `assets/` 下的预览资源。

## 字体注册

`FontRegistry` 从唯一 `fonts.json` 读取字体族定义。根字段为 `version`、`defaultFontId`、`families` 与可选的 `fallbackQueues`；版本 `1` 不再接受。解析允许 `//` 与 `/* ... */` 注释，其他读取工具也应启用注释处理。

下面是可独立解析的最小格式示例：

```jsonc
{
  "version": 2,
  "defaultFontId": "font.alibaba-puhuiti-3.regular",
  "families": {
    "alibaba-puhuiti-3": {
      "name": "Alibaba PuHuiTi 3.0",
      "variants": {
        "regular": { "weight": 400, "file": "AlibabaPuHuiTi-3-55-Regular.otf" },
        "bold": { "weight": 700, "file": "AlibabaPuHuiTi-3-85-Bold.otf" }
      }
    },
    "source-han-sans-sc": {
      "name": "Source Han Sans SC",
      "file": "SourceHanSans-VF.otf.ttc",
      "faceIndex": 2,
      "variants": {
        "regular": { "weight": 400, "namedInstanceIndex": 4 },
        "bold": { "weight": 700, "namedInstanceIndex": 6 }
      }
    }
  }
}
```

当前清单的默认字体是 `font.pingfang-sc.regular`；上例只演示格式，不改变实际清单。

生成标识为 `font.{familyKey}.{variantKey}`。键由小写字母或数字及单个连字符组成，改键会改变已有引用。字体族必须具有 `name` 与非空 `variants`；每个变体必须有正整数 `weight` 和最终有效文件路径。

| 配置项 | 继承与覆盖规则 |
| --- | --- |
| `file` | 可在字体族共享，变体可指定独立文件 |
| `faceIndex` | 集合成员，从 `0` 起，范围 `0..65535`；变体可覆盖，包括显式 `0` |
| `namedInstanceIndex` | 变体指定，从 `1` 起；`0` 表示文件默认实例，范围 `0..32767` |
| `italicFile` | 可共享原生斜体文件，变体可覆盖 |
| `italicFaceIndex` | 可指定斜体成员，优先采用显式配置，再采用有效直立成员 |
| `italicNamedInstanceIndex` | 可指定斜体实例，否则采用对应直立实例 |
| `style`、`displayName` | 可覆盖展示名称，不改变稳定标识 |

支持 `.ttf`、`.otf`、`.ttc`、`.otc` 与字体族子目录。路径须位于字体资源根内；移动文件时仅更新路径并保持标识。无效族或变体产生诊断，其他有效资源仍可用；重复键和标识保留首个声明。

## 字体成员、真实字重与样式

`weight` 记录分类，不改变文件字形，也不自动选择可变实例。成员和实例必须按实际字体核对，例如当前 `Montserrat` 常规实例为 `4`、粗体为 `7`，`Source Han Sans SC` 常规为 `4`，`Source Han Serif SC` 常规为 `3`。

思源集合使用成员 `2` 的简体中文，而非成员 `0` 的日文。托管与原生共享 `faceIndex | namedInstanceIndex << 16` 的最终 `FreeType` 索引，缓存按路径及索引区分；模板只保存逻辑标识。

| 当前字体族 | 注册字重 | 原生斜体 |
| --- | --- | --- |
| `Alibaba PuHuiTi 3.0` | `400`、`700` | 无 |
| `PingFang SC` | `400`、`600` | 无 |
| `EB Garamond` | `400`、`500`、`600`、`700`、`800` | 有 |
| `Montserrat` | `100..900`，步长 `100` | 有 |
| `Source Han Sans SC` | `250`、`300`、`350`、`400`、`500`、`700`、`900` | 无 |
| `Source Han Serif SC` | `250`、`300`、`400`、`500`、`600`、`700`、`900` | 无 |
| `Italianno` | `400` | 无 |
| `Tangerine` | `400`、`700` | 无 |
| `Oxanium` | `400`、`700` | 无 |
| `Noto Sans Math` | `400` | 无 |

有效 `italicFile` 自动展开同字重的原生斜体标识：`regular` 生成 `italic`，其他变体追加 `-italic`，例如 `font.eb-garamond.bold-italic`。已明确为斜体的变体不重复展开；直立声明后再排列斜体展开项。

无原生斜体时由文本 `italic` 标记请求合成倾斜，不创建虚拟注册标识。粗体优先选可用真实字重，没有允许的真实粗体时保留可用字体并请求合成粗体；样式算法见[文字绘制](frame.md#文字图形与裁切)，交互见[文字工具栏](UI_Dev.md#文字工具栏)。

普通文字始终优先使用请求字体，只有缺字的字形簇进入对应队列。当前 `fallbackQueues.chinese` 为思源黑体 → PingFang SC → Alibaba PuHuiTi 3.0 → 思源宋体；`fallbackQueues.latin` 为 Montserrat → 思源黑体 → PingFang SC → Alibaba PuHuiTi 3.0 → 思源宋体 → Noto Sans Math。Noto Sans Math 补充 `ℤ` 等数学符号，随附原始字体和 OFL 许可证；来源快照及哈希见[字体配置指南](../assets/fonts/fonts_conf_readme.md)。队列存字体族键，顺序由清单决定，托管按目标字重与斜体选择对应成员及实例，没有真实样式时保留合成样式标记。

注册文件缺失或原生加载失败时继续尝试后续队列；全部字体仍缺字时返回包含缺失字符、Unicode 码点与已尝试字体的错误，预览和导出共用此行为。已注册但文件缺失的主字体也交由原生逐簇回退。请求标识未注册时生成不可用的主字体标记，原生逐簇选择中文或拉丁队列，避免中文队首覆盖后续英文的回退顺序。未声明队列的旧清单保持配置默认或首个可用注册字体的兼容行为。非法队列或未注册的族键产生诊断，保留有效资源和队列项；字形连接符必须使用信息栏显式默认字体，不静默回退。原生不访问系统字体。

## 字体菜单预览

`assets/fonts/previews/` 保存 `Montserrat`、思源黑体和思源宋体的静态常规 `400` 拉丁子集，供菜单展示族名。它们不进入水印注册表；水印仍使用原始文件和命名实例。

预览采用私有族名、保留归属与 `OFL 1.1` 材料，用于避免界面加载器打开可变字体默认细体。生成输入、成员、实例、哈希与授权记录见[预览资产说明](../assets/fonts/previews/README.md)。缺失菜单预览时使用原始资源；测试验证菜单实际字符覆盖与常规字重。

## 品牌图形注册

`LogoRegistry` 只读取版本 `3` 的 `logos.json`。品牌使用 `brands` 数组，每个品牌的 `logos` 数组管理多个造型，每个造型通过 `variants` 关联颜色版本。示例：

```json
{
  "version": 3,
  "sizingRules": [
    { "id": "compact", "minAspectRatio": 0, "widthLogical": 48, "heightLogical": 48 },
    { "id": "wide", "minAspectRatio": 1.8, "widthLogical": 80, "heightLogical": 20 }
  ],
  "brands": [{
    "id": "brand.sony",
    "name": "Sony",
    "makePatterns": ["SONY"],
    "logos": [
      { "id": "brand.sony.simple", "name": "Simple", "variants": { "color": "Sony_Simple_Color.svg" } },
      { "id": "brand.sony.alpha", "name": "Alpha", "variants": { "black": "Sony_Alpha_Black.svg" } }
    ]
  }]
}
```

品牌和造型分别使用唯一逻辑 `id`；模板保存造型标识。`variants.color/black/white` 的文件路径相对注册目录，格式由扩展名识别，支持 `png`、`jpeg`、`svg`；产品厂商资源全部使用 SVG。拒绝绝对路径和越出资源根的路径。缺失或无效版本记录警告，其他有效版本仍可用。真实 `intrinsicSize` 从素材读取，SVG 物理单位按 96 DPI 转换；DOCTYPE 忽略且不解析外部资源。

自动厂商匹配先去除首尾空白并转不变大写，使用 `Ordinal` 子串匹配；最长 `makePatterns` 命中优先，同长度保留品牌声明顺序。匹配品牌内先选择可用 Color 造型，再选择单色造型；同级以 `logos` 数组顺序决定，不另设 priority。手动选择固定造型，仍优先使用该造型的 Color。当前回退品牌由 `brand.nikon` 声明，不能声明多个回退品牌。

单色造型复用整组自动前景色取样：深色背景选择 White，浅色背景选择 Black；缺少对应版本时使用已有单色着色流程。Color 保持原色，不参与黑白投票或着色。黑白版本必须保持相同宽高比和图案位置，渲染按实际文件和目标尺寸复用缓存。选择器按清单品牌/造型顺序展示，多造型品牌使用品牌及造型组合名称。

资源错误给出诊断，模板逻辑只引用 `assetId`。重着色、自动单色处理和显示宽高比由已解析资源与上游布局决定，不修改源素材。

Logo 的垂直对齐使用可见图案上下边界的中线。透明素材按 Alpha 覆盖测量；四角均接近白色的不透明素材按非白色内容测量，并容忍抗锯齿与 JPEG 误差；空白或无法可靠区分背景的素材保留整图中线。PNG/JPEG 使用原始像素，SVG 使用固定分辨率光栅化，结果按文件路径、格式、尺寸、长度及修改时间缓存，不受预览分辨率和着色影响。

模板 v7 通过 `infoBars[].logoBaseScale` 声明 Logo 的模板设计倍率，通过 `infoBars[].logoScalePercent` 保存用户调整，不再声明各 Logo 项的 `logoHeightLogical`。`logoBaseScale` 必须为正数，缺省按 `1` 处理，未声明时序列化省略；它不占用滑动条的调整范围。`logoScalePercent` 取值为 `-75..75` 的整数，缺省 `0`。经典相机使用设计倍率 `1`，印象边框使用 `1.5`，两者的滑动条默认均为 `0%`。

渲染先按原始素材宽高比选择 `logos.json` 根级 `sizingRules`。当前清单中，小于 `1.8` 使用 `compact` 的 `48×48` 逻辑容器，其余使用 `wide` 的 `80×20` 容器。素材等比完整适配容器，不拉伸；容器只是基准尺寸，不是放大上限。目标尺寸依次为 `容器等比适配尺寸 × logoBaseScale × (1 + logoScalePercent / 100) × 照片长边 / 1000 × 信息栏局部尺度`，再进行布局边界适配。`-75/0/+75` 对应模板设计尺寸的 `0.25/1/1.75` 倍。

`sizingRules` 按 `minAspectRatio` 严格递增排列，首项必须为 `0`，使用命中的最大下界（包含等号）。每项有唯一 `id` 和正数 `widthLogical`、`heightLogical`；清单未声明规则时，代码回退为阈值 `1.9`、容器 `75×75` 与 `160×40`，显式无效配置会使品牌清单加载失败并产生诊断。以后增加超宽等容器只需追加阈值规则。造型在注册时按主资源原始比例分类一次，颜色切换、模板设计倍率和用户缩放不改变所属规则。独立装饰图标不参与分类。

目标尺寸参与自然行高和横向排布，随后按图案中线定位，并保证完整图片的上下边界位于所在行或跨行与信息栏的交集内。留白不对称或可用空间不足时等比例缩小，因此正向调整是目标倍率，最终显示受空间约束。横向单个 Logo 不超过信息栏宽度；同一锚定分组超宽时，在保留文字、连接符和间距的基础上等比缩小 Logo。Logo 组还会为垂直范围重合的其他锚点固定内容预留空间，左、右与居中锚点位置保持不变。原生像素取整和裁切继续生效。标签/值布局保留完整行包络，防止白底留白覆盖相邻行；固定装饰图标保留原有居中规则。v5/v6 模板继续按原 `logoHeightLogical` 读取和渲染，不把高度数值解释为百分比。

预览、导出和水印面板中的同一分组 Logo 统一按 `Logo2 → 分隔符 → Logo1` 从左向右显示，右侧锚定分组会调整内部顺序以保持这一约定，旧的用户模板也适用。Logo 大小滑动条使用 `-75..75%`，读取所属信息栏的默认值，并通过 `savedOverrides.infoBars[].logoScalePercent` 按 `infoBarId` 保存稀疏覆盖；`0` 表示使用模板设计尺寸，只有 `null` 表示继承。双击恢复模板该信息栏的默认值，同时保留其他编辑。标准连接符跟随该栏可见 Logo 的最大目标高度，固定装饰图标保持独立。隐藏 Logo 使用资源选择器的“无”；同组不足两个可见 Logo 时，连接符不参与渲染、测量和间距计算，但保留已配置的连接符偏好。旧顶层 `logoSizePercent` 仅保留读取兼容，新编辑不再写入。

已保存的用户模板保留原 `baseTemplateSnapshot` 与 `savedOverrides`，不自动补写设计倍率或清除已有 `+50%` 等调整；缺少 `logoBaseScale` 的快照继续按 `1` 处理。重新启动更新后的程序并打开内置模板时，可双击 Logo 大小滑动条恢复其 `0%` 默认值，印象边框此时使用设计倍率 `1.5`。用户模板的复位仍以自身快照为准，不替换为最新内置定义。

## 图标注册

`IconRegistry` 从独立 `assets/icons/icons.json` 读取固定装饰，当前同样使用版本 `2` 与 `logos` 数组，复用图形加载和路径校验。资源标识必须以 `icon.` 开头，图标不参与相机厂商匹配、品牌选择器。

当前注册 `icon.camera.aperture`、`icon.camera.shutter`、`icon.camera.iso` 与 `icon.camera.parameter-frame`。前三个旧素材继续服务保存模板；新动态标签可使用空框与文字组合，具体引用规则见[动态图标](template.md#动态图标)。

### 新模型中的分类模板素材目录

新契约继续使用 `assets/icons/` 承载分类模板需要的外部图形，例如装饰符号、特殊框形和纹样，按分类与模板组织；Logo、字体、模板定义、模板卡片缩略图仍分别管理。此处的 icons 是模板素材目录，不是应用 UI 图标目录。

以下仅为目标组织示例，不表示已经新建或移动文件：

```text
assets/icons/
    icons.json
    shared/
        ornament.svg
    <category_key>/
        <template_key>/
            emblem.svg
            decoration.svg
```

保留统一注册入口；路径相对资产根登记，子目录不自动产生资源。模板保存稳定 assetId，不保存文件路径，也不从目录或 ID 前缀推断节点行为。分类键使用非本地化标识；分类、模板名称或文件位置改变时保留已分配的资源 ID。共享素材可被不同分类引用，无需复制相同文件。登记格式、唯一 ID、真实尺寸和路径边界继续校验。

F/S/ISO 标签及其基本框线属于新模型的内部 Text + 容器背景/内描边/圆角/padding 能力，不要求保存在 SVG 中；自定义特殊造型仍可作为注册素材显式选用。新 IconNode 只承载普通外部图形引用，不继续携带 label/fontSourceItemId/fontSizeScale 的标签特例，目录用途也不要求增加 Layer。

当前印象边框仍有 `icon.camera.parameter-frame` 引用，动态标签实现也仍解析外框 SVG。上述职责是升级目标；本次不删除、移动 SVG、修改清单或改写现有模板，待新内部绘制实现并验证后再处理旧引用。

## 模板预览资产

生产配置是 `assets/template-previews/library-previews.json`，使用版本 `4`，只包含 `version`、`samples` 和 `previews`。七套 v8 条目通过稳定的 `thumbnailId` 引用卡片；各预览通过 `sampleId` 引用共用 `sample.png` 及其登记元数据。原 `template-previews.json` 保留给显式历史夹具工具，不再作为默认再生成输入。

样图文件路径相对配置文件目录解析。示例：

```json
{
  "version": 4,
  "samples": {
    "sample-1": {
      "file": "sample.png",
      "width": 1536,
      "height": 1024,
      "layoutWidth": 1966,
      "layoutHeight": 1311,
      "metadata": {
        "cameraMake": "SONY",
        "cameraModel": "ILCE-7M4",
        "orientation": 1
      }
    }
  },
  "previews": [
    { "id": "v8.classic-camera", "file": "v8/classic_camera.png", "size": [768, 574], "sampleId": "sample-1" }
  ]
}
```

`previews` 每项只包含四个字段，`size` 是 `[宽, 高]`，单位为像素：

```json
{ "id": "v8.classic-camera", "file": "v8/classic_camera.png", "size": [768, 574], "sampleId": "sample-1" }
```

`samples` 按样图 ID 集中保存文件、尺寸、布局参考尺寸与拍摄元数据，不保存 `sha256`。当前样图是长边 `1536` 像素、方向已应用到像素的 sRGB PNG，登记方向为 `1`；成品预览长边为 `768` 像素。布局参考尺寸用于保持静态图与保存版本的边框和字号比例一致。PNG 往往不携带相机 EXIF，`metadata` 继续保存模板文字需要的相机、镜头、曝光及拍摄时间等信息，生成时直接使用这些值。

### 普通构建与补图

普通构建先按模板标识检查期望的缩略图及引用的样图。文件存在、PNG 签名和尺寸符合登记、引用完整时直接复用。缺少或无效的成品预览直接用对应样图及 JSON 中的元数据补绘；已有有效 PNG 保持原内容和文件时间。样图需要有效存在，构建不会再从外部原片产生一份副本。

样图、元数据、模板内容、样图分配或字体等资源发生变化时，已有缩略图仍保持固定示例效果；需要更新这些图时显式重新生成。内部构建缓存用于复用补图结果，配置无需保存缓存键或文件哈希。完成整批验证后才提交缓存，最后部署 JSON；失败批次不会被发布。

### 更新全部内置预览

从仓库根运行：

```powershell
cmake --build --preset release --target parergon_template_previews_regenerate
cmake --build --preset release
```

第一个目标使用已登记的样图重新绘制所有成品预览，并写回统一资产目录；第二个目标把更新后的资产组装到应用。样图本身不重新生成，也不需要原始 JPG 或 ExifTool。生成遵循随包默认配置，忽略开发者的 `settings.json`。

也可以手动运行生成器。省略 `--force` 时复用已有成品预览，加上该开关时重新绘制全部成品预览：

```powershell
dotnet .\build\release\Parergon.dll generate-template-previews `
    --source-map .\assets\template-previews\library-previews.json `
    --templates .\templates `
    --output .\assets\template-previews `
    --force
```

生成器保留 `samples` 登记及其拍摄元数据，更新成品预览登记。统一文件支持原路径更新；生成期间若配置被编辑，本次写入停止以保留编辑。样图不能被成品预览覆盖，不会自动删除旧批次或无关图片。

旧版原片导入入口、来源配置、`previews.json` 及其哈希校验保留读取兼容。日常维护使用上述直接样图流程，无需原片导入或 EXIF 工具。

### 运行时与部署

生产库条目按 `thumbnailId` 使用受控静态图，不随运行时照片或字段调整重绘；Studio 保存副本保留来源的缩略图标识。Gallery 主预览、照片效果缩略图和 Studio 样片仍通过 v8 管线动态渲染，与库卡片相互独立。历史生成器及动态卡片缓存仅服务旧格式测试。

浏览器等比显示完整卡片画框，按需加载和缓存位图。PNG 格式、尺寸、样图引用与受控相对路径继续校验；库清单允许 `v8/*.png` 子目录并拒绝越界路径。安装包包含库清单、成品预览与样图，模板定义只来自根 `templates/`。注册表在应用启动时加载，部署后需重启。

## 资产更新原则

新增资源先登记唯一注册表，再更新模板引用。保留稳定标识，使用真实文件及尺寸，检查失败诊断、预览、导出和打包；用户模板不嵌入资产，也不冻结未来渲染器实现。
