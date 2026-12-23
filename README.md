<div align="center">
  <img src="branding/zephyrius_yuanjiao_logo.png" alt="Parergon Logo" width="76" />
  <h1>Parergon</h1>
  <p><strong>给照片加上恰到好处的边框与相机水印</strong></p>
  <p>免费开源、本地运行。拖入照片，自动识别机型、镜头与拍摄参数，批处理出片，也能亲手定制属于自己的边框样式。</p>
  <p>
    <a href="https://github.com/zephyriusm/Parergon/releases"><img src="https://img.shields.io/github/v/release/zephyriusm/Parergon?label=Release" alt="Latest Release" /></a>
    <img src="https://img.shields.io/badge/Platform-Windows%20%7C%20macOS%20%7C%20Linux-4A78B8" alt="Platform" />
    <a href="LICENSE"><img src="https://img.shields.io/github/license/zephyriusm/Parergon" alt="License" /></a>
  </p>
  <p>
    <a href="#效果展示">效果展示</a> ·
    <a href="#核心功能">核心功能</a> ·
    <a href="#下载与使用">下载与使用</a> ·
    <a href="#进阶与开发者指南">命令行与源码构建</a>
  </p>
</div>

<p align="center">
  <img src="docs/images/Parergon-D-Gallery.png" alt="Parergon Gallery 批量工作区（深色主题）" width="100%" />
  <br />
  <sub>Gallery 深色主题 · 拖入照片即可实时看成片、随手裁剪构图、微调边框阴影并批量导出</sub>
</p>

---

## 效果展示

内置 7 套常用边框样式，导入照片就能自动填好机身、镜头和拍摄参数；粗细、圆角、阴影不顺眼，导出前都能随手微调：

<table>
  <tr>
    <td align="center" width="33%">
      <img src="templates/classic_camera/preview.png" alt="Classic Camera" /><br />
      <sub><b>Classic Camera</b> · 经典边框</sub>
    </td>
    <td align="center" width="33%">
      <img src="templates/blur_frame/preview.png" alt="Blur Frame" /><br />
      <sub><b>Blur Frame</b> · 模糊边框</sub>
    </td>
    <td align="center" width="33%">
      <img src="templates/impression_frame/preview.png" alt="Impression Frame" /><br />
      <sub><b>Impression Frame</b> · 左侧边框</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="33%">
      <img src="templates/card_frame/preview.png" alt="Card Frame" /><br />
      <sub><b>Card Frame</b> · 卡片边框</sub>
    </td>
    <td align="center" width="33%">
      <img src="templates/travel_journal/preview.png" alt="Travel Journal" /><br />
      <sub><b>Travel Journal</b> · 文字与边框水印组合</sub>
    </td>
    <td align="center" width="33%">
      <img src="templates/overlay_frame/preview.png" alt="Overlay Frame" /><br />
      <sub><b>Overlay Frame</b> · 层叠边框</sub>
    </td>
  </tr>
</table>

> 另外还有一套干净纯粹的留白白边 [`Minimal`](templates/minimal/preview.png)，想了解更多细节可以查看 [内置模板集合](templates/README.md)。

---

## 核心功能

- **一次批量处理照片，还能顺手二次构图**：直接拖入拍好的 JPEG / PNG 照片，选个顺眼的模板就能批量套用。支持构图调整和评审，直接在里面裁剪画幅、补白边、拖动画幅微调构图，或者临时改改边框粗细、圆角和阴影，看着舒服了再一键全部导出。
- **模板自定义**：内置样式不够用？切到 Studio 模板工坊，从 5 种基础版式起步，拖拖拽拽就能拼出专属水印——放哪些参数、用什么字体、Logo 摆在哪儿全由你定，横图竖图会不会挤出界也能当场看清。
- **自动识别图片参数**：自动读取照片里的机身、镜头、焦距、光圈、快门、ISO、时间和地点，并自动配上对应品牌标。内置索尼、佳能、尼康、富士、徕卡、哈苏、理光、松下、适马、苹果、华为、小米、OPPO、vivo 等 22 个常见相机与手机品牌的高清矢量标，也支持导入你自己的签名或图标。
- **本地运行**：所有处理全在本地离线完成，原片不会离开你的电脑。完整保留 Display P3、Adobe RGB 等广色域和高色深信息，成片不偏色、不糊字，放大看边缘和阴影一样干净利落。
- **主题**：准备了 5 套深浅暗房配色（支持自己调色并导出分享），中英文实时切换，有新版本时在软件里就能直接检查更新。

<p align="center">
  <img src="docs/images/Parergon-W-Studio.png" alt="Parergon Studio 模板工坊（浅色主题）" width="100%" />
  <br />
  <sub>Studio 模板工坊（浅色主题）· 像拼积木一样组合文字、参数和品牌标，轻松做出属于自己的样式</sub>
</p>

---

## 下载与使用

### 三步上手

1. **拖入照片**：打开软件，把要加边框的 JPEG / PNG 照片直接拖进左侧列表。
2. **选样微调**：在底部挑一套喜欢的样式，顺手调调裁剪比例、文字内容、边框粗细或照片阴影。
3. **一键出片**：勾上满意的照片，点右上角「导出」，整批高清成片就准备好了。

### 获取安装包

