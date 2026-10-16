# 渐进式精简与重构计划

日期：2026-10-12。基线提交：`358906c`。

## 范围和约束

各轮只处理能够保持现有功能、UI 行为、文件格式及公共 API 的内部冗余。
每个模块独立修改、执行相关测试，并核对是否增加基线以外的失败。
不删除文件，不删除有效测试，不调整已有测试预期，不更新依赖或顺带重写。
核验中确认的安全缺陷独立处理并标记非法输入的行为变化，不计为等价精简。

继续保留 C ABI、SafeHandle、RAII、跨平台分支、codec 错误跳转隔离、深快照隔离、
模板语义模型与 Native DTO 的边界、两种缩略图缓存各自的策略。

## 第一轮实施顺序

| 模块 | 计划与原因 | 相关验证 |
| --- | --- | --- |
| 原生帧所有权 | 两个生产入口共用内部 FrameOwner，避免释放时类型不匹配；不改变像素算法 | preview_frame_api、thumbnail_api、托管 ABI 与帧桥接测试 |
| 图片租约 | 复用模板租约的单引用原子释放方式，避免并发 Dispose 拆分 owner/entry | ThumbnailCacheTests、TemplateThumbnailServiceTests；增加并发借用与最终释放回归 |
| 私有几何遗留 | 移除没有调用者的 FrameSideSpec 厚度计算重载 | TemplateGeometryResolverTests；原有失败与基线比较 |
| 原生请求解析 | 在校验完成后移动临时拥有型 DTO，减少字符串和集合深拷贝 | native_render_request、font_fallback、preview_frame_api、raster_frame_renderer |
| 预览代理复用 | 私有代理键只包含影响像素解码的状态，文字修订号仍保留在最终渲染键 | 新增真实 Native 代理复用、替换、失败保留测试 |
| 图片缓存索引 | 删除没有参与淘汰决策的链表；保留优先级与访问序号 | ThumbnailCacheTests；增加优先级和同优先级访问顺序回归 |
| 分隔符比较 | 两个 nullable 私有比较函数复用已有 sealed record 值相等 | 内容编辑、批量编辑、重置及运行时覆盖比较测试 |
| 收尾 | 核查修改范围、代码规模、公共入口、文件格式；完成全量回归与 Release 构建 | 全部原生 CTest、全部托管测试、Release 构建、diff 检查 |

## 验收方式

记录生产代码和测试代码的物理行数，分别统计，排除生成文件及第三方代码。
同时记录实现份数、索引份数、原子释放状态数、解析交接处的深拷贝及代理重建条件。
行数变化作为规模证据，不作为成功的唯一标准。

所有原有测试均保留。已有失败单独记录；新失败不得通过修改预期或排除测试掩盖。
本机验证 Windows。Linux/macOS 没有运行环境时明确标记未验证，不把 Windows
构建成功当作跨平台验收。第一轮不修改任何平台分支或图像缩放/颜色算法。

## 基线结果

- Debug 测试配置与构建成功。
- 原生 19 组 CTest 全部通过。
- 托管正常本机环境：1206 项，1120 通过，86 失败，0 跳过。
- 失败发生在修改前，涉及几何默认值、字体、模板校验和对象比较等；需要另行定位，
  本轮保留现状及测试预期。
- 沙箱运行曾出现 VSTest/testhost 连接超时、临时文件重命名拒绝及 Avalonia 初始化失败。
  采用正常本机环境重复运行原测试得到上述基线，没有更改项目测试配置。
- 原始基线结果保存于 `build/cmake/debug-tests/test-results/refactor-baseline.trx`。

## 后续阶段，暂不纳入第一轮

| 优化项 | 进入条件 |
| --- | --- |
| 旧 Content 编辑器、MetadataExtractor 后端、Repository Rename、LayoutResult | 当前涉及公开类型或方法；先明确兼容策略，不能直接移除入口或生产依赖 |
| 方向和 BGRA 像素工具共用 | 第二轮已共用方向、通道读写和 ICC 字节复制；BGRA 转换及颜色入口策略继续保留 |
| 统一 alpha 缩放、替换旧 Minimal CLI | 当前算法/边框角部/色彩输出可能不同；属于行为变更，本轮暂缓 |
| 重置省去完整 Clone | 原 Clone 还验证非法内容和归一化空集合；避免为了优化再增加复杂校验层 |
| 流式读取文件信息 | 保持 Stream、ICC、坏文件错误及公共元数据后端行为，避免重复解析和额外拷贝 |
| 批次只构建一次、模板快照一次验证 | 第二轮已精简快照消费路径；批次构建仍需保留中间校验、原子回滚和异常边界后再处理 |
| Inspector 增量刷新、多选轻量目标 | 先建立草稿、焦点、弹窗、指针捕获、选中状态与取消待提交输入的回归基线 |

## 第一轮实际完成情况

7 个独立模块已经完成，修改留在工作区，未删除任何文件。

| 修改文件 | 原因 |
| --- | --- |
| `native/watermark_core/src/preview_frame_owner.h`（新增）、`preview_frame_api.cpp`、`thumbnail_api.cpp` | 两个帧生产入口与释放函数使用同一个真实拥有者类型；类体来自原 PreviewFrameOwner，不增加像素缓冲或改变像素处理 |
| `native/watermark_core/src/native_render_request.cpp` | 14 处拥有型 DTO 的最后交接改为移动；所有校验、错误信息和版本分支保留 |
| `app/Services/Images/ThumbnailLease.cs` | owner 只读，Dispose 只原子交换 entry，避免并发释放拆分状态 |
| `app/Services/Images/ThumbnailCache.cs` | 去掉冗余链表及节点；真正的 Retention/LastAccessSequence 淘汰规则与新条目序号语义保留 |
| `app/Services/Rendering/TemplateGeometryResolver.cs` | 删除没有调用者的私有 FrameSideSpec 重载 |
| `app/Services/Rendering/PreviewRenderScheduler.cs` | 去掉私有代理键中的文字元数据修订号；公开渲染请求键与过期提交检查保持 |
| `app/Services/WatermarkEditing/ContentSectionEditService.cs`、`WatermarkOverrideReducer.cs` | 5 个调用复用现有 sealed record 的值相等，删除两个重复 nullable 私有比较函数 |
| `tests/Parergon.TemplateContractTests/ThumbnailCacheTests.cs` | 增加 3 个测试：并发借用释放、优先级淘汰、同优先级访问顺序；原有测试及预期保持 |
| `tests/Parergon.TemplateContractTests/PreviewRenderSchedulerTests.cs`（新增） | 增加 6 个用例，使用真实 Native 解码，验证代理复用、身份/版本/方向/级别变化及替换失败后的资源保留 |
| `docs/refactoring-progress.md`（新增） | 保存开发计划、实际实施范围、度量、测试结果和后续事项 |

新的代理测试在修改缓存键前重现了文字元数据编辑导致重新解码的问题；修改后通过。
测试通过反射观察现有私有缓存入口，没有为测试新增生产公共 API。

## 规模与复杂度对比

下表只统计本轮涉及的生产文件（包含新增内部头文件）与测试文件，使用物理行数，
不包括文档、第三方源码、生成代码或构建产物。

| 指标 | 重构前 | 重构后 |
| --- | ---: | ---: |
| 涉及生产代码行数 | 8044 | 8000 |
| 涉及测试代码行数 | 60 | 285 |
| 帧拥有者实现 | 2 | 1 |
| 每个图片租约的释放原子交换 | 2 | 1 |
| 图片缓存维护的顺序索引 | 2（链表、访问序号） | 1（访问序号） |
| 未使用的私有厚度重载 | 1 | 0 |
| 重复 nullable 分隔符比较函数 | 2 | 0（复用 record） |
| 本轮识别的解析 DTO 可避免复制交接点 | 14 | 0（改为移动） |
| 仅修改文字元数据时创建新像素代理 | 是 | 否 |

生产代码净减少 44 行，测试净增加 225 行。复杂度改善依据实现和状态份数、
无用分支及资源操作统计，不宣称已经测量整仓库的圈复杂度。
图像算法、序列化格式、公共声明及平台分支没有修改；没有新增像素内存拷贝。
未进行受控耗时/峰值内存基准，因此不以测试运行时间变化宣称速度提升。

## 模块和全量验证结果

| 验证 | 结果 |
| --- | --- |
| FrameOwner：preview_frame_api、thumbnail_api | 2/2 组通过 |
| Parser：native_render_request、preview_frame_api、font_fallback、raster_frame_renderer | 4/4 组通过 |
| Lease / Proxy / Geometry 模块 | 20 项：11 通过，9 失败；9 个几何失败与基线相同。Lease 3 项、Proxy 6 项全部通过 |
| Cache / Separator 相关内容编辑、草稿、批量编辑、重置及覆盖比较 | 81/81 项通过 |
| 最终原生全量 CTest | 19/19 组通过 |
| 最终托管全量 | 1215 项：1129 通过、86 失败、0 跳过；失败名称集合与基线完全一致，无新增失败 |
| 新增测试用例 | 9/9 通过 |
| Release 完整构建 | `cmake --workflow --preset release` 成功，并生成、组装 6 张模板预览 |
| Debug 模板预览等价性 | bury、card、classic_camera、impression、minimal、overlay 共 6 张 PNG 的 SHA-256 逐张与重构前一致 |
| 差异检查 | `git diff --check` 通过；未删除或调整原有测试预期 |

测试记录位于 `build/cmake/debug-tests/test-results/`：

- `refactor-baseline.trx`：修改前完整托管基线。
- `refactor-final.trx`：修改后完整托管结果。
- `refactor-modules-1-verified.trx`、`refactor-modules-2.trx`：模块验证。
- `refactor-final-native-tests.log`：19 组原生测试。
- `refactor-preview-comparison.json`：6 张 PNG 的前后哈希。

首次模块运行中新增并发测试捕获 Avalonia UI 上下文而等待；该测试改为同步
`Parallel.For` 并发加 join，保留所有断言，避免依赖 UI pump。最终新增测试没有分析器警告。
构建仍有 NuGet 漏洞源无法访问的既有 NU1900 警告，未更改包或屏蔽警告。

## 尚未处理事项

用户随后要求先推进实际精简、最后统一检查测试失败，因此原有 86 个失败的根因
分析暂后移。模块测试和失败名称比对继续执行；本轮引入的新失败即时处理。
尚未实施的后续阶段继续保留，第二轮完成范围见下文。
Linux/macOS 构建与运行、内存诊断工具和受控性能基准尚未执行；本轮没有改动相关平台代码。

## 第二轮实际完成情况

按新的实施顺序，完成 3 个独立模块；没有删除文件、修改原测试预期或增加产品功能。

| 修改文件 | 原因、收益和边界 |
| --- | --- |
| `native/watermark_core/src/preview_image_operations.h`（新增）、`preview_frame_api.cpp`、`thumbnail_api.cpp` | 通道读写、ICC 字节复制及八方向变换各由两份合并为一份内部实现；入口保留薄函数及原错误文案、错误顺序。normal 仍移动原缓冲，其他方向仍按原算法分配目标；缩放、alpha、BGRA 和颜色转换策略未合并 |
| `app/Services/Templates/UserTemplateSerializer.cs` | 内部 Prepare 返回命名值元组，复用原 Clone → 完整 Validate → 最终 JSON 顺序及验证时已计算的能力集合；没有增加快照包装类或跨调用缓存 |
| `app/Services/Templates/TemplateThumbnailRequestFactory.cs` | 消费已隔离的快照，省去 Serialize 后再 Deserialize 的重复验证；仍从整文 JSON 提取 overrides 原文生成 key，仍调用注入 Builder |
| `app/Services/Templates/UserTemplateService.cs` | OpenSession 消费同一快照及能力集合；Session 自有深克隆保留，RenameAsync、SaveAsAsync、SaveAsync 等路径没有扩大修改范围 |
| `app/Services/Native/NativeImageOrientationMapper.cs`（新增）、`NativePreviewBitmapRenderer.cs`、`NativeThumbnailBitmapRenderer.cs`、`NativeImageExportWriter.cs` | 三份完全相同的方向范围/默认值映射合并为内部静态函数；无实例、无像素缓冲、无公共 API 变化，格式检查及异常仍由原入口负责 |
| `native/watermark_core/tests/preview_image_operations_tests.cpp`（新增）、`native/watermark_core/CMakeLists.txt` | 注册一组新原生测试，包含 8 方向 × 4 像素格式 × 2 stride 的 64 个独立参考矩阵，以及透明度字节、padding、ICC 所有权、通道位深和错误顺序检查 |
| `tests/Parergon.TemplateContractTests/UserTemplateSerializerTests.cs`、`TemplateThumbnailRequestFactoryTests.cs` | 新增 18 个托管用例，验证协议输出、稳定 key、深隔离、legacy 加载、整数编辑限制、异常顺序及注入 Builder 边界；原有测试及辅助样本保持 |

公开 Deserialize 仍独立承担旧文件小数圆角升级。Prepare 对内存输入仍完整验证，
没有把旧文件迁移逻辑当成接受非法新编辑的捷径。保存格式、JSON 配置、revision
算法、thumbnail fingerprint 版本和公共类型声明均未修改。

## 第二轮规模及复杂度

| 指标 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 第二轮涉及生产文件物理行数，含新增内部文件 | 2921 | 2865 |
| 两轮全部涉及生产文件物理行数，共 18 个文件 | 8872 | 8772 |
| 两轮涉及测试文件物理行数，共 5 个文件 | 570 | 1295 |
| Native ICC 复制 / 通道读取 / 通道写入 / 方向算法实现份数 | 各 2 | 各 1 |
| C# 原生方向映射实现份数 | 3 | 1 |
| ResolveCapabilities 每次能力解析 | 2 | 1 |
| CreateForUser 完整文档验证次数 | 2 | 1 |
| CreateForUser 内部有效模板构建次数，含最终注入 Builder | 3 | 2 |
| OpenSession 完整文档验证次数 | 3 | 1 |
| OpenSession 能力解析次数 | 4 | 1 |

第二轮生产代码净减少 56 行；两轮累计净减少 100 行。测试累计增加 725 行；
CMake 测试注册增加 13 行，单独统计，不计入生产或测试源码行数。
上表的调用次数来自成功路径代码检查，Session 自有克隆不包含在可删除的重复中。
统计文件集合随实施范围扩大，因此不要将第一轮 8044 行与累计 8872 行直接比较。

## 第二轮风险与验证

| 修改 | 需要关注的影响 | 验证和保留设计 |
| --- | --- | --- |
| Native 像素工具共用 | 性能、内存安全、像素/ICC 输出 | 原算法逐段复用；PixelBuffer/DecodedImage 仍按 RAII 移动，没有新增像素复制。矩阵验证 normal 缓冲和 ICC 指针保持、其他方向全部通道输出、padding 及异常顺序 |
| 模板快照复用 | 文件格式、缓存 key、异常顺序、可变集合隔离；减少重复 CPU/分配 | 原 JSON 深克隆、完整验证及 final Serialize 保留；旧/新程序集分进程执行固定空/复杂覆盖样本，JSON/effective 数据逐字节、revision/key 完全一致；保留 legacy、隔离及持久化测试 |
| C# 方向映射共用 | null/非法方向回退和原生请求行为 | 保留 1..8 原范围与 Normal 回退；现有 Preview/Thumbnail/Scheduler 相关模块测试及全量测试 |
| 第一轮 FrameOwner / Lease | 内存安全和并发最终释放 | 同一个真实拥有者类型、单一原子释放状态；原入口与新增并发回归通过 |
| 第一轮 Proxy / Cache / DTO 移动 | 重解码性能、淘汰行为及所有权交接 | 私有键收敛、原淘汰语义、14 个最后交接移动；新增代理和缓存测试、原解析测试及模板 PNG 等价检查 |

未运行受控性能、峰值内存或 sanitizer 基准，不用构建/测试耗时变化宣称速度提升。
Windows 已构建执行；Linux/macOS 和完整交互式 UI 回归尚未执行，平台分支及 UI
视图文件没有修改。

| 验证 | 结果 |
| --- | --- |
| 第二轮相关托管模块 | 166 项：135 通过、31 失败，失败全部属于原基线；新增 18 项全部通过 |
| 原生全量 CTest | 20/20 组通过，包含新增矩阵组 |
| 原/新程序集字节比较 | 空及复杂覆盖 2 个样本的 JSON、有效模板数据、revision、thumbnail key 全部相同 |
| Release 完整构建 | 成功，重新生成并组装 6 张模板预览 |
| 最终托管全量 | 1233 项：1147 通过、86 失败、0 跳过；失败名称集合与第一轮完全相同；新增 18 项全部通过 |
| Debug 模板预览等价性 | bury、card、classic_camera、impression、minimal、overlay 共 6 张 PNG 的 SHA-256 逐张一致 |
| 差异检查 | 暂存差异 `git diff --cached --check` 通过；预览字体资源完整保留 |

新增原生错误测试首次直接构造空 DecodedImage，被既有构造守卫提前拒绝；改为合法
moved-from 样本后通过。同一错误文案及顺序断言保留。新增托管隔离样本最初借用了
模板不支持的背景值，改用独立合法复杂覆盖样本；既有测试、原样本及生产校验未改。

第二轮证据：`build/cmake/debug-tests/test-results/refactor-wave2-modules-verified.trx`、
`refactor-wave2-final.trx`、`refactor-wave2-failure-comparison.json`、
`refactor-wave2-native-tests.log`、`refactor-wave2-preview-comparison.json`、
`refactor-source-metrics.json`；旧程序集及比较脚本/结果保存在
`build/cmake/debug-tests/refactor-wave2-baseline/`。

## 后续收尾顺序

1. 统一分析原有 86 个托管失败，按环境、夹具、已有实现缺陷分类；先记录根因，再单独修复，不改预期掩盖行为问题。
2. 继续审查批量编辑中的多次构建，但保留每步验证、原子回滚和异常顺序；本轮没有实施。
3. Inspector 增量刷新、流式元数据、BGRA 工具进一步合并，以及跨平台/性能验证仍待后续安排。
4. 涉及公共入口、生产依赖、文件删除或算法差异的旧实现，不在本轮直接移除。

## 第三轮：原有测试失败归因与最小修正

以第二轮全量运行的 1233 项、86 项失败为固定基线，按失败原因核查现行
`templates/` 和 `assets/fonts/fonts.json`，只修复可确认的运行环境及测试样例错误。
未改模板资源、公共 API、文件格式、UI 逻辑或原有预期值；其余历史预期先保留失败。

| 修改文件 | 原因、处理及边界 |
| --- | --- |
| `app/Services/Images/ExifToolProcess.cs` | 给已打包的 Windows Perl 子进程设置 `LC_ALL=C`，消除继承到不受支持 locale 时写入 stderr 的警告；保留 UTF-8 标准流及 `-charset filename=UTF8`，不改变图片路径传递方式 |
| `tests/Parergon.TemplateContractTests/TemplateThumbnailRendererTests.cs` | 原 record 整体比较将相同内容、不同实例的两个 fallback 列表当成不等；保留外层字段比较，另外逐元素比较中英文 fallback 队列，不关闭字体回退或削弱预览/导出一致性断言 |
| `tests/Parergon.TemplateContractTests/SnapshotDefaultsTests.cs` | 仅给合成模板样例扩展 `Blurry` 能力；真实 `classic_camera` 仍只允许 White/Black，原快照/编辑断言不变 |
| `tests/Parergon.TemplateContractTests/UserTemplateSerializerTests.cs` | 共用复杂覆盖样例改用 `classic_camera` 当前允许的 Black，并复用该样例，移除此前为 Black 再复制所有字段的辅助构造；序列化、强度、深隔离及非法数据拒绝断言不变 |
| `tests/Parergon.TemplateContractTests/OverlayFrameTests.cs` | 尺寸翻倍样例的起点显式设为 12pt，终点仍为 24pt；当前内置模板默认 30pt，原样例实际在缩小；所有尺寸、锚点和可见性断言保留 |
| `tests/Parergon.TemplateContractTests/ImpressionFrameTests.cs` | 正式内存合成测试直接调用已注册的 `TemplateThumbnailRenderer`；此前接口注入优先读取预渲染资产，图片比例与测试构造的样图不一致；生产 DI 不变 |

第三轮的生产改动仅 2 行；前两轮涉及的 18 个生产文件合计 8872→8772 行，
加入本轮 `ExifToolProcess.cs` 后，19 个涉及的生产文件按相同集合计为
9029→8931 行，净减少 98 行。本轮测试源码差异净增加 9 行；复杂覆盖样例的
重复辅助构造由 1 份减为 0。行数仅作范围记录，核心收益仍是前两轮的重复算法、
方向映射及重复验证收敛。第三轮没有修改原生像素路径，不增加像素缓冲或拷贝。

| 验证 | 结果 |
| --- | --- |
| ExifTool 元数据模块 | 7/7 通过，包含特殊字符和 Unicode 路径 |
| 缩略图渲染模块 | 39/39 通过，包含原先失败的 10 项字体队列一致性用例 |
| 序列化与默认快照模块 | 58/58 通过 |
| Overlay 与 Impression 模块 | 65/65 通过 |
| 托管全量 | 1233 项：1182 通过、51 失败、0 跳过；相对 86 项失败基线解决 35 项、新增失败 0 项 |
| 差异检查 | 已暂存和未暂存差异的 `git diff --check` 均通过 |

剩余 51 项全部在第二轮基线失败集合内：

| 失败原因 | 项数 | 处理状态及风险 |
| --- | ---: | --- |
| 内置模板边框、信息栏、字号关联布局或侧栏百分比的历史断言 | 24 | 当前资源与 `docs/template.md` 记录的值一致；直接改生产预设会改变 UI 和导出像素，暂不动 |
| 测试使用 classic 预设不允许的 Blurry，或断言它必须可用 | 9 | 放宽真实能力会改变编辑/保存行为；需为需要 Blurry 的集成场景另选合法预设或明确测试契约 |
| 字体家族、变体、默认字体或资产数量的历史断言 | 16 | 资源清单已调整；把产品字体改回旧值会改变渲染结果，需核定当前预设契约后再维护测试 |
| 旧模板格式版本断言 | 1 | 测试预期 v5，当前模板为 v6；不降级文件格式 |
| Avalonia 测试绑定在不同线程释放 | 1 | 断言之后的测试清理触发线程所有权异常；需单独修复测试调度/释放流程，不改变产品线程语义 |

完整结果见 `build/cmake/debug-tests/test-results/triage-final.trx`、
`triage-final-comparison.json`，以及各模块同目录的 TRX。原生 20/20、Release 构建、
6 张模板预览逐字节等价及 JSON/key 对比的记录保留在第二轮；第三轮仅改 C#
ExifTool 子进程环境及测试夹具，没有重新运行原生、跨平台或受控性能基准。
下一步应先确认当前模板和字体资源的产品契约，再逐组更新对应的历史测试；
Avalonia 线程清理由独立测试基础设施改动处理。批量编辑的逐步构建仍需保留每步
校验和报错顺序，暂不把它作为安全的精简对象。

## 第四轮：BGRA 打包、编辑器重复步骤与文件探测

日期：2026-10-13；本轮基线提交 `09c0208`，开始时工作区干净。
完成三个独立模块，只改内部实现及相关测试。原有测试及预期、产品资源、
XAML、公共 API、C ABI、文件格式和跨平台分支均保留，没有删除源文件。

