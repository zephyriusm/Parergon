# 桌面界面字体体系重构与清晰度治理开发计划

创建日期：`2026-12-15`  
修订状态：`v2（已完成全仓代码、Avalonia 12.1 渲染机制与打包契约核验补全）`  
基线提交：`9e7cd666`（`main`）  
关联文档：[界面开发规范](UI_Dev.md)、[构建与测试](building.md)、[资产管理](assets.md)、[第三方项目](third_party.md)、[第三方组件声明](../THIRD_PARTY_NOTICES.md)

---

## 1. 背景与当前诊断基线

对当前 Parergon（Avalonia 12.1.0 + Skia + `Inter 4.1` 回退系统中文）桌面字体链路进行 OpenType 表解析、底层 `Avalonia.Skia` / `TextOptions` 合并机制核查、全仓 XAML/C# 静态扫描以及 100% / 125% / 150% DPI 深浅双主题离线渲染实测后，确认存在以下核心问题：

1. **Windows 中文 `SemiBold (600)` 双重加粗与锯齿糊字（头号缺陷）**：
    - 全界面 XAML 显式声明 `FontWeight="SemiBold"` 共 **58 处**（覆盖窗口标题、页签、面板/分区标题、主要按钮、选中态），另有 `StudioPreviewOverlayControl.cs` 自绘富文本片段多处动态设置 `FontWeight.SemiBold`。
    - `Inter` 不含汉字，Windows 系统字体 `Microsoft YaHei UI` 仅有 `Light (290)`、`Regular (400)`、`Bold (700)` 三个字重；在 Avalonia 12.1 + Skia DirectWrite 下请求 `600` 时，中文错误回退至 `Microsoft YaHei (Weight=700)` 并叠加 `FontSimulations.Bold`（伪粗体双重加粗），导致度量跳变（Ascent `-2080` → `-2167`）、笔画粘连糊团与边缘毛刺（即使在 150% 高分屏下仍明显）。
    - 请求 `Medium (500)`（XAML 显式声明 **16 处** + 自绘标尺多处）时，英文命中 `Inter Medium (500)`，中文退回 `Microsoft YaHei UI (400)`，造成中英文混排粗细断层。
2. **渲染管线在低分屏与 Linux 端不够理想，且子控件本地 `TextOptions` 存在遮蔽隐患**：
    - `UiRenderingOptions` 全局固定为 `TextRenderingMode.Antialias` + `TextHintingMode.Strong`（映射至 `SKFontHinting.Full`、`ForceAutoHinting = false`）。Windows 100% 浅色屏小字锐度弱于 ClearType；Linux FreeType 下 `SKFontHinting.Full` 强微调极易导致字距抖动、圆弧/斜线锯齿及笔画粗细突变。
    - `Typography.axaml` 同时在 `:is(TopLevel)`、`:is(TemplatedControl)` 与 `:is(TextBlock)` 上启用了 `UiRenderingOptions.IsEnabled="True"`，导致每个子控件都在本地写入了 `TextRenderingMode.Antialias`；在 Avalonia 12.1 的 `TextOptions.MergeWith(parent)` 机制下，子控件非 `Unspecified` 的本地值会 **100% 屏蔽父级 `TopLevel` 下发的渲染模式**。
    - `app/Program.cs` 未配置 `FontManagerOptions.FontFallbacks`；`app/app.manifest` 未显式声明 `PerMonitorV2` DPI 感知。
3. **等宽数字（`tnum`）底层正常但覆盖过窄**：
    - 实测 `Inter 4.1` 的 OpenType `tnum` 在 `TextBlock`、`SelectableTextBlock` 与 `TextBox`（`TextPresenter`）中全部生效，13px 下 `'0'`–`'9'` 严格对齐为 `8.430px`。
    - 当前仅在 `app/Themes/Controls.axaml` 的照片信息（EXIF）面板 **3 处**样式启用，大量复合数值输入框、裸 `TextBox` 数值框、颜色选择器 HEX/透明度、`SliderValueEditor` 读数与编辑框、计数徽标、状态栏进度/像素尺寸及溢出检查表未开启 `tnum`；Studio 自绘标注层的 `FormattedText` 亦不支持 `FontFeatures`。
4. **过小与半像素字号散落（全仓实测共 52 处 XAML + 11 处 C# 自绘）**：
    - XAML 现存 `< 12px` 与小数像素字号共 **52 处**：`FontSize="10"`（**4 处**）、`11`（**36 处**：含 `app/Themes/` 13 处 Setter 与 `app/Views/` 23 处行内属性）、`11.5`（**10 处**）、`12.5`（**2 处**）；在 100% DPI 下汉字低于 `12px` 易并笔发虚。
    - `app/Views/Studio/StudioPreviewOverlayControl.cs` 屏幕空间自绘层另硬编码 `InlineTagFontSize = 11.0d`（1 处）、标尺 `10d`（9 处）与分段刻度 `9d`（1 处）。
5. **展示级策展气质不足，且存量样式存在选择器优先级与共用耦合**：
    - Gallery 空舞台、Studio 开始页、关于页与品牌词标目前均使用同一无衬线小标题，缺乏“画廊墙”展示位与功能区的视觉层次区分。
    - 存量 `Workspace.axaml:7-9` 通过 `Grid.workspace-header TextBlock.brand-title` 将顶栏品牌词标强制覆写为 `Typography.SectionTitle`（`13px`）；`StudioView.axaml:242-244` 将空状态标题与 `HasDraft` 态的草稿名称共用了同一 `preview-empty-title` 样式类。
6. **存量 `Inter` 字体嵌入存在冗余体积**：
    - `app/Assets/Fonts/Inter/` 当前通过 `*.ttf` 通配符将全部 18 个静态 TTF（`7.55 MB`）嵌入主程序集；全仓 UI 实测 `0` 处使用 `FontStyle="Italic"` 或极端字重，其中 14 个字体文件（`~5.88 MB`）在 UI 中零使用。

> 核查备忘：原生水印引擎 `native/watermark_core/src/info_bar_text_renderer.cpp`（FreeType + HarfBuzz，`FT_LOAD_DEFAULT | FT_LOAD_NO_BITMAP` + `FT_RENDER_MODE_NORMAL`）独立读取 `assets/fonts/fonts.json` 注册字体（含可变 OTC `SourceHanSans-VF.otf.ttc` / `SourceHanSerif-VF.otf.ttc`）并采用 256 级灰度抗锯齿，无锯齿问题；本计划仅针对 Parergon 软件 UI 字体体系，不改动水印模板字体配置。

---

## 2. 已锁定的核心设计决策

