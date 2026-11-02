# 模板、编辑、存储与浏览器

整理日期：`2026-10-29`。本稿整合模板生命周期和预设差异。资源注册见[资产管理](assets.md)，原生字段见[请求约束](render.md)，编辑控件见[界面开发](UI_Dev.md)。

本文前几节记录新版持久化、Studio 和预览入口，后续章节保留旧渲染工具的实现说明。Gallery/Studio 职责、数据结构、样式与内容解析、布局、保存及持久化统一以[完整模型契约](model-contract.md)为准；新契约允许破坏性升级，不要求保留本页旧章节的 v5/v6/v7 兼容、默认快照、全局格式开关、单位和交互规则。

## 新版持久模型与文档校验

`Models/Templates/Documents` 保存不可变的新版设计声明，`Services/Templates/Documents` 提供 `TemplateDocumentSerializer` 与 `TemplateDocumentValidator`。它们独立于旧 `WatermarkTemplate`、应用配置和已求值的容器绘制输入。集合使用 `ImmutableArray`，完整 snapshot 只有 definition、capabilities 和 contentHash；不包含照片文字、资源路径、defaultsSnapshot 或保存覆盖链。

库文档采用平铺包装：schemaVersion=2，templateId、name、description、tags、category、source、thumbnailId、currentRevision、entryVersion、createdAt、updatedAt 及可选 origin。currentRevision 为 `{ templateId, contentRevision, snapshot }`；其 templateId 必须与外层相同。definition.formatVersion=8、capabilities.formatVersion=2 分别校验，三者不能互相替代。版本计数的推进和并发提交由后续仓库事务负责。

`Deserialize` / `Serialize` 处理库文档，`DeserializeSnapshot` / `SerializeSnapshot` 处理完整快照；`DeserializeDefinition` 和 `DeserializeCapabilities` 用于独立声明读取，组合为候选后必须通过 `CreateSnapshot` 进行联合校验。`Validate(definition, capabilities)` 返回有字段路径的文档诊断，不加载照片、字体或输出 PPI。缺资源和缺 PPI 留给上下文就绪校验。

当前固定 schema 表达补充如下：

- Length 为裸数值 du 或 `{ ratio, reference }`；reference 使用 `parent.width / parent.height / photo.width / photo.height`。Offset 采用相同表达，允许有符号值。轴尺寸的 min 默认为 0、max 省略表示无上限，fill weight 默认为 1。
- 普通节点 size 省略等价于两轴 content，生成快照时显式归一化；InfoBar 根必须是 container 且不声明 size。普通节点默认 enabled=true、visibility="always"、emptyBehavior="collapse"；Placement 默认 keep、inset 四侧为 0，结构栏 span 默认 photo。
- Stack 默认 gap=0、mainAlign=start、crossAlign=center；Grid 显式 rows/columns 和 cell 行列。容器默认 padding/radius 为 0、overflow=clip、children 为空。Overlay 默认 anchor=topLeft、offset=0、clip=canvas，reference 必须显式声明。
- 样式省略、`{ mode: inherit }` 与显式类型值分别保留；font 的各属性独立声明。lineHeight 保存为 `"natural"` 或正倍数；共享样式通过 styleId 标识，没有样式引用链。
- 背景为 `solid { color }` 或 `blurredPhoto { blur }`，blur 为 0..100、缺省 50。图形设计盒使用 node.size，contain 不另设倍率；tint 缺省 none、opacity 缺省 1。颜色为 #AARRGGBB。
- Literal 片段为 `{ type: literal, value }`，Metadata 片段为 `{ type: metadata, field, formatter?, prefix?, suffix?, onMissing? }`；prefix/suffix 和片段 separator 缺省为空。formatter 为 text、number、dateTime 或 shutterSpeed，与规范字段的类型配对。number 的 format 缺省 G，最多 64 字符、标准精度不超过 99；unit 缺省 none，mm/s/ev/m/degree 仅用于对应原生数值的单位显示，不表示单位换算。dateTime 必需 format，最多 128 字符；shutterSpeed 的 precision 为 0..15、缺省 2。
- capabilities.allowedValues 保存该 property 的完整类型值，按固定属性目录检查；FontSize 使用 allowedUnits 和 ranges.du/pt，不使用无单位范围。节点/InfoBar 规则可限定 placementId，重复及展开后冲突均拒绝。

contentHash 只覆盖补齐固定缺省后的 `{ definition, capabilities }`；对象键 Ordinal 排序、数组保序，使用契约规定的数字与 Unicode 转义形式及 SHA-256。读写完整快照和库文档均核对 hash。未知/重复字段、显式 null、非法枚举或数值、孤立 Unicode 代理项均拒绝；内存候选与文件执行同一套检查。

文档编解码器本身不执行文件写入或资源解析。新版文件仓库和 Studio 保存会话见下一节；新版仓库是唯一生产模板存储入口，Gallery 与 Studio 共用同一份内置及用户目录。

### 新版仓库事务与 Studio 保存会话

`TemplateLibraryRepository` 实现 `ITemplateLibraryRepository`，目录由 `TemplateLibraryStoreOptions` 显式传入，不自动迁移旧库。每个条目保存为 `<templateId>.json`。Create 生成新的用户 GUID；Save、Rename、Delete 都要求预期 entryVersion。内置条目可读取，但三种写命令拒绝修改。Rename 只改文档元信息，不移动文件；Delete 只删除指定条目的 JSON，不清理素材或实例快照。

写操作先捕获并校验独立候选，再打开同目录固定的 `.template-library.lock` 文件，以 `FileShare.None` 持有跨进程租约。释放时只关闭句柄，不删除锁文件；进程退出后操作系统释放句柄，保留的文件不会形成过期锁。只对明确的锁竞争进行可取消等待，权限和其它 IO 错误直接返回。读取不建立或获取写锁，以 `FileShare.Read | FileShare.Delete` 打开文件，允许原子替换期间继续读完已打开的旧文档；单个坏条目、非法 UTF-8 和不匹配的文件身份分别报告，不阻塞其它有效条目。

租约内依次读取当前文档、核对 entryVersion、判断 no-op、计算新版本并提交。冲突抛出 `TemplateLibraryConflictException`，Latest 为最新完整文档，目标已删除时为 null；过期 expected 即使内容相同也不接受。新建的 contentRevision/entryVersion 都从 1 开始；内容 hash 变化才增加 contentRevision，任一持久修改增加 entryVersion。完全无变化的 Save 不写文件，也不更新时间戳。

候选写入同目录唯一临时文件，`Flush(true)` 刷盘后用原子替换更新已有文档，新建不覆盖现有文件。校验、写入、刷盘、提交失败及提交前取消不修改旧文件；临时文件清理失败也不会被加载为模板。提交完成后不再把取消报告为保存失败。预览与文件资源是否可用不参与该事务。

`StudioDraft.FromLibrary` 捕获来源、完整发布基线及用户条目的保存目标；内置打开没有可写目标，普通 Save 明确要求改用 SaveAs。`Create` 从完整快照和显式元信息创建新草稿，不读取应用默认；从实例或其它来源创建时需显式传入 source。工作定义、能力、元信息与输入缓冲均隔离。语义上尚未完整的工作设计可继续编辑，但保存必须通过快照校验；未提交输入必须先应用或丢弃。

`StudioSaveService` 的 Save、SaveAs、SaveCopy 对每个草稿串行写库。操作在等待前捕获 draftId、绑定代次、目标版本和独立候选；排队期间目标/版本改变的旧命令明确报过期，不改写新目标。成功 Save/SaveAs 采用实际写入的基线，SaveAs 改绑新条目。元信息按各字段最后编辑修订合并，写盘期间编辑后又恢复原值的输入也不会被回调覆盖；较新的内容和输入缓冲继续保持未保存。SaveCopy 不改来源目标、基线、元信息或脏状态。

关闭或重绑草稿后，旧回调仍返回已提交文档，但不接受为当前会话基线，也不操作工作区选择。新条目 origin 只记录捕获时的直接来源，不继承旧条目的 origin 链。实例覆盖物化见下文；恢复文件尚未实现。

### Gallery / Studio 工作区骨架

