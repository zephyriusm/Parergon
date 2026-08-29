namespace Watermark.App.Models.Fonts;

/// <summary>
/// One font explicitly registered by assets/fonts/fonts.json. The registry
/// never infers identity from a file name or from an installed system font.
/// </summary>
public sealed record FontResource(
    string Id,
    string Family,
    string DisplayName,
    string Style,
    int Weight,
    string RelativePath,
    string AbsolutePath,
    bool IsAvailable);