以下方案已核验拍板，所有批次执行时须严格遵循：

### 2.1 三族字体架构（严守无衬线 / 衬线 / 等宽三族上限）

为确保真 TrueType 二次曲线轮廓（含完整 `glyf` 与 `gasp` 表）、内部 `name` 表族名与 `avares://` URI 严格一致，并 100% 规避对带 `Source` 保留字名（RFN）的 Adobe OTF 做子集修改带来的 SIL OFL 1.1 合规争议，内嵌中文字体统一采用同源的 **Google 官方静态 TrueType 版 `Noto Sans SC` / `Noto Serif SC`**，展示西文衬线采用 **Adobe 官方原版静态 TTF `Source Serif 4`（原样完整嵌入、不做修改）**：

| 字体角色 | 资源键 | 字族构成（按优先级） | 许可证 | 使用边界 |
| :--- | :--- | :--- | :--- | :--- |
| **主无衬线** | `Font.UI` | `Inter 4.1`（400/500/600/700 静态 TTF）→ **`Noto Sans SC`（思源黑体同源 TrueType，400/500/600/700 静态 TTF 子集）** → `Microsoft YaHei UI` → `PingFang SC` → `Noto Sans CJK SC` → `Source Han Sans SC` → `sans-serif` | SIL OFL 1.1 | 全部功能界面（导航、页签、按钮、表单、菜单、标签、检查器、状态栏、模板卡片名与数据面板，占界面 ~92%） |
| **展示衬线** | `Font.DisplaySerif` | **`Source Serif 4`（600 原版静态 TTF）** → **`Noto Serif SC`（思源宋体同源 TrueType，600 静态 TTF 子集）** → `Songti SC` → `Noto Serif CJK SC` → `Source Han Serif SC` → `SimSun` → `serif` | SIL OFL 1.1 | 仅限 5 处明确白名单展示/品牌锚点，严格隔离功能控件 |
| **等宽工具** | `Font.Monospace` | `Cascadia Mono` → `Consolas` → `Menlo` → `JetBrains Mono` → `DejaVu Sans Mono` → `Liberation Mono` → `Noto Sans Mono` → **`Noto Sans SC`（内嵌子集）** → `Microsoft YaHei UI` → `PingFang SC` → `Noto Sans CJK SC` → `monospace` | 平台系统 + SIL OFL 1.1 | 日志、诊断堆栈、版本号/路径/代码片段 |

> Avalonia 12.1 机制确认：实测 Avalonia 12.1 `FontFamily` 原生支持多段 `avares://` 复合声明（解析为 `compositefont:` 键并按序匹配各段内嵌集合与系统字体），可在同一 `FontFamily` 字符串中串联多个 `avares://Parergon/Assets/Fonts/<Dir>#<FamilyName>` 与系统兜底族名。

### 2.2 内嵌字体资产、字符集边界与体积对冲规范

- **按实际使用字重精准嵌入静态 TTF**：
    - `Inter 4.1`（存量瘦身对冲）：`app/Parergon.App.csproj` 由 `Assets\Fonts\Inter\*.ttf`（18 文件 `7.55 MB`）收敛为仅嵌入 UI 实际使用的 **4 个直立字重**（`Inter-Regular.ttf`、`Inter-Medium.ttf`、`Inter-SemiBold.ttf`、`Inter-Bold.ttf`，共 `~1.67 MB`），直接**净省 `~5.88 MB`**（仓库 `Inter/` 目录原始文件可按需清理未嵌入文件并同步 `Inter/README.md`，或仅在 `.csproj` 精确列出 4 个文件）；
    - `Noto Sans SC`：仅嵌入 UI 实际使用的 **4 个字重**（`Regular 400`、`Medium 500`、`SemiBold 600`、`Bold 700`），不嵌入 Thin / ExtraLight / Light / ExtraBold / Black；
    - `Noto Serif SC`：仅嵌入 **1 个字重**（`SemiBold 600`），避免 Regular 细横画在 100% 屏上发虚；
    - `Source Serif 4`：原样完整嵌入官方 `SourceSerif4-SemiBold.ttf`（`SemiBold 600` 静态 TTF，`xHeight / capHeight ≈ 0.72`，与 `Inter 4.1` 的 `0.750` 骨架高度接近；原样不裁剪，约 `150–280 KB`，完全符合 `Source` RFN 条款）。
- **字符集裁剪、全仓实出文案并集与跨区符号剥离**：
    - 中文子集必含范围：**通用规范汉字表（8,105 字）** + 全角中文标点与常用 CJK 符号（`U+3000–U+303F`、`U+FF00–U+FFEF`）+ **全仓五类 UI 数据源实出中文字符并集**（扫描 `app/**/*.axaml`、`app/**/*.resx`、`app/**/*.cs`［含 `BuiltInThemes.cs` 等代码文案］、`templates/**/*.json`［内置模板中文名/描述/标签］、`assets/**/*.json`［样片与品牌展示文案］），确保软件自身 100% 中文文案零缺字；
    - **显式剥离 ASCII 拉丁基础区与西文度量符号**：从中文子集中显式排除 `U+0020–U+007F` 以及全仓高频西文/摄影/数学符号（`U+00A9 ©`、`U+00B0 °`、`U+00B2/00B3/00B9 ²³¹`、`U+00D7 ×`、`U+00F7 ÷`、`U+0192 ƒ`、`U+2190–U+2193 ←↑→↓`、`U+2212 −`、`U+2713 ✓` 等），保证英文、数字、`tnum` 与摄影参数符号 100% 由 `Inter 4.1`（或展示位的 `Source Serif 4`）独占渲染；对中西共用标点（`U+00B7 ·`、`U+2013/2014 –/—`、`U+2018–U+201D ‘’“”`、`U+2026 …`）保持首顺位西文字体一致，并在 Batch 3 渲染实景混排样本核验视觉间距；
    - **净体积增量预期**：`Noto Sans SC` 4 字重约 `7–10 MB` + `Noto Serif SC` 单字重约 `2.2–2.8 MB` + `Source Serif 4` 约 `0.2 MB` − `Inter` 冗余字重瘦身 `5.88 MB` ≈ **主程序集净增仅约 `3.5–7.1 MB`**；超出常用子集的罕见生僻汉字自动回退末尾系统字体，绝不出现缺字豆腐块。
- **合规红线**：全部新增内嵌字体须来自 **SIL OFL 1.1** 官方固定版本发布源，各自目录保留完整 `LICENSE.txt` 及可复现构建说明 `README.md`（含上游 URL、版本号/Commit SHA、`pyftsubset` 完整参数、字符集说明与生成文件 SHA-256），严禁打包 `PingFang SC` 或非开源协议商业字体。