应用通过 `WorkspaceViewModel` 组合独立的 `GalleryWorkspaceViewModel` 和 `StudioWorkspaceViewModel`。`MainWindow` 只承担窗口控制、语言设置、工作区导航和退出协调。两个 View 常驻，切换只改变可见性，不重建照片实例、预览视口或 Studio 草稿。

`GalleryView` 直接绑定 `GalleryWorkspaceViewModel`，通过 `Session` 访问独立的 `GalleryPhotoSessionViewModel`，复用照片导入、胶片带、元数据检查器、输出设置和预览视口。模板内容与实例编辑由 Gallery 持有；旧 MainViewModel、浏览器和属性编辑 VM 已退役。Gallery 即使没有照片也不提供模板库保存、另存、重命名或删除；没有目标照片时不会创建隐形实例。隐藏或移除视图会释放预览指针捕获，重新挂载恢复订阅，照片资源仍由 DI 容器释放。

模板仓库、实例服务和 v8 渲染服务是 Gallery 构造的必需依赖，缺失时不回退旧布局。照片仅保留新版模板实例，不再提供旧应用方法、编辑会话缓存或双路转发。完整调用链、兼容保证和未覆盖边界见[Gallery 模板流程](gallery-template-flow.md)。

`StudioView` 提供模板库、结构树、属性检查器和样片预览区。`StudioWorkspaceViewModel.OpenDraft` 承载已捕获的独立草稿；已有未关闭会话不能被静默替换。退出检查在任一工作区都会包含 Studio 输入缓冲，取消退出保留草稿，确认关闭才结束会话。

### 结构分类与统一模板集合

生产内置模板位于 `templates/`，每套由 `entry.json`、`template.json` 与 `capabilities.json` 组成。`BundledTemplateLibraryRepository` 将其与新版用户文件仓库合并为同一集合；两个工作区读取相同的条目和完整快照，内置只读、用户条目可在 Studio 保存和管理。损坏条目单独报告，不阻止其他模板浏览或应用。

分类采用两级关系：`Frame` 下含 `Horizontal` 与 `Vertical`；纯边框直接归 `Frame`，`Overlay` 与 `Composite` 为独立一级分类。持久化仍保存一个分类键，层级用于浏览筛选；分类依据 Frame 和 Placement 结构统一派生，读写文档及 Studio 内容编辑时同步，不按模板名称、照片横竖或内容 Stack 方向判断。

| 定义中的放置结构 | 分类路径 |
| --- | --- |
| 没有结构信息栏或 Overlay；仅边框或照片 | Frame |
| 结构信息栏只占上/下侧，可有多个同轴放置 | Frame / Horizontal |
| 结构信息栏只占左/右侧，可有多个同轴放置 | Frame / Vertical |
| 只有 Overlay 放置，没有结构信息栏 | Overlay |
| 横竖结构信息栏共存，或结构信息栏与 Overlay 共存 | Composite |

未放置的 InfoBar 不影响分类；普通边框不会将 Overlay 变为 Composite。根容器从水平 Stack 改为垂直 Stack 不改变结构分类，移动 Placement 到另一轴或增加 Overlay 才可能改变分类。旧文档中的 `none` 或失真的分类在新版文档边界按实际结构归一化；分类属于条目元信息，不进入 snapshot 内容 hash。

当前七套内置为：Minimal（Frame）、Classic Camera / Card Frame / Blur Frame（Frame / Horizontal）、Impression Frame（Frame / Vertical）、Overlay Frame（Overlay）和 Travel Journal（Composite）。稳定标识、重建语义与目录统一说明见 [`templates/README.md`](../templates/README.md)。旧测试夹具 `tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/` 继续供历史格式测试和离线注册缩略图工具使用，生产模板集合只从 `templates/` 与新版用户库加载，不扫描旧用户库。

### 模板库浏览与管理

Gallery 与 Studio 复用 `TemplateLibraryBrowserViewModel` 的集合筛选：一级为全部、Frame、Overlay、Composite；选择 Frame 后可继续筛选全部边框、纯边框、Horizontal 或 Vertical。来源可选内置与用户、仅内置或仅用户；搜索匹配名称、说明与标签，多个空白分隔词逐项匹配。结果以内置优先、名称排序，显示结果数量和空结果提示。筛选与条目选择只改变库候选，不创建草稿或照片实例。

条目卡片展示名称、说明、标签、来源、分类路径、版本及受控 `thumbnailId` 对应的注册缩略图。v8 卡片由 `assets/template-previews/library-previews.json` 独立登记，使用 `v8.*` 标识与 `v8/*.png` 成品；默认 `TemplatePreviewRegistry` 在原清单之外附加加载此清单。旧 `template-previews.json` 保留给历史模板与离线生成工具。内置和用户条目采用相同展示方式，用户另存沿用设计的受控缩略图引用；卡片不是未保存草稿或每份用户设计的实时渲染。缩略图缺失不妨碍打开或应用模板。Studio 打开草稿后默认收起模板库，为结构树保留空间，仍可随时展开浏览。

Gallery 保留“应用到勾选照片”与撤销入口，没有目标照片时不可应用。Studio 可打开任意有效条目，并为用户条目提供重命名与删除确认；内置条目禁用这两项管理动作。管理命令带捕获的 `entryVersion`，发生并发修改时显示冲突，保留当前工作状态。重命名不改变设计内容修订，删除只移除库条目，不删除素材、不关闭当前独立草稿，也不改变已经应用到照片的快照。

保存、另存、副本及库管理成功后显示对应通知并更新 Studio 集合。`WorkspaceViewModel` 监听该集合变化，将 Gallery 候选库标记为待刷新；返回 Gallery 或在 Gallery 中等待 Studio 操作结束后自动刷新，Gallery 忙碌时延后到空闲。同步只更新库候选，不重新应用照片。其他进程或外部文件修改可通过“刷新”重新读取，当前没有目录文件监视。

### Studio 最小编辑与保存流程

新版仓库通过 DI 统一使用 `%LOCALAPPDATA%/Parergon/template-library`。旧 `user-templates` 存储已弃用，生产代码不再注册旧仓库、定义旧目录或执行模板迁移，也不读取、改写或删除旧文件。Studio 首次显示时加载新版库；单个损坏条目显示诊断，其他有效条目仍能打开。打开时重新读取所选条目的当前版本，再捕获完整草稿；加载和浏览不会建立空目录。

新建使用 `StudioDraftFactory`，生成一个底部 Placement、一个根 Stack 和一个静态文字节点，全部局部身份使用新 GUID。根文字样式显式为 Montserrat/400/normal、24du、natural 和黑色，能力规则为空，缩略图使用已有 `minimal` 标识。背景、未被底栏占用的三侧边框和型号符号化从新建时的应用偏好捕获一次；边框百分比按照片长边 1000du 换算。旧 shadow、Logo 倍率和具体 fontId 无对应新版默认字段，不隐式写入；旧 fallback 偏好缺少文案，新设计明确使用 hideSegment。打开、另存和复制均沿用来源设计。

结构命令由 `StudioStructureEditor` 在不可变候选上执行联合校验。界面可添加 Text、Stack 容器、Spacer、Rule、Icon 和 source=none 的 Logo，删除普通节点及子树，或在 Stack 同父子项间上移/下移。新增节点分配新 ID，重排保留 ID，删除同时清理对应后代能力目标，根不可删除或移动。Grid 新增使用首个空 cell，满格拒绝。布局面板提供目标容器、移除源节点后的插入下标及 Grid 行列，支持跨父移动和独立复制；布局转换明确按指定列数逐行映射全部子槽位，或转为水平 Stack。

基础属性入口保留名称、说明、节点启用状态、Stack 方向和间距，以及简单静态文字或无显式 formatter 的单字段绑定；复杂内容可在完整检查器中编辑。检查器按模板、条目信息、当前 InfoBar/Placement/节点、父槽位和 Gallery 能力分组，覆盖画布、背景、边框、共享/局部样式、字体和 du/pt、继承、复杂文字片段与格式器、可见条件、图形、Grid 轨道及全部固定属性目录能力。数值、枚举、布尔、可选声明、联合类型和集合各有类型控件，不以 JSON 文本代替属性界面；递归组折叠时不创建后代控件。身份与结构归属由结构命令管理，origin 和受控卡片引用保持原值。

