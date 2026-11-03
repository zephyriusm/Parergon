# 通用容器布局验证

本段记录 `model-contract.md` 第 8 节布局内核的分阶段验收。内核输入是已完成内容/样式求值的布局树，输出是 du 坐标下的盒与有效裁切范围；它不定义持久化格式。当前生产 Gallery 已通过 v8 定义求值器接入该内核，入口和兼容边界见[Gallery 模板流程](gallery-template-flow.md)。下文历史阶段的样例及测试数量不表示当前完整生产链的验收结果；运行旧引擎的对照 fixture 已退役，文档只保留设计推导和既往证据。

## 验证入口

- `ContainerLayoutEngine.Measure` 区分 Definite 与 Intrinsic 约束，保留自然尺寸和子树测量结果。
- `ContainerLayoutEngine.Arrange` 按最终外盒安排子项，不重新求文字、资源或元数据。
- `ContainerPlacementResolver` 以目标照片长边 1000 du 为基准，先求上/下厚度，再按声明的沿边范围求左/右厚度，应用可选画布比例，最后安排 Overlay。
- 根容器没有尺寸声明。尺寸只来自 Placement 和普通子项的布局输入。

支持 Stack / 显式 Grid、fixed/content/fill、min/max、fill 权重与上限冻结、padding/gap、对齐、空内容、裁切与已测量分隔符。四侧内容默认不跨照片四角；左/右结构 Placement 可以显式跨完整画布高度。content 法向即使带 max 或画布比例仍为 Intrinsic；Overlay 的参考框和裁切政策独立，不改变画布尺寸。重复身份、共享子树、循环、非法引用以及未确定轴上的父尺寸依赖均返回可定位诊断。

## 三种结构样例

以下为最初验证内核的简化夹具，**不是现有随包模板的布局复刻**。以现有模板为基线的完整结构、字体、装饰和成品对照见[随包模板容器验证](bundled-container-validation.md)。

| 样例 | 通用树 | 验证重点 |
| --- | --- | --- |
| 经典相机 | 水平 Stack，左侧纵向文字组 fill，右侧 Logo/参数组 content | 剩余空间分配、顺序、横竖图、换侧不旋转、不缩小内容 |
| 印象边框 | 左侧 content Placement，纵向 Stack 包含标题和两列 Grid；标签为带 padding 的文字容器 | 沿边长度固定、长值只扩展侧宽、达到 max 后裁切、标签内盒 |
| Overlay | content 大小的 Placement，普通纵向 Stack 文字行 | 缺失行折叠、锚点保持、参考与 clip、画布不被撑开 |

几何测试使用确定的叶节点尺寸；三个集成用例复用现有 `FontRegistry` 与 `NativeTextMeasurementService`，将真实字体测量结果转换回 du。设置 `PARERGON_CONTAINER_ARTIFACT_DIR` 时，这些用例还输出三个 SVG 盒模型图，供核对几何使用。

运行 `ContainerLayoutEngineTests`、`ContainerPlacementResolverTests` 和 `ContainerStructureFixtureTests`。原生测量集成用例需要已构建且能由运行器找到的 `watermark_text_measurement`；在 Windows 可将现有 `build/cmake/debug/native/watermark_core/Debug` 加入当前进程的 PATH。

本轮验证日期为 `2026-10-26`：应用与测试项目构建通过，上述三个测试类共 91 项全部通过，包含三个结构的原生文字测量集成用例。覆盖的回归边界包括空根与外部分配盒的区分、零宽 fill 轨道的 gap、有效祖先裁切以及小照片像素尺寸的 du 往返。

## 第二段：输出上下文与真实像素

`ContainerOutputContext` 在布局前捕获已应用方向的原照片尺寸、目标照片尺寸及可选输出 PPI。目标尺寸必须来自同一等比缩放，仅允许最终整数像素舍入；校验采用精确的公共缩放区间，不用宽泛浮点容差。du 字号按目标照片长边求像素大小；参与布局的 pt 字号必须提供明确 PPI。禁用子树和 collapse 的空白文字不触发字体或 PPI 求值，keep 的空白文字仍需测量行盒。

内核改为节点轴、Grid 轨道及 fill 分配组的惰性依赖求值，补上嵌套容器的合法跨轴自然尺寸依赖。确定性依赖图中的回边返回节点路径；不使用反复测量直到稳定的求解方式。叶节点内容仍只求值一次，Arrange 不重新测量文字。

真实绘制入口为：

- `ContainerPaintDocument` 保存已求值的文字、明确字体资源、图形设计盒、颜色和矩形装饰；它仍不是新的持久模板格式。
- `ContainerNativePlanBuilder.Build` 复用字体/Logo 注册表和原生文字测量，生成 Native 的物理绘制命令；本轮内部装饰扩展使用 v9，并保留无装饰的 v7/v8 读取。Native 仅接收一层按 Placement 和容器树顺序展开的命令；语义 Placement 和节点盒另保留在 `ContainerNativePlan.Layout`。
- `ContainerNativeRenderer` 将同一份 `NativeCompositionPlan` 用于文件预览和 PNG/JPEG 导出，不经过旧 `EffectiveTemplate` 布局。

Logo 在 Managed 按注册资源真实比例居中 contain，设计盒不随资源自然像素大小变化。当时的夹具使用明确的空 fallback 政策，测量和绘制保持同一字体、字号；缺字必须携带节点路径失败，不输出 `.notdef` 方框或借用全局队列。当前 v8 另外支持模板显式声明的有序 fallback，见下文生产接入范围。

矩形背景、内描边与圆角现在使用 Native 内部形状绘制。保留原始分数盒与有效 clip，以面积覆盖处理亚像素边缘和细条；内外 mask 的差形成内描边，半透明描边在角落不重复叠色。参数标签不依赖外部 SVG。旧 Divider 未携带 decoration 时保留原有整数绘制路径。