### 2.3 衬线展示位白名单与清晰度红线

严格遵循 ~92/8 功能与展示切分及字号对比规则，**全仓仅以下 5 处允许使用 `Font.DisplaySerif`**，且必须解除两处既有样式耦合：

1. **顶栏品牌词标 `Parergon`**：`app/Views/Shell/MainWindow.axaml`（`brand-title`，纯英文 Wordmark，**`16px` `SemiBold`**，命中 `Source Serif 4`；**须同步移除 `app/Themes/Workspace.axaml:7-9` 对 `Grid.workspace-header TextBlock.brand-title` 的 `13px` 覆写**）；
2. **Gallery 空舞台主标题**：`app/Views/Gallery/GalleryView.axaml`（`preview-empty-title`，**`20px` `SemiBold`**）；
3. **Studio 开始页主标题**：`app/Views/Studio/StudioTemplateBrowserView.axaml`（`Studio_StartTitle`，独立切至 `display-title` **`22px` `SemiBold`**）；
4. **Studio 预览区空状态主标题**：`app/Views/Studio/StudioView.axaml:242`（`!HasDraft` 态的 `Studio_EmptyTitle`，`preview-empty-title` **`20px` `SemiBold`**；**须同步将同文件第 244 行 `HasDraft` 态的草稿名 `DraftDisplayName` 拆出改为 `Classes="panel-title"` `15px` `Font.UI`**）；
5. **设置 → 关于页产品名**：`app/Views/Settings/SettingsWindow.axaml:835`（`ProductName`，切至 `display-title` **`22px` `SemiBold`**）。

**黑名单禁令**：导航栏、页签、工具栏、面板/分区标题（`13–15px`）、按钮、表单、菜单、状态栏、EXIF 与检查器、加载态草稿名、**模板卡片名（`13px`）** 一律禁止使用衬线体。

### 2.4 渲染、DPI 与 `TopLevel` 抗锯齿继承架构

- **Hinting**：`UiRenderingOptions` 全局默认由 `TextHintingMode.Strong` 调整为 **`TextHintingMode.Light`**（Linux FreeType 从 `Full` 改为 `Slight + ForceAutoHinting`，Windows/macOS 轮廓更自然平滑）。
- **基于 `TopLevel` 渲染栈合并的自适应抗锯齿（修复子控件遮蔽问题）**：
    - **仅在 `:is(TopLevel)` 层级下发 `TextRenderingMode`**：覆盖 `MainWindow`、`SettingsWindow` 以及所有桌面独立弹层 `TopLevel`（`PopupRoot`：含 `Flyout`、`MenuFlyout`、`ContextMenu`、`ComboBox` 下拉与 `ToolTip`）；普通 `:is(TemplatedControl)` 与 `:is(TextBlock)` 的本地 `TextRenderingMode` 保持 `TextRenderingMode.Unspecified`（移除原有的子控件级 `Antialias` 覆写），确保渲染管线 `TextOptions.MergeWith(parent)` 正确继承所属 `TopLevel` 的模式；
    - **默认灰度策略**：深色主题、高 DPI（`RenderScaling > 1.25`）、macOS、Linux 下的 `TopLevel` 统一设置为 **`TextRenderingMode.Antialias`**；所有 `Font.DisplaySerif` 展示元素通过附加属性 `UiRenderingOptions.UseDisplaySerifRendering="True"` 在元素本地显式锁定 **`TextRenderingMode.Antialias`** + `TextHintingMode.Light`，彻底杜绝暗底/OLED/大号衬线彩边；
    - **Windows 浅色低分屏 ClearType 增强**：在 `UiRenderingOptions` 中为启用 `IsEnabled` 的 `TopLevel` 幂等挂载 `ScalingChanged` 与 `ActualThemeVariantChanged` 监听（并在 `TopLevel` 关闭或脱离视觉树时对称解绑防泄漏），仅当 **`OperatingSystem.IsWindows() && ActualThemeVariant == ThemeVariant.Light && RenderScaling <= 1.25`** 时将该 `TopLevel` 切换为 **`TextRenderingMode.SubpixelAntialias`**。
- **像素对齐与标准 Win32 SxS DPI Manifest**：保留 `BaselinePixelAlignment.Aligned`、`EdgeMode.Antialias`、`UseLayoutRounding="True"`；在 `app/app.manifest` 按微软 Win32 Side-by-Side 规范同时声明 `2005/WindowsSettings` `<dpiAware>true/pm</dpiAware>` 与 `2016/WindowsSettings` `<dpiAwareness>PerMonitorV2, PerMonitor</dpiAwareness>`。

### 2.5 等宽数字（`tnum`）与字号底线（含自绘层规范）

- **等宽数字精准全覆盖**：所有复合数值输入框、裸 `TextBox` 数值框、颜色选择器 HEX 与不透明度、`SliderValueEditor`（**同时覆盖显示态 `TextBlock.inspector-percentage-value` 与编辑态 `TextBox.slider-value-input`**）、检查器数值、EXIF 面板、照片/模板/Logo/大纲计数徽标、照片序号、底栏导出进度与像素尺寸、以及 Studio 多画幅溢出表统一启用 `UiRenderingOptions.UseTabularNumbers="True"`；`StudioPreviewOverlayControl.cs` 拖拽尺寸胶囊同步升级为带 `tnum` 的 `TextLayout`（或等效等宽数字度量）消除拖动时胶囊框呼吸抖动；普通说明文案与长文本不开启 `tnum`。
- **字号底线收口**：
    - XAML 全仓 **52 处** `< 12px` 与半像素字号逐项清零收口：彻底消灭全部 `10px`（4 处）、`11.5px`（10 处）、`12.5px`（2 处）；36 处 `11px` 中凡可能包含中文的按钮、标签、摘要、文件名、分组头与说明文案一律提升至 **`≥ 12px` 整数**；仅显式备案白名单内的纯英文/纯数字微徽标（如 `DEV`、版本号/日志等级/HEX 色值角标、单位符号 `%`/`du`、纯数字计数角标）可保留 `11px`；
    - `StudioPreviewOverlayControl.cs` 屏幕空间自绘层：`InlineTagFontSize`（含中文引导胶囊）由 `11.0d` 提升至 **`12.0d`**；画布外围纯数字/单位几何标尺刻度（原 `10d` / `9d`）统一核验提升至 `11.0d`（空间受限的交错细刻度最低不小于 `10.0d` 纯数字且纳入显式豁免说明）。

---

## 3. 分阶段实施路线与状态总览

