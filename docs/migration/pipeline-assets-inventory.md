# 旧模板执行链与资产迁移清单

调查基线：`1c4bfcbb5c964fc06e76aeb6a84ffa53b3cb7e50`，日期：`2026-11-01`。本文仅记录第一阶段调查与后续拟定动作；没有删除、移动文件，没有修改生产注册、模板、资产或用户数据。下列“候选删除”均带先决条件，不表示现在可以执行删除。

## 1. 当前调用边界

| 路径 | 当前事实与源码证据 | 后续去向 |
| --- | --- | --- |
| 正式模板库 | `app/Services/ServiceCollectionExtensions.cs:52-65` 注册 `TemplateDocumentSerializer`、`TemplateLibraryRepository`、`BundledTemplateLibraryRepository` 与 `GalleryInstanceService`；随包目录为 `templates/` | 复用 schema 2 库文档、definition v8、capabilities v2，不恢复旧格式导入 |
| 正式布局及预览 | `app/Services/Rendering/TemplatePreviewService.cs:73-87` 通过 `TemplateDefinitionEvaluator` → `ContainerNativePlanBuilder` 求物理计划；`GalleryTemplateRenderService` 用该计划验证、预览和导出 | 保留这条唯一布局管线 |
| 正式 Native 桥 | `app/Services/Native/ContainerNativeRenderer.cs:16-20,31-47,82-101` 使用 `NativeRenderContractSerializer`、预览 proxy/frame 与 `NativeImageExportWriter`；应用 EXIF 方向及 ICC 转换 | 保留 Native 物理契约及资源生命周期；本轮不移除 C++ ABI/绘制能力 |
| 旧布局链 | `app/Services/Native/NativeRenderRequestBuilder.cs:15-35` 依赖 `InfoBarPlanBuilder`、`TemplateGeometryResolver`、`VisualScaleResolver`，输入仍是 `EffectiveTemplate` | 旧 UI、宿主、CLI 及测试消费者迁走后退役，不能因名字包含 Native 就保留整条旧布局链 |
| 旧模板加载 | `app/Services/Templates/TemplateJsonSerializer.cs:16-18` 只支持 v5/v6/v7；`app/Services/Templates/TemplateLoader.cs:14-34` 组合旧校验器与旧能力解析器 | 用新文档校验器承接无效文件诊断后退役 |
| 旧用户库 | `app/Services/Templates/UserTemplateStoreOptions.cs` 要求显式目录；正式 DI 已不注册旧仓库及 `UserTemplateService`，但这些文件和旧序列化器仍在应用编译中 | 停止旧测试/浏览器依赖后删除执行代码，保持磁盘旧文件原样 |
| 当前命令行 | `app/Services/Rendering/MinimalImageRenderPipeline.cs:47-57`、`app/Services/Native/NativeReviewRequestService.cs:58-75` 按 `IsV8` 在新旧执行链间分流 | 命令保留，删除旧模板分支；不以删除命令代替迁移 |
| 离线预览生成 | `app/Services/Templates/TemplatePreviewGenerationService.cs:62` 分流到 `GenerateV8`；V8 partial 仍调用主文件里的样图归一化、清单序列化及安全路径方法 | 提取并保留共用部分，再移除旧模板生成分支；不能整删主文件 |

完整路径统一相对仓库根目录；表格同一目录内连续列出的文件名沿用首项目录，单独提及的文件名按相应职责清单定位。源码行号对应本基线，后续修改后应按符号追踪。

```text
正式库/Studio 草稿/Gallery 实例
  -> TemplateDocumentSerializer + TemplateDefinitionEvaluator
  -> ContainerLayoutEngine + ContainerPlacementResolver + ContainerNativePlanBuilder
  -> ContainerNativeRenderer
  -> NativeRenderContractSerializer + Native proxy/frame + NativeImageExportWriter

旧浏览器/旧 MainViewModel 会话/旧 CLI 分支/历史测试
  -> TemplateLoader + CapabilityResolver + EffectiveTemplateBuilder
  -> InfoBarPlanBuilder + TemplateGeometryResolver + NativeRenderRequestBuilder
  -> NativePreviewBitmapRenderer / ImageExportService
  -> 同一 Native 物理契约及底层绘制
```

需要切除的是旧文档到物理计划的执行链，不能删除两条链共用的 Native 序列化、proxy/frame、颜色、字体及图片导出设施。

## 2. 复用能力及明确保留项

