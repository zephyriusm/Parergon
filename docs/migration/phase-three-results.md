# 第三阶段：解除旧 MainViewModel 依赖

实施日期：2026-11-02，Windows x64。阶段二已先整理为提交 `dd9706614074625742465a6dc4bd3b8677ee4617`。本阶段依据[迁移计划](../legacy-retirement-plan.md)及[UI/会话清单](ui-session-inventory.md)实施；第一阶段清单保留原调查事实，本文记录实际承接和退出范围。

## 1. 会话与唯一生产入口

```text
App / DI
  -> WorkspaceViewModel
     -> GalleryWorkspaceViewModel
        -> GalleryPhotoSessionViewModel
           -> Images / ImageDataViewModel / OutputEditorViewModel
           -> 现有图像、元数据、视口、缩略图、配置与本地化服务
        -> 新版模板库 / GalleryInstanceService / IGalleryTemplateRenderService
     -> StudioWorkspaceViewModel

MainWindow -> GalleryView（DataContext = GalleryWorkspaceViewModel）
  -> Session.*：照片、EXIF、视口、输出与状态
  -> Gallery：库选择、候选预览、实例字段、应用与撤销
```

`GalleryPhotoSessionViewModel` 从旧宿主提取仍在使用的照片职责，分为主类、Photos、Preview、Presentation、Export 五个 partial。继续复用原服务和既有 ImageData / OutputEditor，不重新实现图像探测、EXIF、缓存或导出渲染。导出通过单一协调回调进入 Gallery，新会话不持有反向 Gallery 属性，不以模板版本或是否绑定工作区选择引擎。

源图加载、当前照片切换、勾选与全选、胶片带可见兴趣、缩放与平移、语言与型号符号配置、输出设置、进度和取消均由新会话承接。原始照片版本和已加载源图继续复用。释放时取消加载、导入、导出和缩略图兴趣，解绑订阅并释放照片及位图；导出不响应取消时，迟到进度、结果和异常也不能重写已释放会话。

`ImageItemViewModel` 只保留 `Models.Templates.Gallery.GalleryWatermarkInstance? WatermarkInstance`；旧实例属性和 `V8WatermarkInstance` 并存状态结束。Gallery 构造、DI、视图、导航与生命周期不再引用旧宿主或 `UsesV8Gallery` / `AttachV8Gallery` 双路桥接。

## 2. 删除前补齐的有效能力

| 原先的迁移阻塞 | 本阶段承接 | 验证要点 |
| --- | --- | --- |
| G01 复杂文字 | 共用 typed 属性树编辑 segments、metadata formatter、prefix/suffix、separator 与顺序 | 捕获修改后的语义值，原快照不变；没有把完整 JSON 暴露为输入框 |
| G02 同照片多目标 | 选择源字段及同属性目标，将源值作为一次候选事务应用到全部捕获目标 | 真实字体值、目标身份、单次修订；完整物化定义只有目标字段变化；范围不兼容整批拒绝 |
| G03 字体、样式与颜色 | 复用 Studio 的属性 schema、编辑 VM 和递归 View；支持字体族、weight、slant、回退族列表、Foreground 等固定能力类型 | missing / inherit / explicit、整数、范围、允许值、readonly / hidden；真实 TextBox / ComboBox 双向绑定 |
| G04 已发布布局值 | AxisSize、Insets、背景/描边和 Overlay 等记录、枚举与联合值使用同一 typed 树 | 13 类值执行实际修改后捕获；目标和能力验证继续由既有服务执行 |
| G05 Reset | 单字段、Inspector 分组和整实例清除对应覆盖，恢复固定 snapshot | 保留 instanceId、snapshot、source；不重新 Apply 或读取库；无关待提交输入继续保留 |
| G06 生命周期 | 保留阶段二关闭政策，新会话独立取消和释放 | 切照片、刷新、关闭及迟到异步结果不污染当前状态 |

这里的 G01–G06 对应 UI 清单的分项，与总计划 G1–G6 的编号范围不同。结构换边、整体背景/框边、照片圆角仍由 Studio 编辑，旧整体 shadow 算法按既定新契约退役；没有新增 Gallery schema 或复合布局算法。

