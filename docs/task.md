# Gallery 按比例裁剪、批量构图审阅与成片对称补白开发计划

创建日期：`2026-12-15`  
修订状态：`v3（已完成全仓跨层源码、双预览管线、几何不变量与自动化棘轮契约交叉评审校准，待进入编码实现）`  
基线提交：`e90f6dc6`（`main`）  
关联文档：[图像模型与渲染管线](image.md)、[原生请求约束](render.md)、[栅格绘制](frame.md)、[模型契约](model-contract.md)、[性能测量](performance.md)、[界面开发规范](UI_Dev.md)、[内置模板集合](../templates/README.md)

---

## 1. 背景与现状架构核查

当前 Parergon 的模板求值、预览渲染与无损导出均以**照片应用 EXIF 方向后的原始完整比例**计算。随着批量导入与多画幅出图（如 `16:9`、`4:3`、`1:1`、`4:5` 等，且竖拍照片自动对调为 `9:16`、`3:4`）成为高频诉求，需在现有分层架构上系统性引入**照片级按比例裁剪**与**可选的成片画布对称补白**。

### 1.1 现有架构的天然优势

- **布局尺度高度解耦**：模板长度、字号、相对长度与 `FitsText` 溢出适配全部围绕 `1000 du = 目标照片长边` 求值，核查 `TemplateDefinitionEvaluator` 全仓仅依赖 `PixelsPerDu`、`PhotoSizeDu` 与 `ResolveFontSizeDu`，不依赖 `OrientedSourceSize`，模板定义格式（`formatVersion = 10`）无需变更。
- **渲染分层清晰**：托管端只产生物理像素计划，原生 C++20 引擎只执行像素绘制与色彩管理编码，且已具备多档完整源图代理缓存、视口 ROI 与默认开启的 `LayeredFrameRenderer` 分层基底缓存。
- **导出无旧 EXIF 残留风险**：原生 JPEG/PNG 编码器从零生成流、仅写实际画布宽高与 ICC 配置，不复制旧 EXIF 块，导出裁剪成片天然不存在旧 `Orientation` / 旧尺寸残留问题。
- **输出上下文构造点集中**：全仓 `ContainerOutputContext` 共 6 处构造入口，与本次裁剪/导出直接相关的为 **4 处**：`GalleryTemplateRenderService.cs`、`TemplatePreviewService.cs`、`TemplateFileRenderService.cs` 以及 **`GalleryWorkspaceViewModel.Inspector.cs`（`CaptureInspectorOutputContext()`，供右栏 `pt ↔ du` 字号换算）**。

### 1.2 当前代码中的 5 类强假设耦合点（须显式解耦）

全仓核查确认，以下 5 类位置存在“目标照片 === 完整源图”或交互层强假设：

1. **托管输出上下文与检查器换算**：
   - `app/Models/Rendering/Containers/ContainerOutputContext.cs`：构造函数通过 `CanRoundUniformScale(orientedSourceSize, targetPhotoSize)` 强制拒绝与完整源图比例不同的 `targetPhotoSize`；
   - `app/ViewModels/Gallery/GalleryWorkspaceViewModel.Inspector.cs`：`CaptureInspectorOutputContext()`（L141–L160）硬编码用 `photo.NormalizedPixelSize` 构造上下文，裁剪后若不改用裁后尺寸并刷新卡片，右栏 `pt` 字号显示与输入换算会错位。
2. **托管投影与代理清晰度**：
   - `app/Services/Rendering/ContainerPreviewPlanProjector.cs`：`ProjectFullCanvas`（L49–L67）用未裁剪代理的 `sourceSize` 宽高比推算 `photoWidth / photoHeight`；
   - `app/Services/Native/ContainerNativeRenderer.cs`：`SelectProxyLevel` 未计入裁剪缩小因子与外装裱补白后照片占比，深度裁剪时预览发糊；
   - `app/Services/Rendering/TemplateAutomaticForegroundResolver.cs`：`PhotoBase(plan)`（L140–L156）构造 `new NativePhotoPlan(0)` 时未透传裁剪框，会导致 `autoContrast` 采样到被裁掉的区域。
3. **原生 JSON 解析与栅格渲染校验/采样**：
   - `native/watermark_core/src/native_render_request.cpp`：`parse_render_viewport`（L1567–L1579）与 `parse_resolved_layout`（L1648–L1662）在解析阶段即硬编码拿完整 `source_image_size` 做 1px 比例校验；
   - `native/watermark_core/src/raster_frame_renderer.cpp`：`validate_render_input`（L448–L461、L495–L510）同样按整图做 1px 校验，且代理图整数取整误差在高倍放大时会击穿硬编码 `1.0px` 阈值；
   - 同文件内 `copy_opaque_source`、`prepare_same_size_rounded_rgb_photo`（L889–L899）、`opaque_photo_interior`（L1323–L1326）、`fill_sampled_background`、`render_viewport_image_background`（含 4 条独立 Cover 分支）、`prepare_photo_layer`、`render_viewport_photo` 均假设读取整张 `source`，且双线性/Cover 采样夹紧到 `[0, src_size - 1]`，裁剪后若不夹紧到裁剪区间会向边缘渗色。
4. **原生分层缓存与缩略图缓存**：
   - `native/watermark_core/src/layered_frame_renderer.cpp`（默认已开启）的 `base_key`（L60–L106）及 `BlurredBackgroundWorkCache`（`raster_frame_renderer.cpp` L2787–L2828）未包含裁剪区域，修改裁剪框或滑移底片会错误命中旧缓存；
   - `native/watermark_core/src/thumbnail_api.cpp`（L463–L488）对长边 `>= 256` 的 JPEG EXIF IFD1 嵌入缩略图直接复用，若嵌入图与主图纵横比不一致（如 4:3 letterbox 内嵌图），胶片条按归一化 `Crop.Region` 映射会偏移。
5. **Gallery 状态并发与桌面交互陷阱**：
   - `GalleryWorkspaceViewModel.Preview.cs` 的 `sameContent`（L45–L53）与 `clearBitmap: true`（闪白风险）、`GalleryWorkspaceViewModel.cs`（L412 `ApplyCapturedToPhotosAsync` 漏走 `Input(...)`）及 5 处异步陈旧检查均未覆盖 `Crop`；
   - `MainWindow.axaml.cs`（L383–L403）对所有未消费的左键按下触发整窗拖拽 `BeginMoveDrag`，裁剪控件与 `Alt+拖拽` 必须消费 `PointerPressed`；
   - `GalleryView.axaml` 的 `PreviewViewport` 开启了 `ClipToBounds="True"`，贴边裁剪框手柄会被裁切；`Gallery.axaml`（L5–L7）对 `.gallery-workspace TextBlock` 强制左对齐；单键快捷键与输入框/列表/滑块存在焦点冲突。

### 1.3 七套内置模板与成片比例的关系核查

按 `1000 du` 规则核查 `templates/*/template.json`：

- **`Overlay Frame`**：无外框，全部水印通过 `overlays` 叠加在照片内，对任意裁剪比例 **100% 保持原比例**；
- **`Minimal`**：四侧等宽 `20 du`，仅 `1:1` 照片成片仍为 `1:1`，非 `1:1` 比例会向 `1:1` 收缩；
- **`Classic Camera` / `Blur Frame` / `Card Frame` / `Travel Journal`**：四侧边框（`16–20 du`）叠加底部信息栏（`64–80 du`），成片必然比照片裁剪比例更高，且全部带 `photoCornerRadius`（`4–12 du`）；
- **`Impression Frame`**：`top/bottom = 58 du`、`right = 70 du`、`left = content(min: 280)`、`photoCornerRadius = 20 du` 且声明 `canvas.minimumAspectRatio = 1.05`（`widthExpansionSide = left`）。该单侧加宽机制将竖图自然扩展为横向卡片；且 Studio 自定义模板允许任意正有限 `minimumAspectRatio`（如 `0.75`、`1.0`、`1.05`、`1.5`）。

---

## 2. 已锁定的核心设计决策

以下决策已评审并拍板确认，所有批次开发须严格遵守：

### 2.1 归属边界、契约破坏性升级（`Contract v12`）与轻量裸图 ABI