| 能力 | 保留文件（仓库相对路径） | 边界 |
| --- | --- | --- |
| v8 持久模型/校验/求值 | `app/Models/Templates/Documents/TemplateDefinition.cs`、`TemplateCapabilities.cs`、`TemplateLibraryDocument.cs`、`TemplateEntryMetadata.cs`、`TemplateEvaluationResult.cs`；`app/Services/Templates/Documents/` 现有所有文件 | 构成已接入的正式新模型，不是仅供验证的副本；不需要重写或移到另一版本目录 |
| Studio 草稿与保存 | `app/Models/Templates/Studio/StudioDraft.cs`、`StudioDraft.Editing.cs`；`app/Services/Templates/Studio/StudioDraftFactory.cs`、`StudioSaveService.cs`、`StudioStructureEditor.cs`、`StudioCompositionEditor.cs` | 保留隔离快照、版本冲突及编辑事务；不让库更新自动写入照片 |
| Gallery 实例 | `app/Models/Templates/Gallery/GalleryWatermarkInstance.cs`；`app/Services/Templates/Gallery/GalleryInstanceService.cs`、`GalleryInstanceService.Drafts.cs`、`GalleryInstanceService.Materialization.cs`、`GalleryInstanceService.Values.cs` | 唯一实例模型；保留应用、物化、能力限制及修订保护 |
| 容器物理计划 | `app/Services/Rendering/ContainerLayoutEngine.cs`、`ContainerPlacementResolver.cs`、`ContainerNativePlanBuilder.cs`、`ContainerPreviewCompositionScaler.cs`、`TemplatePreviewService.cs`、`TemplateAutomaticForegroundResolver.cs`、`GalleryTemplateRenderService.cs`；`app/Models/Rendering/Containers/` 现有五个文件 | 已服务正式 Gallery/Studio；不依据文件早期“validation”注释判为实验代码 |
| Native 物理绘制 | `app/Services/Native/ContainerNativeRenderer.cs`、`NativeRenderContractSerializer.cs`、`NativeImageExportWriter.cs`、`NativeExportFileInterop.cs`、`NativeImageOrientationMapper.cs`、`NativeLogoMeasurementInterop.cs`、`ManagedNativePreviewProxyFactory.cs`、`ManagedNativePreviewFrameFactory.cs`、`NativePreviewFrameInterop.cs`、`NativePreviewFrameBitmapBridge.cs`、`NativePreviewFrameValidator.cs`、`NativePreviewProxyValidator.cs`、`SafePreviewProxyHandle.cs`、`SafePreviewFrameHandle.cs` | 对应 `app/Models/Native/` 的契约、raw、safe/managed 类型继续保留；Native 的 InfoBar/Overlay 命名是物理绘制协议，不等于旧模板布局算法 |
| 普通照片缩略图 | `app/Services/Native/NativeThumbnailBitmapRenderer.cs`；`app/Services/Images/ThumbnailCache.cs`、`ThumbnailScheduler.cs`、`ThumbnailSettings.cs` | 与旧模板卡片缓存不是同一能力，继续服务照片导入与胶片带；V8 预览样图归一化也使用该 renderer |
| 图像/元数据 | `app/Services/Images/ImageService.cs`、`ImageDataFormatter.cs`、`ImageProbeService.cs`、`ImageColorProfileResolver.cs` 及现有元数据源/ExifTool/相机格式化实现；`app/Models/Images/` | 保留数据读取、方向、ICC、字段覆盖与诊断；旧模板字段解析器可退役，真实 EXIF 后端不可误删 |
| 字体/Logo/Icon | `app/Services/Fonts/FontRegistry.cs`、`app/Services/Rendering/NativeTextMeasurementService.cs`、`ITextMeasurementService.cs`、`IFontFallbackDiagnosticsService.cs`；`app/Services/Logos/LogoRegistry.cs`、`LogoContentBoundsReader.cs`、`LogoBrandResolver.cs`；`app/Services/Icons/IconRegistry.cs`、`IconRegistryOptions.cs` | `TemplateDefinitionEvaluator.cs:16-29` 与 `.Layout.cs:54-66` 直接调用资源注册表；配套资源模型、字体测量及 fallback 队列继续保留 |
| 输出命名与结果 | `app/Services/Exporting/OutputPathPlanner.cs`、`app/Models/Exporting/OutputFormatMode.cs` | 无覆盖命名、编号竞争重试和格式选择继续复用；结果模型混文件问题见下节 |
| 应用配置/语言 | `app/Services/Configuration/ApplicationConfigurationService.cs`、`app/Models/Configuration/ApplicationConfiguration.cs`、`app/Services/ApplicationDataPaths.cs` 及现有本地化代码 | 保留 settings 容错备份、语言及新库目录；旧模板默认值需要原地清理或明确保留，不能顺手删除整个配置模型 |

