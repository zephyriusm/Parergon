using System.Diagnostics;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Native;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Serializes preview proxy/render work, deduplicates request keys, and commits
/// only the current revision. Cancellation skips waits and unstarted render
/// phases without interrupting Native calls; revision checking remains authoritative.
/// </summary>
public sealed class PreviewRenderScheduler : IDisposable
{
    private readonly object _sync = new();
    private readonly SemaphoreSlim _renderGate = new(1, 1);
    private readonly NativePreviewBitmapRenderer _renderer;
    private readonly Func<LoadedImage, PreviewProxyLevel, ManagedNativePreviewProxy> _createProxy;
    private readonly PreviewPerformanceDiagnostics _diagnostics;
    private ManagedNativePreviewProxy? _currentProxy;
    private ProxyKey? _currentProxyKey;
    private CancellationTokenSource? _requestedCancellation;
    private PreviewRequestKey? _requestedKey;
    private PreviewRequestKey? _committedKey;
    private long _requestedRevision;
    private bool _isDisposed;

    public PreviewRenderScheduler(NativePreviewBitmapRenderer renderer, PreviewPerformanceDiagnostics? diagnostics = null)
    {
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        _createProxy = renderer.CreateProxy;
        _diagnostics = diagnostics ?? PreviewPerformanceDiagnostics.Disabled;
    }

    internal PreviewRenderScheduler(NativePreviewBitmapRenderer renderer, PreviewPerformanceDiagnostics? diagnostics,
        Func<LoadedImage, PreviewProxyLevel, ManagedNativePreviewProxy> createProxy) : this(renderer, diagnostics)
    {
        _createProxy = createProxy ?? throw new ArgumentNullException(nameof(createProxy));
    }

    public PreviewRequestKey? RequestedKey
    {
        get
        {
            lock (_sync)
            {
                return _requestedKey;
            }
        }
    }

    public PreviewRequestKey? CommittedKey
    {
        get
        {
            lock (_sync)
            {
                return _committedKey;
            }
        }
    }

