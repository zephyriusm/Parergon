namespace Parergon.App.Models.Rendering;

/// <summary>The faces actually selected for missing glyph clusters by Native.</summary>
public sealed record FontFallbackUsage(string Text, string FontPath, int FontFaceIndex);

public sealed record TextMeasurementDiagnostics(
    TextMeasurement Measurement,
    IReadOnlyList<FontFallbackUsage> Fallbacks);
