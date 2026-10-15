# Inspector 刷新阶段评审资料

本次开发范围固定为 Content 选中槽位的派生属性，以及多选 Typography 配置中的局部共享计算。目标是在现有刷新时序内减少重复枚举和临时分配，保留模块边界、公共 API、草稿、错误和交互生命周期。

本阶段不再追加其他代码精简候选。以下“保留”是对当前方案的最终取舍，不是待继续实施的下一轮优化。完成本次实现与验证后，由用户评审是否接受修改，以及是否需要整理相关历史提交；本次不改写或 squash 历史。

## 1. 刷新触发关系

```mermaid
flowchart TD
    A[属性编辑已提交 / 部分验证失败回填] --> R[RefreshPositionEditor]
    B[内容草稿提交成功] --> R
    C[丢弃草稿 / reset / 模板切换与恢复] --> R
    R --> G[依次配置 Position / Overlay / Logo / PhotoCorners / Spacing / Background]
    G --> D{forceContent 或 Content 非脏状态}
    D -->|是| CC[Content.Configure]
    D -->|否| S[RefreshSelectedContentEditors]
    CC --> CS[停止 debounce / 释放旧槽位 / 重建槽位 / 恢复选择]
    CS --> X{选中目标发生变化}
    X -->|是| CB[同步 selectionChanged 回调]
    CB --> SC[RefreshSelectedContentEditors]
    X -->|否| CT[继续 Content 的弹窗、可见性和 Reset 通知]
    SC --> CT
    CT --> S
    S --> T[Typography.ConfigureSelection / 绑定样式编辑器 / 更新 Content Reset]
    T --> E[导出命令 / 模板会话通知]
    U[用户 Select / Toggle] --> UC[selectionChanging: 提交字号输入]
    UC --> US[更新选中目标 / 高亮 / 分隔编辑器]
    US --> UCB[selectionChanged → RefreshSelectedContentEditors]
```

关键调用边界：

- `RefreshPositionEditor` 总是按原顺序配置六个常规编辑器组。Content 只有在 `forceContent || !ContentEditor.IsDirty` 时重建；随后总是刷新选中内容对应的 Typography。
- `ApplyContentSection` 提交后使用 `forceContent: !_isLiveContentEditingEnabled`。实时编辑保留 Content 槽位和输入焦点所依赖的对象，不能因为数据已提交就统一重建。
- `DiscardContentDraft`、内容重置和模板恢复等分支强制重建 Content；模板切换还会重置选择。恢复模板时，`Configure` 之后还会恢复会话草稿和选择状态。
- `Content.Configure` 首先停止自动提交计时器，再处理弹窗、释放旧槽位、清空错误和脏状态、重建槽位、恢复选择，最后恢复样式弹窗状态、可见性和 Reset 通知。这里不等同于一个纯粹的“赋新值”操作。
- 用户改变选中目标前，`selectionChanging` 会提交当前字号输入。之后的选择通知、分隔编辑器更新和同步回调有明确先后关系。
- `RefreshSelectedContentEditors` 依次重建 Typography、将当前样式编辑器绑定到 Content 槽位、更新 Reset 可用性。字体/字号/颜色编辑器的释放也承担计时器取消和输入状态清理职责。

存在一条实际的重复路径：Content 重建时，如果选择变化，同步回调已经刷新过 Typography；外层 `RefreshPositionEditor` 仍会在 Content 完成配置后再次刷新。两次刷新发生在不同的 Content 状态边界，不能直接按“重复调用”删除其中一次。

## 2. 本次实现边界

| 位置 | 采用的简化 | 保留的行为 |
|---|---|---|
| `ContentSectionEditorViewModel.SelectedSlots` | 从 InfoBars 直接枚举、过滤并生成选中快照，省去 `ApplyToOptions` 生成的完整未过滤数组 | 每次 getter 都读取当前集合；保持 InfoBar/slot 顺序与目标判等 |
| `ContentSectionEditorViewModel.IsSeparatorEditable` | 一次 getter 内只取得一次选中槽位快照 | 空选择为不可编辑；先检查全部槽位的可见性，再检查可编辑性，保留两阶段短路 |
| `TypographyTargetEditorViewModel.ConfigureMultiple` | 三类共享 capability 在本次调用内分别计算一次，字号/颜色后续配置复用已有结果 | 字体、字号、颜色的计算顺序；单项和聚合编辑器的 Configure/Dispose/通知顺序；字号无交集时派生 Fixed capability |

Content 的选中快照只在一个无通知的 getter 内使用，不提升为字段，也不跨 `PropertyChanged`、集合通知或回调复用。槽位可见性和可编辑性仅读取字段及 capability 的 Mode/Editable init 标量属性；不假设其集合或 Target 引用深不可变。

