# 第十三轮之后的重构计划

日期：2026-10-14。计划基线：`9958c25`。

第十三轮已提交，包含 9 个文件、七处身份判等合并及 80 项回归。
本文件记录后续工作的完整路线图，并在每轮实施后更新执行状态。
阶段按收益、风险及依赖排序，不承诺每个候选都要实施，也不预设减少多少行。
每个独立模块单独修改、验证和提交，不把后续阶段合成一次大重写。

## 最新执行状态

2026-10-14：阶段 1A 的有效文本槽查找复用已完成实施和验证，见
`docs/refactoring-progress.md` 第十四轮，已提交为 `8ebdb88`。
保留服务缺失目标异常所需的小型适配，没有强求取消所有包装。
阶段 1B 的内容覆盖查找已完成实施与验证，见第十六轮，已提交为 `0900425`。

原生专项已用 MSVC x64 的独立纯谓词核验确认八处上界守卫的共同问题：
double(INT64_MAX) 等于 2^63，原比较会接受该不能转换为 int64 的值。
第十四轮没有执行越界转换或危险渲染。第十五轮已独立修正八处守卫，采用
排他的 2^63 上界，完成正常舍入、实际渲染边界和后续溢出校验的回归验证。
该项属于安全修复，不计为等价精简；按用户要求改为具名常量并说明边界，
生产增加 15 行，函数和分支数不变。第十五轮已提交为 `d8ec703`。
2026-10-15：上界常量按用户最终选择使用 `constexpr double two_pow_63 = 0x1p63;`。
2026-10-15：阶段 1B 合并三套内容覆盖查询，移除三个临时结果 record，保持
SingleOrDefault、Ordinal、三字段独立 nullable、引用和异常时机。生产净减少
55 行；新增 81 项回归在改前、改后均通过。改前/改后全量均为 1717 项，
1666 通过、51 失败，失败名称与第十五轮相同，已提交。
2026-10-15：阶段 2A 的 ICC 内部所有权交接已实施，见第十七轮；仅两份
生产文件变更，公开构造继续防御复制。生产增加 25 行，去掉每个非空 profile
进入模型时的一份数组分配和完整复制；1 MiB 局部样本少分配 1048600 字节。
模块改前/改后均 77/77，相关测试 35/35，新增 30 项全部通过。首次全量
1391 通过、356 失败；相同程序集复测 1696 通过、51 失败，51 项名称与
第十六轮相同。首次额外 305 项为既有 Avalonia 初始化/线程错误形态，
日志保留，不能据此证明全部同根因。Release、API 和六张预览检查通过。
第十七轮六个文件已提交为 `0578917`。
2026-10-15：阶段 2B 评估后保留现有复制。公开请求允许可变数组别名，
只读流不能保持现有解析快照；没有为可选后端增加所有权标记或调用分流。
第十八轮转为共享已修复的原生整数守卫：八份实现变为三个私有 static inline
函数，常量/注释三份变一份，生产净减少 59 行。模块 4/4，新边界 117/117；
原生全量改前/改后均 20/20，托管全量 1696 通过、51 失败，失败名称与
第十七轮相同。八对 MSVC Release 独立包装的机器码和重定位相同；最终
Debug/Release、公共 API、两个原生库导出和六张预览检查通过。
详见第十八轮进度报告。
第十八轮七个文件已提交为 `84e6f3a`。
2026-10-15：阶段 3 的首个小步已实施，见第十九轮。仅 ApplyBatch 首次成功
后复用文字样式的私有候选，公开 Apply/Reduce、前置 NoChange、非样式归约
保留防御克隆；每条验证/Build/revision 顺序不变。生产增加 58 行，核心模块
改前/改后均 158/158，相关 123/123，新增 42 项通过；全量 1738 通过、51
失败，与第十八轮失败名称相同。Debug/Release、公共 API 和六张预览检查通过。
大内容四目标字号批次分配减少 28.8%；小场景有未解释耗时变慢记录，受控
测量未消除所有不确定性，不作全面加速承诺，已提交为 `1d53180`。
2026-10-15：第二十轮追踪耗时风险。删除字体/字号 private 包装的初版候选
在同进程普通 GC 下五项较慢，原因未定，最终恢复包装，收窄为两条公开
便利重载直达同一核心。保留三个签名，生产行数不变，归约/所有权/业务判断
保持。初版模块 158/158、相关 123/123，收窄后合并 281/281；初版全量
1433 通过、356 失败，保留初始化波动证据；最终全量 1738 通过、51 失败，
失败名称与第十九轮相同。最终 Debug/Release、API、六张预览检查通过；
138 个方法/构造器中仅两个公开路由 IL 改变，其余 136 个相同，不视为性能证明。
详见第二十轮报告。
较长对照未稳定复现第十九轮重复目标回退，但未定位漂移或证明全面提速。
第二十轮三个文件已提交为 `f27d0f1`。内容事务复用仍只读评估。
2026-10-15：第二十一轮合并比较器和水印重置服务的三个载荷存在性规则，
六份判断变为三份内部共享实现，生产 314→285 行，净减少 29 行。保留显式
false/0/空字符串、null 和集合短路；不扩大到规则不同的内容编辑或 Reducer。
模块改前/改后 34/34；相关测试 58 通过、4 项既有失败；Debug/Release 构建通过。
全量 1738 通过、51 失败，失败名称与第二十轮一致。详见第二十一轮报告。
本轮五个文件与滑动条单项复位功能统一提交。
2026-10-15：冻结精简范围，不启动原生像素存储等新候选。Inspector 阶段
已完成触发图、保留取舍及本次固定范围开发，用户要求独立提交；不是整组增量 Configure
的实施，也不代表全部 UI 验收通过。Content 选择派生状态省去重复快照，
Typography 多选共享能力 5→3 次计算；生产增加 5 行，新增 7 项改前/改后均通过。
相关 244 通过、4 项既有失败；全量 1745 通过、51 失败，失败名称与第二十一轮一致。
Debug/Release 构建通过。详见 `docs/inspector-refresh-review.md`；保留的刷新候选
不继续派生优化轮次，剩余失败及桌面/跨平台/性能验收进入统一收尾。本次独立提交，历史不合并。
2026-10-15：Inspector 已独立提交为 `5c6a536`，历史不合并。统一收尾完成
本机自动验收：原 51 项已按独立产品合同和 UI 线程契约闭环，最终 1800/1800，
原生 20/20、Windows MSVC ASan 20/20，Debug/Release、API 和六张预览通过。
没有修改生产配置或图像处理路径，没有删除有效测试、关闭并行或放宽断言。
详见 [统一收尾报告](refactoring-closeout.md)。本轮收尾独立提交；第二十一轮
载荷修改仍另行保留。Linux/macOS、桌面人工交互、其他 sanitizer 和可比
整图性能/峰值内存仍未验证；不再追加精简候选。
第十五轮初版原生全量 20/20，新增渲染矩阵 210 项；托管全量 1585 通过、51 失败，
失败集合与第十四轮相同。Release 构建、预览及公开 API 检查通过。

