# 第五阶段：收敛测试、资源与文档

实施日期：2026-11-02 至 2026-11-03。第四阶段已先整理为提交 `7c3de64`（退役旧模板执行链并统一 v8 工具）。本阶段按[六阶段计划](../legacy-retirement-plan.md)收敛当前测试与资源合同；各阶段原始调查和执行报告保留其日期及基线语义，索引见[迁移记录说明](README.md)。

## 1. 唯一正式资源与历史数据去向

生产模板仍是 `templates/` 的七套 v8 定义、v2 能力和条目信息，共 21 个 JSON。没有修改其设计、稳定身份或布局算法。

生产预览发布只包含以下 9 个文件，由唯一 v4 `library-previews.json` 登记：

```text
assets/template-previews/library-previews.json
assets/template-previews/sample.png
assets/template-previews/v8/bury_frame.png
assets/template-previews/v8/card_frame.png
assets/template-previews/v8/classic_camera.png
assets/template-previews/v8/impression_frame.png
assets/template-previews/v8/minimal.png
assets/template-previews/v8/overlay_frame.png
assets/template-previews/v8/travel_journal.png
```

第一阶段动作表中的 **7 项旧 flat 预览资产、13 项 legacy_templates 文件**均已逐文件删除；没有扩大为目录删除，没有清理用户数据。当前托管测试不再要求六套旧模板目录存在，也不把历史像素与旧对象图作为应用必须保留旧引擎的理由。

完整资源用途见 [resource-usage.csv](resource-usage.csv)：45 个登记项中 20 个退出、25 个保留。保留内容包括：

- 正式 9 项预览，以及当前共享测试所需的 v8 定义、Logo/图像夹具。
- `Fixtures/classic_camera_v6.json` 作为唯一真实历史定义负输入；测试先确认其确为 v6 JSON，再确认正式序列化器拒绝。它不由旧加载器执行，不参与实时旧引擎像素对照，也不随应用发布。用途见测试目录的 Fixtures/README.md。
- 已登记字体、Logo、图标继续供新版用户模板引用；`parameter-frame.svg` 不因七套内置设计暂未使用而删除。
- `_DSC6697.png` 继续按既定决策保留为未发布源码图像，不进入正式预览复制或生成输入。

`settings.json`、个人字体/Logo、原照片及旧用户模板目录均不属于本次源码资源清理范围。

## 2. 发布与生成合同收敛

应用项目只复制正式 catalog、sample.png 和 v8 PNG，不再通配旧 flat 资源。CMake output inventory 只接受正式文件名和数值版本 4，去掉旧宽高/key/inline-sample 解析和旧文件名回退。PackageCommon 使用单一资源清单，验证登记 PNG/样图，并拒绝发布 manifest 中的旧路径、旧目录和未登记预览；缺少 catalog 仍是错误，不能由暂存器自动补齐以掩盖缺项。

完整缓存复用、force 生成、输入指纹、样图元数据与参考尺寸、共享样图去重、路径/重解析点边界、全批旧/混合模板拒绝、平台许可证与 ExifTool 暂存继续验证。SourceMap 的 1/2/3/4 是照片来源配置版本，仍可作为有效 v8 输入；不再作为旧预览输出合同。v1 保持只读独立导入，managed 和 CMake 暂存均拒绝原位覆盖作者配置。

managed 生成器只复用 v4 的 `size / sampleId / samples`。旧输出 catalog 1/2/3 不会借物理残留 PNG 继续命中缓存；没有受控尺寸的图片也不复用，重新通过当前 v8 管线绘制。v4 配置自定义文件名仍保留，用于合法配置和源文件碰撞检查。

Studio 新建草稿的默认卡片引用由已退役的 `minimal` 改为正式 `v8.minimal`。测试验证实际可加载、同条目缓存复用、不同卡片独立所有权及释放后的另一卡片仍可读取，未将该修正缩减为字符串比较。

## 3. 测试与文档

[phase-five-test-disposition.csv](phase-five-test-disposition.csv) 覆盖全部 126 份当前托管测试/辅助源码，当前 910 个 Fact/Theory 声明；113 份保留、13 份更新，没有删除有效测试或用项目排除编译绕过旧依赖。每行原/当前方法与声明数已核对，明确的承接方法引用均实际存在。

Sony 两个长期保留的失败断言已按当前注册表及其选择规则更新，并加强为四个准确形状 ID、颜色/单色变体及自动选择 S 的实际文件路径。没有改资源或生产算法迁就旧预期；旧的 `brand.sony.simple` 已不在清单中，实际 ID 为 s/g/g-master/alpha。

补充实际旧输出缓存版本 1/2/3 的重绘验证，保留旧文件名不回退、源数据保护和旧格式拒绝的负验证；临时构造的无效 JSON 不要求恢复旧资产目录。测试夹具中的废弃缩略图引用与无效旧分支同步清理，sourceMap 输入能力保留。

当前产品文档统一描述唯一 Gallery / Studio、独立照片会话、v8 snapshot、容器计划与 Native contract 10，移除旧浏览器/旧会话/旧布局的现行操作说明。历史性能、容器迁移与决策材料保留时明确基线、已退役命令及证据限制；第一阶段冻结清单不被改写为事后事实。Native 物理协议中的 InfoBar/Overlay、共享原语与配置声明继续按实际消费者说明，不能因旧名字误判为旧模板解释器。