前往 [**GitHub Releases**](https://github.com/zephyriusm/Parergon/releases) 下载对应系统的压缩包或安装包（均附带 `.sha256` 校验文件，可核对完整性）：

| 平台 | 架构 | 格式 | 产物文件名 |
| --- | --- | --- | --- |
| **Windows** | `x64` | 解压即用，支持软件内自动更新 | `Parergon-<version>-win-x64.zip` |
| **macOS** | Apple Silicon (`arm64`) | macOS 安装映像 | `Parergon-<version>-osx-arm64.dmg` |
| **macOS** | Intel (`x64`) | macOS 安装映像 | `Parergon-<version>-osx-x64.dmg` |
| **Linux** | Debian / Ubuntu (`x64`) | Debian 安装包 | `Parergon-<version>-linux-x64.deb` |
| **Linux** | Debian / Ubuntu (`arm64`) | Debian 安装包 | `Parergon-<version>-linux-arm64.deb` |

> 说明：目前日常实机测试以 Windows 为主；macOS 和 Linux 版本已接入自动构建与基础校验，如果使用中遇到问题，欢迎提交 Issue 反馈。

---

## 进阶与开发者指南

> 如果你想用脚本自动化批量出图，或者打算从源码编译、参与开发，可以展开下面的说明（界面基于 **Avalonia / .NET 10**，渲染核心由原生 **C++20** 编写）：

<details>
<summary><strong>命令行批量渲染（CLI）</strong></summary>

桌面程序内置无窗口 `render` 命令，与工作区共用同一套模板求值与原生渲染管线，支持裁剪与画布补白参数，适合脚本批量出图：

```powershell
& .\Parergon.exe render `
    --input "<source-image-path>" `
    --template "templates\classic_camera\template.json" `
    --output "<new-output-jpg-path>"
```

- 可选裁剪与补白参数：`--crop-aspect`、`--crop-orientation`、`--crop-rect`、`--pad-canvas-to-crop`。
- 默认 JPEG 质量为 `95`，仅输出 `.jpg` / `.jpeg`；目标文件若已存在会拒绝覆盖，导出成片不保留源图 EXIF。

</details>

<details>
<summary><strong>从源码构建与打包</strong></summary>

#### 环境要求

- `.NET SDK 10`（遵循 [`global.json`](global.json)）
- `CMake 3.25` 或更高版本
- 支持 `C++20` 的本机工具链（Visual Studio 2022 / MSVC、Clang 或 GCC；可选 Ninja）

#### 常用 CMake 工作流预设

完整应用需在仓库根目录通过 CMake 统一构建（直接 `dotnet build` 仅编译托管模块）：

```sh
cmake --workflow --preset debug            # 构建完整 Debug 应用到 build/debug/
cmake --workflow --preset release          # 构建完整 Release 应用到 build/release/
cmake --workflow --preset debug-tests      # 构建并运行全部原生与托管测试
cmake --workflow --preset publish-release  # 生成发布目录到 build/publish/release/<rid>/
```

生成平台发布包（产物位于 `build/packages/release/<rid>/`）：

- **Windows x64**：`cmake --workflow --preset package-win-x64`
- **macOS**：`cmake --workflow --preset package-osx-arm64` / `package-osx-x64`
- **Linux**：`cmake --workflow --preset package-linux-x64` / `package-linux-arm64`（需 `dpkg-deb` 与 `perl`）

完整工具要求、签名公证配置与 GitHub Actions 发布流程见 [构建、调试与发布](docs/building.md)。

</details>

<details>
<summary><strong>项目结构与工程文档</strong></summary>

| 目录 | 职责说明 |
| --- | --- |
| `app/` | Avalonia / .NET 10 桌面应用（MVVM、暗房主题引擎与模板编辑服务） |
| `native/` | 原生 `C++20` 色彩管理与水印渲染核心（`watermark_core`）及便携更新器（`parergon-updater`） |
| `updates/` | 跨平台版本检测、校验与升级协调库（`Parergon.Updates`） |
| `templates/` | 七套Version `10` 内置模板定义（`template.json`）、Schema 与静态预览图 |
| `assets/` | 共享字体（`fonts.json`）、品牌矢量素材（`logos.json`）与共享样片（`samples.json`） |
| `branding/` | 应用品牌标识图标 |
| `docs/` | 架构、模型约束、界面规范与工程文档 |

| 文档 | 内容摘要 |
| --- | --- |
| [构建、调试与发布](docs/building.md) | 工具链、构建预设、三平台打包与 CI 发布工作流 |
| [模型约束](docs/model-contract.md) | 模板库、Gallery 实例与 Studio 草稿的领域模型与布局规则 |
| [模板格式与配置](docs/template.md) | Version `10` 文件写法、JSON Schema、库存储事务与应用配置日志 |
| [模板全字段速查](docs/template-reference.jsonc) | 带中文注释的模板全字段与变体参考样例 |
| [界面开发规范](docs/UI_Dev.md) | 视觉规范、三色主题引擎、工作区布局与控件选型表 |
| [资产管理与注册](docs/assets.md) | 字体、品牌 Logo v4 与预览样片注册规范 |
| [图像模型与渲染管线](docs/image.md) | 分层架构、渲染管线、像素内存模型与元数据边界 |
| [原生请求约束](docs/render.md) | 托管到原生的 `contractVersion = 13` 物理请求与出图文字适配 |
| [代码与格式规范](docs/code-style.md) | 各语言版本基线、编码风格、格式化与静态检查工具 |
| [第三方项目及其作用](docs/third_party.md) | 原生静态依赖清单与 `ExifTool` 跨平台部署边界 |

</details>

---

## 许可证

Copyright © 2026 zephyriusm。本项目基于 [GNU GPL v3.0](LICENSE)（`GPL-3.0-only`）开源发布；各第三方组件的许可声明见 [第三方声明](THIRD_PARTY_NOTICES.md)。