| 修改文件 | 原因、复用方案及取舍 |
| --- | --- |
| `native/watermark_core/src/preview_image_operations.h`、`preview_frame_api.cpp`、`thumbnail_api.cpp` | 复用已有内部像素工具边界，将两份 16 位读取、16→8 位量化、alpha 预乘和 BGRA 打包合为一份；两个入口仍负责原先的源验证、ICC 处理、大小溢出检查。预览遇到 profile 就转换，缩略图遇到相同 ICC 字节可跳过的策略均保留 |
| `app/ViewModels/MainViewModel.cs` | 两处相同的选中目标刷新、样式编辑器连接和重置可用性更新，共用一个私有方法；所有 Configure 参数、后续通知和会话刷新位置保持 |
| `app/ViewModels/TypographyEditorViewModel.cs` | Configure 和 Dispose 共用字号/颜色编辑器释放与字体选项清理；聚合目标释放、mixed 标志清理、错误清理及事件顺序保持，不引入新状态或编辑器基类 |
| `app/Services/Images/ImageProbeService.cs` | 尺寸及 JPEG EXIF 方向读取共用 Probe 已持有的 FileStream，方向扫描前回到文件头；省去第二次打开文件，保留原容器解析、FileInfo 版本及错误处理 |
| `native/watermark_core/tests/preview_image_operations_tests.cpp` | 在原测试组追加四格式 × tight/奇数 padding 的 8 组显式 BGRA 字节参考、源数据不变检查，以及全部 65536 个 16 位样本和 65536 个 component/alpha 组合的独立数学舍入参考；原有方向矩阵等测试保留，CMake 注册不变 |
| `tests/Parergon.TemplateContractTests/ImageProbeServiceTests.cs`（新增） | 31 个公共 Probe 用例，覆盖方向 1..8 × TIFF 大小端、缺失/无效 EXIF、截断 APP1、PNG、错误文案、路径与文件版本；合成 JPEG 将 EXIF 放在尺寸段之后，验证第二遍扫描必须重置流位置 |
| `docs/refactoring-progress.md` | 记录本轮范围、数据和风险；同时纠正第三轮 ExifTool 文件未计空行的统计口径，累计净减少 98 行不变 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 本轮 6 个生产文件物理行数，包含空行 | 5141 | 5106 |
| 本轮 2 个测试文件物理行数，新增文件此前为 0 | 273 | 581 |
| BGRA 打包、16 位读取、量化、预乘各自实现份数 | 各 2 | 各 1 |
| 选中目标刷新 / 属性编辑器清理步骤实现份数 | 各 2 | 各 1 |
| 每次 JPEG Probe 的 FileStream 打开次数 | 2 | 1 |
| 累计涉及的 22 个生产文件，固定文件集合对比原始 `358906c` | 12128 | 11995 |

本轮生产净减少 35 行，测试增加 308 行；累计生产净减少 133 行。没有增加像素
缓冲或像素复制；共享打包函数仍只分配原有最终 vector，成功后 move 给输出。
每行及格式信息查询没有移入逐通道热循环。没有用测试耗时变化宣称性能提升。

| 需要关注的影响 | 保留设计及验证边界 |
| --- | --- |
| BGRA 输出、性能、内存安全 | 原通道顺序、先降位再预乘的顺序及整数舍入公式保留；16 位读取仍用 memcpy 支持未对齐行。入口的 converted_pixels 所有者持续活到共享函数返回，失败及异常不提前替换输出 |
| UI 草稿、选择、弹窗和释放顺序 | 没有跳过、缓存或延迟刷新；将两个私有 helper 展开后，与基线两文件的原语句、参数和顺序一致；相关选择、同步重配、批量编辑和弹窗测试通过 |
| 文件探测的生命周期及错误 | Probe 自己拥有可 seek 的 FileStream，尺寸读取不关闭它；新增测试在改动前后都通过。POSIX 路径在两次读取之间被替换时，现在尺寸与方向来自同一个已打开文件对象；该竞态及 Linux/macOS 运行尚未实测 |

| 验证 | 结果 |
| --- | --- |
| 编辑器相关模块 | 45 项：42 通过、3 失败；3 项全部属于已记录的 TemplateSession 失败 |
| 新增 Probe 回归，生产改动前 / 后 | 各 31/31 通过 |
| Probe、导入、元数据模块 | 35/35 通过 |
| 原生全量 CTest，过滤原生组 | 20/20 组通过，包含共享 BGRA、preview 和 thumbnail 三组 |
| 托管最终全量 | 1264 项：1213 通过、51 失败、0 跳过；失败名称集合与本轮稳定基线完全相同，新增 31 项全部通过 |
| Release 完整产品构建 | 成功，生成并组装 6 张模板预览 |
| Debug 模板预览等价性 | 6 张 PNG 的 SHA-256 与重构前逐张一致 |

首次修改前托管基线遇到 Avalonia 初始化线程冲突，共 348 项失败；原样复跑
修改前程序集得到 1182 通过、51 失败。首次日志保留，没有调整测试配置或预期。
受限环境中的首次 MSBuild 节点通信停滞被取消，正常本机环境关闭节点复用后
构建成功；没有改项目构建设置。NU1900 漏洞源无法访问警告继续保留。

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave4-baseline-repeat.trx`、`refactor-wave4-ui-probe-baseline.trx`、
`refactor-wave4-probe-final.trx`、`refactor-wave4-final.trx`、
`refactor-wave4-failure-comparison.json`、`refactor-wave4-native-final.log`、
`refactor-wave4-release-build.log`、`refactor-wave4-preview-comparison.json`、
`refactor-wave4-source-metrics.json`、`refactor-wave4-cumulative-metrics.json`。

尚未处理：完整 ImageService 的流式化及 MetadataExtractor 数据边界、Inspector
增量刷新、批量编辑构建次数、旧公开入口和依赖的兼容策略。继续保留逐步验证、
快照隔离、草稿与 UI 输入生命周期。原有 51 项测试失败及 Avalonia 测试线程
基础设施问题仍待专项处理；Linux/macOS、sanitizer、峰值内存和受控性能基准
尚未执行。本轮修改保留在工作区，供独立审查。

## 第五轮：图像读取及编辑候选对象的重复复制

日期：2026-10-13；基线为 `09c0208` 加第四轮已暂存修改。完成三个独立模块，
保留此前暂存内容，本轮修改未暂存、未提交。没有删除或移动源文件，没有改动
旧测试预期、公共 API、C ABI、文件格式、产品资源或 UI 调用流程。

| 修改文件 | 原因、复用方案及边界 |
| --- | --- |
| `app/Services/Images/ImageService.cs` | 私有读取结果改用已有 `ReadOnlyMemory<byte>` 边界；精确类型为 FileStream 或 MemoryStream 时，复用本次 CopyTo 创建的私有缓冲及有效长度，省去末尾 ToArray 整文件复制。自定义流及派生类型保留 ToArray 隔离；元数据请求、当前流位置、调用者所有权及 MetadataExtractor 内部复制保持 |
| `app/Services/WatermarkEditing/WatermarkOverrideReducer.cs` | Typography 和 TextColor 的 item/leaf 四处更新中，复用初始深克隆候选已拥有的 ContentOverride、SeparatorOverride；去掉 8 处重复判空及再次克隆。初始深克隆、外部传入值的复制、验证、错误顺序和结果构造保持 |
| `native/watermark_core/src/color_management.cpp` | 两处序列化 ICC 局部量移除 const，使原 std::move 实际转移 vector；两处描述字符串在最后使用时移动。保留从调用者 ICC 字节取得独立所有权所需的复制、LCMS 校验及 RAII |
| `tests/Parergon.TemplateContractTests/ImageServiceTests.cs` | 新增 14 个用例，覆盖请求保留后的生命周期、源数据隔离、独立读取、部分/不可 seek 流、当前位置、读取错误及格式拒绝；包含自定义 CopyTo 保留目标缓冲后再次修改的隔离回归。原 10 个用例保持 |
| `tests/Parergon.TemplateContractTests/WatermarkOverrideReducerOwnershipTests.cs`（新增） | 18 个用例覆盖 item/leaf 字体、字号、颜色更新及重置，输入与独立/连续结果的深隔离，以及非法内容与重复信息栏的异常顺序 |
| `docs/refactoring-progress.md` | 记录复制消除的范围、缓冲容量取舍、规模与验证证据 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 本轮 3 个生产文件物理行数，包含空行 | 2710 | 2699 |
| ImageService / WatermarkOverrideReducer / color_management 物理行数 | 142 / 2036 / 532 | 147 / 2020 / 532 |
| 本轮 2 个测试文件物理行数，新增文件此前为 0 | 270 | 735 |
| 标准 FileStream/MemoryStream 读取末尾的整文件 ToArray 复制 | 1 | 0 |
| 四处更新中，每个已有 content/separator 的深克隆次数 | 2 | 1 |
| 上述四处更新的重复判空/克隆表达式 | 8 | 0 |
| ICC vector / 描述字符串最后交接的复制位置 | 2 / 2 | 0 / 0 |
| 累计涉及的 24 个生产文件，固定文件集合对比原始 `358906c` | 12802 | 12658 |

本轮生产净减少 11 行，测试增加 465 行；累计生产净减少 144 行。以上复杂度
指标是实际复制位置和重复分支数量，没有以行数代替收益，也没有宣称全项目
圈复杂度下降。图像路径不新增像素缓冲或像素复制，必要的跨层模块边界保持。

| 需要关注的影响 | 风险、保留设计及验证边界 |
| --- | --- |
| 图像读取：性能、内存及快照隔离，中等风险 | 私有缓冲不来自池，MemoryStream.Dispose 后内存仍由返回值持有；不会暴露输入流原始数组。初版无条件复用被新增自定义 CopyTo 用例检出隔离问题，最终使用精确类型守卫，派生/自定义流维持旧快照行为。守卫不能替换为 is 类型判断 |
| 图像读取：缓冲容量，中等风险 | FileStream 的 MemoryStream 扩容容量可能超过有效长度；返回视图只公开有效数据，但存活期间仍持有整块容量。自定义元数据后端如果保留请求，也会延长容量存活期；本轮只能确认读取阶段少一次分配/复制，不能据此宣称峰值或长期驻留内存下降 |
| 编辑候选：可变对象隔离及现有行为，中等风险 | 只复用候选内部对象，不共享调用者输入；候选在每次调用入口完整深克隆。保留所有初始克隆和校验顺序，新增测试实际修改输入及结果，检查相互不污染；未处理 ContentEnabled、DefaultSeparator 或批量构建 |
| 原生 ICC：所有权及内存安全，低风险 | 只在局部最后使用处移动 vector/string，LCMS handle 仍由原 RAII 管理；from_icc_bytes 对外部数据的拥有性复制保持。无逐像素算法、跨平台分支或公共入口改动 |

对读取阶段另做新旧程序集分进程分配观察：输入为 1,048,593 字节，预热后
每种来源各取三次样本，返回数据 SHA-256 全部一致。精确 MemoryStream 的
托管分配由 2,097,312 降至 1,048,720 字节；FileStream 由 5,112,040 降至
4,063,448 字节，均省去约 1 MiB。FileStream 返回缓冲容量从 1,048,593 变为
2,097,152 字节，明确体现上述存活容量取舍。自定义不可 seek 流保留原复制及
相同容量；反射观察多出的 32 字节来自 ReadOnlyMemory 返回值装箱，生产
强类型调用不做该装箱。这是读取阶段分配观察，不是完整导入速度、峰值内存
或驻留内存基准。

| 验证 | 结果 |
| --- | --- |
| 新增托管用例在原实现上 | 32/32 通过；自定义流隔离用例单独以保存的改前程序集确认通过 |
| ImageService 与新增候选所有权模块，最终实现 | 42/42 通过，包含全部原 ImageService 用例 |
| 最终全量中的相关托管模块子集 | 119 项：116 通过、3 失败；3 项均为原有 Typography 失败 |
| 原生相关模块 | 4/4 组通过 |
| 原生全量 CTest | 20/20 组通过 |
| 托管最终全量 | 1296 项：1245 通过、51 失败、0 跳过；与第四轮失败名称集合完全相同，新增 32 项全部通过 |
| Release 完整产品构建 | 成功；NU1900 漏洞源无法访问及本机 LIB 搜索路径警告保留，未调整依赖或构建配置 |
| Debug 模板预览等价性 | 6 张 PNG 的 SHA-256 与第五轮修改前逐张一致 |
| 差异检查 | 已暂存和未暂存差异的 git diff --check 均通过；新增所有权测试无行末空白 |

中间未加类型守卫的实现曾在新增自定义流隔离用例中失败；失败日志保留。
随后先确认原程序集通过该用例，再修正生产实现并完成以上最终回归，没有
删除测试或修改其预期以掩盖问题。

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave5-copy-baseline.trx`、`refactor-wave5-stream-alias-found.trx`、
`refactor-wave5-stream-alias-baseline.trx`、`refactor-wave5-copy-final-verified.trx`、
`refactor-wave5-final-verified.trx`、`refactor-wave5-failure-comparison-verified.json`、
`refactor-wave5-native-modules.log`、`refactor-wave5-native-final.log`、
`refactor-wave5-release-build-verified.log`、`refactor-wave5-preview-comparison-verified.json`、
`refactor-wave5-allocation-comparison-verified.json`、`refactor-wave5-source-metrics.json`、
`refactor-wave5-cumulative-metrics.json`。旧程序集和独立分配观察程序分别保存在
`build/cmake/debug-tests/refactor-wave5-baseline/`、`refactor-wave5-allocation/`。

尚未处理：完整 ImageService 流式化、元数据后端的数据保留契约、其他候选字段
的重复克隆与批量构建、原生 LCMS 映射及 storage 校验的合并、Inspector 增量
刷新。后续仍需逐项证明错误顺序、数据隔离、草稿/焦点/弹窗及输入生命周期。
原有 51 项测试失败、Avalonia 测试线程基础设施问题、Linux/macOS 验证、
sanitizer 和完整受控性能/峰值/驻留内存基准继续保留为待处理项。

## 第六轮：颜色基础工具复用与内容状态候选的重复克隆

日期：2026-10-13；基线提交 `547b59c`，开始时工作区干净。完成原生颜色工具
和托管内容状态两个独立模块。没有删除或移动文件，没有改变公共 API、C ABI、
XAML、产品资源、文件格式、跨平台分支或测试配置。

| 修改文件 | 原因、复用方案及取舍 |
| --- | --- |
| `native/watermark_core/src/color_lcms_operations.h`（新增）、`color_management.cpp`、`color_compositor.cpp` | 将两份逐字相同的 PixelFormat→LCMS 格式、rendering intent→LCMS intent 和像素存储校验合为私有 detail 工具；原调用位置、错误返回及 LCMS 处理保留。使用 inline/noexcept，未增加包装类、运行时分配或跨层接口；仅移除 compositor 已无用途的 optional include，CMake 注册不变 |
| `app/Services/WatermarkEditing/WatermarkOverrideReducer.cs` | ContentEnabled 两个既有分支复用候选的内容与分隔策略；默认分隔符恢复及差异物化的四处更新复用候选内容。移除 8 个二次克隆表达式，保留各入口完整深克隆、外部值复制、字段、条件、NoChange、验证和错误顺序 |
| `native/watermark_core/tests/color_management_tests.cpp` | 在既有目标追加 3 组公共入口回归：四种 intent 的 sRGB 转换、format→intent→profile 错误优先级、apply 的不可用/格式/尺寸/存储/自引用错误及像素不变。空或移出后的 PixelBuffer 由公共操作构造，没有伪造内部存储 |
| `native/watermark_core/tests/color_compositor_tests.cpp` | 在既有目标追加 2 组公共入口回归：四种 intent 下 composite/fill 一致性及 padding；非法 intent、空或移出后的存储必须在裁剪/透明返回前拒绝，同时保留完全裁剪时原有 ICC 处理边界 |
| `tests/Parergon.TemplateContractTests/WatermarkOverrideReducerOwnershipTests.cs` | 新增 13 项：4 项启用/恢复状态隔离、4 项顶层/组合叶分隔符物化及恢复隔离、4 项畸形内容初始克隆错误顺序、1 项非法分隔符前置拒绝。保留旧 18 项断言，样例 helper 新参数的默认值保持原数据 |
| `docs/refactoring-progress.md` | 记录本轮范围、收益、风险、规模与验证证据 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 本轮 4 个生产文件物理行数，包含空行、新文件此前为 0 | 3650 | 3602 |
| Reducer / color_management / color_compositor / 私有新头文件 | 2020 / 532 / 1098 / 0 | 2004 / 483 / 1048 / 67 |
| 本轮 3 个测试文件物理行数 | 1252 | 1724 |
| 三种原生工具各自的实现份数 | 各 2 | 各 1 |
| 本轮候选内容 / 分隔策略的二次克隆表达式 | 6 / 2 | 0 / 0 |
| 对被更新且已有内容的槽位，内容深克隆次数 | 2 | 1 |
| 累计涉及的 26 个生产文件，固定文件集合对比原始 `358906c` | 13900 | 13708 |

本轮生产净减少 48 行，测试增加 472 行；累计生产净减少 192 行。复杂度指标
使用实际实现份数和重复分支数量，没有以行数代替收益或声称全项目圈复杂度
下降。默认分隔符可能更新多个槽位，收益按实际经过的非空槽位计算。

| 优先级与影响 | 风险、保留设计及验证边界 |
| --- | --- |
| 颜色工具合并：优先处理，低风险；涉及性能及内存安全 | 三个函数体去除 inline 后与原文逐字一致；两个 cpp 除 include/using、helper 抽出及闲置 include 移除外全文一致。保留除零/乘法溢出防护顺序、LCMS flags、异常、RAII、像素循环、scratch 分配及调用策略。没有新增像素复制、缓存、全局状态或平台依赖 |
| 候选二次克隆：优先处理，中等风险；涉及可变对象隔离及现有行为 | 被复用的 existing 均来自该入口已深克隆的 candidate；默认分隔符私有 helper 也只沿 candidate.InfoBars 调用。候选返回前不对外暴露。跨调用深隔离、模板内容不变、NoChange 和错误先后均由原断言及新增回归检查 |
| 模块边界与跨层职责 | 颜色基础工具保持在原生 core 内部，候选隔离继续由 C# Reducer/Cloner 负责；Avalonia 草稿、焦点、弹窗、输入生命周期及刷新流程保留。没有合并不同入口必要的业务校验或跨平台兼容设计 |

先追加测试，再在原生产实现上确认所有权类 31/31 及两原生目标 2/2 通过，
随后实施重构。独立只读审查未发现需要修复的问题。没有调整原测试预期。
本轮未运行受控性能或内存基准，不以测试耗时变化宣称整体速度或峰值内存改善。

| 验证 | 结果 |
| --- | --- |
| 改前托管稳定全量基线 | 1296 项：1245 通过、51 失败；失败名称集合与第五轮相同 |
| 新增所有权回归在原实现上 | 31/31 通过，包含旧 18 项和新增 13 项 |
| 新增原生回归在原实现上 | 两个既有 CTest 目标 2/2 通过，覆盖新增 5 组回归函数 |
| 托管相关模块 | 所有权、内容编辑、草稿、批量选择及工具栏集成共 66/66 通过 |
| 原生相关模块 | 颜色管理、合成、图像核心和帧渲染 4/4 组通过 |
| 原生最终全量 | 首次 19/20，颜色管理组失败；未改代码或断言，其他验证完成后复跑 20/20 通过。首次具体根因待确认，日志保留 |
| 托管最终全量 | 1309 项：1258 通过、51 失败、0 跳过；失败名称集合与稳定基线完全相同，新增 13 项全部通过 |
| Release 完整产品构建 | 成功，生成并组装 6 张模板预览 |
| Debug 模板预览等价性 | 6 张 PNG 的 SHA-256 与本轮修改前逐张一致，比较使用 CMake 准备后的测试输出目录 |
| 差异检查 | git diff --check 通过；私有新头文件无行末空白 |

首次改前全量遇到既有 Avalonia 初始化线程问题，348 项失败；未改代码或测试
配置，原实现复跑恢复到 51 项稳定失败。两次日志均保留。

首次改后原生全量为 19/20，颜色管理组无错误文案、未捕获具体退出码；同一
二进制随后单独运行 20 次及诊断运行 200 次均通过，原断言和实现未调整；
原生全量复跑 20/20 通过。
源代码检查发现旧 sRGB 字节比较用例比较独立创建的完整 ICC，LCMS 会将当前
UTC 秒写入 ICC 头的 24–35 字节，因此跨秒有失败风险。但首次运行缺少退出码，
不能将该次失败归因直接认定为时间戳问题；其根因继续保留为待确认项，首次
日志及重复运行结果完整保留。没有通过调整字节预期或归一化 ICC 隐藏问题。

