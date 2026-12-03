# 资产管理与注册

整理日期：`2026-12-03`。本文说明共享资源的目录、稳定标识、注册格式、选择规则与部署。模板引用见[模板系统](template.md)，原生资源参数见[请求约束](render.md)。

普通字体、Logo 等资源通过显式注册表解析，不采用模板资源版本锁或自动打包；内置模板各自包含 `preview.png`，共享样片集中由 `assets/samples/samples.json` 注册。

## 目录与唯一注册源

| 目录 | 注册文件 | 管理对象 |
| --- | --- | --- |
| `assets/fonts/` | `fonts.json`，版本 `2` | 字体族、字重、物理文件、成员与命名实例 |
| `assets/logos/` | `logos.json`，版本 `3` | 品牌、Logo 造型、颜色版本、相机厂商匹配和回退资源 |
| `assets/samples/` | `samples.json`，版本 `1` | 共享样图、布局参考尺寸与统一拍摄元数据 |

目录名仅组织文件，不自动注册资源。模板定义声明 `familyId`、字重、`slant` 和显式字体回退族，图形使用注册的 `assetId`；托管注册表负责解析和校验，原生接收已解析绝对路径。`branding/` 保存应用品牌素材，通过项目链接嵌入 `Assets/Branding/`。

## 字体注册

`FontRegistry` 从 `fonts.json`（版本 `2`）读取字体族定义，支持 `//` 与 `/* ... */` 注释。根字段为 `version`、`defaultFontId`（当前为 `font.pingfang-sc.regular`）、`families` 与可选 `fallbackQueues`。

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

`LogoRegistry` 读取版本 `3` 的 `logos.json`，通过 `brands` 下的 `logos` 数组与 `variants`（`color` / `black` / `white`）管理品牌造型，支持 `png`、`jpeg`、`svg`（产品厂商资源统一使用 SVG，SVG 物理单位按 96 DPI 转换）。

```json
{
  "version": 3,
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

- **自动匹配**：去除首尾空白并转不变大写后执行 `Ordinal` 子串匹配，最长 `makePatterns` 命中优先（同长度保留声明顺序）；品牌内优先选择 `Color` 造型，再选单色造型；回退品牌为 `brand.nikon`。
- **渲染约束**：黑白变体须保持相同宽高比与图案位置；`tint` 按 `none` / 显式色 / `autoContrast`（见[自动前景色](color.md#自动前景色)）在托管端解析；Logo 尺寸与适配由模板显式设计盒与 `contain` 决定。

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
