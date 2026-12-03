using System.Globalization;
using System.Runtime.InteropServices;
using Parergon.App.Models.Diagnostics;
using Parergon.App.Services.Native;

namespace Parergon.App.Services.Diagnostics;

/// <summary>
/// C++ 原生动态库日志桥接器：使用进程生命周期固定的非托管函数指针接收 C++ 诊断回调，
/// 并实时同步 <see cref="IDiagnosticReporter.MinimumLogSeverity"/> 的动态级别切换。
/// </summary>
public sealed class NativeDiagnosticBridge : IDisposable
{
    // 永久固定静态回调委托，杜绝 GC 移动或回收函数指针导致原生侧悬挂调用。
    private static readonly NativeDiagnosticsInterop.NativeLogSinkCallback PinnedSinkDelegate = OnNativeLogEmitted;
    private static readonly GCHandle PinnedDelegateHandle = GCHandle.Alloc(PinnedSinkDelegate);

    private static IDiagnosticReporter? s_activeReporter;

    private readonly IDiagnosticReporter _reporter;
    private          int                 _started;
    private          int                 _disposed;

    public NativeDiagnosticBridge(IDiagnosticReporter reporter)
    {
        _reporter = reporter ?? throw new ArgumentNullException(nameof(reporter));
    }

    public bool IsRendererBridgeActive { get; private set; }
    public bool IsTextBridgeActive     { get; private set; }

    /// <summary>激活原生日志接收器回调并对齐当前最低日志级别。</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }

        _ = PinnedDelegateHandle;
        Volatile.Write(ref s_activeReporter, _reporter);
        _reporter.MinimumLogSeverityChanged += OnMinimumLogSeverityChanged;

        var initialLevel = (uint)_reporter.MinimumLogSeverity;
        IsRendererBridgeActive = NativeDiagnosticsInterop.TryConfigureRendererSink(PinnedSinkDelegate, initialLevel);
        IsTextBridgeActive     = NativeDiagnosticsInterop.TryConfigureTextSink(PinnedSinkDelegate, initialLevel);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _reporter.MinimumLogSeverityChanged -= OnMinimumLogSeverityChanged;
        if (Interlocked.CompareExchange(ref s_activeReporter, null, _reporter) == _reporter)
        {
            const uint defaultLevel = (uint)DiagnosticSeverity.Info;
            NativeDiagnosticsInterop.TryConfigureRendererSink(null, defaultLevel);
            NativeDiagnosticsInterop.TryConfigureTextSink(null, defaultLevel);
        }
    }

    public static string FormatNativeThreadTag(uint nativeThreadId) =>
        string.Create(CultureInfo.InvariantCulture, $"N#{nativeThreadId % 10000:0000}");

    private static void OnMinimumLogSeverityChanged(DiagnosticSeverity severity)
    {
        var rawLevel = (uint)severity;
        NativeDiagnosticsInterop.TrySetRendererMinimumLogLevel(rawLevel);
        NativeDiagnosticsInterop.TrySetTextMinimumLogLevel(rawLevel);
    }

    private static void OnNativeLogEmitted(
        uint level,
        IntPtr categoryUtf8,
        uint categorySize,
        IntPtr messageUtf8,
        uint messageSize,
        uint nativeThreadId)
    {
        try
        {
            var reporter = Volatile.Read(ref s_activeReporter);
            if (reporter is null || messageUtf8 == IntPtr.Zero || messageSize == 0)
            {
                return;
            }

            var severity = level <= (uint)DiagnosticSeverity.Critical
                ? (DiagnosticSeverity)level
                : DiagnosticSeverity.Critical;
            if (severity < reporter.MinimumLogSeverity)
            {
                return;
            }

            var source = categoryUtf8 != IntPtr.Zero && categorySize > 0
                ? Marshal.PtrToStringUTF8(categoryUtf8, checked((int)categorySize))
                : "Native";
            if (string.IsNullOrWhiteSpace(source))
            {
                source = "Native";
            }

            var message = Marshal.PtrToStringUTF8(messageUtf8, checked((int)messageSize));
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            var category = severity switch
            {
                >= DiagnosticSeverity.Error => DiagnosticCategory.ExecutionError,
                DiagnosticSeverity.Warning  => DiagnosticCategory.OperationWarning,
                _                           => DiagnosticCategory.RuntimeLog,
            };

            reporter.Report(new DiagnosticEntry(
                severity,
                category,
                source,
                message,
                threadTag: FormatNativeThreadTag(nativeThreadId)));
        }
        catch
        {
            // 严禁任何托管异常穿过 P/Invoke 反向回调栈返回至 C++ noexcept 帧。
        }
    }
}