所有属性缓冲单独参与脏状态，应用前整体校验名称、内容和能力，失败保留非法数值文本、完整输入和原工作设计；完整检查器只合并实际修改的字段，不覆盖基础入口对其他字段的修改。两个入口对同一属性、集合或联合类型产生不同结果时明确拒绝，不以其中一组输入覆盖另一组；相同值可共同应用。切换节点或放置前须应用或放弃输入；新建、打开和关闭遇脏草稿时须取消或明确放弃。新增共享样式 ID 和能力允许值的类型在输入重绑时保持稳定。

保存、另存为和保存副本直接调用 `StudioSaveService`；保存先应用有效输入，内置条目普通保存转入另存命名。版本冲突保留草稿和旧基线，提示另存或重新打开，不自动重绑覆盖。保存期间可以继续输入或切换 Gallery，输入应用、结构命令、撤销/重做和关闭暂缓至写操作结束，成功回调保留较新输入。另存成功才改绑，保存副本保留来源名称、目标、基线和脏状态。快捷键为 Ctrl+N、Ctrl+S、Ctrl+Shift+S、Ctrl+Enter，Escape 取消当前 Studio 对话框；设计撤销/重做为 Ctrl+Z、Ctrl+Y / Ctrl+Shift+Z，文本框内保留自身的文本撤销行为。

结构和完整属性编辑、保存重开、真实样片预览与草稿应用到照片已接通同一 v8 链路。

### Studio 属性浏览与编辑反馈

常驻工具栏提供新建、打开当前库候选、模板库展开开关、撤销/重做与保存；另存、保存副本和关闭收进“更多”。模板库收起后仍可执行高频命令，打开按钮的提示显示当前库候选名称。右侧先呈现所选节点的常用编辑，再展示分组检查器；模板名称与说明保留在可展开的模板信息区。

检查器提供常用、布局、文字样式、模板设计、模板信息、Gallery 能力与全部属性分组，以及跨组属性搜索。分组和搜索复用原属性编辑器，不创建另一份输入或改写 buffer key；同草稿重建保留浏览分组和搜索，切换草稿重置。搜索展示匹配字段所在的原始属性分支并展开匹配路径，保留可选声明和继承门控，不让搜索结果绕过“指定”或“继承”。

属性解析错误携带具体字段，联合 schema 校验错误尝试映射到当前检查器；可定位时切到对应分组、清除搜索、展开路径并标记字段，视图滚动并聚焦输入。基本名称、Stack 间距和元数据字段错误也可定位；底部提供重复定位入口。输入变化、丢弃或草稿更换后清除旧定位。无法映射的错误仍显示完整诊断，不猜测目标或改变节点选择；预览诊断与编辑错误分离，PPI 错误有独立定位入口。

标题状态区分未打开、保存中、输入待应用、修改未保存、内置模板与已保存；提示说明当前保存目的地及预览是否仍为上次应用版本。待应用区明确说明保存会先应用有效输入。保存期间新增输入继续显示待应用，保存副本也不会把来源草稿标成已保存。这些提示不改变草稿基线、修订或事务规则。

当前预览仍是已求值图片展示，本轮未加入画布直接选中、拖动、缩放/平移或吸附；持久恢复与实例迁移等边界仍见[Gallery 模板流程](gallery-template-flow.md)。

`2026-10-30` 在 Windows Debug 下构建通过；Studio、工作区及 Gallery v8 相关回归共 **210 项通过，0 失败、0 跳过**。包含属性搜索的输入/继承门控、字段与 schema 路径定位、折叠后重新聚焦、切换草稿后的过期定位隔离、保存中新输入保留，以及真实照片预览、保存重开、草稿应用和导出。已检查 1280×780 的实际控件截图；报告与截图是本地构建产物，不作为跨平台实机验收结论。构建仅有 NuGet 审计网络不可用的 `NU1900` 警告。

在已准备匹配 Native DLL、ExifTool 和实拍数据后，可按以下命令复跑：

```powershell
dotnet build tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj --no-restore --nologo
$env:PATH = (Resolve-Path 'build/cmake/debug-tests/native/watermark_core/Debug').Path + [IO.Path]::PathSeparator + $env:PATH
$env:PARERGON_STUDIO_REVIEW_DIRECTORY = Join-Path (Get-Location).Path 'build/studio-interaction-review'
& '.\build\bin\Parergon.TemplateContractTests\debug\Parergon.TemplateContractTests.exe' -class '*Studio*' -class '*WorkspaceNavigationTests' -class '*WorkspaceLibraryRefreshTests' -class '*GalleryV8*' -noLogo -xml 'build/studio-interaction-final-results.xml'
```

### Studio 编辑事务与历史

`StudioDraft.CaptureEdit` 同步捕获当前 Definition、Capabilities、Metadata、编辑修订及输入/保存绑定代次；`CommitEdit` 联合校验完整内容和条目元信息后一次提交，一次增加 editRevision 并清除该次捕获的输入。校验失败、草稿不符、已关闭、编辑或保存绑定过期、期间输入改变（包括改后恢复）时，内容、输入和历史均不变。Studio 可提交完整设计及 Gallery 能力政策，不受 readonly/hidden 的实例编辑权限限制；实际资源解析及照片上下文诊断仍由预览负责。

界面属性应用与结构命令统一使用上述入口。每个草稿保留最近 100 条命令历史，恢复 Definition、Capabilities、相关元信息字段及 nodeId/placementId 选择身份；撤销/重做继续增加修订，不回退保存目标或保存基线。选择的节点必须属于对应放置引用的内容树。保存不清历史，脏状态始终比较最新成功保存基线；另存采用的新名称、origin 等若未被该条编辑命令修改，则不会被内容撤销覆盖。无变化提交不占历史，也不清除重做分支；新编辑替换重做分支。存在输入缓冲时须先应用或丢弃；低级 `UpdateContent` / `UpdateMetadata` 保留草稿修复能力，实际改变时清空历史，避免绕过事务后恢复过时状态。

结构内核的 `UpdateChildLayout` 只修改指定父容器的直属子槽位，Grid 行列和对齐显式提供；`ConvertLayout` 要求每个现有子节点恰好一份新槽位配置，保留节点身份和顺序；跨父 `MoveNode` 的插入下标以源节点移除后的目标集合为准，保留整棵子树身份与能力声明。根移动、循环、重格、非法槽位及转换后失效的能力规则均整体拒绝。跨 InfoBar 移动不猜测放置专属能力的新作用域，失效时须由后续显式映射流程处理。

`StudioCompositionEditor` 生成节点/子树复制及 Placement/InfoBar 生命周期的独立候选。节点复制分配全部新 nodeId 并复制相应能力；普通复制 Placement 分配新 placementId、infoBarId 和全部节点身份，关联复制只新建放置并重写其专属规则。ID 映射按 node:/infoBar:/placement: 区分身份域。分离共享放置保持 placementId，深复制内容并迁移该出现的专属能力，同时保留其他出现的原内容与规则。界面显示共享提示，同栏内节点复制和移动保留当前出现的选择。

新建内容可以先保持未放置，再显式放到所选空闲侧或作为 Overlay。已有侧栏不被复制或新建静默替换。移除 Placement 时 frame 侧设为 none，清理放置专属能力；存在引用它的 Overlay 时默认拒绝，只有“连同依赖叠加一起移除”才一并移除。未使用内容树保留供后续编辑或显式移除；仍被放置引用的 InfoBar 不可删除。上述操作均通过相同联合验证、草稿提交与撤销入口，不写库或修改 Gallery 的旧实例。

Studio 的“应用到勾选照片”先应用有效属性输入，再同步捕获完整快照、条目元信息和 draftId。Gallery 捕获照片目标集合及输出上下文，全部照片验证成功且修订未过期后一起建立新实例，来源只记录 draftId，覆盖为空；应用不建立保存基线、不伪装库发布身份。取消、失败、目标移除、实例/元数据/PPI 过期均保留原实例，成功应用可沿用 Gallery 撤销。应用期间继续编辑 Studio 不改变在途快照，回调保留较新诊断；只有草稿会话、修订、绑定和输入均未改变才自动切到 Gallery，关闭协调器会取消其在途操作。