- **照片级归属（零模板侵入）**：裁剪与成片补白配置归属为 Gallery 照片级编辑状态（`PhotoCropSpec`，与 `ImageMetadataOverride` 并列并随 `GalleryPhotoRenderInput` 传入渲染与导出管线），**不修改模板 `formatVersion = 10` 或 `TemplateSnapshot.contentHash`**，不破坏任何已发布模板或用户资产。
- **渲染契约破坏性升级至 `ContractVersion = 12`**：
  - `NativeRenderContract` 为同包编译发布的托管/原生内部传输协议（不作为用户数据持久化），采用**彻底收口升级**，消除多版本组合漏洞：
    - 原生端 `k_render_contract_version = 12`，`is_supported_render_contract_version(v)` **仅接受 `12`**，移除 `k_legacy_render_contract_version` 及 `native_render_request.cpp` 中全部 `v7–v11` 历史分叉判断；
    - 托管端 `NativeRenderContract.Version = 12`，预览与导出统一使用 `v12`；将分散的 `EnsureNativeContract(9)` / `EnsureTemplateNativeContract(10)` / `EnsureViewportNativeContract(11)` 合并为**单一守卫 `EnsureNativeContract()`（强校验 `version == 12`）**；
    - `NativePhotoPlan` 新增**可选**字段 `sourceCrop`（归一化浮点矩形 `x, y, width, height ∈ [0, 1]`）；无裁剪时不序列化（`JsonIgnoreCondition.WhenWritingNull`），原生端遇缺省直接走零开销整图快路径；注意导出请求 JSON 顶层 `input.pixelSize` **必须继续填写未裁剪的 `OrientedSourceSize`**（原生 `export_rendered_file` 强校验解码正置后的完整源图尺寸与 `input.pixel_size` 一致，再结合 `photo.sourceCrop` 校验裁剪布局比例）。
- **专用轻量裸图预览 C ABI（用于构图裁剪大画布）**：
  - 在 `preview_frame_api.h/.cpp` 新增 `create_raw_preview_frame_from_proxy`（基于已有 `PreviewProxyHandle` 与可选 `target_long_edge`）：当 `target_long_edge > 0` 且小于代理长边时，先复用同文件 `resolve_proxy_size` + 双线性 `resize_source`（`O(W_target × H_target)` 采样）缩至目标尺寸，再走 `publish_decoded_frame` 完成源 ICC → sRGB BGRA8 转换（否则零拷贝直接调用 `publish_decoded_frame`）；
  - 避免通过 `RenderPreviewCore` 渲染无水印纯图带来的 4 个隐患：污染 6 槽位 `LayeredFrameRenderer` 基底缓存、无谓的 JSON 与 LCMS 刷白、透明 PNG 的 CIE XYZ 往返掉速，以及复用 `Original` 高档全尺寸代理（如 61MP）时触发全图单线程重采样或全图 LCMS 转换卡顿。

### 2.2 统一画幅比例体系与竖版自动对调规则

照片裁剪与成片画布补白共享同一套规范比例模型：

- **判定基准**：一律以**应用 EXIF Orientation 之后**的视觉尺寸 `OrientedSourceSize`（`NormalizedPixelSize`）判定横竖，绝不使用编码宽高 `EncodedPixelSize`。
- **规范比例预设（无方向 `(LongPart, ShortPart)`）**：
  - `Original`（原比例，默认）
  - `16:9`、`4:3`、`3:2`、`5:4`（覆盖 `4:5`）、`1:1`、`2.39:1`
- **方向策略（`CropOrientationMode`）**：
  - `Auto`（默认）：`W > H`（横图）应用 `Long : Short`（如 `16:9`）；`H > W`（竖图）自动对调为 `Short : Long`（如 `9:16`）；`W == H`（正方形原图）默认采用 `Long : Short`，并允许一键翻转。
  - `Landscape`（强制横版）：允许将竖拍图硬裁为横版比例。
  - `Portrait`（强制竖版）：允许将横拍图硬裁为竖版比例。
- **防误触比例锁定铁律**：遵循 Lightroom / Photoshop 行业惯例，选定固定比例（含 `Original` 二次缩放）时，拖动裁剪框四角或边框**严格保持锁定比例，绝不隐式打破比例**（首期不含自由破比例拉伸）。
- **独立支持“原比例 + 成片补白”**：当 `Preset == Original` 且未做局部缩小（`sourceCrop == null`）时，依然允许用户单独开启 `CanvasPadMode == FollowPhotoCrop`，将套用外框后的成片对称补白回原图比例（例如 `3:2` 原图套 `Classic Camera` 后补回精确 `3:2`）。

### 2.3 归一化裁剪框、无损像素导出与代理复用

- **数据模型（严守 `ArchitectureDependencyGuardTests` IL 分层棘轮）**：
  - `NormalizedCropRect(double X, double Y, double Width, double Height)`，严格约束 `0 <= X < 1`、`0 <= Y < 1`、`Width > 0`、`Height > 0`、`X + Width <= 1`、`Y + Height <= 1`，最小边长约束为至少占原图 `10%` 且映射后物理像素 `>= 1×1`（UI 拖框下限建议 `>= 64px` 或原图短边 `10%` 两者取小，兼容极小测试图）。
  - `PhotoCropSpec(CropAspectPreset Preset, CropOrientationMode Orientation, NormalizedCropRect Region, CropReviewState ReviewState, CanvasAspectPadMode CanvasPadMode)`。
  - 分层硬约束：`app/Models/Rendering/` 与 `app/Services/Rendering/PhotoCropGeometry` **严禁出现任何 `Avalonia.*` 类型引用**（像素矩形映射须使用纯领域值类型如 `RasterPixelRect`），且 `Models` 层严禁反向调用 `Services` 层。
- **无损像素裁切与 C#/C++ 舍入对齐**：
  - 托管端将 `Region` 按统一舍入规则（`MidpointRounding.AwayFromZero`，与 C++ `std::round` 一致）映射为 `OrientedSourceSize` 上的精确整数像素矩形 `(x0, y0, W_crop, H_crop)`，设 `TargetPhotoSize = (W_crop, H_crop)`，并将下发给原生的 `sourceCrop` 量化为精确像素比 `(x0/W, y0/H, W_crop/W, H_crop/H)`，彻底消除奇数尺寸下托管/原生 1px 取整分裂。
  - 导出时原生端直接对全分辨率解码源图执行 1:1 像素裁切（全面覆盖 **无圆角 RGB 跳过中间层逐行直拷**、**带圆角 RGB 1:1 裁剪快路径**、**无圆角 RGBA 1:1 按行直提免浮点往返** 及 **带圆角 RGBA 1:1 子矩形直提 + 四角窗口 `alpha` 乘圆角 `coverage` 快路径**），不做多余重采样；渲染与裁剪管线全程保留 8/16-bit 精度与 ICC，落盘编码沿用现行交付策略（JPEG 为 RGB8 + ICC，PNG 沿用现行 `default-8bit` Bayer 抖动 + ICC）。
- **完整源图代理零失效**：`ContainerNativeRenderer.ProxyCacheKey` **不纳入 `sourceCrop`**，完整源图代理只需解码缓存一次；拖动裁剪框、切换比例、在裁剪态与成片态之间切换均直接复用已有代理。
- **深度裁剪清晰度补偿（精确等效公式）**：
  - `ContainerNativeRenderer.SelectProxyLevel` 在 FullCanvas（先按 `scale = maximumLongEdge / canvasLongEdge` 缩放 `imageBounds` 得到照片实际显示像素 `(reqPhotoW, reqPhotoH)`）与 Viewport 双路径统一使用精确等效源图长边需求：
    $$\text{effectiveReqLong} = \min\!\left(\text{sourceLongEdge},\;\left\lceil \text{sourceLongEdge} \cdot \max\!\left(\frac{\text{reqPhotoW}}{\text{sourceW} \cdot \text{cropW}},\;\frac{\text{reqPhotoH}}{\text{sourceH} \cdot \text{cropH}}\right) \right\rceil\right)$$
  - 既保证深度裁剪不发糊，又避免异向裁剪（如 `3:2` 横图裁 `9:16`）按单一最小轴粗算导致代理档位虚高 78%。

### 2.4 管线顺序、补白二选一策略与 128MP 画布预算

整体画布构建严格遵循四步单向管线：
> **`{原图} → {裁切/不裁切} → {添加模板 (InnerCanvas)} → {模板补白 OR 成片补白}`**

1. **添加模板（严守全部 `thickness` 与排版约束）**：
   - `ContainerPlacementResolver` 正常按 `TargetPhotoSize` 与 `1000 du` 测量四侧 `border` / `infoBar` 与 `overlays`，得到 `InnerCanvas`；所有内置边框与信息栏厚度、内部排版距离与 `FitsText` 溢出判定**一像素不被篡改**，绝不把外装裱补白塞进任何一条边。
