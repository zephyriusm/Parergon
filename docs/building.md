# 构建、调试与发布

整理日期：`2026-12-03`。本目录按主题组织项目文档。图像与架构见[图像核心](image.md)，资源部署见[资产管理](assets.md)，依赖接入见[第三方项目](third_party.md)。

## 阅读入口

| 主题 | 文档 |
| --- | --- |
| 图像数据与整体管线 | [图像核心](image.md) |
| 最终布局、文字与图形参数 | [原生请求约束](render.md) |
| 色彩声明、转换与合成 | [色彩管理](color.md) |
| 实际绘制、交付与审核 | [栅格绘制](frame.md) |
| 图像输入与输出 | [图像编解码](codecs.md) |
| 模板库、Gallery 与 Studio 模型契约 | [模型契约](model-contract.md) |
| 模板文件格式、存储与配置 | [模板系统](template.md) |
| 依赖项目与元数据后端 | [第三方项目](third_party.md) |
| 字体、品牌图形与预览样片 | [资产管理](assets.md) |
| 界面布局、组件与交互规范 | [界面开发](UI_Dev.md) |
| 各语言版本、格式与编码规范 | [代码规范](code-style.md) |
| 预览与合成优化、诊断与复测入口 | [性能测量](performance.md) |

文档按稳定主题组织，长期实现规则归属各自主题文档。

## 开发环境与工具版本

| 工具或框架 | 项目要求或固定版本 |
| --- | --- |
| 托管开发工具 | `.NET SDK 10`；`global.json` 指定 `10.0.100`，使用 `latestFeature` 接受同一 `10.0` 系列后续功能带，不接受预览版本 |
| 构建系统 | `CMake 3.25` 或更高；`CMakePresets.json` 使用版本 `6` 的预设格式 |
| 原生语言 | `C++20`；由编译器使用 `/std:c++20` 或 `-std=c++20` |
| `Windows` 原生工具链 | `Visual Studio 2022` 或相应 `Build Tools`，安装桌面 `C++` 工作负载 |
| `Linux` 原生工具链 | 支持 `C++20` 的 `GCC` 或 `Clang`，配套生成器需要的构建工具 |
| `macOS` 原生工具链 | `Xcode Command Line Tools` 与支持 `C++20` 的 `Apple Clang` |
| 桌面框架 | `Avalonia 12.1.0` 与 `Semi.Avalonia 12.1.0.1` |
| 状态与依赖注入 | `CommunityToolkit.Mvvm 8.4.2` 与 `Microsoft.Extensions.DependencyInjection 10.0.10` |

托管包版本由 `Directory.Packages.props` 集中管理。原生依赖来自仓库 `third_party/`，构建过程不下载其源码。首次构建需要还原 `NuGet` 包，或准备完整的本地包缓存。

原生代码保留 `C++20` 语言标准，但不假定各平台标准库已实现全部 `C++20` 功能。当前工作线程统一使用内部 `JoiningThread`，基于 `std::thread` 在正常及异常退出时自动等待；SVG 数字属性使用固定经典区域设置和足够精度的标准流输出，避免依赖 `std::jthread`、`<stop_token>` 和 `std::format`。项目当前未使用 ranges 算法或 chrono 日历、时区功能，现有 chrono 仅用于计时；新增这些功能前应验证各发布工具链的编译和运行支持。已在目标平台基线内支持的 `std::span`、`std::bit_cast` 及测试中的 `std::barrier` 继续使用。

常规开发预设不指定生成器，使用主机默认值；Windows 安装包预设固定使用 Visual Studio 2022 的 x64 工具链。`Ninja` 可选；在 `Windows` 上使用 `Ninja` 与 `MSVC` 时，应先初始化开发者终端。生成器变化需要独立构建缓存，不能在已有缓存中直接切换。

```sh
cmake --preset debug -G Ninja
cmake --build --preset debug
```

所选 `.NET SDK` 的主机架构必须与原生目标架构一致，目标操作系统也必须与构建主机一致。预览生成会加载刚编译的原生库；根构建在配置时检查这些条件。当前入口不支持跨操作系统或跨架构编译及预览生成。

