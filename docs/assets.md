# 资产管理与注册

整理日期：`2026-12-03`。本文说明共享资源的目录、稳定标识、注册格式、选择规则与部署。模板引用见[模板系统](template.md)，原生资源参数见[请求约束](render.md)。

普通字体、Logo 等资源通过显式注册表解析，不采用模板资源版本锁或自动打包；内置模板各自包含 `preview.png`，共享样片集中由 `assets/samples/samples.json` 注册。

## 目录与唯一注册源

| 目录 | 注册文件 | 管理对象 |
| --- | --- | --- |
| `assets/fonts/` | `fonts.json`，版本 `2` | 字体族、字重、物理文件、成员与命名实例 |
| `assets/logos/` | `logos.json`（及可选用户目录 `logos.json`），版本 `4` | 品牌子目录、`symbol` / `wordmark` / `extras`、变体及 EXIF 匹配 |
| `assets/samples/` | `samples.json`，版本 `1` | 共享样图、布局参考尺寸与统一拍摄元数据 |

目录名仅组织文件，不自动注册资源。模板定义声明 `familyId`、字重、`slant` 和显式字体回退族，图形使用注册的 `assetId`；托管注册表负责解析和校验，原生接收已解析绝对路径。`branding/` 保存应用品牌素材，通过项目链接嵌入 `Assets/Branding/`。

## 字体注册

`FontRegistry` 从 `fonts.json`（版本 `2`）读取字体族定义，支持 `//` 与 `/* ... */` 注释。根字段为 `version`、`families` 与必需的 `fallbackQueues`（反序列化兼容并静默忽略历史遗留的 `defaultFontId` 字段）。

```jsonc
{
  "version": 2,
  "fallbackQueues": {
    "chinese": ["source-han-sans-sc", "alibaba-puhuiti-3"],
    "latin": ["source-han-sans-sc", "alibaba-puhuiti-3"]
  },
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

生成标识为 `font.{familyKey}.{variantKey}`。变体键为 `light`、`regular`、`semibold`、`bold` 时对应字重 300/400/600/700；其他正整数 `weight` 归入最近档位。支持 `.ttf`、`.otf`、`.ttc`、`.otc`：

- `file` / `faceIndex`（`0..65535`）/ `namedInstanceIndex`（`0..32767`，`1` 起为命名实例）：可在字体族共享并由变体覆写。
- `italicFile` / `italicFaceIndex` / `italicNamedInstanceIndex`：自动展开同字重原生斜体标识（`regular` → `italic`，其余追加 `-italic`）。

## 字体成员、真实字重与样式

成员和可变实例索引须与字体文件实际一致（如 `Montserrat` 常规 `4` / 粗体 `7`，`Source Han Sans SC` 简体中文成员 `2` / 常规 `4`，`Source Han Serif SC` 常规 `3`）。托管与原生共享 `faceIndex | namedInstanceIndex << 16` 索引。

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

缺少请求档位或斜体时按[字体契约](model-contract.md#32-字体请求)就近取值并启用 `syntheticBold` / `syntheticItalic`；缺字按模板显式 `fallbackFamilyIds` 顺序处理，不搜索系统字体。注册表同时为独立原生测量接口保留 `fallbackQueues`（含 `Noto Sans Math` 等补充字体，资源与 OFL 材料见[字体配置指南](../assets/fonts/fonts_conf_readme.md)）。

## 品牌图形注册

`LogoRegistry` 从应用内建目录 `assets/logos/logos.json`（版本 `4`，支持 JSONC `//` 与 `/* ... */` 注释与 `logos.schema.json`）加载品牌配置，并在 DI 注册模式下按品牌与槽位无覆盖冲突地合并用户自定义目录 `%LOCALAPPDATA%\Parergon\logos\logos.json`。所有厂商资产按品牌小写子目录归档（支持通过 `"dir"` 指定目录），支持 `svg` / `png` / `jpeg`（产品厂商统一采用规范 SVG 并按 96 DPI 转换）。

```jsonc
{
  "$schema": "./logos.schema.json",
  "version": 4,
  "brands": [
    {
      "name": "Sony",
      "dir": "sony",
      "symbol": "symbol_color.svg",
      "wordmark": { "mono": "wordmark.svg" },
      "extras": [
        { "name": "Alpha", "symbol": { "mono": "alpha.svg" } }
      ]
    },
    {
      "name": "Fujifilm",
      "dir": "fujifilm",
      "wordmark": {
        "color": "wordmark_color.svg",
        "onDark": "wordmark_on_dark.svg"
      }
    },
    {
      "name": "Apple",
      "dir": "apple",
      "symbol": { "mono": "symbol.svg" },
      "wordmark": "@symbol"
    }
  ]
}
```

- **自动派生与标识**：仅需书写自然大小写 `"name"`，系统自动规范化派生全小写品牌 ID（`brand.<slug>`）、主槽位 ID（`brand.<slug>.symbol` / `brand.<slug>.wordmark`）、系列额外 ID（`brand.<slug>.<extraSlug>`）以及默认全大写 EXIF 匹配词；`"wordmark": "@symbol"` 或 `"symbol": "@wordmark"` 可复用同品牌另一主槽位而不在选择器中产生重复条目。查找对大小写不敏感，规范输出恒为小写。
- **自动匹配**：去除首尾空白并转不变大写后执行 `Ordinal` 子串匹配，最长匹配词优先（`extras` 仅用于手动选择，绝不参与自动识别）；按模板 `LogoPreference`（`symbol` 或 `wordmark`）选取主槽位，若缺少则按 `AutoLogoFallback`（`otherKind` / `text` / `hide`）处理，不再使用全局伪造兜底品牌。
- **渲染约束**：同槽位多变体（`color` / `onDark` / `mono`）须保持一致宽高比与视觉重心；模板 `tint: "none"` 下彩色Logo保留原始品牌色（若声明了 `onDark`，深色背景自动切换为 `onDark` 彩色变体），纯单色 `mono` 自动跟随容器前景色；显式 `tint: "foreground"` / `"solid"` 时优先选用 `mono` 变体。Logo 尺寸与适配由模板显式设计盒与光学面积平衡（宽幅 `wordmark` 软压缩宽度上限放宽至 `6.5×` 高度）决定。内置规范 SVG 依资产本身保证视觉重心并直通几何居中快路径；用户自定义 PNG/JPEG 光栅 Logo 在运行期自动启用垂直可见内容中线对齐与槽位安全包络防溢出保护。

## 模板预览资产

共享样片配置为 `assets/samples/samples.json`（版本 `1`），声明 `defaultSample` 与 `samples`（含相对文件路径、像素尺寸、布局参考尺寸与拍摄 `metadata`）。每套内置模板在同目录自包含 `templates/<name>/preview.png`（长边 `768` px），可选通过头字段 `previewSample` 指定样片。

- **普通构建**：检查所有内置模板是否存在有效 `preview.png`；若齐全则跳过，缺失或损坏时自动校验并调用 `generate-template-previews` 补绘写回对应模板目录。
- **全量重绘**：修改样片、元数据或模板内容后运行：

```powershell
cmake --build --preset release --target parergon_template_previews_regenerate
cmake --build --preset release
```

或手动执行 `dotnet .\build\release\Parergon.dll generate-template-previews --samples .\assets\samples\samples.json --templates .\templates --force`。

## 资产更新原则

新增资源先登记唯一注册表再更新模板引用，保持稳定 ID、真实文件与正确许可声明；打包阶段校验 `samples.json` 与全部模板 `preview.png` 完整性。
