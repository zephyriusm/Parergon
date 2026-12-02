using Parergon.App.Models.Diagnostics;

namespace Parergon.App.Services.Diagnostics;

/// <summary>
/// 线程安全的内存诊断汇聚实现：过滤高频 Trace 输入抖动，维护固定容量环形缓冲并向日志订阅者分发事件。
/// </summary>
public sealed class AppDiagnosticReporter : IDiagnosticReporter
{
    public const int DefaultMaxBufferedEntries = 128;

    private readonly object                 _gate = new();
    private readonly Queue<DiagnosticEntry> _buffer;
    private readonly int                    _maxBufferedEntries;

    public AppDiagnosticReporter(
        DiagnosticSeverity minimumLogSeverity = DiagnosticSeverity.Info,
        int maxBufferedEntries = DefaultMaxBufferedEntries)
    {
        if (maxBufferedEntries <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBufferedEntries), "Buffered capacity must be positive.");
        }

        MinimumLogSeverity  = minimumLogSeverity;
        _maxBufferedEntries = maxBufferedEntries;
        _buffer             = new Queue<DiagnosticEntry>(Math.Min(maxBufferedEntries, 32));
    }

    /// <summary>供未显式传入 DI 容器的直接构造场景或测试回退使用的默认无状态兜底实例。</summary>
    public static AppDiagnosticReporter Shared { get; } = new();

    public DiagnosticSeverity MinimumLogSeverity { get; }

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

    public event Action<DiagnosticEntry>? EntryReported;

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
        }

        if (shouldPersist)
        {
            EntryReported?.Invoke(entry);
        }

        return entry;
    }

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
}
