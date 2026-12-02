using Parergon.App.Models.Diagnostics;

namespace Parergon.App.Services.Diagnostics;

/// <summary>
/// 统一应用诊断汇聚接口：承接界面与管线报错，并为后续文件日志系统预留零侵入落盘出口。
/// </summary>
public interface IDiagnosticReporter
{
    /// <summary>触发日志落盘或外部监听的最低级别阈值（默认 Info，自动过滤 Trace 级输入校验抖动）。</summary>
    DiagnosticSeverity MinimumLogSeverity { get; }

    /// <summary>最近捕获的非 Trace 诊断记录缓冲（按时间顺序排列）。</summary>
    IReadOnlyList<DiagnosticEntry> RecentEntries { get; }

    /// <summary>当达到 <see cref="MinimumLogSeverity"/> 的诊断被上报时触发，供后续日志写入器订阅。</summary>
    event Action<DiagnosticEntry>? EntryReported;

    /// <summary>上报一条完整构造的诊断记录。</summary>
    DiagnosticEntry Report(DiagnosticEntry entry);

    /// <summary>上报高频字段输入校验提示（Trace 级别，仅用于 UI 反馈与字段定位）。</summary>
    DiagnosticEntry ReportInputValidation(
        string source,
        string userSummary,
        string? controlName = null,
        string? targetPath = null,
        IReadOnlyList<string>? details = null,
        Exception? exception = null);

    /// <summary>上报可恢复的业务阻断、冲突或降级警告（Warning 级别）。</summary>
    DiagnosticEntry ReportWarning(
        string source,
        string userSummary,
        string? contextSummary = null,
        string? targetPath = null,
        IReadOnlyList<string>? details = null,
        Exception? exception = null);

    /// <summary>上报真实管线/IO/契约执行失败（Error 级别，保留原始异常与精简堆栈）。</summary>
    DiagnosticEntry ReportError(
        string source,
        string userSummary,
        Exception? exception = null,
        string? contextSummary = null,
        string? targetPath = null,
        string? controlName = null,
        IReadOnlyList<string>? details = null);
}