## 统一构建入口

根 `CMakeLists.txt` 协调同级 `app/` 与 `native/` 模块：`.NET SDK` 编译托管应用，原生工具链编译 `C++` 模块，根目标负责依赖关系与最终组装。

`app/Parergon.App.csproj` 定义托管代码、包和资源，不递归调用 `CMake`，也不承担原生文件复制。直接执行 `dotnet build` 只能得到托管模块；运行完整应用应使用根构建。

| 目标 | 职责 |
| --- | --- |
| `parergon` | 默认完整构建，等待托管、原生与模板预览后组装应用 |
| `parergon_native` | 构建原生模块 |
| `parergon_managed` | 构建托管模块 |
| `parergon_template_previews` | 复用已有预览，补齐缺失图片 |
| `parergon_template_previews_regenerate` | 使用登记的样图重新绘制并写回全部内置预览 |
| `parergon_publish` | 发布托管应用并组装当前主机的原生库与资源 |
| `parergon_package` | 启用打包时，在发布后制作平台安装包及 SHA-256 校验文件 |
| `parergon_tests_build` | 在启用测试时编译托管测试 |
| `parergon_test_preparation` | 构建并部署测试需要的全部产物 |
| `parergon_test` | 准备依赖后通过 `CTest` 运行注册测试 |

## 调试与发布构建

以下命令均在仓库根目录执行。普通 `debug` 与 `release` 预设默认使用 `BUILD_TESTING=OFF`。