### 2.1 位于旧命名空间、实际仍共享的类型

以下文件禁止按目录整删：

| 文件 | 实际消费者与处理 |
| --- | --- |
| `app/Models/Templates/ArgbColor.cs` | v8 求值器 `TemplateDefinitionEvaluator.cs:50-55,131`、容器 paint 与 Native 契约直接使用。保留类型；若统一命名空间，必须同步所有调用，属于后续明确移动清单 |
| `app/Models/Templates/TemplateEnums.cs` | 同时包含旧模板枚举与共享 `CanvasSide`、`FrameSideType`、`OverlayAnchor`。v8 evaluator 的 `Legacy` alias 实际主要指这些几何/颜色原语，不是执行旧布局；拆出共享枚举后才能删除其余旧项 |
| `app/Models/Templates/BackgroundSettings.cs` | 同文件的 `BackgroundMode` 与 `TemplateBackgroundSettings` 被应用配置和正式 `StudioDraftFactory.cs:22-38` 使用；必须保留新建模板对背景默认值的捕获，先拆分/处理旧字段，不能整删 |
| `app/Models/Logos/LogoSizeSettings.cs` | 当前配置服务仍用它校验 `logoScalePercent` 默认值，按主报告的配置保留决策继续使用；不要只看新布局不直接调用就删除 |
| `app/Models/Exporting/ExportJob.cs` | 旧 `ExportJob` 输入依赖 `EffectiveTemplate`，但同文件还声明 v8 `GalleryTemplateRenderService` 使用的 `ExportProgress`、`ExportFailure`、`ExportResult`。保留/拆出结果模型后删除旧 job，禁止整文件移除造成生产导出断裂 |
| `app/Models/Rendering/FrameThickness.cs` | 旧布局使用，当前公开 `MinimalRenderResult` 的 v8 返回值也使用；保留或在 CLI 结果重构时一起替换，不能先删 |
| `app/Models/Templates/TemplatePreviewSample.cs` | V8 预览生成、样图读取和 registry 使用的图像/元数据快照，继续复用；所在目录不代表旧格式 |
| `app/Models/Rendering/PixelRect.cs`、`ContentPixelRect.cs`、`RasterImageSize.cs`、`TextMeasurement.cs`、`TextMeasurementDiagnostics.cs` | 是容器计划、Native 绘制及字体测量的基础值，保留。`ContentPixelRect` 被 Native 契约、容器文字/裁切和新自动前景计算直接使用 |

`TemplateEnums.cs` 中的旧 `MissingMetadataBehavior` 又被 `ApplicationConfiguration.cs` 引用；必须先决定新配置对旧 `templateDefaults` 字段的处理，不能仅凭 v8 formatter 已独立实现而直接整删枚举文件。

## 3. 精确候选删除清单及先决条件

阶段编号沿用六阶段计划。以下是执行链侧候选，UI/ViewModel 文件见同目录的 UI/会话清单。所有组都要求：迁移当前应用/CLI 引用，迁移有效行为测试，复核余下类型引用，完成对应构建后才执行删除。本阶段没有执行这些动作。

本清单登记 **120 个应用源码整文件删除候选**：P-D1 44、P-D2 39、P-D3 28、P-D4 9，路径互不重复。另有 **3 个必须先拆分共享/旧声明的混合模型文件**：`TemplateEnums.cs`、`BackgroundSettings.cs`、`ExportJob.cs`，不计入 120 个整文件候选。需原地修改的服务、配置、CLI、诊断和构建文件另列于第 4 节；资产 7 项、历史夹具 13 项的候选范围另见第 5 节，不混计为源码删除数量。

### P-D1：旧格式加载、旧库与覆盖快照（阶段 4；依赖阶段 2、3）

确认用途为 v5/v6/v7 或旧 schema-1 会话，不属于当前 v8 库。主要阻塞是旧浏览器、MainViewModel、CLI、旧缩略图生成和历史测试。

