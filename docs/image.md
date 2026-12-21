# 图像模型与整体渲染管线

整理日期：`2026-12-21`。本文定义应用分层、渲染数据流、像素内存模型与托管/原生元数据边界；请求字段见[原生请求约束](render.md)，像素绘制见[栅格绘制](frame.md)。

## 应用分层与依赖方向

| 层或目录 | 职责与依赖边界 |
| --- | --- |
| `app/Views` | 界面组合、声明式绑定与窗口交互，不编排原生渲染 |
| `app/ViewModels` | 可观察状态与命令，通过构造函数接收服务，不直接调用平台或原生入口 |
| `app/Services` | 图像导入、元数据、模板编排、资源解析、文件访问与 `P/Invoke` 互操作适配器（如 `NativePreviewFrameInterop`、`NativeExportFileInterop`、`NativeTextMeasurementService`） |
| `app/Models` | 与界面框架无关的数据模型 |
| `native/watermark_core` | 独立 `C++20` 核心库，不依赖 `Avalonia` 或 `.NET` |
| `templates/` 与 `assets/` | 模板与共享资源数据，不反向依赖应用代码 |

## 整体管线

```text
源文件
  ├─ 托管元数据读取 → ImageMetadata → 最终文字
  └─ 原生 JPEG/PNG 解码 → DecodedImage

格式 10 模板定义 → 完整 snapshot / 照片实例覆盖
  → TemplateDefinitionEvaluator（绑定、visibility、样式、资源）
  → ContainerLayoutEngine / ContainerPlacementResolver
  → ContainerNativePlanBuilder → 最终 NativeCompositionPlan
  → ContainerNativeRenderer → Native 背景、照片、装饰、文字与图形绘制
  → 显式输出准备 → JPEG/PNG 编码
```

Gallery 实例预览/导出、Studio 样片预览、离线 `render` 与模板预览生成共用这条管线。托管端以应用 EXIF 方向后的源尺寸与显式输出 PPI 求最终物理像素计划，原生端只执行物理绘制与编码。

## 预览资源与取消

`GalleryPhotoSessionViewModel` 持有照片集合、元数据、当前 `LoadedImage` 与导出状态（源图未变时直接复用）；`GalleryWorkspaceViewModel` 编排实例、实时预览与字体提示。主预览、候选试用与 Studio 样片各自捕获照片、修订与请求代次：新请求取消旧任务，进入同步原生调用的工作虽可完成但迟到结果不会提交到界面；释放时按代次解绑并释放 `SafeHandle` 与图像资源。

`ContainerNativeRenderer` 缩放已完成的物理计划供视口显示，不用预览代理尺寸重算 `du`/`pt`；构图裁剪视图通过轻量裸图预览 C ABI（`create_raw_preview_frame_from_proxy`）复用同一代理缓存直出 EXIF 纠偏裸原图，不经过 `LayeredFrameRenderer` 或 JSON 序列化，零基底缓存污染。原生分层基底缓存默认开启（可通过 `PARERGON_PREVIEW_LAYERS=0` 关闭），每不可变源代理最多缓存 6 项或 128 MiB 基底像素，缓存键包含规范化后的 `sourceCrop`（见[性能测量](performance.md)）。

## 像素格式与内存所有权

| `PixelFormat` | 通道 | 位深 | 每像素字节 | 透明度 |
| --- | --- | --- | --- | --- |
| `Rgb8` | 3 | 8 | 3 | 无 |
| `Rgba8` | 4 | 8 | 4 | 非预乘透明度 |
| `Rgb16` | 3 | 16（主机字节序） | 6 | 无 |
| `Rgba16` | 4 | 16（主机字节序） | 8 | 非预乘透明度 |

`PixelBuffer` 使用 `std::vector<std::byte>` 独占像素（仅可移动），记录 `width`、`height`、`format` 与 `row_stride`（满足 `row_stride >= width × 每像素字节数`，分配前校验整数溢出，算法保留填充字节）。`DecodedImage` 拥有 `PixelBuffer`、源格式、可选 `ColorProfile` 与 `MetadataBundle`；`EncodedImage` 仅拥有输出格式与字节；所有错误通过 `ImageResult` 返回（C++ 异常不跨出边界）。

### 托管图像快照与交接

`ImageService` 与 `ImageProbeService` 统一通过 `ImageBinaryHeaderReader` 从当前流位置单遍顺序读取 JPEG/PNG 容器头（魔数、尺寸、EXIF 方向与内嵌 ICC 字节），遇到图像像素数据段（JPEG `SOS` / PNG `IDAT`）即提前停止，不缓冲整文件像素负载。非空 ICC 字节通过内部 `EmbeddedIccProfile.FromOwnedBytes` 独占交接给 `ImageService`（公开构造仍保持防御性复制）。

## 原生与托管元数据

原生 `MetadataBundle` 当前不从解码图像填充也不向输出复制不透明 EXIF/IPTC/XMP 字节块。托管端 `ImageMetadata` 保持字段原始类型与精度，仅从明确语义等价的直接来源映射，不猜测缺失字段：

| 字段组 | 类型化值 |
| --- | --- |
| 相机与镜头 | 厂商、型号字符串 |
| 曝光 | 焦距、等效焦距、光圈、快门秒数、感光度（优先 `ISO`，否则由 `SensitivityType` 唯一选定）、曝光补偿及模式枚举 |
| 色彩 / 时间 / 定位 / 其他 | 白平衡与色彩空间枚举；原始拍摄时间、时区与亚秒；纬度、经度、海拔与方向；方向、软件、作者、版权 |

`ExifTool` 运行边界见[第三方项目](third_party.md#元数据读取的运行边界)，测试入口见[构建指南](building.md#测试入口与数据条件)（核心测试位于 `native/watermark_core/tests/`）。