2. **模板补白与成片补白严格二选一（模板补白优先）**：
   - 先判定模板是否声明了 `canvas.minimumAspectRatio` 且本次 `InnerCanvas` 确实窄于该阈值（实际触发了模板自带的 `widthExpansionSide` 单侧信息栏加宽，例如 `Impression Frame` 遇到 `4:5` / `9:16` 竖图）：
     - **若触发模板补白**：执行模板补白，**后续成片对称补白自动让位不生效**（彻底杜绝二次补白、保护 `Impression Frame` 横卡基因与像素面积）；布局结果记录 `CanvasPaddingAppliedSource.TemplateMinimumAspect` 与实际 `AppliedTemplateMinimumAspectRatio`。
     - **若未触发模板补白**（其余 6 套无 `minimumAspectRatio` 的模板，或 `Impression Frame` 遇到 `3:2` / `16:9` / `1:1` 等本身已满足 `>= 1.05` 的画面），且用户开启了 `CanvasPadMode == FollowPhotoCrop`：执行**外装裱对称补白**，记录 `CanvasPaddingAppliedSource.OuterMatSymmetric`。
   - **动态状态提示（零写死文本）**：当发生“模板补白触发导致成片补白让位”时，UI 依据实际生效的 `AppliedTemplateMinimumAspectRatio` 与最终画布方向（`W > H` 横向 / `W < H` 纵向 / `W == H` 方形）动态格式化提示（例：`当前模板已启用横向构图补白（≥1.05），成片比例补白已自动让位`；若自定义模板设为 `0.75` 且补完为竖图则自动变为`纵向`与`≥0.75`；若未触发则自动隐藏）。
3. **外装裱对称补白零树重写实现**：
   - 以 `InnerCanvas` 的整数像素尺寸与目标比例 $R_{\text{target}}$ 对比：偏窄则扩宽 `finalW = ceil(H × R_target)` 左右对称平分 `(padLeftPx, padRightPx)`；偏宽则扩高 `finalH = ceil(W / R_target)` 上下对称平分 `(padTopPx, padBottomPx)`。
   - **关键实现约束（双矩形原点分离不变量）**：在 `ContainerPlacementResolver` 调用 `Arrange(...)` **之前**即算出 `(padLeftPx, padTopPx)` 与 `(padLeftDu, padTopDu)`：
     - 构造平移后的 `innerCanvas(padLeftDu, padTopDu, innerW, innerH)`：用于四侧放置（注意 `Span == Canvas` 的左右侧栏高度对齐 `innerCanvas.Height`，绝不伸入上下外补白区）以及 `reference = Canvas` 的 Overlay 锚定（留在模板原框内，不飘向远角），一次性调用 `_engine.Arrange(...)` 自动生成全部 `Bounds`、`Clip`、`ContentBounds`、`VisibleBounds`、`Separators` 与嵌套 `Children`；
     - 构造原点恒为 `(0, 0)` 的 `outerCanvas(0, 0, finalW / k, finalH / k)` 作为 `ContainerCompositionLayout.Canvas` 返回（严格满足下游 `ProjectViewport`、`GalleryView.ObjectLocations` 与 `TemplateAutomaticForegroundResolver` 的 `(0, 0)` 原点假设），并在 `ContainerCompositionLayout` 显式携带整数像素偏移 `(OuterPadLeftPx, OuterPadTopPx)`，使 `ContainerNativePlanBuilder` 计算 `photoPixels` 时彻底避免 `(leftDu + padLeftPx / k) * k` 经 `Math.Floor` 浮点回转少 1px。
4. **模糊背景零断层**：
   - 原生渲染器在 `render_base` 中基于最终 `layout.canvas_size` 一次性 `cover` 放大裁剪后源图并做全画布可分离高斯模糊，原边框与外装裱补白属于同一块连续画布，**100% 无拼缝、无断层**。
5. **画布预算上调至 `128MP` 与单边守卫**：
   - 将 `TemplatePreviewService.ValidateBudget` 的画布像素预算从 `64_000_000` 适度上调至 **`128_000_000`（128MP）**，以覆盖主流 45–61MP 全画幅相机加框及补白、100MP 中画幅常规加框（预览走视口投影，内存与性能零退化；导出串行逐张执行，8-bit 峰值约 `~1GB`、16-bit 约 `~2.5GB`）；
   - 新增单边像素硬守卫 **`<= 32,768 px`**（早于 libjpeg-turbo 65,500 硬上限拦阻极端超宽全景）；
   - 在公共异常格式化出口统一将 `outputContext.canvas.budget` 的 `ContainerLayoutException` 转译为清晰的中文可操作建议提示（覆盖预览渲染、切模板、Studio 应用回图库、裁剪/补白命令与导出），并在开启补白时于检查器并列展示裁后照片尺寸与最终成片尺寸。

### 2.5 Gallery 界面融入、批量审阅与交互防护

- **右栏零侵占融入**：
  - **成片视图下**：完整保留 `GalleryInspectorTabs`（`效果调整 | 照片信息 | 导出设置`）；仅在 `GalleryInspectorView.axaml` 顶部、`GalleryObjectCards` 之前新增一张默认折叠的紧凑卡片 **「画幅与比例」**（收起态约 `44px`，展示当前比例/尺寸 + `裁剪 (C)` 入口；展开态提供快捷比例预设、方向策略、**「成片补白保持该比例」** 开关、动态补白让位提示及自适应快捷对齐；**仅复用 `gallery-object-card` 样式类并保持 `Margin="6,0"`，不使用 `GalleryObjectCardView` 控件类型**，以免违反 `GalleryLiveInspectorLayoutTests` 对对象卡头部 `>= 56px` 的布局契约）。
  - **构图裁剪视图下**：在 `Border.inspector` 内用同级 `Grid` 通过 `IsVisible` 切换显示 `GalleryCropPanelView` 并隐藏 `GalleryInspectorTabs`（不卸载 TabControl），退出裁剪态天然无损恢复原 Tab 与滚动位置。
  - **不设置“局部放大裁切”百分比滑块**：局部二次缩小裁切收口在大画布拖动四角手柄完成，右侧仅展示裁后像素、最终成片像素（开启补白时）、百万像素数与保留面积占比（占比 `< 30%` 或短边 `< 1200px` 时以 `Brush.Status.Warning` 温和提醒）。
- **持久化双视图切换、连续审图与边界衔接**：
  - 沿用 Studio `StudioCentreMode` 的 `42px` 子顶栏与 `segment-track` / `inspector-segment` 视觉语言，在 Gallery 预览区顶部提供 **`成片视图` | `构图裁剪`** 持久化切换（快捷键 `C`）；
  - 进入 `构图裁剪` 视图时：由 `GalleryWorkspaceViewModel.Preview.cs` 按 `IsCropMode` 严格分流预览管线（无模板照片亦可正常显示裸原图；切换视图时递增 `_previewGeneration` 作废在途异态任务，并通过 `GalleryPhotoSessionViewModel.CommitRawPreview` 原子提交位图与 `PreviewCanvasPixelSize = photo.NormalizedPixelSize`，防止带框成片异步回写覆盖）；强制锁定带 **`24–32px` 安全内边距**的 Fit 拟合并**禁用 `PreviewViewport` 滚轮画布缩放与左键画布平移**（避免手柄被裁切或飞出视口及左键手势冲突），隐藏 `GalleryObjectHighlightLayer`；支持 `← / →` 连续翻图（配下一张 `LongEdge2048` 轻量代理预热）、拖拽/缩放松手自动入撤销栈、`X` 翻转横竖、`R` 重置原比例、`Space` 确认并下一张、`Overlay` 安全区参考线开关；
  - 裁剪态下点击顶部「导出已选 N 张」时自动切回成片视图以展示导出 Tab 进度；删除最后一张或清空集合时自动退出裁剪态；「从照片效果创建 Studio 草稿」与「在 Studio 定制」两条跳转 Studio 入口样片均按未裁剪原图展示（在文档与提示中明确预期）。
  - 在 `成片视图` 下支持按住 `Alt` 在 `PreviewPlan.Layout.Photo` 区域内直接拖动滑移底片（纯平移不改尺寸，使用 `InvalidatePreview(clearBitmap: false)` 保旧帧防闪白，松手一次性提交单步 Undo）。
- **桌面交互与样式硬护栏**：
  - `GalleryCropOverlayControl`（含框外暗角遮罩空白区点击）与成片视图 `Alt + 拖拽`（含满幅不可滑动时）在 `PointerPressed` 必须消费事件（`e.Handled = true`）并纳入 `MainWindow.OnWindowPointerPressed` 白名单，防止冒泡触发整窗拖拽 `BeginMoveDrag`；导出繁忙态（`Session.IsExporting`）全面封锁裁剪命令、双态切换与画布裁剪拖拽手势；
  - 移除 `GalleryView.axaml` 既有硬编码 `<UserControl.KeyBindings>`，将全部单键快捷键（`C`/`X`/`R`/`Space`/`←`/`→`）与 `Ctrl+Z/Y`、`Ctrl+Left/Right` 统一收口至 `GalleryView.axaml.cs` 的 `OnKeyDown` 集中仲裁：严格放行 `TextBox`（及 `HasPendingInputs`）、`ComboBox`、`Slider` 与交互按钮；对 `FilmstripList` 焦点精细化区分——**`C`/`X`/`R` 在列表焦点下正常生效**，切入构图裁剪态时主动聚焦裁剪层（或 Tunnel 阶段优先拦截 `Space`/`←`/`→`，防止多选 `ListBox` 原生消费 `Space` 意外取消勾选当前照片），并屏蔽模态弹窗与导出繁忙态；
  - 遵循 `docs/UI_Dev.md` 与 `UiTypographyRenderingTests` 静态棘轮：中文 `>= 12px`；XAML `FontSize="11"` 受 `AllowedElevenPxFiles` 双向精确配额锁死（优先使用 `12px`，若确需 `11px` 纯数字/西文微徽标须同步更新棘轮备案字典）；数值/像素/计数全面启用 `tnum`（**Avalonia 自绘层 `FormattedText` 不支持 `FontFeatureCollection`，自绘像素标签必须使用 `TextLayout` + `FontFeatureCollection.Parse("tnum")`**）；全动态主题资源令牌，补齐 `Icons.axaml` Lucide 图标，且注意覆盖 `Gallery.axaml` L5–L7 `.gallery-workspace TextBlock` 全局左对齐规则。