## 第十三轮计划基线与固定约束

- 第十三轮托管全量：1554 项，1503 通过、51 失败、0 跳过；51 项失败名称
  与前轮相同。模块及相关测试 190/190，新增 80 项全部通过。
- Release 产品构建成功，Debug 六张模板预览 SHA-256 与改前一致。
  466 个导出类型、7166 条公开/受保护签名相同。
- 原生最近一次全量实测在第十一轮：20/20；第十二、十三轮没有修改原生
  代码，未将历史结果表述为重新执行。平台实测目前是 Windows。
- 累计 41 个生产文件对比原始 `358906c`：24411→24017 行，净减少 394 行。
  后续分别记录生产与测试规模，同时记录实现份数、Build/Clone 次数、分配、
  复制次数和状态复杂度；不以行数作为唯一收益。
- 保持功能、UI 行为、文件格式、公共 API 和跨平台设计。保留全部有效测试，
  不降低断言、不通过修改预期或排除用例掩盖问题，不顺带增加功能或升级依赖。

已有 51 项失败继续作为独立清单，低风险等价重构可以推进。若失败直接涉及
待改模块的状态或契约，先定位该局部问题，取得可靠基线再进入高风险修改；
其余存量失败放到收尾阶段集中处理。新失败必须立即解释或修复，不能并入
旧失败清单。上一轮证据见 `docs/refactoring-progress.md` 第十三轮。

## 执行顺序