严格遵循“**先构建合规静态 TTF 资产与渲染继承管线 → 第一时间渲染多 DPI 深浅主题对比图进行肉眼验收 → 再推进全界面 5 处衬线、全量 `tnum`、52+11 处字号收口 → 最后固化动态+静态棘轮契约测试与打包验收**”的顺序推进：

```mermaid
flowchart LR
    B1["Batch 1<br/>字体资产构建与 Inter 瘦身"] --> B2["Batch 2<br/>TopLevel 渲染管线与字体注册"]
    B2 --> B3["Batch 3<br/>多 DPI 像素对比图视觉验收"]
    B3 --> B4["Batch 4<br/>衬线白名单、全量 tnum 与字号收口"]
    B4 --> B5["Batch 5<br/>棘轮契约测试、打包合规与全量验收"]
```

| 批次 | 主题 | 关键产出 | 前置依赖 | 状态 |
| :--- | :--- | :--- | :--- | :--- |
| **Batch 1** | 开源字体资产筹备、全仓字符并集子集化与 `Inter` 嵌入瘦身 | `NotoSansSC`（4 字重）+ `SourceSerif4`（600 原版）+ `NotoSerifSC`（600）+ `Inter` 4 字重精准嵌入及溯源材料 | 无 | `[x]` 已完成 |
| **Batch 2** | `FontManagerOptions`、三族 `FontFamily`、`TopLevel` 自适应 `UiRenderingOptions` 与 `app.manifest` 升级 | 核心字体加载与无子控件遮蔽的 `TopLevel` 自适应抗锯齿管线就位 | Batch 1 | `[ ]` 待开始 |
| **Batch 3** | **视觉检查点**：100% / 125% / 150% 深浅双主题像素级对比验收 | 离线实机渲染对比图（含中西标点与 `Popup` 弹层）与 3x 放大切片，肉眼确认零锯齿、零双重加粗后放行 | Batch 2 | `[ ]` 待开始 |
| **Batch 4** | 5 处衬线白名单解耦落地、`tnum` 全工作区补齐与 52+11 处字号收口 | 展示标题、顶栏词标、全部复合/裸数值控件、自绘胶囊与紧凑容器防裁切统一收口 | Batch 3（验收通过） | `[ ]` 待开始 |
| **Batch 5** | 动态+静态棘轮契约测试、打包暂存测试与合规文档同步、全量构建验收 | 零伪粗体/`tnum`/`TopLevel` 渲染/XAML 源码守卫测试、`PackageStagingTests` 与安装包全绿 | Batch 4 | `[ ]` 待开始 |

---

## 4. 各批次详细开发内容

### Batch 1：开源字体资产筹备、全仓字符并集子集化与 `Inter` 嵌入瘦身

#### 目标
获取官方无 RFN 争议的 SIL OFL 1.1 静态 TrueType 字体文件，基于全仓五类数据源实出字符执行可复现的子集化与拉丁/西文符号剥离，同步收敛存量 `Inter` 嵌入范围对冲体积增量。

#### 开发清单
- [x] **筹备上游官方 SIL OFL 1.1 静态 TTF 源字体**：
    - `Noto Sans SC` 官方静态 TTF（Google Fonts 上游）：`Regular (400)`、`Medium (500)`、`SemiBold (600)`、`Bold (700)`；
    - `Source Serif 4` 官方静态 TTF（Adobe `source-serif` 上游）：`SourceSerif4-SemiBold.ttf`（`600`，原样完整保留不修改，核验其 `OS/2` 表 `xHeight / capHeight` 处于 `0.70–0.74` 区间）；
    - `Noto Serif SC` 官方静态 TTF（Google Fonts 上游）：`SemiBold (600)`。
- [x] **执行可复现的中文字体子集化与度量表校验**（使用 `fonttools` / `pyftsubset`，将构建参数与校验结果写入对应目录 `README.md`）：
    - 目标字符集：**通用规范汉字表 8,105 字** + 常用中文标点与全角符号（`U+3000–U+303F`、`U+FF00–U+FFEF`）+ **全仓五类 UI 数据源实出汉字并集**（自动扫描 `app/**/*.axaml`、`app/**/*.resx`、`app/**/*.cs`、`templates/**/*.json`、`assets/**/*.json`）；
    - **显式排除拉丁区与西文专属符号**：剥离 `U+0020–U+007F` 及 `U+00A9`、`U+00B0`、`U+00B2`、`U+00B3`、`U+00B9`、`U+00D7`、`U+00F7`、`U+0192`、`U+2190–U+2193`、`U+2212`、`U+2713` 等西文/摄影/数学符号，防止抢占 `Inter` 或 `Source Serif 4`；
    - 核验每个生成静态 TTF：包含真 TrueType `glyf` 表、`OS/2.usWeightClass` 精确为 `400 / 500 / 600 / 700`、`name` 表 `FamilyName` 统一为 `Noto Sans SC` / `Noto Serif SC`（确保 Avalonia 同族按 `FontWeight` 精确匹配）、`gasp` 表启用灰度与平滑策略、无损坏表项。
- [x] **组织字体目录并更新 `app/Parergon.App.csproj`（含存量 `Inter` 精准嵌入瘦身）**：
    - 新增 `app/Assets/Fonts/NotoSansSC/`（4 个 `.ttf` + `LICENSE.txt` + `README.md` 含来源、子集命令与 SHA-256）；
    - 新增 `app/Assets/Fonts/SourceSerif4/`（`SourceSerif4-SemiBold.ttf` + `LICENSE.txt` + `README.md`）；
    - 新增 `app/Assets/Fonts/NotoSerifSC/`（`NotoSerifSC-SemiBold.ttf` + `LICENSE.txt` + `README.md`）；
    - 更新 `app/Parergon.App.csproj`：
        1. 将 `<AvaloniaResource Include="Assets\Fonts\Inter\*.ttf" />` 替换为精确嵌入 `Inter-Regular.ttf`、`Inter-Medium.ttf`、`Inter-SemiBold.ttf`、`Inter-Bold.ttf` 4 个文件（净省 `~5.88 MB`）；
        2. 以 `<AvaloniaResource>` 嵌入 `NotoSansSC`、`SourceSerif4`、`NotoSerifSC` 下全部新增 `.ttf`；
        3. 以 `<None Update="Assets\Fonts\*\LICENSE.txt" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />` 保留各字体子目录许可证文件（按子目录相对路径天然隔离，无重名覆盖）。

