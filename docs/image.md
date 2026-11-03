# 图像模型与整体渲染管线

整理日期：`2026-11-02`。本稿定义应用分层、图像数据与所有权；请求字段见[原生请求约束](render.md)，像素绘制见[栅格绘制](frame.md)。

## 应用分层与依赖方向

| 层或目录 | 职责与依赖边界 |
| --- | --- |
| `app/Views` | 界面组合、声明式绑定和必要的窗口交互，不编排原生渲染 |
| `app/ViewModels` | 可观察状态与命令，通过构造函数接收服务，不直接调用平台接口或原生入口 |
| `app/Services` | 图像导入、元数据、模板编排、资源解析、文件访问及原生互操作 |
| `app/Models` | 与界面框架无关的模型 |
| `native/watermark_core` | 独立 `C++20` 核心，不依赖 `Avalonia` 或 `.NET` |
| `templates/` 与 `assets/` | 模板和共享资源数据，不反向依赖应用代码 |

原生互操作已经实现，`P/Invoke` 位于专用服务适配器，例如 `NativePreviewFrameInterop`、`NativeExportFileInterop` 和 `NativeTextMeasurementService`。构建和部署由[构建指南](building.md)负责。

## 整体管线

```text
源文件
  ├─ 托管元数据读取 → ImageMetadata → 最终文字
  └─ 原生 JPEG/PNG 解码 → DecodedImage

v8 定义 + 能力 → 完整 snapshot / 照片实例覆盖
  → TemplateDefinitionEvaluator（绑定、visibility、样式、资源）
  → ContainerLayoutEngine / ContainerPlacementResolver
  → ContainerNativePlanBuilder → 最终 NativeCompositionPlan
  → ContainerNativeRenderer → Native 背景、照片、装饰、文字与图形绘制
  → 显式输出准备 → JPEG/PNG 编码
```

Gallery 实例物化、Studio 草稿、离线 render 和预览生成共用这条容器管线。托管计划以方向已应用的源尺寸和显式输出 PPI 求最终物理布局，原生不再选择资源、解释模板节点或重算 Stack/Grid。低层 Native 几何/绘制 API 及其专项测试继续保留，模板格式版本与 Native 协议版本相互独立。

## 预览资源与取消

GalleryPhotoSessionViewModel 持有照片集合、元数据、当前源图、胶片带与输出状态；GalleryWorkspaceViewModel 编排实例、候选预览及效果缩略图。选中源图版本未变时复用已加载 LoadedImage，切换模板不重复探测原始照片。源图、代理及 Bitmap 的具体所有权由各自服务/会话持有，不借模板库定义保存。

Gallery、候选试用、照片效果缩略图和 Studio 预览分别捕获照片、实例/草稿修订、上下文与请求代次。新请求取消旧任务，进入同步 Native 的工作可以完成，但迟到结果不能提交到当前 UI；释放时取消工作、解绑订阅并释放图像。字体提示使用成功预览的实际计划，旧结果同样经过取消及代次检查。

ContainerNativeRenderer 将完整计划缩放为显示构图；同一物理语义用于导出，不用代理尺寸重新解释 du/pt。Native proxy/frame、SafeHandle 和 pin 覆盖调用生命周期。照片原图缩略图继续由 ThumbnailCache / ThumbnailScheduler 管理，库卡片只加载登记成品，二者不使用已退役的模板卡片 LRU。