### 新版定义求值与 Studio 预览

`TemplateDefinitionEvaluator` 将完整 v8 snapshot、类型化照片元数据和 `ContainerOutputContext` 转成容器布局与绘制输入。它先联合校验并捕获快照，再按每个 Placement 实例化独立的出现身份；共享 InfoBar 的不同放置不共用可变颜色、测量或选择状态。未放置、禁用或条件不可见的内容不解析运行时字体、图形和绑定。

样式逐属性执行模板根、InfoBar、根容器及后代级联，保留 missing、inherit 与显式值的区别。字体按 familyId、weight、slant 严格匹配已注册 face，显式 fallback 按声明顺序用于缺字，不使用系统字体、默认队列、近似字重或合成字形。元数据绑定执行声明的 locale、数值/日期/快门格式及缺失策略，0 不是缺失，任何参与片段的 Error 优先于 hideNode。ExifTool 后端失败通过 `ImageMetadata.ReadError` 传递，不伪装成字段缺失；真实照片上下文无法确认方向时预览明确失败。Logo None 不占位，Icon 通过独立注册表解析。

容器链保留相对 min/max、Overlay offset 直至对应参考盒确定，Grid 行列间距分别求值。图形按设计盒及素材比例 contain；文字行高、glyph/line 分隔、Frame 边色、容器内部装饰、Rule 描线及图形 tint/opacity 进入最终物理绘制计划。Native 契约 10 增加独立图形 opacity，在私有图层上改变 alpha，不修改彩色素材或资源缓存。

自动前景色在布局完成后按 photo 或各 placementBackground 分组，在不含容器装饰、文字和图形的基底上取 8×8 样本，以黑/白对比度的 10% 分位值评分，平局取黑色。InfoBar 表面参与 placementBackground，嵌套容器背景不参与；透明样本以白色评分，不改输出底色。

`TemplatePreviewService` 先按应用 EXIF 方向后的原图目标尺寸与显式 PPI 求完整布局，再缩放已完成的物理绘制计划生成显示位图。显示代理和屏幕 DPI 不重解释 du/pt，参与 pt 文字而缺 PPI 会给出预览诊断。预览布局目前限制为 6400 万像素，超限明确失败，不缩改设计；输出文件 PPI 元数据写入仍待接入。整体 blurredPhoto 背景可用，InfoBar/容器局部 blurredPhoto 当前明确报告上下文未支持。

Studio 可选择 JPEG/PNG 样片、输入可选输出 PPI 并刷新；已应用的结构、内容或能力变化自动产生新请求。样片、PPI、位图和预览诊断不计入草稿脏状态；旧请求、取消和关闭后的回调不能覆盖当前预览。预览失败独立于保存结果，未应用输入不进入预览。

七套正式模板位于 `templates/`，定义与能力分别为 v8/v2 声明；`classic_camera` 保留稳定身份 `builtin.classic-camera-v8`。`BundledTemplateLibraryRepository` 拒绝用户文件冒名或重复内置身份。Studio 从内置模板打开后须另存为新用户条目。经典相机包含相机/镜头身份、自动 Logo、焦段、光圈、快门、ISO 和日期；其余设计通过同一求值、预览、保存重开及 Gallery 应用链路加载，不按模板 ID 切换布局算法。

### Gallery 新版实例、覆盖与逐照片导出

`Models/Templates/Gallery/GalleryWatermarkInstance` 持有照片身份、新 instanceId、发布来源、完整独立 snapshot、条目展示元信息及完整稀疏 overrides。浏览模板只改变候选；Apply 捕获当前勾选的照片，逐照片执行目标上下文校验，全部成功后一起替换为新实例，覆盖为空。捕获后照片选择变化不改写在途目标；照片被移除、实例修订、元数据覆盖或输出 PPI 变化时拒绝提交。最近一次模板应用可以撤销并恢复原实例及调整。库条目的发布、重命名或删除不改变已捕获内容。

`GalleryInstanceService` 只接受固定属性目录的 typed 值，联合校验目标、能力、范围、允许值及字号单位；readonly、hidden、未声明属性和重复目标均拒绝。节点及 InfoBar 字段按 placementId 展开，保留每个出现的独立覆盖。Reset 仅移除对应覆盖；显式 inherit、false、0、空文字、Logo None 和与当前默认相等的显式值不会被当作 Reset。缺少样式与显式 inherit 保持区别。字段候选先通过照片上下文校验，再按预期 editRevision 提交；批量提交先核对全部修订，失败全批不变。

首轮 Gallery 控件涵盖文字/单字段绑定、du/pt 字号及继承、Auto/None/注册 Logo，以及简单布尔、数值和字符串。复杂文字保留所有片段、格式器、前后缀及缺失策略，明确选择新内容类型才替换。其余固定目录属性可由领域服务处理，界面暂不提供复杂轴尺寸、背景、描边及 Placement 联合值控件。字段输入按实例保留，切换照片后可返回继续；非法输入或上下文失败不改变覆盖和快照。

`GalleryTemplateRenderService` 复用 v8 求值及容器计划，作品预览、照片效果缩略图和导出都先按原始定向尺寸与项目输出 PPI 求布局，再缩放显示。屏幕 DPI 与代理大小不参与 du/pt 求值。照片元数据覆盖独立于模板覆盖，在各自照片读图后应用。旧请求、取消及关闭后的预览不会提交；缩略图并发上限为 2，失败回退照片原图缩略图，当前作品预览保留完整诊断。资源更新后可显式刷新预览。

导出批次同步捕获每张照片的已物化快照、元数据覆盖、PPI、路径及任务格式/质量，后台只使用捕获内容；不借用当前活动照片的模板。逐照片记录成功或失败，取消保留已经完成的输出；命名继续使用 `_watermarked` 与编号，遇到竞争换名重试，已有文件不覆盖。目前目标照片尺寸为应用方向后的原尺寸；输出文件 PPI 元数据写入、可调导出尺寸及 Gallery 项目持久化尚未提供。

“从照片效果创建 Studio 草稿”捕获已提交模板覆盖，不固化照片文字或自动解析品牌。共享 InfoBar 按出现配置分组，配置不同才分离内容树并生成确定性的独立 ID，重写引用、能力并返回 ID 映射；相同配置可继续共享。新草稿没有库保存基线或保存目标，来源记录 instanceId；样片路径、独立元数据覆盖和 PPI 只进入预览上下文。已有 Studio 脏草稿时复用确认流程，取消保留旧草稿，确认后才切换与刷新，不改变原照片实例。

## 模板定义与版本

本节及后续旧渲染章节保留 `tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/` 的 v5/v6/v7 历史说明；新建生产模板应使用根 `templates/` 中的 v8 定义与 v2 能力。

模板 `JSON` 描述与渲染器无关的水印意图，不包含界面状态、当前照片元数据值、像素缓冲或物理文件路径。定义与匹配能力声明分别保存在每个模板目录的 `template.json`、`capabilities.json`。

| 格式 | 当前规则 |
| --- | --- |
| 模板 `formatVersion: 7` | 新模板使用，Logo 按素材比例选择基准容器，信息栏级 `logoBaseScale` 定义设计倍率、`logoScalePercent` 保存用户调整 |
| 模板 `formatVersion: 6` | 继续接受，支持内容撑开布局、图标、圆角和新增颜色行为；保留逐项 Logo 高度 |
| 模板 `formatVersion: 5` | 继续接受，保留原尺寸框架行为 |
| 模板版本 `1..4` | 拒绝；需要明确的人工视觉迁移，不猜测旧结构 |
| 能力 `formatVersion: 1` | 声明可编辑、固定或隐藏属性，以及目标、范围与允许值 |
| 用户文档 `schemaVersion: 1` | 单独的持久化包装，不等同于模板版本 |

模板属性使用 `camelCase`。四侧 `frame.top/right/bottom/left` 各声明 `border`、`infoBar` 或 `none`；信息栏内容位于 `infoBars`，结构侧或覆盖层用 `infoBarId` 引用，放置方向不旋转内部内容坐标。

