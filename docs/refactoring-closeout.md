# 渐进式重构统一收尾报告

日期：2026-10-15。Inspector 已独立提交为 `5c6a536`，没有合并或改写历史。
本轮冻结精简范围，只处理存量失败和验收，不再追加优化候选。

本轮收尾只修改测试基础设施与测试合同，生产模板、字体资源、格式、UI 和原生处理路径不变。
工作区另有第二十一轮载荷判断的三个生产文件尚未提交，属于此前主题，不算本轮生产修改。
以下验证在包含这些既有改动的完整工作树上执行。

## 原 51 项失败的根因与处理

| 根因 | 原失败数 | 独立依据及处理 |
|---|---:|---|
| 几何、布局预设的历史断言 | 22 | `f8a5e7a` 与现行 `docs/template.md` 规定 classic 为 3%/10%、bury 为 4%/12%、card 为 3%/8% longEdge；按固定输入独立计算精确像素，保留真实预设及全部矩形/ABI检查 |
| 字体清单、默认值和样式夹具 | 16 | `f8a5e7a` 加入 Tangerine；`08cd36e` 以 PingFang semibold 取代 medium；`c93442d` 将 classic/bury 默认族改为 Montserrat。维护精确清单与继承断言；单字面 Italianno 用于纯合成样式门控 |
| classic 背景能力的旧假设 | 9 | `f8a5e7a` 已将真实 classic 限定为 White/Black；真实资源测试验证此限制，需要第三状态的保存/恢复场景使用明确允许 Blurry 的独立夹具 |
| 格式和边框 capability 默认值 | 3 | 当前 classic 为格式 v6、边框 3%；维护对应合同检查，保留其他 v5 兼容覆盖 |
| Avalonia 绑定释放线程 | 1 | Slider 的业务断言之后，using 释放进入 ValueStore.VerifyAccess 失败；完整控件生命周期改在所属 UI 线程执行 |
| 合计 | 51 | 没有通过恢复旧生产预设、添加无效字体别名、删用例、放宽断言或吞异常取得通过 |

依据是重构前的功能提交、现有资源和文档，不是将本轮运行输出直接写成期望。
`git diff 08cd36e..5c6a536 -- templates assets/fonts` 为空；当前模板/字体资源与精简起点 `358906c` 也无差异。
Card 的三项字体失败计入字体组，不重复计入几何组。
Bury 四个尺寸场景继续测试真实预设，分别校验两套完整矩形，未用被测计算器生成期望。

## 修改文件及原因

测试路径均相对 `tests/Parergon.TemplateContractTests/`。

| 文件 | 必要修改与保留边界 |
|---|---|
| `TemplateGeometryResolverTests.cs` | classic 3% 边框对应的精确画布、照片、四边和 overlay；保留方向、零值和取整场景 |
| `CardFrameTests.cs` | 3%/8% 几何、70 逻辑图形高度、30pt 字号、SourceHan Bold；补 SC 成员/Bold 实例精确索引 |
| `BuryFrameTests.cs` | 四组输入分别验证 classic 3%/10% 与 bury 4%/12%，不再错误要求两套预设完全相同 |
| `NativeRenderRequestBuilderTests.cs` | classic 几何偏移和自动前景标记；ABI、资源、顺序、尺寸断言及原有效背景映射不变 |
| `FontAssetIntegrationTests.cs` | 固定验证 51 face、15 文件、9 家族；补 Tangerine 两字重和 PingFang semibold 的完整映射 |
| `TemplateFontInheritanceTests.cs`、`TypographyTests.cs` | Montserrat 默认值与 SourceHan 非默认编辑值，保留 Committed、内容保留、保存及稀疏重置要求 |
| `TypographyToolbarTests.cs` | 用单字面 Italianno 测 synthetic 门控，继续要求 Editable 2 次/Fixed 0 次提交，并补合成状态断言 |
| `InfoBarPlanBuilderTests.cs` | 默认连接符按当前 InfoBar 的 Montserrat 字体测量 |
| `BackgroundPropertyTests.cs` | 真实 classic 只允许 White/Black；新增 EditService 拒绝 Blurry、不暴露候选且不改输入的负向回归 |
| `SpacingEditorViewModelTests.cs`、`CapabilityTests.cs` | 真实默认值、允许模式和格式 v6；其余能力、范围和 UI 检查保持 |
| `TemplateSessionIntegrationTests.cs` | 仅两例三态隔离场景扩充能力副本；保持会话、草稿及选择隔离断言 |
| `UserTemplatePersistenceIntegrationTests.cs` | 显式声明允许 Blurry 的夹具，保留保存失败、异步写入和恢复的全部断言 |
| `TemplateBrowserTests.cs` | 仅对应夹具临时目录副本允许三态；真实 sidecar 不变，兄弟条目/目录/选择检查保留 |
| `AvaloniaTestRuntime.cs` | 专属 UI 线程运行原有真实平台 builder 和消息泵，初始化、退出与异常通过任务传递 |
| `SliderValueEditorTests.cs` | 四项 UI 测试整体派发，包括创建、绑定、交互、断言及释放；原断言不变 |
| `AvaloniaTestStartup.cs`（新增） | xUnit v3 startup 在发现前建立 dispatcher owner，结束时等待退出；不关闭并行 |
| `AvaloniaTestRuntimeTests.cs`（新增） | 并发初始化、异步续体回到 owner、异常原样传播三项回归 |

