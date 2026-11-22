namespace Parergon.App.Models.Fonts;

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
    bool IsAvailable)
{
    /// <summary>Zero-based member of a font collection; zero for a single font.</summary>
    public int FaceIndex
    {
        get;
        init;
    }

    /// <summary>One-based variable-font named instance; zero uses the default.</summary>
    public int NamedInstanceIndex
    {
        get;
        init;
    }

    public int FreeTypeFaceIndex => FaceIndex | (NamedInstanceIndex << 16);
}
