using Parergon.App.Models.Diagnostics;
using Parergon.App.Services.Configuration;

namespace Parergon.App.Services.Diagnostics;

/// <summary>
/// 线程安全的诊断汇聚实现：支持动态切换日志级别，过滤高频 Trace 输入抖动并向文件日志写入器分发事件。
/// </summary>
public sealed class AppDiagnosticReporter : IDiagnosticReporter
{
    public const int DefaultMaxBufferedEntries = 128;

    private readonly object                 _gate = new();
    private readonly Queue<DiagnosticEntry> _buffer;
    private readonly int                    _maxBufferedEntries;
    private          uint                   _minimumLogSeverityRaw;

    public AppDiagnosticReporter(
        DiagnosticSeverity minimumLogSeverity = DiagnosticSeverity.Info,
        int maxBufferedEntries = DefaultMaxBufferedEntries)
    {
        if (maxBufferedEntries <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBufferedEntries), "Buffered capacity must be positive.");
        }

        _minimumLogSeverityRaw = (uint)minimumLogSeverity;
        _maxBufferedEntries    = maxBufferedEntries;
        _buffer                = new Queue<DiagnosticEntry>(Math.Min(maxBufferedEntries, 32));
    }

    public AppDiagnosticReporter(ApplicationConfigurationService configuration)
        : this(
            configuration?.Configuration.Global.DeveloperMode == true
                ? DiagnosticSeverity.Debug
                : DiagnosticSeverity.Info)
    {
    }

    /// <summary>供未显式传入 DI 容器的直接构造场景或测试回退使用的默认无状态兜底实例。</summary>
    public static AppDiagnosticReporter Shared { get; } = new();

    public DiagnosticSeverity MinimumLogSeverity =>
        (DiagnosticSeverity)Volatile.Read(ref _minimumLogSeverityRaw);

    public bool IsDebugLoggingEnabled => MinimumLogSeverity <= DiagnosticSeverity.Debug;

    public IReadOnlyList<DiagnosticEntry> RecentEntries
    {
        get
        {
            lock (_gate)
            {
                return [.. _buffer];
            }
        }
    }

    public event Action<DiagnosticEntry>?    EntryReported;
    public event Action<DiagnosticSeverity>? MinimumLogSeverityChanged;

    public void SetMinimumLogSeverity(DiagnosticSeverity severity, bool logChange = true)
    {
        if (!Enum.IsDefined(severity))
        {
            throw new ArgumentOutOfRangeException(nameof(severity));
        }

        var previous = (DiagnosticSeverity)Interlocked.Exchange(ref _minimumLogSeverityRaw, (uint)severity);
        if (previous == severity)
        {
            return;
        }

        MinimumLogSeverityChanged?.Invoke(severity);
        if (logChange)
        {
            ReportInfo(
                "App.Diagnostics",
                $"Minimum log level changed: {DiagnosticLogFormatter.FormatLevelLabel(previous).Trim()} -> {DiagnosticLogFormatter.FormatLevelLabel(severity).Trim()}.");
        }
    }

    public void SetDebugLoggingEnabled(bool enabled, bool logChange = true) =>
        SetMinimumLogSeverity(enabled ? DiagnosticSeverity.Debug : DiagnosticSeverity.Info, logChange);

    public DiagnosticEntry Report(DiagnosticEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var shouldPersist = entry.Severity >= MinimumLogSeverity;
        if (shouldPersist)
        {
            lock (_gate)
            {
                if (_buffer.Count >= _maxBufferedEntries)
                {
                    _buffer.Dequeue();
                }

                _buffer.Enqueue(entry);
            }

            EntryReported?.Invoke(entry);
        }

        return entry;
    }

    public DiagnosticEntry? ReportDebug(
        string source,
        string message,
        string? contextSummary = null,
        IReadOnlyList<string>? details = null)
    {
        if (MinimumLogSeverity > DiagnosticSeverity.Debug)
        {
            return null;
        }

        return Report(new DiagnosticEntry(
            DiagnosticSeverity.Debug,
            DiagnosticCategory.RuntimeLog,
            source,
            message,
            contextSummary: contextSummary,
            details: details));
    }

    public DiagnosticEntry ReportInfo(
        string source,
        string message,
        string? contextSummary = null,
        IReadOnlyList<string>? details = null) =>
        Report(new DiagnosticEntry(
            DiagnosticSeverity.Info,
            DiagnosticCategory.RuntimeLog,
            source,
            message,
            contextSummary: contextSummary,
            details: details));

    public DiagnosticEntry ReportInputValidation(
        string source,
        string userSummary,
        string? controlName = null,
        string? targetPath = null,
        IReadOnlyList<string>? details = null,
        Exception? exception = null) =>
        Report(new DiagnosticEntry(
            DiagnosticSeverity.Trace,
            DiagnosticCategory.InputValidation,
            source,
            userSummary,
            targetPath: targetPath,
            controlName: controlName,
            details: details,
            exception: exception));

    public DiagnosticEntry ReportWarning(
        string source,
        string userSummary,
        string? contextSummary = null,
        string? targetPath = null,
        IReadOnlyList<string>? details = null,
        Exception? exception = null) =>
        Report(new DiagnosticEntry(
            DiagnosticSeverity.Warning,
            DiagnosticCategory.OperationWarning,
            source,
            userSummary,
            targetPath: targetPath,
            contextSummary: contextSummary,
            details: details,
            exception: exception));

    public DiagnosticEntry ReportError(
        string source,
        string userSummary,
        Exception? exception = null,
        string? contextSummary = null,
        string? targetPath = null,
        string? controlName = null,
        IReadOnlyList<string>? details = null) =>
        Report(new DiagnosticEntry(
            DiagnosticSeverity.Error,
            DiagnosticCategory.ExecutionError,
            source,
            userSummary,
            targetPath: targetPath,
            controlName: controlName,
            contextSummary: contextSummary,
            details: details,
            exception: exception));

    public DiagnosticEntry ReportCritical(
        string source,
        string message,
        Exception? exception = null,
        string? contextSummary = null,
        IReadOnlyList<string>? details = null) =>
        Report(new DiagnosticEntry(
            DiagnosticSeverity.Critical,
            DiagnosticCategory.RuntimeLog,
            source,
            message,
            contextSummary: contextSummary,
            details: details,
            exception: exception));
}
