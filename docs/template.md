# 模板格式、存储与配置

整理日期：`2026-12-03`。本文说明格式 `10` 模板文件的精简写法、JSON Schema 生成、模板库存储事务以及应用配置与日志机制。领域语义见[模型契约](model-contract.md)，资产注册见[资产管理](assets.md)，原生渲染协议见[请求约束](render.md)。

## 模板文件格式（版本 10）

每个内置模板是 `templates/<目录>/template.json` 一个文件：开头为库信息头，后面为设计体。程序写出的文本唯一且规范；等于缺省值的属性写出时省略，读入时允许包含缺省值。

```json
{
  "$schema": "../template.schema.json",
  "formatVersion": 10,
  "id": "builtin.classic-camera",
  "name": "Classic Camera",
  "tags": ["camera", "classic"],
  "canvas": { "photoCornerRadius": 4 },
  "background": "#FFFFFFFF",
  "textStyle": { "font": "montserrat", "weight": "regular", "slant": "normal", "fallbackFonts": ["source-han-sans-sc"], "fontSize": 16, "lineHeight": "natural", "color": "#FF111111" },
  "frame": {
    "top": { "kind": "border", "thickness": 24 },
    "bottom": {
      "kind": "infoBar",
      "id": "classic-info",
      "inset": { "x": 24, "y": 16 },
      "thickness": { "kind": "content", "min": 92, "max": 180 },
      "root": { "kind": "container", "id": "classic-root", "layout": "horizontal", "gap": 24, "children": [] }
    }
  }
}
```

### 两条缩写规则

文件仅支持以下两种缩写，不使用模板字符串插值或坐标数组：

| 规则 | 含义 | 示例 |
| --- | --- | --- |
| 主字段标量 | 类型有唯一主字段且其余字段取缺省值时，可只写该标量值 | `"#FFFFFFFF"`（纯色）、`80`（固定尺寸）、`"F"`（无框标签）、`"\|"`（字符分隔符）、`"brand.nikon.symbol"`（已注册 Logo） |
| 类型名 | 联合类型中各字段全取缺省值时，可只写类型名 | `"content"`、`"fill"`、`"auto"`、`"none"`、`"blurredPhoto"` |

### 核心字段结构

| 区域 | 属性与说明 |
| --- | --- |
| 顶层 | `$schema`（可选）、`formatVersion`（`10`）、`id` 与 `name`（成对出现或均省略，内置以 `builtin.` 开头）、`description` / `category` / `tags` / `previewSample`、`canvas`（`photoCornerRadius` / `photoShadow` / `minimumAspectRatio` / `widthExpansionSide`）、`background`（纯色或 `blurredPhoto`）、`textStyle`（根样式，写全）、`textStyles`、`formatting`（`locale`、`cameraModelSymbols`、`onMissing`）、`frame`（`top`/`right`/`bottom`/`left`）、`overlays` |
| 边与信息栏 | 边为 `{ "kind": "border", "thickness" }` 或 `{ "kind": "infoBar", "id", "inset", "emptyBehavior", "styleId", "textStyle", "thickness", "span", "root" }`；`overlays` 另带 `width`、`height`、`reference`（`"photo"` / `"canvas"` / `{ "kind": "frame", "side" }`）、`clip`、`anchor`、`offset` |
| 节点（`kind`） | 共有 `id`、`name`、`enabled`、`visibleWhen`、`emptyBehavior`、`size`、`styleId`、`textStyle`、Grid 定位与对齐覆写。<br>• `container`：`layout`（`horizontal`/`vertical`/`grid`）、`asCard`、`padding`、`background`、`border { width, color }`、`radius`、`overflow`、`children`；Stack 含 `gap`/`mainAlign`/`crossAlign`/`separator`；Grid 含 `rows`/`columns`/`rowGap`/`columnGap`<br>• `text`：`content`（字符串或 `{ "kind": "field", "field", "formatter", "prefix", "suffix", "onMissing" }`）、`separator`、`label`<br>• `logo`：`source`（`"auto"` / `{ "kind": "auto", "prefer": "symbol"\|"wordmark", "fallback": "otherKind"\|"text"\|"hide" }` / `"none"` / 资源 ID 如 `brand.sony.wordmark`）、`tint`、`opacity` |
| 值的写法 | • 长度：`du` 数字或 `{ "ratio", "reference" }`（`parent.width`/`parent.height`/`photo.width`/`photo.height`）<br>• 尺寸：`du` 数字、`"content"`、`"fill"` 或带 `min`/`max`/`weight` 的对象<br>• 留白：单数、对称 `{ "x", "y" }` 或指定非零边 `{ "top", "right", "bottom", "left" }`（对象写法不混用）<br>• 分隔符：字符或 `{ "kind": "line", "width", "length", "color" }` / `{ "kind": "cross"\|"dot", "scale", "color" }`<br>• 格式化器：`"text"`、`number`、`dateTime`、`shutterSpeed`、`gpsCoordinates` |

### 严格校验与 JSON Schema

读取严格拒绝未知属性、重复键、类型不符、越界枚举、显式 `null` 或混用留白写法，并输出行列与字段路径诊断。

