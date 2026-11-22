using Avalonia;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Derives preview source quality from the complete final canvas, independently
/// of which portion is currently panned into view.
/// </summary>
public sealed class PreviewResolutionEvaluator
{
    private readonly PreviewQualitySettings _settings;

    public PreviewResolutionEvaluator(PreviewQualitySettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        if (!double.IsFinite(_settings.OversamplingFactor) || _settings.OversamplingFactor <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(settings),
                "Preview oversampling must be finite and positive.");
        }
    }

    public PreviewResolutionRequirement Evaluate(
        PreviewViewportState viewportState,
        Size viewportLogicalSize,
        PixelSize fullCanvasPixelSize,
        RasterImageSize orientedSourcePixelSize,
        double renderScaling)
    {
        ArgumentNullException.ThrowIfNull(viewportState);
        if (!IsFinitePositive(viewportLogicalSize.Width)
            || !IsFinitePositive(viewportLogicalSize.Height)
            || fullCanvasPixelSize.Width <= 0
            || fullCanvasPixelSize.Height <= 0
            || !IsFinitePositive(renderScaling))
        {
            return PreviewResolutionRequirement.Invalid;
        }

        var fullCanvasTransform = new PreviewViewportTransformCalculator().Calculate(
            viewportState,
            viewportLogicalSize,
            fullCanvasPixelSize,
            renderScaling);
        if (!fullCanvasTransform.IsValid)
        {
            return PreviewResolutionRequirement.Invalid;
        }

        var canvasPhysicalScale = fullCanvasTransform.EffectiveScale * renderScaling;
        if (!IsFinitePositive(canvasPhysicalScale))
        {
            return PreviewResolutionRequirement.Invalid;
        }

        var requiredCanvasWidth =
            RoundRequired(fullCanvasPixelSize.Width * canvasPhysicalScale * _settings.OversamplingFactor);
        var requiredCanvasHeight =
            RoundRequired(fullCanvasPixelSize.Height * canvasPhysicalScale * _settings.OversamplingFactor);
        if (requiredCanvasWidth is null || requiredCanvasHeight is null)
        {
            return PreviewResolutionRequirement.Invalid;
        }

        var requiredSourceWidth = RoundRequired(
            requiredCanvasWidth.Value * (double)orientedSourcePixelSize.Width / fullCanvasPixelSize.Width);
        var requiredSourceHeight = RoundRequired(
            requiredCanvasHeight.Value * (double)orientedSourcePixelSize.Height / fullCanvasPixelSize.Height);
        if (requiredSourceWidth is null || requiredSourceHeight is null)
        {
            return PreviewResolutionRequirement.Invalid;
        }

        return new PreviewResolutionRequirement(
            true,
            canvasPhysicalScale,
            requiredCanvasWidth.Value,
            requiredCanvasHeight.Value,
            Math.Max(requiredSourceWidth.Value, requiredSourceHeight.Value));
    }

    private static int? RoundRequired(double value)
    {
        if (!IsFinitePositive(value) || value > int.MaxValue)
        {
            return null;
        }

        // Cancelling a fitted scale against its source dimension can leave a
        // value such as 1250.0000000000002. Do not let that representation
        // artifact select a larger proxy tier.
        var tolerance = Math.Max(1d, Math.Abs(value)) * 1e-12d;
        return Math.Max(1, checked((int)Math.Ceiling(value - tolerance)));
    }

    private static bool IsFinitePositive(double value)
    {
        return double.IsFinite(value) && value > 0d;
    }
}