- **批量默认居中与非阻塞审阅**：
  - 多选照片一键套用比例后，立即依据每张照片已探测的 `NormalizedPixelSize` 生成默认居中裁剪框（竖图自动对调）并记为软状态 `AutoCentered`，不受照片是否已实例化 `WatermarkInstance` 限制；
  - **未审阅不阻塞预览与导出**——直接导出即严格按当前裁剪与补白策略无损出图；
  - 左侧 2 列胶片条（`FilmstripList`）保持 `ThumbnailCache` 原图缓存及外层 `<controls:AspectRatioBox AspectRatio="1.5">` + `Border.filmstrip-thumbnail` 3:2 固定行高槽位不变（零侵入 `UpdateFilmstripViewport()` 虚拟化懒加载），仅将内部 `<Image>` 替换为自绘轻量控件 `FilmstripThumbnailControl`（`DrawingContext.DrawImage` 按 DIP 坐标 `bitmap.Size` 零拷贝绘制，成片态按裁后真实比例呈现、裁剪态叠加暗罩细框），右上角比例/状态徽标设 `IsHitTestVisible="False"`，并同步更新 `GalleryPhotoPanelTests.cs` 控件类型断言。

---

## 3. 分阶段实施路线与状态总览

按“**原生 Contract v12（破坏性升级）与裸图 ABI → 托管布局/外装裱补白/128MP 预算与投影 → Gallery 状态/并发/Undo 与胶片条 → 双态暗房裁剪视图/右栏融入与焦点手势 → CLI/审图工具对齐与全量回归文档**”分 5 个批次推进：

```mermaid
flowchart LR
    B1["Batch 1<br/>原生 Contract v12 破坏性升级<br/>裁剪渲染、缓存键与裸图 ABI"] --> B2["Batch 2<br/>托管 v12 对齐、二选一补白<br/>128MP 预算与投影补偿"]
    B2 --> B3["Batch 3<br/>Gallery 状态、并发与 Undo<br/>检查器 pt 换算与胶片条"]
    B3 --> B4["Batch 4<br/>双态暗房裁剪视图<br/>右栏动态提示与手势仲裁"]
    B4 --> B5["Batch 5<br/>CLI 与审图命令对齐<br/>全量测试与文档校准"]
```

| 批次 | 主题 | 关键产出 | 前置依赖 | 状态 |
| :--- | :--- | :--- | :--- | :--- |
| **Batch 1** | 原生 `Contract v12`（仅认 `v12`）、裁剪解析/渲染/快路径/缓存键、轻量裸图 C ABI 与缩略图比例校验 | `render_contract.h`、`native_render_request.*`、`raster_frame_renderer.cpp`、`layered_frame_renderer.cpp`、`preview_frame_api.*`、`thumbnail_api.cpp` 及原生 `ctest` 全绿 | 无 | `[x]` 已完成 |
| **Batch 2** | 托管 `v12` 单一契约守卫、裁剪/补白领域模型、前置偏移外装裱补白、`128MP` 预算、投影/代理补偿与裸图 P/Invoke | `PhotoCropSpec`、`ContainerOutputContext`、`ContainerPlacementResolver`、`ContainerNativePlanBuilder`、`ContainerPreviewPlanProjector`、`TemplateAutomaticForegroundResolver`、`ContainerNativeRenderer`、`TemplatePreviewService` 及全量 `debug-tests` 全绿 | Batch 1 | `[x]` 已完成 |
| **Batch 3** | Gallery 照片裁剪状态、双预览管线分流、批量事务、Undo/Redo、5 处 Stale Check、`CaptureInspectorOutputContext` 与自绘胶片条 | `ImageItemViewModel`、`GalleryPhotoSessionViewModel.Preview.cs`、`GalleryWorkspaceViewModel*.cs`（含 `Inspector`/`History`/`Preview`/`Batch`/`Realtime`）、`FilmstripThumbnailControl`、`GalleryPhotoPanelTests` | Batch 2 | `[ ]` 待开始 |
| **Batch 4** | Gallery 双态视图（`成片 \| 构图裁剪`）、暗房交互覆盖层、右栏折叠卡/上下文面板与动态补白提示、手势与焦点仲裁 | `GalleryCropOverlayControl`、`GalleryCropPanelView`、`GalleryInspectorView` 折叠卡、`GalleryView` 指针与 `OnKeyDown` 仲裁、`MainWindow` 白名单、`Icons.axaml` 与双语资源 | Batch 3 | `[ ]` 待开始 |
| **Batch 5** | CLI `render` 与 `native-review-request` 裁剪/补白选项对齐、端到端与视觉审核回归、架构文档全面校准 | `RenderCommandOptions`、`MinimalRenderRequest`、`MinimalImageRenderPipeline`、`TemplateFileRenderService`、`NativeReviewRequest*`、全量测试与 `docs/*.md` 校准 | Batch 4 | `[ ]` 待开始 |

---

## 4. 各批次详细开发内容

### Batch 1：原生 `Contract v12`（破坏性升级）、裁剪渲染引擎与轻量裸图 ABI（`native/watermark_core`）

1. **契约破坏性升级与结构定义**：
   - `native/watermark_core/include/watermark_core/render_contract.h`：将 `k_render_contract_version` 升至 **`12`**，移除 `k_legacy_render_contract_version`，`is_supported_render_contract_version(v)` 收口为 **`v == k_render_contract_version`**。
   - `native/watermark_core/include/watermark_core/native_render_request.h`：新增 `NativeNormalizedCropRect { double x; double y; double width; double height; }`，在 `NativePhotoPlan` 末尾追加 `std::optional<NativeNormalizedCropRect> source_crop;`（保持既有聚合初始化兼容）。
   - `native/watermark_core/src/native_render_request.cpp`：
     - 清理全部 `contract_version < 8 / 9 / 10 / 11` 历史分叉判断；
     - 解析可选 `photo.sourceCrop`（缺省或 JSON `null` 视作 `std::nullopt`）；严格校验 `finite`、`x >= 0 && x < 1.0`、`y >= 0 && y < 1.0`、`width > 0`、`height > 0`、`x + width <= 1.0 + 1e-6`、`y + height <= 1.0 + 1e-6`，clamp 至 `[0, 1]` 后**二次校验 `width > 0.0 && height > 0.0`** 并规范化 `-0.0 → +0.0`；
     - **改造两处解析期比例校验**：将 `photo->source_crop` 传入 `parse_render_viewport`（L1567–L1579）与 `parse_resolved_layout`（L1648–L1662），改用有效裁剪源尺寸校验（注意导出请求顶层 `input.pixelSize` 保持未裁剪 `OrientedSourceSize` 以满足 `export_rendered_file` L1633–L1636 源图尺寸强校验），并计入代理整图 `(src_w, src_h)` 各自 `±0.5px` 整数舍入在放大时的传递容差（维持双轴 `&&` 判定，与 `validate_render_input` 共用同一比例容差校验辅助函数）。
