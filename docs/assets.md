# 资产管理与注册

整理日期：`2026-11-03`。本稿说明共享资源的目录、稳定标识、注册格式、选择规则与部署。模板引用见[模板系统](template.md)，最终原生资源参数见[请求约束](render.md)。

本文记录当前生产资源边界，模板语义以[模型契约](model-contract.md)为准。普通字体、Logo 等资源继续通过显式注册表解析，不采用模板资源版本锁或自动打包；内置模板各自包含 `preview.png`，共享样片集中由 `assets/samples/samples.json` 注册。旧模板执行器、动态卡片 LRU、`library-previews.json` 和 `v8/` 预览资产已退役。

## 目录与唯一注册源

| 目录 | 注册文件 | 管理对象 |
| --- | --- | --- |
| `assets/fonts/` | `fonts.json`，版本 `2` | 字体族、字重、物理文件、成员与命名实例 |
| `assets/logos/` | `logos.json`，版本 `3` | 品牌、Logo 造型、颜色版本、相机厂商匹配和回退资源 |
| `assets/samples/` | `samples.json`，版本 `1` | 共享样图、布局参考尺寸与统一拍摄元数据 |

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
        "regular": { "file": "AlibabaPuHuiTi-3-55-Regular.otf" },
        "bold": { "file": "AlibabaPuHuiTi-3-85-Bold.otf" }
      }
    },
    "source-han-sans-sc": {
      "name": "Source Han Sans SC",
      "file": "SourceHanSans-VF.otf.ttc",
      "faceIndex": 2,
      "variants": {
        "regular": { "namedInstanceIndex": 4 },
        "bold": { "namedInstanceIndex": 6 }
      }
    }
  }
}
```

当前清单的默认字体是 `font.pingfang-sc.regular`；上例只演示格式，不改变实际清单。

生成标识为 `font.{familyKey}.{variantKey}`。键由小写字母或数字及单个连字符组成，改键会改变已有引用。字体族必须具有 `name` 与非空 `variants`；每个变体必须有最终有效文件路径。变体键为 `light`、`regular`、`semibold`、`bold` 时字重由键名决定（300、400、600、700），不必写 `weight`；其他键必须写正整数 `weight`，并按数值归入最近的档位。文字只使用这四个档位，注册新字体最少只需一个 `regular`。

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

档位只记录分类，不改变文件字形，也不自动选择可变实例。成员和实例必须按实际字体核对，例如当前 `Montserrat` 常规实例为 `4`、粗体为 `7`，`Source Han Sans SC` 常规为 `4`，`Source Han Serif SC` 常规为 `3`。

思源集合使用成员 `2` 的简体中文，而非成员 `0` 的日文。托管与原生共享 `faceIndex | namedInstanceIndex << 16` 的最终 `FreeType` 索引，缓存按路径及索引区分；模板只保存逻辑标识。

| 当前字体族 | 注册档位 | 原生斜体 |
| --- | --- | --- |
| `Alibaba PuHuiTi 3.0` | regular、bold | 无 |
| `PingFang SC` | regular、semibold | 无 |
| `EB Garamond` | regular、semibold、bold | 有 |
| `Montserrat` | light、regular、semibold、bold | 有 |
| `Source Han Sans SC` | light、regular、bold | 无 |
| `Source Han Serif SC` | light、regular、semibold、bold | 无 |
| `Italianno` | regular | 无 |
| `Tangerine` | regular、bold | 无 |
| `Oxanium` | regular、bold | 无 |
| `Noto Sans Math` | regular | 无 |

有效 `italicFile` 自动展开同字重的原生斜体标识：`regular` 生成 `italic`，其他变体追加 `-italic`，例如 `font.eb-garamond.bold-italic`。已明确为斜体的变体不重复展开；直立声明后再排列斜体展开项。

Native 的 syntheticItalic / syntheticBold 是物理绘制参数。TemplateDefinitionEvaluator 按 familyId、字重档位和 slant 取注册 face：字体族缺少该档位或斜体时取最接近的字形，并由这两个参数补上加粗或倾斜（FontWeightTiers.Choose），缺字仅按模板显式 fallbackFamilyIds 顺序处理，每个 fallback 字体族各自取字形；不用系统字体或全局队列。没有粗字形的字体族（如 Italianno、Noto Sans Math）的粗体是合成的；点阵字体不能合成加粗。规则见[字体契约](model-contract.md#52-字体请求)与[文字绘制](frame.md#文字图形与裁切)。

注册表仍保留供独立 Native 测量使用的 fallbackQueues：中文队列为思源黑体 → PingFang SC → Alibaba PuHuiTi 3.0 → 思源宋体，拉丁队列为 Montserrat → 思源黑体 → PingFang SC → Alibaba PuHuiTi 3.0 → 思源宋体 → Noto Sans Math。队列存字体族键，未声明队列的合法 v2 注册表保留其资源解析规则；这不是字体清单 v1 或旧模板格式兼容。Noto Sans Math 补充 ℤ 等数学符号，资源与 OFL 材料见[字体配置指南](../assets/fonts/fonts_conf_readme.md)。

字体文件缺失、无法打开或回退耗尽都要报告诊断；生产预览和导出使用同一已解析请求。Gallery 提示读取成功预览的真实字体 face、像素字号及明确回退队列，切照片、刷新和释放时取消过期提示。原生不搜索系统字体。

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

Logo 使用显式节点设计盒和 contain：模板声明节点大小、容器布局、对齐、tint、opacity 与裁切，不根据文字字号隐式改变 Logo 大小，也不执行旧双 Logo 分组、重心修正、防碰撞缩放或信息栏级百分比算法。需要两个品牌或连接文字时，定义独立节点与容器关系。Gallery 只在模板发布相应能力时编辑现有节点 source/size；增删和结构设计归 Studio。

注册表中的 intrinsicSize 与可用变体仍为资源解析提供数据；共享可见内容边界测量及其缓存测试保留，但它不是当前 v8 布局的隐式尺寸来源。旧 `sizingRules` 或应用设置里的 Logo 默认字段不将旧模板执行逻辑带回容器计划。

## 参数标签

模板不再有独立的“图标”对象，也没有 `assets/icons` 素材目录。光圈、快门、ISO 这类参数标签是文字对象自带的标签（`label`）：标签使用数值的字体、粗细与颜色，可选描边外框，由渲染器直接绘制，不依赖 SVG 素材。

## 模板预览资产

共享样片配置是 `assets/samples/samples.json`（版本 `1`），集中声明 `defaultSample` 与 `samples`。每套内置模板在各自目录下自包含静态预览图 `templates/<name>/preview.png`（长边 `768` px），无需中心化卡片清单；模板可通过头部可选字段 `previewSample` 指定预览所使用的样片 ID（省略时使用 `defaultSample`）。

样图文件路径相对 `assets/samples/` 解析。示例：

```json
{
  "version": 1,
  "defaultSample": "default",
  "samples": {
    "default": {
      "file": "default.png",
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
  }
}
```

`samples` 按样图 ID 集中保存文件、尺寸、布局参考尺寸与拍摄元数据，不强制保存 `sha256`。当前默认样图是长边 `1536` 像素、方向已应用到像素的 sRGB PNG，登记方向为 `1`；生成的成品预览长边为 `768` 像素。布局参考尺寸用于按登记的目标照片比例求静态图的几何与字号；它与归一化样图尺寸分开，必须保持照片比例。PNG 往往不携带相机 EXIF，`metadata` 继续保存模板文字需要的相机、镜头、曝光及拍摄时间等信息，Studio 默认样片、用户模板缩略图与离线生成器共同使用这份元数据（未声明的字段如 GPS 经纬度保持为 `null`，Studio 中以 `"NULL"` 显示）。

### 普通构建与自动补图

普通构建先检查 `templates/*/` 下每套内置模板同目录是否存在有效的 `preview.png`（验证 PNG 文件头）。全部齐全时直接跳过生成；若有模板缺失或损坏 `preview.png`，构建会校验该模板定义并通过 `generate-template-previews` 自动使用对应共享样片补绘写回 `templates/<name>/preview.png`，随后同步到输出目录。已有有效 `preview.png` 保持原内容和文件时间。

### 更新全部内置预览

修改样片、元数据、模板内容或 `previewSample` 后，从仓库根显式重绘全部内置预览：

```powershell
cmake --build --preset release --target parergon_template_previews_regenerate
cmake --build --preset release
```

也可以手动运行生成器。省略 `--force` 时仅补绘缺失或损坏的 `preview.png` 并复用已有有效图片，加上 `--force` 时重新绘制全部内置模板预览：

```powershell
dotnet .\build\release\Parergon.dll generate-template-previews `
    --samples .\assets\samples\samples.json `
    --templates .\templates `
    --force
```

生成器严格校验 `samples.json` 与每套 `template.json`，仅在文件内容实际发生变化时原子替换目标 `preview.png`。

### 运行时与部署

`LibraryThumbnailService` 在加载内置库卡片时直接读取对应模板目录下的 `preview.png` 按需缩放；用户模板读取 `<user-library>/thumbnails/<templateId>.png`；若任一静态图缺失且预览渲染服务可用，可在后台按模板的 `previewSample`（或默认样片）异步兜底补绘。Gallery 主预览、照片效果缩略图和 Studio 样片仍通过同一渲染管线动态渲染。安装包包含 `assets/samples/samples.json`、登记样片以及每套 `templates/<name>/template.json` 与 `preview.png`，打包校验拒绝缺失 `preview.png`、未登记样片及已退役旧路径。

## 资产更新原则

新增资源先登记唯一注册表，再更新模板引用。保留稳定标识，使用真实文件及尺寸，检查失败诊断、预览、导出和打包；用户模板不嵌入资产，也不冻结未来渲染器实现。
