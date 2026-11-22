using Avalonia.Media.Imaging;
using Parergon.App.Models.Images;

namespace Parergon.App.Services.Images;

/// <summary>
/// Thread-safe byte-bounded thumbnail cache. Cache membership owns each
/// bitmap; UI holders borrow through ThumbnailLease, so an evicted bitmap is
/// disposed only after the final visible item releases its lease.
/// </summary>
public sealed class ThumbnailCache : IDisposable
{
    private readonly object                          _sync = new();
    private readonly long                            _maxBytes;
    private readonly int                             _maxEntries;
    private readonly Dictionary<ThumbnailKey, Entry> _entries = [];
    private          long                            _accessSequence;
    private          long                            _cachedBytes;
    private          bool                            _isDisposed;

    public ThumbnailCache(ThumbnailSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.CacheMaxBytes <= 0 || settings.CacheMaxEntries <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(settings));
        }

        _maxBytes   = settings.CacheMaxBytes;
        _maxEntries = settings.CacheMaxEntries;
    }

    public long CachedBytes
    {
        get
        {
            lock (_sync)
            {
                return _cachedBytes;
            }
        }
    }

    public ThumbnailLease? TryAcquire(ThumbnailKey key)
    {
        lock (_sync)
        {
            if (_isDisposed || !_entries.TryGetValue(key, out var entry))
            {
                return null;
            }

            Touch(entry);
            entry.LeaseCount = checked(entry.LeaseCount + 1);
            return new ThumbnailLease(this, entry);
        }
    }

    public void Store(ThumbnailKey key, WriteableBitmap bitmap, ThumbnailPriority retention)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        lock (_sync)
        {
            if (_isDisposed)
            {
                bitmap.Dispose();
                return;
            }

            if (_entries.TryGetValue(key, out var existing))
            {
                existing.Retention = MinPriority(existing.Retention, retention);
                Touch(existing);
                bitmap.Dispose();
                return;
            }

            var entry = new Entry(
                key,
                bitmap,
                GetBitmapBytes(bitmap),
                retention);
            _entries.Add(key, entry);
            _cachedBytes = checked(_cachedBytes + entry.ByteCount);
            Trim();
        }
    }

    /// <summary>
    /// Stores one produced bitmap and atomically creates the UI leases needed
    /// by its current subscribers before eviction can run. This prevents a
    /// lower-priority just-produced thumbnail from being evicted between cache
    /// insertion and the UI dispatch that displays it.
    /// </summary>
    public IReadOnlyList<ThumbnailLease> StoreAndAcquire(
        ThumbnailKey key,
        WriteableBitmap bitmap,
        ThumbnailPriority retention,
        int leaseCount)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        if (leaseCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseCount));
        }

        lock (_sync)
        {
            if (_isDisposed)
            {
                bitmap.Dispose();
                return [];
            }

            if (!_entries.TryGetValue(key, out var entry))
            {
                entry = new Entry(
                    key,
                    bitmap,
                    GetBitmapBytes(bitmap),
                    retention);
                _entries.Add(key, entry);
                _cachedBytes = checked(_cachedBytes + entry.ByteCount);
            }
            else
            {
                entry.Retention = MinPriority(entry.Retention, retention);
                Touch(entry);
                bitmap.Dispose();
            }

            var leases = new ThumbnailLease[leaseCount];
            for (var index = 0; index < leases.Length; index++)
            {
                entry.LeaseCount = checked(entry.LeaseCount + 1);
                leases[index]    = new ThumbnailLease(this, entry);
            }

            Trim();
            return leases;
        }
    }

    public void SetRetention(ThumbnailKey key, ThumbnailPriority retention)
    {
        lock (_sync)
        {
            if (_entries.TryGetValue(key, out var entry))
            {
                entry.Retention = retention;
            }
        }
    }

    public void RemoveImage(string imageIdentity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imageIdentity);
        lock (_sync)
        {
            foreach (var entry in _entries.Values
                         .Where(entry =>
                             StringComparer.OrdinalIgnoreCase.Equals(entry.Key.ImageIdentity, imageIdentity))
                         .ToArray())
            {
                RemoveFromCache(entry);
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
            foreach (var entry in _entries.Values.ToArray())
            {
                RemoveFromCache(entry);
            }
        }
    }

    internal void Release(Entry entry)
    {
        lock (_sync)
        {
            if (entry.LeaseCount <= 0)
            {
                throw new InvalidOperationException("Thumbnail lease count is invalid.");
            }

            entry.LeaseCount--;
            if (!entry.IsCached && entry.LeaseCount == 0)
            {
                entry.Bitmap.Dispose();
            }
            else if (entry.IsCached)
            {
                Trim();
            }
        }
    }

    private void Trim()
    {
        while ((_cachedBytes > _maxBytes || _entries.Count > _maxEntries)
               && TryFindEvictionCandidate(out var candidate))
        {
            RemoveFromCache(candidate);
        }
    }

    private bool TryFindEvictionCandidate(out Entry candidate)
    {
        candidate = null!;
        foreach (var entry in _entries.Values)
        {
            if (entry.LeaseCount != 0)
            {
                continue;
            }

            if (candidate is null
                || entry.Retention > candidate.Retention
                || (entry.Retention == candidate.Retention
                    && entry.LastAccessSequence < candidate.LastAccessSequence))
            {
                candidate = entry;
            }
        }

        return candidate is not null;
    }

    private void RemoveFromCache(Entry entry)
    {
        if (!entry.IsCached)
        {
            return;
        }

        _entries.Remove(entry.Key);
        entry.IsCached =  false;
        _cachedBytes   -= entry.ByteCount;
        if (entry.LeaseCount == 0)
        {
            entry.Bitmap.Dispose();
        }
    }

    private void Touch(Entry entry)
    {
        entry.LastAccessSequence = checked(++_accessSequence);
    }

    private static ThumbnailPriority MinPriority(ThumbnailPriority left, ThumbnailPriority right)
    {
        return left <= right ? left : right;
    }

    private static long GetBitmapBytes(WriteableBitmap bitmap)
    {
        var pixelSize = bitmap.PixelSize;
        if (pixelSize.Width <= 0 || pixelSize.Height <= 0)
        {
            throw new InvalidOperationException("Thumbnail bitmap dimensions must be positive.");
        }

        return checked((long)pixelSize.Width * 4L * pixelSize.Height);
    }

    internal sealed class Entry
    {
        public Entry(
            ThumbnailKey key,
            WriteableBitmap bitmap,
            long byteCount,
            ThumbnailPriority retention)
        {
            Key       = key;
            Bitmap    = bitmap;
            ByteCount = byteCount;
            Retention = retention;
        }

        public long ByteCount
        {
            get;
        }

        public WriteableBitmap Bitmap
        {
            get;
        }

        public bool IsCached
        {
            get;
            set;
        } = true;

        public ThumbnailKey Key
        {
            get;
        }

        public int LeaseCount
        {
            get;
            set;
        }

        public long LastAccessSequence
        {
            get;
            set;
        }

        public ThumbnailPriority Retention
        {
            get;
            set;
        }
    }
}
