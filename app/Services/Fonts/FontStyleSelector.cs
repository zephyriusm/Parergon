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
}
