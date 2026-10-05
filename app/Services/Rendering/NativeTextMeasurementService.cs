using System.Runtime.InteropServices;
using Watermark.App.Models.Rendering;

namespace Watermark.App.Services.Rendering;

/// <summary>
/// Managed adapter for the Native FreeType + HarfBuzz measurement component.
/// Its input and output are strictly font metrics; Grid layout remains fully
/// owned by Managed code.
/// </summary>
public sealed class NativeTextMeasurementService : ITextMeasurementService
{
    private const string NativeLibraryName = "watermark_text_measurement";

    public TextMeasurement Measure(string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
        bool syntheticItalic = false, bool syntheticBold = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontPath);
        ArgumentException.ThrowIfNullOrEmpty(text);
        ArgumentOutOfRangeException.ThrowIfNegative(fontFaceIndex);
        if (!double.IsFinite(fontSizePx) || fontSizePx <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fontSizePx), "Font size must be positive and finite.");
        }

        try
        {
            var status = (NativeTextMeasurementStatus)MeasureUtf8(
                fontPath,
                fontFaceIndex,
                syntheticItalic ? 1 : 0,
                syntheticBold ? 1 : 0,
                text,
                fontSizePx,
                out var measurement);
            if (status != NativeTextMeasurementStatus.Success)
            {
                throw new InvalidOperationException(
                    $"Native text measurement failed with status '{status}'.");
            }

            if (!double.IsFinite(measurement.AdvanceWidthPx) || measurement.AdvanceWidthPx <= 0
                || !double.IsFinite(measurement.AscenderPx) || measurement.AscenderPx < 0
                || !double.IsFinite(measurement.DescenderPx) || measurement.DescenderPx > 0
                || !double.IsFinite(measurement.LineHeightPx) || measurement.LineHeightPx <= 0
                || (measurement.HasInk != 0 && (!double.IsFinite(measurement.InkLeftPx)
                    || !double.IsFinite(measurement.InkTopPx)
                    || !double.IsFinite(measurement.InkRightPx)
                    || !double.IsFinite(measurement.InkBottomPx)
                    || measurement.InkRightPx <= measurement.InkLeftPx
                    || measurement.InkBottomPx <= measurement.InkTopPx)))
            {
                throw new InvalidOperationException("Native text measurement returned unusable final-pixel metrics.");
            }

            return new TextMeasurement(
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

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeTextMeasurement
    {
        public double AdvanceWidthPx;
        public double AscenderPx;
        public double DescenderPx;
        public double LineHeightPx;
        public uint GlyphCount;
        public int HasInk;
        public double InkLeftPx;
        public double InkTopPx;
        public double InkRightPx;
        public double InkBottomPx;
    }

    private enum NativeTextMeasurementStatus
    {
        Success = 0,
        InvalidArgument = 1,
        MeasurementFailed = 2,
    }
}