Typography 的 selection 列表由 `ConfigureSelection` 在本次调用内创建，未向外暴露；`TypographyTargetConfiguration` 和 `ResolvedCapability` 为使用普通 init 属性的 record。共享 capability 的复用限定在当前配置过程，不缓存字体注册表、模板或编辑器状态。字号和颜色编辑器不会修改传入的 capability。

## 3. 明确保留的设计

| 候选 | 决策与原因 |
|---|---|
| 仅比较模板、capability 引用或字段值后跳过 Configure | 保留现有 Configure。相同数据也可能需要取消 debounce、丢弃非法输入、刷新选项或释放编辑器；引用相等不能证明这些状态等价。 |
| 合并 Content 配置期间的 selectionChanged 回调与外层最终刷新 | 保留两处调用。回调发生在 Content 完成可见性、样式弹窗恢复和 Reset 通知之前；抑制或推迟它会改变可观察状态、通知重入及异常发生位置。 |
| 为整个 Inspector 引入刷新标记、批处理器或依赖图调度器 | 保留现有直接调用关系。本次局部计算去重无需新增状态机；通用调度层增加的复杂度和交互风险没有足够收益支持。 |
| 根据 PreviewImpact 跳过个别编辑器组 | 保留逐组配置。PreviewImpact 描述图像渲染影响，不能覆盖 UI capability、草稿、错误、选项及重置状态的全部依赖。 |
| 全局缓存 SelectedSlots、ApplyToOptions 或 capability 查询结果 | 保留按需读取。集合和通知回调可能重入；跨通知缓存需要额外失效规则，可能暴露旧槽位或已释放编辑器。 |
| 重写 Content 槽位构造、模板目标查询、View 绑定或图像处理流程 | 保留现状。这些不属于本次固定边界；不以本阶段名义追加改造。 |

上述保留项不计作“已经完成的增量刷新”。本次完成的是触发关系梳理、明确取舍和安全范围内的重复计算收敛。实际桌面焦点、弹窗和拖动交互尚需区分自动测试与人工验收，不能据此文档宣称已经手测。

## 4. 既有 Inspector 相关提交

以下按仓库实际先后顺序列出用户可评审的六个相关提交。它们是 Inspector 改动的历史集合，**并非六个连续、只涉及 Inspector 的提交**。

| 顺序 | Commit | 原始标题 | Inspector 相关内容 | 同一提交的其他范围 |
|---|---|---|---|---|
| 1 | `cb9eb57` | `[refactor][描述：合并BGRA打包与编辑器重复步骤]` | MainViewModel 两处选中目标刷新共用方法；Typography 共用属性编辑器释放步骤 | 图像探测文件流；原生 BGRA 打包/量化/预乘工具及测试 |
| 2 | `e94de82` | `[refactor][描述：精简元数据快照、编辑器状态与ICC包装]` | Content 移除单字段目标包装、合并草稿提交成功分支、复用 token 清理；百分比编辑器移除冗余暂存状态 | EXIF 元数据扫描；原生 ICC 私有包装及所有权验证 |
| 3 | `6f510ba` | `[refactor][描述：复用默认分隔选项并减少UI解析临时分配]` | InfoBar 默认分隔选项构造及标签赋值共享，保留发布/通知顺序 | RGB 和快门解析的局部 Span 与相应测试 |
| 4 | `9958c25` | `[refactor][描述：统一内容目标身份判等]` | Content、Typography 查询复用目标身份判等 | 水印编辑服务和旧 Content 编辑器同样复用；并非仅刷新代码 |
| 5 | `8ebdb88` | `[refactor][描述：复用有效文本槽查询]` | Content、Typography 查询有效文字槽位共用实现 | 内容事务服务、旧 Content 编辑器和查询合同测试 |
| 6 | `0900425` | `[refactor][描述：复用内容覆盖查询]` | Content 配置读取 InfoBar/slot 覆盖共用实现 | 内容事务服务、旧 Content 编辑器和覆盖查询合同测试 |

相邻关系与范围：

- `e94de82` → `6f510ba` 在历史中相邻。
- `9958c25` → `8ebdb88` 在历史中相邻。
- `cb9eb57` 与 `e94de82` 之间还有四个其他重构提交；`6f510ba` 与 `9958c25` 之间还有两个；`8ebdb88` 与 `0900425` 之间还有原生整数转换修复 `d8ec703`。
- `cb9eb57..0900425` 整段历史包含多个原生、图像处理、候选对象和安全修复主题，不能整体标为纯 Inspector 修改。

本次只提供来源、顺序和混合范围供用户评审。若后续决定合并提交，需要先明确是否只整理真正相邻的提交，或需要从混合提交中拆出 Inspector 部分；本次未执行 rebase、reset、cherry-pick 或 squash。