## 应用配置与模板默认值

仓库 `config/defaults.json` 随应用部署到 `AppContext.BaseDirectory/config/defaults.json`；用户覆盖保存在平台 `LocalApplicationData` 下的 `Parergon/settings.json`，Windows 路径为 `%LOCALAPPDATA%/Parergon/settings.json`。两份配置使用 `schemaVersion: 1`，用户文件只保存相对随包默认值的覆盖，读取不创建用户文件。

用户配置损坏、字段无效或版本不兼容时，读取回退到随包默认值；之后首次修改设置前，先将原文件完整备份为同目录的 `settings.json.invalid-<guid>.bak`。备份失败则保留原文件并报告保存失败。

`global` 管理应用级行为，当前 `global.cameraModelSymbols` 默认为 `false`，是所有模板共用的型号符号化开关。`templateDefaults` 提供模板可覆盖的默认值；随包配置先合并用户配置，再由模板显式值及运行时编辑覆盖。模板不能覆盖 `global.cameraModelSymbols`。

只对以下可选属性提供默认值，不补造 `canvas`、`frame`、四侧类型、项目标识或文字字体等必需结构：

| 范围 | 默认值处理 |
| --- | --- |
| 已声明的 `background` 对象 | 只补缺失的 `mode`、`blur` |
| `metadataDefaults` | 对象省略时补默认对象，已声明时只补缺失的 `onMissing` |
| `infoBars[]` | 补缺失的 `backgroundColor`、`defaultFontId`、`itemGapLogical`、`rowGapLogical`、`autoForeground`；颜色和字体默认值为 `null` 时不注入 |
| v7 的 `infoBars[]` | 补缺失的 `logoBaseScale`、`logoScalePercent`；标准值 `1`、`0` 沿用已有模型缺省行为 |
| 边框与整体背景 | `borderPercent`、`borderColor`、`background`、`backgroundShadowPercent` 继续经 `BuiltInTemplateDefaults` 在有效模板构建时解析；不把边框字段或整个缺失的 `background` 对象提前补进模板定义 |

缺失属性才参与回填，显式 `false`、`0` 不会被当作缺省覆盖。`null` 继续遵循各字段既有的可空或继承语义，例如边框可空值、整体背景由构建器解析；不接受 `null` 的字段仍校验失败。部分对象可补可选子字段，不意味着所有属性都可省略。

已保存用户模板继续使用其定义和 `defaultsSnapshot`，不因应用默认值变化重写基线。型号符号化属于独立的全局显示设置，不写入或冻结在 `defaultsSnapshot`，切换也不产生模板未保存修改。

## 尺寸与覆盖优先级

`canvas.coordinateSystem` 使用 `percent`，`canvas.visualReference` 使用 `longEdge`。旧 `canvas.fixedLayout` 与 `canvasLongEdge` 已停止支持，读入时明确报错。

以参与布局的照片长边 `L` 为基准，普通逻辑视觉单位等于 `L / 1000` 像素；画布因内容扩展后仍使用同一 `L`。文字字号先用 `fontSizePt × 96 / 72` 转为逻辑尺度，再应用长边缩放与放置局部尺度，最终原生只接收物理 `fontSizePx`。

v7 的 `infoBars[].logoBaseScale` 是模板设计属性，必须为正数，缺省继承应用默认，标准值为 `1`，沿用标准缺省时序列化省略。`infoBars[].logoScalePercent` 是相对设计尺寸的用户调整，使用 `-75..75` 整数，标准缺省为 `0`。经典相机的设计倍率为 `1`，印象边框为 `1.5`，滑动条默认均为 `0%`，设计倍率不占用用户调整范围。

