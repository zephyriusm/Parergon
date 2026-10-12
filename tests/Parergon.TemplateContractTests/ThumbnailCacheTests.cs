using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Parergon.App.Models.Images;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ThumbnailCacheTests
{
    static ThumbnailCacheTests()
    {
        AvaloniaTestRuntime.EnsureInitialized();
    }

    [Fact]
    public void Lease_keeps_an_evicted_bitmap_alive_until_the_item_releases_it()
    {
        using var cache = new ThumbnailCache(new ThumbnailSettings
        {
            CacheMaxBytes = 4,
            CacheMaxEntries = 1,
        });
        var firstKey = new ThumbnailKey(
            "first.jpg",
            new ImageFileVersion(1, 1),
            1,
            ThumbnailColorConfiguration.SourceIccToSrgb);
        cache.Store(firstKey, CreateBitmap(), ThumbnailPriority.Visible);
        using var firstLease = Assert.IsType<ThumbnailLease>(cache.TryAcquire(firstKey));
        cache.RemoveImage("first.jpg");

        Assert.Equal(0, cache.CachedBytes);
        Assert.Equal(1, firstLease.Bitmap.PixelSize.Width);
        Assert.Null(cache.TryAcquire(firstKey));
    }

    [Fact]
    public void Image_removal_makes_cache_entry_ineligible()
    {
        using var cache = new ThumbnailCache(new ThumbnailSettings());
        var key = new ThumbnailKey(
            "removed.jpg",
            new ImageFileVersion(2, 3),
            1,
            ThumbnailColorConfiguration.SourceIccToSrgb);
        cache.Store(key, CreateBitmap(), ThumbnailPriority.NearVisible);

        cache.RemoveImage("removed.jpg");

        Assert.Null(cache.TryAcquire(key));
        Assert.Equal(0, cache.CachedBytes);
    }

    [Fact]
    public void Concurrent_disposal_releases_one_lease_and_keeps_other_borrowers_alive()
    {
        using var cache = new ThumbnailCache(new ThumbnailSettings());
        var key = new ThumbnailKey(
            "shared.jpg",
            new ImageFileVersion(1, 1),
            1,
            ThumbnailColorConfiguration.SourceIccToSrgb);
        var bitmap = new TrackingBitmap();
        var leases = cache.StoreAndAcquire(key, bitmap, ThumbnailPriority.Visible, leaseCount: 2);
        using var firstLease = leases[0];
        using var secondLease = leases[1];
        cache.RemoveImage(key.ImageIdentity);

        Parallel.For(0, 12, _ => firstLease.Dispose());

        Assert.Equal(0, cache.CachedBytes);
        Assert.Equal(0, bitmap.DisposeCount);
        Assert.Same(bitmap, secondLease.Bitmap);
        Assert.Throws<ObjectDisposedException>(() => firstLease.Bitmap);

        secondLease.Dispose();

        Assert.Equal(1, bitmap.DisposeCount);
        Assert.Throws<ObjectDisposedException>(() => secondLease.Bitmap);
        firstLease.Dispose();
        secondLease.Dispose();
        Assert.Equal(1, bitmap.DisposeCount);
    }

    [Fact]
    public void Lower_priority_entries_are_evicted_before_more_important_older_entries()
    {
        using var cache = new ThumbnailCache(new ThumbnailSettings
        {
            CacheMaxBytes = 8,
            CacheMaxEntries = 2,
        });
        var visibleKey = CreateKey("visible.jpg");
        var remainingKey = CreateKey("remaining.jpg");
        var incomingKey = CreateKey("incoming.jpg");
        cache.Store(visibleKey, CreateBitmap(), ThumbnailPriority.Visible);
        cache.Store(remainingKey, CreateBitmap(), ThumbnailPriority.Remaining);
        using (var recentLease = Assert.IsType<ThumbnailLease>(cache.TryAcquire(remainingKey)))
        {
            Assert.Equal(1, recentLease.Bitmap.PixelSize.Width);
        }

        cache.Store(incomingKey, CreateBitmap(), ThumbnailPriority.NearVisible);

        Assert.Null(cache.TryAcquire(remainingKey));
        using var visibleLease = Assert.IsType<ThumbnailLease>(cache.TryAcquire(visibleKey));
        using var incomingLease = Assert.IsType<ThumbnailLease>(cache.TryAcquire(incomingKey));
        Assert.Equal(8, cache.CachedBytes);
    }

    [Fact]
    public void Cache_hits_protect_recent_entries_when_priorities_are_equal()
    {
        using var cache = new ThumbnailCache(new ThumbnailSettings
        {
            CacheMaxBytes = 8,
            CacheMaxEntries = 2,
        });
        var firstKey = CreateKey("first.jpg");
        var secondKey = CreateKey("second.jpg");
        var thirdKey = CreateKey("third.jpg");
        cache.Store(firstKey, CreateBitmap(), ThumbnailPriority.NearVisible);
        cache.Store(secondKey, CreateBitmap(), ThumbnailPriority.NearVisible);
        using (var recentLease = Assert.IsType<ThumbnailLease>(cache.TryAcquire(firstKey)))
        {
            Assert.Equal(1, recentLease.Bitmap.PixelSize.Width);
        }

        cache.Store(thirdKey, CreateBitmap(), ThumbnailPriority.NearVisible);

        Assert.Null(cache.TryAcquire(secondKey));
        using var firstLease = Assert.IsType<ThumbnailLease>(cache.TryAcquire(firstKey));
        using var thirdLease = Assert.IsType<ThumbnailLease>(cache.TryAcquire(thirdKey));
        Assert.Equal(8, cache.CachedBytes);
    }

    private static ThumbnailKey CreateKey(string imageIdentity)
    {
        return new ThumbnailKey(imageIdentity, new ImageFileVersion(1, 1), 1,
            ThumbnailColorConfiguration.SourceIccToSrgb);
    }

    private static WriteableBitmap CreateBitmap()
    {
        using var frame = ManagedNativePreviewFrameFactory.CreateTestFrame(1, 1, 0);
        return NativePreviewFrameBitmapBridge.Create(frame);
    }

    private sealed class TrackingBitmap() : WriteableBitmap(
        new PixelSize(1, 1), new Vector(96d, 96d), PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul)
    {
        private int _disposeCount;

        public int DisposeCount => Volatile.Read(ref _disposeCount);

        public override void Dispose()
        {
            Interlocked.Increment(ref _disposeCount);
            base.Dispose();
        }
    }
}