模板文件读写与 `templates/template.schema.json` 统一出自声明表 `Services/Templates/Documents/Compact/TemplateFileShapes.cs`（Schema 自动导出各可选字段默认值、数值范围与中文说明）。增删字段时，须同步更新模型、声明表与带注释的全字段速查参考 [`docs/template-reference.jsonc`](template-reference.jsonc)，再将环境变量 `PARERGON_WRITE_SCHEMA` 设为仓库根目录并运行 `TemplateFileSchemaTests` 重新生成 Schema 并验证参考文件覆盖率。

## 模板库存储与保存事务

- **文档封装**：`TemplateDocumentSerializer` 与 `TemplateDocumentValidator` 处理完整写法（`Deserialize` / `Serialize` / `DeserializeSnapshot`）与文件精简写法（`DeserializeTemplateFile` / `SerializeTemplateFile`），读写库文档（`schemaVersion=2`）与快照时均严格校验 `contentHash`。
- **仓库与并发锁**：`BundledTemplateLibraryRepository` 合并只读内置模板（`templates/`）与用户库（`%LOCALAPPDATA%/Parergon/template-library`）。写操作在同目录 `.template-library.lock` 上持有跨进程独占锁（`FileShare.None`），核对 `entryVersion`（冲突抛出 `TemplateLibraryConflictException`），经同目录临时文件 `Flush(true)` 后原子替换目标 `<templateId>.json`；只读与坏条目诊断互不阻塞。
- **分类派生**：由定义中的放置结构自动派生一级/二级分类：`Frame`（无信息栏/Overlay）、`Frame / Horizontal`（仅上/下栏）、`Frame / Vertical`（仅左/右栏）、`Overlay`（仅叠加）与 `Composite`（横竖混排或结构栏与叠加共存）。内置设计与目录清单见 [`templates/README.md`](../templates/README.md)。
- **Studio 草稿与保存**：`StudioDraftFactory` 从 `app/Services/Templates/Studio/Starters` 中的五种起始布局之一新建草稿（生成新 GUID 并捕获当前 `global.cameraModelSymbols`）；打开内置模板一律通过 `CopyFromLibrary` 生成未保存副本。`StudioSaveService` 按草稿串行执行 `Save` / `SaveAs` / `SaveCopy`，保留写盘期间的新输入与元信息修订，防过期回调覆盖；`StudioDraft` 维护最近 100 条可合并撤销/重做历史。
- **Gallery 实例与导出**：`GalleryWatermarkInstance` 持有照片身份、固定 `snapshot` 与稀疏 `overrides`；`GalleryTemplateRenderService` 以应用 EXIF 方向后的原图尺寸与内部 300 PPI 求值渲染；导出批次同步捕获各勾选照片有效状态后逐张输出（自动按 `_watermarked` 编号防覆盖）。

## 应用配置与运行日志

- **配置路径与校验**：随包 `config/defaults.json` 复制到 `AppContext.BaseDirectory/config/defaults.json`，用户覆写位于 `%LOCALAPPDATA%/Parergon/settings.json`（`schemaVersion: 1`），仅保存与默认值的差异。损坏或版本不兼容时回退默认值并备份原文件为 `settings.json.invalid-<guid>.bak`。
- **核心开关**：`global.cameraModelSymbols`（默认 `false`，新建模板时捕获）；`appearance`（保存当前主题 `activeThemeId` 与最多 `50` 套自定义三色主题）；`global.developerMode`（默认 `false`，可通过“设置 → 关于”连续点击版本号 5 次、`settings.json` 或 `--dev-mode on|off` 三端联动启停，开启后顶栏显示 `DEV` 徽标并默认启用 `Debug` 日志）。
- **运行日志**：异步写入 `%LOCALAPPDATA%/Parergon/logs/parergon-yyyyMMdd.log`（单文件 `5 MB` 轮转、保留最近 `10` 份，用户路径自动脱敏为 `%LOCALAPPDATA%` 与 `~`）；默认记录 `Info` 及以上级别，可通过设置页“启用调试日志”实时联动 C# 与原生动态库日志阈值。

## 缩略图与缓存

`LibraryThumbnailService` 管理模板库缩略图：内置模板直接读取各自 `templates/<name>/preview.png`；用户模板保存时按指定或默认样片渲染 `480px`（300 PPI）预览存入 `<user-library>/thumbnails/<templateId>.png`；任一静态图缺失且渲染服务可用时异步补绘兜底。照片原图缩略图由共享 `ThumbnailCache` / `ThumbnailScheduler` 管理。

## V1.0.0 已知边界

- **会话仅内存保持**：Gallery 项目持久化、Studio 恢复文件以及跨重启的实例与输入缓冲恢复尚未纳入，当前在关闭工作区时退出前确认。
- **库更新与实例隔离**：显式实例升级（`UpdateInstance`）尚未纳入，库模板更新不会自动修改已应用到照片上的快照。
- **导出尺寸与元数据**：Gallery 导出尺寸等于应用 EXIF 方向后的原图尺寸（不支持自定义缩放导出），内部 300 PPI 仅用于 `pt` 读数换算，导出合成像素不写回源 EXIF 或 PPI 元数据。
- **画布与局部模糊限制**：共享渲染计划画布上限为 `6400 万像素`；`blurredPhoto` 仅支持画布级整体背景，非根容器的局部 `blurredPhoto` 明确报告不支持。