#### 验证与验收标准
- Python / `fonttools` 校验脚本全部通过：所有嵌入 TTF 的 `usWeightClass`、`familyName`、`glyf`/`gasp` 表完整；全仓五类数据源实出汉字 100% 命中；ASCII `0-9/A-Z/a-z` 与已剥离西文符号在中文子集中 0 命中；主程序集净体积增量控制在预期范围内。

---

### Batch 2：字体注册、`TopLevel` 渲染管线重构与 DPI Manifest 升级

#### 目标
打通三族 `compositefont:` 字体资源与全局回退链，重构 `UiRenderingOptions` 消除子控件本地 `TextOptions` 遮蔽并支持全部 `Window` / `PopupRoot` 自适应抗锯齿，补全标准 Win32 SxS DPI Manifest。

#### 开发清单
- [ ] **更新 `app/Program.cs`**：
    - 在 `BuildAvaloniaApp()` 与 `InitializeCommandRendering()` 的 `FontManagerOptions` 中统一配置 `DefaultFamilyName`（`avares://Parergon/Assets/Fonts/Inter#Inter`）与 `FontFallbacks`（首项指向 `avares://Parergon/Assets/Fonts/NotoSansSC#Noto Sans SC`，后接跨平台系统 CJK 字体，确保脱离样式作用域的控件与 Headless 命令渲染均零伪粗体）。
- [ ] **更新 `app/Themes/Typography.axaml`**：
    - 更新 `Font.UI`：`avares://Parergon/Assets/Fonts/Inter#Inter, avares://Parergon/Assets/Fonts/NotoSansSC#Noto Sans SC, Microsoft YaHei UI, PingFang SC, Noto Sans CJK SC, Source Han Sans SC, sans-serif`；
    - 新增 `Font.DisplaySerif`：`avares://Parergon/Assets/Fonts/SourceSerif4#Source Serif 4, avares://Parergon/Assets/Fonts/NotoSerifSC#Noto Serif SC, Songti SC, Noto Serif CJK SC, Source Han Serif SC, SimSun, serif`；
    - 更新 `Font.Monospace`：`Cascadia Mono, Consolas, Menlo, JetBrains Mono, DejaVu Sans Mono, Liberation Mono, Noto Sans Mono, avares://Parergon/Assets/Fonts/NotoSansSC#Noto Sans SC, Microsoft YaHei UI, PingFang SC, Noto Sans CJK SC, monospace`；
    - 新增展示级字号令牌：`Typography.Display`（`20`）、`Typography.DisplayLarge`（`22`），调整 `Typography.Brand` 为 `16`；
    - 清理子控件冗余遮蔽：保留 `:is(TopLevel)` 上的 `themes:UiRenderingOptions.IsEnabled="True"`，移除或调整 `:is(TemplatedControl)` 与 `:is(TextBlock)` 上会写入非 `Unspecified` `TextRenderingMode` 的逻辑，使子控件通过渲染栈自然继承所属 `TopLevel` 的文本渲染选项。
- [ ] **重构 `app/Themes/UiRenderingOptions.cs`**：
    - 全局默认 `TextHintingMode` 由 `TextHintingMode.Strong` 改为 **`TextHintingMode.Light`**；
    - 新增附加属性 `UseDisplaySerifRenderingProperty`（或明确扩展 `UseNaturalTextProperty`）：当应用于 5 处展示衬线元素时，在元素本地显式设置 `TextRenderingMode.Antialias` + `TextHintingMode.Light`，强制阻断 `SubpixelAntialias` 继承；
    - 实现 **`TopLevel` 级 Windows 浅色低分屏自适应抗锯齿**：
        1. 当 `IsEnabled` 作用于 `TopLevel`（同时覆盖 `Window` 与 `PopupRoot` 等独立弹层）时，按 `OperatingSystem.IsWindows() && topLevel.ActualThemeVariant == ThemeVariant.Light && topLevel.RenderScaling <= 1.25` 动态设置 `TextOptions.SetTextRenderingMode(topLevel, shouldUseClearType ? TextRenderingMode.SubpixelAntialias : TextRenderingMode.Antialias)`，并设置 `TextHintingMode.Light`、`BaselinePixelAlignment.Aligned` 与 `EdgeMode.Antialias`；
        2. 幂等订阅 `topLevel.ScalingChanged` 与 `topLevel.ActualThemeVariantChanged`，并在 `Window.Closed` / `DetachedFromVisualTree` 或 `IsEnabled=false` 时对称解绑事件处理器，杜绝反复弹出 `Flyout` / `ComboBox` 引起的内存泄漏；
        3. 若 `IsEnabled` 被设置在非 `TopLevel` 的普通 `Visual` 上，其 `TextRenderingMode` 保持 `TextRenderingMode.Unspecified`（不遮蔽父级 `TopLevel`）。
- [ ] **补全 `app/app.manifest`（遵循 Win32 SxS 双命名空间规范）**：
    - 在 `<assembly>` 内新增 `<asmv3:application xmlns:asmv3="urn:schemas-microsoft-com:asm.v3"><asmv3:windowsSettings>`，同时声明 `<dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true/pm</dpiAware>` 与 `<dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2, PerMonitor</dpiAwareness>`。

#### 验证与验收标准
- 项目编译零警告，桌面窗口（验证 Win32 SxS 清单无启动异常）、`Flyout` 弹层与 Headless 渲染管线均正常加载 3 族字体；
- 在 Avalonia 运行时核验 `FontManager.Current.TryMatchCharacter`：`Font.UI` 的 `400 / 500 / 600 / 700` 英文命中 `Inter`、中文命中内嵌 `Noto Sans SC` 且 `FontSimulations == None`；`Font.DisplaySerif` 的 `600` 英文命中 `Source Serif 4`、中文命中内嵌 `Noto Serif SC` 且 `FontSimulations == None`；
- 核验 `TopLevel` 在浅色 1.0x/1.25x 与深色/1.5x 间切换时，`TextOptions.GetTextRenderingMode(topLevel)` 实时切换，且普通子 `TextBlock` 本地值为 `Unspecified`。

---

### Batch 3：视觉检查点 — 多 DPI 深浅双主题像素级对比验收

#### 目标
在批量修改全界面控件样式之前，第一时间用真实 Avalonia 12.1 + Skia 管线渲染全套对比样本，供肉眼审视清晰度、锯齿情况、中西文及标点混排协调度、弹层一致性与衬线展示感，确认满意后再进入 Batch 4。

