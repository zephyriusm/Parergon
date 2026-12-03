<p align="center">
  <img src="branding/zephyrius_yuanjiao_logo.png" alt="Parergon Logo" width="72" />
</p>

# Parergon

**Parergon** 是一个面向桌面的跨平台图片边框水印与模板排版项目，采用 **Avalonia / .NET 10** 桌面界面与 **原生 C++20 色彩管理渲染引擎**，由根 CMake 统一构建与打包。

## 核心特性

- **Gallery 批量工作区**：支持拖放导入 JPEG / PNG，采用三栏“画廊墙”布局，支持多选照片同步微调水印字段与补充 EXIF 信息，一键批量导出。
- **Studio 可视化模板工坊**：内置五种起始布局快速新建，支持在信息栏预览上直接拖拽排布、调节容器间距/留白、多画幅溢出检查与实时所见即所得预览。
- **七套内置模板**：覆盖纯边框（`Minimal`）、横/纵向信息栏（`Classic Camera`、`Card Frame`、`Blur Frame`、`Impression Frame`）、叠加水印（`Overlay Frame`）与混合构图（`Travel Journal`），详见[内置模板集合](templates/README.md)。
- **自动 EXIF 读取与品牌匹配**：随包集成 `ExifTool 13.59` 读取相机、镜头、曝光、拍摄时间与 GPS 元数据，自动匹配厂商矢量 Logo，支持相机型号符号化。
- **原生 C++20 色彩管理渲染引擎**：支持 8 / 16 位 JPEG 与 PNG、ICC 色彩配置（sRGB / Adobe RGB / Display P3 / ProPhoto RGB 等）、线性 `CIE XYZ` 透明度合成、自动对比度前景色及 `FreeType` + `HarfBuzz` 文字塑形。
- **暗房三色主题与双语界面**：支持简体中文 / English 实时切换，内置 5 套暗房三色主题（支持深/浅外观及自定义主题 JSON 导入导出）。

## 下载与安装

