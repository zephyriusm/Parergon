using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Models.Templates.Studio;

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
        var          capture      = draft.CaptureSave();
        var          metadata     = capture.Metadata with { Origin = new TemplateOrigin { DraftId = capture.DraftId } };
        const string validationId = "567ef1520c5c4ec4bc728a2a90a3a020";
        var          now          = DateTimeOffset.UnixEpoch.AddDays(1);
        // The envelope is only a metadata validation boundary. Its identity is never stored in the application.
        var validated = _serializer.Deserialize(_serializer.Serialize(new TemplateLibraryDocument
        {
            SchemaVersion = 2,
            TemplateId    = validationId,
            Name          = metadata.Name,
            Description   = metadata.Description,
            Tags          = metadata.Tags,
            Category      = metadata.Category,
            PreviewSample = metadata.PreviewSample,
            Origin        = metadata.Origin,
            Source        = TemplateSourceKind.User,
            EntryVersion  = 1,
            CreatedAt     = now,
            UpdatedAt     = now,
            CurrentRevision = new TemplateRevision
            {
                TemplateId = validationId, ContentRevision = 1, Snapshot = capture.Snapshot
            },
        }));
        return new(capture.DraftId, validated.CurrentRevision.Snapshot, TemplateEntryMetadata.FromDocument(validated));
    }

    public GalleryWatermarkInstance ApplyDraft(GalleryDraftApplication application, string photoId)
    {
        ArgumentNullException.ThrowIfNull(application);
        ValidatePhotoId(photoId);
        var snapshot = _serializer.DeserializeSnapshot(_serializer.SerializeSnapshot(application.Snapshot));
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
