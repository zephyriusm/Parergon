# Parergon

Parergon 是一个面向桌面的图片水印工具工程。项目由根 CMake 统一管理，C# 应用和 C++ 原生库作为同级模块构建。

## 许可证

Copyright © 2026 zephyriusm。项目按 [GNU GPL v3.0](LICENSE)（`GPL-3.0-only`）发布；第三方组件的许可见 [第三方声明](THIRD_PARTY_NOTICES.md)。

## 目录职责

- `app/`：Avalonia/.NET 10 桌面应用，采用 MVVM 与依赖注入；由模块内的 CMake 调用 .NET SDK。
- `native/`：C++ 模块入口；`watermark_core/` 定义不依赖 UI 的 C++20 水印核心库。
- `templates/`：唯一生产模板库，包含七套 v8 定义、v2 编辑能力和稳定条目信息；旧格式解释器和整套历史模板目录已退役，测试仅保留一个真实旧文档用于拒绝验证。
- `assets/`：共享字体、图标、厂商品牌素材及受控模板预览，发布边界见[资产管理](docs/assets.md)。
- `branding/`：应用自身的品牌标识。
- `docs/`：架构与开发文档；各语言版本与格式规范见[代码规范](docs/code-style.md)。

模板库、Gallery 实例与 Studio 草稿的完整目标规范见[模型契约](docs/model-contract.md)，讨论结论见[评审决策记录](docs/model-contract-review.md)；当前生产实现见[模板系统](docs/template.md)。

旧单页面实现的退役进度、功能承接及验证记录见[迁移记录](docs/migration/README.md)；最初调查的逐文件动作与冻结基线见[迁移边界与基线](docs/legacy-retirement-plan.md)。

## 环境要求

- .NET SDK 10
- CMake 3.25 或更高版本
- 支持 C++20 的 MSVC、Clang 或 GCC
- 对应 CMake 生成器的构建工具，例如 Visual Studio/MSBuild 或 Make；Ninja 可选

## 验证构建

```sh
cmake --workflow --preset debug
cmake --workflow --preset release
```

完整应用分别写入 `build/debug/` 和 `build/release/`；CMake 缓存、原生依赖和 .NET 中间产物写入 `build/cmake/`。
`artifacts/` 仅用于可清理的临时测试与人工评审资源。

运行测试或生成发布目录：

```sh
cmake --workflow --preset debug-tests
cmake --workflow --preset publish-release
```

Windows/macOS 安装包分别使用 `package-win-x64`、`package-osx-arm64` 或 `package-osx-x64` 工作流，在匹配的平台和 SDK 架构上执行。它们启用自包含发布，产物位于 `build/packages/release/<rid>/`；安装器工具、签名配置和平台限制见[安装包指南](docs/building.md#windows-与-macos-安装包)。

GitHub Actions 支持推送 `vMAJOR.MINOR.PATCH` 标签或手动选择已有标签，构建三平台安装包并建立 Release 草稿；标签必须与根 CMake 项目版本一致。配置和操作见[版本发布指南](docs/building.md#github-actions-版本发布)。

各平台工具要求、模块目标、可配置输出路径以及测试素材要求见 [构建指南](docs/building.md)。构建预设使用本机工具链，三平台的完整运行支持仍需各平台验证。

Windows 启动桌面应用：

```powershell
& .\build\debug\Parergon.exe
```

Linux/macOS 使用 `./build/debug/Parergon`。直接执行 `dotnet build` 仅构建 C# 模块，完整应用统一从 CMake 构建。

## 模板 JPEG 渲染

桌面程序提供无窗口的渲染命令。它读取 JPEG 或 PNG 源图，使用生产 v8 模板的同一求值与原生渲染管线生成 JPEG：

```powershell
& .\build\debug\Parergon.exe render `
    --input "<Your test picture input file path>" `
    --template "templates\minimal\template.json" `
    --output "<output picture file path>"
```

输出尺寸由模板布局和应用 EXIF 方向后的照片尺寸决定。模板的长度和字号都按照片长边的比例（du）计算，输出尺寸不依赖 PPI。JPEG 质量默认为 95，输出路径必须是新的 `.jpg` 或 `.jpeg` 文件，避免覆盖现有文件。当前生成合成像素，不复制源图的 EXIF 元数据。

`native-review-request` 同样接受 v8 定义及可选 `--ppi`，只生成供独立原生审阅工具使用的请求 JSON。该审阅工具要求照片方向已归一化（EXIF Orientation 为 `1` 或未声明）；需要应用 EXIF 旋转的照片使用 `render` 导出，避免生成审阅工具无法执行的请求。