Release 构建的
NU1900 漏洞源无法访问及本机 LIB 搜索路径警告继续保留，未调整依赖或配置。

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave6-baseline.trx`、`refactor-wave6-baseline-repeat.trx`、
`refactor-wave6-baseline-comparison.json`、`refactor-wave6-ownership-baseline.trx`、
`refactor-wave6-native-added-baseline.log`、`refactor-wave6-native-source-equivalence.json`、
`refactor-wave6-managed-modules.trx`、`refactor-wave6-native-modules.log`、
`refactor-wave6-final.trx`、`refactor-wave6-failure-comparison.json`、
`refactor-wave6-native-final.log`、`refactor-wave6-native-final-repeat.log`、
`refactor-wave6-native-first-lasttest.log`、`refactor-wave6-color-management-exit-samples.json`、
`refactor-wave6-color-management-diagnostic-runs.json`、
`refactor-wave6-release-build.log`、`refactor-wave6-preview-comparison.json`、
`refactor-wave6-source-metrics.json`、`refactor-wave6-cumulative-metrics.json`。
原托管程序集保存在 `build/cmake/debug-tests/refactor-wave6-baseline/`。

尚未处理：批量编辑的重复构建、Legacy helper 的字段过滤及跨叶重建、完整
ImageService 流式化与元数据保留契约、Inspector 增量刷新、旧公共入口和依赖
兼容策略。Legacy 当前也由深克隆候选进入，本轮保留它的行为，不将其列为已
删除或断言它必然共享外部数据。原有 51 项失败、Avalonia 测试线程基础设施、
颜色管理首次偶发失败与 ICC 时间戳比较风险、Linux/macOS、sanitizer 及完整
性能/内存基准仍待专项处理。本轮修改未暂存、未提交，留在工作区供审查。

## 第七轮：Legacy Logo 候选隔离与内容提交重复流程

日期：2026-10-13。先按授权将第六轮 8 个文件提交为 `19e560c`
（复用颜色工具并清理内容状态重复克隆），确认工作区干净后开始本轮。
本轮只修改两个 C# 实现、两个既有测试文件及本报告；没有删除或移动文件。
公共 API、文件格式、UI、原生像素路径及跨平台分支保持。

| 修改文件 | 原因、复用方案及取舍 |
| --- | --- |
| `app/Services/WatermarkEditing/WatermarkOverrideReducer.cs` | RemoveLegacyLogoFields 唯一调用传入入口深克隆后的 candidate.InfoBars；目标 item 的内容/分隔策略、目标 bar 的默认分隔策略、重建 leaf 的内容/分隔策略共 5 处改为复用候选字段。保留初始深克隆、列表/对象重建、顺序、筛选条件、Active/AssetId 清除及 ConnectorText 的既有省略规则 |
| `app/Services/WatermarkEditing/ContentSectionEditService.cs` | ApplyContentSection 与 ResetContentSection 两份相同的最终 Build→Committed→checked revision→catch 流程共用私有 CommitCandidate。NoChange 提前返回位置、每步验证、最终构建次数、defaultsOverride 传递及异常过滤保留；没有增加包装类或中间数据结构 |
| `tests/Parergon.TemplateContractTests/WatermarkOverrideReducerOwnershipTests.cs` | 新增 11 项 Legacy 公共入口回归：独立/连续调用的完整图隔离、共享输入在候选内拆分、过滤及顺序、畸形 item/leaf 初始克隆异常、NoChange/重复 Logo 的前置检查，以及 null leaf 的既有异常行为。旧测试及预期保持 |
| `tests/Parergon.TemplateContractTests/ContentEditingTests.cs` | 新增应用/重置 × 有/无变化的 4 项修订号溢出回归：long.MaxValue 时变化返回原 ValidationFailed，候选、有效模板及 revision 均不发布；无变化仍返回 NoChange，输入保留 |
| `docs/refactoring-progress.md` | 记录本轮范围、规模、风险及验证证据 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 本轮 2 个生产文件物理行数，包含空行 | 2716 | 2705 |
| Reducer / ContentSectionEditService 物理行数 | 2004 / 712 | 1994 / 711 |
| 本轮 2 个测试文件物理行数 | 1561 | 1839 |
| Legacy helper 的二次内容 / 分隔策略克隆表达式 | 2 / 3 | 0 / 0 |
| 最终构建、修订号增加及失败转换流程实现份数 | 2 | 1 |
| 每次有变化的应用或重置的最终 Build 次数 | 1 | 1 |
| 累计涉及的 26 个生产文件，固定文件集合对比原始 `358906c` | 13900 | 13697 |

本轮生产净减少 11 行，测试增加 278 行；累计生产净减少 203 行。共享提交
方法本身增加签名和调用位置，主要收益是统一维护一次原子提交行为；不以净
行数作为唯一目标。Legacy 内容的二次遍历/分配按经过的非空目标及叶节点
减少，必要的初始深隔离和兼容转换仍保留。

| 优先级与影响 | 风险及保留设计 |
| --- | --- |
| Legacy 二次克隆：优先处理，中等风险；涉及内存隔离、历史字段转换和现有行为 | 初始 Cloner 为每条记录分别克隆内容/分隔策略，即使输入故意共享对象，候选内部及跨调用也保持独立。只替换 5 个赋值，其他生产代码逐字符核对一致；有保留字段的目标仍重建，legacy-only 目标及空 bar 仍按原规则移除 |
| 共享最终提交：优先处理，低风险；涉及验证、异常顺序及 UI 草稿原子性 | 将 helper 展开到两个调用处后，整个文件与原版本逐字符一致（统一换行）；Build 仍先于 checked revision，异常仍在同一过滤范围转换，NoChange 不进入 helper。没有跳过构建、缓存验证或改变输入/结果边界 |
| 性能、内存安全和跨平台边界 | 本轮没有像素缓冲或图像复制变化；只减少已拥有候选中的冗余复制，没有共享调用者的可变内容。新增私有调用会改变异常调用栈，不改变错误结果或顺序；没有修改原生或平台专用代码 |

新增测试先在保存的原实现上通过：所有权类 42 项及新增溢出 4 项，共 46/46。
保存程序集与当时测试输出中的 app 程序集 SHA-256 相同。随后才修改生产实现。
独立只读复核和自动文本展开检查均通过，没有修改旧测试预期。

| 验证 | 结果 |
| --- | --- |
| 内容提交相关模块 | 内容编辑、草稿、批量选择及工具栏集成 39/39 通过 |
| Legacy 及编辑流水线模块 | 所有权与 WatermarkPropertyEditPipelineTests 共 74/74 通过，包含原有 4 项 Legacy 迁移用例 |
| 托管最终全量 | 1324 项：1273 通过、51 失败、0 跳过；失败名称集合与第六轮完全相同，新增 15 项全部通过 |
| Release 完整产品构建 | 成功，生成并组装 6 张预览；既有 NU1900 和本机 LIB 搜索路径警告保留 |
| Debug 预览等价性 | CMake 准备的测试输出目录中，6 张 PNG 的 SHA-256 与改前逐张一致 |
| 原生测试 | 本轮未修改原生实现/测试，沿用第六轮全量复跑 20/20 记录；没有用该旧记录声称本轮重跑 |
| 差异检查 | git diff --check 通过；没有暂存本轮内容 |

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave7-content-baseline.trx`、`refactor-wave7-added-baseline.trx`、
`refactor-wave7-content-modules.trx`、`refactor-wave7-legacy-modules.trx`、
`refactor-wave7-source-equivalence.json`、`refactor-wave7-final.trx`、
`refactor-wave7-failure-comparison.json`、
`refactor-wave7-release-build.log`、`refactor-wave7-preview-comparison.json`、
`refactor-wave7-source-metrics.json`、`refactor-wave7-cumulative-metrics.json`。
原托管程序集保存在 `build/cmake/debug-tests/refactor-wave7-baseline/`；完整改前
失败集合使用第六轮 `refactor-wave6-final.trx`（1309 项、1258 通过、51 失败）。

尚未处理：批量编辑的重复构建、完整 ImageService 流式化及元数据保留契约、
Inspector 增量刷新、旧公共入口与依赖兼容策略。Legacy 字段过滤规则继续保留，
本轮没有用取消对象重建或保留历史被省略字段改变其语义。原有 51 项失败、
Avalonia 测试线程基础设施、第六轮颜色管理首次失败及 ICC 时间戳比较风险、
Linux/macOS、sanitizer 和完整性能/内存基准仍待专项处理。本轮修改未暂存、
未提交，留在工作区供审查。

## 第八轮：原生像素样本工具与 PNG 舍入规则复用

日期：2026-10-13。先将第七轮 5 个文件提交为 `0aa619a`
（清理 Legacy 候选复制并合并内容提交流程），确认工作区干净后开始本轮。
本轮仅修改原生内部实现、一个既有测试文件及本报告；没有删除或移动文件，
没有修改 C#、Avalonia、公共 API、C ABI、产品资源、文件格式或平台分支。

| 修改文件 | 原因、复用方案及取舍 |
| --- | --- |
| `native/watermark_core/src/pixel_sample_operations.h`（新增） | 在 core::detail 私有边界承接已有 read_channel、write_channel、load_u16、reduce_to_u8 四个 inline 工具，函数体直接从原预览工具复制；仅依赖 PixelBuffer 和标准库，不引入 renderer 或 LCMS 依赖、包装类或全局状态 |
| `native/watermark_core/src/preview_image_operations.h` | 移出四份定义，以 using 保留原 renderer::detail 私有名字及全部调用点；颜色档案复制、方向处理、BGRA 打包及 alpha 预乘仍在原边界 |
| `native/watermark_core/src/info_bar_logo_renderer.cpp` | 两份同义 read/write 工具复用 core 私有实现；原偏移表达式与共享函数的 bytes_per_channel 局部量等价，格式查询次数、row(y) 调用、所有缩放/采样/缓存流程保持 |
| `native/watermark_core/src/png_encoder.cpp` | 移除重复 load_u16；非抖动分支复用相同的整数舍入公式。Bayer 矩阵、抖动分支、量化顺序、ICC、prepared 输出及编码校验保持 |
| `native/watermark_core/tests/preview_image_operations_tests.cpp` | 在既有目标追加 2 组回归：已知 16 位常量在奇地址读取且原字节不变；四种格式及默认空缓冲区的越界行 read/write 抛原 out_of_range，有效数据及 padding 不变。旧断言与退出码保持，没有构造非法 x/channel 引发未定义行为 |
| `docs/refactoring-progress.md` | 记录选择范围、验证、规模及风险，也记录本轮未实施的编辑服务合并建议 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 本轮 4 个生产文件物理行数，包含空行、新文件此前为 0 | 1993 | 1976 |
| 预览工具 / Logo renderer / PNG encoder / 新私有头文件 | 217 / 1355 / 421 / 0 | 175 / 1323 / 419 / 59 |
| 涉及测试文件物理行数 | 378 | 450 |
| read_channel / write_channel / load_u16 的源实现份数 | 各 2 | 各 1 |
| 无抖动 16→8 位整数舍入公式的源实现份数 | 2 | 1 |
| 像素访问新增分配 / 像素副本 | 0 / 0 | 0 / 0 |
| 累计涉及的 29 个生产文件，固定文件集合对比原始 `358906c` | 15676 | 15456 |

本轮生产净减少 17 行，测试增加 72 行；累计生产净减少 220 行。实现份数
描述源代码维护点，不用于宣称编译器内联后的二进制规模变化或整体速度提升。

| 优先级与影响 | 风险、保留设计及证据 |
| --- | --- |
| 样本访问复用：优先处理，中等风险；涉及内存安全、像素结果和性能 | 16 位仍用 memcpy 支持未对齐宿主字节序访问；8 位写入仍保留低字节截断。共享函数与原预览全文一致；Logo 的临时变量展开后与原偏移表达式一致，其他代码全文一致。没有增加边界检查、格式查询、虚调用、行缓存或像素复制 |
| PNG 舍入复用：优先处理，中等风险；涉及输出像素、编码行为及性能 | 仅替换 !dither 分支中相同的 (uint32(sample)+128)/257 表达式；原循环、Bayer 矩阵、抖动控制流及分配全部保持。原有全部 65536 个样本的独立数学参考及 PNG prepared/roundtrip 测试继续验证 |
| 模块边界和跨平台 | core 未依赖 renderer 的预览头；共享头只在 src 内部，不变更公共导出。EXIF 明确字节序读取、auto foreground 的归一化访问、compositor 的 span+offset 工具和背景预计算格式路径保持各自职责 |

新增两组回归先在原实现上通过；五个相关原生组的改前基线也全部通过。
随后实施生产修改，独立只读审查及自动文本核对均通过。PNG 将共享表达式
展开回原式后，其余文件逐字符一致；旧测试预期未改。算法与操作次数保持，
编译器内联及代码布局可能随私有函数位置变化；本轮未执行受控吞吐量、峰值
内存或 sanitizer 基准，不以构建/测试耗时变化作性能结论。

| 验证 | 结果 |
| --- | --- |
| 改前相关原生基线 | preview frame、thumbnail、像素工具、PNG、Logo 共 5/5 组通过 |
| 新增边界回归在原实现上 | 既有像素工具组 1/1 通过，包含新增 2 组函数回归 |
| 改后相关原生模块 | 同一 5/5 组通过；四格式、奇数 padding、alpha、16 位量化及 PNG/Logo 路径保留 |
| 原生最终全量 | 20/20 组通过，包含新增两组边界回归的既有目标 |
| 托管最终全量 | 1324 项：1273 通过、51 失败、0 跳过；失败名称集合与第七轮完全相同。本轮没有新增托管测试 |
| Release 完整产品构建 | 成功，生成并组装 6 张模板预览；既有 NU1900 和本机 LIB 搜索路径警告保留 |
| Debug 模板预览等价性 | CMake 准备的测试输出目录中，6 张 PNG 的 SHA-256 与改前逐张一致 |
| 差异检查 | git diff --check 通过；新增私有头文件及本轮修改未暂存 |

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave8-native-baseline.log`、`refactor-wave8-added-baseline.log`、
`refactor-wave8-source-equivalence.json`、`refactor-wave8-native-modules.log`、
`refactor-wave8-native-final.log`、`refactor-wave8-final.trx`、
`refactor-wave8-failure-comparison.json`、
`refactor-wave8-release-build.log`、`refactor-wave8-preview-comparison.json`、
`refactor-wave8-source-metrics.json`、`refactor-wave8-cumulative-metrics.json`。
原托管程序集保存在 `build/cmake/debug-tests/refactor-wave8-baseline/`；完整改前
托管失败基线使用第七轮 `refactor-wave7-final.trx`（1324 项、1273 通过、51 失败）。

本轮另审查了编辑服务：ApplyBatch 已逐项复用 Apply，每步验证及 Build 表达
当前原子性和错误先后契约；不同结果类型的最终提交工厂及五行异常谓词没有
足够收益来引入委托、泛型或服务耦合，保留现有边界。Reset 的预克隆和完整
清理清单也继续保留。后续批量优化需先补重复目标、溢出及早期失败的完整
行为基线，不能直接跳过中间构建。

尚未处理：完整 ImageService 流式化及元数据保留契约、Inspector 增量刷新、
旧公共入口与依赖兼容策略。原有 51 项失败、Avalonia 测试线程基础设施、
第六轮颜色管理首次失败及 ICC 时间戳比较风险、Linux/macOS、sanitizer 和
完整性能/内存基准仍待专项处理。本轮修改未暂存、未提交，留在工作区供审查。

## 第九轮：元数据快照、编辑器状态与 ICC 包装精简

日期：2026-10-13。先将第八轮 6 个文件提交为 `51d7e86`
（复用原生像素样本与 PNG 舍入工具），确认工作区干净后开始本轮。
本轮修改 9 个生产文件、4 个既有测试文件及本报告；没有删除或移动文件，
没有新增依赖或功能，没有修改公共 API、C ABI、文件格式或平台分支。

| 修改文件 | 原因、复用方案及取舍 |
| --- | --- |
| `app/Services/Images/ExifToolMetadataMapper.cs` | 两个入口各物化一次 tag 数组，再进入私有 MapCore，JSON 入口免除第二份快照。普通文本和 raw 文本共用有明确转换选项的扫描，不增加委托或索引；来源优先级、重复键、空白、日期、ISO、数值解析及路径校验规则保持 |
| `app/ViewModels/ContentSectionEditorViewModel.cs` | EnumerateTargets 直接返回既有 WatermarkCapabilityTarget，移除单字段 ContentTargetDefinition 和未调用的本类 FindInfoBarOverride。NoChange/Committed 共用状态清理；ClearAll/Reset 复用已有 DisposeTokensOnly。必要的默认内容深克隆、枚举顺序、选择状态和公开 Dispose 的不同清理顺序保留 |
| `app/ViewModels/PercentagePropertyEditorViewModel.cs` | 移除只在提交时重新赋值再读取的 pending 字段，使用 currentPercent 局部量。Value 的即时转换/显示、计时器操作、Configure 取消旧提交，以及先更新 committed 再提交的重入和异常去重行为保持 |
| `native/watermark_core/src/png_encoder.cpp` | 移除私有 copy_color_profile，量化输出通过既有按值 DecodedImage 构造复制 color_profile()；编码、抖动及像素规则保持 |
| `native/watermark_core/src/info_bar_logo_renderer.cpp` | 移除相同私有 ICC 包装；三处缩放、合成及裁剪输出直接使用已有构造器所有权边界 |
| `native/watermark_core/src/raster_frame_renderer.cpp` | 移除相同私有 ICC 包装；三处背景/画布/JPEG 准备输出仍各执行一次必要的 ICC 深复制，像素循环及异常捕获保持 |
| `native/watermark_core/src/preview_image_operations.h` | 移除第四份 ICC 包装及无用 optional include；方向变换输出使用构造器复制，普通方向仍整体移动原图并保留 stride、ICC 地址及原元数据 |
| `native/watermark_core/src/preview_frame_api.cpp` | 缩放输出直接传入 color_profile()，移除无用 using；代理尺寸、格式及采样保持 |
| `native/watermark_core/src/thumbnail_api.cpp` | 缩略图输出同样使用既有构造器，移除无用 using；平台和像素路径保持 |
| `tests/Parergon.TemplateContractTests/ExifToolMetadataMapperTests.cs` | 新增 19 项回归，覆盖来源/重复键优先序、原始值类型、有效空白、单次枚举和独立 warning 快照、Unicode 路径及异常顺序；原 5 项及预期保持 |
| `tests/Parergon.TemplateContractTests/SpacingEditorViewModelTests.cs` | 新增 3 项滑块提交回归：同步重入、提交抛异常后的同值去重、Value 即时溢出和显示时点；原断言保持 |
| `tests/Parergon.TemplateContractTests/ContentDraftSessionTests.cs` | 新增 5 项回归：普通文本/组合叶目标与 draft 顺序、两种成功状态保留编辑器/选择并同序清状态、ClearAll/Reset 取消待处理字体提示先于集合清空；使用请求启动信号验证生命周期，原断言保持 |
| `native/watermark_core/tests/preview_image_operations_tests.cpp` | 新增 2 组真实构造边界检查：缺失/存在但为空的 ICC 状态，以及两个输出独立拥有字节、源销毁后仍有效。原 helper 调用适配为 optional 按值复制；值相等、不同地址、修改副本不改变源等原断言及数值预期完整保留 |
| `docs/refactoring-progress.md` | 记录本轮范围、取舍、规模和验证证据 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 本轮 9 个生产文件物理行数，包含空行 | 8435 | 8363 |
| EXIF mapper / Content VM / Percentage VM 物理行数 | 325 / 2176 / 225 | 321 / 2156 / 221 |
| 本轮 6 个原生生产文件物理行数 | 5709 | 5665 |
| 本轮 4 个测试文件物理行数 | 1085 | 1580 |
| JSON 入口 tag 数组快照数 | 2 | 1 |
| 普通文本/raw 文本的扫描实现份数 | 2 | 1 |
| 单字段 ContentTargetDefinition / 未用 FindInfoBarOverride | 1 / 1 | 0 / 0 |
| Percentage 编辑器的持久百分比字段数 | 2 | 1 |
| 相邻 token Dispose→Clear 块的实现份数，包含既有 helper | 3 | 1 |
| 原生私有 ICC 复制包装 / 生产包装调用点 | 4 / 10 | 0 / 0 |
| 相关转换输出的必要 ICC 深复制次数 | 每输出 1 次 | 每输出 1 次 |
| 累计涉及的 33 个生产文件，固定文件集合对比原始 `358906c` | 20400 | 20108 |

本轮生产净减少 72 行，测试增加 495 行；累计生产净减少 292 行。
收益还包括 JSON 入口少一次 tag 遍历/数组分配、每个内容目标少分配一个包装
对象、重复实现的维护点减少。物理行数包含空行，不能代替运行复杂度、二进制
规模或吞吐量测量。ICC 复制改动没有消除必要的字节复制，也没有增加像素副本。

| 优先级与影响 | 风险、必要边界及证据 |
| --- | --- |
| 元数据重复快照/扫描：优先处理，中等行为风险 | JSON 提前过滤的空名称不可能匹配任何路径或字段来源；路径校验仍先于 raw 值映射和 warnings 枚举。字段仍取最高优先来源的首个有效值，RawTags 仍保留最后可转换值；日期/数值/后端差异未合并。JsonDocument 生存期覆盖完整映射，输出只保存字符串及值 |
| 编辑器包装/状态：优先处理，低至中等 UI 和生命周期风险 | 默认内容隔离、目标顺序、计时器、成功后的焦点/编辑器保留契约保持。IsDirty→Error、token Dispose→Clear 及公开 Dispose 的 picker 顺序逐项核对；局部状态替换仍在 _submit 前更新 committed。新增测试验证通知、重入、错误和异步取消时点 |
| ICC 私有包装：优先处理，中等内存安全/性能风险 | ColorProfile 当前只拥有 icc_data vector，既有构造按值接收 optional 再移动到成员；传入 const accessor 会深复制一次，缺失/存在空状态均保持。四份 helper、十处调用之外的原生文本全部一致；普通方向整体移动、像素算法、格式、元数据省略规则及异常捕获均未动 |
| 性能与跨平台 | 没有增加图像遍历、像素分配/复制、虚调用或平台依赖。算法操作次数及所有权边界保持；私有调用/代码布局可能变化，未运行受控吞吐量、峰值内存、OOM 注入或 sanitizer，不能用测试耗时推断性能变化。本机验证为 Windows，Linux/macOS 和真实窗口焦点/计时器验证仍需对应环境 |

先保存旧应用程序集和预览校验值；保存程序集与旧测试输出中的 app DLL
SHA-256 相同。新增 27 项托管回归及 2 组原生构造回归先在旧实现上通过，
随后才实施对应模块生产修改。独立交叉只读复核通过；自动机械检查对 9 个
生产文件逐一确认：除了列明的替换，其余文本与改前一致（统一换行）。
三份 C# 测试只有追加；原生测试仅适配已删除的私有调用并追加检查，没有修改
旧断言或通过调整预期掩盖问题。

| 验证 | 结果 |
| --- | --- |
| 改前相关原生模块 | image core、PNG、Logo、frame、preview frame、thumbnail、像素工具共 7/7 组通过 |
| 新增原生回归在旧实现上 | 既有像素工具目标 1/1 通过，包含新增 2 组构造检查 |
| 改前托管筛选 | 47 项：45 通过、2 失败；新增 27 项全部通过，两项原有 spacing/preset 失败已核对在第八轮失败集合中 |
| 改后 EXIF 相关模块 | 55/55 通过 |
| 改后内容/Spacing/Reset/defaults 模块 | 80 项：78 通过、2 原有失败；新增 8 项编辑器回归全部通过 |
| 改后相关原生模块 | 7/7 组通过 |
| 原生最终全量 | 20/20 组通过 |
| 托管最终全量 | 1351 项：1300 通过、51 失败、0 跳过；失败名称集合与第八轮完全相同，新增 27 项全部通过 |
| Release 完整产品构建 | 成功，生成并组装 6 张模板预览；既有 NU1900 和本机 LIB 搜索路径警告保留 |
| Debug 模板预览等价性 | 测试输出目录的 6 张 PNG SHA-256 与改前逐张相同 |
| 差异检查 | git diff --check 通过；本轮修改未暂存、未提交 |

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave9-native-baseline.log`、`refactor-wave9-native-added-baseline.log`、
`refactor-wave9-baseline-assembly.json`、`refactor-wave9-managed-added-baseline.trx`、
`refactor-wave9-added-baseline-summary.json`、`refactor-wave9-baseline-failures.json`、
`refactor-wave9-source-equivalence.json`、`refactor-wave9-source-metrics.json`、
`refactor-wave9-cumulative-metrics.json`、`refactor-wave9-metadata-modules.trx`、
`refactor-wave9-vm-modules.trx`、`refactor-wave9-native-modules.log`、
`refactor-wave9-native-final.log`、`refactor-wave9-final.trx`、
`refactor-wave9-failure-comparison.json`、`refactor-wave9-added-final-summary.json`、
`refactor-wave9-release-build.log`、`refactor-wave9-preview-comparison.json`。
旧托管程序集位于 `build/cmake/debug-tests/refactor-wave9-baseline/`；完整托管
失败基线为第八轮 `refactor-wave8-final.trx`（1324 项、1273 通过、51 失败）。

尚未处理：完整 ImageService 流式化及元数据保留契约、Inspector 增量刷新、
批量编辑的逐项验证/构建优化、旧公共入口与依赖兼容策略。下一轮可先评估
InfoBar 默认分隔选项的三处重复构造和两个 UI 数值解析器的临时字符串；必须
保留选项赋值/本地化/通知先后、不同选择规则、解析短路与错误行为，尚未实施。
原有 51 项失败、Avalonia 测试线程基础设施、第六轮颜色管理首次失败及 ICC
时间戳比较风险、Linux/macOS、sanitizer 和完整性能/内存基准继续作为独立
待办。本轮不修改相关配置、预期或测试线程设置来隐藏这些问题。

## 第十轮：默认分隔选项复用与 UI 输入临时分配精简

日期：2026-10-13。先将第九轮 14 个文件提交为 `e94de82`
（精简元数据快照、编辑器状态与 ICC 包装），确认工作区干净后开始本轮。
本轮只修改 3 个 C# 编辑器实现、3 个既有测试文件及本报告；没有删除、移动
或新建产品文件，没有修改公共 API、UI 格式/选择规则、文件格式、原生图像
算法、平台分支或依赖，没有增加功能。

