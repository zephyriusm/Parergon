# 资产管理与注册

整理日期：`2026-11-03`。本稿说明共享资源的目录、稳定标识、注册格式、选择规则与部署。模板引用见[模板系统](template.md)，最终原生资源参数见[请求约束](render.md)。

本文记录当前生产资源边界，模板语义以[模型契约](model-contract.md)为准。普通字体、Logo、SVG 等资源继续通过显式注册表解析，不采用模板资源版本锁或自动打包；受控库卡片使用唯一正式 v4 清单。旧模板执行器、动态卡片 LRU 和 flat 预览资产已退役，不要求为历史材料保留运行链。

## 目录与唯一注册源

| 目录 | 注册文件 | 管理对象 |
| --- | --- | --- |
| `assets/fonts/` | `fonts.json`，版本 `2` | 字体族、字重、物理文件、成员与命名实例 |
| `assets/icons/` | `icons.json`，版本 `2` | 固定模板图标与参数外框 |
| `assets/logos/` | `logos.json`，版本 `3` | 品牌、Logo 造型、颜色版本、相机厂商匹配和回退资源 |
| `assets/template-previews/` | `library-previews.json`，版本 `4` | v8 样图、拍摄元数据与受控模板卡片；唯一发布清单 |

目录名仅组织文件，不自动注册资源。v8 定义声明 `familyId`、字重、slant 和显式字体回退族，图形使用注册的 `assetId`；不保存物理路径、格式或伪造的素材尺寸。托管注册表负责解析和校验，原生接收已解析绝对路径。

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

