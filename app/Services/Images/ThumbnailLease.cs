using Avalonia.Media.Imaging;

namespace Watermark.App.Services.Images;

/// <summary>
/// A UI borrow from ThumbnailCache. Disposing it is the explicit signal that
/// an item container no longer displays the bitmap and allows deferred native
/// bitmap disposal after eviction.
/// </summary>
public sealed class ThumbnailLease : IDisposable
{
    private ThumbnailCache? _owner;
    private ThumbnailCache.Entry? _entry;

    internal ThumbnailLease(ThumbnailCache owner, ThumbnailCache.Entry entry)
    {
        _owner = owner;
        _entry = entry;
    }

    public WriteableBitmap Bitmap => _entry?.Bitmap
        ?? throw new ObjectDisposedException(nameof(ThumbnailLease));

    public void Dispose()
    {
        var owner = Interlocked.Exchange(ref _owner, null);
        var entry = Interlocked.Exchange(ref _entry, null);
        if (owner is not null && entry is not null)
        {
            owner.Release(entry);
        }
    }
}
