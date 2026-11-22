using System.Collections.Immutable;

namespace Parergon.App.Models.Templates.Documents;

public sealed record TemplateEntryMetadata
{
    public required string Name
    {
        get;
        init;
    }

    public string Description
    {
        get;
        init;
    } = "";

    public ImmutableArray<string> Tags
    {
        get;
        init;
    } = [];

    public TemplateCategory Category
    {
        get;
        init;
    } = TemplateCategory.None;

    public required string ThumbnailId
    {
        get;
        init;
    }

    public TemplateOrigin? Origin
    {
        get;
        init;
    }

    public static TemplateEntryMetadata FromDocument(TemplateLibraryDocument document) => new()
    {
        Name        = document.Name,
        Description = document.Description,
        Tags        = document.Tags,
        Category    = document.Category,
        ThumbnailId = document.ThumbnailId,
        Origin      = document.Origin,
    };

    public bool HasSameValues(TemplateEntryMetadata other) => Name == other.Name
                                                              && Description == other.Description &&
                                                              Category == other.Category
                                                              && ThumbnailId == other.ThumbnailId &&
                                                              Origin == other.Origin
                                                              && !Tags.IsDefault && !other.Tags.IsDefault &&
                                                              Tags.SequenceEqual(other.Tags, StringComparer.Ordinal);
}