```text
app/Services/Templates/TemplateJsonSerializer.cs
app/Services/Templates/TemplateLoader.cs
app/Services/Templates/WatermarkTemplateValidator.cs
app/Services/Templates/TemplateDefaultsResolver.cs
app/Services/Templates/TemplateFontIdResolver.cs
app/Services/Templates/TemplateLoadResult.cs
app/Services/Templates/TemplateLoadException.cs
app/Services/Templates/TemplateSchemaVersionMismatchException.cs
app/Services/Templates/TemplateValidationError.cs
app/Services/Templates/EffectiveTemplateBuilder.cs
app/Services/Templates/EffectiveTextTargetLookup.cs
app/Services/Templates/ContentRuntimeOverrideLookup.cs
app/Services/Templates/ContentSeparatorPolicyResolver.cs
app/Services/Templates/TextContentOverrideMerger.cs
app/Services/Templates/GalleryTemplateSnapshot.cs
app/Services/Templates/IUserTemplateRepository.cs
app/Services/Templates/UserTemplateRepository.cs
app/Services/Templates/UserTemplateService.cs
app/Services/Templates/UserTemplateSerializer.cs
app/Services/Templates/UserTemplateStoreOptions.cs
app/Services/Templates/UserTemplateLoadResult.cs
app/Services/Templates/UserTemplateJsonConverters.cs
app/Services/Templates/TemplateExitPreferences.cs
app/Models/Templates/WatermarkTemplate.cs
app/Models/Templates/EffectiveTemplate.cs
app/Models/Templates/RuntimeTemplateOverrides.cs
app/Models/Templates/UserTemplateDocument.cs
app/Models/Templates/BuiltInTemplateDefaults.cs
app/Models/Templates/BorderFrame.cs
app/Models/Templates/CanvasDefinition.cs
app/Models/Templates/InfoBar.cs
app/Models/Templates/InfoBarLayout.cs
app/Models/Templates/TemplateOverlay.cs
app/Models/Templates/TextContent.cs
app/Models/Templates/ContentEditing.cs
app/Models/Templates/MetadataField.cs
app/Models/Templates/TextContentUtilities.cs
app/Models/Templates/MetadataValueFormats.cs
app/Models/Templates/MetadataDefaults.cs
app/Models/Templates/FontSpec.cs
app/Models/Templates/PhotoCornersSettings.cs
app/Models/Templates/AssetReference.cs
app/Models/Logos/LogoSource.cs
app/Models/Logos/LogoSlot.cs
```

附加条件：`FontSpec` 仍被旧 `FontFallbackHintService` 的公开参数使用；先处理提示功能承接。`MetadataDefaults`/`BuiltInTemplateDefaults` 必须先清除旧默认值 DI；`BackgroundSettings.cs` 的共享声明不在本组删除范围。不能把新库序列化器批量改名成这些旧名字来掩盖双路。

### P-D2：旧能力及旧属性编辑事务（阶段 3、4）

新能力 schema、覆盖事务由 `Models/Templates/Documents/TemplateCapabilities.cs` 与 `GalleryInstanceService` 承接；旧 `Capabilities` 与新模型不是同一套规则。

```text
app/Services/Templates/Capabilities/CapabilityAllowedValuesParser.cs
app/Services/Templates/Capabilities/CapabilityLoader.cs
app/Services/Templates/Capabilities/CapabilityModeParser.cs
app/Services/Templates/Capabilities/CapabilityPropertyKeyParser.cs
app/Services/Templates/Capabilities/CapabilityResolver.cs
app/Services/Templates/Capabilities/LogoSizeCapability.cs
app/Services/Templates/Capabilities/LogoSlotResolver.cs
app/Services/Templates/Capabilities/WatermarkPropertySupportRegistry.cs
app/Models/Templates/Capabilities/CapabilityDefinition.cs
app/Models/Templates/Capabilities/CapabilityLoadResult.cs
app/Models/Templates/Capabilities/CapabilityMode.cs
app/Models/Templates/Capabilities/CapabilityTarget.cs
app/Models/Templates/Capabilities/ContentSourceKind.cs
app/Models/Templates/Capabilities/RawCapabilityDocument.cs
app/Models/Templates/Capabilities/ResolvedCapability.cs
app/Models/Templates/Capabilities/ResolvedCapabilitySet.cs
app/Models/Templates/Capabilities/WatermarkPropertyKey.cs
app/Services/WatermarkEditing/ContentPresetCatalog.cs
app/Services/WatermarkEditing/ContentSectionEditService.cs
app/Services/WatermarkEditing/GalleryOverrideResetService.cs
app/Services/WatermarkEditing/RuntimeTemplateOverridePayload.cs
app/Services/WatermarkEditing/RuntimeTemplateOverridesCloner.cs
app/Services/WatermarkEditing/RuntimeTemplateOverridesComparer.cs
app/Services/WatermarkEditing/WatermarkOverrideReducer.cs
app/Services/WatermarkEditing/WatermarkPropertyEditService.cs
app/Services/WatermarkEditing/WatermarkPropertyImpactResolver.cs
app/Services/WatermarkEditing/WatermarkResetService.cs
app/Models/WatermarkEditing/ContentEditorSessionState.cs
app/Models/WatermarkEditing/ContentSectionDraft.cs
app/Models/WatermarkEditing/ContentSectionEditResult.cs
app/Models/WatermarkEditing/GalleryWatermarkInstance.cs
app/Models/WatermarkEditing/PreviewImpact.cs
app/Models/WatermarkEditing/PropertyEditCommand.cs
app/Models/WatermarkEditing/PropertyEditResult.cs
app/Models/WatermarkEditing/TemplateEditSession.cs
app/Models/WatermarkEditing/WatermarkPropertyTarget.cs
app/Models/WatermarkEditing/WatermarkPropertyValue.cs
app/Models/WatermarkEditing/WatermarkResetResult.cs
app/Models/WatermarkEditing/WatermarkTargetIdentity.cs
```

