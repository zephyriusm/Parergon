using Avalonia.Media.Imaging;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Templates;

/// <summary>
/// Serializes background template rendering and owns a bounded LRU bitmap cache.
/// UI leases keep evicted bitmaps alive until their last borrower releases them.
/// </summary>
public sealed class TemplateThumbnailService : IDisposable {
    private readonly object _sync = new();
    private readonly ITemplateThumbnailRenderer _renderer;
    private readonly long _maxBytes;
    private readonly int _maxEntries;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _lru = [];
    private readonly SemaphoreSlim _renderGate = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private long _cachedBytes;
    private bool _isDisposed;

    public TemplateThumbnailService(ITemplateThumbnailRenderer renderer, TemplateThumbnailSettings settings) {
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.MaxBytes <= 0 || settings.MaxEntries <= 0 || settings.TargetLongEdge <= 0) {
            throw new ArgumentOutOfRangeException(nameof(settings), "Thumbnail dimensions and cache limits must be positive.");
        }

        _maxBytes = settings.MaxBytes;
        _maxEntries = settings.MaxEntries;
    }

    /// <summary>
    /// Estimated BGRA pixel bytes of cache members. Evicted bitmaps with active
    /// leases remain owned by their borrowers and are not included in this count.
    /// </summary>
    public long CachedBytes {
        get {
            lock (_sync) {
                return _cachedBytes;
            }
        }
    }

    public int CachedEntryCount {
        get {
            lock (_sync) {
                return _entries.Count;
            }
        }
    }

    public async Task<TemplateThumbnailLease> AcquireAsync(
        TemplateThumbnailRequest request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Key);
        ArgumentNullException.ThrowIfNull(request.Template);
        if (request.TargetLongEdge <= 0) {
            throw new ArgumentOutOfRangeException(nameof(request), "The thumbnail long edge must be positive.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync) {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            if (TryAcquireCached(request.Key, out var cached)) {
                return cached;
            }
        }

        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, _shutdown.Token);
        var operationToken = linkedCancellation.Token;
        await _renderGate.WaitAsync(operationToken).ConfigureAwait(false);
        try {
            operationToken.ThrowIfCancellationRequested();
            lock (_sync) {
                ObjectDisposedException.ThrowIf(_isDisposed, this);
                // A previous waiter may have filled this key while we waited.
                if (TryAcquireCached(request.Key, out var cached)) {
                    return cached;
                }
            }

            Bitmap? bitmap = null;
            try {
                bitmap = await Task.Run(() => {
                    operationToken.ThrowIfCancellationRequested();
                    return _renderer.Render(request);
                }, operationToken).ConfigureAwait(false);
                if (bitmap is null) {
                    throw new InvalidOperationException("The template thumbnail renderer returned no bitmap.");
                }

                operationToken.ThrowIfCancellationRequested();
                var byteCount = GetBitmapBytes(bitmap);
                lock (_sync) {
                    ObjectDisposedException.ThrowIf(_isDisposed, this);
                    operationToken.ThrowIfCancellationRequested();
                    var cachedBytes = checked(_cachedBytes + byteCount);
                    var entry = new Entry(request.Key, bitmap, byteCount, _lru.AddFirst(request.Key));
                    _entries.Add(request.Key, entry);
                    _cachedBytes = cachedBytes;
                    bitmap = null; // The cache entry now owns the bitmap.
                    var lease = Acquire(entry);
                    Trim();
                    return lease;
                }
            }
            finally {
                // Native rendering cannot be interrupted. A result produced
                // after cancellation/shutdown must never enter the cache.
                bitmap?.Dispose();
            }
        }
        finally {
            _renderGate.Release();
        }
    }

    public void Dispose() {
        lock (_sync) {
            if (_isDisposed) {
                return;
            }

            _isDisposed = true;
            while (_lru.Last is { } last) {
                RemoveFromCache(_entries[last.Value]);
            }
        }

        // Do not wait for an in-flight renderer on the UI thread. Its own
        // continuation releases the result; queued waiters are canceled now.
        // The gate/source remain valid for those outstanding continuations.
        _shutdown.Cancel();
    }

    internal void Release(Entry entry) {
        lock (_sync) {
            if (entry.LeaseCount <= 0) {
                throw new InvalidOperationException("The template thumbnail lease count is invalid.");
            }

            entry.LeaseCount--;
            if (!entry.IsCached && entry.LeaseCount == 0) {
                entry.Bitmap.Dispose();
            }
        }
    }

    private bool TryAcquireCached(string key, out TemplateThumbnailLease lease) {
        if (_entries.TryGetValue(key, out var entry)) {
            _lru.Remove(entry.LruNode);
            _lru.AddFirst(entry.LruNode);
            lease = Acquire(entry);
            return true;
        }

        lease = null!;
        return false;
    }

    private TemplateThumbnailLease Acquire(Entry entry) {
        entry.LeaseCount = checked(entry.LeaseCount + 1);
        return new TemplateThumbnailLease(this, entry);
    }

    private void Trim() {
        while ((_cachedBytes > _maxBytes || _entries.Count > _maxEntries) && _lru.Last is { } last) {
            // Even leased entries leave the cache to keep its size bounded.
            // Their bitmaps are disposed only when the last lease is released.
            RemoveFromCache(_entries[last.Value]);
        }
    }

    private void RemoveFromCache(Entry entry) {
        _entries.Remove(entry.Key);
        _lru.Remove(entry.LruNode);
        _cachedBytes -= entry.ByteCount;
        entry.IsCached = false;
        if (entry.LeaseCount == 0) {
            entry.Bitmap.Dispose();
        }
    }

    private static long GetBitmapBytes(Bitmap bitmap) {
        var size = bitmap.PixelSize;
        if (size.Width <= 0 || size.Height <= 0) {
            throw new InvalidOperationException("Template thumbnail dimensions must be positive.");
        }

        return checked((long)size.Width * size.Height * 4L);
    }

    internal sealed class Entry(
        string key,
        Bitmap bitmap,
        long byteCount,
        LinkedListNode<string> lruNode) {
        public string Key { get; } = key;
        public Bitmap Bitmap { get; } = bitmap;
        public long ByteCount { get; } = byteCount;
        public LinkedListNode<string> LruNode { get; } = lruNode;
        public bool IsCached { get; set; } = true;
        public int LeaseCount { get; set; }
    }
}
