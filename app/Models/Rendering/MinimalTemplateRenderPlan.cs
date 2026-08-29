using Watermark.App.Models.Templates;

namespace Watermark.App.Models.Rendering;

/// <summary>
/// Renderer-independent instructions for composing an image with a four-edge frame.
/// </summary>
public sealed record MinimalTemplateRenderPlan(
    TemplateLayout Layout,
    ArgbColor TopFrameColor,
    ArgbColor RightFrameColor,
    ArgbColor BottomFrameColor,
    ArgbColor LeftFrameColor);