Logo 按原始宽高比选择 `assets/logos/logos.json` 的基准容器，当前清单中小于 `1.8` 使用 `48×48`，其余使用 `80×20`。处理顺序为 `容器等比完整适配 → logoBaseScale → (1 + logoScalePercent / 100) → L / 1000 × localScale → 布局边界适配`。容器规则支持追加阈值，详见[品牌图形注册](assets.md#品牌图形注册)。连接符以可见 Logo 的最大目标高度同步调整，装饰图标独立。目标尺寸同时参与自然行高和标签/值布局的内容扩容测量，再进行中线对齐和防溢出适配。滑动条默认值、按 `infoBarId` 保存的运行时覆盖及双击复位共用 `logoScalePercent`；复位不改设计倍率。v5/v6 继续使用旧的逐项 `logoHeightLogical`。

```text
已合并的 templateDefaults / BuiltInTemplateDefaults < TemplateDefinition < RuntimeTemplateOverrides
```

右侧覆盖左侧。`RuntimeTemplateOverrides` 是相对原定义的稀疏配置，不改写模板文件，也不把已解析的照片文字或几何反向保存成定义。

`canvas.infoBarSizeReference: "longEdge"` 可让原尺寸版本 `6` 的结构信息栏厚度以长边为准；省略、`null` 或 `imageAxis` 沿用放置所在照片轴。版本 `5` 不接受该字段。模板厚度和运行时厚度必须使用相同基准；省略可空字段保持既有快照哈希稳定。

`background.mode` 可为 `white`、`black` 或 `blurry`，实际编辑选项受能力限制。模板 `blur` 使用 `0..100`，运行时在编辑边界转换为归一化强度；原生算法见[模糊背景](frame.md#模糊背景)。

## 标准信息栏网格

顶层项目支持 `text`、`logo`、`divider`、`connector`、`combination`，版本 `6` 增加 `icon`。项目声明稳定 `id`、从 `0` 起的 `row`、至少为 `1` 的 `rowSpan`、`left/center/right` 列锚点和组内唯一 `order`。

组键为 `(row, rowSpan, column)`，`itemGapLogical` 表示组内水平间隙，`rowGapLogical` 表示逻辑行之间的统一间隙。左组与中组按升序向右增长；右组的最低顺序贴近右锚点，后续项目向左增长。列是锚点，不是横向裁切单元。

当前 `InfoBarGridResolver` 采用紧凑自然行高：每行由 `rowSpan: 1` 项的文字度量与非文字高度贡献确定，内容组连同行间距在可用高度内整体居中。每个逻辑行必须有单行尺寸贡献；跨行项目占用已有行跨度，不单独决定自然行高。

```text
rowCount = max(item.row + item.rowSpan)
groupHeight = sum(naturalRowHeights) + rowGapPx × (rowCount - 1)
groupTop = contentBounds.y + floor((contentBounds.height - groupHeight) / 2)
```

旧文档的等分行高公式不再描述当前托管实现。横向裁切覆盖整个内容宽度，纵向裁切为项目行跨度与内容区域的交集。允许溢出，不自动缩小、重排或改变用户尺寸。

`Combination` 不允许嵌套，当前只容纳纵向文字叶项，作为一个外层普通项目参与网格。叶项共享组合确定的横向基准，可设置自身文字与样式，不改变外层行定义。

`optional: true` 保留稳定项目标识，允许运行时启用或禁用；配合 `active: false` 声明默认关闭。省略 `optional` 按 `false`，省略 `active` 按 `true`，非 optional 项不能声明 `active: false`。未激活项目在尺寸、间隙、网格与原生计划前过滤。元数据缺失按 `onMissing` 处理，与项目是否激活是两个不同概念。

## 字体、图形与颜色引用

文字必须声明 `font.fontId` 与 `font.fontSizePt`。完整标识如 `font.montserrat.bold` 直接指定资源；变体键如 `regular`、`bold`、`bold-italic` 继承信息栏完整 `defaultFontId` 的字体族。变体键没有完整默认标识时无效。

有效模板展开继承后的完整标识，保存定义仍保留原声明；运行时字体选择使用完整标识。`font.bold`、`font.italic` 默认 `false`，分别请求附加样式；已有真实粗体或斜体不重复施加同种变换。

运行时样式覆盖可空：`null` 继承，`false` 明确关闭附加样式。定义默认 `false` 与运行时默认 `null` 在序列化时省略。选择与绘制见[字体资产](assets.md#字体成员真实字重与样式)和[文字工具栏](UI_Dev.md#文字工具栏)。

图形定义引用 `assetId`，注册表提供实际路径、格式和尺寸。v7 的显示大小由容器、信息栏设计倍率及用户百分比共同决定；v5/v6 保留逐项逻辑显示高度。显示保持真实比例，运行时可独立修改大小或来源。

Logo 的默认来源由 `optional` / `active` 决定，不另设模板项 `source` 字段。`optional: true` 且 `active: false` 时默认 None；激活的 Logo1 默认 Auto，按照片厂商匹配资源，无需填写 `assetId`；激活的 Logo2 默认使用其 `assetId` 指定的注册资源，必须填写有效标识。关闭的 Logo 可以保留 `assetId`，但不会因此自动启用。Auto 仅适用于 Logo1。

要默认两个 Logo 都隐藏但保留界面调整，在 `primary-logo` 和 `secondary-logo` 项中分别声明 `"optional": true, "active": false`，同时保留 `logo.1.source` / `logo.2.source` 能力并设置 `mode: "editable"`、`allowNone: true`。Logo1 若需提供 Auto 选项，设置 `allowAuto: true`。首次加载和来源复位均读取各项默认值；用户选择 Auto 或注册资源后可启用默认关闭的槽位，选择 None 可关闭。用户选择以独立覆盖保存，已保存用户模板继续使用自身定义快照中的激活状态。默认 None 不隐藏选择器或大小滑条，大小复位仍只调整百分比。

标准 `logo-connector` 仅在同一布局组有两个可见 Logo 时参与测量；标准 `metadata-divider` 在同组已声明 Logo、但没有可见 Logo 时也在测量前过滤，避免空白占位和孤立竖线。其它分隔线以及无 Logo 声明的布局不受影响。

颜色使用 `#AARRGGBB`。启用信息栏 `autoForeground` 时，运行时显式颜色优先于模板显式颜色，二者均优先于自动色；旧保存快照中的显式色继续保留。单色图形、连接符与动态标签可共享自动意图，算法统一见[自动前景色](color.md#自动前景色)。

## 元数据字段与格式化

模板仅接受规范 `MetadataField v2`，不能绑定原始 `ExifIFD:*`、`XMP-*`、`Composite:*`、厂商私有标签、图像尺寸或旧 `capture.*` 曝光名称。

| 分组 | 可绑定的规范字段 |
| --- | --- |
| 相机 | `camera.make`、`camera.model` |
| 镜头 | `lens.make`、`lens.model` |
| 曝光尺寸与时间 | `exposure.focalLength`、`exposure.focalLength35mm`、`exposure.aperture`、`exposure.shutterSpeed` |
| 曝光参数 | `exposure.iso`、`exposure.compensation`、`exposure.mode`、`exposure.program`、`exposure.meteringMode`、`exposure.flash` |
| 色彩 | `color.whiteBalance`、`color.colorSpace` |
| 拍摄时间 | `capture.dateTimeOriginal`、`capture.offsetTimeOriginal`、`capture.subSecTimeOriginal` |
| 定位 | `gps.latitude`、`gps.longitude`、`gps.altitude`、`gps.direction` |
| 其他 | `image.orientation`、`software.name`、`author.artist`、`author.copyright` |

文字内容包含有序元数据或字面量片段，托管 `MetadataTextResolver` 先解析缺失策略、格式和前后缀，再提供最终文字。未指定的缺失策略继承应用 `templateDefaults.metadataDefaults.onMissing`，标准值为 `hide`，需要占位时显式配置 `fallback`。

| 显示规则 | 行为 |
| --- | --- |
| 焦距与等效焦距 | 四舍五入为整数 |
| 光圈 | 保留一位小数，包括 `valueOnly` |
| 感光度 | 保持整数 |
| 快门 | 小于一秒且倒数距整数不超过 `0.5%` 时用 `1/N`，倒数为 `1` 显示 `1`；其他非整数秒保留一位小数，整秒保留整数 |
| 舍入 | 中点远离零，使用不随语言变化的数字格式 |
| 已知枚举 | 使用稳定英文显示值，未知值不产生文字 |

数值规则与图片信息面板共享，标签、单位、空格及用户前后缀仍由展示配置决定，类型化来源精度不变。

`camera.make` 可用 `valueFormat: "friendlyName"`，例如 `NIKON CORPORATION` 显示为 `Nikon`；未知厂商保留修剪后文本。其他字段不接受此格式。

`camera.model` 的符号显示只由 `global.cameraModelSymbols` 控制，默认关闭；模板中的旧 `valueFormat: "stylized"` 仅兼容读取，不能自行启用或关闭符号化，新模板无需声明。开关作用于普通元数据项及组合文字中的型号片段。

启用后按制造商及系列命名结构生成符号型号。当前支持制造商为 `NIKON` / `NIKON CORPORATION` 的 Z 系列，不维护具体型号清单：`Z 6_2` → `ℤ 6Ⅱ`、`Z fc` → `ℤ ƒc`、`Z50_2` → `ℤ 50Ⅱ`、`Z 5_2C` → `ℤ 5ⅡC`。保留可选的 `NIKON` 前缀，统一 `ℤ` 后一个空格，数字主体和尾字母保留；代际后缀当前仅转换已确认的 `_2`。缺失或其他制造商、未知结构及未支持代际保留原文，不反推制造商。已格式化的型号保持原样。此设置只作用于水印显示，不改写 EXIF、图片信息面板或编辑值；符号字形通过现有字体回退链解析。

Image Data 编辑相机信息时，匹配到原制造商会保留该制造商字段，同时将用户输入的完整名称保存为型号，不剥离品牌前缀。例如输入 `NIKON Z50_2` 后，型号显示为 `NIKON ℤ 50Ⅱ`；关闭符号化时显示 `NIKON Z50_2`。

主预览与缩略图按请求捕获格式化设置，布局测量和文字绘制共用该次设置。导出在批次开始时固定设置快照，即使配置随后变化，同一批次也不会混用两种型号文字。

`exposure.iso` 与 `exposure.aperture` 可用 `labelWithSpace` 显示 `ISO 400`、`F 8.0`；默认分别为 `ISO400`、`f/8.0`。光圈、快门和感光度可用 `valueOnly` 省略标签。重新选择字段时保留模板已声明的相应格式政策。

原始标签归一化见[图像元数据](image.md#原生与托管元数据)，外部读取边界见[第三方项目](third_party.md#元数据读取的运行边界)。

## 内容撑开布局

版本 `6` 左右信息栏可声明 `sizing: "content"`。百分比仅为最小厚度，允许省略或为零；实际尺寸取最小厚度与内容测量需求的较大者，高度不足时对称增加上下空间。局部尺度保持 `1`，画布扩大不再次放大内容。

`canvas.minimumAspectRatio` 可增加内容侧宽度；两侧均撑开时额外宽度优先补左侧。只做几何解析时得到配置下限；预览、导出、缩略图和视口尺寸都要测量内容，使用同一实际结果。

`infoBars[].layout.type: "labelValue"` 是专用两列布局，支持 `Logo/Icon/Text`，可用 `headerItemId` 指定独立头部。其余项目每行每列最多一个，`rowSpan` 为 `1`，列为 `left/right`。

该布局仅允许一个左右结构放置并配合内容撑开，不作为覆盖层。`paddingLogical`、`headerGapLogical`、项目间距与行间距共同参与测量；`headerAlignment/labelAlignment/valueAlignment` 支持 `start/center/end`，缺省为 `center/start/center`。数值墨迹垂直居中，头部在其上方。

## 动态图标

图标是固定模板装饰，不是可编辑品牌槽。动态参数外框可以声明标签，以下是图标项目中的标签片段：

```json
{
  "assetId": "icon.camera.parameter-frame",
  "heightLogical": 54,
  "label": {
    "text": "F",
    "fontSourceItemId": "aperture-value",
    "fontSizeScale": 0.8
  }
}
```

`label.text` 必须非空且单行；来源必须为同一信息栏独立文字项，不能跨栏、引用图标、图形或组合叶项。标签继承来源最终字体、粗斜体和颜色，字号乘以默认 `0.8` 的 `fontSizeScale`，范围为大于 `0` 且不超过 `2`。

同栏同素材的外框使用能容纳所有标签墨迹的共同尺寸，保持比例；`heightLogical` 是下限。原生得到普通图形和生成的文字标识 `<icon-id>.label`，该标识在信息栏内保留，不增加独立标签样式覆盖。

## 编辑会话与脏状态

本节保留已经退役的旧领域模型说明，待第五阶段文档收敛。旧宿主与编辑 VM 已在第三阶段删除，旧模型和执行服务已在第四阶段删除；当前 Gallery 使用照片实例、修订及独立输入缓冲，不执行下面的旧会话协调。

`TemplateEditSession` 按目录项标识独立保存状态，不能只用底层预设标识区分。多个条目可共享原定义，但拥有各自参数和草稿；重新选择条目恢复会话，不覆盖保存基线。

| 状态 | 所有权与语义 |
| --- | --- |
| `SavedOverrides` | 上次成功接受或写入的完整配置 |
| `WorkingOverrides` | 当前相对原始定义的完整覆盖，不是叠加在保存配置上的另一个补丁 |
| `ContentEditorState` | 未应用输入、当前编辑目标、样式状态与验证错误 |
| 默认快照与时间戳 | 用户条目的原始默认值与最后持久化版本 |

状态采用防御性复制，原始定义和集合按只读约定使用。已退役的 `MainViewModel` 曾将已验证覆盖、有效模板与预览修订保持一致，提交后和切换前同步会话；恢复草稿本身不改变实际渲染配置。

脏状态比较工作配置与保存基线，并包含未应用草稿；空覆盖容器不构成变化。比较保留稳定标识、片段顺序、显式与继承值、分隔符及自动图形来源的语义。

恢复已保存设置会丢弃未应用草稿，但保留编辑目标与样式编辑状态；还原预设默认是另一操作，对用户条目可能造成相对保存基线的新变化。拒绝选择保留原会话，临时加载失败也不销毁缓存会话。

## 编辑查询与批量提交

`WatermarkTargetIdentity` 只按 InfoBarId、ItemId、CombinationItemId、LeafId 四字段 Ordinal 判等。有效文本查询由 `EffectiveTextTargetLookup` 保持首项优先、非空白 ItemId 优先及缺项 null；普通项读取自己的 active，组合叶沿用既有 active=true。查询返回借用引用，不克隆、不验证，也不跨刷新缓存。

`ContentRuntimeOverrideLookup` 按原 `SingleOrDefault` 查找，重复身份仍抛异常；ContentOverride、ContentMode、SeparatorOverride 三字段各自 nullable。能力筛选、Hidden 顺序和默认内容物化由调用者负责，不把规则不同的遍历强行统一。

公开 `Apply` / `Reduce` 始终防御性克隆。仅 `ApplyBatch` 首次成功后尚未暴露的私有文字样式候选允许内部复用；首次成功之前的 NoChange 和非样式命令继续原防御路径。逐命令验证、Changed 后的中间 Build、错误优先级、集合顺序、PreviewImpact 并集和 checked revision 保持，失败不发布候选，批次成功只增加一次外部 revision。

配置比较与水印重置共用 `RuntimeTemplateOverridePayload` 的载荷规则，显式 false、0、空字符串仍为有效载荷，空容器不构成修改。重复身份组保留多重集匹配；内容事务和 Reducer 的规则不同，不直接套用这一共享判断。历史取舍和局部分配证据见[重构记录](refactoring.md)。

## 旧格式内存快照与历史测试

本节描述旧格式快照工具，供尚在使用的随包预设缩略图、照片编辑及显式配置的历史测试复用，不再代表生产模板库或旧文件兼容要求。生产持久化使用上文的 schema 2 仓库和 Studio 保存流程。旧 `UserTemplateStoreOptions` 必须显式传入目录，应用不注册旧仓库或 `UserTemplateService`，也没有旧模板默认路径。

| `UserTemplateDocument` 字段 | 含义 |
| --- | --- |
| `schemaVersion` | 当前为 `1` |
| `id` | 非空小写 `GUID N` 格式，同时作为文件名主干 |
| `name` | 去除首尾空白后 `1..80` 个字符，无控制字符 |
| `presetId` | 原始预设标识，等于基线定义标识 |
| `presetRevision` | 归一化定义、能力与默认快照的 `SHA-256` |
| `baseTemplateSnapshot` | 原始版本 `5/6/7` 模板定义 |
| `capabilitiesSnapshot` | 与基线一致的版本 `1` 能力 |
| `defaultsSnapshot` | 显式完整的模板默认快照，不包含全局型号符号开关 |
| `savedOverrides` | 相对原始基线的完整保存配置 |
| `createdAt`、`updatedAt` | 创建时间与单调前进的更新版本 |

另存用户条目仍保留原始预设与基线，生成新的标识和名称，不形成父子继承链。保存原始结构百分比，不把有效对象压平；图形来源保存 `auto/none/registered` 及稳定标识，槽号为 `1/2`，归一化强度为 `0..1`。

保存文字保留绑定、字面量、模式、活动状态、分隔符继承和组合叶项，不保存当前照片解析值。快照冻结定义、能力和模板默认值，不嵌入资产或冻结未来渲染器；全局型号符号化开关独立于该快照。

新增 `logoBaseScale` 不迁移已有用户文档：旧快照缺少该字段时按 `1` 处理，已有 `+50%` 等 Logo 覆盖保持原值，不静默改成 `0%`。重新启动更新后的程序并打开内置模板，可双击滑动条恢复内置默认 `0%`；用户模板复位到自身快照中的默认值，不采用最新内置模板的设计倍率。保存新用户模板时，设计倍率作为原定义的一部分随快照保存，用户调整仍保存在 `savedOverrides.infoBars[].logoScalePercent`。

`UserTemplateSerializer` 对读写都校验，不支持的版本、未知或重复字段、非法标识、空集合项、非法目标、路径冒充资源标识、缺少默认字段和基线哈希不符均拒绝，不静默修复或迁移格式。

历史仓库测试在各自显式临时目录中验证 `<id>.json` 的旧快照行为，不访问用户的旧模板目录。

写入先校验与序列化，再写同目录唯一临时文件、刷新到磁盘，最后原子移动或替换。提交前取消可终止，成功提交后返回成功；失败保留旧文件和保存基线，临时文件不进入目录项。

单个仓库实例串行操作，并在同一门控内检查预期 `updatedAt`，保护应用单例中的过期会话；这不是跨进程文件锁。批量加载逐文件报告错误并继续读取有效条目，目录级错误单独报告。

### 应用偏好迁移

仅保留旧应用的语言偏好迁移与应用偏好的通用原子写入。模板迁移和模板迁移完成标记已从代码移除；旧模板文件不参与启动、加载或保存，也不会被复制进新版模板库。

### 异步保存语义

`UserTemplateService` 在异步写入前捕获分离快照。保存先应用有效内容草稿，无效草稿阻止写入并留供修正。成功后 `AcceptPersistedOverrides` 接受实际写入的那份配置，不把写入期间的新编辑误标为已保存。

另存保持源会话工作状态，不重置或标为已保存；新条目只在源仍活动且无更新编辑时自动选中。加载用户快照后，预览、能力解析、参数编辑和各还原路线都采用捕获默认值。

## 历史浏览器与关闭行为

本节仅保留旧 `TemplateBrowserViewModel` 的历史交互说明，该 VM 及其专属测试已在第三阶段退役。生产 Gallery 与 Studio 使用上文统一的 v8 模板集合；旧领域服务及依赖旧引擎的测试在第四阶段退出，离线工具也统一使用 v8，见[第四阶段结果](migration/phase-four-results.md)。

旧浏览器曾读取测试输出中的 `fixtures/legacy_templates/` 或显式测试目录；该历史数据目录仍待第五阶段清理，旧加载器已不再编译，生产应用不复制此目录。Gallery 与 Studio 统一通过新版仓库加载生产 v8 定义。

| 预设顺序 | 稳定标识 |
| --- | --- |
| `1000` | `classic-camera` |
| `2000` | `impression-frame` |
| `3000` | `bury-frame` |
| `4000` | `card-frame` |
| `5000` | `overlay-frame` |
| `6000` | `minimal` |

未知预设位于已登记项之后，同顺序按标识的 `StringComparer.Ordinal` 排序。默认选择首个可用预设，全部存在时为经典相机；只有用户条目时选择并展开可用分组。成功初始化只执行一次，取消后可重试，不提供文件监视或自动目录刷新。

点击预设立即应用或恢复会话，不同时展开子项；版本箭头只展开或折叠，点击保存项恢复独立会话。重命名保留参数与草稿并更新持久化版本；删除须确认，活动项删除后优先选择父预设，否则选其他可用条目，删除非活动项不改变当前选择。

管理操作或对话框期间禁用浏览器管理命令；普通异步保存仍允许编辑器继续修改。操作失败展示错误，失败对话框保持打开以修正或重试。编辑器只显示模板能力允许的控制，详细交互见[界面开发](UI_Dev.md)。

关闭检查所有缓存会话，包括非活动条目和另存后仍脏的源会话。全部干净则关闭，否则列出脏名称并提供继续编辑或丢弃未保存修改后退出；退出不删除已保存文件。操作进行中或对话框未处理时暂不关闭，`RequestClose` 与 `CloseConfirmed` 协调一次性确认。

命名对话框选中输入，回车提交；删除或丢弃确认默认聚焦取消或继续编辑，回车不默认执行破坏性操作。模态层限制焦点，空闲时 `Escape` 取消，关闭对话框后恢复焦点；长正文滚动而操作按钮保持可见。

## 缩略图与缓存

内置父模板按模板标识使用固定注册预览，静态图遵循生成时的随包默认配置，不随运行时型号符号设置改变。缺失或无效注册回退动态绘制。保存版本始终用基线快照、默认快照与保存覆盖动态绘制，即使参数尚未修改，也不会取得父模板的固定静态图。未保存编辑只更新主预览，卡片在成功保存后刷新。

注册命中只解码并缩放图片，不做文字测量或构图。样图直接放在 `assets/template-previews/`，由统一的 `template-previews.json` 的 `samples` 登记文件、尺寸、布局参考尺寸及拍摄元数据，各预览使用 `sampleId` 引用。同一份样图用于构建绘制成品预览，也随应用部署；不再要求外部原片或额外生成一份样图。PNG 往往不携带相机 EXIF，模板文字需要的拍摄信息保留在 JSON 中。保存版本按所属父模板标识沿用同一样图及元数据，再按保存参数绘制边框、留白、文字与 Logo。当前工作照片的切换不会改变左侧缩略图。缺少有效样图登记的旧资产仍使用 `TemplateThumbnailSample` 的固定 `768 × 512` 山湖场景及示例元数据。最终长边最多 `384` 像素，完整显示画框。

请求工厂校验并分离保存配置，在程序内部计算缓存键，包含渲染器版本、样图版本、目标尺寸、基线修订、保存覆盖、样图内容、布局参考尺寸和元数据；保存版本额外带独立标记，与内置静态图缓存隔离。这些键不写入资产 JSON。型号符号化启用时追加独立标记；切换全局开关会刷新卡片请求，只有可见卡片立即开始新工作。名称、条目标识、时间戳、语言、当前照片、样图绝对路径和工作草稿不入键，同配置重命名或复制可复用。

`TemplateThumbnailService` 提供独立内存 `LRU`，默认最多 `32 MiB` 与 `128` 项，后台一次绘制一份构图。等待请求取得工作门控后复查缓存，同键共享图像；缓存所有权与界面租约分开，淘汰只在最后租约释放后销毁图片，不持久化用户缩略图缓存。

只有实际可见卡片请求图片；滚出视口、祖先折叠、视图分离、删除条目或浏览器销毁会取消等待并释放租约。已开始原生工作可完成，但过期或取消结果通过代次检查不能替换当前界面。

保存成功且键变化后刷新；缩略图失败不撤销保存，也不阻止模板选择。卡片提供中性占位与本地化重试，重试独立于选择及展开，详细错误进入诊断。资产格式、构建与手动生成统一见[预览资产](assets.md#模板预览资产)。

## 当前预设与独有取舍

下列数值核对当前模板，属于 `2026-10-17` 快照，实际配置以各 `template.json` 与 `capabilities.json` 为准。这里记录差异，不重复通用字体、颜色或布局算法。

| 预设 | 当前默认结构与内容 | 主要特征 |
| --- | --- | --- |
| 经典相机 `classic-camera` | 三侧边框 `3%`，底栏 `10%`；左侧镜头与相机，右侧拍摄参数与时间组合、分隔线和图形 | 默认族 `font.montserrat.regular`，可选第二图形与连接符 |
| 模糊边框 `bury-frame` | 三侧边框 `4%`，底栏 `12%`；第一行厂商简名与默认关闭的图形槽位，第二行拍摄参数 | 默认模糊 `50%`，Logo 缩放 `0%`（按比例适配基准容器），族 `font.montserrat.regular`，文字变体 `bold`、字号 `20 pt`，项目间距 `18` |
| 卡片边框 `card-frame` | 三侧边框 `3%`，底栏长边厚度 `8%`，单行图形与厂商简名 | Logo 缩放 `0%`（按比例适配基准容器），族 `font.source-han-sans-sc.regular`，文字变体 `bold`、字号 `30 pt`；底栏显式使用 `longEdge` |
| 印象边框 `impression-frame` | 上下 `5.8%`、右 `7%`、左信息区最小宽度 `28%`；内容撑开与两列参数 | 最小比例 `1.05`，圆角 `12`，默认模糊 `50%`，参数字号 `26 pt` |
| 层叠边框 `overlay-frame` | 四侧 `none`，右下透明覆盖层，选中参数逐项分行 | 内缩 `30`，族 `font.oxanium.regular`，变体 `bold`、字号 `30 pt`、斜体开启，行间距 `3` |
| 极简 `minimal` | 版本 `5`，四侧白色边框 `2%`，没有信息内容 | 用于基础边框和完整渲染链路验证 |

经典相机、模糊与卡片的双 Logo 组统一按 `Logo2 → 连接符 → Logo1` 排列；经典相机随后连接竖线及拍摄参数、时间两行。任一 Logo 隐藏时不绘制中间连接符，也不保留其间距。模糊与卡片保留默认关闭的 `secondary-logo` 与 `logo-connector`，文本字段按各模板配置，缺失值遵循隐藏策略。

模糊边框两行采用真实自然行高；宽幅照片中可能超过信息栏高度而裁切。运行时信息栏厚度还影响内容局部缩放，单纯增高不保证消除溢出，应结合字号、图形高度和模板结构厚度调整。

卡片信息栏宽度等于照片宽度，左右边框延伸到画布底部；边宽编辑范围 `0..10%`，信息栏高度 `0..30%`，文字字号 `6..72 pt`。默认底部放置，背景能力为白、黑或模糊。

印象边框使用 `paddingLogical: 40`、`headerGapLogical: 70`、列间距 `40`、行间距 `40`、`logoBaseScale: 1.5`、`logoScalePercent: 0`（头部图形先适配基准容器，再应用设计倍率）、参数外框最小高度 `54`。参数标签 `F/S/ISO` 跟随对应数值字体、样式和颜色，框线实现参数见[文字与图形绘制](frame.md#文字图形与裁切)。

层叠边框采用 `contentLayout: "parameterLines"`，按字段选择顺序逐项分行。九宫格所在列决定左、中、右对齐；内缩按照片长边缩放，不随锚点改变。隐藏缺失字段不留空行，全部取消时只显示照片。过长或过多内容按照片可用范围裁切，可调整字号和字段数量，不开放结构边宽、背景或分隔符编辑。

## 验证与历史记录

约束与布局验证覆盖版本、覆盖优先级、资源标识、内容测量与最终请求；会话、存储和浏览器验证覆盖快照、原子提交、失败、取消、并发编辑和关闭。缩略图验证覆盖键、资源命中、真实回退、缓存租约、可见性、取消、重试与过期工作。

旧缩略图文档记录早期验收 `472` 项约束测试，其中 `38` 项缩略图测试，并检查过双语窗口、滚动、折叠与分离恢复。此处保留为历史记录，不作为本次整合重新运行测试的结论。
