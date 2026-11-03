# 随包模板容器迁移的历史验证

2026-10-27 的验证采用当时 `classic_camera`、`impression_frame`、`overlay_frame` 的旧 JSON、内容解析、注册资源与旧引擎成品作基线。三个当时的 `Bundled*ContainerFixture` 构造普通 Stack/Grid 与 Placement，不复制旧引擎子项坐标。它们及旧运行链现在已经退役；本页保留推导、差异和原报告定位，不是当前可执行入口或格式导入器。

本文保留 `2026-10-27` 容器验证的历史方案与结果。至 `2026-10-29`，v8 定义/能力序列化、求值、Studio 编辑保存、Gallery 实例应用与预览导出已经接通；正式内置集合在 `templates/` 重建，生产统一仓库加载内置与新版用户条目。下面的旧模板夹具说明和历史对照图只作为迁移参考，可从原提交/本机旧产物定位；相关旧源码和成套数据不再随当前工程保留。历史通过数量不代表当前 v8 集合的验收数量。当前集合与目录统一说明见 [`templates/README.md`](../templates/README.md)。

## 已确定的迁移边界

印象竖版的成品对照确认最小画布比例承担了必要的左侧留白，本轮将其恢复为显式通用构图策略：`canvas.minimumAspectRatio=1.05`、`canvas.widthExpansionSide=left`，左侧结构 Placement 的 `span=canvas`。这些字段由模板声明，不按模板 ID 选择特殊算法。内容过高时仍不联动增加上下边框。Overlay 使用注册的 Oxanium 正体先验证，真实斜体仍是资源缺口。

已确认将**最小比例与左栏跨角同时开启**作为印象边框的默认构图，正式 v8 重建沿用这一构图策略。比例保障横向留白，跨角利用已有上下边框的高度；照片尺寸、字号保持不变，超出完整画布高度的内容仍裁切。Gallery 生产入口和新持久格式现已切换到通用 v8 链路，原容器夹具仅保留在 Git 历史，当前通过正式 v8 设计和通用容器/Native 测试验收。

上一轮未启用最小比例和跨角的成品、几何与验收结果保留为历史；本轮重新生成唯一的产物目录，不覆盖旧图。两项策略独立：比例增加横向画布留白，跨角只扩大左栏可用高度与裁切范围。

旧模板字段 `fontSizePt` 实际为相对设计字号：`value × 96 / 72 × 照片长边 / 1000`。验证树把它转换为 du，而不是冒充新契约中需要输出 PPI 的真实 pt。Montserrat 粗体和斜体均采用注册的真实 face，不使用合成样式。

## 三种布局的具体表达

| 模板 | 当时的容器表达 | 关键尺寸与对齐 |
| --- | --- | --- |
| 经典相机 | 根 Grid 两列 fill，左组 start、右组 end；两组 overflow visible，由 Placement 硬裁切。左为镜头/机身；右侧物理顺序为 Logo、divider、参数/时间。双 Logo 为 Logo2、×、Logo1、divider、参数/时间。 | 左组纵向 gap 0；参数组 gap 2；右组横向 gap 12；字号 16 / 13⅓ du。其他三侧白边 30 du；信息栏厚度为对应照片轴的 10%，并非恒定 100 du。 |
| 印象边框 | 左侧 content Placement 跨完整画布高度；三行 Grid `[fill, content, fill]` 在该内盒中居中参数组；header 放在第一行末尾、底部 padding 70。参数采用显式双列 Grid，间隔轨道分别表达行距与列距。F/S/ISO 为 Text + 容器 padding/内描边/圆角。 | 画布最小宽高比 1.05，额外宽度给左栏。参数字号 34⅔ du，标签为其 0.8；行/列 gap 40，padding 40。参数框基准高 54、宽 `54×57/41` du，允许自然内容撑大。照片圆角 12 du；上/下边框 58，右边框 70 du。 |
| Overlay | 每个已选择、解析非空的参数独立成行，普通纵向 Stack；九锚点决定交叉轴 start/center/end；外距转换为带符号 offset，content max 限制可用区。 | 字号 32 du，行距 3，照片边缘外距 30 du；不误用 Placement 盒内 inset。选择顺序保留，缺失行 collapse，不扩展画布。 |

经典相机 Logo/divider 的显式设计盒由当前字体自然行高求值，以保留现有紧凑比例；尚未把这种跨组关系定义为新模板的持久表达。换侧不旋转内容，不缩字号。Logo None 同时移除关联 divider/connector 及其 gap。