2. **栅格校验、防渗色采样与 1:1 裁剪快路径**（`native/watermark_core/src/raster_frame_renderer.cpp`）：
   - `validate_render_input`（L448–L461、L495–L510）：独立校验 `photo->source_crop` 合法性（覆盖 C++ 直接构造路径），并用上述共用比例容差校验函数替换原 1px 硬编码；同步将 `timing->diagnostics.source_pixels` 与 `source_bytes_processed`（L2877–L2882）改为实际裁剪窗口统计。
   - 统一裁剪区间解析辅助函数 `resolve_crop_window(source_pixels, composition.photo)`：
     - 浮点源区间 `[crop_begin, crop_end)` 与安全像素索引边界 `[min_idx, max_idx]`（`min_idx = clamp(floor(crop_begin), 0, N-1)`、`max_idx = clamp(max(min_idx, ceil(crop_end) - 1), min_idx, N-1)`）；
     - 精确 1:1 整数裁剪判定：`llround` 后 `w == target_w && h == target_h` 且浮点偏差 `<= 1e-3`。
   - **背景模糊（`Blur Frame`）防渗色与全分支覆盖**：
     - 全画布路径 `fill_sampled_background` 与视口路径 `render_viewport_image_background` 内**全部 4 条 Cover 采样分支**（L2291 无模糊、L2343 512px 工作图、L2448 超预算回退、L2481 局部 halo）均严格在 `[crop_begin, crop_end)` 采样并将双线性索引夹紧至 `[min_idx, max_idx]`，绝不渗入裁切线外像素。
   - **照片放置、1:1 四路快路径与重采样防渗色**：
     - **1:1 无圆角不透明 RGB 裁剪**：改造 `render_base`（L3061–L3074）入口条件，识别“1:1 整数裁剪 + 无圆角 + `!has_alpha`”跳过 `prepare_photo_layer` 中间缓冲分配，直接从 `source` 按 `(crop_x, crop_y, crop_w, crop_h)` 逐行 `memcpy` 至 `destination`（尊重 `row_stride`）；
     - **1:1 有圆角 RGB 裁剪**：泛化 `prepare_same_size_rounded_rgb_photo`（L816–L899）与 `opaque_photo_interior`（L1310–L1338）支持 `(crop_x, crop_y)` 偏移，避免 5 套圆角内置模板退化到慢速重采样与 1-LSB 损耗；
     - **1:1 无圆角 RGBA 裁剪**：在 `prepare_photo_layer` 中直接按行 `memcpy` 提取子矩形（跳过 L904–L944 通用浮点预乘/反预乘往返循环）再交 `ColorManagedCompositor::composite`，100% 位级无损；
     - **1:1 有圆角 RGBA 裁剪**：按行 `memcpy` 提取 `(crop_x, crop_y, crop_w, crop_h)` straight-alpha 子矩形后，仅对四角 `corner_width × corner_height` 窗口将原 `alpha` 乘以圆角 `coverage`（RGB 通道原值不动），杜绝 5 套圆角模板导出 8/16-bit RGBA PNG 时全图退化至标量重采样；
     - 缩放/预览代理路径（`prepare_photo_layer`、`render_viewport_photo` 的 `exact_opaque_rect` 与 `roi_pixels` 分支）：均在 `[crop_begin, crop_end)` 内做面积积分/双线性采样并夹紧至 `[min_idx, max_idx]`，杜绝低分代理比例偏差与边缘渗色。
3. **分层缓存失效键**（`native/watermark_core/src/layered_frame_renderer.cpp` & `raster_frame_renderer.cpp`）：
   - `base_key(plan)`（L60–L106）追加规范化后的 `source_crop`（`-0.0 → +0.0`，并将 `photo == std::nullopt` 与 `{ cornerRadiusPx: 0.0, sourceCrop: [0, 0, 1, 1] }` 的有效状态归一）；
   - `BlurredBackgroundWorkCache`（L2787–L2828）将查找/插入键扩展为含规范化 `source_crop` 比特位的结构体。
4. **轻量裸图预览 C ABI 与缩略图 IFD1 比例保护**：
   - `native/watermark_core/include/watermark_renderer/preview_frame_api.h` & `src/preview_frame_api.cpp`：新增 `create_raw_preview_frame_from_proxy(const NativePreviewProxyRawFrameRequest *request, NativePreviewFrame *output)`（支持 `proxy_handle` 与可选 `target_long_edge`）：当 `target_long_edge > 0` 且小于 `proxy_owner->source()` 长边时，先调用同文件 `resolve_proxy_size` + `resize_source` 双线性缩小，再交 `publish_decoded_frame` 完成源 ICC → sRGB BGRA8 转换（`target_long_edge == 0` 或不小于代理尺寸时直接 `publish_decoded_frame`），不经 `LayeredFrameRenderer`、不走 JSON 与刷白，并配套 `get_native_preview_proxy_raw_frame_request_abi_layout` 布局查询函数与标准状态码（空请求返回 `INVALID_ARGUMENT`，空句柄返回 `INVALID_CONTRACT`）；
   - `native/watermark_core/src/thumbnail_api.cpp`（L276–L343、L463–L488）：提取 `APP1` 内 IFD1 嵌入缩略图后**继续向后扫描 JPEG 流至主图 `SOF` 段**（严格排除 `0xC4` DHT、`0xC8` JPG、`0xCC` DAC 非 SOF 段）获取主图编码宽高，校验编码态**有向宽高比** `thumb_w / thumb_h` 与 `sof_w / sof_h` 一致（兼顾 `±1px` 整数舍入容差；超出容差或未读到有效 `SOF` 则回退主图缩放解码），同时拦截 4:3 黑边内嵌图与已被预旋转转置的 IFD1 缩略图。
5. **原生单元测试与审图工具编译校验**（`native/watermark_core/tests/`）：
   - 同步更新 `render_contract_tests.cpp`、`native_render_request_tests.cpp`（清理全部 `k_legacy_render_contract_version` 引用与旧子字段版本分叉用例，并显式补测 `export_rendered_file` 所用的无信封重载 `parse_native_render_request(std::string_view)` 拒绝 `v11` / 接受 `v12`）、`preview_frame_api_tests.cpp`（L840）至仅认 `v12`，补充合法/越界/clamp 归零/`-0.0` 用例；
   - 扩展 `raster_frame_renderer_tests.cpp`、`layered_frame_renderer_tests.cpp`、`preview_frame_api_tests.cpp` 与 **`thumbnail_api_tests.cpp`**：覆盖 8/16-bit RGB/RGBA 全部 4 条 1:1 裁剪（无圆角/有圆角）位级无损快路径、代理高倍放大比例容差、裁剪边界无渗色、Viewport ROI 4 条模糊分支一致、`BlurredBackgroundWorkCache` 与 `LayeredFrameRenderer` 缓存失效、`create_raw_preview_frame_from_proxy`（含高档代理 `target_long_edge` 缩小与 ABI 布局校验）零基底缓存污染，以及合成异比例/预旋转转置 IFD1 JPEG 回退主图解码验证；
   - **批次验证说明**：因托管 `ContainerNativeContractTests.cs` 强校验两端版本号严格相等，Batch 1 单独收尾时通过 `parergon_native_tests` 及 `*_visual_review` 目标编译并运行全量原生 `ctest` 验收，待 Batch 2 同步升级托管常量至 `12` 后运行全量 `debug-tests`。

---

### Batch 2：托管 `v12` 对齐、领域模型、二选一补白、128MP 预算与投影管线（`app/Models` & `app/Services`）

1. **领域模型与纯算法服务**（新增于 `app/Models/Rendering/` 与 `app/Services/Rendering/`）：
   - `CropAspectPreset`（`Original`, `Ratio16x9`, `Ratio4x3`, `Ratio3x2`, `Ratio5x4`, `Ratio1x1`, `Ratio239x100`）；
   - `CropOrientationMode`（`Auto`, `Landscape`, `Portrait`）；
   - `CropReviewState`（`None`, `AutoCentered`, `Manual`）；
   - `CanvasAspectPadMode`（`None`, `FollowPhotoCrop`）；
   - `CanvasPaddingAppliedSource`（`None`, `TemplateMinimumAspect`, `OuterMatSymmetric`）；
   - `NormalizedCropRect`（不可变值类型，含严格范围校验、`IsFullFrame` 与基于 `MidpointRounding.AwayFromZero` 的精确像素映射 `ToPixelRect(RasterImageSize orientedSourceSize)`［返回纯领域 `RasterPixelRect`，严禁引用 `Avalonia.*`］及量化归一化 `ToPixelAlignedNormalized(orientedSourceSize)`）；
   - `PhotoCropSpec` 与无状态几何求解器 `PhotoCropGeometry`（严守 `ArchitectureDependencyGuardTests`：`PhotoCropSpec` 内部不反向调用 `PhotoCropGeometry`，`PhotoCropGeometry` 零 `Avalonia.*` 引用）：
     - `ResolveEffectiveAspectRatio(orientedSourceSize, preset, orientation)`（竖版自动对调、正方形默认横版、`Original` 返回原图比例）；
     - `ComputeCenteredCrop`、`ComputeCroppedPixelSize`、`Translate`、`ResizeCornerLocked`、`AlignAxis`。
