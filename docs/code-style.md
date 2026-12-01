# 代码与格式规范

整理日期：`2026-11-22`。本文汇总 `Parergon` 仓库中各类编程语言与数据文件的版本基线、风格约定、自动化配置及校验命令。构建与环境配置见[构建指南](building.md)，整体分层与互操作边界见[图像核心](image.md)，UI 设计与组件规范见[界面开发](UI_Dev.md)。

规范落地的核心原则是**“机器管格式、文档管意图，配置即单一真源（SSOT）”**：所有缩进、换行、括号、空格与基础命名由根目录配置文件与工具强制约束，本文档重点说明设计边界、跨语言通则与工具无法覆盖的语义规范。

## 一、语言版本与规范总览

| 语言 / 文件类型 | 版本 / 标准基线 | 缩进 / 行宽 / 换行 | 大括号与核心风格 | 配置真源 | 检查 / 格式化工具 |
| --- | --- | --- | --- | --- | --- |
| **C#**（`.cs`） | **C# 14.0** / **.NET 10**（`net10.0`，SDK `10.0.100`） | 4 空格 / LF | **Allman**（全换行，强制大括号，file-scoped `namespace`，ReSharper 纵列对齐） | [`.editorconfig`](../.editorconfig)、[`Directory.Build.props`](../Directory.Build.props) | `jb cleanupcode`、ReSharper（VS Code）、`dotnet format` |
| **Avalonia XAML**（`.axaml`） | **Avalonia 12.1.0** + **Semi.Avalonia 12.1.0.1** | 4 空格 / 100 列 / LF | 编译绑定（`x:DataType`）、按组排序属性、`/>` 前留空格 | [`Settings.XamlStyler`](../Settings.XamlStyler)、[`.editorconfig`](../.editorconfig) | `dotnet xstyler` |
| **C++**（`.cpp` / `.h`） | **C++20**（`cxx_std_20`，关闭编译器扩展） | 4 空格 / 100 列 / LF | **K&R 拓展**（函数 `{` 换行，其余同行）；`*`/`&` 右对齐；纵列对齐 | [`.clang-format`](../.clang-format)、[`.clang-tidy`](../.clang-tidy) | `clang-format`、`clang-tidy` |
| **C**（`.c` / `.h`） | **C11**（`C_STANDARD 11`，严格模式） | 4 空格 / 100 列 / LF | **K&R 拓展**（函数 `{` 换行，其余同行）；`*` 右对齐；纵列对齐 | [`.clang-format`](../.clang-format)、[`.clang-tidy`](../.clang-tidy) | `clang-format`、`clang-tidy` |
| **CMake**（`CMakeLists.txt` / `.cmake`） | 根要求 **3.25+**（Presets v6）；`native/` 为 **3.20+** | 4 空格 / 100 列 / LF | 命令小写、关键词大写、显式作用域前缀 | [`.gersemirc`](../.gersemirc)、[`.editorconfig`](../.editorconfig) | `gersemi` |
| **Python**（`.py`） | 兼容 **3.9+**（推荐 **3.10+**，CI 为 3.12） | 4 空格 / 100 列 / LF | 双引号、`from __future__ import annotations`、完整类型注解 | [`pyproject.toml`](../pyproject.toml)、[`.editorconfig`](../.editorconfig) | `ruff format`、`ruff check` |
| **Inno Setup**（`.iss`） | **Inno Setup 6.3+** | 4 空格 / LF | 分节声明，路径与版本由 CMake 注入 | [`.editorconfig`](../.editorconfig) | 人工评审 |
| **JSON / YAML / XML / Plist** | 标准格式；模板 JSON 遵循 `formatVersion: 10` | 4 空格 / LF | `templates/template.schema.json` 为脚本生成，禁止手改 | [`.editorconfig`](../.editorconfig)、[`.gitattributes`](../.gitattributes) | 编辑器自动格式化 |
| **Markdown**（`.md`） | GitHub Flavored Markdown | 4 空格 / LF（保留行尾空格规则） | 按稳定主题归档，见[构建指南](building.md#阅读入口) | [`.editorconfig`](../.editorconfig) | 人工评审 |

## 二、跨语言通则

1. **编码与换行符**：仓库所有自有文本文件统一使用 **UTF-8（无 BOM）**、**LF（`\n`）** 换行与**文件末尾单个换行**；[`.gitattributes`](../.gitattributes) 与 [`.editorconfig`](../.editorconfig) 共同锁定该约束。
2. **统一 4 空格缩进**：所有编程语言、配置文件、标记文件与脚本统一使用 **4 空格缩进**，严禁混入 Tab。
3. **行宽与换行**：C/C++、CMake、Python、XAML 属性行与新建/编辑代码均以 **100 列** 为上限；长表达式在二元操作符或逻辑边界处断开，优先保证阅读扫描清晰度。
4. **注释原则**：
    - 注释应解释**为什么（Why）**、前提假设、不变量、所有权与边界条件，避免复述代码字面含义。
    - 公开 API 建议使用规范的文档注释（C# 使用 `/// <summary>`，C/C++ 头文件使用 `/// <summary>`，Python 使用模块/函数 docstring）；项目现有英文与中文注释保持各自上下文一致，避免在同一文件内无故混杂修改无关注释。
5. **严格隔离第三方与生成产物**：
    - `third_party/**` 下的上游源码（如 `nlohmann/json`、`zlib`、`libpng`、`libjpeg-turbo`、`Little CMS`、`FreeType`、`HarfBuzz`、`LunaSVG`、`ExifTool`）**严禁格式化或改写**；[`.editorconfig`](../.editorconfig)、[`.gitattributes`](../.gitattributes)、[`pyproject.toml`](../pyproject.toml) 与 [`.clang-tidy`](../.clang-tidy) 均已配置排除。
    - `build/` 与 `artifacts/` 为构建输出与临时产物，不纳入代码规范检查范围。

## 三、C# 14 / .NET 10 规范

### 1. 编译与项目基线

由 [`global.json`](../global.json)、[`Directory.Build.props`](../Directory.Build.props) 与 [`Directory.Packages.props`](../Directory.Packages.props) 集中控制：

- SDK 固定为 `.NET 10`（`10.0.100`，`rollForward: latestFeature`，不接受预览版）；目标框架 `net10.0`。
- 全局开启 `<Nullable>enable</Nullable>`、`<ImplicitUsings>enable</ImplicitUsings>`、`<LangVersion>14.0</LangVersion>`、`<Deterministic>true</Deterministic>`。
- [`app/Parergon.App.csproj`](../app/Parergon.App.csproj) 默认开启 `<AvaloniaUseCompiledBindingsByDefault>true</AvaloniaUseCompiledBindingsByDefault>` 与 `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`。
- 所有 NuGet 包版本统一在 [`Directory.Packages.props`](../Directory.Packages.props) 中声明（中央包管理），具体子项目禁止写死版本号。

### 2. 排版与语法约束（对应 [`.editorconfig`](../.editorconfig)）

- **Allman 风格**：类、结构、命名空间（如使用块式）、方法、属性访问器与所有控制流（`if`、`else`、`catch`、`finally`、`for`、`foreach`、`while`、`switch`、`try`）的左大括号 `{` **一律独占新行**；对象初始化器与匿名类型成员逐行换行。
- **强制大括号**：所有 `if` / `else` / `for` / `foreach` / `while` 语句**必须带大括号**（`csharp_prefer_braces = true:warning`），禁止单行无括号控制语句（如 `if (...) return;`）。
- **命名空间与 `using`**：
    - 统一使用文件范围命名空间（`namespace Parergon.App...;`）。
    - `using` 指令置于命名空间外部，`System.*` 命名空间排在最前（`dotnet_sort_system_directives_first = true`），不留空行分隔组。
- **ReSharper 纵列对齐（对应 [`.editorconfig`](../.editorconfig)）**：
    - 通过 JetBrains ReSharper 引擎（VS Code ReSharper 扩展与命令行 `jb cleanupcode` 共用）开启相邻行的**字段、属性、局部变量及赋值/初始化器**列对齐（`resharper_csharp_int_align_fields/properties/variables/assignments = true` 及 `fix_in_adjacent = true`）；**遇空行自动断开对齐组**。
    - 方法参数、行尾注释与 `switch` 分支列对齐暂不启用；为避免 `dotnet format` 冲掉 ReSharper 排出的列对齐空格，Roslyn 的 `csharp_space_around_binary_operators` 与 `csharp_space_around_declaration_statements` 设为 `ignore`。
- **`var` 使用**：类型在右侧明显可见时（如 `new Foo()`、字面量转换或显式构造）使用 `var`；内置基础类型及右侧不明显时优先写明具体类型。

### 3. 命名规范

| 符号类别 | 命名风格 | 示例 | 备注 |
| --- | --- | --- | --- |
| 命名空间、类、结构体、枚举、记录、方法、属性、事件 | `PascalCase` | `TemplateLibraryRepository` | 公开成员必须写明访问修饰符 |
| 接口 | `I` + `PascalCase` | `ITemplateLibraryRepository` | 警告级别强制约束 |
| 泛型类型参数 | `T` + `PascalCase` | `TResult`、`TViewModel` | 建议保留语义后缀 |
| 常量（`const`）与私有/内部 `static readonly` 字段 | `PascalCase` | `LibrarySchemaVersion`、`Utf8` | 不加 `_` 或 `s_` 前缀 |
| 私有实例字段（含 `private readonly`） | `_camelCase` | `_serializer`、`_directoryPath` | 必须使用下划线前缀 |
| 参数、局部变量 | `camelCase` | `templateId`、`cancellationToken` | — |
| 异步方法 | `PascalCase` + `Async` | `LoadAllAsync` | 除外：事件回调或 UI 命令绑定方法 |

标准写法示例：

```csharp
using System.Text;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Documents;

public sealed class ExampleRepository
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly ITemplateLibraryRepository _inner;

    public ExampleRepository(ITemplateLibraryRepository inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    public async Task<TemplateLibraryDocument> LoadAsync(
        string templateId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);

        if (string.Equals(templateId, "invalid", StringComparison.Ordinal))
        {
            throw new ArgumentException("Template ID is invalid.", nameof(templateId));
        }

        try
        {
            return await _inner.LoadAsync(templateId, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException exception)
        {
            throw new InvalidOperationException("Failed to load template.", exception);
        }
    }
}
```

### 4. 架构、异步与互操作边界

- **依赖方向**：严格遵守 `Views → ViewModels → Services → Models`（详见[图像核心](image.md#应用分层与依赖方向)）。`ViewModels` 不直接调用文件系统、窗口句柄或原生库。
- **`unsafe` 与 `P/Invoke` 隔离**：尽管项目开启了 `AllowUnsafeBlocks`，但 `unsafe` 代码、裸指针与 `[DllImport]` / `[LibraryImport]` **仅允许存在于 `app/Services/` 下的专用互操作适配器中**（例如 `NativePreviewFrameInterop`、`NativeExportFileInterop`、`NativeTextMeasurementService`），且必须使用 `SafeHandle` 与显式生命周期管理防止跨托管/原生泄漏。
- **参数校验与异步安全**：公共入口优先使用 `ArgumentNullException.ThrowIfNull` / `ArgumentException.ThrowIfNullOrWhiteSpace`；非 UI 线程的 `Services` 异步调用应透传 `CancellationToken` 并使用 `.ConfigureAwait(false)`；UI 状态修改严格回到 Avalonia UI 线程。

## 四、Avalonia XAML（`.axaml`）规范

- **格式与属性排序**：统一 **4 空格缩进**，规则由 [`Settings.XamlStyler`](../Settings.XamlStyler) 管理；自闭合标签前留一个空格（`<Border ... />`）；属性按 `x:Class` → `xmlns*` → `x:DataType` → `x:Key` → `x:Name`/`Name` → `Title`/`Classes` → `Grid.*`/定位 → 尺寸对齐 → `Margin`/`Padding`/`Spacing` → 其他属性 → 外观样式 → `Command`/交互的顺序排列。
- **强制编译绑定**：根容器或 `DataTemplate` 必须声明 `x:DataType`（工程已默认开启编译绑定），避免运行时反射绑定。
- **设计系统与资源引用**：
    - 所有颜色、圆角、间距、字号、图标的语义定义与使用方式以[界面开发](UI_Dev.md)为准。
    - 视图一律使用 `DynamicResource Brush.*` 引用主题画刷，严禁硬编码主题十六进制颜色；Lucide 图标必须使用 `<PathIcon Classes="lucide" Data="{StaticResource Geometry.Xxx}" />`，不得污染全局 `PathIcon` 主题。

## 五、C++20 与 C11 规范

### 1. 编译器基线与警告政策

由 [`native/watermark_core/CMakeLists.txt`](../native/watermark_core/CMakeLists.txt) 控制：

- **语言标准**：C++ 目标使用 `cxx_std_20`（`CXX_EXTENSIONS OFF`）；C 桥接目标使用 `C_STANDARD 11`（`C_STANDARD_REQUIRED ON`）。
- **警告选项**：所有新增和核心目标应保持 MSVC `/W4 /permissive- /utf-8 /Zc:__cplusplus`、GCC/Clang `-Wall -Wextra -Wpedantic` 下零警告。
- **静态检查**：C/C++ 静态检查规则由根目录 [`.clang-tidy`](../.clang-tidy) 统一维护（覆盖 `bugprone-*`、`modernize-use-nullptr/override/using`、`performance-*`、`readability-braces-around-statements/const-return-type`）。

### 2. C++20 跨平台标准库允许与禁用清单

项目原生代码需要同时在 Windows（MSVC）、macOS（Apple Clang）与 Linux（GCC/Clang）构建。遵循[构建指南](building.md#开发环境与工具版本)中的保守跨平台子集原则：

| 类别 | 允许使用（已验证基线） | 禁止直接依赖（改用替代方案） |
| --- | --- | --- |
| 并发与线程 | `std::thread`、内部 `JoiningThread`（[`joining_thread.h`](../native/watermark_core/src/joining_thread.h)）、测试中的 `std::barrier` | `std::jthread`、`<stop_token>` |
| 视图与内存 | `std::span`、`std::string_view`、`std::bit_cast`、智能指针 | 无边界约束的裸 `new` / `delete` |
| 文本与格式化 | 固定经典区域设置（classic locale）流输出 | `<format>`（`std::format`） |
| 算法与时间 | `<algorithm>` 传统迭代器算法、`std::chrono` 计时器 | `<ranges>` 算法、`chrono` 日历与时区 |

### 3. 排版规范（K&R 拓展，对应 [`.clang-format`](../.clang-format)）

- **大括号风格**：
    - 函数定义左大括号 `{` **换行**（`AfterFunction: true`）。
    - 控制流（`if`/`else`/`for`/`while`/`switch`/`try`/`catch`）、`class`/`struct`/`union`/`enum`、`namespace`、`extern "C"` 与 Lambda 的 `{` **同行**；`else`、`catch`、`while`（`do ... while`）紧接在 `}` 之后不换行。
    - **禁止**把有内容的函数体或单行 `if`/代码块压成一行（`AllowShortFunctionsOnASingleLine: Empty`、`AllowShortIfStatementsOnASingleLine: Never`、`AllowShortBlocksOnASingleLine: Never`）；**仅空函数**（`SplitEmptyFunction: false`）与**短 Lambda**（`AllowShortLambdasOnASingleLine: All`）允许单行书写。
- **指针、引用与 `const`**：
    - `*` 与 `&` **右对齐跟随变量名**（`PointerAlignment: Right`、`ReferenceAlignment: Right`），便于单行多声明时的语义清晰与一致阅读。
    - `const` 统一采用 **West Const**（`const T *ptr`、`const T &ref`）；[`.clang-format`](../.clang-format) 中将 `QualifierAlignment` 设为 `Leave`，由开发者与代码评审保持 West Const 一致性，避免工具重排带来指针/别名语义风险。
- **纵列对齐与空行分组**：
    - 同时启用 `AlignConsecutiveAssignments: Consecutive` 与 `AlignConsecutiveDeclarations: Consecutive`，使连续声明和赋值的类型、变量名、`=` 纵列对齐。
    - `Consecutive` 模式**不会跨空行对齐**：当某一行声明的返回类型或模板类型特别长时，只需在其前后留一个空行，对齐组便会自动断开，避免拉宽相邻紧凑代码。
- **初始化列表、运算符与命名空间**：
    - 构造函数初始化列表在 `:` 前换行，单行可容纳时紧跟其后，否则逐项换行并缩进 4 空格。
    - 二元运算符（非赋值）与三目运算符在符号前换行；`switch` 内 `case` 标签缩进一层；`namespace` 内部不整体缩进，结束大括号补齐 `}  // namespace ...` 注释。
- **头文件包含顺序（`IncludeBlocks: Preserve` + `SortIncludes: CaseSensitive`）**：保留空行分组，各组内按大小写敏感字典序排列；推荐分组顺序为：**（1）本文件对应头文件 →（2）C/C++ 标准库头文件 →（3）第三方库头文件 →（4）本项目其他头文件**。

标准写法示例：

```cpp
#pragma once

#include <cstddef>
#include <span>

#include "watermark_core/pixel_buffer.h"

namespace watermark::core {

class FrameSummary {
public:
    FrameSummary() {}

    FrameSummary(std::size_t width, std::size_t height)
        : width_(width), height_(height)
    {}

    void reset() {}

    [[nodiscard]] std::size_t area() const noexcept
    {
        return width_ * height_;
    }

    RenderRequestEnvelopeValidationResult validate_longer_return_type() const noexcept;

    int         width() const noexcept;
    const char *label() const noexcept;

private:
    std::size_t width_  = 0;
    std::size_t height_ = 0;
};

inline void process(const PixelBuffer &buffer, std::span<const std::byte> extra)
{
    int         count = 0;
    const char *tag   = nullptr;
    auto        add   = [](int x) { return x + 1; };

    count = add(count);
    tag   = "ok";

    if (buffer.is_empty() && !extra.empty()) {
        return;
    } else {
        (void)tag;
    }
}

}  // namespace watermark::core
```

### 4. 命名规范与 C ABI 边界

- **文件与目录**：全部使用 `snake_case`（如 `pixel_buffer.h`、`layered_frame_renderer.cpp`）。
- **类型与枚举**：类、结构体、类型别名、`enum class` 及其枚举成员均使用 `PascalCase`。
- **函数、参数与局部变量**：使用 `snake_case`（如 `resolve_auto_foreground`）。
- **私有成员变量**：**新代码及重整模块推荐尾随下划线 `member_`**（如 `pixels_`）；存量模块中历史 `_member` 命名按既有上下文渐进维护，不做无故大规模重命名。
- **宏与 C ABI 符号**：全大写 `UPPER_SNAKE_CASE`，公共宏与 C 枚举值必须带模块前缀（如 `WATERMARK_RENDERER_EXPORT`、`PREVIEW_FRAME_STATUS_SUCCESS`）。
- **头文件与 C ABI 安全边界**：
    - 所有 `.h` 头文件顶部统一使用 `#pragma once`。
    - 公共 C ABI 头文件（如 `native/watermark_core/include/watermark_renderer/*.h`）必须包含 `extern "C"` 保护、`*_EXPORT` 导入/导出宏与 `*_NOEXCEPT` 宏；**严禁让 C++ 异常跨越 `extern "C"` 边界**，统一捕获并转换为显式状态码枚举返回值；整数尺寸与步长计算前必须先做溢出校验。

## 六、CMake、Python、打包脚本与数据文件

### 1. CMake（`CMakeLists.txt` / `cmake/*.cmake`）

- 缩进 4 空格，行宽控制在 100 列以内，由 [`.gersemirc`](../.gersemirc) 约束。
- 命令与函数名统一**小写**（`add_library`、`target_compile_features`、`set_target_properties`），关键字参数统一**大写**（`PRIVATE`、`PUBLIC`、`INTERFACE`、`CACHE`、`FORCE`、`REQUIRED`）。
- 对外配置选项与全局导出变量使用项目前缀 `PARERGON_*` 或 `WATERMARK_*`；脚本局部及私有变量使用小写前缀 `_parergon_*` 或 `_watermark_*`，用后及时 `unset()` 清理作用域。
- 所有路径统一基于 `CMAKE_CURRENT_LIST_DIR`、`CMAKE_SOURCE_DIR` 或 `CMAKE_BINARY_DIR` 拼接，**禁止依赖调用方的当前工作目录**。

### 2. Python（`.github/scripts/`、`tests/release/`）

- 自动化脚本优先使用 **Python 标准库（零第三方运行依赖）**，确保 CI 与本地可直接运行；遵循 [`pyproject.toml`](../pyproject.toml)（4 空格、100 列、双引号、LF）。
- 文件首行统一导入 `from __future__ import annotations`，所有公共函数与脚本入口补充完整类型注解。
- 命令行入口使用 `argparse`，测试使用标准库 `unittest`，外部进程调用统一显式传入 `encoding="utf-8"` 与 `check=False` 后自行校验返回码。

### 3. Inno Setup / JSON / YAML / XML / Markdown

- **Inno Setup（`packaging/windows/Parergon.iss`）**：使用 4 空格缩进与 LF 换行，版本号、路径与签名开关全部由 CMake 打包阶段通过 `/D` 参数注入。
- **JSON 与 XML/Plist/MSBuild**：统一 **4 空格缩进**与 LF 换行（模板文件与 Schema 由 [`PositionedJson`](../app/Services/Templates/Documents/Compact/PositionedJson.cs) 按 4 空格紧凑输出）；模板定义遵循 [`templates/template.schema.json`](../templates/template.schema.json)（该 Schema 由模板表生成，禁止手改）。
- **Markdown（`docs/`）**：按稳定主题维护（见[构建指南](building.md#阅读入口)），4 空格列表/代码块缩进，保持相对链接有效。

## 七、本地校验与存量格式化流程

### 1. 日常检查与一键格式化命令

以下示例均在仓库根目录通过 Git Bash（Windows）或终端（macOS / Linux）执行，且始终避开 `third_party/` 与 `build/`：

- **C#（ReSharper 排版与列对齐 + `dotnet format style` 风格门禁）**：
    - 在 VS Code 中将 `.cs` 默认格式化程序设为 **JetBrains ReSharper**，保存或执行格式化时会自动读取 [`.editorconfig`](../.editorconfig) 执行 Allman 排版与列对齐。
    - C# 的空白、折行与纵列对齐统一由 ReSharper（VS Code ReSharper 扩展或 `jb cleanupcode --profile="Built-in: Reformat Code"`）负责，**不要再运行 `dotnet format whitespace`**（因 Roslyn 未为属性声明与 `=>` 提供 `ignore` 开关，会抹掉属性列对齐空格）；`dotnet format style` 仅用于校验大括号、文件范围命名空间与 `using` 位置：

```sh
jb cleanupcode --profile="Built-in: Reformat Code" --include="app/**/*.cs;tests/**/*.cs" Parergon.slnx
dotnet format style Parergon.slnx --no-restore --severity warn --diagnostics IDE0011 IDE0161 IDE0065 --verify-no-changes
```

- **C / C++（Windows VS 2022 LLVM 工具链，只检不改 / 原位格式化）**：

```sh
CF="/c/Program Files/Microsoft Visual Studio/2022/Enterprise/VC/Tools/Llvm/x64/bin/clang-format.exe"
"$CF" --dry-run --Werror native/watermark_core/include/*/*.h native/watermark_core/src/*.{c,cpp,h} native/watermark_core/tests/*.cpp
"$CF" -i native/watermark_core/include/*/*.h native/watermark_core/src/*.{c,cpp,h} native/watermark_core/tests/*.cpp
```

- **C / C++ 静态检查（需先通过 CMake 生成带 `compile_commands.json` 的 Ninja 构建目录）**：

```sh
CT="/c/Program Files/Microsoft Visual Studio/2022/Enterprise/VC/Tools/Llvm/x64/bin/clang-tidy.exe"
"$CT" -p build/cmake/debug native/watermark_core/src/*.cpp
```

- **Python / XAML / CMake（按需安装对应本地工具后执行）**：

```sh
ruff check .
ruff format --check .
dotnet xstyler -d app -r -c Settings.XamlStyler
gersemi --check CMakeLists.txt app/CMakeLists.txt native/CMakeLists.txt native/watermark_core/CMakeLists.txt cmake/ tests/packaging/
```

### 2. 存量代码统一格式化与历史追溯保护

切换为本规范后，存量代码中的风格与换行符统一**必须通过独立的纯格式化提交完成**，不得与功能修改混在同一提交中：

1. 在干净工作区执行全仓换行符归一化（`git add --renormalize .`）以及各语言自动格式化工具（`dotnet format`、`clang-format` 等）。
2. 运行完整构建与测试（`cmake --workflow --preset debug-tests` 与 `python -m unittest discover -s tests/release -v`），确认行为零回归。
3. 单独提交为纯格式化 commit（例如 `style: unify C# Allman, C++ K&R formatting and LF line endings`）。
4. 在仓库根目录创建 `.git-blame-ignore-revs` 并将该格式化提交的完整 40 位 SHA 写入其中，提交入库；开发者本地执行一次以下配置即可在 `git blame` 时自动穿透该格式化提交：

```sh
git config blame.ignoreRevsFile .git-blame-ignore-revs
```
