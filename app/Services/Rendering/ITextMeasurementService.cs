using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Reads exact final-pixel font metrics without owning any InfoBar layout
/// semantics. The production implementation delegates to the bundled Native
/// FreeType + HarfBuzz measurement API.
/// </summary>
public interface ITextMeasurementService
{
    TextMeasurement Measure(string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
        bool syntheticItalic = false, bool syntheticBold = false, NativeFontFallbacks? fontFallbacks = null);
}
