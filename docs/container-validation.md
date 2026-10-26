# 通用容器布局验证：第一段

本段验证 `model-contract.md` 第 8 节的布局行为。输入是已完成内容/样式求值的布局树，输出是 du 坐标下的盒与有效裁切范围；它不定义新的持久化格式。

## 验证入口

- `ContainerLayoutEngine.Measure` 区分 Definite 与 Intrinsic 约束，保留自然尺寸和子树测量结果。
- `ContainerLayoutEngine.Arrange` 按最终外盒安排子项，不重新求文字、资源或元数据。
- `ContainerPlacementResolver` 以目标照片长边 1000 du 为基准，独立求四侧厚度，再安排 Overlay。
- 根容器没有尺寸声明。尺寸只来自 Placement 和普通子项的布局输入。

支持 Stack / 显式 Grid、fixed/content/fill、min/max、fill 权重与上限冻结、padding/gap、对齐、空内容、裁切与已测量分隔符。四侧内容不跨照片四角；content 法向即使带 max 仍为 Intrinsic；Overlay 的参考框和裁切政策独立，不改变画布尺寸。重复身份、共享子树、循环、非法引用以及未确定轴上的父尺寸依赖均返回可定位诊断。

## 三种结构样例

| 样例 | 通用树 | 验证重点 |
| --- | --- | --- |
| 经典相机 | 水平 Stack，左侧纵向文字组 fill，右侧 Logo/参数组 content | 剩余空间分配、顺序、横竖图、换侧不旋转、不缩小内容 |
| 印象边框 | 左侧 content Placement，纵向 Stack 包含标题和两列 Grid；标签为带 padding 的文字容器 | 沿边长度固定、长值只扩展侧宽、达到 max 后裁切、标签内盒 |
| Overlay | content 大小的 Placement，普通纵向 Stack 文字行 | 缺失行折叠、锚点保持、参考与 clip、画布不被撑开 |

几何测试使用确定的叶节点尺寸；三个集成用例复用现有 `FontRegistry` 与 `NativeTextMeasurementService`，将真实字体测量结果转换回 du。设置 `PARERGON_CONTAINER_ARTIFACT_DIR` 时，这些用例还输出三个 SVG 盒模型图，供核对几何使用。

运行 `ContainerLayoutEngineTests`、`ContainerPlacementResolverTests` 和 `ContainerStructureFixtureTests`。原生测量集成用例需要已构建且能由运行器找到的 `watermark_text_measurement`；在 Windows 可将现有 `build/cmake/debug/native/watermark_core/Debug` 加入当前进程的 PATH。

本轮验证日期为 `2026-10-26`：应用与测试项目构建通过，上述三个测试类共 91 项全部通过，包含三个结构的原生文字测量集成用例。覆盖的回归边界包括空根与外部分配盒的区分、零宽 fill 轨道的 gap、有效祖先裁切以及小照片像素尺寸的 du 往返。

## 仍待推进

本段尚未替换 Gallery 的生产布局入口，也未迁移随包模板。样例用于检验统一容器表达，不要求复刻旧截图。现有模板和资源保留。

仍需接入新版定义/序列化/验证器、完整 OutputContext 与 du/pt 字号求值、文字样式级联、动态绑定与 visibility、图形 contain/资源诊断、容器装饰的实际绘制、原生绘制计划与预览/导出一致性，以及生产预算和缓存失效。当前叶节点已求值，尺寸声明的 min/max 使用 du；完整类型化相对上下限及输出上下文协议留给定义层接入。

Grid 当前验证可按两轴先后求值的布局；嵌套容器的复杂跨轴自然尺寸依赖仍需扩展验证。此类合法输入目前可能返回未确定轴诊断，不能据此认定它们在目标契约中非法。
