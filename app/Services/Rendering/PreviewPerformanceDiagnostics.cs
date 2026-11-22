using System.Text.Json;
using System.Threading.Channels;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Rendering;

/// <summary>Opt-in, bounded diagnostics. File writes never run on the preview or UI thread.</summary>
public sealed class PreviewPerformanceDiagnostics : IDisposable
{
    private const    int                        Capacity = 128;
    private readonly object                     _sync    = new();
    private readonly Queue<PreviewTimingReport> _recent  = new();
    private readonly Channel<PendingWrite>?     _writes;
    private readonly Task?                      _writerTask;
    private          long                       _nextOperationId;
    private          bool                       _disposed;

    internal static PreviewPerformanceDiagnostics Disabled
    {
        get;
    } = new(false);

    public PreviewPerformanceDiagnostics()
        : this(Environment.GetEnvironmentVariable("PARERGON_PREVIEW_TIMINGS") == "1", useDefaultPath: true)
    {
    }

    private PreviewPerformanceDiagnostics(bool enabled, bool useDefaultPath)
        : this(enabled, enabled && useDefaultPath
            ? Path.Combine(new ApplicationDataPaths().RootDirectory, "diagnostics",
                $"preview-timings-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.jsonl")
            : null)
    {
    }

    public PreviewPerformanceDiagnostics(bool enabled, string? outputPath = null)
    {
        Enabled    = enabled;
        OutputPath = enabled && outputPath is not null ? Path.GetFullPath(outputPath) : null;
        if (OutputPath is not null)
        {
            _writes = Channel.CreateBounded<PendingWrite>(new BoundedChannelOptions(Capacity)
            {
                FullMode = BoundedChannelFullMode.Wait, SingleReader = true,
            });
            _writerTask = Task.Run(WriteReportsAsync);
        }
    }

    public bool Enabled
    {
        get;
    }

    public string? OutputPath
    {
        get;
    }

    public string? LogFailureType
    {
        get;
        private set;
    }

    public IReadOnlyList<PreviewTimingReport> RecentReports
    {
        get
        {
            lock (_sync)
            {
                return Array.AsReadOnly(_recent.ToArray());
            }
        }
    }

    internal PreviewTimingOperation? Start(string kind, string templateId, bool resumedSession = false)
    {
        lock (_sync)
        {
            return Enabled && !_disposed
                ? new PreviewTimingOperation(this, Interlocked.Increment(ref _nextOperationId), kind,
                    templateId, resumedSession)
                : null;
        }
    }

    internal void Publish(PreviewTimingReport report)
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (_recent.Count == Capacity)
            {
                _recent.Dequeue();
            }

            _recent.Enqueue(report);
        }

        // Saturated diagnostics drop file records instead of delaying rendering.
        _writes?.Writer.TryWrite(new PendingWrite(report, null));
    }

    public async Task FlushAsync()
    {
        if (_writes is null || _writerTask is null)
        {
            return;
        }

        var flushed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await _writes.Writer.WriteAsync(new PendingWrite(null, flushed)).ConfigureAwait(false);
            await flushed.Task.ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            await _writerTask.ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
        }

        _writes?.Writer.TryComplete();
    }

    private async Task WriteReportsAsync()
    {
        StreamWriter? writer  = null;
        PendingWrite  pending = default;
        try
        {
            var count = 0;
            await foreach (var item in _writes!.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                pending = item;
                if (item.Report is { } report && count < 2000)
                {
                    if (writer is null)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(OutputPath!)!);
                        writer = new StreamWriter(new FileStream(OutputPath!, FileMode.CreateNew,
                            FileAccess.Write, FileShare.Read, 4096, useAsync: true));
                    }

                    await writer.WriteLineAsync(JsonSerializer.Serialize(report)).ConfigureAwait(false);
                    await writer.FlushAsync().ConfigureAwait(false);
                    count++;
                }

                item.Flushed?.TrySetResult();
                pending = default;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or System.Security.SecurityException)
        {
            LogFailureType = exception.GetType().Name;
            _writes!.Writer.TryComplete();
            pending.Flushed?.TrySetResult();
            while (_writes.Reader.TryRead(out var item))
            {
                item.Flushed?.TrySetResult();
            }
        }
        finally
        {
            if (writer is not null)
            {
                try
                {
                    await writer.DisposeAsync().ConfigureAwait(false);
                }
                catch (IOException)
                {
                    // Diagnostics must not change application shutdown or render results.
                }
            }
        }
    }

    private readonly record struct PendingWrite(PreviewTimingReport? Report, TaskCompletionSource? Flushed);
}
