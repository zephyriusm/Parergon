namespace Watermark.App.Models.Fonts;

/// <summary>
/// Location of the application-owned font registry. fonts.json is the sole
/// authority for font identity and its default font selection.
/// </summary>
public sealed record FontRegistryOptions(
    string FontDirectory,
    string? ManifestPath = null);
