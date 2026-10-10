# 构建、调试与发布

整理日期：`2026-10-10`。本目录按主题组织项目文档。图像与架构见[图像核心](image.md)，资源部署见[资产管理](assets.md)，依赖接入见[第三方项目](third_party.md)。

## 阅读入口

| 主题 | 文档 |
| --- | --- |
| 图像数据与整体管线 | [图像核心](image.md) |
| 最终布局、文字与图形参数 | [原生请求约束](render.md) |
| 色彩声明、转换与合成 | [色彩管理](color.md) |
| 实际绘制、交付与审核 | [栅格绘制](frame.md) |
| 图像输入与输出 | [图像编解码](codecs.md) |
| 模板、编辑、存储与缩略图 | [模板系统](template.md) |
| 依赖项目与元数据后端 | [第三方项目](third_party.md) |
| 字体、图标、品牌图形与预览 | [资产管理](assets.md) |
| 界面布局、组件与交互规范 | [界面开发](UI_Dev.md) |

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

预设不指定生成器，使用主机默认值。`Ninja` 可选；在 `Windows` 上使用 `Ninja` 与 `MSVC` 时，应先初始化开发者终端。生成器变化需要独立构建缓存，不能在已有缓存中直接切换。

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
| `parergon_template_previews` | 生成或验证预览资产批次 |
| `parergon_publish` | 发布托管应用并组装当前主机的原生库与资源 |
| `parergon_tests_build` | 在启用测试时编译托管测试 |
| `parergon_test_preparation` | 构建并部署测试需要的全部产物 |
| `parergon_test` | 准备依赖后通过 `CTest` 运行注册测试 |

## 调试与发布构建

以下命令均在仓库根目录执行。普通 `debug` 与 `release` 预设默认使用 `BUILD_TESTING=OFF`。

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
| 模板预览成功批次 | 对应缓存下的 `generated/template-previews/<configuration>/` |
| 完整调试应用 | `build/debug/` |
| 完整发布配置应用 | `build/release/` |
| 发布包 | `build/publish/<configuration>/<rid>/` |

`configuration` 在目录中使用小写。`PARERGON_OUTPUT_ROOT` 可替换最终应用与发布包的输出根目录；各预设的构建缓存不随之改变。原生共享库按实际目标路径部署，保留主机生成的 `.dll`、`.so` 或 `.dylib` 名称。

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

## 模板预览生成

完整应用、发布包和测试准备都依赖 `parergon_template_previews`。生成器在独立缓存运行目录中使用当前托管依赖、原生库及源码资产，成功后复制经过验证的图片，最后复制 `previews.json`。构建不会改写源码预览资产，也不会把母版照片部署到产品目录。

| 配置项 | 默认输入 |
| --- | --- |
| `PARERGON_TEMPLATE_PREVIEW_SOURCE` | `assets/template-previews/_DSC6697.png` |
| `PARERGON_TEMPLATE_PREVIEW_SOURCE_MANIFEST` | `assets/template-previews/previews.json` |

两项均为 `FILEPATH` 缓存选项，默认路径相对源码根解析。替换母版时必须同时提供文件名、哈希、尺寸和元数据匹配的来源清单。

```sh
cmake --preset debug -DPARERGON_TEMPLATE_PREVIEW_SOURCE="<母版绝对路径>" -DPARERGON_TEMPLATE_PREVIEW_SOURCE_MANIFEST="<匹配清单绝对路径>"
cmake --build --preset debug --target parergon_template_previews
```

单独构建预览目标只更新缓存批次；使用 `parergon` 或 `parergon_publish` 才会部署到最终目录。指纹、失败提交和注册格式统一见[预览资产](assets.md#模板预览资产)。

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

## 当前平台条件

构建结构面向 `Windows`、`Linux` 与 `macOS` 的本机工具链，目前完整运行验证以 `Windows` 为主。另两类主机的完整应用功能尚未验收。

默认元数据后端使用 `Windows x64` 的 `ExifTool 13.59`。运行及相关测试需要完整 `tools/exiftool-13.59/win_x64/`，包含 `exiftool.exe`、`exiftool_files/` 与其中运行库；入口程序单独存在不足以运行。源码分发也要包含该运行包的 `36` 个 `.dll`，根 `.gitignore` 已提供精确例外。

`Linux` 与 `macOS` 的默认元数据后端部署仍需适配。无显示服务的自动预览生成使用 `Avalonia.Headless` 与真实 `Skia` 编解码，不调用 `ExifTool`，但这不等于两个平台的完整应用已验证。