前往 [GitHub Releases](https://github.com/zephyriusm/Parergon/releases) 下载对应平台的自包含安装包（均附带 `.sha256` 校验文件）：

| 平台 | 架构 | 安装包格式 | 产物文件名 |
| --- | --- | --- | --- |
| Windows | x64 | Inno Setup 安装器 | `Parergon-<version>-win-x64-setup.exe` |
| macOS | Apple Silicon (`arm64`) | 磁盘映像 | `Parergon-<version>-osx-arm64.dmg` |
| macOS | Intel (`x64`) | 磁盘映像 | `Parergon-<version>-osx-x64.dmg` |
| Linux | Debian / Ubuntu (`x64`) | Debian 软件包 | `Parergon-<version>-linux-x64.deb` |
| Linux | Debian / Ubuntu (`arm64`) | Debian 软件包 | `Parergon-<version>-linux-arm64.deb` |

> 当前完整桌面交互以 Windows 实机验收为主，macOS 与 Linux 安装包已接入 CI 自动打包与随包元数据校验，完整桌面运行仍需对应平台实机验证。

## 命令行渲染（CLI）

桌面程序提供无窗口的 `render` 命令，读取 JPEG 或 PNG 源图并使用与工作区一致的格式 `10` 模板求值与原生渲染管线导出 JPEG：

```powershell
& .\build\debug\Parergon.exe render `
    --input "<source-image-path>" `
    --template "templates\minimal\template.json" `
    --output "<new-output-jpg-path>"
```

- 模板长度与字号统一按照片应用 EXIF 方向后长边（`1000 du`）比例计算，输出尺寸由照片与模板布局共同决定，不依赖 PPI。
- 默认 JPEG 质量为 `95`，仅支持输出为 `.jpg` / `.jpeg` 格式；为避免误覆盖，目标文件若已存在会拒绝写入，导出图像不保留源图 EXIF 元数据。

## 从源码构建与打包

### 环境要求

- `.NET SDK 10`（遵循 [`global.json`](global.json)）
- `CMake 3.25` 或更高版本
- 支持 `C++20` 的本机工具链（Visual Studio 2022 / MSVC、Clang 或 GCC；可选 Ninja）

### 构建、测试与运行

在仓库根目录执行 CMake 工作流预设（直调 `dotnet build` 仅编译 C# 模块，完整应用需从根 CMake 构建）：

```sh
cmake --workflow --preset debug            # 构建完整 Debug 应用到 build/debug/
cmake --workflow --preset release          # 构建完整 Release 应用到 build/release/
cmake --workflow --preset debug-tests      # 构建并运行全部原生与托管测试
cmake --workflow --preset publish-release  # 生成发布目录到 build/publish/release/<rid>/
```

启动本地调试应用：

- **Windows**：`.\build\debug\Parergon.exe`
- **macOS / Linux**：`./build/debug/Parergon`

### 生成平台安装包

在匹配的宿主平台与 SDK 架构上执行对应工作流，自包含安装包输出至 `build/packages/release/<rid>/`：

- **Windows x64**：`cmake --workflow --preset package-win-x64`（需 Inno Setup 6.3+）
- **macOS（Apple Silicon / Intel）**：`cmake --workflow --preset package-osx-arm64` / `package-osx-x64`
- **Linux（x64 / arm64）**：`cmake --workflow --preset package-linux-x64` / `package-linux-arm64`（需 `dpkg-deb` 与 `perl`）

完整工具要求、签名公证配置与 GitHub Actions 发布流程见[构建、调试与发布](docs/building.md#三平台安装包)与[版本发布指南](docs/building.md#github-actions-版本发布)。

## 项目结构与文档

| 目录 | 职责说明 |
| --- | --- |
| `app/` | Avalonia / .NET 10 桌面应用（MVVM、依赖注入、三色主题引擎与模板编辑服务） |
| `native/` | 不依赖 UI 的 `C++20` 水印与色彩管理核心库（`watermark_core`）及动态库导出 |
| `templates/` | 七套格式 `10` 内置模板定义（`template.json`）与自包含预览图（`preview.png`） |
| `assets/` | 共享字体（`fonts.json`）、品牌矢量素材（`logos.json`）与共享样片（`samples.json`） |
| `branding/` | 应用品牌标识图标 |
| `docs/` | 架构、模型契约、界面规范与工程文档 |

| 文档 | 内容摘要 |
| --- | --- |
| [构建、调试与发布](docs/building.md) | 工具链、构建预设、三平台打包与 CI 发布工作流 |
| [模型契约](docs/model-contract.md) | 模板库、Gallery 实例与 Studio 草稿的领域模型与布局规则 |
| [模板格式与配置](docs/template.md) | 格式 `10` 文件写法、JSON Schema、库存储事务与应用配置日志 |
| [界面开发规范](docs/UI_Dev.md) | 视觉规范、三色主题引擎、工作区布局与控件选型表 |
| [资产管理与注册](docs/assets.md) | 字体、品牌 Logo 与预览样片注册规范 |
| [图像模型与渲染管线](docs/image.md) | 分层架构、渲染管线、像素内存模型与元数据边界 |
| [原生请求约束](docs/render.md) | 托管到原生的 `contractVersion = 10` 物理请求与出图文字适配 |
| [代码与格式规范](docs/code-style.md) | 各语言版本基线、编码风格、格式化与静态检查工具 |
| [第三方项目及其作用](docs/third_party.md) | 原生静态依赖清单与 `ExifTool` 跨平台部署边界 |

## 许可证

Copyright © 2026 zephyriusm。本项目基于 [GNU GPL v3.0](LICENSE)（`GPL-3.0-only`）开源发布；各第三方组件的许可声明见 [第三方声明](THIRD_PARTY_NOTICES.md)。