分阶段计时开关 `PARERGON_PREVIEW_TIMINGS=1`（见[性能测量](performance.md)）与运行期应用日志（`Parergon/logs/parergon-YYYYMMDD.log`，5 MB 轮转、保留 10 份，三端联动开发者模式与原生回调桥接）写入平台 `LocalApplicationData` 下的 `Parergon/` 目录，详细说明见[应用配置与运行日志](template.md#应用配置与运行日志)。

```sh
cmake --workflow --preset debug
cmake --workflow --preset release
```

需要分开配置与编译时：

```sh
cmake --preset debug
cmake --build --preset debug
cmake --preset release
cmake --build --preset release
```

| 产物 | 默认位置 |
| --- | --- |
| 构建缓存与原生中间文件 | `build/cmake/<preset>/` |
| 托管构建与测试中间文件 | 对应缓存下的 `dotnet/` |
| 托管发布中间文件 | 对应缓存下的 `dotnet-publish/` |
| 托管发布模块输出 | 对应缓存下的 `managed-publish/<configuration>/<rid>/` |
| 模板预览临时运行目录 | 对应缓存下的 `preview-runner/<configuration>/` |
| 完整调试应用 | `build/debug/` |
| 完整发布配置应用 | `build/release/` |
| 发布包 | `build/publish/<configuration>/<rid>/` |

`configuration` 在目录中使用小写。`PARERGON_OUTPUT_ROOT` 可替换最终应用与发布包的输出根目录；各预设的构建缓存不随之改变。自研原生共享库（`watermark_renderer`、`watermark_text_measurement`）部署在应用目录下的 `native/` 子目录（运行时由 `NativeLibraryResolver` 优先从 `native/` 加载，保留各主机 `.dll`、`.so` 或 `.dylib` 名称），原生更新辅助程序 `parergon-updater` 部署在 `tools/` 子目录。

仓库 `config/defaults.json` 编译时作为托管内嵌资源写入主程序集，运行时不再依赖外部 `config/` 目录。用户覆盖位于平台 `LocalApplicationData` 下的 `Parergon/settings.json`，Windows 为 `%LOCALAPPDATA%/Parergon/settings.json`。应用配置结构与运行日志详见[应用配置与运行日志](template.md#应用配置与运行日志)。用户设置不写回随包文件。

在 `Windows` 上启动调试应用：

```powershell
& .\build\debug\Parergon.exe
```

其他主机的程序入口为 `build/debug/Parergon`；实际可运行功能还受后文的平台条件限制。

## 发布包

```sh
cmake --workflow --preset publish-release
```

`PARERGON_RUNTIME_IDENTIFIER` 默认按主机系统与架构生成，例如 `win-x64`、`linux-x64` 或 `osx-arm64`。配置时要求其与原生目标一致；仅修改此值不能完成原生交叉编译。

`PARERGON_SELF_CONTAINED` 默认 `OFF`，发布包需要匹配的 `.NET 10` 运行时。需要自包含托管发布时：

```sh
cmake --preset release -DPARERGON_SELF_CONTAINED=ON
cmake --build --preset release --target parergon_publish
```

单独验证模块时可以指定 `parergon_native` 或 `parergon_managed`；最终运行仍需完整组装。

## 三平台安装包

平台工作流继承公共 Release 配置，开启自包含发布和 `PARERGON_ENABLE_PACKAGING`，各自使用独立的 `build/cmake/<preset>/` 缓存。原有 `debug`、`release`、`debug-tests` 与 `publish-release` 入口保持可用。托管版本、安装器版本、macOS Bundle 版本与 Debian 包版本统一取根 `project(Parergon VERSION ...)`。

| 工作流 | 主机与工具要求 | 产物 |
| --- | --- | --- |
| `package-win-x64` | Windows、Visual Studio 2022 C++、x64 .NET SDK | `.zip` |
| `package-osx-arm64` | macOS、Xcode Command Line Tools、ARM64 .NET SDK | Apple Silicon `.dmg` |
| `package-osx-x64` | macOS、Xcode Command Line Tools、x64 .NET SDK | Intel Mac `.dmg` |
| `package-linux-x64` | Linux x64、GCC/Clang、x64 .NET SDK、`dpkg-deb`、`perl` | Linux x64 `.deb` |
| `package-linux-arm64` | Linux arm64、GCC/Clang、arm64 .NET SDK、`dpkg-deb`、`perl` | Linux arm64 `.deb` |

在对应主机的仓库根目录执行：

```sh
cmake --workflow --preset package-win-x64
cmake --workflow --preset package-osx-arm64
cmake --workflow --preset package-osx-x64
cmake --workflow --preset package-linux-x64
cmake --workflow --preset package-linux-arm64
```

只执行适合当前主机和 SDK 架构的一条命令。macOS 预设不固定最低部署版本，默认由环境和构建工具链决定；仍可在本地预设或配置命令中设置 `CMAKE_OSX_DEPLOYMENT_TARGET`（有值时打包同步生成 `LSMinimumSystemVersion`，为空时省略）。更改部署目标后需在目标系统上验证运行；预设不提供跨操作系统编译，也不合并 Universal 应用。

最终安装包位于 `build/packages/release/<rid>/`，旁边生成同名 `.sha256` 文件，可通过 `PARERGON_PACKAGE_OUTPUT_ROOT` 更换输出根目录。每次打包在构建缓存的 `packaging/Release/` 下创建独立暂存批次，按本次 .NET 发布清单收集文件并补入原生库与预览图，签名只修改该批次，成功后才复制到最终目录。

### Windows

无需安装额外第三方打包工具，直接构建便携压缩包：

```powershell
cmake --workflow --preset package-win-x64
```

压缩包内置顶层目录 `Parergon/`，采用 `.NET` 单文件发布（`PublishSingleFile` + `EnableCompressionInSingleFile` + Windows 端 `IncludeNativeLibrariesForSelfExtract`），并按平台剔除无用 Avalonia 后端、全部 `.pdb` 调试符号与诊断转储程序；解压后根目录仅保留 `Parergon.exe`、`LICENSE`、`THIRD_PARTY_NOTICES.md` 及语义子目录（`native/`、`assets/`、`templates/`、`tools/`、`licenses/`）。自研原生库（`watermark_renderer.dll`、`watermark_text_measurement.dll`）与更新器（`tools/parergon-updater.exe`）均静态链接 MSVC CRT（`/MT`），无需随包携带 MSVC 运行库 DLL。打包同时生成 `tools/package-manifest.txt` 受管文件清单，供 `tools/parergon-updater.exe` 在便携包覆盖更新后自动清理旧版本废弃文件及空目录（同时兼容从历史无清单版本平滑迁移），用户配置和模板位于独立的 `%LOCALAPPDATA%/Parergon`，覆盖升级或删除应用目录均不会影响用户数据。

产物统一为 `Parergon-<version>-win-x64.zip`，名称不随签名配置改变。设置以下环境变量并确保 Windows SDK 的 `signtool.exe` 位于 `PATH`，即可选择签名压缩包内的项目自研二进制文件：

- `PARERGON_WINDOWS_CERTIFICATE_SHA1`：当前用户证书存储中代码签名证书的 SHA-1 指纹。
- `PARERGON_WINDOWS_TIMESTAMP_URL`：证书服务商的 RFC 3161 时间戳地址。

可选签名仅处理 `Parergon.exe`、`native/watermark_renderer.dll`、`native/watermark_text_measurement.dll` 和 `tools/parergon-updater.exe`，第三方二进制按原样打包。脚本不检查已有签名状态，也不单独验证产物签名。证书私钥由本机或 CI 的证书存储管理，不写入 CMake 预设。

### macOS

macOS 发布同样启用 `.NET` 单文件发布（托管程序集与语言资源打包进 `Parergon` 主程序，但关闭 `IncludeNativeLibrariesForSelfExtract` 以满足 Apple 代码签名与公证规范）。脚本将主程序及所有原生 Mach-O 文件（含 `native/libwatermark_*.dylib`、`tools/parergon-updater`）放在 `.app/Contents/MacOS` 对应路径，将非代码资源（`assets/`、`templates/`、`tools/exiftool-13.59/`、`tools/package-manifest.txt`、`licenses/`）放在 `Contents/Resources/payload`，并在 `MacOS` 与 `payload` 之间建立相对符号链接，使已有基于 `AppContext.BaseDirectory` 的资源查找继续有效。数据不再被误当作未签名的嵌套代码，带版本号的许可证目录也不会被误认为应用 Bundle。脚本生成 `Info.plist` 和 `.icns` 图标，检查 Mach-O 架构，再生成带 Applications 快捷入口的 `.dmg`。Bundle ID 默认 `com.zephyriusm.parergon`，可通过 `PARERGON_MACOS_BUNDLE_IDENTIFIER` 配置，正式发布后应保持稳定。

产物统一为 `Parergon-<version>-osx-arm64.dmg` 或 `Parergon-<version>-osx-x64.dmg`。默认执行 ad-hoc 签名；可选的 Developer ID 签名和公证通过以下环境变量配置：

- `PARERGON_MACOS_SIGNING_IDENTITY`：钥匙串中的完整 `Developer ID Application: ...` 身份。
- `PARERGON_MACOS_NOTARY_PROFILE`：已通过 `xcrun notarytool store-credentials` 保存的钥匙串配置名称。

脚本检查主程序及所有内部 Mach-O 文件的架构，先逐个签名内部原生文件，最后签名整个应用 Bundle，同时为主程序添加 .NET JIT 必需的 `allow-jit` entitlement；不提前对 Bundle 内的主程序路径单独签名，也不执行单独的签名状态验证。资源布局与相对链接遵循 [Apple 的代码签名说明](https://developer.apple.com/library/archive/technotes/tn2206/_index.html)。配置公证后，应用和最终磁盘映像都会提交、装订并验证票据，产物名称保持不变。凭据配置参见 [Apple 公证文档](https://developer.apple.com/documentation/security/notarizing-macos-software-before-distribution)，Bundle 结构与部署参见 [Avalonia macOS 文档](https://docs.avaloniaui.net/docs/deployment/macos)。

两类 Actions 工作流的打包契约检查包含签名计划回归；在 Mac runner 上还会先运行一个小型真实 Bundle 测试，使用 `lipo` 和 ad-hoc `codesign` 检查架构、执行签名，并验证托管 DLL、JSON、嵌套资产和带版本号许可证目录的布局及暂存程序启动，再执行完整编译与打包。这些测试不需要更新版本号或配置 Developer ID。

macOS 随包部署 `ExifTool 13.59` 的纯 Perl 脚本和模块，并通过系统 `/usr/bin/perl` 读取照片参数，无需额外安装 ExifTool。打包在签名前检查随包脚本能否启动；能够生成 `.dmg` 仍不代表完整应用功能已经通过 macOS 实机验收。

### Linux

确保主机已安装 `dpkg-deb`（可按需通过 `-DPARERGON_DPKG_DEB_EXECUTABLE` 显式指定路径），打包将自包含发布内容部署到 Debian 包根目录 `/opt/parergon` 下，同时建立 `/usr/bin/parergon` 符号链接，并写入桌面入口 `/usr/share/applications/parergon.desktop` 与应用图标（`hicolor/512x512/apps/parergon.png` 与 `scalable/apps/parergon.svg`）。

产物统一为 `Parergon-<version>-linux-x64.deb` 或 `Parergon-<version>-linux-arm64.deb`。控制文件声明运行时依赖 `perl`、`libc6`、`libstdc++6`、`libgcc-s1`、`libfontconfig1`、`libx11-6`、`libice6`、`libsm6`，并推荐安装 `fonts-noto-cjk`。与 macOS 一致，随包部署 `tools/exiftool-13.59/perl/` 纯 Perl 源码，并在封包前执行 `/usr/bin/perl <stage>/tools/exiftool-13.59/perl/exiftool.pl -ver` 验证可执行性。

### 正式分发与验收

打包不设置强制签名门槛，也不根据签名状态分类产物。签名参数从执行打包时的环境读取，不保存在 CMake 缓存中。显式配置签名或公证后，对应命令失败仍会中止打包；文件完整性、架构与 SHA-256 检查继续执行。

安装包包含主许可证、项目第三方声明，以及当前原生依赖和 Inter 的上游许可材料；发布前仍需核实共享字体与品牌素材的再分发授权，并提供与二进制版本对应的完整源码入口。新增或升级依赖时同步更新 `cmake/PackageCommon.cmake` 的许可文件清单。

首发前应在没有开发环境的干净机器上验证安装、首次启动、导入、预览、导出、升级、卸载以及用户模板保留。macOS 与 Linux 的完整打包、安装与桌面功能需要对应环境实机验收。

## GitHub Actions 安装包验证

`.github/workflows/package-check.yml` 提供独立的 **Validate installers** 手动工作流，覆盖 Windows x64、macOS ARM64/x64 与 Linux x64/arm64 全部五个目标（`package-win-x64`、`package-osx-arm64`、`package-osx-x64`、`package-linux-x64`、`package-linux-arm64`）。它检查打包契约、构建安装包、运行随包 ExifTool 元数据测试，并将安装包及 `.sha256` 上传到保留 14 天的 Actions artifacts；不创建版本标签或 Release，也不要求修改版本号。

在 GitHub 仓库打开 **Actions → Validate installers → Run workflow**：

- `Use workflow from` 选择要运行工作流的分支。
- `ref` 可留空，构建所选分支本次运行对应的提交；也可填写已推送的分支名、标签或提交 SHA（需要精确复现时填写完整提交 SHA）。
- 运行后在 **Artifacts** 中下载 `parergon-check-<rid>`，检查对应平台的安装包与校验文件。

工作流先将目标 `ref` 解析为一个提交 SHA，再让各平台作业检出同一个提交。该工作流验证实际打包过程；安装、启动及完整功能仍需在对应平台实机验收。

## GitHub Actions 版本发布

`.github/workflows/release.yml` 支持推送版本标签触发，以及在 Actions 页面手动选择已有版本标签。默认创建 **Release 草稿**，所有平台成功后才上传安装包和校验文件，不自动公开。

版本标签使用 `vMAJOR.MINOR.PATCH`，必须与该标签提交中根 `CMakeLists.txt` 的 `project(Parergon VERSION ...)` 完全一致（例如项目版本 `1.0.0` 对应 `v1.0.0`）。发布新版本时先修改根版本号并提交推送，再创建对应标签：

```sh
git tag v1.0.0
git push origin v1.0.0
```

手动运行时打开 **Actions → Release installers → Run workflow**，在 `tag` 中输入已存在的版本标签（例如 `v1.0.0`）。手动运行不会创建标签，也不能直接填写分支名。

工作流先解析标签对应的提交、检查版本，再让三类原生 runner 分别调用现有 CMake 打包预设：

| 平台 | GitHub runner | CMake 工作流 |
| --- | --- | --- |
| Windows x64 | `windows-2022` | `package-win-x64` |
| Apple Silicon Mac | `macos-15` | `package-osx-arm64` |
| Intel Mac | `macos-15-intel` | `package-osx-x64` |
| Linux x64 | `ubuntu-24.04` | `package-linux-x64` |
| Linux arm64 | `ubuntu-24.04-arm` | `package-linux-arm64` |

GitHub 托管镜像中所需工具与架构参见 [runner 说明](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)及 [Windows 镜像工具清单](https://github.com/actions/runner-images/blob/main/images/windows/Windows2022-Readme.md)。.NET SDK 按 `global.json` 安装并匹配 runner 架构；Windows 镜像提供 Visual Studio 2022，直接通过 CMake 内置归档能力打包 `.zip`。工作流固定引用 Actions 的提交 SHA。

每个平台先检查打包契约，再构建安装包，并运行 ExifTool 元数据测试，随后将安装包和 `.sha256` 上传为保留 14 天的 Actions artifact。全部成功后，独立的 Release 作业检查五个构建产物的附件、重算 SHA-256，并确认远端标签仍指向构建时的同一提交，最后建立草稿。

工作流使用 GitHub 提供的 `GITHUB_TOKEN`；仅 Release 作业请求 `contents: write` 权限，无需个人访问令牌。仓库或组织需要允许这些 Actions 运行及创建 Release。当前工作流未配置云端证书导入；Release 校验固定名称的五个平台安装包及 SHA-256，不推断签名状态。macOS 与 Linux 完整功能及安装流程仍需实机验收，草稿说明会明确标注。

重跑同一个标签时，只允许补齐或更新本工作流为同一提交建立的草稿。已公开的 Release 或其他来源的草稿会拒绝覆盖；若构建失败，先在对应作业日志排查，成功平台的 Actions artifact 仍可用于检查。验收完成后，在 GitHub 手动公开草稿，并决定是否勾选预发布。

辅助发布逻辑可在本地验证，不会调用 GitHub 写入接口：

```sh
python -m unittest discover -s tests/release -v
```

## 模板预览生成

完整应用、发布包和测试准备都依赖 `parergon_template_previews`。普通构建检查 `templates/*/` 下的每套内置模板是否均已包含有效的 `preview.png`（验证 PNG 文件头）：若齐全直接跳过；仅当某个模板缺少或损坏 `preview.png` 时，才使用共享样片注册表自动校验模板并补绘写回对应模板目录的 `preview.png`，随后同步到构建输出目录。

| 配置项 | 默认输入 |
| --- | --- |
| `PARERGON_PREVIEW_SAMPLES` | `assets/samples/samples.json` |

该配置为 `FILEPATH` 缓存选项，相对路径按源码根解析。`samples.json`（版本 `1`）通过 `defaultSample` 与 `samples` 注册共享样片、尺寸、布局参考尺寸与拍摄元数据。生成直接使用这些已登记样图及元数据，无需原始 JPG 或 ExifTool，也不产生额外样图副本。

```sh
cmake --preset debug
cmake --build --preset debug --target parergon_template_previews
```

修改样图、元数据、模板内容、样图分配（`previewSample`）或生成设置后，显式重新绘制全部内置预览，再组装应用：

```sh
cmake --build --preset release --target parergon_template_previews_regenerate
cmake --build --preset release
```

`parergon_template_previews_regenerate` 使用已登记的样图重新绘制所有内置模板的 `templates/<name>/preview.png`，同时保留未改动图片的原有文件内容。生成仅使用随包默认配置，忽略用户 `settings.json`。

部署包含七套格式 `10` 模板定义与各自的 `preview.png` 预览图、以及 `assets/samples/` 共享样片库。唯一生产模板目录是 `templates/`，每套包含自包含的 `template.json` 与 `preview.png`；打包阶段强制校验 `samples.json` 与所有模板的 `preview.png`，拒绝未登记样片及非法路径进入发布清单。格式与手动生成规则见[预览资产](assets.md#模板预览资产)。

## 测试入口与数据条件

```sh
cmake --workflow --preset debug-tests
```

`debug-tests` 使用独立缓存 `build/cmake/debug-tests/` 并启用 `BUILD_TESTING=ON`。需要准备而暂不运行测试时：

```sh
cmake --preset debug-tests
cmake --build --preset debug-tests --target parergon_test_preparation
```

托管测试的 `TRX` 报告位于对应缓存的 `test-results/`。具体编解码、色彩与渲染验证分别见[图像编解码](codecs.md)、[色彩管理](color.md)和[栅格绘制](frame.md)。

照片集成测试需要本地 `tests/TestsPhotos/`，该目录被版本管理忽略，新检出不会自动获得素材。部分原生测试缺少照片时不会注册，部分托管测试会直接读取照片；缺少素材的测试结果不能表示完整照片链路已验证。

大型 `PNG` 测试需显式启用 `WATERMARK_ENABLE_LARGE_PNG_DECODER_TEST=ON`，启用后串行执行，避免并行测试消耗过多内存。

分层预览缓存通过 `PARERGON_PREVIEW_LAYERS=1` 独立启用（默认关闭），性能优化机制、诊断开关与显式性能测试入口见[性能测量](performance.md#复测入口)，照片准备与背景规则见[栅格绘制](frame.md)，alpha、双线程及源表的适用条件见[色彩合成](color.md#合成优化与回退)。

## 当前平台条件

构建结构面向 `Windows`、`Linux` 与 `macOS` 的本机工具链，目前完整运行验证以 `Windows` 为主。另两类主机的完整应用功能仍需各自实机验收。

默认元数据后端使用 `ExifTool 13.59`，应用与相关测试共用部署规则，优先按显式运行时目标选择文件。`Windows x64` 源码保留完整 `third_party/exiftool-13.59/win_x64/`，部署到产物的 `tools/exiftool-13.59/win_x64/` 时保留 `exiftool.exe`、`exiftool_files/` 运行库、全部格式解析模块、`LICENSE` 与 `Licenses_Strawberry_Perl.zip`，并剔除只读提取不使用的文档（`*.pod`、`windows_exiftool.txt`、`README`）、地理反查库（`Geolocation.*`）、多语言翻译（`Lang/`）、写入模块（`Write*.pl`/`Writer.pl`/`HtmlDump.pm`/`TagLookup.pm`）及 Perl 测试框架（`lib/TAP/`、`lib/Test/`）。源码分发仍包含该运行包的 `36` 个 `.dll`，根 `.gitignore` 已提供精确例外。

`macOS` 与 `Linux` 统一从源码 `third_party/exiftool-13.59/win_x64/exiftool_files/` 提取精简后的 `exiftool.pl`、`lib/Image/`（同样剔除文档/地理库/翻译/写入模块）、`lib/File/RandomAccess.pm` 及 `LICENSE`，部署到产物的 `tools/exiftool-13.59/perl/`，由系统 `/usr/bin/perl` 执行；不会部署 Windows Perl 核心模块或二进制扩展。无显示服务的自动预览生成使用 `Avalonia.Headless` 与真实 `Skia` 编解码，不调用 `ExifTool`，不能代替照片元数据及完整应用的实机验收。
