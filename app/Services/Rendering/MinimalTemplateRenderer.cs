using Watermark.App.Models.Rendering;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Rendering;

/// <summary>
/// Creates the first render plan: a source image surrounded only by four frame edges.
/// </summary>
public sealed class MinimalTemplateRenderer {
    private static readonly ArgbColor DefaultFrameColor = new(255, 255, 255, 255);

    private readonly TemplateLayoutCalculator _layoutCalculator;

    public MinimalTemplateRenderer(TemplateLayoutCalculator layoutCalculator) {
        _layoutCalculator = layoutCalculator ?? throw new ArgumentNullException(nameof(layoutCalculator));
    }

    public MinimalTemplateRenderPlan CreateRenderPlan(
        WatermarkTemplate template,
        RasterImageSize sourceImageSize) {
        ArgumentNullException.ThrowIfNull(template);

        if (template.InfoBars.Count != 0
            || template.Overlays.Count != 0
            || template.Frame.Top.Type != FrameSideType.Border
            || template.Frame.Right.Type != FrameSideType.Border
            || template.Frame.Bottom.Type != FrameSideType.Border
            || template.Frame.Left.Type != FrameSideType.Border) {
            throw new NotSupportedException(
                "The Minimal renderer supports templates containing four border sides only.");
        }

        var frame = template.Frame ?? throw new ArgumentException("A frame is required.", nameof(template));
        var layout = _layoutCalculator.Calculate(template, sourceImageSize);

        return new MinimalTemplateRenderPlan(
            layout,
            ResolveColor(frame.Top),
            ResolveColor(frame.Right),
            ResolveColor(frame.Bottom),
            ResolveColor(frame.Left));
    }

    private static ArgbColor ResolveColor(FrameSideSpec edge) {
        ArgumentNullException.ThrowIfNull(edge);

        return edge.Color ?? DefaultFrameColor;
    }
}
