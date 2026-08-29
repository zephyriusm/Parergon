using Avalonia.Media.Imaging;
using Watermark.App.Models.Images;
using Watermark.App.Services.Images;
using Watermark.App.Services.Native;
using Xunit;

namespace Watermark.TemplateContractTests;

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

    private static WriteableBitmap CreateBitmap()
    {
        using var frame = ManagedNativePreviewFrameFactory.CreateTestFrame(1, 1, 0);
        return NativePreviewFrameBitmapBridge.Create(frame);
    }
}