FontRegistry 和 Native 测量接口可按给定字重/斜体选择真实 face 或明确请求合成样式；Native 的 syntheticItalic / syntheticBold 是物理绘制参数。当前 v8 TemplateDefinitionEvaluator 对 familyId、weight、slant 严格匹配注册 face，缺字仅按模板显式 fallbackFamilyIds 顺序处理，不用系统字体、全局队列、近似字重或隐式合成来修复设计。两者是不同边界，见[字体契约](model-contract.md#52-字体请求)与[文字绘制](frame.md#文字图形与裁切)。

注册表仍保留供独立 Native 测量使用的 fallbackQueues：中文队列为思源黑体 → PingFang SC → Alibaba PuHuiTi 3.0 → 思源宋体，拉丁队列为 Montserrat → 思源黑体 → PingFang SC → Alibaba PuHuiTi 3.0 → 思源宋体 → Noto Sans Math。队列存字体族键，未声明队列的合法 v2 注册表保留其资源解析规则；这不是字体清单 v1 或旧模板格式兼容。Noto Sans Math 补充 ℤ 等数学符号，资源与 OFL 材料见[字体配置指南](../assets/fonts/fonts_conf_readme.md)。

字体文件缺失、无法打开或回退耗尽都要报告诊断；生产预览和导出使用同一已解析请求。Gallery 提示读取成功预览的真实字体 face、像素字号及明确回退队列，切照片、刷新和释放时取消过期提示。原生不搜索系统字体。

## 字体菜单预览

`assets/fonts/previews/` 保存 `Montserrat`、思源黑体和思源宋体的静态常规 `400` 拉丁子集，可供 FontPreviewConverter 展示族名。它们不进入水印注册表；水印仍使用原始文件和命名实例。

预览采用私有族名、保留归属与 `OFL 1.1` 材料，用于避免界面加载器打开可变字体默认细体。生成输入、成员、实例、哈希与授权记录见[预览资产说明](../assets/fonts/previews/README.md)。转换器缺少预览时使用原始资源；相关测试验证其字符覆盖与常规字重。这些资源不意味着旧文字工具栏仍存在，当前 Gallery 字段按 typed schema 和 familyId 选项编辑。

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

黑白版本必须保持相同宽高比和图案位置，资源按实际文件和目标尺寸复用缓存。v8 图形按模板的 `tint` 声明处理：none 保留所选文件原色，显式颜色或 autoContrast 产生确定的着色请求；autoContrast 的参考范围与取样规则见[自动前景色](color.md#自动前景色)。Native 物理协议仍支持独立的黑白变体与自动选色参数，但生产 v8 不使用旧信息栏整组投票。选择器按清单品牌/造型顺序展示，多造型品牌使用品牌及造型组合名称。

资源错误给出诊断，模板逻辑只引用 `assetId`。重着色、自动单色处理和显示宽高比由已解析资源与上游布局决定，不修改源素材。

v8 Logo 与 Icon 使用显式节点设计盒和 contain：模板声明节点大小、容器布局、对齐、tint、opacity 与裁切，不根据文字字号隐式改变 Logo 大小，也不执行旧双 Logo 分组、重心修正、防碰撞缩放或信息栏级百分比算法。需要两个品牌、连接文字或图标时，定义独立节点与容器关系。Gallery 只在模板发布相应能力时编辑现有节点 source/size；增删和结构设计归 Studio。

注册表中的 intrinsicSize 与可用变体仍为资源解析提供数据；共享可见内容边界测量及其缓存测试保留，但它不是当前 v8 布局的隐式尺寸来源。旧 `sizingRules` 或应用设置里的 Logo 默认字段不将旧模板执行逻辑带回容器计划。

## 图标注册

`IconRegistry` 从独立 `assets/icons/icons.json` 读取固定装饰，当前同样使用版本 `2` 与 `logos` 数组，复用图形加载和路径校验。资源标识必须以 `icon.` 开头，图标不参与相机厂商匹配、品牌选择器。

当前注册 `icon.camera.aperture`、`icon.camera.shutter`、`icon.camera.iso` 与 `icon.camera.parameter-frame`。已登记 ID 可被新版用户设计引用，不能仅因内置模板没有引用就删除资源。IconNode 使用注册 assetId，与普通 Logo 的自动品牌选择分开。

### 分类模板素材与内部装饰

`assets/icons` 是模板可引用的外部素材根，按分类组织文件不改变逻辑 ID。通用参数标签可以由内部 Text、容器 padding、背景、边框和圆角表达；当前 Impression v8 使用内部装饰，不依赖旧 parameter-frame SVG 的特殊标签逻辑。保留该 SVG 及注册 ID 是开放资源兼容边界，不表示旧模板引擎仍存在。

## 模板预览资产

生产配置是 `assets/template-previews/library-previews.json`，使用版本 `4`，只包含 `version`、`samples` 和 `previews`。七套 v8 条目通过稳定的 `thumbnailId` 引用卡片；各预览通过 `sampleId` 引用共用 `sample.png` 及其登记元数据。旧 flat 清单及其六张 PNG 不再随源码和应用发布，生成输出也只使用正式清单。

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

`samples` 按样图 ID 集中保存文件、尺寸、布局参考尺寸与拍摄元数据，不保存 `sha256`。当前样图是长边 `1536` 像素、方向已应用到像素的 sRGB PNG，登记方向为 `1`；成品预览长边为 `768` 像素。布局参考尺寸用于按登记的目标照片比例求静态图的几何与字号；它与归一化样图尺寸分开，必须保持照片比例。PNG 往往不携带相机 EXIF，`metadata` 继续保存模板文字需要的相机、镜头、曝光及拍摄时间等信息，生成时直接使用这些值。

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

生成器保留 `samples` 登记及其拍摄元数据，更新成品预览登记。统一文件支持原路径更新；生成期间若配置被编辑，本次写入停止以保留编辑。图片逐文件原子替换，清单最后提交，这不是覆盖整批文件的文件系统事务；中途失败可能留下尚未登记的成品，下次运行再校验。样图不能被成品预览覆盖，不会自动删除旧批次或无关图片。

照片来源配置版本 1/2/3/4 仍是有效的 v8 生成输入，与模板定义版本分别校验；`--source`、`--source-manifest` 和 `--exiftool` 可用于显式原片/sidecar 导入。v1 只读导入到独立输出目录，原位生成或 Stage 覆盖作者配置会提前拒绝；v2 及以上沿用保留作者字段的原位更新。旧输出 catalog/缓存不会被当作有效正式成品复用，应重建为 v4。日常维护直接样图时无需原片或 ExifTool。

### 运行时与部署

生产库条目按 `thumbnailId` 使用受控静态图，不随运行时照片或字段调整重绘；Studio 保存副本保留来源的缩略图标识。Gallery 主预览、照片效果缩略图和 Studio 样片仍通过 v8 管线动态渲染，与库卡片相互独立。旧模板动态卡片生成器及其缓存已退出编译；工具与应用只使用现有 v8 管线。

浏览器等比显示完整卡片画框，按需加载和缓存位图。PNG 格式、尺寸、样图引用与受控相对路径继续校验；库清单允许 `v8/*.png` 子目录并拒绝越界路径。安装包只包含正式库清单及其登记成品与样图，模板定义只来自根 `templates/`；发布清单出现旧路径或未登记预览时明确拒绝。注册表在应用启动时加载，部署后需重启。

## 资产更新原则

新增资源先登记唯一注册表，再更新模板引用。保留稳定标识，使用真实文件及尺寸，检查失败诊断、预览、导出和打包；用户模板不嵌入资产，也不冻结未来渲染器实现。
