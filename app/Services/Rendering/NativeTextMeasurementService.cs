using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Managed adapter for the Native FreeType + HarfBuzz measurement component.
/// Its input and output are strictly font metrics; Grid layout remains fully
/// owned by Managed code.
/// </summary>
public sealed class NativeTextMeasurementService : ITextMeasurementService, IFontFallbackDiagnosticsService
{
    private const           string                NativeLibraryName      = "watermark_text_measurement";
    private static readonly JsonSerializerOptions MeasurementJsonOptions = new(JsonSerializerDefaults.Web);

    public TextMeasurement Measure(string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
        bool syntheticItalic = false, bool syntheticBold = false, NativeFontFallbacks? fontFallbacks = null)
        => MeasureCore(fontPath, text, fontSizePx, fontFaceIndex, syntheticItalic, syntheticBold,
            fontFallbacks, captureFallbacks: false).Measurement;

    public TextMeasurementDiagnostics MeasureWithFallbackDiagnostics(
        string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
        bool syntheticItalic = false, bool syntheticBold = false, NativeFontFallbacks? fontFallbacks = null)
        => MeasureCore(fontPath, text, fontSizePx, fontFaceIndex, syntheticItalic, syntheticBold,
            fontFallbacks, captureFallbacks: true);

    private static TextMeasurementDiagnostics MeasureCore(
        string fontPath, string text, double fontSizePx, int fontFaceIndex,
        bool syntheticItalic, bool syntheticBold, NativeFontFallbacks? fontFallbacks,
        bool captureFallbacks)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontPath);
        ArgumentException.ThrowIfNullOrEmpty(text);
        ArgumentOutOfRangeException.ThrowIfNegative(fontFaceIndex);
        if (!double.IsFinite(fontSizePx) || fontSizePx <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fontSizePx), "Font size must be positive and finite.");
        }

        using var timing = PreviewTimingOperation.MeasureCurrent("text_measurement");
        try
        {
            NativeTextMeasurement            measurement;
            NativeTextMeasurementStatus      status;
            var                              errorMessage = string.Empty;
            IReadOnlyList<FontFallbackUsage> fallbacks    = [];
            if (fontFallbacks is null)
            {
                status = (NativeTextMeasurementStatus)MeasureUtf8(
                    fontPath, fontFaceIndex, syntheticItalic ? 1 : 0, syntheticBold ? 1 : 0,
                    text, fontSizePx, out measurement);
                if (status != NativeTextMeasurementStatus.Success)
                {
                    errorMessage = Native.NativeDiagnosticsInterop.GetLastTextError();
                }
            }
            else
            {
                var bounds = new ContentPixelRect(0, 0, 1, 1);
                var item = new NativeTextInfoBarItem("measurement", bounds, bounds, text, fontPath,
                    new ArgbColor(255, 0, 0, 0), fontSizePx, fontFaceIndex,
                    syntheticItalic, syntheticBold, FontFallbacks: fontFallbacks);
                var json        = JsonSerializer.Serialize<NativeInfoBarItem>(item, MeasurementJsonOptions);
                var errorBuffer = new byte[16384];
                if (captureFallbacks)
                {
                    var pathBytes = fontFallbacks.Chinese.Concat(fontFallbacks.Latin)
                        .Distinct().Sum(face => Encoding.UTF8.GetByteCount(face.FontPath));
                    var diagnosticBuffer =
                        new byte[checked(16384 + 6 * (Encoding.UTF8.GetByteCount(text) + pathBytes))];
                    status = (NativeTextMeasurementStatus)MeasureFallbackDiagnosticsUtf8(json, out measurement,
                        diagnosticBuffer, (ulong)diagnosticBuffer.Length, errorBuffer, (ulong)errorBuffer.Length);
                    if (status == NativeTextMeasurementStatus.Success)
                    {
                        var length = Array.IndexOf(diagnosticBuffer, (byte)0);
                        var diagnostics = JsonSerializer.Deserialize<FallbackDiagnosticDocument>(
                            diagnosticBuffer.AsSpan(0, length < 0 ? diagnosticBuffer.Length : length),
                            MeasurementJsonOptions);
                        fallbacks = diagnostics?.Fallbacks
                                    ?? throw new InvalidOperationException(
                                        "Native text measurement returned invalid fallback diagnostics.");
                    }
                }
                else
                {
                    status = (NativeTextMeasurementStatus)MeasureFallbackUtf8(json, out measurement,
                        errorBuffer, (ulong)errorBuffer.Length);
                }

                var errorLength = Array.IndexOf(errorBuffer, (byte)0);
                errorMessage = Encoding.UTF8.GetString(errorBuffer, 0,
                    errorLength < 0 ? errorBuffer.Length : errorLength);
            }

            if (status != NativeTextMeasurementStatus.Success)
            {
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(errorMessage)
                        ? $"Native text measurement failed with status '{status}'."
                        : errorMessage);
            }

            if (!double.IsFinite(measurement.AdvanceWidthPx) || measurement.AdvanceWidthPx <= 0
                                                             || !double.IsFinite(measurement.AscenderPx) ||
                                                             measurement.AscenderPx < 0
                                                             || !double.IsFinite(measurement.DescenderPx) ||
                                                             measurement.DescenderPx > 0
                                                             || !double.IsFinite(measurement.LineHeightPx) ||
                                                             measurement.LineHeightPx <= 0
                                                             || (measurement.HasInk != 0 &&
                                                                 (!double.IsFinite(measurement.InkLeftPx)
                                                                  || !double.IsFinite(measurement.InkTopPx)
                                                                  || !double.IsFinite(measurement.InkRightPx)
                                                                  || !double.IsFinite(measurement.InkBottomPx)
                                                                  || measurement.InkRightPx <= measurement.InkLeftPx
                                                                  || measurement.InkBottomPx <= measurement.InkTopPx)))
            {
                throw new InvalidOperationException("Native text measurement returned unusable final-pixel metrics.");
            }

            var metrics = new TextMeasurement(
                measurement.AdvanceWidthPx,
                measurement.AscenderPx,
                measurement.DescenderPx,
                measurement.LineHeightPx,
                measurement.GlyphCount,
                new TextInkBounds(
                    measurement.HasInk != 0,
                    measurement.InkLeftPx,
                    measurement.InkTopPx,
                    measurement.InkRightPx,
                    measurement.InkBottomPx));
            return new TextMeasurementDiagnostics(metrics, fallbacks);
        }
        catch (DllNotFoundException exception)
        {
            throw new InvalidOperationException(
                "The bundled Native text measurement component is unavailable. Build or deploy watermark_text_measurement before generating a render plan.",
                exception);
        }
        catch (EntryPointNotFoundException exception)
        {
            throw new InvalidOperationException(
                "The bundled Native text measurement component does not expose the required API version.",
                exception);
        }
    }

    [DllImport(
        NativeLibraryName,
        EntryPoint = "watermark_measure_text_styled_v3_utf8",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    private static extern int MeasureUtf8(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string fontPath,
        int fontFaceIndex,
        int syntheticItalic,
        int syntheticBold,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string text,
        double fontSizePx,
        out NativeTextMeasurement measurement);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "watermark_measure_text_fallback_v4_utf8",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    private static extern int MeasureFallbackUtf8(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string textItemJson,
        out NativeTextMeasurement measurement,
        [Out] byte[] errorMessage,
        ulong errorMessageCapacity);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "watermark_measure_text_fallback_v5_utf8",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    private static extern int MeasureFallbackDiagnosticsUtf8(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string textItemJson,
        out NativeTextMeasurement measurement,
        [Out] byte[] diagnosticsJson,
        ulong diagnosticsCapacity,
        [Out] byte[] errorMessage,
        ulong errorMessageCapacity);

    private sealed record FallbackDiagnosticDocument(IReadOnlyList<FontFallbackUsage> Fallbacks);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeTextMeasurement
    {
        public double AdvanceWidthPx;
        public double AscenderPx;
        public double DescenderPx;
        public double LineHeightPx;
        public uint   GlyphCount;
        public int    HasInk;
        public double InkLeftPx;
        public double InkTopPx;
        public double InkRightPx;
        public double InkBottomPx;
    }

    private enum NativeTextMeasurementStatus
    {
        Success           = 0,
        InvalidArgument   = 1,
        MeasurementFailed = 2,
    }
}
