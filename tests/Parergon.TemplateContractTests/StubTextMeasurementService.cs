using System.Text;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Rendering;

namespace Parergon.TemplateContractTests;

/// <summary>
/// Deterministic test double for the production Native FreeType + HarfBuzz
/// measurement boundary. Production layout never estimates glyph widths; this
/// class exists solely to make Managed Grid tests independent of a native DLL.
/// </summary>
internal sealed class StubTextMeasurementService : ITextMeasurementService
{
    private readonly List<TextMeasurementCall> _calls = [];

    public IReadOnlyList<TextMeasurementCall> Calls => _calls;

    public TextMeasurement Measure(string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
        bool syntheticItalic = false, bool syntheticBold = false, NativeFontFallbacks? fontFallbacks = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (!double.IsFinite(fontSizePx) || fontSizePx <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fontSizePx));
        }

        var glyphCount = checked((uint)text.EnumerateRunes().Count());
        var measurement = new TextMeasurement(
            glyphCount * fontSizePx * 0.5d,
            fontSizePx * 0.8d,
            -(fontSizePx * 0.2d),
            fontSizePx,
            glyphCount,
            new TextInkBounds(
                true,
                0d,
                -(fontSizePx * 0.7d),
                glyphCount * fontSizePx * 0.5d,
                fontSizePx * 0.2d));
        _calls.Add(new TextMeasurementCall(fontPath, text, fontSizePx, measurement, fontFaceIndex,
            syntheticItalic, syntheticBold, fontFallbacks));
        return measurement;
    }
}

internal sealed record TextMeasurementCall(
    string FontPath,
    string Text,
    double FontSizePx,
    TextMeasurement Measurement,
    int FontFaceIndex = 0,
    bool SyntheticItalic = false,
    bool SyntheticBold = false,
    NativeFontFallbacks? FontFallbacks = null);