| 修改文件 | 原因、复用方案及取舍 |
| --- | --- |
| `app/ViewModels/ContentSectionEditorViewModel.cs` | ContentInfoBarEditorViewModel 的构造、RefreshLocalization、RestoreSessionState 三份“创建默认分隔选项→格式化模板标签”复用既有私有边界 RebuildDefaultSeparatorOptions。先赋值列表，再格式化标签；选择、通知、Slot 更新留在原位置。MemberNotNull 描述正常返回后的非 null 保证，不用额外空列表或 null! 初始化 |
| `app/ViewModels/TextColorEditorViewModel.cs` | TryParseRgb 三处两字符字符串切片改为等长 AsSpan，保持 byte.TryParse、HexNumber、InvariantCulture、null/长度/#/RGB 的短路顺序；不复用格式和空白规则不同的公共 ArgbColor.Parse |
| `app/ViewModels/ImageDataEditDraftViewModel.cs` | 只将 TryShutter 的 Trim/Split/片段 Trim 改为 Span.Trim、IndexOf 和切片，拒绝第二个 slash 仍先于数值解析。Float、InvariantCulture、正值、除法溢出/下溢检查，以及 HasShutter 原始文本比较保持；其他解析器不动 |
| `tests/Parergon.TemplateContractTests/ContentDraftSessionTests.cs` | 新增 8 项同步回归：5 种策略的中英标签/选择/draft，Session 强制 custom 及通知顺序，Refresh/Restore 标签格式化抛错时新列表已发布而旧选择保留。原断言保持，没有修改测试初始化或配置 |
| `tests/Parergon.TemplateContractTests/ColorTests.cs` | 新增 12 项公共命令回归：大小写/数值边界、原 HexNumber 空白规则、非法各通道/长度/前缀/null/ARGB、错误恢复、alpha=255、目标、弹窗和当前颜色状态。原断言保持 |
| `tests/Parergon.TemplateContractTests/ImageDataEditorTests.cs` | 新增 22 项公共入口回归：Unicode 空白、Float 正号/指数、decimal 极值/溢出/下溢、空片段/多 slash/千位分隔、清空原值，以及同值不同原文仍标记修改。原断言保持 |
| `docs/refactoring-progress.md` | 记录范围、规模、风险、正常验证及基线停滞证据 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 本轮 3 个生产文件物理行数，包含空行 | 2675 | 2667 |
| Content VM / TextColor VM / ImageData draft 物理行数 | 2156 / 304 / 215 | 2146 / 304 / 217 |
| 本轮 3 个测试文件物理行数 | 838 | 1135 |
| 默认分隔选项创建及模板标签逻辑的源实现份数 | 3 | 1 |
| 每次构造/刷新/恢复的选项列表创建次数 | 1 | 1 |
| 成功 RGB 解析的两字符临时字符串数 | 3 | 0 |
| 非空快门校验的 Split 数组数 | 1 | 0 |
| TryShutter 源码 if 语句数 | 5 | 6 |
| 累计涉及的 35 个生产文件，固定文件集合对比原始 `358906c` | 20919 | 20619 |

本轮生产净减少 8 行，测试增加 297 行；累计生产净减少 300 行。
快门方法由 19 行增加到 21 行，增加显式重复 slash 检查和切片选择表达式，
收益是移除拆分数组、分式子字符串及需要裁剪时的 Trim 拷贝；不以减少行数
或源码分支作为该项目标。解析仍为 O(n)，不宣称总执行分支或整体图像处理
速度下降/提升；这三个文件属于 UI 编辑状态和输入路径。

| 优先级与影响 | 风险、保留边界及证据 |
| --- | --- |
| 默认选项构造复用：优先处理，低至中等 UI/异常顺序风险 | helper 正常返回时列表非 null；列表创建次数、顺序及调用时点不变。Format 失败时新列表已发布、旧选择仍在，后续通知未发送。构造参数与已赋值 readonly 字段是同一字符串；不使用改变发布顺序的返回列表工厂。InfoBar/Slot 的不同 fallback 和 Session 强制 custom 规则保持 |
| RGB 切片：优先处理，低行为风险 | 保留现有通道内前后 ASCII 空白，例如 # F0 00 仍为 RGB(15,0,0)。成功仍先关闭 popup 再提交，CurrentColor 不提前回写；非法输入仍显示原错误且不提交。没有收紧格式、使用 ARGB 解析器或改变默认色状态 |
| 快门 Span：局部分配优化，低至中等输入行为风险 | 首次/剩余 IndexOf 对应原 Split 的 1/2/>2 段；原 parts.Length<1 不可达。切片范围来自同一 span 中的 slash 位置，空片段安全拒绝。空白成功 null、正数、指数、范围、溢出捕获及舍入为零失败规则保持；不规范化 ShutterText，不改变原文决定的 HasShutter |
| 性能、内存安全及跨平台 | 没有 unsafe、指针、持久 span 或新增依赖，span 只在同步局部使用。没有修改像素缓冲、图像复制、native 所有权或图像处理循环。保留现有模块边界；本机为 Windows，Linux/macOS、受控吞吐量/峰值内存及 sanitizer 未执行，不能从测试耗时推断性能结论 |

旧应用程序集保存后，其 SHA-256 与旧测试输出中的 app DLL 相同。生产修改
之前，解析器两个测试类 62/62 通过，新增分隔选项筛选 8/8 通过；其中新增
42 项全部通过。独立交叉只读复核通过，三个生产文件的机械替换核对通过，
三个测试文件的原有行按原顺序完整保留，没有修改任何旧预期。

改前还出现两次停滞：首次三个类组合筛选约 4 分 49 秒未结束，单独完整
ContentDraftSessionTests 约 3 分 59 秒未结束。检查并确认本任务的测试进程
后将其停止，退出码为 1，记录分别只有 64 项和 2 项已完成的通过结果；两次
运行均为不完整/中止，不能视为通过基线。第二次 host 诊断明确记录 active
test 为既有 Clearing_or_resetting_tokens_cancels_pending_hints_before_collection_clear
(resetToDefault: True)，新增同步 Session 测试和既有 Text_style 测试已完成。
停滞发生时使用的仍是旧 app DLL；新增分隔测试没有 Dispatcher、异步等待或
全局 culture 变更。既有类部分测试先构造 DispatcherTimer，随后才首次
EnsureInitialized/SetupWithoutStarting，与已有初始化顺序风险一致；没有线程
栈，根因仍未确认，没有改初始化、测试配置或预期来掩盖问题。

| 验证 | 结果 |
| --- | --- |
| 旧实现解析器基线 | ColorTests、ImageDataEditorTests 共 62/62，通过全部新增 34 项解析回归 |
| 旧实现分隔选项基线 | 新增 8/8；以上共覆盖新增 42 项 |
| 旧实现两次完整/组合草稿筛选 | 停滞后中止，非通过结果；诊断和部分 TRX 保留 |
| 改后颜色模块 | 15/15 通过 |
| 改后图像数据编辑/展示/覆盖模块 | 72/72 通过 |
| 改后分隔选项筛选 | 8/8 通过 |
| 托管最终全量 | 1393 项：1342 通过、51 失败、0 跳过；失败名称集合与第九轮完全相同，新增 42 项全部通过 |
| 全量中的内容相关结果 | 83/83 通过，包含 ContentDraftSessionTests 的 20/20 及此前 active 的两种 token 清理用例；这是全量结果的子集，不另称单独筛选通过 |
| Release 完整产品构建 | 成功，生成并组装 6 张模板预览；既有 NU1900 和本机 LIB 搜索路径警告保留 |
| Debug 模板预览等价性 | 测试输出目录的 6 张 PNG SHA-256 与改前逐张相同 |
| 原生测试 | 本轮未改原生实现/测试，沿用第九轮全量 20/20 记录；未将该旧记录称为本轮重跑 |
| 差异检查 | git diff --check 通过；本轮修改未暂存、未提交 |

最终全量启用了本地 VSTest 挂起诊断（每用例 90 秒、dump type none），用于
记录并中止停滞，不跳过用例或修改预期；本次运行正常完成全部 1393 项，
Blame 明确报告所有测试已完成且无需序列文件，超时未触发。

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave10-baseline-assembly.json`、`refactor-wave10-added-baseline.trx`、
`refactor-wave10-initial-baseline-hang.json`、`refactor-wave10-content-baseline.trx`、
`refactor-wave10-content-baseline-hang.json`、
`refactor-wave10-content-baseline-diagnostic.host.*.log`、
`refactor-wave10-parsers-baseline.trx`、`refactor-wave10-separators-baseline.trx`、
`refactor-wave10-added-baseline-summary.json`、`refactor-wave10-source-equivalence.json`、
`refactor-wave10-test-preservation.json`、`refactor-wave10-source-metrics.json`、
`refactor-wave10-cumulative-metrics.json`、`refactor-wave10-color-modules.trx`、
`refactor-wave10-image-data-modules.trx`、`refactor-wave10-separators-modules.trx`、
`refactor-wave10-final.trx`、`refactor-wave10-failure-comparison.json`、
`refactor-wave10-added-final-summary.json`、`refactor-wave10-content-final-summary.json`、
`refactor-wave10-final-diagnostic.log`、`refactor-wave10-release-build.log`、
`refactor-wave10-preview-comparison.json`。
旧 app DLL 位于 `build/cmake/debug-tests/refactor-wave10-baseline/`；完整失败
基线使用第九轮 `refactor-wave9-final.trx`（1351 项、1300 通过、51 失败）。

尚未处理：完整 ImageService 流式化及元数据保留契约、Inspector 增量刷新、
批量编辑的中间验证/构建优化、旧公共入口与依赖兼容策略。低频 UI 解析优化
收益有限，后续应重新评估收益后选范围，不继续扩大为通用解析服务或整套
编辑器重写。原有 51 项失败、Avalonia 初始化/线程及本轮旧代码停滞根因、
第六轮颜色管理首次失败和 ICC 时间戳风险、Linux/macOS、sanitizer、完整
性能/内存基准仍待专项处理。本轮修改留在工作区供审查，未暂存、未提交。

## 第十一轮：Frame 候选复用与原生无入口实现清理

日期：2026-10-14（跨日延续）。先将第十轮 7 个文件提交为 `6f510ba`
（复用默认分隔选项并减少 UI 解析临时分配），确认工作区干净后开始本轮。
本轮修改 4 个生产文件、1 个既有测试文件及本报告；没有删除或移动文件，
没有新增功能、依赖或公共 API 变化。文件格式、UI 配置与选择行为、C ABI、
平台分支及必要的输入/候选隔离保持。

| 修改文件 | 原因、复用方案及取舍 |
| --- | --- |
| `app/Services/WatermarkEditing/WatermarkOverrideReducer.cs` | 两条 Frame color/percent 路径复用一次完整深克隆得到的 candidate.Frame；CreateCandidate 仅消费已隔离的 candidate，移除仅在这两条路径使用的 CloneFrame 私有包装。先读取/校验 side，NoChange 仍提前返回；SetSide、所有其他 reducer、完整 Cloner 及结果根字段保持 |
| `native/watermark_core/src/info_bar_text_renderer.cpp` | 移除全仓只有定义、没有调用或公共声明的 is_finite_nonnegative；现行字体、几何、数值守卫及渲染逻辑原文保持 |
| `native/watermark_core/src/native_render_request.cpp` | 移除全仓只有定义的 parse_optional_number_member；现有字段解析、数值要求、错误路径及 JSON 契约保持 |
| `native/watermark_core/src/info_bar_logo_renderer.cpp` | 移除未调用 resize_area_average 包装、只能从该包装传入的私有 AreaAverage 枚举值和分支，修正三处历史注释。现行 resize_logo 两轴只选择 Bilinear/Lanczos3，Lanczos3 显式保持数值 2；保留活跃算法、16 位预乘中间缓冲、缓存、校验和 ICC 深复制 |
| `tests/Parergon.TemplateContractTests/WatermarkOverrideReducerOwnershipTests.cs` | 新增 34 项公共 Reduce 回归：color/percent×四边完整图隔离、独立/连续输出、输入共享 side 拆分、null Frame、NoChange 与畸形 item/leaf 内容、合法 side 原克隆异常、非法 side 的异常先后和参数；全部原断言保留 |
| `docs/refactoring-progress.md` | 记录本轮范围、收益、规模、行为风险、正常结果及首次全量波动证据 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 本轮 4 个生产文件物理行数，包含空行 | 6531 | 6464 |
| Reducer / Logo / Text renderer / Native request 物理行数 | 1994 / 1313 / 1137 / 2087 | 1988 / 1277 / 1133 / 2066 |
| 涉及测试文件物理行数 | 703 | 955 |
| 每次 Changed Frame 编辑的 OverridesCloner 调用次数，其中旧第一次仅包裹 Frame | 2 | 1 |
| 输入 Frame 非 null 时每次 Changed 的 Frame/side 深克隆轮数 | 2 | 1 |
| NoChange 路径的完整克隆次数 | 0 | 0 |
| Reducer 的私有 CloneFrame 包装 | 1 | 0 |
| 原生零调用函数（两个守卫/解析工具及 Area 包装） | 3 | 0 |
| 私有缩放枚举值 / 实际使用的缩放算法数 | 3 / 2 | 2 / 2 |
| 原生像素副本新增数 | 0 | 0 |
| 累计涉及的 36 个生产文件，固定文件集合对比原始 `358906c` | 22056 | 21689 |

本轮生产净减少 67 行，测试增加 252 行；累计生产净减少 367 行。
Frame 减少一次额外 Frame/side 克隆及其临时根包装，不以取消完整输入隔离
取得收益。原生清理减少源码维护点及无入口分支，不宣称此前未调用函数一定
占有产品二进制空间，也不以本轮构建/测试耗时推断性能变化。

| 优先级与影响 | 风险、必要边界及证据 |
| --- | --- |
| Frame 候选复用：优先处理，中等内存隔离/行为风险 | currentFrame 只用于读取及前置 side 校验；SetSide 使用完整克隆的 candidate.Frame。回退仅在输入 Frame 原本 null 时发生，此时 currentFrame 是新建空对象，不能共享调用者的 side。完整 Cloner 仍逐个克隆四边并拆分共享输入，其他根字段及可变 InfoBar/文本/Logo 图仍隔离 |
| 异常与 NoChange 顺序：中等行为风险 | 非法 side 仍先于完整内容克隆抛 ArgumentOutOfRangeException；类型、消息、side 参数和 ActualValue 保持。NoChange 不遍历畸形内容，Changed 仍抛原内容异常。内部堆栈变化明确保留：null Frame 的非法 side 从 SetSide 改由 GetSide 抛出；完整克隆调用从 CreateCandidate 移到 ReduceFrame* |
| 原生无入口清理：两个函数低风险，Logo 分支中等图像行为风险 | 三个函数全仓调用数为零；AreaAverage 只有死包装能传入，未出现在公共头或输入格式中。活跃 Bilinear/Lanczos 数学、两轴顺序、RGBA 预乘及 16 位精度、normal/ICC 所有权均保持。五项历史名称含 area_average 的测试仍通过公共入口验证现行算法，未删改它们 |
| 性能、内存安全和跨平台 | 没有增加像素循环、缓冲复制、unsafe 或平台依赖；Frame 分配减少，必要深复制保留。原生函数位置/分支删除可能改变编译器布局，未执行受控吞吐量、峰值内存、OOM 注入或 sanitizer；Windows 结果不能替代 Linux/macOS 实测 |

保存旧 app DLL 后核对其 SHA-256 与测试输出相同。六组相关原生改前基线
通过；新增 34 项 Frame 回归先在旧 DLL 上通过（Ownership 与 Pipeline 共
108/108），再修改 Frame 生产实现。独立只读复核通过，机械替换检查确认
四个生产文件的其余文本保持，既有 Logo 测试文件完整相同；Ownership 测试
仅追加原行按原顺序完整保留，没有修改旧预期。

| 验证 | 结果 |
| --- | --- |
| 改前相关原生模块 | preview frame、native request、font fallback、text renderer、raster frame、Logo 共 6/6 组通过 |
| 新增 Frame 回归在旧实现上 | Ownership 与 Pipeline 共 108/108，包含新增 34 项 |
| 改后 Frame/编辑/比较/重置模块 | 118/118 通过 |
| 改后相关原生模块 | 6/6 组通过，全部原有 Logo 测试及断言保留 |
| 原生最终全量 | 20/20 组通过 |
| 托管首次全量 | 1427 项：1071 通过、356 失败、0 跳过；新增 34 项全部通过，首次失败记录完整保留 |
| 相同程序集托管全量复跑 | 1427 项：1376 通过、51 失败、0 跳过；失败名称集合与第十轮完全相同，新增 34 项全部通过 |
| Release 完整产品构建 | 成功，生成并组装 6 张模板预览；既有 NU1900 和本机 LIB 搜索路径警告保留 |
| Debug 模板预览等价性 | 测试输出目录的 6 张 PNG SHA-256 与改前逐张相同 |
| 差异检查 | git diff --check 通过；本轮修改未暂存、未提交 |

首次托管全量中 295 项为 TypeInitializationException，日志内含
Avalonia 的 “Setup was already called on one of AppBuilder instances”。
这与之前已有的测试初始化波动相似，但未用线程栈确认根因，也不能将每项
首次额外失败都直接认定为同一原因。复跑之前没有修改源码、程序集、测试
配置或预期；两次结果都保留。两次全量均开启与第十轮相同的本地挂起诊断
（90 秒/用例、无 dump），均完成所有用例，未触发超时或跳过测试。

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave11-baseline-assembly.json`、`refactor-wave11-native-baseline.log`、
`refactor-wave11-frame-baseline.trx`、`refactor-wave11-added-baseline-summary.json`、
`refactor-wave11-frame-modules.trx`、`refactor-wave11-native-modules.log`、
`refactor-wave11-source-equivalence.json`、`refactor-wave11-test-preservation.json`、
`refactor-wave11-source-metrics.json`、`refactor-wave11-cumulative-metrics.json`、
`refactor-wave11-native-final.log`、`refactor-wave11-final.trx`、
`refactor-wave11-first-run-comparison.json`、`refactor-wave11-final-repeat.trx`、
`refactor-wave11-failure-comparison.json`、`refactor-wave11-added-final-summary.json`、
`refactor-wave11-final-diagnostic.log`、`refactor-wave11-final-repeat-diagnostic.log`、
`refactor-wave11-release-build.log`、`refactor-wave11-preview-comparison.json`。
旧 app DLL 位于 `build/cmake/debug-tests/refactor-wave11-baseline/`；完整失败
基线为第十轮 `refactor-wave10-final.trx`（1393 项、1342 通过、51 失败），
最终失败对比明确使用本轮 repeat TRX，未覆盖或隐藏首次 356 项失败。

尚未处理：Comparer 唯一 identity 的常见路径仍建立匹配列表；七份四字段
target identity 判等尚未统一，需保留调用边界的 null 守卫和不同目标枚举规则。
JPEG ICC 分块目前还先复制各块再组装，后续需先验证重复块、源生命周期及
最终独立所有权。完整 ImageService 流式化、Inspector 增量刷新、批量编辑
中间校验/构建和旧公共入口/依赖兼容策略仍待独立评估。原生浮点→int64
守卫的上界精度疑点需先做数值安全回归，不直接抽成共享工具。原有 51 项
失败、Avalonia 初始化/线程波动、第十轮停滞、第六轮颜色管理首次失败和 ICC
时间戳风险、跨平台实测、sanitizer 和性能/内存基准继续保留。本轮未暂存、
未提交，留在工作区供审查。

## 第十二轮：比较器唯一分组与 JPEG ICC 临时副本精简

日期：2026-10-14。先将第十一轮 6 个文件提交为 `e787065`
（复用 Frame 候选并清理原生无入口实现），确认工作区干净后开始本轮。
修改限于 2 个生产文件、2 个既有测试文件及本报告；没有删除或移动文件，
没有引入依赖、公共 API、原生接口、文件格式或 UI 变化。

| 修改文件 | 原因、复用方案及取舍 |
| --- | --- |
| `app/Services/WatermarkEditing/RuntimeTemplateOverridesComparer.cs` | 复用已生成的 Lookup 分组；仅左右对应组都只有一条时直接调用原 equals，省去匹配 List、其数组及逐项匹配闭包。完整 payload 过滤与两侧 Lookup 保留；缺失和重复键继续使用原多重集算法 |
| `app/Services/Images/IccProfileReader.cs` | JPEG 字典保存同步输入中片段的 Offset/Length，替代每段 byte[]，最后按原序号顺序直接复制到独立 profile 数组。保留 SortedDictionary、全部扫描及校验；PNG 解压与 EmbeddedIccProfile 防御性复制不变 |
| `tests/Parergon.TemplateContractTests/RuntimeTemplateOverridesComparerTests.cs` | 新增 24 项：四层身份的单项负载、重复重排/次数、null/大小写、空 payload、畸形子集合/文本、标量和组数短路，以及可扩展 LogoSource.Equals 的异常先后 |
| `tests/Parergon.TemplateContractTests/ImageServiceTests.cs` | 新增 23 项 JPEG ICC 回归：不同长度/空重复块最后覆盖、空 profile、无效序号/count/长度、缺段、SOS/EOI、无关 marker、非零源 Slice、返回数组双向隔离及最大段/255 块 |
| `docs/refactoring-progress.md` | 记录本轮规模、局部分配证据、测试结果和未处理项 |

| 规模与匹配/复制开销 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 两个生产文件物理行数，包含空行 | 341 | 351 |
| Comparer / ICC reader 物理行数 | 167 / 174 | 176 / 175 |
| 两个测试文件物理行数 | 723 | 1111 |
| Comparer / ImageService 测试文件物理行数 | 207 / 516 | 433 / 678 |
| 每个匹配的唯一身份组建立的临时匹配 List | 1 | 0 |
| 唯一身份匹配开销 / 重复组最坏匹配开销 | O(n) / O(k²) | O(n) / O(k²) |
| 每个 JPEG ICC 片段的临时 byte[] | 1 | 0 |
| 保留片段从源到 profile 的整块复制次数，不含模型必要防御性复制 | 2 | 1 |
| ICC 最终独立 profile 数组 / 模型隔离副本 | 1 / 1 | 1 / 1 |
| 累计 38 个生产文件，固定文件集合对比原始 `358906c` | 22397 | 22040 |

本轮生产增加 10 行、测试增加 388 行；累计生产净减少 357 行。
Comparer 增加两个局部 if 判断，以省去常见路径的通用匹配中间对象；没有
宣称算法阶数降低，也不为减少行数删除重复身份兼容路径。JPEG 仍使用同一
容器及组装流程，仅移除片段副本，没有增加通用流、包装类或跨层职责。