印象参数框的源 SVG 虽然声明 1px 描边，旧 Native 的 `apply_parameter_frame_stroke_width` 实际改为 3px，并将线中心向内移 1.5px。容器夹具保留实际外观参数：内描边 `3×54/41`、外圆角 `9.5×54/41 du`，不复制旧 SVG 特殊绘制逻辑。

Logo 遵循现有资源解析：默认 Logo1 为 Auto。`SONY` 当前选择注册顺序中的彩色 S 标志，不是 JSON 中的 Alpha 候选；同组旧/新成品使用相同解析输入。

## 几何与像素验收

`BundledContainerValidationTests` 覆盖横、竖、方、极宽、极高五种比例，缺失元数据、输出尺寸翻倍、参数选择顺序、九锚点、显式颜色、长值/多行，以及侧宽 max 后裁切。印象模板同时检查最终像素画布比例至少 1.05、左栏外盒/clip 跨完整画布高、正常比例 header 实际可见及参数组居中；单独验证侧宽 max 裁切时关闭比例策略，避免把不可满足的比例约束当作普通裁切。

`ContainerCanvasCompositionTests` 验证比例与跨角的通用行为：左右扩宽目标、已满足时保持自然尺寸、无效目标或 max 不足的诊断、折叠目标不复活、非对称上下边框的全画布对齐、沿边 fill/parent 尺寸、inset、Overlay 对最终结构框的引用，以及小图像素舍入。先求上/下厚度，再以已确定的完整高度测量跨角左/右；content 法向保持 Intrinsic，比例追加留白仅参与最终 Arrange。

跨角利用已有上下边框高度，不新增画布高度。极宽图仍须逐节点记录实际裁切：上一轮未跨角的宽图出现 Logo 完全裁掉、F/ISO 框部分裁切；本轮跨角后，三行参数框完整可见，Logo 仍被裁掉。以实际硬边界验收，不能把“存在绘制命令”算作内容完整可见。

`BundledClassicContainerValidationTests` 补充四侧、双 Logo 顺序与间距、真实 face、None 的结构清除、缺失文本 keep，以及窄侧的硬裁切和字号保持。

真实像素测试使用仓库已有的 `assets/template-previews/sample.png` 与受控元数据，不依赖忽略的个人照片目录。样本先等比缩为 1350×900，再于渲染前中心裁出 1200×900 横版、600×900 竖版或 1200×266 极宽版验证源图。每组旧/新入口取得完全相同的源图，两个渲染器均保持该源图的完整内容和尺寸。输出七组旧/新成品：三模板各横/竖版，另有印象极宽版。每组新容器预览与 PNG 导出逐像素相等。此前使用本地 `_DSC9219.png` 的人工比对产物保留，所确认的布局基准不变。

设置 `PARERGON_BUNDLED_CONTAINER_ARTIFACT_DIR` 后，测试在其中创建唯一的 `bundled-containers-*` 子目录，保存：

- `index.html`：七组并排成品。
- `*-source.png`、`*-legacy.png`、`*-container.png`、`*-container-preview.png`。
- `*-geometry.json`：源图、元数据、旧计划与新容器盒/绘制计划。
- `*-visibility.json`：五种比例的每个节点、有效可见盒、部分/完全裁切状态。
- `impression-portrait-policy-*.png`：关闭两项、仅比例、仅跨角三种控制图，与两项开启的 portrait 成品构成四图对照。
- `surface-corners-photo.png`、`surface-corners-canvas.png`：侧栏表面的四角归属像素验证。

Native 内部形状的回归覆盖圆角对称、面积、半径裁定、极细矩形、分数 clip、透明中心、内描边、半透明角落不重复叠色，以及非法参数。原有矩形描边像素测试改按真实覆盖率与线性混合验证四边，不能继续要求分数边缘像素都是实色。

内部装饰扩展使用 Native JSON 协议 v9；普通 v7/v8 请求仍可读，旧版本携带新 decoration 会明确失败。容器预览使用裸 composition，因此另通过 Native 能力查询确认 DLL 支持 v9；缺失入口时报告不支持，避免旧 DLL 忽略字段后画成实心矩形。既有生产预览入口和 C ABI 结构体保持原样。

