using Parergon.App.Models.Diagnostics;

namespace Parergon.App.Services.Diagnostics;

/// <summary>
/// 统一应用诊断汇聚接口：承接界面报错、运行日志与动态级别控制，并向文件日志写入器分发事件。
/// </summary>
public interface IDiagnosticReporter
{
    /// <summary>触发日志落盘或外部监听的最低级别阈值（默认 Info，自动过滤 Trace 级输入校验抖动）。</summary>
    DiagnosticSeverity MinimumLogSeverity { get; }

    /// <summary>当前会话是否已启用 DEBUG 级别详细日志。</summary>
    bool IsDebugLoggingEnabled { get; }

    /// <summary>最近捕获的达到最低级别阈值的诊断记录缓冲（按时间顺序排列）。</summary>
    IReadOnlyList<DiagnosticEntry> RecentEntries { get; }

    /// <summary>当达到 <see cref="MinimumLogSeverity"/> 的诊断被上报时触发，供文件日志写入器订阅。</summary>
    event Action<DiagnosticEntry>? EntryReported;

    /// <summary>当最低日志级别在运行时发生变更时触发。</summary>
    event Action<DiagnosticSeverity>? MinimumLogSeverityChanged;

    /// <summary>动态调整当前运行会话的最低日志级别。</summary>
    void SetMinimumLogSeverity(DiagnosticSeverity severity, bool logChange = true);

    /// <summary>切换当前运行会话的 DEBUG 详细日志开关（true 为 Debug，false 恢复 Info）。</summary>
    void SetDebugLoggingEnabled(bool enabled, bool logChange = true);

    /// <summary>上报一条完整构造的诊断记录。</summary>
    DiagnosticEntry Report(DiagnosticEntry entry);

    /// <summary>上报调试级运行参数或阶段耗时（未开启 Debug 级别时直接短路返回 null）。</summary>
    DiagnosticEntry? ReportDebug(
        string source,
        string message,
        string? contextSummary = null,
        IReadOnlyList<string>? details = null);

    /// <summary>上报常规生命周期或关键业务操作完成信息（Info 级别）。</summary>
    DiagnosticEntry ReportInfo(
        string source,
        string message,
        string? contextSummary = null,
        IReadOnlyList<string>? details = null);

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

    /// <summary>上报未捕获崩溃或致命不变式破坏（Critical 级别，触发日志同步强制刷盘）。</summary>
    DiagnosticEntry ReportCritical(
        string source,
        string message,
        Exception? exception = null,
        string? contextSummary = null,
        IReadOnlyList<string>? details = null);
}
