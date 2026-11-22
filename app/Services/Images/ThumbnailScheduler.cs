using System.Diagnostics;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Parergon.App.Models.Images;
using Parergon.App.Services.Native;

namespace Parergon.App.Services.Images;

/// <summary>
/// A bounded, independently-owned thumbnail work queue. It shares neither a
/// queue nor request keys with PreviewRenderScheduler. Cancellation suppresses
/// queued/stale results; a native decode already running is allowed to finish.
/// </summary>
public sealed class ThumbnailScheduler : IDisposable
{
    private readonly object                                                        _sync = new();
    private readonly ThumbnailCache                                                _cache;
    private readonly NativeThumbnailBitmapRenderer                                 _renderer;
    private readonly CancellationTokenSource                                       _shutdown    = new();
    private readonly Dictionary<ThumbnailKey, Operation>                           _operations  = [];
    private readonly PriorityQueue<QueuedOperation, (int Priority, long Sequence)> _queue       = new();
    private readonly SemaphoreSlim                                                 _queueSignal = new(0);
    private readonly Task[]                                                        _workers;
    private          long                                                          _sequence;
    private          bool                                                          _isDisposed;

    public ThumbnailScheduler(
        ThumbnailCache cache,
        NativeThumbnailBitmapRenderer renderer,
        ThumbnailSettings settings)
    {
        _cache    = cache ?? throw new ArgumentNullException(nameof(cache));
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.ThumbnailWorkerCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(settings));
        }

        _workers = Enumerable.Range(0, settings.ThumbnailWorkerCount)
            .Select(_ => Task.Run(WorkerAsync))
            .ToArray();
    }

    public void Request(
        ThumbnailRequest request,
        ThumbnailPriority priority,
        Action<ThumbnailLease> commit,
        Action<Exception> fail)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(fail);

        if (_cache.TryAcquire(request.Key) is { } cachedLease)
        {
            _cache.SetRetention(request.Key, priority);
            commit(cachedLease);
            return;
        }

        lock (_sync)
        {
            ThrowIfDisposed();
            if (_operations.TryGetValue(request.Key, out var existing))
            {
                existing.Subscribers.Add(new Subscriber(commit, fail));
                if (!existing.IsRunning && priority < existing.Priority)
                {
                    existing.Priority = priority;
                    Enqueue(existing);
                }

                return;
            }

            var operation = new Operation(request, priority);
            operation.Subscribers.Add(new Subscriber(commit, fail));
            _operations.Add(request.Key, operation);
            Enqueue(operation);
        }
    }

    /// <summary>
    /// Cancels obsolete queued work and prevents an in-progress native decode
    /// from publishing a result after a viewport/image collection transition.
    /// </summary>
    public void CancelExcept(IReadOnlySet<ThumbnailKey> keysToKeep)
    {
        ArgumentNullException.ThrowIfNull(keysToKeep);
        lock (_sync)
        {
            foreach (var operation in _operations.Values.Where(operation => !keysToKeep.Contains(operation.Request.Key))
                         .ToArray())
            {
                operation.IsCancelled = true;
                operation.Subscribers.Clear();
                _operations.Remove(operation.Request.Key);
            }
        }
    }

    public void CancelImage(string imageIdentity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imageIdentity);
        lock (_sync)
        {
            foreach (var operation in _operations.Values
                         .Where(operation =>
                             StringComparer.OrdinalIgnoreCase.Equals(operation.Request.Key.ImageIdentity,
                                 imageIdentity))
                         .ToArray())
            {
                operation.IsCancelled = true;
                operation.Subscribers.Clear();
                _operations.Remove(operation.Request.Key);
            }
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
            foreach (var operation in _operations.Values)
            {
                operation.IsCancelled = true;
                operation.Subscribers.Clear();
            }

            _operations.Clear();
        }

        _shutdown.Cancel();
        _queueSignal.Release(_workers.Length);
        _cache.Dispose();
    }

    private async Task WorkerAsync()
    {
        try
        {
            while (true)
            {
                await _queueSignal.WaitAsync(_shutdown.Token).ConfigureAwait(false);
                Operation? operation;
                lock (_sync)
                {
                    operation = DequeueCurrent();
                    if (operation is not null)
                    {
                        operation.IsRunning = true;
                    }
                }

                if (operation is null)
                {
                    continue;
                }

                WriteableBitmap? bitmap  = null;
                Exception?       failure = null;
                try
                {
                    if (operation.IsCancelled)
                    {
                        continue;
                    }

                    bitmap = _renderer.Render(
                        operation.Request.SourcePath,
                        operation.Request.Format,
                        operation.Request.Orientation,
                        operation.Request.Key.TargetLongEdge);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }

                List<Subscriber>? subscribers = null;
                ThumbnailPriority retention   = ThumbnailPriority.Remaining;
                lock (_sync)
                {
                    if (_operations.TryGetValue(operation.Request.Key, out var current)
                        && ReferenceEquals(current, operation)
                        && !operation.IsCancelled)
                    {
                        _operations.Remove(operation.Request.Key);
                        subscribers = [.. operation.Subscribers];
                        retention   = operation.Priority;
                    }
                }

                if (subscribers is null || subscribers.Count == 0)
                {
                    bitmap?.Dispose();
                    continue;
                }

                if (failure is not null)
                {
                    PublishFailure(subscribers, failure);
                    continue;
                }

                if (bitmap is null)
                {
                    PublishFailure(subscribers,
                        new InvalidOperationException("Thumbnail producer returned no bitmap."));
                    continue;
                }

                var leases = _cache.StoreAndAcquire(
                    operation.Request.Key,
                    bitmap,
                    retention,
                    subscribers.Count);
                PublishSuccess(subscribers, leases);
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Trace.WriteLine($"Thumbnail scheduler worker stopped: {exception}");
        }
    }

    private Operation? DequeueCurrent()
    {
        while (_queue.TryDequeue(out var queued, out _))
        {
            if (queued.Operation.IsCancelled
                || queued.Operation.IsRunning
                || queued.Generation != queued.Operation.Generation
                || !_operations.TryGetValue(queued.Operation.Request.Key, out var current)
                || !ReferenceEquals(current, queued.Operation))
            {
                continue;
            }

            return queued.Operation;
        }

        return null;
    }

    private void Enqueue(Operation operation)
    {
        operation.Generation = checked(operation.Generation + 1);
        _queue.Enqueue(
            new QueuedOperation(operation, operation.Generation),
            ((int)operation.Priority, checked(++_sequence)));
        _queueSignal.Release();
    }

    private static void PublishSuccess(
        IReadOnlyList<Subscriber> subscribers,
        IReadOnlyList<ThumbnailLease> leases)
    {
        if (subscribers.Count != leases.Count)
        {
            foreach (var lease in leases)
            {
                lease.Dispose();
            }

            return;
        }

        for (var index = 0; index < subscribers.Count; index++)
        {
            var subscriber = subscribers[index];
            var lease      = leases[index];
            Dispatcher.UIThread.Post(() =>
            {
                subscriber.Commit(lease);
            });
        }
    }

    private static void PublishFailure(IReadOnlyList<Subscriber> subscribers, Exception failure)
    {
        foreach (var subscriber in subscribers)
        {
            Dispatcher.UIThread.Post(() => subscriber.Fail(failure));
        }
    }

    private void ThrowIfDisposed()
    {
        if (_isDisposed)
        {
            throw new ObjectDisposedException(nameof(ThumbnailScheduler));
        }
    }

    private sealed class Operation
    {
        public Operation(ThumbnailRequest request, ThumbnailPriority priority)
        {
            Request  = request;
            Priority = priority;
        }

        public int Generation
        {
            get;
            set;
        }

        public bool IsCancelled
        {
            get;
            set;
        }

        public bool IsRunning
        {
            get;
            set;
        }

        public ThumbnailPriority Priority
        {
            get;
            set;
        }

        public ThumbnailRequest Request
        {
            get;
        }

        public List<Subscriber> Subscribers
        {
            get;
        } = [];
    }

    private sealed record QueuedOperation(Operation Operation, int Generation);

    private sealed record Subscriber(Action<ThumbnailLease> Commit, Action<Exception> Fail);
}