附加条件：先按 UI 功能矩阵处理整体 reset、内容预设/批量应用等承接差异。这里的删除候选是旧事务实现，不允许据此自动取消既定产品能力。

### P-D3：旧布局与旧渲染调度（阶段 4）

前提：GUI 已转向 Gallery 专用会话；全部 CLI/离线工具已使用 v8 物理计划；预览生命周期和诊断仍有覆盖。

```text
app/Services/Rendering/TemplateLayoutCalculator.cs
app/Services/Rendering/TemplateGeometryResolver.cs
app/Services/Rendering/VisualScaleResolver.cs
app/Services/Rendering/InfoBarGridResolver.cs
app/Services/Rendering/InfoBarPlanBuilder.cs
app/Services/Rendering/InfoBarLogoLayout.cs
app/Services/Rendering/InfoBarIconLabelPlanBuilder.cs
app/Services/Rendering/InfoBarParameterOverlayPlanBuilder.cs
app/Services/Rendering/LabelValueInfoBarLayout.cs
app/Services/Rendering/MetadataTextResolver.cs
app/Services/Rendering/MetadataFormatter.cs
app/Services/Rendering/MinimalTemplateRenderer.cs
app/Services/Rendering/PreviewRenderRequest.cs
app/Services/Rendering/PreviewRenderScheduler.cs
app/Services/Native/NativeRenderRequestBuilder.cs
app/Services/Native/NativePreviewBitmapRenderer.cs
app/Services/Exporting/ImageExportService.cs
app/Services/Exporting/IImageExportService.cs
app/Services/Logos/LogoSourceResolver.cs
app/Models/Rendering/InfoBarCompositionRenderPlan.cs
app/Models/Rendering/InfoBarGridLayout.cs
app/Models/Rendering/MinimalTemplateRenderPlan.cs
app/Models/Rendering/ResolvedTemplateGeometry.cs
app/Models/Rendering/ResolvedTextContent.cs
app/Models/Rendering/TemplateLayout.cs
app/Models/Rendering/VisualScale.cs
app/Models/Rendering/PreviewRequestKey.cs
app/Models/Rendering/MetadataFormattingOptions.cs
```

注意：`MetadataFormatter` 这个名字还出现在新版 `TemplateDefinition.cs`，那里声明的是新版 formatter 联合类型，不是上列旧 `Services/Rendering/MetadataFormatter.cs`。`ImageMetadata.cs` 中的同名出现是注释；文本搜索命中不等于执行依赖。`PreviewTimingOperation.cs` 有 `SetRequest(PreviewRenderRequest)`，应先去掉/迁移该旧输入重载，再删 request 模型。

### P-D4：旧模板卡片渲染缓存（阶段 4、5）

当前正式 `StudioLibraryEntryViewModel.cs:35-40` 从 registry 按 `ThumbnailId` 加载固定图，逐条目惰性持有并在 `Dispose` 中释放；它没有使用旧 `TemplateThumbnailService` 的 `EffectiveTemplate` LRU。照片效果缩略图另走 `GalleryWorkspaceViewModel.Thumbnails.cs` 的新管线。旧缓存可退役，但图片内存、重复加载、卡片可见性策略需随新路径验收。

```text
app/Services/Templates/ITemplateThumbnailRenderer.cs
app/Services/Templates/RegisteredTemplateThumbnailRenderer.cs
app/Services/Templates/TemplateThumbnailRenderer.cs
app/Services/Templates/TemplateThumbnailRequestFactory.cs
app/Services/Templates/TemplateThumbnailService.cs
app/Services/Templates/TemplateThumbnailSettings.cs
app/Services/Templates/TemplateThumbnailLease.cs
app/Services/Templates/TemplateThumbnailSample.cs
app/Models/Templates/TemplateThumbnailRequest.cs
```

