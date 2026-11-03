# 旧单页面实现退役：第一阶段迁移边界与基线

调查日期：2026-11-01。源代码基线：1c4bfcbb5c964fc06e76aeb6a84ffa53b3cb7e50。本阶段交付调查、逐文件处置清单和可复现的验证基线；不实施第二阶段的删除、移动、运行路径或格式变更。

后续实施进度见[第二阶段结果](migration/phase-two-results.md)、[第三阶段结果](migration/phase-three-results.md)、[第四阶段结果](migration/phase-four-results.md)、[第五阶段结果](migration/phase-five-results.md)及[第六阶段验收](migration/phase-six-results.md)。本文及逐文件清单保留第一阶段调查时的事实，已执行动作以实施记录为准；历史材料的阅读边界见[迁移记录说明](migration/README.md)。

## 1. 目标与判定依据

最终产品使用唯一的 Gallery / Studio 工作区、v8 模板库与照片实例链。旧单页面的模板浏览、编辑会话、模型和执行分支退出应用编译与发布；照片管理、元数据、视口、输出设置及 Native 绘制能力按实际依赖复用。

领域语义以 [model-contract.md](model-contract.md) 为准。兼容旧模板文件、旧布局像素结果和旧单页面交互不是本次目标；已经承诺保留的产品能力必须有明确承接，不能通过删除旧测试或隐藏控件宣布完成迁移。现有 v8 能力的真实限制见 [gallery-template-flow.md](gallery-template-flow.md#尚未覆盖的契约边界)。

本阶段形成以下配套清单，后续实施必须按条目核对，不按目录名整删：

| 文件 | 用途 |
| --- | --- |
| [UI 与会话清单](migration/ui-session-inventory.md) | 逐项功能承接、界面/导航/关闭依赖、精确删除候选与原地修改清单 |
| [管线与资源清单](migration/pipeline-assets-inventory.md) | 旧执行链、CLI、DI、共享类型与资源的处置及先决条件 |
| [测试处置说明](migration/test-disposition.md) | 测试迁移原则、混合文件与历史夹具的去向 |
| [逐文件测试表](migration/test-disposition.csv) | 已跟踪测试源码逐项分类、证据和后续动作 |
| [汇总文件动作表](migration/file-actions.csv) | 195 个条件删除候选的完整路径、所属范围、阶段与先决条件；本阶段无移动计划 |
| [基线报告](migration/phase-one-baseline.md) | 本轮实测、命令、报告位置、历史结果与未覆盖范围 |
| [基线机器摘要](migration/baseline-summary.json) | 当前测试数量、环境、文件检查及本机报告 SHA-256 |

## 2. 当前运行图与目标边界

当前正式入口并非独立验证页：App 初始化 WorkspaceViewModel，MainWindow 承载两个工作区，Gallery 构造时强制注入新版仓库、实例和渲染服务。当前依赖如下：

~~~mermaid
flowchart TD
    App --> WorkspaceViewModel
    WorkspaceViewModel --> GalleryWorkspaceViewModel
    WorkspaceViewModel --> StudioWorkspaceViewModel
    GalleryWorkspaceViewModel --> MainViewModel[旧 MainViewModel：照片能力与旧模板会话混合]
    MainViewModel --> OldEditors[旧模板浏览器、属性编辑器及预览调度链]
    GalleryWorkspaceViewModel --> GalleryInstanceService
    GalleryWorkspaceViewModel --> GalleryTemplateRenderService
    StudioWorkspaceViewModel --> TemplatePreviewService
    GalleryTemplateRenderService --> TemplatePreviewService
    TemplatePreviewService --> TemplateDefinitionEvaluator
    TemplateDefinitionEvaluator --> ContainerNativePlanBuilder
    ContainerNativePlanBuilder --> ContainerNativeRenderer
    ContainerNativeRenderer --> Native[共享 Native ABI、图像和文字绘制]
~~~

图表示当前产品链的主要关系；TemplatePreviewService 实际组织定义求值和计划构建。旧模板浏览器还通过 MainWindow.OnClosing、WorkspaceViewModel.CanSwitchWorkspace 等影响生命周期，不能只删左栏 XAML。

目标由 GalleryWorkspaceViewModel 组织新版库/实例/字段编辑与照片会话。照片会话承接照片集合、当前照片、选中集合、已加载源图、元数据覆盖、视口与导出状态；可以复用已有 ImageDataViewModel、OutputEditorViewModel 和服务，不建立通用框架。它不创建旧模板浏览器，不存储旧编辑会话，也不通过是否绑定 v8 的条件切换执行引擎。

## 3. 已确定的保留、替换与退役边界

| 能力 | 处置 | 实施边界 |
| --- | --- | --- |
| Gallery / Studio 工作区、草稿编辑与保存 | 保留现有新版实现 | 解除旧浏览器对导航/关闭的影响，保留 Studio 未保存保护 |
| 照片导入、选择、移除与胶片带 | 提取并复用 | 移除照片只移出会话，不删除用户源图；多选与当前照片分别保持 |
| EXIF 读取、照片元数据覆盖、语言和配置 | 复用 | 继续使用 ImageService、ExifTool、现有注册表与配置服务；旧用户模板目录继续不读取、不迁移、不删除 |
| 缩放、平移、适应窗口、源图生命周期 | 提取并复用 | 复用视口计算与已加载源图，替换旧模板专属预览请求和会话修订 |
| 输出格式、质量、路径、进度、取消 | 提取状态并保留通用规则 | 实际渲染统一走 GalleryTemplateRenderService；旧 ExportJob 与新版共用结果类型必须拆开处理 |
| 模板搜索、分类、候选选择与静态卡片 | 保留新版 | 浏览不修改照片；选中模板与已应用快照分离 |
| 应用模板、批量应用、实例隔离、最近一次应用撤销 | 保留新版 | 校验全部目标后原子提交；失败/取消/过期保留原实例；不自动跟随库更新 |
| 实例字段编辑与 Reset | 新版承接并补齐阻塞项 | 只编辑已发布能力；逐字段 Reset、整实例重置、最近一次应用撤销是不同语义 |
| 模板定义编辑、保存/另存/副本、结构编辑 | 仅 Studio 承接 | Gallery 退役库写入命令；Studio 成功保存不覆盖现存照片实例 |
| 旧模板加载/布局/覆盖/编辑会话 | 完成承接后退役 | 同时清理调用方、DI、测试和工具分支；不能仅移到另一个生产目录 |
| Native 物理绘制与共用几何/颜色/资源规则 | 保留 | 模板格式 v8 与 Native 协议版本独立；本轮不重写 C++ 核心或删除仍使用的协议字段 |
| 旧用户模板持久化和历史默认值注入 | 退役 | 不实施旧文件导入器；用户磁盘数据保留，不因源码退役触发清理 |
| 历史夹具、旧卡片清单与图像 | 条件退役 | 保留有用的静态对照和可追溯记录；在工具、测试及打包停止依赖后逐文件处置 |

## 4. 不能被“代码清理”掩盖的能力差异

这些条目已明确去向，但尚不代表实现完成。后续阶段不得默认接受功能丢失。

| 编号 | 当前事实 | 后续处置与阻塞范围 |
| --- | --- | --- |
| G1 | 旧 Watermark 有整体重置；新版提供逐字段 Reset 与最近一次模板应用撤销 | 将整体重置承接为清除当前实例覆盖，保留 snapshot 与来源，不从库重载；完成事务/输入缓冲/预览回归后再退役对应旧命令 |
| G2 | 新字段界面支持的 typed 值少于 schema；复杂颜色、padding、轴尺寸等并非都有编辑器 | 对旧可用且新版已发布为 editable 的必保留属性补控件和验证；hidden/readonly 继续尊重模板能力。按 UI 清单逐项验收，阻止以字符串框代替所有联合值 |
| G3 | 旧 Content/Typography 提供同一照片模板内多槽/多目标操作；新版字段 Apply 提交当前照片的 dirty 字段，没有等价多槽工具栏 | 承接同照片多槽内容/样式调整的有效行为；验证捕获目标与事务失败不提交。跨照片字段 UI 是既有未完成项，不能误称旧功能丢失 |
| G4 | 旧字号没有 du/pt 互转入口；新版可选择单位但不做保持视觉尺寸换算 | 保留字号调整、范围、复位与 PPI 缺失诊断；保持效果的单位换算单列既有未完成项，不作为删除旧字号实现的新增阻塞 |
| G5 | node.enabled 是节点属性；当前实例没有全水印开关，旧单页面也没有整实例开关 | 整实例开关属于参考图的新增产品目标，另行实现与验收；不作为退役旧实现的先决条件 |
| G6 | 窗口关闭仍提交旧 Logo/PhotoCorners 输入并请求旧浏览器关闭；当前新字段 dirty 缓冲没有独立关窗确认 | 第二阶段明确 Gallery 输入/在途任务的关闭政策并验证，保留已存在的 Studio 草稿保护；不能把旧浏览器确认声称为已有的新字段保护 |

完整 Gallery 字段撤销/重做、跨照片字段 UI、保持效果的 du/pt 换算、项目/恢复持久化、显式 UpdateInstance、可调导出尺寸、输出文件 PPI 元数据、大图预算、局部 blurredPhoto 仍是既有未完成项；整实例启用开关是额外产品目标。它们保留在独立待办中；本次不能宣称已完成，也不要求为退出所有旧代码而一次性扩展整个模型契约。G1–G3 中既有必保留能力及 G6 生命周期解耦是相关删除的先决条件。UI 分项清单的 G01–G07 是更细的任务编号，与本表 G1–G6 编号不是一一对应关系。

## 5. 文件动作、顺序与授权范围

两个源码清单区分三类动作：

1. 整文件删除候选：列明准确路径、目标阶段、外部引用和承接先决条件。
2. 原地修改：文件包含当前共享或新版能力，只移除旧成员、条件分支和注册。
3. 保留/暂缓：仍由新管线消费，或证据不足；不能扩大为整目录删除。

本阶段不执行候选动作。后续依据用户提供的 AGENTS.md 中“删除文件或目录”“批量重命名或移动文件”需明确同意的规则，以这份具体清单说明影响后统一确认。清单不包含用户照片、配置、用户模板文件、字体/Logo 个人资源和 Git 历史；也不授权 force push。

当前没有必须整体移动 Models/Templates、Services/Rendering 或 Native 目录的理由。需要改变共享类型位置时，应先完成成员拆分与引用核对，再列出逐文件移动映射；没有完整源/目标映射的批量移动不得实施。保留的通用类型暂处旧命名空间不影响第一阶段判定。

汇总动作表已核对 **195 个唯一、实际存在的文件路径**：应用源码 150 个（UI/会话 30、加载/模型 44、旧能力/事务 39、布局/调度 28、旧卡片缓存 9），旧预览资产 7 个、历史模板夹具 13 个、旧合同测试 25 个。所有行均为满足条件后才可删除的候选，不是当前可执行清单；混合模型和共享文件未混入整删列表。测试表覆盖全部 193 个已跟踪 C# 文件，分类为共享 30、新版产品 60、迁移/混合 56、历史对照 15、旧合同 25、辅助夹具 7。声明数和文件数均不等于实际运行用例数。

本阶段固定两个保留决策，避免后续扩大删除范围：

- settings.json 的现有读取、损坏文件备份、语言与全局偏好保留；Studio 新建草稿仍需的背景等默认值保留。旧默认值字段的瘦身不列为当前整文件退役前提，已有 snapshot 不因打开或 Reset 注入新默认值。TemplateEnums.cs、BackgroundSettings.cs、ExportJob.cs 先拆分仍使用的声明，不能整删。
- 资源注册表及已登记字体、Logo、图标继续作为新版用户条目可用输入；parameter-frame.svg 等“内置七套暂不引用”的登记资源保留。若另行精简资源，须单列对新版用户条目的影响和具体清单。

旧布局编辑能力按新版固定属性目录明确归属：frame 换边/span、画布比例、整体背景、InfoBar 背景、frame 边框、照片圆角由 Studio 定义编辑承接，退役 Gallery 的旧结构控件；Gallery 只编辑实际发布的 placement.thickness、overlay anchor/offset/size、container.*、非根 node.size、graphic.source/tint/opacity 等固定字段。不为恢复旧控件扩大 schema，container.radius 也不等于照片圆角。旧 shadow 无 v8 对应字段，按新契约退役其旧视觉算法；独立新增阴影需求不阻塞旧代码退出。准确属性路径见 UI 分项的所有权映射表。

| 阶段 | 关键动作 | 合入门槛 |
| --- | --- | --- |
| 2 | 删除旧模板 View、旧字段 UI 和 Dialog；保留 Output/EXIF/滑块；重接导航与关闭 | 不实例化旧浏览器视图，不访问其 Dialog/Close 状态；Studio 既有未保存保护保留，Gallery 新字段关闭政策明确且验证 |
| 3 | 提取照片会话，承接共享状态和资源释放；只保留新版实例；删旧 MainViewModel 与旧编辑 VM 闭包 | Gallery 不依赖旧宿主；G1–G4 的必保留能力有新版入口；回归测试不通过重新创建旧宿主绕行 |
| 4 | CLI、预览生成统一 v8；删除旧加载/布局/覆盖/导出路径及注册 | 实际旧类型不再进入应用程序集；旧格式明确拒绝；共享 Native 和注册资源正常 |
| 5 | 清理历史测试/夹具、旧卡片与发布要求，统一说明 | 删除每个文件有行为去向；不为历史测试复制整套旧引擎；发布清单只含当前资源 |
| 6 | 干净构建/发布、产品回归、真实桌面验收与依赖核对 | 功能验收通过且全部退役条目完成，过渡分支/适配器清零 |

各阶段同时迁移受影响测试，不将所有测试留到第五阶段。禁止用 Exclude/Compile Remove 隐藏旧源码代替退役，或只降低旧断言来消除失败。因原有测试只绑定旧结构而失效时，保留产品行为断言并迁移到唯一正式入口。

## 6. 第一阶段完成条件与交付限制

- 基线提交、平台、构建与测试选择均有记录；旧结果和当前复测分开。
- 共享能力有明确所有者；旧界面、会话、工具和模型有逐项处置及先决条件。
- 功能差异已映射到承接任务或既有未完成项，没有将保留旧执行链当作最终方案。
- 测试逐文件处置可追踪；混合职责文件明确拆分，而非一刀切删除。
- 删除候选均为准确文件路径；保留列表明确防止误删共用类型和资源。未决定的移动须先补映射。
- 后续验证除正向功能外，还检查旧类型不再编译/注册、旧 UI 不再创建、生命周期无旧浏览器依赖、照片对象不再持有双实例，以及 CLI 不再按模板版本走双路执行。

第一阶段完成只表示迁移边界与基线可审阅；不表示 G1–G6 已实现，也不表示旧代码已经退出。

本阶段已完成上述交付并核对清单。本轮筛选回归 587 项（586 通过、0 失败、1 项按设计跳过），完整 Debug 应用构建、测试项目构建及打包暂存检查均通过；具体命令和覆盖限制见基线报告。尚未执行候选文件删除、移动、生产代码重构或 Git 提交。