#### 开发清单
- [ ] 编写临时离线视觉验收工具（置于 scratch 目录，不污染仓库），使用改造后的真实 `App` 字体资源与 `UiRenderingOptions` 渲染以下对比矩阵：
    - **分辨率/缩放**：`100%`（1.0x）、`125%`（1.25x）、`150%`（1.5x）；
    - **主题**：深色（`Dark`）与浅色（`Light`，验证 Windows 1.0x/1.25x 下 `SubpixelAntialias` 与 1.5x 下 `Antialias` 的真实像素表现）；
    - **样本内容**：
        1. `Font.UI` 4 个字重（`Regular 400` / `Medium 500` / `SemiBold 600` / `Bold 700`）在 `12 / 13 / 15px` 下的中英文、数字与高频符号（`ƒ/2.8 · 1/250s · ISO 400 · 6000 × 4000 · “引号” · 「卡片」 — 省略…`）混排，确认原 `SemiBold` 糊字与 `Medium` 断层彻底消失且标点间距自然；
        2. `tnum` 等宽数字对比（多行快门、光圈、ISO、日期、百分比与像素尺寸纵向对齐）；
        3. `Font.DisplaySerif` 5 处展示位实景模拟（`32px` 顶栏内 `18×18` 图标 + `16px` `Parergon` 词标光学对齐、`20px` Gallery 空舞台标题 + `12px` 引导语、`22px` Studio 开始页标题 + `12px` 副标题、`22px` 关于页 `Parergon` + 版本徽标）；
        4. 生成 3x 最近邻像素放大切片，逐像素检查横竖撇捺、圆弧字母与衬线饰角边缘是否平滑无锯齿、暗底与大号衬线标题零彩边。
- [ ] 展示渲染对比图给用户验收，根据肉眼反馈微调字重/字号/行高或垂直偏移（如必要）后再启动 Batch 4。

#### 验证与验收标准
- 100% / 125% / 150% 深浅双主题下：中文 `SemiBold` 笔画清晰锐利无糊团，衬线展示标题横画清晰无锯齿且与顶栏图标垂直居中协调，暗色主题与衬线大字零彩边，`tnum` 数字严格垂直对齐，获用户确认通过。

---

### Batch 4：衬线白名单解耦落地、`tnum` 全工作区补齐与 52+11 处字号收口

#### 目标
将验证通过的字体体系、5 处衬线白名单（解除既有样式耦合）、全量等宽数字与字号底线精确落到全应用主题、视图与 Studio 自绘层中，确保高危紧凑容器无文本裁切且零布局回归。

#### 开发清单

##### 4.1 衬线展示位精准落地与耦合拆分（严格限 5 处白名单）
- [ ] 在 `app/Themes/Typography.axaml` 新增 `TextBlock.display-title`（`{DynamicResource Typography.DisplayLarge}` `22px`），调整 `TextBlock.preview-empty-title`（`{DynamicResource Typography.Display}` `20px`）与 `TextBlock.brand-title`（`{DynamicResource Typography.Brand}` `16px`），统一绑定 `FontFamily="{DynamicResource Font.DisplaySerif}"`、`FontWeight="SemiBold"` 与 `themes:UiRenderingOptions.UseDisplaySerifRendering="True"`。
- [ ] **解除两处存量样式冲突**：
    - 移除 `app/Themes/Workspace.axaml:7-9` 中将 `Grid.workspace-header TextBlock.brand-title` 强制锁回 `Typography.SectionTitle`（`13px`）的覆写样式；
    - 将 `app/Views/Studio/StudioView.axaml:244`（`IsVisible="{Binding HasDraft}"` 的用户草稿名 `DraftDisplayName`）的 `Classes` 由 `preview-empty-title` 改为 `panel-title`（保持 `15px` `Font.UI` `SemiBold`）。
- [ ] 精准应用并核验 5 处白名单视图容器留白与行高：
    1. `app/Views/Shell/MainWindow.axaml:37`：`brand-title`（`16px`，核验 `32px` 标题栏内与左侧 `18×18` 圆角 Logo 的光学垂直居中）；
    2. `app/Views/Gallery/GalleryView.axaml:245`：`preview-empty-title`（`20px`）；
    3. `app/Views/Studio/StudioTemplateBrowserView.axaml:90`：`Studio_StartTitle` 切至 `Classes="display-title"`（`22px`）；
    4. `app/Views/Studio/StudioView.axaml:242`：`!HasDraft` 态 `Studio_EmptyTitle` 保持 `Classes="preview-empty-title"`（`20px`）；
    5. `app/Views/Settings/SettingsWindow.axaml:835`：关于页 `ProductName` 切至 `Classes="display-title"`（`22px`，移除硬编码 `FontSize="20"`）。

##### 4.2 等宽数字（`tnum`）全工作区无遗漏补齐
- [ ] **复合输入与滑块控件**（`app/Themes/CompositeInputs.axaml`、`app/Themes/Controls.axaml`、`app/Views/Controls/BlockColorPicker.axaml`）：
    - 为 `TextBox.composite-input-box` 启用 `UseTabularNumbers="True"`（覆盖 `UnitNumberField`、`FontSizeEditor`、`LogoSizeEditor`、`SizeModeEditor`、`ColorModeEditor` HEX 输入）；
    - 为 `TextBox.gallery-color-hex`（`ColorField`）启用 `UseTabularNumbers="True"`；
    - 为 **`SliderValueEditor` 双态样式**——`TextBlock.inspector-percentage-value`（`Controls.axaml:517` 显示态）与 `TextBox.slider-value-input`（`SliderValueEditor.axaml:17` 编辑态）同时启用 `UseTabularNumbers="True"`；
    - 为 `BlockColorPicker.axaml` 中的 `TextBox.block-color-well-input`（`ColorHexInput` + `ColorAlphaInput`）以及顶部实时色值 `ColorPreviewLabel`、`ColorPreviewAlphaLabel` 启用 `UseTabularNumbers="True"`。
- [ ] **通用排版、状态栏与筛选计数**（`app/Themes/Typography.axaml`、`app/Views/Shell/MainWindow.axaml`、`app/Views/Shared/TemplateLibraryFiltersView.axaml`）：
    - 为 `TextBlock.inspector-value`、`TextBlock.metadata-value`、`TextBlock.export-summary` 启用 `UseTabularNumbers="True"`；
    - 为 `MainWindow.axaml` 底部状态栏的导出进度 `GalleryStatusBarExportProgress` 与照片尺寸 `GalleryStatusBarDimensions` 启用 `UseTabularNumbers="True"`；
    - 为 `TemplateLibraryFiltersView.axaml:17` 的分类计数 `CountLabel` 启用 `UseTabularNumbers="True"`。
