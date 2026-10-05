using System.Text.Json.Serialization;

namespace Watermark.App.Models.Templates;

public sealed class FontSpec
{
    /// <summary>
    /// Stable application-owned font identity resolved by FontRegistry. It is
    /// deliberately independent of an absolute file path and of any UI font
    /// handle.
    /// </summary>
    public required string FontId { get; init; }

    /// <summary>
    /// User-facing point size in the normalized visual design space. Managed
    /// converts it to logical pixels with 96 / 72, then applies visual and
    /// placement-local scale before Native receives it.
    /// </summary>
    public required decimal FontSizePt { get; init; }

    /// <summary>
    /// Requests italic styling independently of the registered face. Upright
    /// faces receive a synthetic oblique; native italic faces are not slanted twice.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Italic { get; init; }

    /// <summary>Requests bold styling in addition to the registered face.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Bold { get; init; }

    public ArgbColor? Color { get; init; }

    /// <summary>Runtime provenance; automatic colors are selected from rendered background pixels.</summary>
    [JsonIgnore]
    public bool AutoForeground { get; init; }
}
