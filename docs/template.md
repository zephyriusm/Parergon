# 模板、照片实例与 Studio 草稿

整理日期：`2026-11-04`。本稿说明当前唯一生产模板生命周期。资源注册见[资产管理](assets.md)，原生字段见[请求约束](render.md)，编辑控件见[界面开发](UI_Dev.md)。

Gallery / Studio 的数据结构、所有权、样式、布局与保存语义以[完整模型契约](model-contract.md)为准。当前实现只接受 v8 定义、v2 能力和 schema 2 库文档；旧单页面执行链已经退役，历史材料不构成兼容要求。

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

`StudioDraft.FromLibrary` 捕获来源、完整发布基线及用户条目的保存目标。`StudioDraft.CopyFromLibrary` 把任一库模板打开为用户的未保存副本（名称为“… 副本”，`IsCopy`）：未修改时不脏、关闭不提示也不写库；首次普通 Save 直接新建用户条目，origin 记录来源模板 ID、名称与内容修订。Studio 打开内置模板一律走副本；直接用 `FromLibrary` 打开内置条目时仍无可写目标，普通 Save 要求改用 SaveAs。`Create` 从完整快照和显式元信息创建新草稿，不读取应用默认；从实例或其它来源创建时需显式传入 source。工作定义、能力、元信息与输入缓冲均隔离。语义上尚未完整的工作设计可继续编辑，但保存必须通过快照校验；保存前先发布有效输入，无效输入阻止保存并在字段旁提示。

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

当前七套内置为：Minimal（Frame）、Classic Camera / Card Frame / Blur Frame（Frame / Horizontal）、Impression Frame（Frame / Vertical）、Overlay Frame（Overlay）和 Travel Journal（Composite）。稳定标识、重建语义与目录统一说明见 [`templates/README.md`](../templates/README.md)。生产模板集合只从 `templates/` 与新版用户库加载，不扫描旧用户库。旧加载器、布局器和会话模型已经退役；迁移记录只保留历史证据，不要求应用编译旧引擎。

### 模板库浏览与管理

Gallery 与 Studio 复用 `TemplateLibraryBrowserViewModel` 的集合筛选：一级为全部、Frame、Overlay、Composite；选择 Frame 后可继续筛选全部边框、纯边框、Horizontal 或 Vertical。来源可选内置与用户、仅内置或仅用户；搜索匹配名称、说明与标签，多个空白分隔词逐项匹配。结果以内置优先、名称排序，显示结果数量和空结果提示。筛选与条目选择只改变库候选，不创建草稿或照片实例。

条目卡片展示名称、说明、标签、来源、分类路径、版本及受控 `thumbnailId` 对应的注册缩略图。v8 卡片由 `assets/template-previews/library-previews.json` 独立登记，使用 `v8.*` 标识与 `v8/*.png` 成品；`TemplatePreviewRegistry` 只读取这份正式 v4 清单，不合并旧 flat catalog。内置和用户条目采用相同展示方式，用户另存沿用设计的受控缩略图引用；卡片不是未保存草稿或每份用户设计的实时渲染。缩略图缺失不妨碍打开或应用模板。用户模板每次保存后在 Studio 样片上重新渲染缩略图（长边 480px、300 PPI），存于库目录下 `thumbnails/<templateId>.png`，优先于登记缩略图显示；复制条目同时复制缩略图，删除条目同时删除；渲染失败保留旧图，不影响保存。

Gallery 采用实时编辑：当前照片随所选模板更新，有效字段输入自动生效，提供按照片撤销/重做与恢复原方案；当前照片处于勾选范围时，字段修改、重置与显式选卡同时写入其他勾选照片。不再要求单张照片点击应用。照片与模板组合保留独立覆盖，导出捕获各照片当前效果。Studio 可打开任意有效条目，并为用户条目提供重命名与删除确认；内置条目禁用这两项管理动作。管理命令带捕获的 `entryVersion`，发生并发修改时显示冲突，保留当前工作状态。重命名不改变设计内容修订，删除只移除库条目，不删除素材、不关闭当前独立草稿，也不改变已经捕获的照片快照。

保存、另存、副本及库管理成功后显示对应通知并更新 Studio 集合。`WorkspaceViewModel` 监听该集合变化，将 Gallery 候选库标记为待刷新；返回 Gallery 或在 Gallery 中等待 Studio 操作结束后自动刷新，Gallery 忙碌时延后到空闲。同步只更新库候选，不重新应用照片。其他进程或外部文件修改可通过“刷新”重新读取，当前没有目录文件监视。

### Studio 最小编辑与保存流程

新版仓库通过 DI 统一使用 `%LOCALAPPDATA%/Parergon/template-library`。旧 `user-templates` 存储已弃用，生产代码不再注册旧仓库、定义旧目录或执行模板迁移，也不读取、改写或删除旧文件。Studio 首次显示时加载新版库；单个损坏条目显示诊断，其他有效条目仍能打开。打开时重新读取所选条目的当前版本，再捕获完整草稿；加载和浏览不会建立空目录。

