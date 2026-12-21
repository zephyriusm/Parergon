using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>
/// Batch editing: while the previewed photo is selected, every field change, reset and
/// explicit template choice is also written to the other selected photos. Each peer only
/// receives the changed fields its own template exposes, so its other adjustments survive.
/// </summary>
public sealed partial class GalleryWorkspaceViewModel
{
    private sealed record PeerEdit(
        ImageItemViewModel Photo,
        GalleryWatermarkInstance Instance,
        long Revision,
        ImageFileVersion Version,
        PhotoCropSpec Crop,
        ImageMetadataOverride? Metadata,
        GalleryInstanceCandidate Candidate,
        PhotoState Before);

    private int _lastBatchApplied;
    private int _lastBatchTargets;

    /// <summary>Number of photos a change applies to, including the previewed photo.</summary>
    public int BatchEditCount => Session.SelectedImage is { } current ? BatchPeers(current).Count + 1 : 0;

    public bool IsBatchEditing => BatchEditCount > 1;

    public string BatchEditStatus => !IsBatchEditing
        ? ""
        : _lastBatchTargets > 0 && _lastBatchApplied < _lastBatchTargets
            ? string.Format(_localization.Culture,
                Text("Gallery_BatchPartial", "Applied to {0} of {1} selected photos"), _lastBatchApplied,
                _lastBatchTargets)
            : string.Format(_localization.Culture,
                Text("Gallery_BatchHint", "Changes apply to all {0} selected photos"), BatchEditCount);

    /// <summary>Other photos edited together with <paramref name="current"/>; none unless it is itself selected.</summary>
    private IReadOnlyList<ImageItemViewModel> BatchPeers(ImageItemViewModel current) => current.IsSelected
        ? Session.Images.Where(photo =>
            photo.IsSelected && !ReferenceEquals(photo, current) && photo.WatermarkInstance is not null).ToArray()
        : [];

    private async Task<IReadOnlyList<PeerEdit>> PreparePeerEditsAsync(ImageItemViewModel current,
        IReadOnlyList<GalleryFieldOverride> edits, IReadOnlyList<GalleryFieldKey> resets,
        CancellationToken cancellationToken)
    {
        // Buffers flushed for a photo that is no longer previewed (for example before export)
        // were typed under an earlier selection, so they stay on that photo alone.
        var peers    = ReferenceEquals(Session.SelectedImage, current) ? BatchPeers(current) : [];
        var prepared = new List<PeerEdit>();
        var ppi      = CapturePpi();
        foreach (var photo in peers)
        {
            var instance = photo.WatermarkInstance!;
            var keys = _instances.GetFields(instance)
                .Select(field => new GalleryFieldKey(field.Target, field.Rule.Property)).ToHashSet();
            var peerEdits  = edits.Where(edit => keys.Contains(edit.Key)).ToArray();
            var peerResets = resets.Where(keys.Contains).ToArray();
            if (peerEdits.Length + peerResets.Length == 0)
            {
                continue;
            }

            try
            {
                var crop      = photo.Crop;
                var before    = CapturePhotoState(photo);
                var candidate = _instances.CaptureCandidate(instance, peerEdits, peerResets);
                var input     = Input(photo, candidate.Materialized.Snapshot, ppi);
                await _renderer.ValidateAsync(input, cancellationToken);
                prepared.Add(new(photo, instance, instance.EditRevision, photo.Version, crop, input.MetadataOverride,
                    candidate, before));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // A peer whose own constraints or photo reject the value keeps its effect;
                // the batch status reports how many photos actually changed.
            }
        }

        _lastBatchTargets = peers.Count + 1;
        _lastBatchApplied = 1;
        return prepared;
    }

    private bool IsPeerCurrent(PeerEdit peer) => Session.Images.Contains(peer.Photo) && peer.Photo.IsSelected
        && ReferenceEquals(peer.Photo.WatermarkInstance, peer.Instance) && peer.Instance.EditRevision == peer.Revision
        && Equals(peer.Photo.Version, peer.Version) && Equals(peer.Photo.Crop, peer.Crop) &&
        Equals(Session.CaptureMetadataOverride(peer.Photo), peer.Metadata);

    /// <summary>Commits the previewed photo and its still-current peers as one atomic, single-step change.</summary>
    private void CommitWithPeers(ImageItemViewModel photo, GalleryWatermarkInstance instance,
        GalleryInstanceCandidate candidate,
        PhotoState before, IReadOnlyList<PeerEdit> peers, Action? afterCommit = null)
    {
        var current = peers.Where(IsPeerCurrent).ToArray();
        _instances.CommitBatch([(instance, candidate), .. current.Select(peer => (peer.Instance, peer.Candidate))]);
        foreach (var peer in current)
        {
            ForgetFields(peer.Instance.InstanceId);
        }

        afterCommit?.Invoke();
        RecordHistory([before, .. current.Select(peer => peer.Before)],
            [CapturePhotoState(photo), .. current.Select(peer => CapturePhotoState(peer.Photo))]);
        _lastBatchApplied = current.Length + 1;
        RefreshBatchState();
    }

    private void RefreshBatchState()
    {
        RefreshMixedValues();
        RefreshOverrideFlags();
        OnPropertyChanged(nameof(BatchEditCount));
        OnPropertyChanged(nameof(IsBatchEditing));
        OnPropertyChanged(nameof(BatchEditStatus));
    }

    private void OnBatchSelectionChanged()
    {
        _lastBatchTargets = 0;
        _lastBatchApplied = 0;
        RefreshBatchState();
    }

    /// <summary>Marks the previewed photo's fields that override their template value.</summary>
    private void RefreshOverrideFlags()
    {
        var overridden = ActiveInstance?.Overrides.Select(edit => edit.Key).ToHashSet() ?? [];
        foreach (var field in Fields)
        {
            field.IsOverridden =
                overridden.Contains(new GalleryFieldKey(field.Field.Target, field.Field.Rule.Property));
        }
    }

    /// <summary>Flags fields whose committed value differs on another selected photo.</summary>
    private void RefreshMixedValues()
    {
        var peers = Session.SelectedImage is { } current && ActiveInstance is not null ? BatchPeers(current) : [];
        foreach (var field in Fields)
        {
            var mixed = false;
            if (peers.Count != 0)
            {
                var value = DeclaredSignature(ActiveInstance!, field.Field);
                foreach (var peer in peers)
                {
                    var instance = peer.WatermarkInstance!;
                    var match = _instances.GetFields(instance).FirstOrDefault(candidate =>
                        candidate.Target == field.Field.Target && candidate.Rule.Property == field.Field.Rule.Property);
                    if (match is not null && DeclaredSignature(instance, match) != value)
                    {
                        mixed = true;
                        break;
                    }
                }
            }

            field.IsMixed = mixed;
        }
    }

    private string DeclaredSignature(GalleryWatermarkInstance instance, GalleryEditableField field)
    {
        var value = _instances.GetDeclaredValue(instance, field.Target, field.Rule.Property);
        try
        {
            return value.GetType().FullName + ":" +
                   JsonSerializer.Serialize(value, value.GetType(), TemplateDocumentSerializer.Options);
        }
        catch (Exception exception) when (exception is NotSupportedException or JsonException
                                              or InvalidOperationException)
        {
            return value.ToString() ?? "";
        }
    }
}