| 阶段 | 范围 | 收益与优先级 | 风险与进入条件 |
| --- | --- | --- | --- |
| 0：基线与增量清理清单 | 固定失败集合、API/预览/性能样本；再次核查私有零引用、重复工具和依赖实际入口 | 优先；避免重新处理已完成项，先清理确证无用的内部实现 | 全仓无文本引用不能单独证明无用，须排除 XAML、反射、DI、CLI、构建注入及公共兼容入口；目前未确认新的可删除生产依赖 |
| 1A：有效文本槽查找 | 四套 InfoBar→普通文本项/组合叶查询 | 优先；集中维护同一查询，省去可证冗余包装 | 中等行为风险；先锁定首项、空白 ItemId、组合叶活跃状态、异常模型及借用引用语义 |
| 1B：内容覆盖查找 | 三套 InfoBar/item/leaf 覆盖查询和临时结果包装 | 优先；减少重复查询维护点及短命对象 | 中等行为风险；保留 SingleOrDefault 的重复身份异常，不能改为 First 或字典覆盖 |
| 2A：ICC 内部所有权交接 | 新分配 profile 数组到 EmbeddedIccProfile 的再次复制 | 中等收益；默认图片加载路径的局部分配候选 | 中等内存/行为风险；只在唯一自有数组路径上评估内部交接，公开构造的防御性复制保持 |
| 2B：可选元数据后端省复制 | MetadataExtractor 对整份压缩图片的 ToArray | 潜在中等收益；仅影响显式选择这个后端的调用者 | 中等内存/行为风险；证明同步只读、切片范围、异常与输入隔离，非数组内存保留复制退路；不宣称加速默认 ExifTool 后端 |
| 3：批量候选复用 | ApplyBatch、完整 ContentSection 与 Reducer 间的重复图克隆 | 潜在高收益；先做成本测量，再分小步实施 | 高行为/隔离风险；必须保留逐命令验证、错误先后、revision 溢出和失败原子性，不以最终一次 Build 为既定目标 |
| 4：Inspector 刷新 | MainViewModel 与各编辑器的重复刷新/计算 | 潜在中等收益；优先减少重复计算，UI 状态可靠后再评估增量配置 | 高 UI 风险；不得改变草稿、焦点、弹窗、指针捕获、取消输入或通知顺序；若跳过 Configure 改变行为则保留原流程 |
| 5：统一收尾 | 存量失败分类处理、全量测试、跨平台、图像/内存安全与性能验收 | 必须完成的收尾 | 不能为全绿改变现有产品行为；无法在当前约束下解决的项目给出证据和延期原因 |

原生数值边界核验作为阶段 0 开始的独立安全专项；确认边界正确后，才考虑
共享守卫工具。依赖与兼容入口盘点也可与阶段 1 并行，但实际改动独立提交。
阶段 1A、1B、2A、2B 各自可独立结束，不把批量或 UI 重写作为它们的依赖。

## 阶段 1：内部查询复用

1A 涉及：
`app/ViewModels/ContentEditorViewModel.cs` 的 `FindContent`、
`app/ViewModels/ContentSectionEditorViewModel.cs` 的 `FindEffectiveContent`、
`app/ViewModels/TypographyEditorViewModel.cs` 的 `FindEffectiveFont`、
`app/Services/WatermarkEditing/ContentSectionEditService.cs` 的 `FindEffectiveContent`。

只共享确认相同的遍历，返回类型采用最小的内部结果或现有对象引用，不新增
深克隆、跨刷新缓存、统一编辑服务或大量策略开关。必须保持 Ordinal、
FirstOrDefault 首项优先、非空白 ItemId 优先、缺项返回 null；组合叶的
IsActive 原本为 true，不能改成继承组合容器活跃状态。字体查询原本可以读取
缺少内容的异常模型中的 Font，不能顺带增加内容有效性校验。

1B 涉及两个 Content ViewModel 和 ContentSectionEditService 的
`FindSlotOverride`、`FindInfoBarOverride` 及同类内联查询。覆盖结果中
ContentOverride、ContentMode、SeparatorOverride 三项独立 nullable 语义和
引用所有权保持；重复 InfoBar/item/leaf 的 SingleOrDefault 异常保持。