- [ ] **Gallery 与 Studio 裸数值框、计数徽标与溢出表**（`app/Themes/Gallery.axaml`、`app/Themes/Studio.axaml` 及对应视图）：
    - Gallery：为 `TextBox.gallery-typography-size`、`TextBox.gallery-inline-number`、`GalleryFieldEditorView.axaml:216` 块级数值框（`IsBlockNumber`）、`TextBlock.gallery-photo-position`（照片序号）、`TextBlock.photo-panel-count`、**`TextBlock.photo-panel-summary`**（底栏 `已选 / 总数`）及 `Border.gallery-logo-count TextBlock` 启用 `UseTabularNumbers="True"`；
    - Studio：为 `StudioCanvasInspectorView.axaml` 中的 `StudioWidenRatioInput`（第 157 行）、覆盖层双值框 `StudioOverlayOffsetXInput`/Y（第 260/262 行）与 `StudioOverlayInsetXInput`/Y（第 283/285 行）、溢出表表头比例 `OverflowRatios[0..3]`（第 329–332 行）与单元格数值（第 344 行），`StudioObjectInspectorView.axaml:123` 中的无单位行高框 `StudioStyleLineHeight`，以及 `Studio.axaml:213` 的 `Border.outline-card-badge TextBlock` 启用 `UseTabularNumbers="True"`；
    - Studio 自绘标注层（`app/Views/Studio/StudioPreviewOverlayControl.cs`）：将拖拽与标尺数值标签由无特性支持的 `FormattedText` 升级为带 `tnum` `FontFeatures` 的 `TextLayout`（或等效固定数字前进量渲染），消除实时拖动间距/内边距手柄时尺寸胶囊框的宽度抖动。

##### 4.3 全仓 52 处 XAML + 11 处自绘 `< 12px` 与半像素字号收口及紧凑容器防裁切核验
- [ ] **彻底清零全部 `10px`（4 处）、`11.5px`（10 处）、`12.5px`（2 处）**：
    - `10px`（4 处）：`TemplateLibraryCardView.axaml:13-14`（`TagsText` 含中文标签、`VersionLabel`）提升至 `12px`；`CompositeInputs.axaml:61`（`TextBlock.composite-input-unit`，纯英文单位 `du`/`%`）与 `Gallery.axaml:643`（`Border.gallery-logo-count TextBlock`，纯数字角标）提升至 `11px` 纯西文/数字微徽标白名单（或 `12px` 并同步调整胶囊高度）；
    - `11.5px`（10 处）：`Controls.axaml:1031`（`image-data-group-title`）、`Controls.axaml:1077`（`image-data-modified-badge`）、`SettingsWindow.axaml:418,506,512`、`DiagnosticDetailCardView.axaml:85`、`MainWindow.axaml:387,402,409,418` 全部归位至整数 **`12px`**；
    - `12.5px`（2 处）：`Studio.axaml:459`（`Button.studio-sample-menu-item`）与 `MainWindow.axaml:371`（`UpdateDialogReleaseNotes`）全部归位至整数 **`12px` 或 `13px`**。
- [ ] **分类收口全部 36 处 `11px`（`app/Themes/` 13 处 + `app/Views/` 23 处）**：
    - **所有含中文或用户可读名称/说明的样式与控件一律提升至 `12px`**：包括 `Controls.axaml:955,967,1057,1091,1104`（EXIF 子标签/添加品牌按钮/分组状态徽标/提示语）、`Gallery.axaml:240,655`（缩略图文件名 `filmstrip-name`、品牌名 `gallery-logo-caption`）、`Studio.axaml:214,440`（大纲“卡片”徽标 `outline-card-badge`、标注密度分段 `studio-density-segment`）、`Workspace.axaml:193,246`（状态栏按钮 `status-bar-action`、诊断复制按钮 `diagnostic-flyout-copy`）、`BlockColorPicker.axaml:213`（自动对比度中文提示）、`SettingsWindow.axaml:675`（主题预设“内置/自定义”徽标 `BadgeText`）、`TemplateLibraryCardView.axaml:10-11`（模板卡片 `DetailLabel` 与 `Description`）、`DiagnosticDetailCardView.axaml:51,65,76`（路径/上下文/技术详情中文小标题）、`StudioCanvasInspectorView.axaml:17,24,34,41`（四边布局中文摘要）；
    - **显式备案允许保留 `11px` 的纯英文/纯数字微徽标白名单**（须在 Batch 5 静态守卫测试中精确登记选择器/位置，严禁无备案新增）：
        1. 顶栏与关于页 `DEV` / 新版本号等宽胶囊（`MainWindow.axaml:61,78`、`SettingsWindow.axaml:389,856`）；
        2. 主题页三色十六进制只读角标（`SettingsWindow.axaml:717,734,751`，`Font.Monospace` `#RRGGBB`）；
        3. 输入框内嵌纯单位符号与纯数字计数胶囊（`CompositeInputs.axaml:61` `composite-input-unit`、`Controls.axaml:933` `image-data-affix`、`Controls.axaml:1044` `image-data-count-pill`、`Gallery.axaml:643` `gallery-logo-count`、`BlockColorPicker.axaml:193,259` 透明度 `%`、`TemplateLibraryFiltersView.axaml:17` 纯数字计数、`DiagnosticDetailCardView.axaml:23` 时间戳、`StudioCanvasInspectorView.axaml:344` `44px` 窄溢出数值格）。
- [ ] **同步收口 `StudioPreviewOverlayControl.cs` 自绘层字号**：
    - 将含中文名称的内联胶囊字号 `InlineTagFontSize`（第 63 行）由 `11.0d` 提升至 **`12.0d`**；
    - 核验外围纯数字 `du` 标尺刻度（原 `10d` 9 处、`9d` 1 处），将常规标尺读数提升至 `11.0d`（仅极窄交错段刻度保留 `10.0d` 纯数字并写入自绘常量注释备案）。
- [ ] **逐一核验 5 处高危固定高度/窄宽容器防裁切**（兼测 `zh-CN` 与 `en-US` 双语言）：
    1. `27px` 底部状态栏内 `Height="20"` 的 `Button.status-bar-action`（`Workspace.axaml:187`）；
    2. `Width="240"` 浮层内四等分的 `RadioButton.studio-density-segment`（`Studio.axaml:435`，重点验证 `en-US` 下 `"Standard"` / `"Detailed"` 在 `12px` 下不截断，必要时将浮层宽度由 `240` 放宽至 `264`）；
    3. `Height="16"` 的 `Border.gallery-logo-count`（`Gallery.axaml:632`，升至 `11px` 后核验上下留白，必要时微调为 `MinWidth="18" Height="18"`）；
    4. `Width="44"` 的 Studio 多画幅溢出表单元格（`StudioCanvasInspectorView.axaml:343`）；
    5. EXIF 面板 `MinHeight="22"` / `LineHeight="17"` 字段行与 `Height="26"` 分组折叠头（`Controls.axaml:121,719`）。

