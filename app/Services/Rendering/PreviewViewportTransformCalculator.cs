using Avalonia;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Derives preview placement in original-resolution canvas coordinates,
/// independently of the bitmap's proxy quality and without mutating user state.
/// </summary>
public sealed class PreviewViewportTransformCalculator
{
    public PreviewViewportTransform Calculate(
        PreviewViewportState state,
        Size viewportLogicalSize,
        PixelSize canvasPixelSize,
        double renderScaling)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (!IsValidGeometry(viewportLogicalSize, canvasPixelSize, renderScaling)
            || !double.IsFinite(state.OffsetX)
            || !double.IsFinite(state.OffsetY))
        {
            return PreviewViewportTransform.Invalid;
        }

        var effectiveScale = ResolveEffectiveScale(state, viewportLogicalSize, canvasPixelSize, renderScaling);
        if (!IsFinitePositive(effectiveScale))
        {
            return PreviewViewportTransform.Invalid;
        }

        var scaledWidth  = canvasPixelSize.Width * effectiveScale;
        var scaledHeight = canvasPixelSize.Height * effectiveScale;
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

    private static bool IsValidGeometry(Size viewportLogicalSize, PixelSize canvasPixelSize, double renderScaling)
    {
        return IsFinitePositive(viewportLogicalSize.Width)
               && IsFinitePositive(viewportLogicalSize.Height)
               && canvasPixelSize.Width > 0
               && canvasPixelSize.Height > 0
               && IsFinitePositive(renderScaling);
    }

    private static double ResolveEffectiveScale(
        PreviewViewportState state,
        Size viewportLogicalSize,
        PixelSize canvasPixelSize,
        double renderScaling)
    {
        return state.Mode switch
        {
            PreviewZoomMode.Fit => Math.Min(
                viewportLogicalSize.Width / canvasPixelSize.Width,
                viewportLogicalSize.Height / canvasPixelSize.Height),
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
