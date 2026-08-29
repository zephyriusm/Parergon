# Watermark Tools

Watermark Tools 是一个面向桌面的图片水印工具工程。当前处于 Phase 0，重点是建立稳定的工程边界和可验证的构建入口。

## 目录职责

- `app/`：Avalonia/.NET 10 桌面应用，采用 MVVM 与依赖注入。
- `native/watermark_core/`：独立的 C++20 水印核心库，不依赖 UI。
- `templates/`：水印模板定义；当前仅预留分类目录，格式将在后续阶段确定。
- `assets/`：共享字体、图标与厂商品牌素材的源文件，不默认全量打包进应用。
- `branding/`：应用自身的品牌标识。
- `docs/`：架构与开发文档。
- `scripts/`：可重复的构建、打包与维护脚本。

## 环境要求

- .NET SDK 10
- CMake 3.20 或更高版本
- 支持 C++20 的 MSVC、Clang 或 GCC

## 验证构建

```powershell
dotnet restore WatermarkTools.slnx
dotnet build WatermarkTools.slnx --configuration Debug

cmake -S native/watermark_core -B build/native
cmake --build build/native --config Debug
```

.NET 的输出、中间文件、默认发布目录和原生 CMake 构建统一写入 `build/`。
`artifacts/` 仅用于可清理的临时测试与人工评审资源。

启动桌面应用：

```powershell
dotnet run --project app/Watermark.App.csproj
```

## Minimal JPEG 渲染

桌面程序也提供无窗口的首个渲染命令。它读取 JPEG 或 PNG 源图，使用 Minimal 模板计算四边框，并生成 JPEG：

```powershell
dotnet run --project app/Watermark.App.csproj -- render `
    --input "<Your test picture input file path>" `
    --template "templates\minimal\template.json" `
    --output "<output picture file path>"
```

输出尺寸等于源图尺寸加上四边框厚度；边框百分比继续由模板的 `canvas.reference` 决定。当前固定 JPEG 质量为 95，输出路径必须是新的 `.jpg` 或 `.jpeg` 文件，避免覆盖现有文件。此阶段只导出合成后的像素，不复制源图的 EXIF 或 ICC 数据。