#### 验证与验收标准
- 现有全部 UI 布局与交互契约测试（含三栏几何、设置窗口、EXIF 面板、复合输入、颜色选择器、Studio 视图与自绘标注测试）在 `zh-CN` 与 `en-US` 下零回归通过；
- 全仓 XAML 零 `10px / 11.5px / 12.5px` 残留，无任何含中文的 `< 12px` 样式或自绘胶囊。

---

### Batch 5：棘轮契约测试、打包合规同步与全量构建验收

#### 目标
将字体零伪粗体、等宽数字、`TopLevel` 渲染继承与 XAML 源码字号/衬线白名单固化为自动化棘轮（Ratchet）契约测试，同步打包暂存校验与第三方许可证声明，跑通全量构建与安装包工作流。

#### 开发清单
- [ ] **新增 UI 字体、渲染与源码静态守卫契约测试**（`tests/Parergon.TemplateContractTests/UiTypographyRenderingTests.cs`）：
    1. **字重零伪粗体守卫**：遍历 `Font.UI` 在 `Normal (400)`、`Medium (500)`、`SemiBold (600)`、`Bold (700)` 下对英文与常用中文字符的 `TryMatchCharacter` 解析结果，断言英文命中 `Inter`、中文命中内嵌 `Noto Sans SC`、且 **`FontSimulations == FontSimulations.None`**；
    2. **衬线展示字族守卫**：断言 `Font.DisplaySerif` 在 `SemiBold (600)` 下英文命中 `Source Serif 4`、中文命中内嵌 `Noto Serif SC`、且 `FontSimulations == FontSimulations.None`；
    3. **生僻字兜底跨平台守卫**：选取不在 8,105 通用规范汉字表内、但位于 BMP/GBK 基础区的传统/异体汉字（如 `碁`、`裏`、`衞`），在主机系统装有任意 CJK 系统字体时断言成功回退且不落回 `.notdef`（对无任何系统 CJK 字体的最小化 Linux CI 环境先做 `SystemFonts` 探测以避免假失败）；
    4. **等宽数字（`tnum`）全控件守卫**：在真实样式树下实例化并测量 `UnitNumberField`、`FontSizeEditor`、`SliderValueEditor`（显示态与编辑态）、`ColorField`、`BlockColorPicker` 输入框及 `SelectableTextBlock.image-data-value` 中 `"11111111"` 与 `"88888888"` 的排版宽度，断言严格相等；
    5. **`TopLevel` 渲染继承与防遮蔽守卫**：
        - 验证 `Window` 与弹出 `PopupRoot`（`Flyout`）默认应用 `TextHintingMode.Light`、`BaselinePixelAlignment.Aligned`、`EdgeMode.Antialias`；
        - 验证深色主题或 `RenderScaling > 1.25` 时 `TopLevel` 的 `TextOptions.GetTextRenderingMode` 为 `Antialias`，Windows + 浅色主题 + `RenderScaling <= 1.25` 时切换为 `SubpixelAntialias`；
        - 验证普通子 `TextBlock` / `TemplatedControl` 的本地 `TextOptions.GetTextRenderingMode` 恒为 `Unspecified`（不遮蔽 `TopLevel`），而 5 处 `Font.DisplaySerif` 控件本地显式锁定为 `Antialias`；
    6. **XAML 源码静态棘轮守卫**（仿照 `ArchitectureDependencyGuardTests` 扫描 `app/**/*.axaml`）：
        - 断言全仓引用 `Font.DisplaySerif` / `display-title` / `preview-empty-title` / `brand-title` 的位置精确等于 5 处展示白名单，严防衬线体扩散至功能控件；
        - 断言全仓 `0` 处存在 `< 11px` 或小数像素 `FontSize`（如 `10`、`11.5`、`12.5`），且所有 `FontSize="11"` / `Value="11"` 精确匹配显式备案的纯西文/数字微徽标白名单；
    7. **架构护栏**：确保 `ArchitectureDependencyGuardTests` 全绿无新增豁免。
- [ ] **同步打包脚本、打包暂存测试与第三方合规文档**：
    - 更新 `cmake/PackageCommon.cmake`：在 `license_files` 中补充 `app/Assets/Fonts/NotoSansSC/LICENSE.txt`、`app/Assets/Fonts/SourceSerif4/LICENSE.txt`、`app/Assets/Fonts/NotoSerifSC/LICENSE.txt`；
    - 更新 **`tests/packaging/PackageStagingTests.cmake`**：在暂存产物必填文件断言列表中同步补充上述 3 个新增字体的 `licenses/app/Assets/Fonts/.../LICENSE.txt` 校验项；
    - 更新 `THIRD_PARTY_NOTICES.md`：补充 `Noto Sans SC`、`Source Serif 4`、`Noto Serif SC` 的固定版本、用途与 SIL OFL 1.1 许可证路径，同步更新 `Inter 4.1` 嵌入说明；
    - 更新 `docs/UI_Dev.md`（同步三族字体体系、5 处展示衬线白名单与黑名单红线、`Typography.Display` 20/22 字号规范、全量 `tnum` 规则与 `TopLevel` 自适应抗锯齿策略）并核查 `docs/third_party.md`。

---

## 5. 全阶段收口验收清单

全部批次完成后，按顺序执行最终整体验证：

- [ ] **完整 CMake / CTest 工作流（含原生单测与 `PackageStagingTests`）**：
    ```powershell
    cmake --preset debug-tests
    cmake --build --preset debug-tests --target parergon_test
    ctest --preset debug-tests --output-on-failure
    ```
- [ ] **托管契约测试、发布脚本单测与更新库单测**：
    ```powershell
    dotnet test tests/Parergon.Updates.Tests/Parergon.Updates.Tests.csproj
    dotnet test tests/Parergon.TemplateContractTests/Parergon.TemplateContractTests.csproj
    python -m unittest discover -s tests/release -v
    ```
- [ ] **Release 构建与 Windows 安装包契约验证**：
    ```powershell
    cmake --workflow --preset release
    cmake --workflow --preset package-win-x64
    ```
- [ ] **文档、许可证与实机视觉最终核对**：确认安装包 `licenses/` 目录、`THIRD_PARTY_NOTICES.md`、`docs/UI_Dev.md`、各字体目录 `README.md` / `LICENSE.txt` 完整无误，且 100% / 125% / 150% 深浅双主题实机/离线截图均清晰锐利无锯齿。