| 优先级与影响 | 风险、必要边界及证据 |
| --- | --- |
| 比较器：优先处理，低至中等行为风险 | 两侧 Lookup 完整生成、默认键比较、null 身份及过滤顺序保持。1×1 时原 FindIndex 也只调用 equals 一次；重复组不能因数量不等提前返回，否则可能掩盖自定义 Source.Equals 的异常。畸形 Items/Leaves 在无默认 separator 的 payload 筛选中仍抛 source 参数异常；存在默认 separator 时 null 子集合仍按空处理 |
| 比较器性能 | 本机 .NET 10 的 Lookup Grouping 实现 ICollection/IList，Count/First 走计数和索引路径，不重新枚举源或创建分组枚举器。重复匹配算法保持；局部实测包含重复组，新增判断没有显示退化，但不能据此保证所有输入的耗时 |
| JPEG ICC：优先处理，中等所有权/行为风险 | 片段位置相对传入 Span；原 segment 边界校验和 payload 至少 14 字节检查先执行，位置与长度不逃逸。保留重复序号最后覆盖、count 冲突立即拒绝、完整扫描至 EOI/SOS、空片段、checked 累加和 64 MiB 守卫，不在收齐后提前结束 |
| JPEG 输入与最终所有权 | 唯一生产调用来自 ImageService 的同步输入快照，提取内没有 await 或回调。输出仍为自有 byte[]，返回后源/输出相互修改不影响对方，模型必要复制保留。输入在调用中必须稳定；并发修改 backing array 原本没有一致快照保证，延后读取片段可能改变此类未支持用法的观察时机。减少分配也可能改变极端 OOM 的触发位置，未执行故障注入 |
| 图像性能、内存安全与跨平台 | 没有像素处理、unsafe、平台分支或新图像缓冲；减少 ICC 临时复制。Windows 局部数据与预览相同不能替代整图吞吐、峰值内存、Linux/macOS 和 sanitizer 验证 |

局部无依赖 harness 分别加载保存旧 DLL 与新 DLL，记录程序集 SHA-256，
用一次生成的调用桥排除逐次反射和输入构造开销；结果先验证一致，再预热、
交替运行 9 批并取中位数。下表分配单位为近似字节/次，时间为纳秒/次；
harness 为 Release，所载应用程序集为 Debug，不包含解码、UI、渲染、文件
I/O 或 EmbeddedIccProfile 构造。时间受 JIT、GC 和调度影响，不是整图或
跨平台性能承诺，也不等同峰值内存数据。

| 局部场景 | 分配前 → 后 | 时间中位数前 → 后 |
| --- | ---: | ---: |
| 一个 InfoBar 下唯一 ItemId 1 / 32 / 256 个 | 2624→2240 / 15920→9584 / 112784→63440 | 1781→1668 / 8623→7309 / 63055→53108 |
| 32 个重复 ItemId、不同负载逆序 | 7080→6888 | 15305→14810 |
| JPEG ICC 1 / 4 / 16 块，每块 65519 字节 | 131256→65712 / 524860→262672 / 2098040→1049568 | 5909→2885 / 56976→32902 / 255768→140084 |

重复项场景中的少量分配下降来自外层唯一 InfoBar，重复 ItemId 的匹配流程
没有被替换。JPEG 三种场景的方法级分配约减半；全部七种场景结果相同。

| 验证 | 结果 |
| --- | --- |
| 新增回归在旧 `e787065` 实现上 | 两模块 77/77，包含新增 47 项；旧 DLL 保存后及测试编译后 SHA-256 一致 |
| 改后两模块 | 77/77 通过 |
| 相关编辑、重置、图像探测/元数据/模型模块 | 119/119 通过 |
| 托管完整测试 | 1474 项：1423 通过、51 失败、0 跳过；失败名称与第十一轮相同，新增 47 项全通过 |
| Debug 测试准备及 Release 完整产品构建 | 成功；各生成 6 张模板预览，既有本机 LIB 路径警告保留，直接 dotnet 构建的既有 NU1900 警告保留 |
| Debug 预览等价性 | 6 张 PNG SHA-256 与改前逐张相同 |
| 独立审查与机械核对 | 两生产文件仅包含计划替换；两个测试文件原行按原序完整保留，旧预期未改；独立只读审查通过 |
| 差异检查 | git diff --check 通过；本轮留在工作区，未暂存、未提交 |

完整测试开启原有本地挂起诊断（90 秒/用例、无 dump），全部用例完成，
未触发超时或初始化额外失败，因此没有为改变结果重复运行。本轮没有修改
原生源码或测试，未额外复跑原生 20 组；第十一轮的 20/20 结果属于上一轮。
没有删除测试、改期望、隐藏失败或修改测试并行配置。

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave12-baseline-assembly.json`、`refactor-wave12-added-baseline.trx`、
`refactor-wave12-added-baseline-summary.json`、`refactor-wave12-modules.trx`、
`refactor-wave12-related-modules.trx`、`refactor-wave12-final.trx`、
`refactor-wave12-final-failure-comparison.json`、
`refactor-wave12-added-final-summary.json`、
`refactor-wave12-source-equivalence.json`、`refactor-wave12-source-metrics.json`、
`refactor-wave12-test-preservation.json`、`refactor-wave12-cumulative-metrics.json`、
`refactor-wave12-debug-preparation.log`、`refactor-wave12-release-build.log`、
`refactor-wave12-preview-comparison.json`、`refactor-wave12-final-diagnostic.log`。
分配证据明确使用 `refactor-wave12-benchmark/wave12-comparison.json`；首次
误用旧 build/debug 路径的比较也保留，由同目录 README 标为非本轮依据。
旧 DLL 位于 `build/cmake/debug-tests/refactor-wave12-baseline/`。

尚未处理：七份四字段 target identity 判等可在后续独立一轮统一，保留 null
守卫、Ordinal 语义和不同目标枚举规则，不使用 record 全字段相等替代。
完整 ImageService 流式化及元数据保留契约、Inspector 增量刷新、批量编辑
中间校验/构建、公共入口/依赖兼容策略、原生浮点→int64 上界精度仍需独立
评估。原有 51 项失败、Avalonia 初始化/线程波动、第十轮停滞、第六轮颜色
管理首次失败与 ICC 时间戳风险、跨平台和完整性能/内存验证继续保留。

## 第十三轮：统一内容目标身份判等

日期：2026-10-14。先将第十二轮 5 个文件提交为 `93375f4`
（减少配置比较与 JPEG ICC 临时分配），确认工作区干净后开始本轮。
本轮新增 1 个内部工具文件，修改 5 个调用文件、2 个既有测试文件及本报告；
没有删除或移动文件，不改公开模型、序列化、C ABI、UI 或目标枚举规则。

| 修改文件 | 原因、复用方案及取舍 |
| --- | --- |
| `app/Models/WatermarkEditing/WatermarkTargetIdentity.cs` | 新增 26 行的 internal 静态工具；保留 Capability→Capability、Capability→Property 两种必要类型边界，各直接执行原四字段 Ordinal 短路比较。不创建转换 record、tuple、委托或八字符串参数包装 |
| `app/ViewModels/ContentEditorViewModel.cs` | 移除 1 个私有重复判等，1 个调用复用工具；enabled 能力在匹配前排除 Hidden 的原规则保持 |
| `app/ViewModels/ContentSectionEditorViewModel.cs` | 移除 2 个私有重复重载，迁移 3 个调用；source/enabled 首项、样式可见性、选择恢复及草稿流程保持 |
| `app/ViewModels/TypographyEditorViewModel.cs` | 移除 2 个私有重复重载，迁移 4 个调用；目标选择、默认目标枚举、FindCapability 首项后处理 Hidden、默认样式与显示名称规则保持 |
| `app/Services/WatermarkEditing/ContentSectionEditService.cs` | 移除 1 个重复判等，迁移 2 个 capability 查询；完整草稿形状、验证、原子候选和 revision 流程不变 |
| `app/Services/WatermarkEditing/WatermarkPropertyEditService.cs` | 移除 1 个重复判等，迁移 1 个调用；请求 Target 的原非 null 守卫留在 capability Target 守卫之后。ContentDefaultSeparatorKey 仅匹配 InfoBarId 的特殊分支保持 |
| `tests/Parergon.TemplateContractTests/ContentEditingTests.cs` | 新增 33 项公开服务回归：null 请求、四 ID 的大小写/空串/null 错配、跳过错误身份、首次正确能力的 Editable/Fixed/Hidden 优先级、ContentSection 忽略 payload 与错配只读/原子失败 |
| `tests/Parergon.TemplateContractTests/TypographyBatchEditorTests.cs` | 新增 47 项公开 Configure/ConfigureSelection 回归：item/leaf×两种类型路径的四字段错配、忽略 Kind/default payload、Hidden 首项、非法 null selection 在有目标时抛异常/无目标时不求值 |
| `docs/refactoring-progress.md` | 记录本轮范围、必要边界、规模、API 与测试证据、剩余优化项 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 本轮 6 个生产文件物理行数，包含空行，新文件改前计 0 | 5830 | 5793 |
| Content / ContentSection / Typography VM 物理行数 | 1089 / 2146 / 959 | 1080 / 2128 / 941 |
| ContentSection / Property Edit Service 物理行数 | 711 / 925 | 702 / 916 |
| 内部身份工具物理行数 | 0 | 26 |
| 两个测试文件物理行数 | 1446 | 1775 |
| ContentEditing / TypographyBatch 测试物理行数 | 1136 / 310 | 1335 / 440 |
| 身份判等实现数 / 分散维护文件数 | 7 / 5 | 2 / 1 |
| 迁移涉及的实际调用点 | 11 | 11 |
| 每次身份判等的最多字符串比较次数 | 4 | 4 |
| 每次身份判等额外转换对象 / 图像副本 | 0 / 0 | 0 / 0 |
| 累计涉及的 41 个生产文件，固定集合对比原始 `358906c` | 24411 | 24017 |

本轮生产净减少 37 行，测试增加 329 行；累计生产净减少 394 行。
七份旧实现都有实际调用，本轮是合并重复规则，没有把有效函数误记为无用。
主要收益是身份规则集中维护；不宣称查找复杂度、图像吞吐或 UI 耗时改善。
两重载保留必要类型边界，不为消除所有重复表达式增加接口、转换对象或新的
查找服务；调用者仍拥有各自的 capability 筛选、状态和验证职责。

| 优先级与影响 | 风险、必要边界及证据 |
| --- | --- |
| 统一身份规则：优先处理，低至中等行为风险 | 只比较 InfoBarId→ItemId→CombinationItemId→LeafId，原 StringComparison.Ordinal、短路顺序、null/空串区别保持；不规范化空白，不用 Capability record 的全字段相等。Kind、ItemKind、Slot、Side、默认字体/内容/颜色不属于此内容身份规则 |
| 请求与非法输入：中等行为边界 | PropertyEditService 的 null 请求仍直接返回不可用，不能让共用重载吞掉其他调用的 null 对象错误。Typography 非法 null selection 元素仍在存在模板目标时抛 NullReferenceException，无模板目标时不求值。异常类型和阶段保持，内部栈可能从私有 MatchesTarget 变为 WatermarkTargetIdentity.Matches |
| 查询顺序：中等 UI/行为风险 | ContentEditor 搜索 enabled 前过滤 Hidden；ContentSection 先取首项再处理模式；Typography 先取首项后判可见。这些差异及 FirstOrDefault、Distinct、选择恢复和默认目标顺序均保留，不顺带合并查询流程 |
| 性能与内存安全 | 工具只读取 sealed 模型的 auto 属性并比较字符串，无新增逐次分配、深复制、图像缓冲、unsafe 或集合遍历。请求 Target 守卫及调用的再次读取无 getter 副作用。没有改变像素处理，不以测试耗时推断性能，也未执行新的受控性能/峰值内存基准 |
| 公开 API 与兼容 | 工具类型为 internal，两个公开模型原文保持。源机械核对覆盖原调用文件仅计划替换，反射签名快照一致；没有新增平台 API 或依赖。Windows 测试不能代替 Linux/macOS 实测 |

保存改前 app DLL/PDB，核对 app、测试输出及旧快照 SHA-256 一致；新增测试
先仅构建测试项目，在旧 DLL 上通过后才迁移生产实现。机械核对确认 7 个
私有定义移除、11 个调用替换及唯一请求守卫迁移之外的源码保持；两个公开
模型完全相同，两个既有测试文件原行按原顺序完整保留，未修改旧预期。

独立无包 API harness 分别加载前后 DLL，仅读取反射元数据，不执行应用
业务或静态初始化。466 个导出类型与 7166 条公开/受保护签名一致，增加和
删除均为 0；涵盖类型/基类/接口、成员、参数、泛型约束、常量及 custom
modifier。此快照不完整覆盖自定义属性、nullable 注解、外部依赖 API 或
方法实现，公开声明和模型未改的源核对用于补充这些边界。

| 验证 | 结果 |
| --- | --- |
| 新增回归在旧 `93375f4` 实现上 | 两模块 118/118，包含新增 80 项；测试编译后旧 app DLL SHA-256 保持 |
| 改后 ContentEditing 与 TypographyBatch | 118/118 通过 |
| 相关 Pipeline/批量/Reset/Content 选择/工具栏/下拉/颜色模块 | 72/72 通过 |
| 托管完整测试 | 1554 项：1503 通过、51 失败、0 跳过；失败名称与第十二轮完全相同，新增 80 项全通过 |
| Debug 测试准备及 Release 完整产品构建 | 成功，各生成 6 张模板预览；保留既有本机 LIB 路径与直接 dotnet 构建 NU1900 警告 |
| Debug 预览等价性 | 6 张 PNG SHA-256 与改前逐张相同 |
| 公开 API 签名与独立审查 | 466 个导出类型、7166 条签名前后相同，无增删；生产/测试 diff 独立只读审查通过 |
| 差异检查 | git diff --check 通过；新工具文件及其余本轮修改均未暂存、未提交 |

完整测试使用既有本地挂起诊断（90 秒/用例、无 dump），全部用例完成，无
超时或新增初始化失败；没有修改源码/测试配置后重跑以改变结果。本轮没有
原生代码修改，未额外复跑原生 20 组；第十一轮 20/20 仍为历史证据。没有
删除有效测试、降低断言或修改全局并行配置。

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave13-baseline-assembly.json`、`refactor-wave13-added-baseline.trx`、
`refactor-wave13-added-baseline-summary.json`、`refactor-wave13-modules.trx`、
`refactor-wave13-related-modules.trx`、`refactor-wave13-final.trx`、
`refactor-wave13-final-failure-comparison.json`、
`refactor-wave13-added-final-summary.json`、`refactor-wave13-source-equivalence.json`、
`refactor-wave13-test-preservation.json`、`refactor-wave13-source-metrics.json`、
`refactor-wave13-cumulative-metrics.json`、`refactor-wave13-debug-preparation.log`、
`refactor-wave13-release-build.log`、`refactor-wave13-preview-comparison.json`、
`refactor-wave13-final-diagnostic.log`、`refactor-wave13-api/comparison-api.json`、
`refactor-wave13-api/independent-review.json`。旧 DLL 位于
`build/cmake/debug-tests/refactor-wave13-baseline/`。

尚未处理：Content/样式编辑器及服务的有效内容查找仍有相似查询，后续先
比较返回字段、默认值与无效输入边界，再决定是否共享；本轮不顺带合并。
完整 ImageService 流式化及元数据保留契约、Inspector 增量刷新、批量编辑
中间校验/构建、公共入口/依赖兼容策略、原生浮点→int64 上界精度仍需独立
评估。原有 51 项失败、Avalonia 初始化/线程波动、第十轮停滞、第六轮颜色
管理首次失败与 ICC 时间戳风险、跨平台、sanitizer 和完整性能/内存验证继续
保留。本轮修改留在工作区供审查，未暂存、未提交。

## 第十四轮：有效文本槽查找复用（计划阶段 1A）

日期：2026-10-14。基线为已提交的第十三轮 `9958c25`。本轮落实路线图
阶段 1A；阶段 1B 的覆盖查询及后续高风险优化未实施。新增 1 个内部工具，
修改 4 个调用文件、2 个既有测试文件及报告；另更新上一轮尚未提交的路线图。
没有删除或移动文件，没有改公开模型、序列化、C ABI、像素算法或平台分支。

| 修改文件 | 原因、复用方案及取舍 |
| --- | --- |
| `app/Services/Templates/EffectiveTextTargetLookup.cs` | 新增 41 行 internal 工具，集中 InfoBar→普通文本项/组合叶查询；readonly struct? 返回 Content、Font、IsActive 的借用值/引用，无克隆、验证、缓存或装箱。缺项保持 null，组合叶 active=true |
| `app/ViewModels/ContentEditorViewModel.cs` | 复用查询，nullable pattern 后消费值，移除 FindContent 遍历及 EffectiveContentTarget 私有 record；能力筛选、definition 查询时点、默认值、构造顺序与输入提交保持 |
| `app/ViewModels/ContentSectionEditorViewModel.cs` | 复用查询，移除 FindEffectiveContent 遍历及私有 record；内容/字体引用、slot 构造、草稿/选择/提示/生命周期及所有覆盖查询保持 |
| `app/ViewModels/TypographyEditorViewModel.cs` | 将 FindEffectiveFont 投影改为共享结果的 ?.Font，移除独立遍历；有效 Content=null 仍能取得 Font，Font=null 仍不跳到后续同身份项；无新增内容有效性校验 |
| `app/Services/WatermarkEditing/ContentSectionEditService.cs` | 原 FindEffectiveContent 缩为共享查询到旧 record 的小型投影，移除其重复遍历。保留这个适配及 record，维持调用者缺项时的 NullReferenceException 和参数求值顺序；不改完整草稿校验/归约/候选构建 |
| `tests/Parergon.TemplateContractTests/ContentEditingTests.cs` | 新增 40 项公开入口回归：ItemId 优先/空白分流、Ordinal/缺项/错类型、重复首项/Order 不排序、普通 inactive 与组合叶 active、只读草稿 NoChange/缺项异常及输入不修改 |
| `tests/Parergon.TemplateContractTests/TypographyBatchEditorTests.cs` | 新增 42 项 Configure/ConfigureSelection 回归：有效身份缺失/大小写、Content=null 而 Font 有效、类型/首项/null Font、重复 InfoBar/组合首项、空白 ID 与 inactive 项，保留输入引用 |
| `docs/refactoring-progress.md`、`docs/refactoring-roadmap.md` | 记录实施状态、规模、性能取舍、两次完整测试与独立原生安全核验；路线图是上轮已生成、尚未提交的文档 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 本轮 5 个生产文件物理行数，含空行、新文件改前计 0 | 4851 | 4777 |
| Content / ContentSection / Typography VM 物理行数 | 1080 / 2128 / 941 | 1041 / 2102 / 908 |
| ContentSection Edit Service / 新查询工具物理行数 | 702 / 0 | 685 / 41 |
| 两个测试文件物理行数 | 1775 | 2288 |
| ContentEditing / TypographyBatch 测试物理行数 | 1335 / 440 | 1599 / 689 |
| 有效文本槽遍历实现份数 | 4 | 1 |
| 私有引用结果 record 类型数 | 3 | 1（保留服务异常兼容投影） |
| 两 Content UI 查询命中时的结果 record 构造数 | 各 1 | 各 0 |
| Typography 查询结果 heap 包装数 / 图像副本新增数 | 0 / 0 | 0 / 0 |
| 累计 42 个生产文件，固定集合对比原始 `358906c` | 24411 | 23943 |

本轮生产净减少 74 行、测试增加 513 行；累计生产净减少 468 行。
查询仍为相同线性遍历，不宣称算法阶数降低。复用消除维护点和两个 UI
包装对象；服务的投影必要保留，不用 Nullable.Value 的异常替代原行为。

| 优先级与影响 | 风险、必要边界及证据 |
| --- | --- |
| 查询统一：优先处理，中等行为风险 | 原 FirstOrDefault、Ordinal、OfType、非空白 ItemId 优先保持；第一匹配 InfoBar/组合没有目标时不跳到后项，重复 text/leaf 不按 Order 排序。InfoBar predicate 中访问 target 的时点未提前，以保留空集合和非法输入短路 |
| 结果与异常：中等行为/低内存风险 | Content/Font 可为畸形模型中的 null，仍无验证/深复制。Font 是 sealed 自动属性，额外读取无 getter 副作用。组合叶强类型列表使原服务类型检查等价于非 null。服务原 reference 投影保留，缺项仍在原 caller 读取 Content 时抛 NRE；内部 helper 调用位置及栈行可能变化 |
| 性能取舍 | readonly struct 在栈上传递字段和引用，不复制图像数据；其通用投影有局部成本。Debug 测量新查询约增加 5–23 ns/次，保留这一结果。固定优化 JIT 的 Release 测量 Content 命中分配降低，Font/缺项分配不变，局部耗时有小幅差异；不宣称所有输入更快或整图吞吐不变的实测结论 |
| 模块及跨平台 | 能力查找、目标枚举、覆盖查询、快照/候选、UI 重配置和 Native 处理职责不改；未增加 unsafe、依赖或平台 API。Windows 验证不能代替 Linux/macOS，未执行全链路图像性能或峰值内存基准 |

局部 harness 分别加载前后程序集，通过一次生成的调用桥直接投影
ContentSection 内容和 Typography 字体；构造/反射/验证/GC 在测量区间外。
12 个场景投影覆盖普通项、叶、缺项、重复首项、null Content，九批交错测量；
HasValue 与输入 Content/Font 引用均验证一致，无 nullable struct 装箱。

| 代表场景 | 分配字节/次，前 → 后 | Release 时间中位数 ns/次，前 → 后 |
| --- | ---: | ---: |
| 普通项 Content | 272→232 | 71.49→68.61 |
| 组合叶 Content | 336→296 | 91.51→88.60 |
| 普通项 Font | 232→232 | 67.14→67.55 |
| 组合叶 Font | 296→296 | 88.89→90.15 |
| 缺项 Content / Font | 88→88 / 88→88 | 18.23→18.44 / 17.73→18.31 |

分配下降 40 B 是代表 ContentSection 投影的实测，不拿它冒充所有调用点
同一对象大小。旧 ContentEditor 的另一种 record 构造也已移除，但没有单独
给该入口测量字节数。服务投影不宣称省去其结果分配。Release 数据来自
Release 工具与 Release 应用 DLL，仅该独立工具进程临时设置
DOTNET_TieredCompilation=0，调用结束恢复进程环境，没有修改生产/测试配置。
默认分层 JIT 的旧 Release 样本存在优化阶段变化；Debug 额外开销和此前
样本全部保留。时间受 JIT/GC/调度和调用桥影响，不外推 UI 或图像性能。

保存改前 Debug/Release DLL 后核对旧 app、测试输出与快照哈希一致。新增
82 项先在旧 Debug 实现上通过，再修改生产。机械核对 8 项通过：四个旧
文件仅计划替换、新工具原文一致、两个公开模型不变、原生生产差异为空。
两个既有测试文件原行按原序完整保留，独立只读审查通过。

| 验证 | 结果 |
| --- | --- |
| 新增回归在旧 `9958c25` 上 | 两模块 200/200，包含新增 82 项；仅构建测试后旧 app DLL 哈希一致 |
| 改后两模块 | 200/200 通过 |
| Content 选择/工具栏/下拉/字体提示、SnapshotDefaults、Reset/Pipeline | 66/66 通过 |
| 托管首次全量 | 1636 项：1280 通过、356 失败、0 跳过；新增 82 项全部通过，首次结果保留 |
| 相同程序集托管复跑 | 1636 项：1585 通过、51 失败、0 跳过；失败名称与第十三轮完全相同，新增 82 项全通过 |
| Debug 测试准备及 Release 产品构建 | 成功，各生成 6 张预览；既有 NU1900 与本机 LIB 路径警告保留 |
| Debug 预览等价性 | 6 张 PNG SHA-256 与改前逐张相同 |
| API / 审查 / diff | 466 个导出类型、7166 条公开/受保护签名前后相同，无增删；独立审查、机械核对及 git diff --check 通过 |

首次全量有 295 项错误消息含 TypeInitializationException，284 项含
“Setup was already called”；计数可能重叠，也不能证明全部额外失败有同一
根因。复跑前后保存并核对 app/test DLL SHA-256，没有改变源码、程序集、
断言、全局初始化或并行配置。两次均用相同挂起诊断（90 秒/用例、无 dump），
全部用例完成，没有超时。本轮没有修改原生代码，未额外复跑原生 20 组。

