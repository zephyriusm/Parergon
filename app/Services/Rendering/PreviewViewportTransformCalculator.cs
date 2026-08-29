using Avalonia;
using Watermark.App.Models.Rendering;

namespace Watermark.App.Services.Rendering;

/// <summary>
/// Derives preview placement from user state and the current display geometry without mutating either.
/// </summary>
public sealed class PreviewViewportTransformCalculator
{
    public PreviewViewportTransform Calculate(
        PreviewViewportState state,
        Size viewportLogicalSize,
        PixelSize bitmapPixelSize,
        double renderScaling)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (!IsValidGeometry(viewportLogicalSize, bitmapPixelSize, renderScaling)
            || !double.IsFinite(state.OffsetX)
            || !double.IsFinite(state.OffsetY))
        {
            return PreviewViewportTransform.Invalid;
        }

        var effectiveScale = ResolveEffectiveScale(state, viewportLogicalSize, bitmapPixelSize, renderScaling);
        if (!IsFinitePositive(effectiveScale))
        {
            return PreviewViewportTransform.Invalid;
        }

        var scaledWidth = bitmapPixelSize.Width * effectiveScale;
        var scaledHeight = bitmapPixelSize.Height * effectiveScale;
        if (!IsFinitePositive(scaledWidth) || !IsFinitePositive(scaledHeight))
        {
            return PreviewViewportTransform.Invalid;
        }

        var offsetX = ResolveOffset(state.OffsetX, scaledWidth, viewportLogicalSize.Width);
        var offsetY = ResolveOffset(state.OffsetY, scaledHeight, viewportLogicalSize.Height);

        return new PreviewViewportTransform(
            true,
            effectiveScale,
            scaledWidth,
            scaledHeight,
            offsetX,
            offsetY);
    }

    private static bool IsValidGeometry(Size viewportLogicalSize, PixelSize bitmapPixelSize, double renderScaling)
    {
        return IsFinitePositive(viewportLogicalSize.Width)
            && IsFinitePositive(viewportLogicalSize.Height)
            && bitmapPixelSize.Width > 0
            && bitmapPixelSize.Height > 0
            && IsFinitePositive(renderScaling);
    }

    private static double ResolveEffectiveScale(
        PreviewViewportState state,
        Size viewportLogicalSize,
        PixelSize bitmapPixelSize,
        double renderScaling)
    {
        return state.Mode switch
        {
            PreviewZoomMode.Fit => Math.Min(
                viewportLogicalSize.Width / bitmapPixelSize.Width,
                viewportLogicalSize.Height / bitmapPixelSize.Height),
            PreviewZoomMode.ActualSize => 1d / renderScaling,
            PreviewZoomMode.Custom when IsFinitePositive(state.CustomZoom) => state.CustomZoom / renderScaling,
            _ => double.NaN,
        };
    }

    private static double ResolveOffset(double requestedOffset, double scaledLength, double viewportLength)
    {
        if (scaledLength <= viewportLength)
        {
            return (viewportLength - scaledLength) / 2d;
        }

        return Math.Clamp(requestedOffset, viewportLength - scaledLength, 0d);
    }

    private static bool IsFinitePositive(double value)
    {
        return double.IsFinite(value) && value > 0d;
    }
}