以下是 `2026-10-27` 当时的验证命令，仅用于定位历史环境。其中 `Bundled*` 测试和旧执行链已退役，不能作为当前检出的复测命令；当前统一入口见[构建指南](building.md#测试入口与数据条件)。

```powershell
cmake --build build/cmake/debug-tests --config Release --target watermark_core_contract_tests watermark_core_native_render_request_tests watermark_core_raster_frame_renderer_tests watermark_renderer_preview_frame_api_tests watermark_renderer watermark_text_measurement -- /nr:false /m:1
ctest --test-dir build/cmake/debug-tests -C Release --output-on-failure -R '^(watermark_core_contract_tests|watermark_core_native_render_request_tests|watermark_core_raster_frame_renderer_tests|watermark_renderer_preview_frame_api_tests)$'
dotnet build tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj --no-restore
$env:PATH = (Resolve-Path 'build/cmake/debug-tests/native/watermark_core/Release').Path + [IO.Path]::PathSeparator + $env:PATH
$env:PARERGON_BUNDLED_CONTAINER_ARTIFACT_DIR = Join-Path (Get-Location).Path 'build/bundled-container-validation'
& '.\build\bin\Parergon.TemplateContractTests\debug\Parergon.TemplateContractTests.exe' -class '*BundledContainerValidationTests' -class '*BundledClassicContainerValidationTests' -class '*ContainerCanvasCompositionTests' -class '*ContainerLayoutEngineTests' -class '*ContainerPlacementResolverTests' -class '*ContainerStructureFixtureTests' -class '*ContainerCrossAxisDependencyTests' -class '*ContainerOutputContextTests' -class '*ContainerNativeRenderTests' -class '*ContainerNativeContractTests' -class '*ContainerTextInkBoundsTests' -noLogo
```

新增构图策略前的历史验收为 212 项容器测试、174 项旧流程回归通过；旧产物保留。Native 协议、请求解析、预览 API 与光栅绘制四组回归均通过，Debug 与 Release Native 均已重新构建。

本轮 `2026-10-27` 增加构图策略后，共 **251 项容器测试、174 项旧流程回归全部通过**。portrait 照片保持 600×900，画布为 1056×1005，左栏约 393px，最终像素比例达到 1.05 下限；与旧图相差约一像素的画布尺寸来自明确的向上取整规则。七组新预览与 PNG 导出逐像素一致，四种 portrait 构图状态已实际检查。额外像素回归确认：photo span 的左上/左下角为画布背景，canvas span 则为侧栏表面，照片内部像素不变。托管构建通过，仅有相同的 NU1900 离线审计警告。

## 仍有的差异和未覆盖部分

这次验收针对容器结构与已求值内容到像素的流程，不意味着整个模型契约完成，也不声称旧/新成品逐像素一致。

- 新 Text 使用自然行盒；旧经典 Grid 有专用基线、旧印象按墨迹中心对齐。真实 italic 与旧合成倾斜也会改变墨迹。标签可能因自然行盒和 padding 比旧框略高，不执行跨标签统一高度回写。
- Logo 采用显式设计盒内 contain；不复用旧 artwork 重心修正、防碰撞缩放或逐像素夹边。模板若需要不同的独立设计盒，应在正式重建时显式指定。
- 本轮前景色是已求值的明确颜色。旧 autoForeground 的采样区与新契约整张 photo 的 autoContrast 政策不同；自动选色、图形 tint/opacity 与 fallback 声明不在这些对照图的验收范围。
- Overlay 的真实 Oxanium 斜体尚未登记；不静默合成，也不把正体验证当成斜体完成。
- 后续已接通新版定义/序列化/能力、文字级联、动态 visibility 及 Gallery 生产入口；正式模板在 `templates/` 独立重建，旧定义及依赖旧引擎的对照 fixture 现已退役，不再进入生产或测试加载链。资源预算/缓存和输出文件 PPI 元数据仍按当前生产实现及对应测试单独验收，不能从本文的历史像素对照推断其完成情况。
- 内部圆角形状目前为裁切 ROI 建立 RGBA16 临时层；本次小标签已覆盖，大面积圆角背景仍需后续预算/条带化验证。

现有文件足以确定旧设计的内容、顺序、字号和间距。正式 v8 经典相机使用持久化的独立 Logo 设计盒，不保留旧字体测量到图形尺寸的隐式联动；Overlay 使用已登记的 Oxanium 正体，真实斜体仍须补充资源后再显式选择。新旧成品的自然行盒和图形比例差异应按重建语义审核。