原生数值专项只读检查发现需独立修复的安全问题：Text 两处、Logo 三处、
Raster 三处 floor/ceil/round→int64 的上界使用 double(INT64_MAX)，MSVC x64
实际等于 2^63，当前 `>` 比较接受这一不可转换值。独立 C++20 Release 纯
谓词 probe 共 45 项，有三项分别对应舍入模式的误接受；没有执行越界 cast
或危险渲染。入站有限值检查及部分调用的源码可达性已记录，Text ceil 的
常规小画布路径另有裁剪限制；不宣称正常 UI 输入触发或完成端到端漏洞验证。
该项是行为/内存安全风险，下一步应独立安全修复和原生验证，再考虑共享守卫。

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave14-baseline-assembly.json`、`refactor-wave14-release-baseline-assembly.json`、
`refactor-wave14-added-baseline.trx`、`refactor-wave14-added-baseline-summary.json`、
`refactor-wave14-modules.trx`、`refactor-wave14-related-modules.trx`、
`refactor-wave14-final.trx`、`refactor-wave14-first-run-summary.json`、
`refactor-wave14-final-failure-comparison.json`、`refactor-wave14-final-repeat.trx`、
`refactor-wave14-final-repeat-failure-comparison.json`、`refactor-wave14-repeat-assemblies.json`、
`refactor-wave14-added-final-repeat-summary.json`、`refactor-wave14-source-equivalence.json`、
`refactor-wave14-test-preservation.json`、`refactor-wave14-source-metrics.json`、
`refactor-wave14-cumulative-metrics.json`、`refactor-wave14-independent-review.json`、
`refactor-wave14-api-comparison.json`、`refactor-wave14-debug-preparation.log`、
`refactor-wave14-release-build.log`、`refactor-wave14-preview-comparison.json`、
两次 final diagnostic 日志。基准使用
`refactor-wave14-benchmark/comparison.json`（Debug）和
`refactor-wave14-benchmark/release-fixed-jit-verified-comparison.json`（Release）；
首次固定 JIT 的 JSON 漏传配置标签而标为 Debug，实际传入 Release DLL，其
原文件及配套环境说明保留，最终明确使用带 Release 标签的 verified 文件。
原生安全证据为 `refactor-wave14-native-boundary-probe/report.md`、summary.json、
results.csv 及独立 probe 源码。旧 DLL 位于 `refactor-wave14-baseline/`。

尚未处理：原生数值安全修复优先单列；计划阶段 1B 的内容覆盖查询继续保留，
ICC 所有权交接、可选后端复制、批量候选、Inspector 增量刷新未实施。
原有 51 项失败、Avalonia 初始化/线程波动及跨平台、sanitizer、整图/峰值内存
验收仍待处理。本轮实现、报告与路线图已提交为 `8ebdb88`。

## 第十五轮：独立修正原生浮点到整数转换边界

日期：2026-10-14。改前提交：`8ebdb88`。
第十四轮先整合为 `[refactor][描述：复用有效文本槽查询]` 提交，随后处理
已确认的原生安全问题。本轮没有删除文件、合并守卫、移动业务职责或扩展图像算法。

设计与取舍：double 表示的 INT64_MAX 在当前 MSVC x64 平台会舍入到 2^63，
原来的 `> double(INT64_MAX)` 因而接受了不能安全转换的 2^63。
八处守卫改用 `>= two_pow_63`，使舍入后的值满足 [-2^63, 2^63)。
按用户于 2026-10-15 最终指定的写法，三个文件在匿名命名空间各定义
`constexpr double two_pow_63 = 0x1p63;`；注释解释其为 1×2^63 的排他上界，以及 INT64_MAX 转为 binary64
double 后的舍入问题。不新增公共头文件或改动模块边界。
保留有限值检查、下界包含、各自的 floor/ceil/round、失败不写输出、noexcept、
既有错误消息及转换后的尺寸、stride、size_t 和整数加法溢出校验。
共享工具可行，但先把安全修复独立验证；不为减少维护点同时改动调用结构。

这是**安全修复**，并非完全等价的代码精简：此前可能发生越界转换的非法输入
现在在转换前安全拒绝。正常坐标、UI、文件格式、公开 API 与跨平台分支保持。

| 修改文件 | 原因及实际范围 |
| --- | --- |
| `native/watermark_core/src/info_bar_text_renderer.cpp` | 修正 floor、ceil 两处上界；字形栅格化、字体资源、裁剪/混合与错误传播不变 |
| `native/watermark_core/src/info_bar_logo_renderer.cpp` | 修正 round、ceil、floor 三处上界；Logo 尺寸上限、资源准备、裁剪与 auto foreground 流程不变 |
| `native/watermark_core/src/raster_frame_renderer.cpp` | 修正 round、ceil、floor 三处上界；Connector/Divider 的正尺寸、整数加法校验和画布裁剪不变 |
| `native/watermark_core/tests/info_bar_text_renderer_tests.cpp` | 新增 22 个实际渲染案例：两个字形坐标的整数边界/邻居/非有限值及四个大 clip；检查精确错误、画布像素和警告 |
| `native/watermark_core/tests/logo_rasterization_tests.cpp` | 新增 80 个渲染矩阵案例及 24 次分类入口错误一致性检查；覆盖八个几何字段、安全边界、原尺寸 cap、半值/零，并比较目标像素 |
| `native/watermark_core/tests/raster_frame_renderer_tests.cpp` | 新增 54 个几何案例，各经 Connector/Divider 渲染，共 108 次；检查边界、分数像素矩形、后续加法溢出和源像素含 padding 不变 |
| `docs/refactoring-progress.md`、`docs/refactoring-roadmap.md` | 记录上轮提交、本轮独立安全修复和下一阶段顺序 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 三个生产文件物理行数，含空行 | 4398 | 4413 |
| Text / Logo / Raster renderer 行数 | 1133 / 1277 / 1988 | 1138 / 1282 / 1993 |
| 三个测试文件物理行数 | 2576 | 3043 |
| Text / Logo / Raster tests 行数 | 730 / 610 / 1236 | 809 / 819 / 1415 |
| 本专项转换守卫函数数 / if 数 | 8 / 16 | 8 / 16 |
| 本轮新增图像副本 / 分配操作 | 0 / 0 | 0 / 0 |
| 累计固定 42 个生产文件，对比原始 `358906c` | 24411 | 23958 |

本轮生产替换八处比较，补充三个文件私有常量及注释共 15 行；测试增加 467 行、
六个测试函数、210 个渲染矩阵案例。未删除或合并冗余实现，累计生产净减少
453 行，没有把安全修复
或测试增长计成精简收益。三个测试文件原有全部行保持原顺序，无删除旧测试、
改预期或排除失败用例。

验证与风险边界：

- 修改前原生全量 20/20；分别构建并测试 Text、Logo、Raster 三个模块，3/3
  通过；Debug 测试准备完成后原生全量再次 20/20。
- MSVC x64 C++20 Release 的补充核验，从当前三个生产文件逐字提取八个私有
  函数体，执行 120 项明确整数结果/拒绝后输出不变断言，120/120 通过。
  覆盖上下界及 nextafter、NaN/±inf、±0、±0.5、±1.5；这是内部转换专项
  核验，不代替上述公开渲染回归，也不是 sanitizer 结果。
- Release 产品构建成功，Debug 六张重新生成预览 PNG 的 SHA-256 与改前相同。
  17 个原生导出函数的有序名称相同；ABI/所有权由原生全量中的 frame/request
  等测试覆盖。托管 API 与已验证的第十四轮快照比较：466 个公开类型、7166
  条公开/受保护签名，无新增或移除；托管源代码及公开头文件未修改。
- 源码逐字核验确认生产差异只有八处上界条件及三个同值私有常量/注释，没有新增分配、图像拷贝、循环
  或调用层。未额外执行整图性能、峰值内存或 UI 手工交互基准，不据此宣称加速。
- Text ceil 的极限转换在合法小画布公共路径先被裁剪限制，四个大 clip 回归
  证明原限制行为保留，不能宣称公开入口已触发该 ceil 极限拒绝。
  Logo/Primitive 的 round、ceil、floor 及 Text glyph floor 均通过实际入口验证。
  负尺寸的前置拒绝和部分不可独立到达的 floor 下界不冒称为目标守卫覆盖。
- 当前实测仅为 Windows/MSVC；本机未发现可用 Clang/GCC 编译器，尚未执行
  float-cast-overflow/UBSan 或 Linux/macOS 验证。未修改平台支持或工具链配置。

托管全量 1636 项：1585 通过、51 失败、0 跳过，无超时或中止；失败名称
与第十四轮最终复测完全相同，没有新增或消失的失败。全量中的六组相关托管
测试共 39 项，37 通过、2 项既有 NativeRenderRequestBuilder 失败，均属于
同一存量失败集合；帧互操作、所有权、位图桥接、预览/缩略图五组无失败。
未更改测试并行、Avalonia 初始化、预期或排除配置，也未重复全量掩盖首次结果。
独立只读复核确认八处生产差异、实际渲染覆盖及巨大输入的分配限制，无阻断项。
改为具名常量后，单独核对三份文件只有常量/注释与等值引用变化，补充边界
核验再次 120/120。原生全量、托管全量、Release、API 和预览结果均为本轮
初版安全修复实测；具名常量变更后不重复这些全量检查，Text、Logo、Raster
三个相关模块重新构建及测试，3/3 通过，覆盖既有测试和新增 210 个渲染矩阵案例。
2026-10-15 最终采用 `two_pow_63` 声明后，重新执行源码等值核对、120 项边界
核验和三个渲染模块测试，全部通过；没有残留宏或旧常量名称。

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave15-native-baseline.log`、`refactor-wave15-text-build.log`、
`refactor-wave15-text-tests.log`、`refactor-wave15-geometry-build.log`、
`refactor-wave15-geometry-tests.log`、`refactor-wave15-native-final.log`、
`refactor-wave15-debug-preparation.log`、`refactor-wave15-release-build.log`、
`refactor-wave15-boundary-harness/`（函数来源 hash、源码、120 项结果）、
`refactor-wave15-source-checks.json`、`refactor-wave15-source-metrics.json`、
`refactor-wave15-cumulative-metrics.json`、`refactor-wave15-boundary-summary.json`、
`refactor-wave15-preview-comparison.json`、`refactor-wave15-exports-comparison.json`、
`refactor-wave15-api-snapshot.json`、`refactor-wave15-api-comparison.json`、
`refactor-wave15-final.trx`、`refactor-wave15-final-failure-comparison.json`、
`refactor-wave15-related-managed-summary.json`、`refactor-wave15-managed-final.log`、
`refactor-wave15-final-diagnostic.log`。
具名常量变更证据另存为 `refactor-wave15-constant-source-checks.json`、
`refactor-wave15-constant-boundary-harness/`、`refactor-wave15-constant-build.log`、
`refactor-wave15-constant-tests.log`，保留初次修复的原始证据。
最终声明的验证另存为 `refactor-wave15-two-pow63-source-checks.json`、
`refactor-wave15-two-pow63-boundary-harness/`、`refactor-wave15-two-pow63-build.log`、
`refactor-wave15-two-pow63-tests.log`。

尚未处理：阶段 1B 的内容覆盖查询复用优先回归主线，继续保留重复身份的
SingleOrDefault 异常和三个独立 nullable 覆盖字段；守卫共享、ICC 所有权交接、
可选元数据后端复制、批量候选与 Inspector 增量刷新未实施。
原有 51 项失败、Avalonia 初始化/线程波动及跨平台/sanitizer/整图性能验收仍待处理。
本轮八个文件已提交为 `d8ec703`：`[fix][描述：修正原生整数转换上界]`。

## 第十六轮：复用内容覆盖查询

日期：2026-10-15。改前提交：`d8ec703`。
先提交第十五轮，再独立实施路线图阶段 1B。不修改 C++、公共模型、UI 绑定、
文件格式、依赖或图像处理流程，不删除文件。

设计与取舍：两个 Content ViewModel 和 ContentSectionEditService 的 InfoBar、
item/leaf 覆盖查询有相同遍历与投影，集中为两个内部方法，保留原调用位置。
FindInfoBar 与 FindSlot 分开，避免改变查询顺序；保留 SingleOrDefault 的
重复身份拒绝、Ordinal、非空白 ItemId 优先和 null InfoBar 的立即返回。
target 字段仍在原谓词中读取，未选择的 Items/Leaves 不访问，不提前验证输入。
三字段独立 nullable，命中但全空的结果仍与未命中区别；readonly struct?
保存 ContentOverride、SeparatorOverride 的借用引用及 ContentMode 值，不克隆。

`EffectiveTemplateBuilder.FindInfoBarOverride` 保留：它接受 null，并把重复身份
转换为带特定消息的 ArgumentException，不能代替这里的 InvalidOperationException。
也不把共享查询扩展到其他覆盖、能力筛选、目标枚举或全局缓存。

| 修改文件 | 原因及保留的行为 |
| --- | --- |
| `app/Services/Templates/ContentRuntimeOverrideLookup.cs` | 新增 50 行 internal 查询及 readonly struct；共享唯一身份查询与三字段投影，无 Clone/Merge/Validate、装箱或缓存 |
| `app/ViewModels/ContentEditorViewModel.cs` | 原位替换两处 InfoBar 查询、一处槽查询，移除私有重复方法与结果 record；有效目标过滤、默认分隔符配置、参数求值和草稿构造保持 |
| `app/ViewModels/ContentSectionEditorViewModel.cs` | 原位替换组查询及槽查询，移除私有遍历/record；targets 非空后仍先查询组，再处理有效槽，保留选择、通知、草稿和已有克隆 |
| `app/Services/WatermarkEditing/ContentSectionEditService.cs` | 原位替换两处组查询和一处槽查询，移除重复方法/record；shape 验证、candidate Clone、只读校验、Reducer、Build、revision 及原子提交均不变；保留上一轮有效内容的异常兼容适配 |
| `tests/Parergon.TemplateContractTests/ContentEditingTests.cs` | 新增 43 项公开 Legacy Configure/ApplyContentSection 回归：三层重复异常、Ordinal/缺项、空白分流、稀疏字段、未选 null 集合、只读 NoChange 与输入隔离 |
| `tests/Parergon.TemplateContractTests/ContentDraftSessionTests.cs` | 新增 38 项公开 Configure 回归：三字段八组合、组分隔符 UI/草稿、重复匹配及无关重复、未选 null 集合、查询早于有效目标缺项 |
| `docs/refactoring-progress.md`、`docs/refactoring-roadmap.md` | 记录上轮提交、本轮结果、首次模块初始化失败及下一阶段顺序 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 本轮四个生产文件物理行数，新文件改前计 0 | 3828 | 3773 |
| Content / ContentSection VM 行数 | 1041 / 2102 | 1000 / 2073 |
| ContentSection Service / 新查询工具行数 | 685 / 0 | 650 / 50 |
| 两个测试文件物理行数 | 2159 | 2751 |
| ContentEditing / ContentDraftSession 测试行数 | 1599 / 560 | 1924 / 827 |
| InfoBar 查询 / item-leaf 查询维护份数 | 3 / 3 | 1 / 1 |
| 私有引用结果 record 数 / 只读值投影类型数 | 3 / 0 | 0 / 1 |
| 槽查询的 null/非空白分流 if 总数 | 6 | 2 |
| 每次命中槽查询的结果 heap 包装数 | 1 | 0 |
| 新增图像拷贝 / Clone / Build 操作 | 0 / 0 / 0 | 0 / 0 / 0 |
| 累计固定 43 个生产文件，对比原始 `358906c` | 24411 | 23903 |

本轮生产净减少 55 行，测试增加 592 行、13 个测试方法、81 项展开用例；
累计生产净减少 508 行。所有旧测试行保持原顺序，不删除测试或调整旧预期。
遍历仍为线性查询，不宣称算法阶数降低；收益是统一维护和减少短命对象。

验证：

- 新增回归先在已构建的旧生产 DLL 上运行。改前/改后两个模块均为 197 项，
  192 通过、5 失败；新增 81 项在两次模块运行中全部通过，失败名称完全相同。
  首次失败是既有 Avalonia UI dispatcher 线程归属错误，后续四项为 Setup
  was already called。保留首次日志，未修改初始化、并行或排除配置。
- 为避免把模块执行的初始化波动当作重构差异，另运行改前旧 DLL 全量基线：
  1717 项、1666 通过、51 失败；其失败名称与第十五轮相同。改后全量也是
  1717 项、1666 通过、51 失败、0 跳过，无超时/中止，失败名称完全一致。
  新增 81 项在两次全量中也全部通过；没有重复改后全量来替换首次结果。
- 另外九组相关测试 246/246：批量选择、工具栏、ApplyTo、字体提示、默认值、
  reset、编辑 pipeline、TypographyBatch 和 override ownership。
- Debug 测试准备与 Release 产品构建成功。改前/改后构建均有 NU1900
  漏洞索引不可达警告，未调整依赖、源或审计配置；没有构建错误。
- 六张重新生成的 Debug 预览 PNG 的 SHA-256 相同。466 个导出类型、7166
  条公开/受保护 API 签名相同，无增删；公开模型与原生文件没有差异。
- 独立只读复核通过；逐字核验三份调用方仅替换八个调用点、移除冗余实现，
  新工具查询体与旧 Service 相同，仅更换名称/可见性及值投影类型。

局部分配与性能：使用保存的改前/改后 Release DLL、Release .NET10 harness，
DynamicMethod 投影 ContentOverride 原引用，避免反射及 Nullable/struct 装箱
计入测量；预热后九个交替批次，各 50000 次，报告中位数。仅此独立基准进程
设置 DOTNET_TieredCompilation=0，随后恢复；产品与测试配置没有改动。

| 槽查询场景 | 改前→改后字节/次 | 改前→改后 ns/次 |
| --- | ---: | ---: |
| 普通项命中 | 128→88 | 27.00→22.97 |
| 组合叶命中 | 128→88 | 28.66→24.76 |
| 命中但三字段均空 | 128→88 | 26.17→22.38 |
| 缺少条目 | 88→88 | 23.12→23.32 |
| InfoBar 为空 | 24→24 | 6.85→6.85 |

命中每次省去 40 字节结果包装，未删除原谓词闭包/委托分配。借用内容、分隔符
引用、mode 和结果存在性另行核对；微基准只测这一字段投影，不包含完整
Configure/UI、图像处理或峰值内存，不据此宣称整图加速。
首次基准计量包含每批 Sample 分配造成的 0.00064 字节/次公共尾差，原 JSON
保存在 comparison-first.json；最终先取分配计数再构造 Sample，40 字节差值不变。

