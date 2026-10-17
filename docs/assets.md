# 资产管理与注册

整理日期：`2026-10-10`。本稿说明共享资源的目录、稳定标识、注册格式、选择规则与部署。模板引用见[模板系统](template.md)，最终原生资源参数见[请求约束](render.md)。

## 目录与唯一注册源

| 目录 | 注册文件 | 管理对象 |
| --- | --- | --- |
| `assets/fonts/` | `fonts.json`，版本 `2` | 字体族、字重、物理文件、成员与命名实例 |
| `assets/icons/` | `icons.json`，版本 `2` | 固定模板图标与参数外框 |
| `assets/logos/` | `logos.json`，版本 `2` | 品牌图形、相机厂商匹配和回退资源 |
| `assets/template-previews/` | `previews.json`，版本 `1` | 注册预览图片与生成来源快照 |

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

有效 `italicFile` 自动展开同字重的原生斜体标识：`regular` 生成 `italic`，其他变体追加 `-italic`，例如 `font.eb-garamond.bold-italic`。已明确为斜体的变体不重复展开；直立声明后再排列斜体展开项。

无原生斜体时由文本 `italic` 标记请求合成倾斜，不创建虚拟注册标识。粗体优先选可用真实字重，没有允许的真实粗体时保留可用字体并请求合成粗体；样式算法见[文字绘制](frame.md#文字图形与裁切)，交互见[文字工具栏](UI_Dev.md#文字工具栏)。

普通文字始终优先使用请求字体，只有缺字的字形簇进入对应队列。当前 `fallbackQueues.chinese` 为思源黑体 → PingFang SC → Alibaba PuHuiTi 3.0 → 思源宋体；`fallbackQueues.latin` 为 Montserrat → 思源黑体 → PingFang SC → Alibaba PuHuiTi 3.0 → 思源宋体。队列存字体族键，顺序由清单决定，托管按目标字重与斜体选择对应成员及实例，没有真实样式时保留合成样式标记。

注册文件缺失或原生加载失败时继续尝试后续队列；全部字体仍缺字时返回包含缺失字符、Unicode 码点与已尝试字体的错误，预览和导出共用此行为。已注册但文件缺失的主字体也交由原生逐簇回退。请求标识未注册时生成不可用的主字体标记，原生逐簇选择中文或拉丁队列，避免中文队首覆盖后续英文的回退顺序。未声明队列的旧清单保持配置默认或首个可用注册字体的兼容行为。非法队列或未注册的族键产生诊断，保留有效资源和队列项；字形连接符必须使用信息栏显式默认字体，不静默回退。原生不访问系统字体。

## 字体菜单预览

`assets/fonts/previews/` 保存 `Montserrat`、思源黑体和思源宋体的静态常规 `400` 拉丁子集，供菜单展示族名。它们不进入水印注册表；水印仍使用原始文件和命名实例。

预览采用私有族名、保留归属与 `OFL 1.1` 材料，用于避免界面加载器打开可变字体默认细体。生成输入、成员、实例、哈希与授权记录见[预览资产说明](../assets/fonts/previews/README.md)。缺失菜单预览时使用原始资源；测试验证菜单实际字符覆盖与常规字重。

## 品牌图形注册

`LogoRegistry` 读取版本 `2` 的 `logos.json`，以 `logos` 数组声明资源。示例：

```json
{
  "version": 2,
  "logos": [
    {
      "id": "brand.nikon",
      "file": "nikon.png",
      "format": "png",
      "makePatterns": ["NIKON"],
      "fallback": true
    }
  ]
}
```

`id` 是逻辑标识，`file` 相对注册目录，`format` 支持 `png`、`jpeg`、`svg`。拒绝绝对路径、非资源根的路径、格式与扩展名不符、缺失文件和无效尺寸。真实 `intrinsicSize` 从素材读取，不在模板中伪造。

自动厂商匹配先去除首尾空白并转不变大写，使用 `Ordinal` 子串匹配；最长 `makePatterns` 命中优先，同长度保留清单声明顺序。当前回退 `logo` 由 `brand.nikon` 声明，不能让多个条目同时充当唯一回退。

资源错误给出诊断，模板逻辑只引用 `assetId`。重着色、自动单色处理和显示宽高比由已解析资源与上游布局决定，不修改源素材。

Logo 的垂直对齐使用可见图案上下边界的中线。透明素材按 Alpha 覆盖测量；四角均接近白色的不透明素材按非白色内容测量，并容忍抗锯齿与 JPEG 误差；空白或无法可靠区分背景的素材保留整图中线。PNG/JPEG 使用原始像素，SVG 使用固定分辨率光栅化，结果按文件路径、格式、尺寸、长度及修改时间缓存，不受预览分辨率和着色影响。

模板 v7 将 Logo 大小统一放在 `infoBars[].logoScalePercent`，不再声明各 Logo 项的 `logoHeightLogical`。取值为 `-75..75` 的整数，缺省 `0`。渲染使用处 `InfoBarPlanBuilder` 定义 `LogoBaseSize = 75`；目标整图高度为 `LogoBaseSize × 照片长边 / 1000 × 信息栏局部尺度 × (1 + logoScalePercent / 100)`，宽度按素材比例计算。`-75/0/+75` 分别对应 18.75/75/131.25 个逻辑单位。

目标尺寸参与自然行高和横向排布，随后按图案中线定位，并保证完整图片的上下边界位于所在行或跨行与信息栏的交集内。留白不对称或可用空间不足时等比例缩小，因此正向调整是目标倍率，最终显示受空间约束。原生像素取整和裁切继续生效。标签/值布局保留完整行包络，防止白底留白覆盖相邻行；固定装饰图标保留原有居中规则。v5/v6 模板继续按原 `logoHeightLogical` 读取和渲染，不把高度数值解释为百分比。

预览和导出中的同一分组 Logo 统一按 `Logo1 → 分隔符 → Logo2` 从左向右显示，右侧锚定分组会调整内部顺序以保持这一约定，旧的用户模板也适用。水印面板的编辑控件保留 `Logo2 → 分隔符 → Logo1` 的排列。Logo 大小滑动条使用 `-75..75%`，读取所属信息栏的默认值，并通过 `savedOverrides.infoBars[].logoScalePercent` 按 `infoBarId` 保存稀疏覆盖；`0` 是有效的标准大小，只有 `null` 表示继承。双击恢复模板该信息栏的默认值，同时保留其他编辑。连接符跟随该栏 Logo 的目标尺寸，固定装饰图标保持独立。隐藏 Logo 使用资源选择器的“无”。旧顶层 `logoSizePercent` 仅保留读取兼容，新编辑不再写入；旧模板的可见大小和隐藏状态在未调整时保留。

## 图标注册

`IconRegistry` 从独立 `assets/icons/icons.json` 读取固定装饰，当前同样使用版本 `2` 与 `logos` 数组，复用图形加载和路径校验。资源标识必须以 `icon.` 开头，图标不参与相机厂商匹配、品牌选择器。

当前注册 `icon.camera.aperture`、`icon.camera.shutter`、`icon.camera.iso` 与 `icon.camera.parameter-frame`。前三个旧素材继续服务保存模板；新动态标签可使用空框与文字组合，具体引用规则见[动态图标](template.md#动态图标)。

## 模板预览资产

`assets/template-previews/previews.json` 包含来源 `source` 与注册 `previews`。单个预览条目结构如下，示例键需由生成器替换为真实配置哈希：

```json
{
  "id": "classic-camera",
  "file": "classic_camera.png",
  "thumbnailKey": "<生成的 SHA-256 配置键>",
  "width": 768,
  "height": 619
}
```

`id` 匹配模板稳定标识，文件相对注册目录；拒绝绝对与父目录路径。`thumbnailKey` 必须匹配配置请求，宽高必须匹配解码图片，不能复制旧键来掩盖模板变化。注册条目损坏或缺失时产生警告并回退；重复标识保留首个有效条目。

当前六个父模板的注册预览使用 `_DSC6697.png` 及真实来源元数据，生成图长边 `768` 像素，浏览器缩至长边 `384` 像素并保留完整画框。来源记录母版文件名、`SHA-256`、尺寸与元数据；启动加载预览不读取母版。

### 自动生成与提交

根构建等待托管和原生模块，在独立运行目录生成不可变批次。输入指纹包含排序后的相对路径及内容：模板集合、母版及其文件名、来源清单、字体、图形、图标、生成逻辑、托管运行依赖和原生库。

缓存命中要求相同输入指纹、整份注册清单和图片的聚合哈希、有效成功状态；还校验版本、唯一标识和文件名、配置键、图片签名与尺寸。命中跳过绘制与运行目录复制；输入变化或输出损坏则重新生成整批当前预览。

批次与运行目录分别在构建缓存的 `generated/template-previews/<configuration>/<input-sha>-<nonce>/` 和 `preview-runner/<configuration>/<input-sha>-<nonce>/`。生成后再次校验输入与输出，再在进程锁内提交 `state.json`。

提交前失败保留上次成功批次，构建返回非零并阻止部署失败批次。状态写入中断可能导致状态失效，下次拒绝不完整状态并重新生成。旧批次与运行目录不自动删除。

自动生成使用来源快照，不运行 `ExifTool`；更换母版必须提供匹配的完整清单，包含有效相机、镜头、正焦距、光圈、快门、感光度和拍摄日期，方向可省略并默认 `1`。无显示服务运行仍需对应 `Skia` 和原生运行库。

### 手动生成与产品部署

先构建完整应用，再从仓库根运行：

```powershell
dotnet .\build\debug\Parergon.dll generate-template-previews `
    --source .\assets\template-previews\_DSC6697.png `
    --source-manifest .\assets\template-previews\previews.json `
    --templates .\templates `
    --output .\artifacts\template-previews\manual
```

独立命令可省略 `--source-manifest`，省略时使用配置元数据后端；提供时校验来源快照。生成器共享长边 `1536` 像素代理，完成全部绘制后写图片，最后写清单。重复手动运行会替换其命名输出，不删除无关文件；母版不能成为输出路径。

输出图片名取模板目录名，注册标识取模板定义。模板变更自动进入构建发现与指纹，实际浏览器请求使用渲染器键版本 `3`，旧自动前景色预览不能复用。

构建部署图片后最后部署清单，产品不包含约 `36 MB` 的母版照片。注册表在应用生命周期内只加载一次，替换已部署资源后需重启。运行时缓存与请求刷新见[缩略图行为](template.md#缩略图与缓存)。

## 资产更新原则

新增资源先登记唯一注册表，再更新模板引用。保留稳定标识，使用真实文件及尺寸，检查失败诊断、预览、导出和打包；用户模板不嵌入资产，也不冻结未来渲染器实现。
