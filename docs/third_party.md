# 第三方项目及其作用

整理日期：`2026-10-10`。本稿说明 `third_party/` 中当前接入项目在 `Parergon` 的作用与接入边界。开发工具见[构建指南](building.md)，资产注册见[资产管理](assets.md)。

## 依赖清单

| 项目 | 固定版本与源码目录 | 在应用中的作用 | 接入方式 |
| --- | --- | --- | --- |
| `nlohmann/json` | `3.12.0`；`third_party/json-3.12.0/` | 解析版本化原生 `UTF-8 JSON` 请求 | 仅头文件，链接其接口目标 |
| `libjpeg-turbo` | `3.2.0`；`third_party/libjpeg-turbo-3.2.0/` | `JPEG` 解码和内存编码 | 独立外部构建静态 `libjpeg API` |
| `libpng` | `1.6.58`；`third_party/libpng-1.6.58/` | `PNG` 解码和内存编码、透明度与位深处理 | 本地静态目标，链接仓库的 `zlib` |
| `zlib` | `1.3.2`；`third_party/zlib-1.3.2/` | 为 `libpng` 提供压缩与解压 | 本地静态 `zlibstatic` |
| `Little CMS` | `2.19.1`；`third_party/lcms2-2.19.1/` | `RGB ICC` 校验、色彩转换和线性光合成基础 | 本地静态核心库 |
| `FreeType` | `2.13.3`；`third_party/freetype-2.13.3/` | 字体成员选择、真实度量、灰度字形覆盖率与轮廓样式变换 | 本地静态库，不依赖系统字体引擎 |
| `HarfBuzz` | `14.3.1`；`third_party/harfbuzz-14.3.1/` | 基于已选字体完成 `UTF-8` 塑形、前进量与定位 | 本地静态库，与 `FreeType` 字体协作 |
| `LunaSVG` | `3.5.0`；`third_party/lunasvg-3.5.0/` | 注册 `SVG` 图形栅格化，复用随附 `PlutoVG` 后端 | 本地静态库，关闭示例与系统字体加载 |
| `ExifTool` | `13.59`；`third_party/exiftool-13.59/win_x64/` | 托管层读取照片元数据 | Windows 部署完整运行包；macOS 复用其中纯 Perl 源码，不链接进原生核心 |

此清单描述源码依赖。`Avalonia`、`Semi.Avalonia`、状态管理及依赖注入等托管包通过 `NuGet` 接入，版本由 `Directory.Packages.props` 管理。

## 构建与可复现性

原生依赖由 `native/watermark_core/CMakeLists.txt` 接入，源码路径固定在仓库中，配置和编译输出位于构建缓存的 `third_party/` 下。构建不下载或改写上游源码，不根据系统现有库自动替换版本。

`libjpeg-turbo` 按上游接入要求使用 `ExternalProject_Add()`，仅构建静态 `jpeg-static`。当前关闭 `TurboJPEG`、工具、测试和 `SIMD`，不要求 `NASM`。

`libpng` 使用本地 `ZLIB::ZLIB` 适配，确保链接先创建的 `zlibstatic`。`Little CMS` 仅启用核心静态库，关闭工具、测试、共享库和可选插件。

`FreeType` 与 `HarfBuzz` 关闭当前链路不需要的工具、系统塑形器、平台字体接口及可选依赖。它们仅接收托管端已解析的注册字体，不扫描用户机器上的系统字体。

`LunaSVG` 与随附 `PlutoVG` 使用静态构建，关闭示例及系统字体加载，图形结果不依赖主机字体环境。编解码、字体和图形最终进入原生共享库；产品部署按目标平台复制实际共享库文件。

## 元数据读取的运行边界

默认元数据后端是 `ExifToolImageMetadataSource`。Windows 应用部署完整 `tools/exiftool-13.59/win_x64/`，包括 `exiftool.exe`、`exiftool_files/`、运行库及上游随附材料。macOS 复用该固定版本的 `exiftool.pl`、`lib/Image/`、`lib/File/RandomAccess.pm` 及随附文档和许可证，部署到 `tools/exiftool-13.59/perl/`，通过系统 `/usr/bin/perl` 执行。两者都不搜索 `PATH`，不依赖当前工作目录或命令行外壳。

请求先把照片路径转为绝对路径，再通过 `-@ -` 将 `UTF-8` 参数写入标准输入；标准输出、错误输出与 `filename=UTF8` 也使用相同编码。解析器校验 `SourceFile` 与 `System:FileName` 对应实际请求，拒绝乱码路径产生的伪成功结果。

仅文件输入可读取元数据。匿名 `Stream`、运行包缺失、进程失败、超时或无效结果返回空元数据与警告，不自动回退到 `MetadataExtractor`，也不阻断照片像素管线。

后端只读，不写回源图元数据。直接来源归一化与类型化模型见[图像元数据](image.md#原生与托管元数据)，允许模板字段与文字格式化见[模板元数据](model-contract.md#6-动态内容与可见性)。原生只使用最终文字，不暴露或理解 `ExifTool` 标签命名空间。

Windows 源码和产品分发要保留完整运行包；其中 `36` 个 `.dll` 是当前固定包的运行条件。macOS 仅部署 ExifTool 的纯 Perl 部分，使用系统 Perl 的核心模块，不携带 Windows Perl 模块或二进制扩展。`Linux` 的默认后端部署仍未完成；各平台仍需验证实际照片读取，不能把编译成功当作元数据验收。

## 版本更新与验证

依赖更新需要同时检查源码目录、构建配置、接口行为和资源部署，不能仅替换目录名。针对性验证包括：

- 编解码依赖：四种像素格式、行跨度、错误输入、透明度、字节序与色彩配置回读。
- 色彩依赖：有效和无效色彩配置、线性光合成与真实照片视觉。
- 字体依赖：塑形、墨迹测量、成员与命名实例、合成样式、缺字和裁切。
- 图形依赖：真实尺寸、透明度、着色、自动单色分类与注册图形绘制。
- 元数据运行包：完整部署、中文路径、文件一致性、超时与警告行为。

运行入口见[构建指南](building.md)，具体行为测试由相应领域文档维护。

## 许可证与分发材料

完整依赖声明保留在[仓库第三方声明](../THIRD_PARTY_NOTICES.md)，每个源码目录中的上游许可证与版权材料继续保留。本稿记录接入方式，不替代完整声明。

`ExifTool` 运行包的权威材料位于随附 `exiftool_files/`，包括 `LICENSE` 与 `Licenses_Strawberry_Perl.zip`。`LunaSVG` 及随附组件需保留各自上游材料；字体及派生预览的授权来源见[字体资产](assets.md#字体菜单预览)。
