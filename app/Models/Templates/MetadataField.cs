using System.Text.Json.Serialization;

namespace Watermark.App.Models.Templates;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(MetadataField), "metadata")]
[JsonDerivedType(typeof(LiteralText), "literal")]
public abstract class TextSegment
{
    public int Priority { get; init; }
}

/// <summary>
/// Describes a metadata value to render; it does not contain an image's actual EXIF value.
/// </summary>
public sealed class MetadataField : TextSegment
{
    public required string Source { get; init; }

    public string? Prefix { get; init; }

    public string? Suffix { get; init; }

    public string? DateFormat { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ValueFormat { get; init; }

    /// <summary>
    /// Overrides the template-level metadata default when specified.
    /// </summary>
    public MissingMetadataBehavior? OnMissing { get; init; }

    public string? Fallback { get; init; }
}

public sealed class LiteralText : TextSegment
{
    public required string Value { get; init; }
}