## 5. 验证范围与结果

相关既有测试覆盖：

- `ContentBatchSelectionTests`：多选、高亮、模板重配后选择恢复、移除无效目标、混合分隔策略、仅修改选中项。
- `ContentApplyToDropdownTests`：多选与刷新期间弹窗保持；点击其他区域关闭；模板切换/清空时关闭；本地化选择数量通知。
- `ContentDraftSessionTests`：非法草稿和错误恢复、草稿所有权、样式/高级面板展开状态、有效提交保留槽位/token 对象、清理前取消 hint，以及选项发布/异常顺序。
- `TypographyBatchEditorTests`：多选混合状态、缺失/固定 capability、无字体/字号交集、批量提交回调同步重配、空选择和精确目标查询。
- `ContentToolbarBatchIntegrationTests`：MainViewModel 的多选字号/颜色提交、revision 次数、选中项保持和内容不变。
- `TemplateSessionIntegration`、`TemplateExitConfirmation`、`SliderValueEditor`、`PreviewRenderScheduler`：会话、未保存确认、滑块和预览调度的相关回归。

| 验证 | 本次结果 |
|---|---|
| 现有九组相关测试改前基线 | 241 项：237 通过、4 失败 |
| 新增选择/绑定契约测试，生产改动前 | 7/7 通过 |
| 同九组加新增测试，改后 | 248 项：244 通过、4 失败；失败名称与改前完全一致 |
| Debug 测试构建 / Release 应用构建 | 成功；Debug 保留 NU1900 漏洞索引不可达警告 |
| 全量托管回归 | 1796 项：1745 通过、51 失败、0 跳过；失败名称与第二十一轮完全一致，无新增或消失 |
| 独立代码审查 | 通过；未发现阻断项 |

新增 `ContentInspectorRefreshContractTests` 覆盖选中项展示顺序和快照隔离、
草稿及弹窗状态、group/slot/token 对象身份、读取绑定时零通知/零提交，
以及可编辑/固定/隐藏、Editable=false/null 和空选择的分隔符门控。
所有既有测试、断言、初始化、并行及排除配置保持不变。

| 代码规模与重复计算 | 改前 | 改后 |
|---|---:|---:|
| ContentSectionEditorViewModel 物理行数 | 2073 | 2075 |
| TypographyEditorViewModel 物理行数 | 908 | 911 |
| 本次生产文件总行数 | 2981 | 2986 |
| 单次 SelectedSlots getter 的 ToArray 调用数 | 2 | 1 |
| 可见且非空选择时，IsSeparatorEditable 的选中快照求值次数 | 2 | 1 |
| 同一路径中 ToArray 调用数 | 4 | 1 |
| 字号和颜色均存在时，ConfigureMultiple 的 SharedCapability 调用数 | 5 | 3 |

生产增加 5 行，消除重复物化和最多两次能力数组/派生 record 构造，未增加
持久状态。空集合 ToArray 可返回共享空数组，因此上表统计调用数，
不声称所有路径都减少同等数量的实际堆分配。没有新增图像或像素复制，
没有执行耗时基准，不以代码变化宣称整图速度提高。

四项相关存量失败包含 Slider 跨线程、会话字体断言、背景项缺失和 Blurry
能力不允许；其存在限制了完整 UI 验收。本次只验证保持已记录行为，未修复
这些既有问题，也不以“没有新增失败”声称全部交互已验收通过。

本次构建和测试结果位于 `build/cmake/debug-tests/test-results/` 的
`inspector-refresh-baseline.trx`、`inspector-refresh-new-before.trx`、
`inspector-refresh-related.trx`、`inspector-refresh-related.log`、
`inspector-refresh-release.log`、`inspector-refresh-full.trx`、`inspector-refresh-full.log`。
这些是本地产物；新测试和本报告属于可提交项目文件，没有新增临时验证程序。

未执行真实桌面焦点/光标、拖动指针捕获或弹窗定位人工验收；测试中 popup
布尔状态和对象身份保持不等同于桌面手测。未执行跨平台运行、sanitizer、
整图性能或峰值内存基准。上述验收限制留给本次评审及统一收尾明确处理。

## 6. 评审与结束条件

用户已要求将本次 Inspector 代码、测试和评审资料独立提交，不合并或改写上述历史提交。既有未提交的载荷判断精简属于前一轮主题，继续留在工作区，不混入本次提交。随后直接进入统一收尾。

保持现状的项目已有明确理由，不再自动衍生新的 Inspector 优化轮次。未完成的统一测试失败收尾和平台/交互验收单独列明，不用新的代码精简替代收尾。
