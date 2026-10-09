# 构建与发布

## 构建入口与环境

所有整套应用构建从仓库根目录的 CMake 入口执行。根构建协调同级 `app/` 与
`native/` 模块：C# 和 Avalonia 由 .NET SDK 编译，C/C++ 由 CMake 选择的原生编译器
编译，最终目录由根构建组装。直接调用 `.csproj` 不会构建或部署原生模块。

| 工具 | 要求 |
| --- | --- |
| .NET SDK | .NET 10；`global.json` 指定 `10.0.100`，允许同一 `10.0` SDK 系列的后续 feature band |
| CMake | 3.25 或更高；`CMakePresets.json` 使用 schema 6 |
| Windows 原生工具链 | Visual Studio 2022 或 Build Tools 的 C++ 桌面开发工作负载，支持 C++20 |
| Linux 原生工具链 | 支持 C++20 的 GCC 或 Clang，以及对应构建工具；默认 Unix Makefiles 需要 Make |
| macOS 原生工具链 | Xcode Command Line Tools 与支持 C++20 的 Apple Clang |

Presets 不固定 generator，CMake 使用当前主机的默认生成器。Ninja 是可选项；可以
通过本地命令或用户 preset 选择，例如 `cmake --preset debug -G Ninja`。Windows
使用 Ninja/MSVC 时，应在已初始化 MSVC 工具链的开发者终端中执行。更换生成器时
需要使用新的构建 cache，不能在已有 cache 中切换生成器。

.NET SDK 的实际 Host Architecture 必须与原生工具链目标架构一致，目标操作系统
必须与构建主机一致。CMake 在配置时检查这些条件，使生成器进程能够加载刚编译的
原生 ABI 库；当前不支持跨操作系统或跨架构的构建/预览生成。

首次构建需要通过 .NET SDK 还原 NuGet 包，或已有完整的本地包缓存。原生依赖源码
来自仓库 `third_party/`；其编译输出仍位于 CMake 构建目录。

## 调试与发布配置

以下命令均从仓库根目录执行。普通应用构建默认 `BUILD_TESTING=OFF`。

```sh
cmake --preset debug
cmake --build --preset debug

cmake --preset release
cmake --build --preset release
```

也可以使用 workflow，以一条命令顺序完成配置与构建：

```sh
cmake --workflow --preset debug
cmake --workflow --preset release
```

默认构建目标为 `parergon`，先构建两个模块并生成或验证模板预览，再完成最终应用
组装。输出按配置使用小写目录：

| 输出 | 位置 |
| --- | --- |
| Debug CMake cache、原生中间文件 | `build/cmake/debug/` |
| Release CMake cache、原生中间文件 | `build/cmake/release/` |
| 托管模块输出与中间文件 | 对应 cache 下的 `dotnet/` |
| 托管发布中间文件 | 对应 cache 下的 `dotnet-publish/`，与普通构建隔离 |
| 生成的模板预览批次与成功状态 | 对应 cache 下的 `generated/template-previews/<configuration>/` |
| 最终 Debug 应用 | `build/debug/` |
| 最终 Release 应用 | `build/release/` |
| RID 发布包 | `build/publish/<configuration>/<rid>/` |

最终目录中包含 `Parergon` 程序、原生共享库以及托管项目声明的模板、素材和工具
资源。Windows 可运行 `build/debug/Parergon.exe`；其他主机的 apphost 名称为
`build/debug/Parergon`，实际运行能力仍受本文后面的平台限制约束。

`PARERGON_OUTPUT_ROOT` 可以改变最终输出根目录；默认值为仓库的 `build/`。
它控制最终应用与发布包的位置，CMake cache 和模块中间文件仍使用各 preset 的
构建目录。

## 模板预览自动生成