验证覆盖普通项/组合叶、null/空白/大小写 ID、重复身份、不同项类型、缺项、
inactive 普通项/组合容器、三个 nullable 覆盖字段、借用引用保持且查询不写回输入。
相关测试：ContentEditing、ContentDraftSession、ContentBatchSelection、
Typography、TypographyBatchEditor、ContentFontFallbackHint、SnapshotDefaults、
WatermarkReset、WatermarkPropertyEditPipeline。

不在这两步中统一能力查找和目标枚举：Hidden 筛选顺序、首项匹配、惰性/立即
枚举、默认字体继承与默认内容克隆时机存在差异。若共享需要改变这些规则或
增加复杂包装，停止扩张，保留原实现。

## 阶段 2：局部复制优化

2A 涉及 `app/Services/Images/ImageService.cs` 的 `CreateIccProfile`、
`IccProfileReader.cs`、`app/Models/Images/EmbeddedIccProfile.cs`。
Extract 已返回新 owned 数组，模型公开构造再复制一次；可评估很小的内部
所有权交接入口。公开构造仍防御复制并保持空数据异常；内部仅接收本次提取
独占数组，不转交源图片、池化缓冲或外部可共享数组。先用大小不同的 ICC
测分配收益，验证源、独立调用、连续调用与输出互不别名，再决定是否实施。

执行结果：第十七轮已新增显式 internal FromOwnedBytes 和 private 数组构造，
仅 ImageService 使用；公开构造不变。未修改 IccProfileReader 或 LoadedImage，
JPEG/PNG 的非空提取结果独占来源已核查。两个模块 77/77、相关 35/35；
全量首次及同程序集复测、局部分配的受控测量和边界见进度报告，不重复扩张
该入口到可保留的源流、图片快照或元数据请求。

2B 涉及 `app/Services/Images/MetadataExtractorImageMetadataSource.cs`。
先确认第三方读取过程不写入、不跨调用保留数据；再评估数组支持的
ReadOnlyMemory 能否使用受限切片的只读 MemoryStream，非数组内存保留复制。
覆盖非零 offset、长度、前后哨兵、JPEG/PNG 标签、warning、异常与输入稳定性。
若无法证明公共 Read 语义和原防御隔离不变，维持现状。

执行结果：第十八轮评估后维持现状。公开 positional request 无独占/调用期间
稳定输入契约，ArraySegment 和 writable:false 不能防止调用方改底层数组。
不为这个候选扩张内部所有权接口，MetadataExtractor 2.9.3 及现有复制保留；
未继续证明第三方缓冲保留行为，不据同步只读推定安全。

相关测试：ImageService、ImageMetadataPipeline、ImageMetadataOverride、
ImageData、ExifToolImageMetadataSource；补充必要的可选后端与模型所有权回归。

完整 ImageService 流式化暂缓：公开 ImageMetadataReadRequest 提供可保留的
ReadOnlyMemory，源流关闭或 GC 后数据仍有效。自定义 CopyTo 可以保留目标
缓冲，当前隔离复制必要；非可寻址流、从当前位置读取、保持调用者流开放及
读失败先于格式/尺寸/元数据调用的契约保持。不能用借用/池化源缓冲替代快照。

## 阶段 3：批量编辑

涉及 `app/Services/WatermarkEditing/WatermarkPropertyEditService.cs` 的
ApplyBatch/Apply、ContentSectionEditService.cs、WatermarkOverrideReducer.cs、
RuntimeTemplateOverridesCloner.cs、
`app/Services/Templates/EffectiveTemplateBuilder.cs` 和 WatermarkTemplateValidator。

先测 1/多条命令、全 NoChange/部分 Changed/全 Changed、同目标重复修改、
item/leaf 混合。当前 ApplyBatch 逐命令调用 Apply；进入排版 Reducer 的 N 条
命令克隆 N 次，其中 K 条 Changed 完整 Build K 次。ContentSection 初始克隆
加各次有效 Reducer 克隆，已经只有最终 Changed 时 Build 一次。

第一步只评估同一内部事务复用已经隔离的候选，公开 Reduce/Apply 的深快照
和输入隔离保持；最终成功前不暴露候选。第二步再评估纯计算/构建中可复用的
局部结果，不缓存可变模板的全局验证状态，不增加通用事务框架。

