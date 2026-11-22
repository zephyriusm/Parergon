using Parergon.App.Models.Fonts;

namespace Parergon.App.Services.Fonts;

/// <summary>
/// Selects registered faces for the text toolbar, preferring native styles
/// before a regular face that can receive additional bold or italic styling.
/// </summary>
public static class FontStyleSelector
{
    public static bool IsBold(FontResource font) => font.Weight >= 600;

    public static bool IsItalic(FontResource font) =>
        font.Style.Contains("italic", StringComparison.OrdinalIgnoreCase)
        || font.Style.Contains("oblique", StringComparison.OrdinalIgnoreCase);

    /// <summary>Prefers native bold/italic, then a face for synthetic styling.</summary>
    public static FontResource? FindStyledFace(
        IEnumerable<FontResource> fonts,
        string family,
        bool bold,
        bool italic,
        int preferredWeight)
    {
        var available = fonts.ToArray();
        return FindFace(available, family, bold, italic, preferredWeight)
               ?? (italic ? FindFace(available, family, bold, false, preferredWeight) : null)
               ?? (bold ? FindFace(available, family, false, italic, 400) : null)
               ?? (bold && italic ? FindFace(available, family, false, false, 400) : null);
    }

    public static FontResource? FindFace(
        IEnumerable<FontResource> fonts,
        string family,
        bool bold,
        bool italic,
        int preferredWeight)
    {
        return fonts
            .Where(font => font.IsAvailable
                           && string.Equals(font.Family, family, StringComparison.Ordinal)
                           && IsBold(font) == bold
                           && IsItalic(font) == italic)
            .OrderBy(font => Math.Abs(font.Weight - preferredWeight))
            .ThenBy(font => font.Id, StringComparer.Ordinal)
            .FirstOrDefault();
    }
}