行为/性能/内存边界：重复身份、null 集合及 null 元素仍按原路径报错，未选
分支保持不读取；无新增输入有效性要求。原有模型隔离、draft Clone、candidate
所有权和返回原子性保持。不修改像素循环或引入图像副本；跨平台、sanitizer、
整图/峰值内存及手工 UI 验收仍属于后续工作，本轮仅 Windows 实测。

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave16-baseline-build.log`、`refactor-wave16-modules-baseline.trx`、
`refactor-wave16-full-baseline.trx`、`refactor-wave16-baseline-diagnostic.log`、
`refactor-wave16-debug-build.log`、`refactor-wave16-modules.trx`、
`refactor-wave16-related.trx`、`refactor-wave16-final.trx`、
`refactor-wave16-final-diagnostic.log`、`refactor-wave16-baseline-failures.json`、
`refactor-wave16-module-failures.json`、`refactor-wave16-final-failures.json`、
四份 `*-added-summary.json`、`refactor-wave16-source-equivalence.json`、
`refactor-wave16-test-preservation.json`、`refactor-wave16-source-metrics.json`、
`refactor-wave16-cumulative-metrics.json`、`refactor-wave16-api-comparison.json`、
`refactor-wave16-preview-comparison.json`、`refactor-wave16-debug-preparation.log`、
`refactor-wave16-release-build.log`、`refactor-wave16-benchmark/comparison.json`。
改前 DLL 保存于 `build/cmake/debug-tests/refactor-wave16-baseline/`。

尚未处理：51 项存量失败和 Avalonia 初始化/线程波动继续单列；下一轮评估
阶段 2A 的 ICC owned 数组内部交接，公开构造继续防御复制。可选元数据后端
复制、批量候选、Inspector 增量刷新、原生守卫共享及跨平台专项未实施。
本轮八个文件已提交为 `0900425`：`[refactor][描述：复用内容覆盖查询]`。

## 第十七轮：ICC 内部所有权交接

日期：2026-10-15。改前提交：`0900425`。
先提交第十六轮，再独立实施阶段 2A。收益是移除已经提取的 ICC 数组进入
模型时的重复复制；不修改图片读取、ICC 解析、像素处理或元数据后端。

设计与取舍：`IccProfileReader.Extract` 的每条非空成功路径都返回本次新建、
非池化的数组。JPEG 分段复制到新数组，PNG 解压后通过 ToArray 返回新数组；
两者均不借用原图片、元数据 request 或临时缓冲。其唯一生产调用方
`ImageService.CreateIccProfile` 在 null/空过滤后立即交接，局部数组没有其他
保留者。因此可以增加显式 internal 工厂 `FromOwnedBytes`，由 private 数组
构造接管，不需要通用所有权框架、标志参数或调用方二次快照。

公开 ReadOnlySpan 构造函数逐字保留，包括空数据异常和防御复制。数组构造
使用 private，避免同程序集普通 `new EmbeddedIccProfile(byte[], ...)` 悄然
选择接管路径。保留两个构造中的少量字段赋值，保证公开验证顺序不变。
工厂注释要求调用方交接后不得保留或修改数组；null/空检查只属于内部入口，
现有 ImageService 的空 profile 仍先返回 null。元数据键顺序、空字符串优先、
流生命周期、异常先后及 LoadedImage.WithMetadata 的共享语义保持。

| 修改文件 | 原因及保留的行为 |
| --- | --- |
| `app/Models/Images/EmbeddedIccProfile.cs` | 新增 private 数组构造和显式 internal 工厂，说明独占、非池化契约；公开构造与属性不变 |
| `app/Services/Images/ImageService.cs` | 仅将 CreateIccProfile 中的一个构造调用替换为所有权交接；保留提取、过滤和两个元数据查询 |
| `tests/Parergon.TemplateContractTests/EmbeddedIccProfileOwnershipTests.cs` | 新增 14 项公开构造契约回归：外部数组变化、切片、连续快照、底层存储隔离、描述字段及空输入异常 |
| `tests/Parergon.TemplateContractTests/ImageServiceTests.cs` | 新增 16 项 JPEG/PNG 回归：不同长度、乱序多段、源和保留 request 的修改、连续打开、源关闭/GC、缺失/空 profile 及元数据键优先级 |
| `docs/refactoring-progress.md`、`docs/refactoring-roadmap.md` | 记录上轮提交、本轮边界、性能证据、首次失败与复测及后续顺序 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 两个生产文件物理行数 | 176 | 201 |
| EmbeddedIccProfile / ImageService 行数 | 29 / 147 | 54 / 147 |
| 两个测试文件物理行数，新文件改前计 0 | 678 | 951 |
| ImageServiceTests / 所有权测试行数 | 678 / 0 | 845 / 106 |
| 非空 Extract 结果进入模型时的完整数组复制次数 | 1 | 0 |
| 上述交接额外分配的 profile 数组数 | 1 | 0 |
| 公开构造的防御复制次数 | 1 | 1 |
| 模型 private 数组构造 / 显式 internal 工厂数量 | 0 / 0 | 1 / 1 |
| CreateIccProfile 中的过滤、元数据查找分支数变化 | 0 | 0 |
| 累计固定 44 个生产文件，对比原始 `358906c` | 24440 | 23957 |

本轮生产增加 25 行，测试增加 273 行、14 个测试方法、30 项展开用例；
累计生产净减少 483 行。没有删除文件、有效测试或旧断言。这里的收益是
消除一份长度为 N 的重复 profile 复制和数组分配，显式保留必要的边界。
PNG 压缩输入、解压缓冲和最终提取数组等原有分配仍在，不宣称整条路径零复制。

验证：

- 新增回归先在保存的旧生产 DLL 上运行。ImageService 和公开模型两个模块
  改前、改后均为 77/77；新增 30 项全部通过。JPEG/PNG 覆盖 1、257、70000
  字节，70000 是多段/较大 profile 覆盖，不标为 LOH 样本。
- ImageData、ImageMetadataPipeline、ImageMetadataOverride 和
  ExifToolImageMetadataSource 四组相关测试 35/35。
- 首次托管全量 1747 项：1391 通过、356 失败、0 跳过，无超时/中止。
  新增 30 项全部通过；相对第十六轮多出 305 项失败，首次 TRX 与日志保留。
  这 305 项分别为 280 项类型初始化异常包装重复 Setup、18 项直接重复 Setup、
  7 项类型初始化异常包装 UI 线程归属错误；全部堆栈经过
  AvaloniaTestRuntime.EnsureInitialized 和 AppBuilder.Setup。
  首次 356 项失败名称与第十四轮首次集合完全相同，但具体消息分布不同。
- 使用相同 DLL、相同测试参数仅复测一次：1747 项，1696 通过、51 失败、
  0 跳过，无超时/中止。失败名称与第十六轮的 51 项完全相同；新增 30 项
  再次全部通过。复测前后测试、应用和两份原生 DLL 的 SHA-256 均相同，
  没有修改初始化、并行、排除规则或预期，也没有用复测覆盖首次结果。
- 上述证据支持既有 Avalonia 初始化/线程失败形态复现，不证明全部额外失败
  具有相同根因。初始化封装已有锁，成功后才标记完成，异常后的重复 Setup
  符合级联形态；TRX 的并发开始/结束时间不足以重建首次全局状态变化。
  51 项存量失败及初始化波动均仍未解决。
- Debug 测试准备和 Release 产品构建成功。改前、改后均有 NU1900 漏洞
  索引不可达警告，未调整依赖或审计配置。六张重新生成的 Debug 预览 PNG
  SHA-256 相同；466 个导出类型、7166 条公开/受保护签名相同，无增删。
- 独立只读复核无阻断项。逐字核验公开构造/属性、IccProfileReader、
  LoadedImage 未变，ImageService 只有一个调用名称变化；全部原测试行
  保持原顺序。原生源码未改，本轮未重新执行原生全量。

局部分配与性能：使用保存的改前/改后 Release DLL 和 Release .NET 10 harness，
通过 DynamicMethod 调用实际 CreateIccProfile，包含原有提取和元数据查找，
排除反射/装箱及设置成本。输入是专用于 ICC 解析的合成 JPEG/PNG 容器，
并非完整有效的像素解码样本，不包含完整 Open、色彩处理、UI 或峰值内存。
预热后九个交替批次，取中位数；只在该基准进程设置固定 JIT，结束后恢复。

| 格式 / profile 字节数 | 改前→改后分配字节/次 | 改前→改后 ns/次 |
| --- | ---: | ---: |
| JPEG / 0 | 192→192 | 35.10→34.95 |
| JPEG / 128 | 616→464 | 97.10→89.90 |
| JPEG / 4096 | 8552→4432 | 293.00→200.00 |
| JPEG / 1048576 | 2098408→1049808 | 148687.50→52275.00 |
| PNG / 0 | 82320→82320 | 2049.50→2117.00 |
| PNG / 128 | 83216→83064 | 2337.00→2360.50 |
| PNG / 4096 | 98096→93976 | 13176.50→13126.50 |
| PNG / 1048576 | 5691336→4642736 | 2407787.50→2240687.50 |

两种格式的非空样本分别少 152、4120、1048600 字节，与本机一份同长度数组
的精确分配量一致。首次普通测量在 PNG 1 MiB 场景未满足精确差值断言；
保留断言的诊断复测又在 JPEG 1 MiB 场景观察到旧版本分配计数波动。
首次终端输出及后续诊断日志、JSON 保留，偏差原因尚未单独证实。
最终仅在测量 harness 中使用预留的无 GC 窗口，设置和区域预留在计量外，
逐批断言 GC 计数不变；保留原精确差值断言，八个场景全部通过。
未修改产品或测试运行配置。小 PNG 时间略高，零 profile 对照也有波动，
这些微基准不支持所有输入均加速或完整图片管线性能/峰值内存结论。

行为/内存风险：未来若把借用、池化或仍有保留者的数组传入内部工厂，会破坏
隔离；当前唯一调用点的独占来源已核对，需保持该约束。Data 仍是原有
ReadOnlyMemory 契约，不能据此宣称底层数组绝对不可访问或防止主动篡改。
公开输入隔离、独立调用隔离和源关闭后的生命周期由回归覆盖。没有增加
像素拷贝或修改 C++/Avalonia；本轮仅 Windows 实测，跨平台、sanitizer、
整图性能、峰值内存和手工 UI 验收未执行。

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave17-baseline-build.log`、`refactor-wave17-modules-baseline.trx`、
`refactor-wave17-debug-build.log`、`refactor-wave17-modules.trx`、
`refactor-wave17-related.trx`、`refactor-wave17-final.trx`、
`refactor-wave17-final-repeat.trx`、`refactor-wave17-final.log`、
`refactor-wave17-repeat.log`、两份 `*-diagnostic.log`、
`refactor-wave17-final-failures.json`、`refactor-wave17-final-repeat-failures.json`、
`refactor-wave17-initialization-review.json`、四份 `*-added-summary.json`、
`refactor-wave17-repeat-assembly-comparison.json`、
`refactor-wave17-source-equivalence.json`、`refactor-wave17-test-preservation.json`、
`refactor-wave17-source-metrics.json`、`refactor-wave17-cumulative-metrics.json`、
`refactor-wave17-api-comparison.json`、`refactor-wave17-preview-comparison.json`、
`refactor-wave17-debug-preparation.log`、`refactor-wave17-release-build.log`、
`refactor-wave17-benchmark/comparison-controlled.json`、`controlled.log`、
`diagnostic.log`、`comparison-diagnostic.json.allocation-mismatch.json`。
改前 Debug/Release DLL 保存于 `build/cmake/debug-tests/refactor-wave17-baseline/`。

尚未处理：下一轮先评估阶段 2B 可选 MetadataExtractor 后端的整份图片复制，
必须证明同步只读、不保留输入、切片范围和公共隔离不变；非数组内存保留
复制退路，无法证明则维持现状，不宣称加速默认 ExifTool 后端。
批量候选复用、Inspector 增量刷新、原生守卫共享、51 项存量失败、
Avalonia 初始化/线程波动及跨平台专项仍未处理。
本轮六个文件已提交为 `0578917`：`[refactor][描述：复用内部 ICC 提取数组]`。

## 第十八轮：共享原生整数转换守卫

日期：2026-10-15。改前提交：`0578917`。
先提交第十七轮，再评估路线图阶段 2B；因公开输入隔离证据不足而保留其复制，
本轮实际实施路线图中独立的原生守卫共享，不改变已经修复的数值边界。

2B 取舍：`ImageMetadataReadRequest` 是公开 positional record，可接收任意
ReadOnlyMemory，并通过 with 替换。没有独占所有权或解析期间不修改输入的
契约；底层数组可被调用方继续持有。MetadataExtractor 后端当前先 ToArray，
提供复制完成后的解析快照。只读 MemoryStream 只能限制解析器写入，不能
阻止外部别名修改，正确处理 ArraySegment 的 offset/length 也无法解决隔离。
因此不直接借用公开请求，也不为这个可选后端增加所有权标记、具体类型分流
或新接口。实际依赖为 MetadataExtractor 2.9.3；未继续证明第三方是否保留
缓冲，不以“同步只读”作安全前提。该后端、依赖和默认 ExifTool 路径均未改。

实际设计：三个渲染源文件中八份 floor/ceil/round→int64 转换已经在第十五轮
完成安全修复，除文本的局部变量名称外正文相同。将三个具名函数放入私有
`src/rounded_int64_conversion.h` 的 detail 命名空间，以 using 保留所有原调用。
已有 pixel_sample_operations 和 color_lcms_operations 头职责不同，不混入
整数规则；不增加策略模板、运行时舍入开关或泛化数值框架。

三个函数保持“先检查 finite，再按原方式舍入，再检查 int64 下界/排他上界，
成功才写 result”的顺序，保留 noexcept。使用 static inline 维持内部链接，
避免在未内联的 ELF 构建中意外增加弱 C++ 符号。保留用户最终选择的
`constexpr double two_pow_63 = 0x1p63;` 及三行 binary64 上界说明，集中为一份。
原调用点、短路求值、错误消息和后续加法/宽高/stride 溢出守卫均不改。

| 修改文件 | 原因及保留的行为 |
| --- | --- |
| `native/watermark_core/src/rounded_int64_conversion.h` | 新增 59 行私有头，提供三个具名 static inline 转换；集中常量与注释，不进入公共 include 或 ABI |
| `native/watermark_core/src/info_bar_text_renderer.cpp` | 移除两份 floor/ceil 实现和本地常量，导入共享函数；glyph、clip、错误与 try_add_int64 保持 |
| `native/watermark_core/src/info_bar_logo_renderer.cpp` | 移除三份实现和本地常量，导入共享函数；Logo 位置、尺寸、clip 和缓存/像素逻辑保持 |
| `native/watermark_core/src/raster_frame_renderer.cpp` | 移除三份实现和本地常量，导入共享函数；Primitive 舍入、裁剪及转换后溢出校验保持 |
| `native/watermark_core/tests/image_core_tests.cpp` | 新增 39 组显式期望，每组检查三种转换，共 117 项；拒绝时输出哨兵不变，另有三个 noexcept 静态断言 |
| `docs/refactoring-progress.md`、`docs/refactoring-roadmap.md` | 记录上轮提交、2B 延期理由、本轮验证及下一步顺序 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 四个生产文件物理行数，新文件改前计 0 | 4413 | 4354 |
| Text / Logo / Raster 源文件行数 | 1138 / 1282 / 1993 | 1108 / 1238 / 1949 |
| 私有共享头行数 | 0 | 59 |
| Image core 测试文件行数 | 262 | 354 |
| 转换函数实现数，floor / ceil / round | 3 / 3 / 2 | 1 / 1 / 1 |
| 边界常量及说明维护份数 | 3 | 1 |
| 上述转换函数内部 if 维护总数 | 16 | 6 |
| 每次转换执行的检查、舍入和写入顺序 | 原有顺序 | 相同 |
| 新增分配 / 像素复制 / 动态分派 | 0 / 0 / 0 | 0 / 0 / 0 |
| 累计固定 45 个生产文件，对比原始 `358906c` | 24440 | 23898 |

本轮生产净减少 59 行，测试增加 92 行；累计生产净减少 542 行。
if 总数下降反映重复维护点减少，不表示每次转换少做安全检查或算法阶数改变。
没有删除文件、原测试或必要的跨层输入验证；C#、Avalonia、公共头和构建配置不变。

验证：

- 修改前原生全量 20/20。新增 117 项显式契约先在独立旧实现工程中通过：
  从 `git show 0578917` 精确提取 Logo 的三个旧函数，使用保存的旧 core 库，
  测试正文与新测试相同，仅替换 include。Text 的局部变量名称差异及其余
  五份函数由逐字归一核验确认等价。旧 image core 测试也通过。
- 修改后 Text、Logo、Raster、Image core 四个模块 4/4；新直接契约 117/117，
  三个 noexcept 静态断言编译通过。原有 262 行测试保持原顺序，未改变预期。
  第十五轮已经加入的实际渲染矩阵继续保留，不把本轮直接函数测试冒称像素渲染。
- 改后原生全量 20/20。托管全量 1747 项：1696 通过、51 失败、0 跳过，
  无超时/中止；失败名称与第十七轮相同，没有新增或消失。仅运行一次本轮
  托管全量，未修改测试预期、初始化、并行或排除配置。
- 最终 Debug 测试准备和 Release 产品构建成功；Release 在 static inline
  确定后重新构建。Debug 日志有既有 NU1900 漏洞索引不可达警告，另观察到
  CS1668，报告 LIB 搜索路径 `lib\um\x64` 不存在；未调整环境、依赖、审计
  或构建配置，没有构建错误。初次 Release 与改为 static inline 后的最终
  Release 日志分别保留。
- 六张重新生成的 Debug 预览 PNG 的 SHA-256 相同；托管 API 仍为 466 个
  导出类型、7166 条公开/受保护签名，无增删。Debug 原生两个库的有序导出
  名称及 ordinal 分别保持 17 项、6 项。公共头、C# 源码和 CMake 没有变化。
- 独立只读复核无阻断项。逐字核验生产差异只含私有头/using、新头内同体
  函数及移除旧实现/常量；Text 仅局部变量名称归一。没有其他调用流程变化。

局部代码生成：独立 MSVC x64 Release 工程，从改前提交精确提取八个旧函数，
保持匿名命名空间；用相同 noinline 包装与新头的函数成对编译。实际参数为
`/O2 /Ob2 /std:c++20 /fp:precise`。八对 COFF 原始机器码、重定位偏移/类型/真实
目标符号，以及仅去地址前缀的反汇编均相同；floor/ceil 包装各 93 字节，round
各 94 字节，均 27 条指令。没有额外 try_* 调用层，仅保留原 CRT 调用。
首次将全部包装放在一个 OBJECT 库时有重复符号警告；保留记录，改为十六个
独立 OBJECT 目标后最终构建零警告、零错误，逐对比较对象独立。
该验证支持本机局部转换代码生成无新增成本，不代替完整 renderer、整图吞吐、
峰值内存或跨平台性能验收，不宣称渲染加速。

风险：这里的转换防止越界浮点→整数操作，属于内存/数值安全相关代码；
任何将 finite 检查移到舍入之后、改为包含 2^63 的上界、混淆三种舍入或在
拒绝路径写 result 的变更均不在本轮范围。现有调用后的溢出检查不可删除。
共享头保持私有链接，无新图像副本、所有权转移或平台 API。当前仅实测
Windows/MSVC；Linux/macOS、Clang/GCC 和 sanitizer 尚未执行。

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave18-native-baseline.log`、`refactor-wave18-old-helper-tests.log`、
`refactor-wave18-old-helper-tests/`（旧函数 hash、旧库 hash、相同测试正文及构建）、
`refactor-wave18-modules-build.log`、`refactor-wave18-modules.log`、
`refactor-wave18-source-edit-proof.json`、`refactor-wave18-source-equivalence.json`、
`refactor-wave18-test-preservation.json`、`refactor-wave18-source-metrics.json`、
`refactor-wave18-cumulative-metrics.json`、`refactor-wave18-codegen/comparison.json`、
`refactor-wave18-codegen/manifest.json`、`refactor-wave18-codegen/build-isolated.log`、
`refactor-wave18-release-build.log`、`refactor-wave18-release-final-build.log`、
`refactor-wave18-debug-preparation.log`、`refactor-wave18-native-final.log`、
`refactor-wave18-final.trx`、`refactor-wave18-final.log`、
`refactor-wave18-final-diagnostic.log`、`refactor-wave18-final-failures.json`、
`refactor-wave18-api-comparison.json`、`refactor-wave18-preview-comparison.json`、
`refactor-wave18-watermark_renderer-exports-comparison.json`、
`refactor-wave18-watermark_text_measurement-exports-comparison.json`。
改前应用和 core 静态库保存于 `build/cmake/debug-tests/refactor-wave18-baseline/`。

尚未处理：2B 的公开元数据输入复制保留；后续先测量阶段 3 的批量候选克隆，
只评估内部事务已隔离候选的复用，保留逐命令验证、中间 Build、错误先后、
revision 溢出和失败原子性。Inspector 增量刷新、51 项存量失败、Avalonia
初始化/线程波动、跨平台、sanitizer 和整图/峰值内存验收仍待处理。
本轮七个文件已提交为 `84e6f3a`：`[refactor][描述：共享原生整数转换守卫]`。

## 第十九轮：复用批量文字样式的独占候选

日期：2026-10-15。改前提交：`84e6f3a`。
先提交第十八轮，再实施阶段 3 的第一小步，仅优化 ApplyBatch 内部的重复
深克隆。本轮不改 ContentSectionEditService、Cloner、Builder、模型、UI、
图片处理、原生代码、依赖或构建配置，不删除文件。

先测成本：旧 Release 的真实 classic_camera 四目标字号全变更批次约分配
87582 字节；四目标各 256 段内容时约 448192 字节。所有命令仍需要逐条
验证和构建，不能为了省复制先合并命令、推迟 Build 或忽略早期异常。

设计与取舍：复用既有 Apply 和 Reduce 的完整流程，分别下沉为 private core，
公共入口固定采用原防御路径。只有本轮循环已持有首个 Committed 的私有
候选（既有 candidateEffectiveTemplate 非空）时，才通过显式 internal
ReduceWithOwnedCandidate 允许文字样式分支省去再次深克隆。没有新增公共
API、事务类、缓存或持久状态；接受增加少量转发和所有权参数来保留边界。

首条命令及首次成功之前的 NoChange 仍走旧 Clone：NoChange 的临时副本
原本不返回，不能据此把输入当成独占候选。公开 Reduce/Apply、下一次独立
批次始终重新隔离。字号/字体与颜色两个归约正文的所有 NoChange/Rejected
均在 ReplaceInfoBarItems/Leaves 写入之前；首次克隆已完成可空列表归一化和
内容深拷贝，后续样式操作只修改私有候选，不再引入外部内容引用。

保留原两次 foreach、Count/index 访问及回调位置。自定义 IReadOnlyList 可在
两次遍历间改变命令；内部入口因此传入真实 template，非文字样式分支仍用
原防御克隆，不增加“第二次遍历必须同属性”的拒绝。Builder 的字体和内容
投影不保留候选可变覆盖列表；中间结果仅为批次局部变量，失败时整批丢弃。
每条 Changed 后的 Build、impact、checked revision 和原 catch 范围不动。

| 修改文件 | 原因及保留的行为 |
| --- | --- |
| `app/Services/WatermarkEditing/WatermarkPropertyEditService.cs` | 提取 private ApplyCore，公开 Apply 固定防御模式；批次按已有成功结果选择所有权模式，保留验证/Build/错误/提交顺序 |
| `app/Services/WatermarkEditing/WatermarkOverrideReducer.cs` | 提取 private ReduceCore 和显式内部所有权入口；仅四个样式 switch arm 传递模式，两处 Clone 可复用独占候选，其他分支不变 |
| `tests/Parergon.TemplateContractTests/WatermarkPropertyBatchEditTests.cs` | 新增 42 项公开批量回归：快照隔离、NoChange/重复/恢复、后项拒绝、溢出、Build/Clone 错误顺序及动态命令枚举 |
| `docs/refactoring-progress.md`、`docs/refactoring-roadmap.md` | 记录上轮提交、本轮实现与性能限制、验收和后续顺序 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 两个生产文件物理行数 | 2904 | 2962 |
| PropertyEditService / OverrideReducer 行数 | 916 / 1988 | 936 / 2026 |
| BatchEdit 测试行数 | 255 | 676 |
| 新增 private core / internal 所有权入口数量 | 0 / 0 | 2 / 1 |
| Apply / Reduce 的业务判断维护份数 | 1 / 1 | 1 / 1 |
| 批次命令遍历次数 | 2 | 2 |
| N 条进入样式归约、首条即 Changed 时的全图 Clone 次数 | N | 1 |
| 首次 Changed 前有 p 条 NoChange 时的全图 Clone 次数 | N | p + 1 |
| 全 NoChange 批次的全图 Clone 次数 | N | N |
| K 条 Changed 的完整 Build 次数 | K | K |
| 公共 Apply/Reduce 与跨批次防御性隔离 | 保留 | 保留 |
| 新增图像复制 / 持久状态字段 / 通用事务类型 | 0 / 0 / 0 | 0 / 0 / 0 |
| 累计固定 45 个生产文件，对比原始 `358906c` | 24440 | 23956 |

上述 Clone 计数适用于正常、通过验证的同类文字样式批次；若早期失败或动态
命令切换为其他属性，继续遵循原分支，不套用“整批只克隆一次”。本轮没有
删除 Clone 实现或安全校验，省去的是内部重复执行。生产增加 58 行，测试
增加 421 行、10 个方法、42 项展开用例；累计生产净减少 484 行。

验证：

- 新测试先在旧生产实现上编译并运行。BatchEdit、ReducerOwnership、
  PropertyEditPipeline 三模块改前/改后均 158/158；新增 42 项全部通过。
- TypographyBatchEditor、ContentToolbarBatchIntegration、EffectiveTemplateBuilder
  三组相关测试 123/123。
- 托管全量 1789 项：1738 通过、51 失败、0 跳过，无超时/中止。失败名称
  与第十八轮完全相同，无新增或消失；新增 42 项在全量中也全部通过。
  本轮全量只运行一次，未修改旧预期、测试并行、Avalonia 初始化或排除规则。
- Debug 测试准备与 Release 产品构建成功。改前/改后均有 NU1900 漏洞索引
  不可达警告，未修改依赖、审计或环境；构建无错误。
- 六张重新生成的 Debug 预览 PNG 的 SHA-256 相同；466 个导出类型、7166
  条公开/受保护签名相同，无增删。原生和公共模型无差异，本轮未重新执行
  原生全量，第十八轮 20/20 是此前实测。
- 两轮独立只读复核均无阻断项。逐字核验仅增加转发/所有权分支和两处按需
  Clone，所有原测试行保持顺序。三个动态枚举回归确认：首次成功后改原输入
  不污染候选；前置 NoChange 后仍发生原首次 Clone 异常；第二遍切到合法
  FrameColor 保持原分派、候选隔离和结果 property/revision 行为。

分配与耗时：真实模板、51/51 可用字体，独立 .NET 10 Release harness 直接
调用公开 ApplyBatch，以字号命令测 1/4/16 条、全变更/全 NoChange/混合/重复
目标，以及每目标 256 段内容。装配加载、注册表、输入构造、JSON/hash 验证、
GC 设置和日志均在测量外。普通 GC 下每场景九组取中位数，四个独立进程
按旧/新/新/旧执行；相同配置使用同一 harness 二进制，保存原始批次和哈希。
全部 16 个场景的候选覆盖图、状态、revision 与字号投影 hash 相同，并验证
输入和结果隔离；该 hash 不等于全有效模板的逐字段形式化证明。

| 普通 GC 场景 | 两次均复现的改前→改后字节/次 | 分配变化 |
| --- | ---: | ---: |
| 小内容 / 1 命令 Changed | 22014→22014 | 不变 |
| 小内容 / 4 目标 Changed | 87582→80956 | -7.6% |
| 小内容 / 4 目标全 NoChange | 11369→11369 | 不变 |
| 小内容 / 16 命令 Changed | 349919→316785 | -9.5% |
| 大内容 / 4 目标 Changed | 448192→319185 | -28.8% |
| 大内容 / 4 目标 Mixed | 311429→225391 | -27.6% |
| 大内容 / 4 目标全 NoChange | 174573→174573 | 不变 |

耗时不作全面提速结论：普通 GC 下大内容四目标 Changed 的两组中位数分别
245.74→187.82、251.49→168.29 微秒，但小内容 16 条重复目标分别
169.13→182.97、177.91→183.50 微秒，保留这两次变慢记录及潜在回退风险。
初版使用自适应迭代，不能把不同 GC/时序下的小时间差直接归为噪声。

另用五个控制场景、固定 128 次迭代、预留无 GC 测量窗口，再按旧/新/新/旧
对照；各批测量窗 GC 计数均为 0，区域预留和强制 GC 在测量外。小内容
16 条重复目标为 149.73→137.26、144.59→135.71 微秒，未复现该场景变慢；
大内容四目标每次精确少 129024 字节。但单命令控制两组仍为
8796→8974、8816→10032 ns，不能证明所有输入耗时无回退，首次原因未定位。
普通和受控进程均固定 DOTNET_TieredCompilation=0，不把差异归因于 tier；
仅基准子进程使用这些设置，未更改产品或测试配置。收益结论限定为重复
深克隆和分配减少，真实 UI 延迟、整图吞吐、峰值内存及实际 GC 收益尚未验收。

基准初次构建缺少 using 的错误日志保留，修复后构建无警告/错误。受控报告
原有 CollectionPolicy 误写普通 GC，已仅修正说明字段；原 JSON、实际测量
源码及二进制保留，逐字段证明测量值未变，没有重编或重跑来替换结果。

行为/内存边界：内部入口必须接收未向外暴露的独占候选；若未来把 session
当前图直接传入会破坏失败原子性。当前唯一调用点的首个成功门槛和后续
丢弃语义已核对；跨批次、公开入口和内容 token 的隔离由回归覆盖。没有新增
像素复制或更改渲染算法；本轮仅 Windows/.NET 实测，跨平台、sanitizer、
手工 UI 交互和完整图像性能不在本轮验证范围。

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave19-baseline-build.log`、`refactor-wave19-modules-baseline.trx`、
`refactor-wave19-debug-build.log`、`refactor-wave19-modules.trx`、
`refactor-wave19-related.trx`、`refactor-wave19-final.trx`、
`refactor-wave19-final.log`、`refactor-wave19-final-diagnostic.log`、
`refactor-wave19-final-failures.json`、三份 `*-added-summary.json`、
`refactor-wave19-source-equivalence.json`、`refactor-wave19-test-preservation.json`、
`refactor-wave19-source-metrics.json`、`refactor-wave19-cumulative-metrics.json`、
`refactor-wave19-api-comparison.json`、`refactor-wave19-preview-comparison.json`、
`refactor-wave19-debug-preparation.log`、`refactor-wave19-release-build.log`。
基准完整 16/5 场景的两组字节/耗时表、900 组样本及哈希见
`refactor-wave19-benchmark/summary.md`、`summary.json`、`all-batches.json`、
`comparison-1/2.json`、`comparison-controlled-1/2.json`、`metadata-corrections.json`。
改前 Debug/Release DLL 保存于 `build/cmake/debug-tests/refactor-wave19-baseline/`。

