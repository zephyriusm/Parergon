using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates.Gallery;

/// <summary>A validated, detached Studio design captured before any photo validation starts.</summary>
public sealed class GalleryDraftApplication
{
    internal GalleryDraftApplication(string draftId, TemplateSnapshot snapshot, TemplateEntryMetadata metadata)
    {
        DraftId  = draftId;
        Snapshot = snapshot;
        Metadata = metadata;
    }

    public string DraftId
    {
        get;
    }

    public TemplateSnapshot Snapshot
    {
        get;
    }

    public TemplateEntryMetadata Metadata
    {
        get;
    }
}

public sealed partial class GalleryInstanceService
{
    public GalleryDraftApplication CaptureDraft(StudioDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        // The same atomic capture boundary rejects pending input and validates a complete snapshot.
        // Capturing for Gallery performs no library write and does not accept a save baseline.
        var capture = draft.CaptureSave();
        var metadata = capture.Metadata with
        {
            Category = TemplateCategoryClassifier.Classify(capture.Snapshot.Definition),
            Origin = new TemplateOrigin { DraftId = capture.DraftId },
        };
        _serializer.ValidateMetadata(metadata);
        return new(capture.DraftId, capture.Snapshot, metadata);
    }

    public GalleryWatermarkInstance ApplyDraft(GalleryDraftApplication application, string photoId)
    {
        ArgumentNullException.ThrowIfNull(application);
        ValidatePhotoId(photoId);
        var snapshot = _serializer.ValidateSnapshot(application.Snapshot);
        return new(photoId, snapshot, new TemplateOrigin { DraftId = application.DraftId },
            application.Metadata with { });
    }

    private static void ValidatePhotoId(string photoId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(photoId);
        if (photoId.Any(char.IsControl))
        {
            throw new ArgumentException("A photo identity cannot contain control characters.", nameof(photoId));
        }
    }
}