2. **契约破坏性升级至 `v12` 与裸图互操作**：
   - `app/Models/Native/NativeRenderContract.cs`：`NativeRenderContract.Version = 12`；新增 `NativeNormalizedCropRect`；`NativePhotoPlan` 新增可选 `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NativeNormalizedCropRect? SourceCrop = null`。
   - `app/Services/Native/ContainerNativeRenderer.cs` & 相关服务：
     - 合并 `EnsureNativeContract(9)` / `EnsureTemplateNativeContract(10)` / `EnsureViewportNativeContract(11)` 为单一 **`EnsureNativeContract()`（校验 `version == 12`）**，同步清理 `GalleryTemplateRenderService`、`TemplatePreviewService`、`TemplateFileRenderService` 中的旧版本守卫；
     - 新增 `RenderRawPreview(LoadedImage source, int maximumLongEdge, double renderScaling, CancellationToken)` 封装 `create_raw_preview_frame_from_proxy` P/Invoke（入口同步调用 `EnsureNativeContract()`），复用同一代理 LRU 缓存，并补充 `NativePreviewFrameInteropTests` ABI 布局断言；
     - `ValidateSource` 保持校验 `source` 与 `OutputContext.OrientedSourceSize` 一致。
3. **布局上下文、二选一补白（双矩形前置偏移一次 `Arrange`）与 `128MP` 预算**：
   - `app/Models/Rendering/Containers/ContainerOutputContext.cs`：
     - 新增可选参数 `NormalizedCropRect? sourceCrop = null` 与 `double? targetCanvasAspectRatio = null`（保持旧 3 参数构造重载及 `CanRoundUniformScale(CroppedSourceSize, TargetPhotoSize)` 等比缩放校验兼容，零侵入 `TemplatePreviewGenerationService` 与 `StudioOverflowCheckService`）；
     - 派生 `CroppedSourceSize`（无裁剪时等于 `OrientedSourceSize`）；`PixelsPerDu` 与 `PhotoSizeDu` 基于 `TargetPhotoSize`。
   - `app/Models/Rendering/Containers/ContainerPlacement.cs`：在 `ContainerCompositionLayout` 中补充可选补白元数据（`CanvasPaddingAppliedSource PaddingSource`、`double? AppliedTemplateMinimumAspectRatio`、`int OuterPadLeftPx = 0`、`int OuterPadTopPx = 0`）。
   - `app/Services/Rendering/ContainerPlacementResolver.cs`：
     - 接收可选 `double? targetCanvasAspectRatio`；
     - **先测量四侧与检查模板 `document.Canvas.MinimumAspectRatio`**：若实际触发了模板自带扩宽（`pixelWidth < requiredWidth`），则标记 `TemplateMinimumAspect` 与 `AppliedTemplateMinimumAspectRatio`，**跳过外装裱对称补白**；
     - 若未触发模板补白且 `targetCanvasAspectRatio` 有值，则在 **调用 `Arrange(...)` 之前** 计算目标整数像素尺寸与对称偏移 `(padLeftPx, padTopPx)` / `(padLeftDu, padTopDu)`：以平移后的 `innerCanvas(padLeftDu, padTopDu, innerW, innerH)` 构造 `photo`、四侧 `bounds`（将 L114–L120 写死的 `0` 与 `canvas.Height` 改为 `innerCanvas.X / Y / Height`，防止 `Span == Canvas` 侧栏侵入上下外补白区）及 `reference = Canvas` 的 Overlay 锚定，一次性完成 `Arrange`；最终 `ContainerCompositionLayout.Canvas` 返回原点在 `(0, 0)` 的 `outerCanvas(0, 0, finalW / k, finalH / k)` 并记录 `OuterMatSymmetric` 与 `(OuterPadLeftPx, OuterPadTopPx)`；
     - `ContainerNativePlanBuilder.cs`（L89–L91）计算 `photoPixels` 时直接使用 `OuterPadLeftPx + (int)Math.Floor(innerPhotoXDu * k)`，保证无补白存量测试零像素变化且有补白绝不少 1px；
     - `ContainerNativePlanBuilder.Fitting.cs`（`ResolveRaw` / `ResolveFitting` / `InspectFit`）同步透传 `output.TargetCanvasAspectRatio`。
   - `app/Services/Rendering/TemplatePreviewService.cs`：
     - `ValidateBudget` 上调至 **`128_000_000`（128MP）**，并新增单边长度守卫 **`<= 32,768 px`**（使用专用可识别路径如 `outputContext.canvas.budget` 供 UI 精准转译中文提示）。
4. **预览投影、代理清晰度补偿与自动前景色同步**：
   - `app/Services/Rendering/ContainerPreviewPlanProjector.cs`：`ProjectFullCanvas`（L49–L67）改为按 `composition.Layout.ImageBounds` 的实际宽高比推算缩放后的 `photoWidth / photoHeight`；`ProjectViewport` 保留 `composition.Photo?.SourceCrop`。
   - `app/Services/Native/ContainerNativeRenderer.cs`：`SelectProxyLevel`（FullCanvas 先按 `maximumLongEdge / canvasLongEdge` 缩放 `imageBounds`，再与 Viewport 统一走 2.3 节精确等效整图长边公式）。
   - `app/Services/Rendering/TemplateAutomaticForegroundResolver.cs`：`PhotoBase(plan)` 保留 `plan.Composition.Photo?.SourceCrop`。
   - `app/Services/Rendering/GalleryTemplateRenderService.cs`：`GalleryPhotoRenderInput` 新增可选 `PhotoCropSpec? Crop = null`；`Validate` 依据 `input.Crop` 解析精确像素对齐后的 `SourceCrop`、`CroppedSourceSize` 与 `targetCanvasAspectRatio`（支持 `Original + FollowPhotoCrop`），构造 `ContainerOutputContext`。
5. **托管契约单元测试**（`tests/Parergon.TemplateContractTests/`）：
   - 更新 `ContainerNativeContractTests.cs` 为 `v12` 单一契约断言；
   - 新增 `PhotoCropGeometryTests`、`ContainerOutputContextCropTests`、`ContainerPlacementResolverCanvasPadTests`（覆盖 7 套内置模板、`Original + FollowPhotoCrop`、`Impression Frame` 竖图让位与横图补白、自定义 `0.75 / 1.0` 模板补白元数据、以及 `ContentBounds`/`VisibleBounds`/`Separators` 偏移一致性）、`CanvasBudgetLimitTests`（128MP 与单边 32768px）、`ContainerPreviewPlanProjectorCropTests`、`AutoContrastCropTests`、`SelectProxyLevelCropTests`、`RawPreviewFromProxyTests`。

---

### Batch 3：Gallery 状态管理、批量操作、并发守卫与自绘胶片条（`app/ViewModels/Gallery` & `app/Views/Gallery`）

1. **照片级裁剪状态挂载**：
   - `app/ViewModels/Gallery/ImageItemViewModel.cs`：新增可观察属性 `PhotoCropSpec Crop`（默认 `PhotoCropSpec.None`）及派生只读属性（`HasCrop`、`EffectiveCropRatioLabel`、`IsAutoCenteredCrop`、`CropNormalizedRect`、`CroppedPixelSize`）。