前提：旧 browser 卡片及旧生成分支均移除；有效的内存预算/释放测试转到固定卡片或照片效果缩略图。这里不包含继续使用的 `TemplatePreviewRegistry`、`TemplatePreviewSample`、样图 loader，以及普通照片缩略图缓存。

## 4. 必须原地编辑/先拆分的文件

下列文件不可整删。本清单不要求新增同职责的第二套兼容服务，也不批准批量重命名。

| 文件 | 必需动作及前提 |
| --- | --- |
| `app/Services/ServiceCollectionExtensions.cs` | 移除 P-D1 至 P-D4 的注册与 `BuiltInTemplateDefaults` 工厂；保留正式新库/实例/容器与共享服务。用正式工作区解析测试验证，不以仍能启动旧独立 MainViewModel 作为验收 |
| `app/Services/Rendering/MinimalImageRenderPipeline.cs` | 保留 `render` 命令实现及 JPEG/no-overwrite/质量/PPI/方向语义；去掉旧 loader/minimal renderer 依赖，v8 服务改为必需，不再 `IsV8` 回退 |
| `app/Services/Rendering/V8TemplateFileRenderService.cs` | 保留 `LoadSnapshot/BuildPlan/Export`；加载无效/旧版本要由新 serializer 给出权威诊断，移除只为新旧分流存在的 `IsV8` 探针（依赖两个 CLI 已迁移） |
| `app/Services/Native/NativeReviewRequestService.cs` | 保留命令及请求不覆盖语义；移除 `EffectiveTemplateBuilder`/`TemplateLoader`/旧 request builder；继续拒绝 standalone review 不支持的 EXIF 方向，除非独立需求扩展 Native 工具 |
| `app/Services/Rendering/RenderCommandOptions.cs` | 当前名称可保留，文案及错误需明确 v8 输入；不因实现类叫 Minimal 而删掉公共命令 |
| `app/Services/Native/NativeReviewRequestCommandOptions.cs` | 保留参数校验、PPI、request/output 路径保护并调整旧格式错误验收 |
| `app/Models/Rendering/MinimalRenderRequest.cs` | 当前 v8 CLI 仍使用，保留或同一提交改为中性请求类型；不是可直接删除的旧模型 |
| `app/Models/Rendering/MinimalRenderResult.cs` | 当前 v8 CLI 返回使用，若去掉旧 frame 结果字段须同步调用/测试，不把无返回值当作迁移完成 |
| `app/Models/Native/NativeReviewRequestCommand.cs` | 继续服务 v8 请求生成，保留 |
| `app/Program.cs` | 保留三个命令分发、真实 Skia headless 初始化及失败退出码；同步新错误文案 |
| `app/Services/Templates/TemplatePreviewGenerationService.cs` | 删除旧 `Generate` 分支和旧依赖前，保留/提取 V8 partial 使用的 `Normalize`、样图/清单类型、`SerializeManifest`、原子输出和路径检查方法；不得整文件删除 |
| `app/Services/Templates/TemplatePreviewGenerationService.V8.cs` | 设为唯一生成链，旧/混合格式明确失败；保留不强制时复用、`--force` 全量重绘、thumbnailId、布局参考尺寸与捕获后写入语义 |
| `app/Services/Templates/TemplatePreviewGenerationCommand.cs` | `--source`/`--source-manifest`/`--exiftool` 不全是旧链独用：V8 分支仍调用 source loader。保留现存有效 v8 输入方式，若产品选择撤去原图导入需单列决定 |
| `app/Services/Templates/TemplatePreviewRegistry.cs` | 新版卡片仍使用 `TryLoadFixedPreview`；删除旧 `TryLoad(TemplateThumbnailRequest)` 后改为只读正式清单，保留签名/尺寸/路径验证和位图释放 |
| `app/Services/Templates/TemplatePreviewRegistryOptions.cs` | 默认改到 `library-previews.json`；移除对旧默认 catalog 的隐式装载 |
| `app/Services/Templates/TemplatePreviewSourceLoader.cs` | V8 离线生成使用 `OpenSample`，可能使用原图/metadata导入；保留，需要去旧 schema 时只改对应分支 |
| `app/Services/Templates/TemplatePreviewSourceMap.cs` | V8 生成读取统一 catalog 的选择、嵌套路径与样图元数据；保留新路径，明确旧来源配置的退役范围 |
| `app/Models/Templates/TemplatePreviewSample.cs` | 保留样图注册与 identity；若移命名空间另列单文件移动，当前无必要移动 |
| `app/Models/Templates/TemplateEnums.cs` | 先拆分共享几何/协议枚举，再清理旧枚举；需要单独确认具体目标文件，不在本阶段猜测批量改名 |
| `app/Models/Templates/BackgroundSettings.cs` | 保留新建 Studio 草稿与配置使用的默认背景声明；拆出共享声明后才处理旧运行时数据，不能取消默认值捕获 |
| `app/Models/Logos/LogoSizeSettings.cs` | 在配置兼容边界确认前保留默认值校验；若新建草稿继续继承对应设计默认值则保留/改造，若明确退役该配置再列新增删除项 |
| `app/Models/Exporting/ExportJob.cs` | 保留/提取 `ExportProgress`、`ExportFailure`、`ExportResult`，再退役旧 `ExportJob` |
| `app/Models/Configuration/ApplicationConfiguration.cs`、`app/Services/Configuration/ApplicationConfigurationService.cs` | 按主报告第 5 节保留当前配置读取、Studio 新建仍用的默认值、容错备份与语言/全局偏好。配置字段瘦身另行排期；不能清理旧默认值时顺带覆盖已有 settings |
| `app/Services/Rendering/PreviewTimingOperation.cs`、`PreviewPerformanceDiagnostics.cs`、`app/Models/Rendering/PreviewTimingReport.cs` | 明确哪些诊断继续服务照片加载及新预览；去掉旧 request 绑定或迁移计时入口后再清理，不按直接引用数量删除共享诊断设施 |
| `app/Services/Fonts/FontFallbackHintService.cs`、`IFontFallbackHintService.cs` | 当前输入绑定旧 `FontSpec`；先由功能矩阵决定新版字体提示承接，迁移成新输入或明确退役提示，再删除旧参数模型 |
| `app/Parergon.App.csproj`、`tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj` | 移除旧产物/旧夹具复制时同步新资产部署与测试条件；保留旧 `templates-v8` 构建残留清理器直到旧输出迁移策略另行确定 |
| `cmake/PackageCommon.cmake`、`TemplatePreviewCache.cmake`、`StageTemplatePreviews.cmake`、`GenerateTemplatePreviews.cmake`、`CMakeLists.txt` | 去掉旧 catalog 必需项、旧 flat inventory 和旧源配置回退；保留正式嵌套 PNG、样图清单、配置 hash、路径约束及 package manifest 校验 |
| `tests/packaging/PackageStagingTests.cmake`、`UnifiedTemplateStagingTests.cmake` | 随上述发布契约修改，继续验证旧模板不发布、nested PNG完整、hash失效、安全清理边界；不能放宽成目录存在即成功 |