Native 分层基底缓存仍是默认关闭的物理绘制试验，通过 `PARERGON_PREVIEW_LAYERS=1` 启用：每个不可变源代理最多六项、128 MiB 像素，过大单项绕过缓存。键包含最终几何、结构色、背景/模糊/阴影及圆角；文字和图形每次重绘。它不是已退役的 PreviewRenderScheduler，也不等于 UI 透明叠层。当前 v8 显式性能入口与旧代理基线的口径差异见[性能记录](performance.md#复测入口)。

## 像素格式

| `PixelFormat` | 通道数 | 每通道位数 | 每像素字节数 | 透明度 |
| --- | --- | --- | --- | --- |
| `Rgb8` | `3` | `8` | `3` | 无 |
| `Rgba8` | `4` | `8` | `4` | 非预乘透明度 |
| `Rgb16` | `3` | `16` | `6` | 无 |
| `Rgba16` | `4` | `16` | `8` | 非预乘透明度 |

四种格式均为交错排列的处理器内存。`16` 位样本在内存中使用主机字节序，文件编解码器负责与容器字节序转换。`PixelFormat` 只描述存储，不能据此推断 `sRGB` 或其他色彩空间。

## 内存所有权与行跨度

`PixelBuffer` 使用 `std::vector<std::byte>` 拥有像素，支持移动、不支持复制，并显式记录 `width`、`height`、`format` 和字节行跨度 `row_stride`。

行跨度可以包含填充，但不能小于紧密行的大小。行大小与总存储大小的乘法在分配前检查溢出。`row(index)` 返回包括填充在内的整行；算法只处理有效像素，保留无关填充字节。

```text
紧密行字节数 = width × 每像素字节数
row_stride ≥ 紧密行字节数
存储字节数 = row_stride × height
```

`DecodedImage` 拥有 `PixelBuffer`、源容器格式 `source_format`、可选 `ColorProfile` 和 `MetadataBundle`。`EncodedImage` 只拥有输出 `ImageFormat` 与编码字节；原生编码器不拥有输出路径。

编解码与渲染失败通过 `ImageResult` 返回结构化结果。库内部资源使用 `RAII` 管理，第三方库的错误跳转不跨越 `C++` 析构边界，详见[图像编解码](codecs.md)。

## 托管图像快照与交接

`ImageService` 的元数据请求可保留图像内存到源流关闭或 GC 之后。只有精确类型为 `FileStream` / `MemoryStream` 的路径复用本次读取创建的私有缓冲及有效长度；自定义和派生流仍复制，避免其 `CopyTo` 保留目标缓冲并在之后修改。流的当前位置、非 seek 输入、调用者所有权和读失败先后保持原契约。

`IccProfileReader` 的非空结果是独占、非池化的新数组；`ImageService` 通过 internal `EmbeddedIccProfile.FromOwnedBytes` 交接后不得再保留或修改它。公开构造继续防御复制，不接管外部数组。JPEG 片段只在同步稳定输入中借用 offset/length，最终 profile 独立拥有；不能将这一内部交接扩展为借用公开元数据请求，后者的底层数组可能仍被调用方修改。

## 色彩模型

`ColorProfile` 拥有 `RGB ICC` 字节，描述像素样本的解释方式。它独立于像素格式；模型允许缺省，在需要转换、合成或编码时明确按规范 `sRGB` 处理。

解码器保存样本值并解析色彩声明，不进行隐式颜色转换。`ColorTransform` 只转换颜色通道，保留非预乘透明度与行填充。`ColorManagedCompositor` 把双方样本转换到线性 `CIE XYZ` 后合成，再编码回目标色彩配置。

`RasterFrameRenderer` 保持源图像素格式和已有 `ICC` 字节。`prepare_for_jpeg()` 与 `PNG` 交付量化是显式输出步骤，详见[色彩管理](color.md)和[栅格绘制](frame.md)。

## 原生与托管元数据

`MetadataBundle` 是原生的被动扩展点，拥有不透明的 `EXIF`、`IPTC`、`XMP` 字节块。当前 `JPEG` 与 `PNG` 解码不填充或解释这些块，栅格输出也不保留源不透明元数据。

托管 `ImageMetadata` 是独立的类型化模型。数字、枚举、拍摄时间和字符串在格式化前保持原始类型与精度；缺少或不支持的来源返回 `null`，不能根据其他字段猜测相机、镜头、焦距、时间、定位或色彩值。

| 字段组 | 类型化值 |
| --- | --- |
| 相机与镜头 | 厂商、型号字符串 |
| 曝光 | 焦距、等效焦距、光圈、秒数、感光度、补偿及模式枚举 |
| 色彩 | 白平衡与色彩空间枚举 |
| 时间 | 原始拍摄时间、时区偏移、亚秒字符串 |
| 定位 | 纬度、经度、海拔与方向数值 |
| 其他 | 方向、软件、作者和版权 |

`RawTags` 仅用于后端诊断，不作为模板字段；`Warnings` 承载非致命读取问题。`ExifToolMetadataMapper` 只接受已明确语义等价的直接 `EXIF/XMP` 来源，不使用派生或组合标签补全缺失值。

感光度是专门处理的例外：直接 `ISO` 优先，否则由 `SensitivityType` 选取 `StandardOutputSensitivity`、`RecommendedExposureIndex` 或 `ISOSpeed` 中唯一适用值。组合或未知类型返回 `null`。

读取部署与路径边界见[元数据读取](third_party.md#元数据读取的运行边界)；允许绑定的字段和显示格式见[模板元数据](model-contract.md#6-动态内容与可见性)。原生端仅接收已解析的一行 `UTF-8` 文字，不接收 `ExifTool` 标签命名空间。

## 结构几何与安全边界

每个结构侧面是 Border、InfoBar 或 None。Frame Placement 的 span 决定侧栏按照片边界还是跨画布角落分配；Overlay 的参考盒、锚点、offset、尺寸和 clip 独立声明。具体约束以[布局契约](model-contract.md#8-布局与绘制行为)为准，不沿用旧布局“左右必占全画布、上下必按照片宽度”的固定假设。

零厚度边框与 None 的几何可能相同，但模板语义不同。内容撑开和最小宽高比可以扩展画布，视觉单位仍以目标照片长边为基准，不随扩容反复放大。求值、布局预算、溢出与裁切均在进入最终物理绘制前验证。

## 验证索引

| 测试文件或工具 | 验证范围 |
| --- | --- |
| `image_core_tests.cpp` | 格式、维度、行跨度、溢出、移动语义与数据所有权 |
| `layout_resolver_tests.cpp` | 结构侧面、覆盖层锚点、取整、越界和错误引用 |
| `jpeg_decoder_tests.cpp`、`png_decoder_tests.cpp` | 容器输入与规范化输出 |
| `jpeg_encoder_tests.cpp`、`png_encoder_tests.cpp` | 内存编码、参数与回读 |
| `color_management_tests.cpp`、`color_compositor_tests.cpp` | 色彩声明、转换和线性合成 |
| `raster_frame_renderer_tests.cpp`、`info_bar_text_renderer_tests.cpp` | 实际绘制、字形、透明度与输出链路 |

测试位于 `native/watermark_core/tests/`。照片依赖、运行命令和人工审核分别见[构建指南](building.md)、[色彩管理](color.md)和[栅格绘制](frame.md)。