`parergon`、`parergon_publish` 和完整测试准备都依赖
`parergon_template_previews`。该目标先等待同级托管与原生模块编译完成，在独立的
cache 运行目录中调用 headless 生成器，再将已验证的 PNG 和 `previews.json` 复制
到最终应用、发布包或托管测试输出；注册 manifest 最后复制。仓库
`assets/template-previews/` 中的源 PNG、master 和 manifest 不会被构建修改。

生成批次位于各 cache 的
`generated/template-previews/<configuration>/<input-sha>-<nonce>/`，每个批次保持
不可变。生成器运行目录位于 `preview-runner/<configuration>/<input-sha>-<nonce>/`，
包含当前托管运行依赖、原生共享库及源码字体/Logo/图标，避免旧托管输出的资源
副本参与生成。master 不会复制到最终应用或发布包。

每次请求都会按排序后的输入相对路径和文件内容计算 SHA-256，覆盖模板 JSON
集合、master、source manifest 的 metadata、全部字体/Logo/图标、生成脚本，以及
已编译的托管生成器运行依赖和原生 ABI 库；master 文件名也纳入指纹。输入指纹
相同，且 manifest 与其全部 PNG 的聚合内容 SHA-256 和成功状态一致时，校验
manifest 版本、条目唯一性、key 格式及 PNG 头/尺寸后，跳过渲染及运行目录复制。
输入变化或输出损坏时会生成新的批次，当前六个父模板一起重新渲染。新的 C# 生成
过程负责验证完整 source 快照与当前模板批次。

新批次完成后会再次核对输入指纹和输出完整性，全部成功才写入 `state.json`。
状态提交前的生成、输入或输出校验失败会使构建返回非零，保留上次成功状态和批次，
并中止最终预览部署。状态在进程锁内写入；状态写入失败或中断可能使状态文件失效，
下次构建会拒绝该不完整状态并重新生成。旧批次保持原样；cache 不会自动删除，可
继续用于诊断。

默认输入由两个 CMake `FILEPATH` cache 选项指定：

| 选项 | 默认值 |
| --- | --- |
| `PARERGON_TEMPLATE_PREVIEW_SOURCE` | `assets/template-previews/_DSC6697.png` |
| `PARERGON_TEMPLATE_PREVIEW_SOURCE_MANIFEST` | `assets/template-previews/previews.json` |

默认路径相对于源码根解析。生成器使用 source manifest 中的 metadata 快照，验证
`version: 1`、master 文件名、SHA-256 和解码尺寸，再进行渲染；这个流程不启动
ExifTool。CLI 以 `Avalonia.Headless` 和真实 Skia bitmap codec 工作，不需要桌面显示
服务，但仍需要编译好的原生库和对应 Skia runtime。

更换 master 时必须同时提供匹配的完整 source manifest。它保持现有 `version`、
`source` 和 `previews` 结构，`source` 保留文件名、SHA-256、尺寸及有效的相机/镜头、
曝光和拍摄时间 metadata。只更换照片或提供不匹配的快照会使构建失败，防止错误
照片进入预览。代入当前主机的绝对路径，例如：

```sh
cmake --preset debug -DPARERGON_TEMPLATE_PREVIEW_SOURCE="<absolute-master-path>" -DPARERGON_TEMPLATE_PREVIEW_SOURCE_MANIFEST="<matching-source-manifest>"
cmake --build --preset debug --target parergon_template_previews
```

单独调用该目标只更新 cache 批次；使用 `parergon` 或 `parergon_publish` 将其组装
到产品目录。注册格式、手动 CLI 与运行时 fallback 见
[template-thumbnails.md](template-thumbnails.md)。

## 单模块与 RID 发布

| CMake 目标 | 职责 |
| --- | --- |
| `parergon` | 默认 ALL 目标，构建两模块并组装完整应用 |
| `parergon_native` | 构建原生模块 |
| `parergon_managed` | 由 .NET SDK 构建托管应用模块 |
| `parergon_template_previews` | 等待托管与原生模块完成，生成或验证当前模板预览批次 |
| `parergon_publish` | 发布托管应用并组装相同主机的原生共享库与资源 |
| `parergon_tests_build` | 在启用测试时编译托管测试模块及其托管应用依赖 |
| `parergon_test` | 在启用测试时先构建、组装依赖，再通过 CTest 运行注册测试 |