## 5. 资产与历史夹具的精确去向

### 5.1 保留并继续发布

`templates/` 七套 v8 entry/definition/capabilities 共 21 个 JSON，不再搬目录；稳定 ID/thumbnailId 不因旧引擎退役改变。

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

`assets/fonts/`、`assets/logos/`、`assets/icons/` 的注册表和已登记资源是 v8 通用注册机制的输入；不能仅按七套随包模板是否出现引用判定可以删除，新版用户条目可以使用这些 ID。

### 5.2 候选停止发布并删除（阶段 5）

当前事实：`app/Parergon.App.csproj:55-68` 仍复制旧 catalog 和旧 flat PNG；`cmake/PackageCommon.cmake:30,80` 仍要求旧 catalog。它们不是现在已经隔离在测试目录里的材料。

```text
assets/template-previews/template-previews.json
assets/template-previews/bury_frame.png
assets/template-previews/card_frame.png
assets/template-previews/classic_camera.png
assets/template-previews/impression_frame.png
assets/template-previews/minimal.png
assets/template-previews/overlay_frame.png
```

前提：新 registry 默认值及打包清单只使用正式 catalog，历史成品对照测试改用固定像素/几何断言或独立静态夹具。需要保留的历史图片应逐项列入测试静态数据清单，不能把整套旧应用执行器搬到测试工程继续维护。

### 5.3 历史模板夹具：候选退役，受测试矩阵约束（阶段 5）

这些 JSON 已不随应用发布；当前仍有历史布局、旧序列化、旧覆盖和工具测试读取。下面仅登记精确范围，删除必须等待有效行为测试已迁移，不能借删夹具掩盖失败。

```text
tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/README.md
tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/bury_frame/template.json
tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/bury_frame/capabilities.json
tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/card_frame/template.json
tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/card_frame/capabilities.json
tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/classic_camera/template.json
tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/classic_camera/capabilities.json
tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/impression_frame/template.json
tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/impression_frame/capabilities.json
tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/minimal/template.json
tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/minimal/capabilities.json
tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/overlay_frame/template.json
tests/Parergon.TemplateContractTests/Fixtures/legacy_templates/overlay_frame/capabilities.json
```

