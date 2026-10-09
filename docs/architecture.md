# 架构边界

## 依赖方向

1. `app/Views` 只负责界面组合与绑定。
2. `app/ViewModels` 负责可观察的界面状态，不直接调用平台 API 或原生入口。
3. `app/Services` 承载业务编排、文件访问和后续的原生互操作适配器，并通过构造函数注入 ViewModel。
4. `app/Models` 保存与 UI 框架无关的数据模型。
5. `native/watermark_core` 是独立的 C++20 库，不依赖 Avalonia 或 .NET。
6. `templates` 与 `assets` 是数据和资源，不反向依赖应用代码。

托管端与原生端之间的首版请求契约、所有权和版本规则见 [native-render-contract.md](native-render-contract.md)。P/Invoke 声明将在 native shared-library 适配阶段封装在 `Services` 的专用适配器中，而不是散落在 View 或 ViewModel。

原生图像核心的数据所有权、像素格式、ICC/元数据承载边界和 codec
接口见 [native-image-core.md](native-image-core.md)。这些数据模型独立于
具体编解码库；Phase 8.3 的 libjpeg-turbo JPEG 解码实现及其边界见
[jpeg-decoder.md](jpeg-decoder.md)，Phase 8.4 的 libpng PNG 解码实现及其
边界见 [png-decoder.md](png-decoder.md)。Phase 8.5 的内存 JPEG/PNG 编码边界
分别见 [jpeg-encoder.md](jpeg-encoder.md) 和 [png-encoder.md](png-encoder.md)。
Phase 8.6.1 的 RGB ICC 校验、PNG 色彩声明解析、颜色转换与输出 profile
嵌入规则，以及 Phase 8.6.2 的线性光色彩管理合成器见
[color-management.md](color-management.md)。

Phase 8.6.3 建立结构意图层：一个 Frame Side 只能是 `Border`、
`InfoBar` 或 `None`；InfoBar 内容与其结构位置分离；并由
`EffectiveTemplateBuilder` 应用稀疏 Runtime Override 而不修改模板 JSON。
独立 C++ `LayoutResolver` 将已合并的模板意图解析为 `ResolvedLayout`
像素几何；它不读 JSON、不创建 PixelBuffer，也不进行色彩或像素渲染。Phase
8.6.5 之后，Template v5/v6 与 Native Contract v8 将结构意图、托管 Grid 和原生
栅格化明确分层：托管端解析 `EffectiveTemplate`、optional/active、Combination、
LogoRegistry 和最终 InfoBar Grid，产生带 final bounds/clip 的 Native Plan；原生端
不再接受或重算 Grid/布局输入，只消费该最终计划。`LayoutResolver` 仍是唯一的
结构像素几何权威，不改变 Side/LayoutResolver。Raster Frame Renderer 已在 Phase
8.6.4 实现：它使用已解析像素几何直接生成保留输入
ICC/像素格式的画布，绘制 Border 和 Structural InfoBar 背景；RGBA 输入使用透明
画布以保留 Alpha，Overlay InfoBar 暂无背景。它不读写文件，JPEG 的白底扁平化与
16→8 转换是单独的显式准备步骤。完整边界与人工验收方式见
[raster-frame-renderer.md](raster-frame-renderer.md)，格式、迁移和布局规则见
[template-contract.md](template-contract.md)。

Phase 8.6.5-C 在 Managed/Application 层将 Windows ExifTool 13.59 作为正式
主 metadata backend。它按绝对 UTF-8 文件路径读取 JPEG/PNG 的 EXIF/XMP，经过
严格的 Direct Source Normalization 生成 typed `ImageMetadata`，再由
`MetadataTextResolver` 形成最终 Text；不会调用 Native、不会写回 metadata，且
不向 `watermark_core` 暴露 ExifTool tag namespace。具体字段与运行时边界见
[exiftool-metadata.md](exiftool-metadata.md)。

Managed `FontRegistry` 从 `assets/fonts/fonts.json` 解析稳定 `fontId` 到绝对
`fontPath`；Native 不扫描资源目录，也不访问系统字体。`InfoBarTextRenderer` 使用
固定版本的 FreeType + HarfBuzz 完成 UTF-8 shaping、真实字体 metrics、灰度 glyph
alpha，并将 sRGB 文本色通过已有 `ColorManagedCompositor` 合成到 RGB/RGBA、8/16-bit
与原 ICC profile 的目标画布。Logo 由 `assets/logos/logos.json` 的 LogoRegistry
解析到真实资源元数据；Native v8 用既有 PNG/JPEG 解码链或 LunaSVG 3.5.0 栅格化
SVG。两者只消费最终 bounds/clip，不改变 Side 或 LayoutResolver。无 GUI/PInvoke 的
`native-review-request` 命令和 Native review executable 用于真实输入的开发验收。

## 构建边界

根目录 `CMakeLists.txt` 是整套应用的统一构建入口。`app/CMakeLists.txt` 与
`native/CMakeLists.txt` 是同级模块：前者由 CMake 调用 .NET SDK 构建 C# 与 Avalonia，
后者使用 CMake 选择的 C/C++ 编译器构建 C++20 核心及原生共享库。CMake 负责依赖
关系、配置和最终组装，不替代 .NET SDK 的 C# 编译器。

`native/watermark_core` 保持独立的原生代码边界，模块内的依赖不反向调用托管构建。
`.csproj` 只定义托管项目、NuGet 依赖和托管资源，不再调用 CMake，也不再复制原生
输出；没有保留旧的递归构建回退路径。根 `parergon` 目标等待两个模块完成，将托管
输出、资源和原生共享库组装到同一最终目录。原生文件通过 CMake 的目标文件路径
定位，保留各主机实际生成的 `.dll`、`.so` 或 `.dylib` 名称。

`debug`、`release` 和 `debug-tests` presets 使用独立的 CMake cache，位于
`build/cmake/<preset>/`。该 cache 下的 `dotnet/` 承载托管中间文件和模块输出；可运行
目录为 `build/debug/` 或 `build/release/`，发布目录为
`build/publish/<configuration>/<rid>/`。配置目录和最终组装目录具有不同职责，
具体目标、工具要求与命令见 [building.md](building.md)。

统一构建面向当前主机的原生编译，不承诺通过改变 .NET RID 完成原生交叉编译。
Windows ExifTool 运行包和本地照片 fixture 仍是现有运行、完整测试的条件；统一
CMake 入口不等于已验证三个操作系统的全部运行能力。

## 资源边界

- 根目录 `assets/` 保存共享素材源文件。`assets/fonts/` 和 `assets/logos/` 会随应用
  输出/发布复制；`fonts.json` 与 `logos.json` 分别是字体和 Logo 物理资源的唯一注册源。
- `app/Assets/` 只保存 Avalonia UI 专属资源。
- `branding/` 保存应用品牌文件；应用项目通过链接方式使用现有 Logo，不复制二进制文件。
- 现有厂商 Logo 通过 `logos.json` 的逻辑 `assetId` 使用；Registry 校验实际文件路径、
  格式与真实 intrinsicSize，模板不保存这些物理资源信息。