尚未处理：先追踪基准小场景的耗时风险并做真实负载验证，再评估内容编辑
事务的重复克隆；不直接扩大内部入口范围或减少中间 Build。2B 元数据输入
复制继续保留；Inspector 增量刷新、51 项存量失败、Avalonia 初始化/线程波动、
跨平台、sanitizer 和整图/峰值内存验收仍待处理。
本轮五个文件已提交为 `1d53180`：`[refactor][描述：复用批量文字样式候选]`。

## 第二十轮：简化公开 Reducer 路由并收敛性能风险

日期：2026-10-15。改前提交：`1d53180`。
先提交第十九轮，再追踪其耗时风险；最终代码仅改两个公开便利重载的转发。
没有扩大内部候选复用范围，没有修改 ApplyCore、ContentSectionEditService、
Cloner、Builder、模型、UI、原生、图片算法、依赖或构建配置。

设计与取舍：三个公开 Reduce 重载都是必要兼容入口，全部保留签名和默认
传参；改为各自直接进入同一个 ReduceCore，固定 reuseCandidate:false。
原两参入口经三个公开重载再进入核心，三参入口经两个，改后都只经过自身。
最终文件严格等于改前提交加两条 return 变化；从 private ReduceCore 到文件
末尾逐字一致。没有新增策略类、标志、缓存或公共 API。

初版曾尝试移除两个没有校验/状态的字体、字号 private 拆包包装，净减少
28 行。虽然语义回归通过，普通 GC 同进程测量的五个场景均出现变慢信号，
幅度约 1.39%–6.26%，分配没有下降。原因未确定，也没有该候选的独立进程
或相同二进制双 ALC 控制。因此恢复这两个包装及原 switch，不把该候选纳入
最终版本，不据此断言包装就是原因或恢复后已消除所有性能风险。
原始代码核验证据、构建、基准和首次测试日志保留，最终 routing 验证另存。

| 修改文件 | 原因及边界 |
| --- | --- |
| `app/Services/WatermarkEditing/WatermarkOverrideReducer.cs` | 前两个公开 Reduce 直接进入现有核心，保留三个公开签名和防御模式；其余源码不变 |
| `docs/refactoring-progress.md`、`docs/refactoring-roadmap.md` | 记录上轮提交、本轮规模/回归、耗时追踪及尚未解决的风险 |

| 规模与复杂度 | 本轮前 | 本轮后 |
| --- | ---: | ---: |
| 本轮生产文件物理行数 | 2026 | 2026 |
| 字体/字号的 private 包装方法数 | 2 | 2 |
| 公开 Reduce 重载数量 | 3 | 3 |
| 两参 / 三参入口经过的公开 Reduce 重载数，含入口 | 3 / 2 | 1 / 1 |
| 公开 Reduce 重载间的转发边数 | 2 | 0 |
| 字体 / 字号分派进入归约正文前的 private 拆包包装数 | 1 / 1 | 1 / 1 |
| 归约业务判断维护份数 | 1 | 1 |
| if 语句静态数量 | 97 | 97 |
| 按需 Clone 选择位置数 | 2 | 2 |
| 每条 Changed 的 Build / revision 检查位置 | 原位置 | 原位置 |
| 新增分配 / 图像复制 / 持久状态 | 0 / 0 / 0 | 0 / 0 / 0 |
| 修改或删除的测试 | 0 | 0 |
| 累计固定 45 个生产文件，对比原始 `358906c` | 24440 | 23956 |

本轮生产行数不变，累计生产仍净减少 484 行；没有删除函数或文件，省去
两条重载间跳转。已有回归覆盖公开归约隔离和初始 Clone 异常，本轮没有
修改、删除或新增测试。层次统计描述源码路由；JIT 可能已内联旧入口，不能
据此宣称运行时加速，也不以没有减少行数为由扩大修改。

验证：

- BatchEdit、ReducerOwnership、PropertyEditPipeline 三模块改前/改后均
  158/158。TypographyBatchEditor、ContentToolbarBatchIntegration、
  EffectiveTemplateBuilder 三组相关测试 123/123，这两组改后是初版候选结果。
  收窄后的最终版本重新构建，六组相关测试合并 281/281。
- 初版候选全量 1789 项：1433 通过、356 失败。相对第十九轮多出 305 项，
  移除 0；失败名称与第十七轮首次 356 项完全相同。额外 305 项含 241 项
  重复 Setup、64 项跨线程访问，其中 287 项由类型初始化异常包装；原 51 项
  中也有部分此次呈初始化错误，不能宣称其错误细节相同。集合重现支持既有
  波动模式，不证明本轮变更或初始化的因果。首次记录未覆盖或丢弃。
- 最终 routing 全量 1789 项：1738 通过、51 失败、0 跳过，无超时/中止；
  失败名称与第十九轮完全相同，无新增或消失。它使用收窄后的新程序集，
  不冒称为初版同一程序集的复测。初版、最终版各运行一次全量，均保留，
  没有修改测试初始化、并行、排除规则或预期。
- 初版及最终版本的 Debug 测试准备和 Release 产品构建均成功，保留 NU1900 漏洞索引不可达
  警告，未调整依赖、审计或环境。没有构建错误。
- 最终公共 API 466 个导出类型、7166 条公开/受保护签名相同，无增删；
  六张重新生成的 Debug 预览 PNG 的 SHA-256 相同。原生源码未变，本轮
  未重新执行原生全量；第十八轮 20/20 是此前实测。
- 独立只读复核无阻断项。逐字核验生产差异仅两处公开路由、两处分派和
  两个 private 包装移除的结论只适用于初版候选；最终核验严格只有两条
  return 变化，整个核心至文件末尾保持。所有测试、公共模型和原生源码未变。
- 补充比较最终/改前 Release 的 Reducer、PropertyEditService 及其嵌套类型：
  138 个方法/构造器中 136 个原始 IL 相同，仅两个公开便利重载改变；解码
  确认直接调用 Core 并传 false。全部方法的局部变量、异常处理、MaxStack、
  token 和实现标志保持，未做 token 归一化。检查器没有调用产品方法；
  这是编译证据，不是机器码、JIT 或性能相同的证明。

行为/内存风险：公开参数检查、异常类型/消息及业务触发顺序保持；调试堆栈
可能少公开转发帧，不保证堆栈文本逐字相同。内部 owned 入口仍只在原条件使用，
未削弱批次失败原子性或跨批次隔离。不据本轮无像素代码变化替代整图性能、
峰值内存、手工 UI 或跨平台验收。

耗时追踪使用前第十九轮和第十九轮保存的 Release DLL，在同进程分离 ALC
加载相同强类型 runner，测量区间只循环 Action 调用真实 ApplyBatch；不把
反射、注册表、输入构造、JSON/hash 验证和输出隔离断言计入。五个场景为
单 Changed、四目标 Changed、16 条重复目标、16 条全 NoChange、大内容四目标。
预注册八对交替顺序，固定工作量；按较快校准选定一次迭代数，不随版本调整。
使用普通 GC，强制 GC 在测量外，记录各代次数与线程分配，不使用无 GC
窗口替代真实性能。DOTNET_TieredCompilation=0 只用于基准进程。
六份完整报告共 320 个测量窗口，候选输出/输入隔离、固定工作量、runner/
host 及应用 hash 均已核对。以下中位数为微秒，最后一列只属于未采用的初版：

| 场景 | 第十九轮前→第十九轮，同进程 | 独立进程第一对 | 独立进程第二对 | 第十九轮→第二十轮初版，同进程 |
| --- | ---: | ---: | ---: | ---: |
| 单 Changed | 28.515→29.696 | 14.723→14.706 | 15.803→15.356 | 28.925→30.341 |
| 四目标 Changed | 116.663→117.038 | 116.299→111.787 | 117.217→111.379 | 111.431→116.454 |
| 16 条重复目标 | 461.192→456.441 | 460.180→436.921 | 462.910→433.719 | 435.907→454.306 |
| 16 条全 NoChange | 46.128→49.217 | 46.310→45.802 | 47.004→46.265 | 45.870→48.741 |
| 大内容四目标 Changed | 438.379→398.909 | 440.682→399.788 | 441.000→389.462 | 391.467→396.889 |

第十九轮的重复目标回退未在本次三个较长普通 GC 对照中稳定复现，分配收益
仍在；这不抹去此前变慢记录，也不证明所有场景或真实 UI 延迟都改善。
本次单命令和全 NoChange 的同进程控制较慢，而独立进程方向不同；固定的
ALC 加载顺序、共享 GC 堆携带效应和时间阶段漂移均未充分隔离。单命令
原始窗口范围约 8.85–31.00 微秒，没有每窗温度、频率及系统负载记录，
不能定位约三倍漂移的原因。0.5 秒只是校准目标，实际部分窗口约 1.5 秒。

初版候选五项较慢是保守收窄范围的依据，不能归因为删除包装，也不能用
源码恢复代替最终性能证明。最终 routing 未做新的耗时基准，收益只限于
公开路由简化；最终私有批处理路径保留源码并补充编译核验。
原始报告的 StartedUtc 在测量结束附近赋值，实际是生成时刻误名，原数据
保留，不用它推断测量起点或环境因果。旧 summary.json/md 是中途汇总，
不作为完整结论；完整汇总已从六份原始报告生成 complete-summary.json/md，
不覆盖中途记录。该汇总明确初版候选与最终 routing 的不同来源和范围。

证据位于 `build/cmake/debug-tests/test-results/`：
`refactor-wave20-modules-baseline.trx`、`refactor-wave20-debug-build.log`、
`refactor-wave20-modules.trx`、`refactor-wave20-related.trx`、
`refactor-wave20-debug-preparation.log`、`refactor-wave20-release-build.log`、
`refactor-wave20-final.trx`、`refactor-wave20-final.log`、
`refactor-wave20-routing-debug-build.log`、`refactor-wave20-routing-modules.trx`、
`refactor-wave20-routing-debug-preparation.log`、`refactor-wave20-routing-release-build.log`、
`refactor-wave20-routing-source-equivalence.json`、`refactor-wave20-routing-source-metrics.json`、
`refactor-wave20-routing-cumulative-metrics.json`、`refactor-wave20-routing-api-comparison.json`、
`refactor-wave20-routing-preview-comparison.json`、`refactor-wave20-routing-final.trx`、
`refactor-wave20-routing-final.log`、`refactor-wave20-routing-final-diagnostic.log`、
`refactor-wave20-routing-final-failures.json`、`refactor-wave20-routing-il/comparison.json`。
完整基准见子目录 `refactor-wave20-benchmark/` 的 `protocol.json`、`paired.json`、
`old-1/2.json`、`new-1/2.json`、`wave19-wave20-paired.json`、
`complete-summary.json`、`complete-summary.md`，中途汇总和初版原始证据继续保留。
改前 Debug/Release DLL 保存于 `build/cmake/debug-tests/refactor-wave20-baseline/`。

尚未处理：内容编辑的候选复用仍未实施。只读评估显示初始 Clone 必须保留；
DefaultSeparator 会连续物化/清理多个槽，异常可能发生在部分写入后，需独立
验证整体丢弃语义，不能直接扩展文字样式入口。后续若进入内容事务，先测量
并从 Enabled 最小分支评估，再考虑 Source、DefaultSeparator。
耗时原因与真实负载验收仍未完成，删除私有拆包包装的候选未采用。
2B 元数据输入复制、Inspector 增量刷新、51 项存量失败、Avalonia 初始化/
线程波动、跨平台、sanitizer 和整图/峰值内存验收继续待处理。
本轮三个文件已提交为 `f27d0f1`：`[refactor][描述：简化归约器公开重载转发]`。


## 第二十一轮：共享配置比较与水印重置的载荷判断

日期：2026-10-15。改前提交：`f27d0f1`。

设计：比较器和重置服务对 InfoBar、普通项、组合叶的载荷存在性规则相同，
用一个 internal 静态辅助类集中维护。两个服务仍分别负责配置比较和重置，
不新增接口、策略标志、缓存或中间数据结构。内容编辑和 Reducer 的判断
范围不同，保留各自实现；尤其 Reducer 的普通项规则不包含 ConnectorText，
不能直接换成完整载荷判断。

| 修改文件 | 原因 |
| --- | --- |
| `app/Services/WatermarkEditing/RuntimeTemplateOverridePayload.cs` | 新增三个内部共享判断，集中维护完整载荷规则；显式 false、0 和空字符串仍是载荷 |
| `app/Services/WatermarkEditing/RuntimeTemplateOverridesComparer.cs` | 删除三份私有判断，直接将共享静态方法传给现有比较流程 |
| `app/Services/WatermarkEditing/WatermarkResetService.cs` | 删除相同三份私有判断，继续使用原有重置、克隆和候选校验流程 |
| `docs/refactoring-progress.md`、`docs/refactoring-roadmap.md` | 更新上轮提交及本轮验证、收益和剩余任务 |

| 规模与复杂度 | 改前 | 改后 |
| --- | ---: | ---: |
| 比较器行数 | 176 | 141 |
| 重置服务行数 | 138 | 103 |
| 共享辅助类行数 | 0 | 41 |
| 本轮生产文件总行数 | 314 | 285 |
| 两服务的载荷判断方法总数 | 6 | 3 |
| 每类存在性规则的维护位置 | 2 | 1 |

生产净减少 29 行，未新增或删除测试，也未删除文件。共享类是项目源码，
将随后续提交保存；本轮 build 下仅保留正常构建、测试日志和 TRX，未增加
临时验证程序。上述行数包含新增辅助类，不把忽略目录中的文件计入收益。

行为与风险：保留 null 对象过滤及 DefaultSeparator → Items.Any → Leaves.Any
短路顺序，不把异常的 null 子集合归一为空集合。Reset 的少量属性求值顺序
统一为比较器顺序；相关模型均为 sealed 自动属性，读取没有验证或用户回调。
公开签名、格式、UI、平台分支及失败原子性保持。没有新增集合、克隆或图像
数据复制，不宣称本轮带来运行时加速；未重新执行整图性能、峰值内存或跨平台验收。

验证：

- 改前比较器/重置模块 34/34；改后同两模块 34/34。
- 加上会话、用户模板持久化、合成粗体、退出确认，相关测试 62 项：58 通过、
  4 失败；4 项均在第二十轮全量失败清单中，错误为 Blurry 背景不被当前能力允许，
  未调整测试预期、并行、初始化或排除规则。
- Debug 测试构建、Release 应用构建成功；Debug 保留已有 NU1900 漏洞索引不可达警告。
- 全量托管 1789 项：1738 通过、51 失败、0 跳过；失败名称与第二十轮完全一致，无新增或消失。
- 独立只读审查通过：共享字段集合、null/短路语义、内部可见性和模块职责符合设计。
  原生、模型、UI、文件格式和构建配置未改，不将历史原生测试结果算作本轮实测。

可复现测试命令（在已配置的 Windows x64 debug-tests 构建目录基础上）：
`dotnet test tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj --no-restore --configuration Debug --artifacts-path build/cmake/debug-tests/dotnet -p:PlatformTarget=x64 -p:DefaultAppHostRuntimeIdentifier=win-x64 /nr:false /maxcpucount:2`。
局部测试追加 `--filter 'FullyQualifiedName~RuntimeTemplateOverridesComparerTests|FullyQualifiedName~WatermarkResetTests'`。
本轮本地结果为 `build/cmake/debug-tests/test-results/refactor-wave21-baseline.trx`、
`refactor-wave21-related.trx`、`refactor-wave21-related.log`、`refactor-wave21-release.log`、
`refactor-wave21-full.trx` 和 `refactor-wave21-full.log`。这些本地产物不纳入 Git，
长期回归仍由仓库现有测试承担。

尚未处理：原生编码器/颜色处理的像素存储校验重复可作为下一候选，需先确认
有效尺寸、padding、空缓冲和移动后状态的语义；不能合并处理顺序不同的两种缩放。
内容事务候选复用、元数据输入复制、Inspector 刷新、51 项存量失败、Avalonia
初始化/线程波动，以及跨平台、sanitizer、整图性能/峰值内存验收继续待处理。
本轮五个文件与滑动条单项复位功能统一提交，以上验证保留为本轮历史记录。


## Inspector 刷新阶段：完成范围内开发，独立提交

日期：2026-10-15。HEAD 为 `f27d0f1`，第二十一轮载荷规则修改仍在工作区，
本阶段仅独立提交 Inspector 差异，不混合该主题，也不整理历史提交。

已完成刷新触发图与逐项取舍，详见 [Inspector 刷新阶段评审资料](inspector-refresh-review.md)。
保留所有 Configure、选择回调、通知和输入取消/对象生命周期；不按 PreviewImpact
或引用相等跳过重配，不抑制配置中途回调。本阶段对这些候选给出保留结论，
不再追加 Inspector 优化轮次。

- `ContentSectionEditorViewModel.cs`：SelectedSlots 直接过滤后物化，省去完整
  未过滤数组；IsSeparatorEditable 在单个无通知 getter 内复用一次选中快照，
  保留先全部可见再全部可编辑的短路。无持久缓存，不跨通知复用旧快照。
- `TypographyEditorViewModel.cs`：多选配置复用本次已算出的三类共享能力，
  字号/颜色不重复计算；保留无有效字号交集时的 Fixed 派生及全部配置顺序。
- 新增 `ContentInspectorRefreshContractTests.cs`：7 项选择、草稿/弹窗、对象身份、
  零通知/零提交和能力门控回归；未修改、删除既有测试或调整预期/配置。
- 两个生产文件 2981→2986 行（增加 5 行）；SelectedSlots 的 ToArray 调用
  2→1；可见选择的可编辑性 getter 内 ToArray 调用 4→1；字号/颜色均存在时
  SharedCapability 5→3。描述重复工作，未测运行耗时，不宣称整图提速。

本次实测：新增 7 项在改前/改后均通过；九组相关测试改前 237 通过、4 失败，
改后加新增共 244 通过、4 失败，失败名称相同。全量 1796 项：1745 通过、
51 失败、0 跳过，失败名称与第二十一轮完全相同。Debug 测试构建和 Release
应用构建通过；独立审查无阻断项。日志/TRX 为 build 下正常产物，无临时验证程序。

本次只交付固定范围的开发和自动回归。四项相关存量失败仍涉及会话数据及
Slider 跨线程；未完成真实桌面焦点、弹窗定位与指针捕获人工验收，不能声称
Inspector 全部交互已验收通过。这些限制及其余 51 项失败、跨平台、sanitizer、
整图性能/峰值内存进入统一收尾清单，不再以新精简候选替代收尾。
历史六个相关提交及真正相邻的两组已列于评审资料；未执行 squash/rebase。
用户已要求将本次 Inspector 差异独立提交，历史不合并；随后开始统一收尾。


## 统一收尾：本机自动验收通过

日期：2026-10-15。Inspector 已按用户要求独立提交为 `5c6a536`，没有合并或
改写历史。第二十一轮载荷判断的三个生产文件仍留在工作区，未混入该提交。

本轮只维护测试和线程基础设施，不改生产行为、模板、字体资源、格式或原生
处理路径。原 51 项失败逐项核对后，50 项属于重构前已发布产品合同与旧断言/
夹具冲突，1 项属于 UI 绑定释放跨线程。按功能提交和当前文档维护精确合同，
保留所有有效用例及核心断言；三态隔离仅扩充明确的测试能力副本，不放宽真实
classic 的 White/Black 限制，并增加贯通 EditService 的拒绝 Blurry 负向回归。

线程宿主在发现前启动统一 owner，完整 UI 委托包含控件创建、绑定、断言和
释放；不关闭并行、不吞初始化/线程错误、不切换绘图平台或关闭计时器。
19 个测试文件 5200→5380 行；Fact 145→149，Theory 23、InlineData 102 均
保持。新增三项线程回归和一项真实资源负向回归，没有新增产品功能。

验证：线程/控件 44/44、全部受影响及相关模块 317/317、补强 Background
9/9；首次全量 1799/1799，加入负向用例后的最终全量 1800/1800、0 跳过。
原生 Debug 20/20，Windows MSVC ASan 独立构建与回归 20/20；Debug 测试
构建及 Release 完整产品组装通过。API 466 类型/7166 签名无增删，六张最终
Release PNG 与既有 Debug 基线 SHA-256 相同，模板/字体资源字节不变。

详细的 51 项根因分组、19 个测试文件原因、独立合同来源、复现命令及证据
限制见 [统一收尾报告](refactoring-closeout.md)。Linux/macOS、桌面人工交互、
其他 sanitizer 及可比整图性能/峰值内存仍未验证；不因 Windows 全绿宣称
全面验收。本轮收尾按用户要求独立提交；第二十一轮载荷修改另留，不再追加精简候选。