例如，只构建某个模块或生成发布包：

```sh
cmake --build --preset debug --target parergon_native
cmake --build --preset debug --target parergon_managed
cmake --build --preset release --target parergon_publish
```

发布也可以使用 `cmake --workflow --preset publish-release`，一次完成配置与发布。

单模块目标用于开发验证；运行整套应用需要 `parergon` 完成最终组装。发布所需的
`PARERGON_RUNTIME_IDENTIFIER` 默认从原生主机系统与架构推导，例如 `win-x64`、
`linux-x64` 或 `osx-arm64`。`PARERGON_SELF_CONTAINED` 默认 `OFF`，发布包需要匹配
的 .NET 10 runtime；启用后由 .NET SDK 生成 self-contained 托管发布输出：

```sh
cmake --preset release -DPARERGON_SELF_CONTAINED=ON
cmake --build --preset release --target parergon_publish
```

托管发布中间输出保存在该 cache 的
`managed-publish/<configuration>/<rid>/`，最终发布包位于
`build/publish/release/<rid>/`。改变 RID 只改变 .NET 发布参数，不会自动改变 C/C++
工具链、原生依赖或 ExifTool 包；当前入口按主机原生编译设计，不承诺交叉编译。

## 测试

`debug-tests` 使用独立 cache `build/cmake/debug-tests/`，启用 `BUILD_TESTING=ON`，
构建目标为 `parergon_test`。推荐通过 workflow 完成配置、构建依赖和测试：

```sh
cmake --workflow --preset debug-tests
```

需要分步执行时：

```sh
cmake --preset debug-tests
cmake --build --preset debug-tests
```

`parergon_test` 先完成原生、托管、生成的模板预览和测试输出的构建及部署，然后由
CTest 执行注册的
原生与托管测试。只需准备全部测试产物而暂不运行时，可以使用
`cmake --build --preset debug-tests --target parergon_test_preparation`。只编译托管
测试模块则使用 `parergon_tests_build`。托管测试的 TRX 报告写入该 cache 的
`test-results/`。普通 `debug`、
`release` cache 默认不开启测试，不注册这些测试入口。

## 当前平台与数据条件

构建结构使用当前主机的原生编译器和实际共享库目标文件，面向 Windows、Linux 与
macOS 的主机原生构建。当前可在 Windows 现场验证；未完成另外两个操作系统的
完整验证，不能据此宣称三平台全部运行功能已受支持。

现有 metadata backend 默认使用 Windows ExifTool 13.59，查找
`tools/exiftool-13.59/win_x64/exiftool.exe`。Windows 运行与相关测试需要同版本的
完整 `exiftool.exe`、`exiftool_files/` 及其中的 runtime DLL；仅有入口 EXE 不足以
形成完整运行包。Linux/macOS 的 ExifTool 部署与默认 backend 尚需适配，CMake
构建成功不会消除这项限制。

源码分发必须包含该固定版本运行包中的 36 个 DLL。根 `.gitignore` 为
`third_party/exiftool-13.59/win_x64/` 下的 DLL 提供精确例外；分发源码前应确保
这些 runtime 库已实际纳入版本管理，不能只保留 EXE 和文本支持文件。

完整照片相关测试还需要本地 `tests/TestsPhotos/` fixture。该目录被 Git 忽略，
新的 checkout 不会自动得到照片；应准备项目使用的原始 fixture，再运行完整测试。
部分原生 JPEG/PNG 测试在配置时因缺少照片而跳过，部分托管集成测试直接读取这些
照片，因此缺少 fixture 时不能将测试入口的执行结果视为完整验证。大型 PNG 压力
测试还受原生模块自己的显式开关控制。