本报告及进度/路线图记录结果，不增加产品功能。此前首次错误线程初始化失败后，
其他静态构造再次 Setup 形成级联；统一前置 owner 解决这个机制，不捕获错误假装成功。
官方 HeadlessUnitTestSession 会强制切换窗口平台（[Avalonia 12.1 源码](https://raw.githubusercontent.com/AvaloniaUI/Avalonia/12.1.0/src/Headless/Avalonia.Headless/HeadlessUnitTestSession.cs)），
本轮沿用 `Program.BuildAvaloniaApp()` 的真实平台、字体和绘图配置，没有关闭 timer、跳过 VerifyAccess 或调整测试并行。

## 规模与验证结果

| 指标 | 改前 | 改后 |
|---|---:|---:|
| 本轮收尾生产文件修改 | 0 | 0 |
| 本轮测试文件 | 17 份既有 | 19，含新增 |
| 相同文件集合的测试物理行数 | 5200 | 5380 |
| Fact 声明 | 145 | 149 |
| Theory 声明 | 23 | 23 |
| InlineData | 102 | 102 |
| 全量托管用例 | 1796 | 1800 |
| 失败 | 51 | 0 |

测试净增加 180 行，新增四例为三项线程基础设施回归和一项真实 classic 的拒绝回归。
没有删除有效用例、减少 Theory 数据或新增跳过规则；Bury 和格式测试更名反映现行合同。
新的线程和同步状态只存在于测试宿主，不进入产品。

| 验证 | 本次实测 |
|---|---|
| Slider + runtime | 44/44 |
| 全部受影响组及 timer/content/preview/worker-renderer 相关模块 | 317/317 |
| 增加真实 classic 负向合同后的 Background 模块 | 9/9 |
| 首次全量（负向回归加入前） | 1799/1799，0 跳过 |
| 最终全量（加入后，新程序集） | 1800/1800，0 跳过；原 51 项均通过 |
| Debug 测试构建 | 成功；保留 NU1900 漏洞索引不可达警告 |
| Release 完整产品构建/组装 | 成功，重新生成六张预览；保留环境 LIB 路径警告，无构建错误 |
| 原生 Debug 全量 | 20/20 |
| Windows MSVC AddressSanitizer | 独立 RelWithDebInfo 构建成功，20/20 原生组通过，无 ASan 错误 |
| 托管公共 API | 与第二十轮保存的 Release 程序集比较：466 个导出类型、7166 条签名，增删均 0 |
| 六张最终 Release 预览 | 与第二十轮保存的 Debug PNG SHA-256 逐张相同 |
| 模板/字体资产及格式数据 | 对比 `358906c` 字节无改动 |
| 独立审查 / 差异检查 | 测试合同与线程修改均无阻断项；git diff --check 通过 |

API 检查限于签名元数据，不覆盖全部自定义属性或完整跨语言行为。
固定预览样本不代替全部输入的视觉/性能验收。ASan 是 Windows/MSVC 本次运行，
不冒称 Linux/macOS、UBSan、TSan 或泄漏检测全部完成。

主要复现命令：

```powershell
dotnet test tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj --no-restore --configuration Debug --artifacts-path build/cmake/debug-tests/dotnet -p:PlatformTarget=x64 -p:DefaultAppHostRuntimeIdentifier=win-x64 /nr:false /maxcpucount:2
ctest --test-dir build/cmake/debug-tests --build-config Debug --output-on-failure -E parergon_managed_contracts -j 2
cmake --build build/cmake/release --config Release --target parergon -- /nr:false /maxcpucount:2
```

ASan 使用独立目录 `build/cmake/closeout-asan`，配置源为 `native`、VS2022 x64、
`BUILD_TESTING=ON`、`CMAKE_CONFIGURATION_TYPES=RelWithDebInfo`；C/CXX flags 为
`/fsanitize=address /Zi`（CXX 另加 `/EHsc`），EXE/SHARED linker flags 为
`/INCREMENTAL:NO /DEBUG`。构建 `parergon_native_tests` 和 `parergon_native`，
在该构建目录的 `watermark_core/` 下执行 CTest RelWithDebInfo，进程 PATH 包含已安装的 MSVC x64 ASan runtime。
原有 Debug/Release 配置不变，MSVC 忽略增量链接的 ASan 警告保留。

本地结果在 `build/cmake/debug-tests/test-results/closeout-*`，不随 Git 保存；
本报告、测试和线程宿主代码可入库。原失败记录、首次 1799 全绿及最终 1800 全绿均保留，
没有覆盖日志或把修改后的程序集结果冒充同一程序集复测。

## 已冻结或未验证的项目

- Inspector 整组跳过 Configure、回调合并、跨通知缓存：已评估决定保留，不再追加优化轮次，理由见 `inspector-refresh-review.md`。
- 内容事务扩大候选复用、元数据后端省复制、其他原生小工具合并：不在本阶段继续实施，保留隔离/兼容边界。
- Linux/macOS：本机没有可运行发行版/工具链，WSL 无注册发行版，未安装或启动其他系统。测试宿主使用真实桌面平台，macOS 线程模型、Linux 无显示环境、IDE 同进程多轮发现/执行均未实测，不能以 Windows 结果确认。
- 桌面焦点/光标、弹窗定位、指针捕获/拖动：未做人工验收，控件绑定和 VM 状态检查不等同于桌面手测。
- 整图吞吐量与峰值内存的原始版本对比：最终可比基线尚未建立。此前局部分配/耗时报告不作整图性能证明；本轮未改生产处理路径或增加图像复制。

本机自动验收通过；上述平台、交互和性能限制仍明确未验证，不写成整个项目全面验收完成。
统一收尾修改按用户要求整理为本次独立提交；Inspector 历史保持不变，第二十一轮载荷修改继续留在工作区。