### 5.4 暂不列为可删除的资源

- `assets/icons/camera/parameter-frame.svg` 与 `assets/icons/icons.json` 中 `icon.camera.parameter-frame`：旧印象框夹具直接引用，当前 v8 内置设计未引用，但新版通用 `IconNode` 仍能引用注册 ID；需要资源发布政策及新版用户条目影响判断。其余 shutter/aperture/iso SVG 是当前 v8 内置设计使用的资源。
- `assets/template-previews/_DSC6697.png`：csproj 已明确排除发布，但仍是源码资产；不因本次代码退役默认删除，也不将它列入正式预览输入。
- 已发布 Native ABI 中旧名称/绘制类型：v8 容器计划仍产生 `NativeInfoBarItem`、`NativeResolvedOverlay` 等物理对象；保留代码和原生专项测试，不扩展本轮为 C++ 协议重构。

## 6. 工具迁移验收及当前已知限制

| 工具/行为 | 迁移后必须保持 | 当前限制，不能在退役时声称已经解决 |
| --- | --- | --- |
| `render` | v8 模板 + sibling capabilities 校验、JPEG 输出、PPI有效值、方向正确、原图与已有输出不覆盖；正式 serializer 对旧/无效输入清晰拒绝 | 当前命令仅输出 JPEG；不把多格式工具扩展混入退役 |
| `native-review-request` | v8 物理计划、请求与输出路径保护、失败不产生部分请求；可与正式计划原始 JSON 对照 | standalone Native review 工具不携带 EXIF orientation，非 null/1 仍明确拒绝；实际 `render` 支持方向 |
| `generate-template-previews` | 七套 thumbnailId 和文件名稳定；有缓存复用；force 全部真实渲染；样图元数据与参考布局尺寸不丢失；路径/重解析点/覆盖保护仍有效 | 当前 V8 partial 可使用样图配置，也可显式导入原图/sidecar；“只保留v8模板”不自动等于“移除全部导入参数” |
| 固定库卡片 | `library-previews.json` 单一正式目录，缺图有明确反馈，加载/释放不触发高分辨率全库渲染 | 当前固定卡片按条目缓存 Bitmap，未复用旧 LRU；删除旧缓存类不能代替新路径的内存与可见性验收 |
| 新实例预览/导出 | 捕获每张照片的快照/元数据/PPI；取消过期预览，批量应用全有或全无，导出不覆盖既有文件 | 共享物理计划目前有 6400 万像素限制；输出文件 PPI 元数据写入尚未提供，退役不等于这些功能验收完成 |

## 7. 用户数据及移动政策

- 新库路径由 `ApplicationDataPaths.cs:22` 指向 `%LOCALAPPDATA%/Parergon/template-library`；正式 `BundledTemplateLibraryRepository` 合并随包 v8 与新版用户条目。
- 旧用户库执行代码可以退役；用户磁盘旧文件不自动读取、转换、移动或删除。仅有“允许破坏性格式升级”不能视为授权清理用户目录。
- `settings.json`、语言偏好、旧语言迁移标记是应用设置边界，不属于旧模板库数据清理；原有损坏设置备份行为继续验收。
- 第一阶段没有必要做批量重命名或移动。`V8TemplateFileRenderService`、`MinimalRenderRequest` 等名称是否统一，应在对应行为已收敛后给出精确来源/目标路径；当前列表不授权任意新命名空间改写。
- 后续执行删除前，以本文候选文件和 UI/测试清单生成一个合并后的具体审批范围；若调查中新发现额外文件，先补充其用途和影响，不能扩为整个目录删除。

## 8. 本分项第一阶段完成条件

- [x] 正式链与旧链的入口、执行边界及共享 Native 基础设施已区分。
- [x] 旧加载、模型、能力、编辑事务、布局、调度和卡片缓存逐文件列出候选退役范围及先决条件。
- [x] 混合文件列明原地修改/先拆分方案，避免按目录误删仍在使用的类型。
- [x] 正式资产、仍随包的旧 catalog/卡片、历史夹具和待决资源逐项登记。
- [x] CLI保留语义、方向/PPI/预算限制与用户数据不自动迁移政策明确。
- [x] 已由[主报告](../legacy-retirement-plan.md)汇合 UI 功能矩阵、受影响测试及[本轮基线](phase-one-baseline.md)；本分项不以代码阅读代替构建/测试通过结论。
