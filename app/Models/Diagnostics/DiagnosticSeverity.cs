namespace Parergon.App.Models.Diagnostics;

/// <summary>
/// 跨 C# 界面业务层与 C++ 渲染后端严格对齐的六级诊断严重度（0..5）。
/// </summary>
public enum DiagnosticSeverity : uint
{
    Trace    = 0,
    Debug    = 1,
    Info     = 2,
    Warning  = 3,
    Error    = 4,
    Critical = 5,
}