`ContainerCrossAxisDependencyTests`、`ContainerOutputContextTests` 和 `ContainerNativeRenderTests` 覆盖跨轴布局、du/pt、实际文字/Logo、标签装饰、半透明描边、裁切及预览/导出像素一致性。设置 `PARERGON_CONTAINER_RENDER_ARTIFACT_DIR` 后，像素测试会建立唯一的 `container-render-*` 子目录，保留 `classic.png`、`impression.png`、`overlay.png` 及对应预览图，复跑不覆盖先前成品。

第二轮验收日期为 `2026-10-27`：构建通过，六个容器测试类合计 151 项全部通过，相关 Gallery/旧布局回归 165 项全部通过。三个结构的预览与 PNG 导出逐像素一致，并已检查实际成品；分数坐标标签的四侧描边和缺字失败诊断均有回归用例。

## 第三段补充：最小画布比例与左右跨角

现有模板成品对照暴露了印象竖版左侧留白不足的问题，本轮补充通用构图声明，由印象模板启用：

- `ContainerLayoutDocument.Canvas` 使用 `ContainerCanvasPolicy`，可声明 `MinimumAspectRatio` 与 `WidthExpansionSide`（left/right，默认 left）。未声明比例时维持自然画布。
- `FrameContainerPlacement.Span` 默认为 `LayoutFrameSpan.Photo`；左/右可设 `Canvas`，以完整画布高度进行 Measure、Arrange、表面绘制和硬裁切。首版上/下不接受 Canvas，保持沿照片宽度，避免角区竞争和宽高测量环。
- 比例追加宽度只分配给指定的 content 左/右栏，并遵守其最终 max。静态目标为 none/border/fixed 时诊断；折叠目标在无需追加时保持零厚，需要追加时报告不可用，不借比例恢复。

先确定上/下厚度与完整画布高度，再测量左/右，每侧只测量一次；追加横向留白后由 Arrange 对齐根内容，不重测文字。最小比例使用最终向上取整的像素画布高度求所需整数宽，避免像素舍入使作品低于下限。照片尺寸、字号、du 比例不变，内容过高仍裁切，不联动增加上下边框。

印象模板启用 `1.05:1`、扩宽 left、左栏 Span=Canvas。此前 212 项容器验收及 174 项旧流程回归属于未启用这两项策略的上一轮结果；旧产物保留，新一轮结果与成品记录在[随包模板容器验证](bundled-container-validation.md)。

本轮构图补充验收：251 项容器测试及 174 项旧流程回归全部通过。除七组旧/新成品，还生成了 portrait 两项独立开关的控制图；跨角表面覆盖与照片内部像素保持均有实际像素回归。

## 当前生产接入与未覆盖边界

生产 Gallery 的调用链为 `GalleryWorkspaceViewModel` → `GalleryTemplateRenderService` → `TemplatePreviewService.BuildPlan` → `TemplateDefinitionEvaluator` → `ContainerNativePlanBuilder` → `ContainerNativeRenderer`。应用与字段事务使用同一计划构建验证真实照片，主预览、照片效果缩略图与导出使用同一套定义求值和物理绘制语义，不经过旧 `EffectiveTemplate` 布局。

新版序列化/验证器、逐属性文字级联、动态绑定与 visibility、严格字体 face 与显式 fallback、Logo Auto/None、图形自然比例、类型化相对 min/max、自动前景色和 glyph/line 分隔符均已接入。源照片按捕获的 EXIF 方向解释，目标上下文尺寸须与方向应用后的真实照片一致，不再只接受 orientation=1。

正式七套内置设计位于 `templates/`，每套为 `entry.json`、v8 `template.json` 和 v2 `capabilities.json`，与新版用户库共用生产管线。旧模板解释器、整套历史模板夹具及实时旧引擎对照均已退役。普通 Node/Placement 测试、v8 内置设计和 Native 物理绘制专项仍验证有效几何与像素不变量；生产不扫描旧用户库。第一、二段样例仍是内核夹具，第三段成品是历史重建对照，详见[随包模板容器验证](bundled-container-validation.md)。

模板 `formatVersion=8`、能力 `formatVersion=2`、库文档 `schemaVersion=2` 与 Native render contract 分别校验。本文第二段内部装饰使用 Native v9 的结论属于该阶段；当前 v8 模板生产链在打开照片前要求 Native render contract 10，以支持独立图形 opacity，不把模板版本号当 Native 协议号。

当前剩余边界如下，不能由早期内核或像素对照结果推断已完成：

- Gallery 目标照片尺寸目前等于方向应用后的原图尺寸，尚无可调输出尺寸流程。PPI 已参与 pt 字号几何，但未写入输出文件元数据；不能宣称完整的固定磅值文件交付。
- 共用计划构建限制画布为 6400 万像素，该限制也作用于 Gallery 应用与导出；独立生产预算、峰值内存、缓存压力及大图条带化仍需专项验收。大面积内部圆角装饰会建立临时图层，不能由小标签测试推断其预算。
- 整体 blurredPhoto 背景可用，InfoBar/容器局部 blurredPhoto 尚不支持。普通素材依当前注册表解析，资源版本锁和自动打包不属于首版；完整资源更新缓存失效需另行验证。
- Gallery 项目/Studio 恢复持久化、显式实例更新及覆盖迁移、Gallery 完整字段撤销/重做仍未完成。固定能力目录中的复杂值已有共用 typed 控件；跨照片字段 UI 和保持视觉尺寸的 du/pt 换算仍是独立边界。领域、界面和文件交付边界见[Gallery 模板流程](gallery-template-flow.md)，容器内核本身不实现这些会话契约。