## 4. 验证记录

完整命令范围、数量和本机报告 SHA-256 见 [phase-five-summary.json](phase-five-summary.json)，原始记录位于被 Git 忽略的 `build/legacy-retirement-phase5/`。

| 检查 | 结果 | 本机报告 |
| --- | --- | --- |
| 全新 managed 输出的 Debug 构建 | 通过，0 警告、0 错误；独立 ArtifactsPath 使用本机包缓存，临时关闭不可联网的 NuGet 审计 | managed-build-initial.log |
| 同一全新输出的 Release 构建 | 通过，0 警告、0 错误；显式性能分支完成编译 | managed-release-build.log |
| 完整 Debug 应用组装 | 通过，退出码 0；保留宿主 LIB 路径的 CS1668 告警 | full-build.log |
| 当前托管回归（两个未改动 Native 类除外） | **1499 项：1495 通过、0 失败、1 跳过、3 个显式基准未运行、0 错误；793.789 s**，进程退出码 0 | managed-results.xml |
| 方法覆盖 | 当前发现 910 个方法，905 个有本轮结果；其余恰好是两个明确排除的 Native 类的 5 个方法，无意外漏项 | test-coverage.json |
| 单一 catalog 包装与缓存合同 | 完整 PackageStaging 包装通过，退出码 0、无警告/错误；保留平台、来源保护及旧/混合模板缓存拒绝 | package-staging-final.log |
| 精确删除、复制清单、依赖与夹具审计 | 14 项通过；全新应用及测试输出均只有正式 9 项预览，未复制旧夹具树 | static-checks.json |
| 当前文档 | 19 份顶层产品文档本地目标检查无失效；接口和锚点审计完成，历史基线另行索引 | 当前文档及迁移索引 |
| 布局 | 12 张本轮中英文 Gallery / 候选预览 / Studio 实际控件截图，覆盖 1280×800 与 980×620，窗口边界断言通过 | screenshots/、screenshot-comparison.json |

本轮不重复未改变的 LayeredPreviewRenderingTests、NativePreviewDiagnosticsTests；它们的 11 个 Native 物理用例在第四阶段通过，没有加进本轮通过数。普通入口跳过的 process worker 由跨进程库测试调用；3 个 Explicit 性能基准仅构建，没有声称运行。

布局截图中 5 张与第四阶段逐字节一致，其余包含控件文字栅格差异；代表性对照未见导航、侧栏或画布的明显布局回归。8 张 Gallery 顶部导航区域及 4 张已应用照片画框区域的像素完全一致。截图是离屏控件验证，不代表完整桌面指针、焦点和跨平台实机验收。

两项先前保留的 Sony 失败在当前资源合同下均已通过，原失败及原断言仍可从第四阶段报告和提交追溯。没有改动生产资源、Logo 选择算法或降低共享资源可用性、变体与文件路径断言。

复测从根目录执行，需具备现有实拍集、ExifTool 与匹配 Native DLL：

```powershell
cmake --build --preset debug --target parergon
dotnet build tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj --artifacts-path build/legacy-retirement-phase5/managed --ignore-failed-sources -p:NuGetAudit=false --nologo -v:minimal
dotnet build tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj -c Release --artifacts-path build/legacy-retirement-phase5/managed --no-restore --nologo -v:minimal

$phase5Bin = 'build/legacy-retirement-phase5/managed/bin/Parergon.TemplateContractTests/debug'
Copy-Item -LiteralPath build/debug/watermark_renderer.dll,build/debug/watermark_text_measurement.dll -Destination $phase5Bin
& dotnet "$phase5Bin/Parergon.TemplateContractTests.dll" -noLogo -parallel none -class- Parergon.TemplateContractTests.LayeredPreviewRenderingTests -class- Parergon.TemplateContractTests.NativePreviewDiagnosticsTests -xml build/legacy-retirement-phase5/managed-results.xml
```

当前 publication manifest 与 fresh package stage 只包含登记资源；被忽略的旧增量构建目录可能仍保留历史产物，不把这些目录的残留反向引入复制清单或当前测试。干净完整发布另由第六阶段验证。

## 5. 完成标准与边界

第五阶段完成标准已满足：当前有效行为测试使用唯一生产模型、容器计划或共享物理 API；旧模型专属合同已明确退役，历史定义只保留有用途的负输入；正式资源只使用当前 catalog 和受控文件；当前文档不再要求旧浏览器、旧模型、旧布局或双清单执行路径。共享 Native、照片、注册资源及模板定义继续保留，不为历史测试复制或恢复旧引擎。

本阶段不包含完整安装器构建、签名、跨平台实机或完整桌面指针/焦点验收，均留给第六阶段。既有产品待办（项目持久化、完整字段撤销/重做、跨照片字段 UI、视觉尺寸保持的单位换算、输出 PPI 元数据及大图预算）没有因清理历史材料而完成。

第五阶段实施改动与本报告在同一提交中归档；第六阶段尚未开始。