`PropertyValueEditorView` 从 Studio 已有递归模板提取，两个工作区共用控件和错误边框。Gallery 字段缓冲与 Studio 定义会话各自独立，共用控件不改变编辑所有权。批量提交或 Reset 重建字段时恢复未受影响的缓冲，包括实际下拉框的选中值；在验证期间再次编辑目标输入时拒绝提交旧候选。

字体回退提示读取成功预览的实际 Native 计划，使用已经解析的字体 face、像素字号、合成样式与明确回退队列，不根据未应用输入猜测。切照片、刷新和释放时取消旧任务并检查代次；即使服务忽略取消，旧结果也不能覆盖当前提示。

## 3. 精确文件与测试处置

第一阶段动作表中 `phase=3 / scope=ui-session` 的 **24 个源文件**全部删除：MainViewModel 三个 partial，以及旧浏览器和属性编辑 VM 的 21 个文件。没有整目录删除，没有将旧宿主复制到测试或新命名空间继续使用。精确路径见 [file-actions.csv](file-actions.csv)，本轮实际删除集合记录于本机 `build/legacy-retirement-phase3/static-checks.json`。

测试处置见[本轮逐方法清单](phase-three-test-disposition.csv)：

- 15 份仅装配旧 UI 的专属文件退出，共 133 个旧 Fact / Theory 声明；旧控件对象身份、弹层和旧模板持久化入口不再作为新产品合同。
- 34 份迁移或混合文件保留 221 个声明。原方法和承接方法逐项对照，不按文件名将旧领域回归一起删除。
- ContentEditing、Typography、SliderPropertyReset、GalleryContentReset、ContentDraftSession 五份混合文件保留 `21 + 4 + 4 + 2 + 1 = 32` 个领域声明，改为直接构造领域对象；克隆、默认值、异常和无副作用断言继续执行。
- 新增字段、事务、字体提示、共享照片行为及架构测试。两个显式性能入口改走实际 v8 产品渲染链，原 Native 分层测量保留。没有以排除编译或跳过测试掩盖旧宿主引用。

上述是源码声明数，Theory 会展开多个运行用例，不能与 XML 测试数混用。CSV 的 `retired_or_renamed_declarations` 也包含保留行为的重命名，不全是行为删除。

## 4. 验证与可复现记录

最终执行结果及本机报告 SHA-256 见 [phase-three-summary.json](phase-three-summary.json)。报告位于 Git 忽略的 `build/legacy-retirement-phase3/`；源码清单以阶段二提交为基线记录文件及 SHA-256。完整托管扫描、最后修正后的重点回归和既有失败的独立基线复现分别记录，不重复计为同一通过总数。

| 检查 | 结果 | 本机报告 |
| --- | --- | --- |
| 完整 Debug 构建 | 最后修正后通过，退出码 0；CMake 宿主环境保留 2 条 CS1668（LIB 中不存在的搜索路径） | full-build.log、app-build-complete.log |
| 托管测试构建 | 最后修正后通过，0 错误、2 条 NU1900（漏洞审计源网络不可用） | tests-build-complete.log |
| 首轮重点行为回归 | 70 项全部通过；后续新增控件恢复及复杂字段回归单独重跑，不与完整扫描累加 | focus-final-results.xml |
| 完整托管扫描 | 2680 项：2617 通过、59 失败、1 跳过、3 个显式基准未运行、0 错误；840.900 s | full-results.xml |
| 失败独立基线复现 | 从 dd97066 导出的旧源码构建执行 168 项：112 通过、56 失败；其中 55 项与本轮同名失败的消息完全相同，另 1 项旧 UI 测试已退役 | baseline-repro/failure-comparison.json、两份 dd97066 XML |
| 删除、依赖、本地化及 XAML | 11 项静态检查通过 | static-checks.json |
| 最后修正后的重点回归 | **76 项全部通过，0 失败、0 跳过、0 未运行、0 错误；3.962 s** | focus-complete-results.xml |

