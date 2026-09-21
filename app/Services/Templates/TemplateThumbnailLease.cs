using Avalonia.Media.Imaging;

namespace Watermark.App.Services.Templates;

/// <summary>
/// Keeps a displayed bitmap alive after cache eviction or service shutdown.
/// The bitmap must not be disposed directly or used after releasing this lease.
/// </summary>
public sealed class TemplateThumbnailLease : IDisposable {
    private readonly TemplateThumbnailService _owner;
    private TemplateThumbnailService.Entry? _entry;

    internal TemplateThumbnailLease(TemplateThumbnailService owner, TemplateThumbnailService.Entry entry) {
        _owner = owner;
        _entry = entry;
    }

    public Bitmap Bitmap => Volatile.Read(ref _entry)?.Bitmap
        ?? throw new ObjectDisposedException(nameof(TemplateThumbnailLease));

    public void Dispose() {
        // A single exchanged reference prevents two concurrent Dispose calls
        // from splitting ownership and losing the final reference release.
        var entry = Interlocked.Exchange(ref _entry, null);
        if (entry is not null) {
            _owner.Release(entry);
        }
    }
}
