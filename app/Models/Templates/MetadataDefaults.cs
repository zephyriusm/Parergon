namespace Watermark.App.Models.Templates;

public sealed class MetadataDefaults
{
    public MissingMetadataBehavior OnMissing { get; init; } = MissingMetadataBehavior.Hide;
}