新建使用 `StudioDraftFactory`，生成一个底部 Placement、一个根 Stack 和一个静态文字节点，全部局部身份使用新 GUID。根文字样式显式为 Montserrat/400/normal、24du、natural 和黑色，能力规则为空，缩略图使用正式 `v8.minimal` 标识。背景、未被底栏占用的三侧边框和型号符号化从新建时的应用偏好捕获一次；边框百分比按照片长边 1000du 换算。旧 shadow、Logo 倍率和具体 fontId 无对应新版默认字段，不隐式写入；旧 fallback 偏好缺少文案，新设计明确使用 hideSegment。打开、另存和复制均沿用来源设计。

结构命令由 `StudioStructureEditor` 在不可变候选上执行联合校验。界面可添加 Text、Stack 容器、Spacer、Rule、Icon 和 source=none 的 Logo，删除普通节点及子树，或在 Stack 同父子项间上移/下移。新增节点分配新 ID，重排保留 ID，删除同时清理对应后代能力目标，根不可删除或移动。Grid 新增使用首个空 cell，满格拒绝。布局面板提供目标容器、移除源节点后的插入下标及 Grid 行列，支持跨父移动和独立复制；布局转换明确按指定列数逐行映射全部子槽位，或转为水平 Stack。

基础属性入口保留名称、说明、节点启用状态、Stack 方向和间距，以及简单静态文字或无显式 formatter 的单字段绑定；复杂内容可在完整检查器中编辑。检查器按模板、条目信息、当前 InfoBar/Placement/节点、父槽位和 Gallery 能力分组，覆盖画布、背景、边框、共享/局部样式、字体和 du/pt、继承、复杂文字片段与格式器、可见条件、图形、Grid 轨道及全部固定属性目录能力。数值、枚举、布尔、可选声明、联合类型和集合各有类型控件，不以 JSON 文本代替属性界面；递归组折叠时不创建后代控件。身份与结构归属由结构命令管理，origin 和受控卡片引用保持原值。

