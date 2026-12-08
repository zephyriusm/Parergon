using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Studio;

namespace Parergon.App.ViewModels.Studio;

public sealed partial class StudioWorkspaceViewModel
{
    private StudioDraft? _pendingPhotoEffectDraft;

    /// <summary>Accepts an isolated candidate without bypassing the current draft's discard guard.</summary>
    public bool RequestOpenDraft(StudioDraft draft, string? samplePath = null,
        ImageMetadataOverride? metadataOverride = null, double? outputPpi = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.IsClosed)
        {
            throw new InvalidOperationException("A closed Studio draft cannot be opened again.");
        }

        if (ReferenceEquals(_activeDraft, draft))
        {
            return true;
        }

        if (!CanChangeDraft)
        {
            draft.Close();
            return false;
        }

        var capturedPath = string.IsNullOrWhiteSpace(samplePath) ? null : Path.GetFullPath(samplePath);
        if (HasUnsavedChanges)
        {
            _pendingPhotoEffectDraft = draft;
        }

        RequestDraftChange(() =>
        {
            _pendingPhotoEffectDraft = null;
            try
            {
                ReplaceDraft(draft);
                if (capturedPath is not null)
                {
                    _previewPpi = outputPpi;
                    _           = SetPreviewPhotoAsync(capturedPath, _lifetime.Token, metadataOverride);
                }
            }
            catch
            {
                if (!ReferenceEquals(_activeDraft, draft))
                {
                    draft.Close();
                }

                throw;
            }
        });
        return true;
    }

    private void ClosePendingPhotoEffectDraft()
    {
        var pending = _pendingPhotoEffectDraft;
        _pendingPhotoEffectDraft = null;
        pending?.Close();
    }
}