保留命令顺序、NoChange、重复身份拒绝、重设默认后的稀疏移除、集合顺序、
Revision 只加一次和 PreviewImpact 并集。不能先验证全部命令，不能按目标
合并为最后值胜出，也不能推迟 Changed 后的中间 Build 或溢出检查，改变前一
候选错误相对于后一非法命令的优先级。

相关测试：WatermarkPropertyBatchEdit、TypographyBatchEditor、
WatermarkOverrideReducerOwnership、WatermarkPropertyEditPipeline、
EffectiveTemplateBuilder、ContentEditing、ContentDraftSession、
ContentToolbarBatchIntegration。必须先固定早期失败、long.MaxValue revision、
畸形内容克隆、后续失败不暴露候选及输入/连续输出隔离。

没有测到稳定收益，或必须改变中间验证才能减少 Build 时，暂缓该优化。

执行结果：第十九轮仅复用首次 Committed 后未暴露的文字样式候选；公共
防御克隆、两次命令遍历和所有中间 Build 保留。稳定同类样式批次的 Clone
从 N 次变为首次成功前 p 条 NoChange 加首次成功的 p+1 次；全 NoChange
仍为 N 次。新增动态 IReadOnlyList、初始 Clone/Build 错误优先级、revision
溢出及深层隔离回归，非样式动态命令仍走旧防御分支。内容事务、Cloner、
Builder 均未改。分配减少已测得，但普通 GC 重复目标和单命令控制有耗时
风险记录，详见进度报告，后续先追踪，不以无 GC 窗口代替真实性能验收。

## 阶段 4：Inspector 刷新

执行状态：本次固定范围开发和自动回归已完成，按用户要求独立提交；触发关系、
实现、保留决定、相关历史提交及验收限制见 [评审资料](inspector-refresh-review.md)。
下列交互约束继续有效；整组刷新跳过和回调合并已决定保留，不列为后续候选。
直接相关存量失败已在统一收尾完成本机回归；真实桌面人工验收仍未完成，不标为已验证。

主要涉及 `app/ViewModels/MainViewModel.cs` 的 RefreshPositionEditor、
RefreshSelectedContentEditors，各编辑器 ViewModel 和必要的 Views 绑定。
先建立“编辑命令→影响范围→通知/重配置”的触发图，识别重复派发、重复计算，
再按一个编辑器组评估最小增量更新，不一次改全部 Inspector。

先固定草稿脏状态、非法未提交文本、焦点/光标、多选、模板切换、reset/restore、
localization、弹窗、指针捕获、debounce/hint 取消、错误显示和预览次数。
即使值没有变化，原 Configure 也可能取消输入或重建选项；不能仅靠字段相等
就跳过调用。通知顺序或上述状态不等价时，不实施增量跳过。

相关测试：TemplateSessionIntegration、ContentDraftSession、
ContentToolbarBatchIntegration、ContentApplyToDropdown、TypographyBatchEditor、
SliderValueEditor、TemplateExitConfirmation、PreviewRenderScheduler 等，并用
实际 Avalonia 交互补充焦点/弹窗/拖动验证。与这类状态直接相关的存量失败或
初始化波动先定位，不在不可靠基线上继续扩大修改。

## 原生安全与兼容专项

`native/watermark_core/src/info_bar_text_renderer.cpp`、
`info_bar_logo_renderer.cpp`、`raster_frame_renderer.cpp` 有八处
floor/ceil/round→int64 守卫。需要先核对 double 表示的 INT64_MAX 上界舍入、
2^63 输入及转换可达性，再决定是否存在安全缺陷。覆盖上下边界及 nextafter、
NaN/inf、正负零、半整数，保留三种舍入和原错误路径；开启可用平台的
float-cast-overflow/UBSan 等诊断，并验证 MSVC。

若确认缺陷，作为独立安全修复处理，明确异常边界变化，不伪装成纯等价精简。
确认正确后再评估内部 inline 共享；不能为合并复制原疑点，也不能删除转换后
的加法、宽高或 stride 溢出守卫。fits_size_t/try_multiply 小工具的共享收益
较低，仅在已有适用内部工具且保持边界/noexcept 时处理。

执行结果：第十五轮已完成安全修复；第十八轮再将八份实现集中到私有
`src/rounded_int64_conversion.h` 的三个 static inline 函数。保持用户选择的
`constexpr double two_pow_63 = 0x1p63;`、边界说明、noexcept、内部链接、
原调用及后续溢出守卫；本轮属于等价共享，不再次改变数值接受范围。

