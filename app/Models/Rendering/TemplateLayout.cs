namespace Watermark.App.Models.Rendering;

/// <summary>
/// The source-image and outer-canvas geometry resolved from a template.
/// </summary>
public sealed record TemplateLayout(RasterImageSize SourceImageSize, FrameThickness FrameThickness) {
    public RasterImageSize CanvasSize => new(
        checked(SourceImageSize.Width + FrameThickness.Horizontal),
        checked(SourceImageSize.Height + FrameThickness.Vertical));
}