    public void Request(
        PreviewRenderRequest request,
        TimeSpan delay,
        Func<PreviewRequestKey, WriteableBitmap, bool> commit,
        Action<PreviewRequestKey, Exception>? reportFailure = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(commit);
        if (delay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delay));
        }

        var timings = request.Timings ?? _diagnostics.Start("preview", request.EffectiveTemplate.Definition.Id);
        timings?.SetRequest(request);
        var key = request.Key;
        CancellationTokenSource? cancellation = null;
        long revision;
        lock (_sync)
        {
            ThrowIfDisposed();
            if (_requestedKey == key)
            {
                timings?.Complete("duplicate");
                return;
            }

            _requestedCancellation?.Cancel();
            _requestedCancellation = null;
            _requestedKey = key;
            revision = checked(++_requestedRevision);
            if (_committedKey == key)
            {
                timings?.Complete("already-committed");
                return;
            }

            cancellation = new CancellationTokenSource();
            _requestedCancellation = cancellation;
        }

        timings?.HandOff();
        _ = ProcessAsync(request, key, revision, delay, commit, reportFailure, cancellation, timings);
    }

    /// <summary>
    /// Invalidates a request snapshot when its surrounding ViewModel state is
    /// no longer renderable. A Native call already in progress may finish, but
    /// its revision can no longer commit.
    /// </summary>
    public void InvalidatePendingRequest()
    {
        lock (_sync)
        {
            if (_isDisposed)
            {
                return;
            }

            _requestedCancellation?.Cancel();
            _requestedCancellation = null;
            _requestedKey = null;
            _requestedRevision = checked(_requestedRevision + 1);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _requestedCancellation?.Cancel();
            _requestedCancellation = null;
        }

        _renderGate.Wait();
        try
        {
            _currentProxy?.Dispose();
            _currentProxy = null;
            _currentProxyKey = null;
        }
        finally
        {
            _renderGate.Release();
            // Waiting continuations observe cancellation after this point.
            // Keep the managed semaphore alive so a race cannot turn that
            // normal cancellation into ObjectDisposedException.
        }
    }

    private async Task ProcessAsync(
        PreviewRenderRequest request,
        PreviewRequestKey key,
        long revision,
        TimeSpan delay,
        Func<PreviewRequestKey, WriteableBitmap, bool> commit,
        Action<PreviewRequestKey, Exception>? reportFailure,
        CancellationTokenSource cancellation,
        PreviewTimingOperation? timings)
    {
        WriteableBitmap? bitmap = null;
        var outcome = "superseded";
        Exception? failure = null;
        try
        {
            if (delay > TimeSpan.Zero)
            {
                using (timings?.Measure("debounce")) {
                    await Task.Delay(delay, cancellation.Token).ConfigureAwait(false);
                }
            }

            using (timings?.Measure("render_gate_wait")) {
                await _renderGate.WaitAsync(cancellation.Token).ConfigureAwait(false);
            }
            try
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if (!IsCurrent(key, revision))
                {
                    return;
                }

                var queuedAt = timings is null ? 0 : Stopwatch.GetTimestamp();
                bitmap = await Task.Run(() => {
                    timings?.RecordElapsed("worker_queue_wait", queuedAt);
                    return RenderOnWorker(request, cancellation.Token, timings);
                },
                    CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                _renderGate.Release();
            }

            var dispatchAt = timings is null ? 0 : Stopwatch.GetTimestamp();
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                timings?.RecordElapsed("ui_dispatch_wait", dispatchAt);
                using var timingContext = timings?.Enter("ui");
                using var commitTiming = timings?.Measure("ui.commit");
                if (!IsCurrent(key, revision) || bitmap is null)
                {
                    bitmap?.Dispose();
                    bitmap = null;
                    return;
                }

                try
                {
                    if (commit(key, bitmap))
                    {
                        outcome = "committed";
                        lock (_sync)
                        {
                            if (IsCurrentLocked(key, revision))
                            {
                                _committedKey = key;
                            }
                        }

                        // Commit takes ownership. Property notifications can
                        // synchronously queue another request, so do not
                        // condition this transfer on a second revision check.
                        bitmap = null;
                    }
                    else {
                        outcome = "rejected";
                    }
                }
                finally
                {
                    bitmap?.Dispose();
                    bitmap = null;
                }
            });
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            outcome = "canceled";
        }
        catch (Exception exception)
        {
            outcome = "failed";
            failure = exception;
            // A failed upgrade deliberately retains the last committed bitmap.
            Trace.WriteLine($"Preview render skipped: {exception.Message}");
            if (reportFailure is not null)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (IsCurrent(key, revision))
                    {
                        reportFailure(key, exception);
                    }
                });
            }
        }
        finally
        {
            bitmap?.Dispose();
            lock (_sync)
            {
                if (ReferenceEquals(_requestedCancellation, cancellation))
                {
                    _requestedCancellation = null;
                }
            }

            cancellation.Dispose();
            timings?.Complete(outcome, failure);
        }
    }

    private WriteableBitmap RenderOnWorker(PreviewRenderRequest request, CancellationToken cancellationToken,
        PreviewTimingOperation? timings)
    {
        using var timingContext = timings?.Enter("worker");
        cancellationToken.ThrowIfCancellationRequested();
        ManagedNativePreviewProxy proxy;
        using (PreviewTimingOperation.MeasureCurrent("proxy")) {
            proxy = GetOrCreateProxy(request, cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var proxyImage = NativePreviewBitmapRenderer.CreateProxyImage(request.SourceImage, proxy);
        return _renderer.Render(request.EffectiveTemplate, proxyImage, proxy, cancellationToken: cancellationToken);
    }

    private ManagedNativePreviewProxy GetOrCreateProxy(
        PreviewRenderRequest request,
        CancellationToken cancellationToken)
    {
        var proxyKey = new ProxyKey(
            request.ImageIdentity,
            request.ImageVersion,
            request.ProxyLevel,
            request.ColorConfiguration,
            request.SourceImage.Metadata.Orientation ?? 1);
        if (_currentProxyKey == proxyKey && _currentProxy is not null && !_currentProxy.IsDisposed)
        {
            PreviewTimingOperation.RecordCurrentProxyReuse(true);
            return _currentProxy;
        }

        PreviewTimingOperation.RecordCurrentProxyReuse(false);
        ManagedNativePreviewProxy? createdProxy = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            createdProxy = _createProxy(request.SourceImage, request.ProxyLevel);

            // Proxy creation cannot be interrupted. Retain its completed source
            // pixels even if this template request was canceled while decoding;
            // the next request can reuse them under the same complete ProxyKey.
            // The worker checks cancellation before building a composition.
            _currentProxy?.Dispose();
            _currentProxy = createdProxy;
            _currentProxyKey = proxyKey;
            createdProxy = null;
            return _currentProxy;
        }
        finally
        {
            createdProxy?.Dispose();
        }
    }

    private bool IsCurrent(PreviewRequestKey key, long revision)
    {
        lock (_sync)
        {
            return IsCurrentLocked(key, revision);
        }
    }

    private bool IsCurrentLocked(PreviewRequestKey key, long revision)
    {
        return !_isDisposed && _requestedRevision == revision && _requestedKey == key;
    }

    private void ThrowIfDisposed()
    {
        if (_isDisposed)
        {
            throw new ObjectDisposedException(nameof(PreviewRenderScheduler));
        }
    }

    private readonly record struct ProxyKey(
        string ImageIdentity,
        long ImageVersion,
        PreviewProxyLevel ProxyLevel,
        NativePreviewColorConfiguration ColorConfiguration,
        int Orientation);
}