预览与缩略图 resize 不直接合并：preview 使用预乘 alpha 插值，thumbnail
逐通道插值；target_long_edge=0 的接受规则也不同。只有经逐像素对比和基准
证明等价的 RGB/采样坐标部分可评估共享，不能改变透明边缘或缩放算法。
相关原生验证包括 text renderer、Logo、raster frame、native request、
preview frame、thumbnail、color management，以及托管 Native ABI/帧桥接。

以下继续保留，不能因命名为旧入口或没有直接 C# 调用而删除：

- public ContentEditorViewModel/ContentItemEditorViewModel；同文件的
  SeparatorOptionViewModel 被当前 UI/Logo 使用，并调用旧类 FormatSeparator。
- MetadataExtractor 可选公开后端与依赖；Avalonia.Headless 的预览生成 CLI；
  MinimalImageRenderPipeline/MinimalTemplateRenderer/TemplateLayoutCalculator 的
  实际 render CLI、DI 与测试入口；v7/v8 native 请求兼容及公共 C ABI。
- SafeHandle、RAII、codec 错误跳转隔离、模板语义模型与 Native DTO、两种
  不同策略的缩略图缓存、跨平台分支和跨信任边界的重复输入校验。
- AvaloniaUI.DiagnosticsSupport 在确认构建注入和调试功能前不列删除。

职责保持：C++ 拥有解码、ICC/像素/采样/渲染和 ABI 生命周期；C# 拥有模板语义、
元数据、布局编排、候选验证及原子状态提交；Avalonia 拥有绑定、交互与显示。
共享纯规则，不跨层搬移状态所有权或像素循环。

## 每个模块的验收与最终收尾

当前状态：本机自动验收已通过，详见 [统一收尾报告](refactoring-closeout.md)。
以下保留验收要求；跨平台、人工交互和整图性能项目仍明确未验证。

1. 修改前说明最小设计、可复用方案和主要取舍；固定旧实现结果。正常契约的
   新回归先在旧实现上运行，安全缺陷样例单独记录，不能混淆基线与预期修复。
2. 仅修改本模块必要文件，执行相关测试；每个提交批次核对全量失败集合和
   Release 构建。原生变更执行相关及完整原生测试；保存首次波动/挂起证据，
   重跑结果不能覆盖首次结果，不靠更改测试并行配置获得通过。
3. 核对公共 API、序列化与错误顺序；图像相关变更检查像素/ICC/方向/stride/
   alpha/16 位输出和六张预览。动态 ICC 时间戳疑点单独调查，不归一化预期
   来隐藏原测试失败。必要拥有权与防御性隔离始终优先。
4. 性能候选用相同构建模式、输入、硬件、预热与重复测量，记录耗时分布、
   分配、复制和大输入峰值内存及测量波动。不得增加不必要的像素复制；若
   出现稳定退化或没有足够收益，缩小范围或停止该候选。
5. 每模块报告文件与原因、删除/合并实现、生产/测试规模、复杂度/分配指标、
   测试及失败对比、风险、未处理项；独立提交并保留可回退边界。

原 51 项已完成逐项归因及本机回归闭环；以下是归因前的历史分布与核查要求。
当前较集中的类为 CardFrameTests、TemplateGeometryResolverTests、
UserTemplatePersistenceIntegrationTests、TemplateFontInheritanceTests、
BuryFrameTests；这只是分布，不是已经确认的根因。单独追踪 Avalonia 重复
初始化/线程停滞、SliderValueEditor 事件次序、第六轮颜色管理首次失败及 ICC
时间戳疑点。依据现有产品契约处理，不回退功能或改预期来凑全绿。

最后执行完整托管/原生回归、Debug/Release、预览/公开 API/格式对比、
Windows/Linux/macOS 可用构建与实测、适用 sanitizer 和受控图像/内存基准。
未具备环境或不能在保持当前行为约束下修复的项目，明确标为未验证/延期，
不能以 Windows 成功或局部方法基准替代跨平台和整图验收。

文件/目录删除、批量重命名/移动等操作遵循用户提供的 AGENTS 规则，在实际
执行前说明影响并取得明确同意；本计划未执行或预先授权这些操作。
