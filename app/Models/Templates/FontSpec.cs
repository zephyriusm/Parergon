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

    public ArgbColor? Color { get; init; }
}