完整扫描没有全绿。59 项中，55 项已在阶段二独立快照逐用例复现，涉及旧 Logo 数量/选择/尺寸、历史模板布局/字体及旧缩略图夹具的既有断言；没有通过改旧领域算法、删掉失败用例或调整其预期值消除记录。这些失败留给旧执行链与历史测试退役阶段逐项处理。其余 4 项来自原来“复杂字段不支持”的测试前提：3 个缺失值用例及 1 个 Inspector 分组用例，现已迁移为 typed 编辑、明确指定、提交、Reset 和权限保护的更强验证。

最后 review 另修复了缓冲恢复时 SelectedMetadata / SelectedAsset / SelectedFontFamily 的通知缺口，新增真实 ComboBox 回归；批量事务测试补强目标值 32du / 700 及完整物化定义比较。首轮 70 项和完整扫描发生在这些最后修正之前，最终结果单列，不把旧扫描描述为最终代码全套通过。初轮测试中使用默认 JSON 序列化比较 DesignLength 的测试问题也已改为既有 TemplateDocumentSerializer.Options，保留原诊断日志。

最终 76 项覆盖字段类型及真实控件、批量原子事务、分组/整体 Reset、复杂缺失值、Inspector 权限与缓冲、旧类型退出程序集、新会话所有权、字体提示取消及关闭/导航。完整扫描中本阶段相关的 4 项失败已逐一映射到最终通过的用例；其余 55 项既有失败的源记录保留，不把两轮结果拼接为一次全绿扫描。

布局检查使用真实控件离屏渲染的 12 张中英文 Gallery、候选预览及 Studio 截图，覆盖 1280×800 和 980×620。新 Inspector 增加重置与批量入口，内容在侧栏内滚动；窗口导航、三栏、预览、胶片带和底部操作保持在窗口内。截图不代替桌面指针、焦点或跨平台实机验收。

复测从仓库根目录执行，需使用已有实拍集、随包 ExifTool 和匹配 Native DLL：

```powershell
cmake --build --preset debug --target parergon
dotnet build tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj --no-restore --nologo -v:minimal
Copy-Item -LiteralPath build/debug/watermark_renderer.dll,build/debug/watermark_text_measurement.dll -Destination build/bin/Parergon.TemplateContractTests/debug

$phase3Args = @(
    'build/bin/Parergon.TemplateContractTests/debug/Parergon.TemplateContractTests.dll',
    '-noLogo', '-parallel', 'none', '-xml', 'build/legacy-retirement-phase3/focus-complete-results.xml'
)
$phase3Summary = Get-Content docs/migration/phase-three-summary.json -Raw | ConvertFrom-Json
foreach ($testClass in $phase3Summary.finalFocusedSuite.classFilters) {
    $phase3Args += @('-class', $testClass)
}
& dotnet @phase3Args

& dotnet build/bin/Parergon.TemplateContractTests/debug/Parergon.TemplateContractTests.dll -noLogo -parallel none -xml build/legacy-retirement-phase3/full-results.xml
```

没有执行 Release / self-contained 发布、安装器或全套 Native / Python 测试；完整发布和桌面验收仍属于第六阶段。

## 5. 完成标准及第四阶段边界

GalleryWorkspaceViewModel 已不再依赖旧宿主；照片对象只保留一套新版模板实例。旧编辑器构造、旧会话缓存和双路转发已退出生产源码及应用程序集；本阶段必保留的有效字段行为有新入口和回归承接。

这不表示所有旧代码已退役。旧 WatermarkTemplate / RuntimeTemplateOverrides 等领域类型、加载器、旧 InfoBar 布局/预览调度、旧 CLI 和部分 DI 注册仍待第四阶段处理；历史资产、夹具和剩余旧领域专属测试随后按第四、五阶段清单收敛。保留共享 Native ABI、图像、几何、颜色和字体服务，不修改 C++ 核心或模板渲染算法。

完整 Gallery 字段撤销/重做、跨照片字段 UI、保持视觉尺寸的 du/pt 换算、项目持久化、全水印开关、输出 PPI 元数据及大图预算等既有待办未纳入本阶段，也未宣称完成。新阶段实施改动尚未提交；用户照片、配置和旧用户模板文件均未清理。
