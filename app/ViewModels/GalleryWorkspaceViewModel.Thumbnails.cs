using Parergon.App.Models.Images;

namespace Parergon.App.ViewModels;

public sealed partial class GalleryWorkspaceViewModel {
    private readonly SemaphoreSlim _thumbnailSlots = new(2);
    private readonly Dictionary<string, (string Instance, long Revision, long Context, ImageMetadataOverride? Metadata, Task Work)> _effectThumbnails = new(StringComparer.Ordinal);
    public Task EffectThumbnailsWork => Task.WhenAll(_effectThumbnails.Values.Select(item => item.Work));

    private void QueueEffectThumbnail(ImageItemViewModel photo) {
        if (_disposed || _renderer is null || _instances is null) return;
        if (photo.V8WatermarkInstance is not { } instance) {
            _effectThumbnails.Remove(photo.PhotoId);
            photo.SetEffectThumbnail(null);
            return;
        }
        var revision = instance.EditRevision;
        var context = _contextRevision;
        var metadata = Session.CaptureMetadataOverride(photo);
        if (_effectThumbnails.TryGetValue(photo.PhotoId, out var current) && current.Instance == instance.InstanceId
            && current.Revision == revision && current.Context == context && Equals(current.Metadata, metadata)) return;
        photo.SetEffectThumbnail(null);
        var token = _lifetime.Token;
        var work = RenderEffectThumbnailAsync(photo, instance.InstanceId, revision, context, metadata, token);
        _effectThumbnails[photo.PhotoId] = (instance.InstanceId, revision, context, metadata, work);
    }

    private async Task RenderEffectThumbnailAsync(ImageItemViewModel photo, string instanceId, long revision,
        long context, ImageMetadataOverride? metadata, CancellationToken cancellationToken) {
        try {
            var input = Input(photo, _instances!.Materialize(photo.V8WatermarkInstance!).Snapshot, CapturePpi());
            await _thumbnailSlots.WaitAsync(cancellationToken);
            try {
                if (_disposed || !Session.Images.Contains(photo) || photo.V8WatermarkInstance?.InstanceId != instanceId
                    || photo.V8WatermarkInstance.EditRevision != revision || _contextRevision != context
                    || !Equals(Session.CaptureMetadataOverride(photo), metadata)) return;
                var result = await _renderer!.PreviewAsync(input, 192, cancellationToken);
                if (_disposed || !Session.Images.Contains(photo) || photo.V8WatermarkInstance?.InstanceId != instanceId
                    || photo.V8WatermarkInstance.EditRevision != revision || _contextRevision != context
                    || !Equals(Session.CaptureMetadataOverride(photo), metadata)) {
                    result.Bitmap.Dispose();
                    return;
                }
                photo.SetEffectThumbnail(result.Bitmap);
            } finally { _thumbnailSlots.Release(); }
        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
        } catch {
            // A thumbnail failure leaves the source thumbnail available; the
            // selected photo's preview reports its full contextual diagnostic.
        }
    }
}