2. **工作区编排、双预览管线分流、检查器换算、并发守卫与 Undo/Redo 集成**（`app/ViewModels/Gallery/GalleryPhotoSessionViewModel.Preview.cs` & `GalleryWorkspaceViewModel*.cs`）：
   - **`GalleryPhotoSessionViewModel.Preview.cs`**：新增 `CommitRawPreview(WriteableBitmap bitmap, PixelSize orientedPixelSize)` 原子更新 `_fullCanvasPixelSize`、`PreviewCanvasPixelSize` 与 `PreviewBitmap`，为构图裁剪裸原图提供正式状态出口；
   - **`History.cs` & `Realtime.cs`**：将 `Crop` 纳入 `PhotoState` 与 `_initialPhotoStates`；`Realtime.cs:L60` 记录初始快照移除 `photo.WatermarkInstance is not null` 前置限制；`RestorePhotoState` 恢复 `photo.Crop` **必须位于 `if (state.Instance is { } instance)` 块外**，确保无模板照片亦可记录初始快照、撤销与执行 `RestorePhotoCommand`；沿用并测试现有按当前照锚定的防覆盖 `CurrentHistoryIndex` 批量撤销语义；
   - **`Inspector.cs` & `Presentation.cs`**：
     - `CaptureInspectorOutputContext()`（L141–L160）改为基于当前照片 `CroppedPixelSize` 构造 `ContainerOutputContext`；注意 `RefreshObjectCards()` 会销毁重建整棵字段卡片树，**严禁在 60fps 裁剪框拖拽期间逐帧触发**，仅在**松手提交 / 退出裁剪态 / 成片态切预设或 Undo/Redo** 时刷新，并同步触发 `OnPropertyChanged(nameof(CurrentPhotoDimensions))`；
     - `CurrentPhotoDimensions`（`Presentation.cs` L7–L9）在存在裁剪时同步反映裁后尺寸；
   - **`Preview.cs` & `GalleryWorkspaceViewModel.cs` / `Editing.cs` / `Batch.cs` / `Realtime.cs`**：
     - `RequestPreview` 按 `IsCropMode` 严格分流：`IsCropMode == true` 时不依赖 `photo.WatermarkInstance`（无模板照同样可走 `RenderRawPreview` 渲染裸图），切换 `IsCropMode` 时立即递增 `_previewGeneration` 取消在途异态任务，杜绝后台带框成片回写覆盖裸原图与 `PreviewCanvasPixelSize`；成片态 `sameContent` 与异步完成检查纳入 `photo.Crop` 与 `IsCropMode`；滑底片/切预设路径使用 `InvalidatePreview(clearBitmap: false)` 保留旧帧与 `_fullCanvasPixelSize` 防闪白与缩放跳变；
     - 修复 `ApplyCapturedToPhotosAsync`（`GalleryWorkspaceViewModel.cs` L394, L412）直接 `new GalleryPhotoRenderInput(...)` 漏传 `Crop` 的问题，统一走 `Input(...)` 并同步纳入 `targets` 快照；
     - 同步将 `Crop` 纳入全部 5 处异步陈旧状态校验（`GalleryWorkspaceViewModel.cs:L418`、`Editing.cs:L91`、`Batch.cs:L94`、`Realtime.cs:L258, L361`）；
   - **批量裁剪命令、导出封锁与审阅计数**：
     - 实现原子批量命令：`ApplyCropPresetToSelectionCommand`、`ApplyCropOrientationToSelectionCommand`、`SetCanvasPadModeToSelectionCommand`、`AlignCropAxisToSelectionCommand`、`ResetCropCommand`、`FlipCurrentCropOrientationCommand`、`MarkCropReviewedAndNextCommand`、`JumpToNextAutoCenteredCommand`（全部新增命令及双态切换命令的 `CanExecute` 均须校验 `!Session.IsExporting && !IsBusy`）；
     - 批量裁剪目标集合**不以 `WatermarkInstance != null` 过滤**（明确规则：当当前预览照已勾选时作用于全部已勾选照片；当当前预览照未勾选时仅作用于当前预览照，与现有 Gallery 批量编辑模型一致）；
     - 多选批量套用非原比例预设记为 `AutoCentered`（单图直接记为 `Manual`），实时维护 `PendingAutoCenteredCropCount`（覆盖集合 `Add` / `Remove` / `Reset`、同路径热重载 `Replace` 以及单项 `Crop` 变更）。
3. **左侧胶片条零重解码自绘控件**（新建 `app/Views/Gallery/FilmstripThumbnailControl.cs` 并接入 `GalleryView.axaml`）：
   - 保持 `ThumbnailCache` 仅缓存原图缩略图，且保留 `GalleryView.axaml` 外层 `<controls:AspectRatioBox AspectRatio="1.5">` 与 `Border.filmstrip-thumbnail` 不变（维持 3:2 固定槽位行高与 `UpdateFilmstripViewport()` 虚拟化计算），仅替换其内部 `<Image>`，并通过 `StyledProperty<bool> IsCropModeProperty` 绑定父级 `GalleryWorkspaceViewModel.IsCropMode`；
   - 覆写 `Render(DrawingContext)`，直接使用 `DrawingContext.DrawImage(bitmap, sourceRectDip, destRect)`（基于 `bitmap.Size` DIP 坐标，零对象分配、零 `RenderTransform`/`CroppedBitmap` 陷阱）：
     - 成片视图按裁剪后真实比例 `Uniform` 居中呈现画面轮廓；
     - 构图裁剪视图完整呈现原图并叠加四块暗罩与 DPR 对齐 1px 亮框；
   - 右上角比例/审阅状态徽标设 `IsHitTestVisible="False"` 并显式 `HorizontalAlignment="Center"`（覆盖 `Gallery.axaml` L5–L7 全局左对齐），启用 `tnum` 并遵守 `UiTypographyRenderingTests` 字号棘轮（优先 `12px`，若用 `11px` 须同步更新 `AllowedElevenPxFiles`）；同步更新 `tests/Parergon.TemplateContractTests/GalleryPhotoPanelTests.cs`（L118–L121）将 `OfType<Image>()` 断言迁至 `FilmstripThumbnailControl`。

---

### Batch 4：Gallery 双态暗房视图、裁剪覆盖层、右栏动态融入与交互仲裁（`app/Views/Gallery` & `app/Themes`）

1. **顶部 `42px` 持久化双视图子工具条**：
   - 在 `app/Views/Gallery/GalleryView.axaml` 预览区顶部新增 `42px` 工具条（清理 `GalleryView.axaml:L214` 冗余 `Grid.Column="2"`，与右栏 `GalleryInspectorTabs` 顶栏高度对齐，复用 `segment-track` / `inspector-segment` 样式）承载 **`成片视图` | `构图裁剪`** 切换，右侧放置「待审阅 N 张」快捷跳转按钮（`PendingAutoCenteredCropCount == 0` 时隐藏，启用 `tnum` 并配置精简双语文案与 `CharacterEllipsis` 以兼容 `980×620` 最小窗口下中栏 `320px` 最窄宽度）。
2. **暗房裁剪交互覆盖层控件**（新建 `app/Views/Gallery/GalleryCropOverlayControl.cs`）：
   - 进入 `构图裁剪` 视图时：
     - 由 Batch 3 分流管线调用 `RenderRawPreview` + `CommitRawPreview` 零重解码呈现完整 EXIF 纠偏裸原图并将 `PreviewCanvasPixelSize` 同步为 `photo.NormalizedPixelSize`；
     - 强制 `ResetPreviewViewportToFit` 并在四边预留 **`24–32px` 安全内边距**（顶部预留 `>= 28–32px` 容纳像素胶囊，避免 `PreviewViewport` 的 `ClipToBounds="True"` 裁切四角手柄与标签），**在裁剪态下禁用 `PreviewViewport` 的滚轮画布缩放与左键画布平移**；
     - 清除并隐藏 `GalleryObjectHighlightLayer`，暂停水印点击定位；
     - 叠加自绘暗角遮罩 + 三分线九宫格 + 锁定比例的四边/四角手柄 + 顶部实时裁后像素标签（**使用 `TextLayout` + `FontFeatureCollection.Parse("tnum")` + DPR 物理像素对齐**，不使用不支持 `FontFeatures` 的 `FormattedText`）+ `Overlay` 模板安全区参考线开关；
     - 拖拽平移、四角/四边锁定比例缩放（防越界、最小边保护，`Session.IsExporting` 时禁用交互）、双击居中均 60fps 纯前端更新，**松手提交单步 Undo 并触发检查器上下文刷新**；
     - 连续翻图时在后台低优先级预热下一张照片的 `LongEdge2048` 代理（直接复用 `ImageItemViewModel` 路径/格式/方向，跳过 `ExifTool`）。
3. **右栏零侵占融入与动态提示**：
   - **同级 `Grid` 切显隐**：在 `Border.inspector` 内同级放置 `GalleryInspectorTabs`（成片态可见）与 `GalleryCropPanelView`（裁剪态可见），天然无损保留 Tab 选中状态与滚动位置；
   - **成片视图折叠卡**：在 `GalleryInspectorView.axaml` 顶部新增默认折叠的 **「画幅与比例」** 卡片（仅复用 `gallery-object-card` 样式类并设 `Margin="6,0"`，**绝不使用 `GalleryObjectCardView` 类型**；收起约 `44px`，展开提供快捷比例、方向策略、**「成片补白保持该比例」** 开关、动态补白让位提示与 `进入构图裁剪` 按钮）；
   - **构图裁剪上下文面板**（新建 `GalleryCropPanelView.axaml`）：比例预设网格、方向策略分段、单轴快捷对齐、**「成片补白保持该比例」** 开关与**动态补白让位提示**（依据 `PreviewPlan.Layout` 的 `AppliedTemplateMinimumAspectRatio` 与实际方向自动切换“横向/纵向/方形”及比例数值）、裁后照片像素 + 补白后成片像素 + 百万像素与保留占比只读卡片（`< 30%` 或短边 `< 1200px` 触发 `Brush.Status.Warning` 温和提醒）、一键翻转/居中/重置按钮；
   - **超 128MP / 单边超限友好提示**：在公共错误格式化出口统一拦截 `outputContext.canvas.budget` 异常（覆盖预览渲染、切模板、Studio 应用回图库、裁剪/补白命令与导出）并展示中文可操作引导；
   - **流程边界**：裁剪态点击顶部「导出已选 N 张」自动切回成片视图以展示导出 Tab 进度；删除最后一张或清空集合时自动退出裁剪态。
