using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Rendering;

public interface IFontFallbackDiagnosticsService
{
    TextMeasurementDiagnostics MeasureWithFallbackDiagnostics(
        string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
        bool syntheticItalic = false, bool syntheticBold = false,
        NativeFontFallbacks? fontFallbacks = null);
}