所有属性缓冲单独参与脏状态，应用前整体校验名称、内容和能力，失败保留非法数值文本、完整输入和原工作设计；完整检查器只合并实际修改的字段，不覆盖基础入口对其他字段的修改。两个入口对同一属性、集合或联合类型产生不同结果时明确拒绝，不以其中一组输入覆盖另一组；相同值可共同应用。输入实时发布（见[UI 开发说明](UI_Dev.md#studio-编辑工作区)）：切换节点或放置、结构命令与撤销/重做前先发布待处理输入，无法通过校验的输入被丢弃，设计保留上一次有效状态；新建、打开和关闭遇脏草稿时须取消或明确放弃。新增共享样式 ID 和能力允许值的类型在输入重绑时保持稳定。

保存、另存为和保存副本直接调用 `StudioSaveService`；保存先应用有效输入，内置条目普通保存转入另存命名。版本冲突保留草稿和旧基线，提示另存或重新打开，不自动重绑覆盖。保存期间可以继续输入或切换 Gallery，输入应用、结构命令、撤销/重做和关闭暂缓至写操作结束，成功回调保留较新输入。另存成功才改绑，保存副本保留来源名称、目标、基线和脏状态。快捷键为 Ctrl+N、Ctrl+S、Ctrl+Shift+S，回车立即发布当前单行文本框，Escape 取消当前 Studio 对话框；设计撤销/重做为 Ctrl+Z、Ctrl+Y / Ctrl+Shift+Z，文本框内保留自身的文本撤销行为。

结构和完整属性编辑、保存重开、真实样片预览与草稿应用到照片已接通同一 v8 链路。

### Studio 属性浏览与编辑反馈

常驻工具栏提供新建、打开当前库候选、模板库展开开关、撤销/重做与保存；另存、保存副本和关闭收进“更多”。模板库收起后仍可执行高频命令，打开按钮的提示显示当前库候选名称。右侧先呈现所选节点的常用编辑，再展示分组检查器；模板名称与说明保留在可展开的模板信息区。

检查器提供常用、布局、文字样式、模板设计、模板信息、Gallery 能力与全部属性分组，以及跨组属性搜索。分组和搜索复用原属性编辑器，不创建另一份输入或改写 buffer key；同草稿重建保留浏览分组和搜索，切换草稿重置。搜索展示匹配字段所在的原始属性分支并展开匹配路径，保留可选声明和继承门控，不让搜索结果绕过“指定”或“继承”。

属性解析错误携带具体字段，联合 schema 校验错误尝试映射到当前检查器；可定位时切到对应分组、清除搜索、展开路径并标记字段，视图滚动并聚焦输入。基本名称、Stack 间距和元数据字段错误也可定位；底部提供重复定位入口。输入变化、丢弃或草稿更换后清除旧定位。无法映射的错误仍显示完整诊断，不猜测目标或改变节点选择；预览诊断与编辑错误分离，PPI 错误有独立定位入口。

标题状态区分未打开、保存中、正在更新、输入无效、修改未保存、内置模板与已保存；提示说明当前保存目的地，输入无效时说明预览保留上一次的有效设计。保存期间新增输入在保存结束后自动发布，保存副本也不会把来源草稿标成已保存。这些提示不改变草稿基线、修订或事务规则。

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

界面属性应用与结构命令统一使用上述入口。每个草稿保留最近 100 条命令历史，恢复 Definition、Capabilities、相关元信息字段及 nodeId/placementId 选择身份；撤销/重做继续增加修订，不回退保存目标或保存基线。选择的节点必须属于对应放置引用的内容树。保存不清历史，脏状态始终比较最新成功保存基线；另存采用的新名称、origin 等若未被该条编辑命令修改，则不会被内容撤销覆盖。无变化提交不占历史，也不清除重做分支；新编辑替换重做分支。`CommitEdit` 可带合并键：同键的连续实时提交合为一步，回到起点时撤销项被移除，其他命令、撤销或重做结束这一步。撤销/重做前先发布或丢弃输入缓冲；低级 `UpdateContent` / `UpdateMetadata` 保留草稿修复能力，实际改变时清空历史，避免绕过事务后恢复过时状态。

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

Studio 打开草稿时若未选样片，自动使用 `StudioSamplePhoto`（内置样片与预设拍摄信息，未提供的字段在预览中显示“NULL”）；也可选择 JPEG/PNG 样片、输入可选输出 PPI 并刷新。已发布的结构、内容或能力变化自动产生新请求，同一草稿与样片在新图完成前保留旧图，失败时旧图与诊断同时显示。样片、PPI、位图和预览诊断不计入草稿脏状态；旧请求、取消和关闭后的回调不能覆盖当前预览。预览失败独立于保存结果，无效输入不进入预览。

七套正式模板位于 `templates/`，定义与能力分别为 v8/v2 声明；`classic_camera` 保留稳定身份 `builtin.classic-camera-v8`。`BundledTemplateLibraryRepository` 拒绝用户文件冒名或重复内置身份。Studio 从内置模板打开即为用户副本，首次保存成为新用户条目。经典相机包含相机/镜头身份、自动 Logo、焦段、光圈、快门、ISO 和日期；其余设计通过同一求值、预览、保存重开及 Gallery 应用链路加载，不按模板 ID 切换布局算法。

### Gallery 新版实例、覆盖与逐照片导出

`Models/Templates/Gallery/GalleryWatermarkInstance` 持有照片身份、新 instanceId、发布来源、完整独立 snapshot、条目展示元信息及完整稀疏 overrides。选模板和切照片实时激活当前照片的对应实例，按照片、模板和快照保留调整；字段校验后自动提交，撤销/重做保留身份及原设置。Studio“应用到勾选照片”捕获勾选目标，逐照片执行上下文校验，全部成功后一起替换。捕获后照片选择变化不改写在途目标；照片被移除、实例修订、元数据覆盖或预览上下文刷新时拒绝提交。库刷新、发布、重命名和删除本身不改变已捕获内容；后续显式选卡或切照片仍遵循当前模板选择。

`GalleryInstanceService` 只接受固定属性目录的 typed 值，联合校验目标、能力、范围、允许值及字号单位；readonly、hidden、未声明属性和重复目标均拒绝。节点及 InfoBar 字段按 placementId 展开，保留每个出现的独立覆盖。Reset 仅移除对应覆盖；显式 inherit、false、0、空文字、Logo None 和与当前默认相等的显式值不会被当作 Reset。缺少样式与显式 inherit 保持区别。字段候选先通过照片上下文校验，再按预期 editRevision 提交；批量提交先核对全部修订，失败全批不变。

Gallery 使用与 Studio 共用的 typed 属性编辑树，覆盖复杂文字片段、formatter、前后缀和 separator、字体族/样式/回退族、颜色、Insets、AxisSize、容器表面及 Overlay 等固定目录值。missing、inherit 和显式值分别展示，明确指定后才产生候选；readonly/hidden 不可写。字段级 Reset 与对象卡片的外观重置只清除对应覆盖，先验证实际照片再单次提交，保留 instanceId、snapshot、来源和其他未受影响输入。字段缓冲按实例及修订保存，切换照片后恢复；非法、过期或取消输入不改变实例。

`GalleryTemplateRenderService` 复用 v8 求值及容器计划，作品预览、照片效果缩略图和导出都先按原始定向尺寸与项目输出 PPI 求布局，再缩放显示。屏幕 DPI 与代理大小不参与 du/pt 求值。照片元数据覆盖独立于模板覆盖，在各自照片读图后应用。旧请求、取消及关闭后的预览不会提交；缩略图并发上限为 2，失败回退照片原图缩略图，当前作品预览保留完整诊断。资源更新后可显式刷新预览。

导出批次同步捕获每张照片的已物化快照、元数据覆盖、PPI、路径及任务格式/质量，后台只使用捕获内容；不借用当前活动照片的模板。逐照片记录成功或失败，取消保留已经完成的输出；命名继续使用 `_watermarked` 与编号，遇到竞争换名重试，已有文件不覆盖。目前目标照片尺寸为应用方向后的原尺寸；输出文件 PPI 元数据写入、可调导出尺寸及 Gallery 项目持久化尚未提供。

“从照片效果创建 Studio 草稿”捕获已提交模板覆盖，不固化照片文字或自动解析品牌。共享 InfoBar 按出现配置分组，配置不同才分离内容树并生成确定性的独立 ID，重写引用、能力并返回 ID 映射；相同配置可继续共享。新草稿没有库保存基线或保存目标，来源记录 instanceId；样片路径、独立元数据覆盖和 PPI 只进入预览上下文。已有 Studio 脏草稿时复用确认流程，取消保留旧草稿，确认后才切换与刷新，不改变原照片实例。

## 应用配置与模板默认值

仓库 `config/defaults.json` 随应用部署到 `AppContext.BaseDirectory/config/defaults.json`；用户覆盖位于平台 `LocalApplicationData` 下的 `Parergon/settings.json`，Windows 为 `%LOCALAPPDATA%/Parergon/settings.json`。两份配置使用配置自身的 `schemaVersion: 1`，与模板定义、能力和库版本分别校验。读取不创建用户文件，写入只保存相对随包默认值的覆盖。

用户配置损坏、字段无效或版本不兼容时回退随包默认值；首次替换前先将原文件完整备份到同目录的 `settings.json.invalid-<guid>.bak`。备份失败保留原文件并报告保存失败，用户设置不写回随包文件。

`global.cameraModelSymbols` 是应用偏好，默认 `false`。`StudioDraftFactory` 只在新建设计时捕获型号符号化、背景模式/模糊强度和边框默认值；边框百分比按照片长边 1000du 换算。根文字样式、缺失策略、身份和结构由工厂显式创建。打开既有定义、Gallery 应用、另存或复制均沿用捕获的设计，不把后来修改的全局偏好重新覆盖到 snapshot。

为保持用户设置读取边界，配置仍接受原有 `templateDefaults` 字段；这不表示旧 `BuiltInTemplateDefaults`、旧默认注入器或旧布局仍在执行。旧 shadow、整体 Logo 倍率、具体 fontId 和没有文案的 fallback 偏好不隐式写入新设计。旧用户模板文件不自动读取、迁移、改写或删除。

## 缩略图与缓存

库卡片只通过受控 `thumbnailId` 引用 `assets/template-previews/library-previews.json` 登记的成品。条目惰性加载、持有并释放自己的 Bitmap；缺失或无效预览给出占位及诊断，不启动全库高分辨率渲染。用户模板沿用来源或默认受控引用，卡片不等于每份用户设计的实时效果。

照片原图缩略图仍使用共享 ThumbnailCache / ThumbnailScheduler；已应用模板的照片效果缩略图走正式 Gallery 渲染服务。主预览、候选试用、照片效果和 Studio 样片的代次、取消与资源所有权相互独立，不复活旧动态模板卡片 LRU。正式预览资源和生成命令见[模板预览资产](assets.md#模板预览资产)。

## 验证与历史记录

当前实现的行为以模型契约和实际生产入口回归为准。测试包括新文档/能力校验、库与草稿事务、Gallery 实例与批量提交、实际照片预览/导出、typed 控件、生命周期和 Native 物理绘制；运行条件见[构建指南](building.md#测试入口与数据条件)。本页中有日期的早期验收是当时的筛选结果，不是当前版本重新执行的全量结论。

旧单页面、旧格式、旧视觉算法和实时调用旧引擎的对照测试已退出生产架构。历史调查、逐文件处置和验证结果保存在[迁移记录](legacy-retirement-plan.md)，需要定位旧源码时通过对应提交查阅，不要求当前应用保留执行器。历史重构和性能数据见[重构记录](refactoring.md)与[性能测量](performance.md)。

项目持久化、完整 Gallery 字段撤销/重做、跨照片字段 UI、显式实例更新、保持视觉尺寸的 du/pt 换算、输出 PPI 元数据及大图预算等边界见[尚未覆盖的契约边界](gallery-template-flow.md#尚未覆盖的契约边界)。文档收敛不代表这些功能或跨平台桌面验收已经完成。