4. **成片视图 `Alt + 拖拽` 滑底片、窗口拖拽防护与焦点仲裁**：
   - 在 `GalleryView.axaml.cs` 的 `PreviewViewport` 指针逻辑中：成片视图（`!Session.IsExporting`）按住 `Alt` 在 `PreviewPlan.Layout.Photo` 区域内按下左键时（含满幅不可滑动时）立即短路水印点击与画布平移并设 `e.Handled = true`，按反向屏幕位移换算归一化 `Crop.Region` 平移，节流刷预览（`clearBitmap: false`），松手单步入 Undo；
   - `GalleryCropOverlayControl`（含点击框外暗角遮罩空白区）与 `PreviewViewport`（裁剪态及 `Alt + 拖拽`）在 `PointerPressed` 严格设置 `e.Handled = true`（并在 `MainWindow.axaml.cs` L383–L403 加入控件类型白名单），杜绝冒泡拖走主窗口；
   - 移除 `GalleryView.axaml:L14–L20` 硬编码 `<UserControl.KeyBindings>`，将 `C`/`X`/`R`/`Space`/`←`/`→` 及 `Ctrl+Z/Y`、`Ctrl+Left/Right` 统一收口到 `GalleryView.axaml.cs` 的 `OnKeyDown` 焦点仲裁：放行文本/数值输入（含 `HasPendingInputs`）、`ComboBox`、`Slider` 与交互按钮；`FilmstripList` 焦点下保留 `C`/`X`/`R` 响应，切入构图裁剪态时主动聚焦裁剪层（或 Tunnel 拦截 `Space`/`←`/`→` 防 `ListBox` 取消勾选），并屏蔽模态弹窗与导出繁忙态。
5. **图标、双语本地化与主题适配**：
   - 按 `lucide-static 1.61.0` 规范向 `app/Themes/Icons.axaml` 补齐裁剪（`Crop`）、横竖翻转、网格参考线路径；
   - 补全 `app/Services/Localization/Strings.resx` 与 `Strings.zh-CN.resx` 全部新增与参数化动态文案；
   - 全动态主题资源令牌，验证 5 套内置主题深浅外观与 `100% / 125% / 150%` DPI 清晰度。

---

### Batch 5：CLI 与审图命令对齐、端到端回归与文档全面校准

1. **CLI `render` 与 `native-review-request` 对齐**：
   - 更新 `app/Services/Rendering/RenderCommandOptions.cs`、`MinimalRenderRequest`、`MinimalImageRenderPipeline.cs` 与 `TemplateFileRenderService.cs` 新增可选命令行参数：
     - `--crop-aspect <original|16:9|4:3|3:2|5:4|1:1|2.39:1>`
     - `--crop-orientation <auto|landscape|portrait>`（默认 `auto`）
     - `--crop-rect <x,y,w,h>`（可选显式归一化矩形；与 `--crop-aspect` / `--crop-orientation` 互斥校验并明确报错；当与 `--pad-canvas-to-crop` 组合使用时，`targetCanvasAspectRatio` 取**量化后裁剪像素矩形的实际宽高比 `W_crop / H_crop`**，绝不误退回原图比例）
     - `--pad-canvas-to-crop`（无值布尔开关，须在参数解析循环中单独分支处理并保留重复指定报错校验；支持独立使用以实现“原比例 + 成片补白”）
   - 明确 `MinimalRenderResult` 的裁剪几何语义（新增 `CroppedPhotoSize` 字段，保持 `SourceImageSize` 为原图尺寸且 `CroppedPhotoSize + FrameThickness == OutputImageSize`，兼容 `V8CommandRenderTests`）；
   - 同步为 `NativeReviewRequestCommandOptions.cs` / `NativeReviewRequestService.cs` 接入同套裁剪/补白参数（CLI `render` 当前仅支持 `.jpg/.jpeg`，同步扩展 `native-review-request` 便于直接执行 `Orientation == 1 / null` 的 PNG 8/16-bit 裁剪与模糊补白视觉审核；带 EXIF Orientation `2–8` 的横竖自动对调端到端回归由 CLI `render` 与 `GalleryTemplateRenderService` 覆盖）。
2. **全量验证与文档校准**：
   - 同步更新 `docs/render.md`（从现行滞后的 `v10` 校准至 `v12` 破坏性契约与 `photo.sourceCrop`）、`docs/frame.md`（裁剪采样、防渗色与 1:1 圆角快路径）、`docs/model-contract.md`（四步画布管线、模板/成片补白二选一与 `128MP` / `32768px` 预算）、`docs/image.md` & `docs/performance.md`（新增轻量裸图 ABI 说明，并顺带校准分层基底缓存已默认开启的现状）。

---

## 5. 验收标准与回归测试命令

### 5.1 核心验收矩阵

| 验收维度 | 通过标准 |
| :--- | :--- |
| **竖版自动对调与 `Original` 补白** | 横图 `3:2` 与竖图 `2:3` 批量设 `16:9 (Auto)` 后，横图裁为 `16:9`，竖图自动裁为 `9:16`；正方形 `1:1` 默认横版且支持 `X` 翻转；`Original`（无裁剪）单独开启补白可将 `Classic Camera` 成片补回精确原图比例 |
| **1000 du 模板、pt 换算与像素一致性** | 裁剪后全部内置模板字号、圆角、右栏 `pt` 字号读数、APCA-W3 自动黑白前景色与模糊背景均基于裁剪区域计算，边缘零渗色，预览与导出像素一致 |
| **二选一补白与动态提示** | 开启「成片补白保持该比例」后：未触发模板自带 `minimumAspectRatio` 补白的模板（其余 6 套及 `Impression Frame` 横/方图）成片严格匹配目标比例（误差 `<= 1px`）；`Impression Frame` 竖图（及自定义 `minimumAspectRatio` 模板触发时）走模板补白、成片补白自动让位，且 UI 提示文本自动随实际阈值与“横向/纵向/方形”变化；所有内置 `thickness` 保持原值；`Blur Frame` 背景全局连续无断层 |
| **Contract v12 与 128MP 预算** | 原生与托管严格绑定 `v12`（拒绝 `v11` 及更早请求，无裁剪请求省略 `sourceCrop`）；45–61MP 相机加框/补白在 `128MP` 内正常预览与无损导出；超过 `128MP` 或单边 `> 32,768 px` 时显示清晰中文引导提示 |
| **非阻塞批量导出** | 批量套用默认居中比例后无需逐张进入裁剪态，直接导出即按当前裁剪与补白策略无损出图，保留 ICC 与现行交付位深策略，无旧 EXIF 残留 |
| **交互、性能与焦点防护** | 构图裁剪走轻量裸图 C ABI 零基底缓存污染；拖动裁剪框 60fps 无卡顿、无贴边裁切、不触发主窗拖拽；单键快捷键不劫持输入/下拉/滑块/胶片条；滑底片无闪白；深度裁剪精准提升代理清晰度；Undo/Redo 覆盖单图、批量与无模板场景 |

### 5.2 自动化测试命令

```powershell
# 1. Batch 1 单独验收：构建全部原生 C++20 单测（含 thumbnail_api_tests）与视觉审核可执行工具，排除顶层托管/打包测试运行 ctest
cmake --preset debug-tests
cmake --build --preset debug-tests --target parergon_native_tests watermark_core_native_text_rasterization_visual_review watermark_core_raster_frame_renderer_visual_review watermark_core_color_compositor_visual_review
ctest --test-dir build/cmake/debug-tests -C Debug --output-on-failure -E "^(parergon_managed_contracts|parergon_updates_tests|parergon_package_staging)$"

# 2. Batch 2 及以后全量构建并运行全部原生 C++20 与托管 .NET 10 测试
cmake --workflow --preset debug-tests

# 3. 定向运行托管契约与 Gallery 回归（须显式绑定 debug-tests 产物目录以加载最新 v12 原生 DLL，或直接跑 ctest -R "^parergon_managed_contracts$"）
dotnet test tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj -c Debug --no-build --artifacts-path build/cmake/debug-tests/dotnet -p:PlatformTarget=x64

# 4. 构建完整 Debug 桌面应用并人工实机验收双态视图、批量审阅、Blur/Impression 补白、CLI 导出与视觉审核
cmake --workflow --preset debug
```

---

## 6. 首期非目标与后续扩展预留

- **首期不做自由比例拉伸（打破固定比例）**：若后续确有需求，可在 `CropAspectPreset` 新增 `Free` 项或增加 Lr 风格锁定/解锁开关，底层 `NormalizedCropRect` 与原生 `Contract v12` 均已天然支持任意矩形，零契约破坏。
- **首期不做任意角度旋转/拉直（Straighten）**：旋转拉直涉及重采样插值与内接矩形求解，独立作为后续专题，不与本次无损轴对齐裁剪耦合。
- **首期不向模板定义写入默认裁剪比例，Studio 样片暂不带入裁剪**：保持 `formatVersion = 10` 稳定；从 Gallery 跳转「从照片效果创建 Studio 草稿」时样片以未裁剪原图展示；若未来 Studio 需要为画布层级开放通用「成片目标比例对称补白」，可直接复用 Batch 2 已落地的外装裱补白求解器。
