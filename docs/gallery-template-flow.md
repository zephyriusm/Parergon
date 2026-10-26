# Gallery 照片模板实例：第一段流程

本段沿用现有模板格式与渲染管线，落实 `model-contract.md` 的照片所有权边界。

- 每个导入的照片对象有独立 `PhotoId`，路径只用于文件定位。照片持有自己的 `GalleryWatermarkInstance`。
- 导入或切换到未应用的照片不会自动应用模板。在模板浏览器点击模板，应用到当前预览照片；复选框仍仅用于导出选择。
- 每次应用生成新 `InstanceId`，完整深复制定义、能力和当前格式需要的已发布基线。无效候选不替换原实例。
- 属性服务、内容服务继续生成独立候选；提交后的稀疏配置和未提交内容草稿保存在该照片的编辑会话。切换照片恢复对应会话。
- `EditRevision` 只随已提交配置的语义变化增加，照片切换和未提交输入不增加它；预览失效使用独立修订。
- 整体重置、内容重置和已有属性重置恢复捕获的发布基线。Gallery 隐藏模板库管理操作，并在调用入口阻止保存、另存、重命名及删除。
- 导出捕获每张目标照片的有效模板；所有目标须已应用模板，不用当前预览照片的模板替代其它照片。

## 过渡边界与未覆盖契约

旧用户模板由 `BaseTemplateSnapshot + CapabilitiesSnapshot + DefaultsSnapshot + SavedOverrides` 表达完整设计。本段将它们封装为固定且隔离的 `GalleryTemplateSnapshot`；后续构建不会重新查询模板库或读取当前应用默认值。

这仍是旧格式适配层：`RuntimeTemplateOverrides` 是相对旧定义的完整稀疏配置，用户模板的已发布覆盖暂作为会话初值，尚未物化为新版定义。因此，本段**尚未满足用户模板应用后实例覆盖为空、快照不含 defaultsSnapshot** 的新格式表示要求。内置模板没有保存覆盖时，实例从空配置开始。无照片时保留的旧模板编辑入口也不是新的 Studio。

其余未覆盖部分：新版 TemplateDefinition/Placement/InfoBar 树与能力 schema、contentHash/发布 revision/entryVersion、项目持久化与恢复、撤销/重做、预期 editRevision 并发检查、跨照片原子批量编辑、OutputContext 校验、Studio 草稿与实例物化、显式实例更新与覆盖迁移，以及新版字体、动态绑定、布局和资源政策。照片缩略图仍沿用既有原图管线；旧版全局文字格式偏好尚未迁入快照。
