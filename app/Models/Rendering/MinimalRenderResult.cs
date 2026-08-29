namespace Watermark.App.Models.Rendering;

/// <summary>
/// The resolved geometry and files produced by a Minimal raster render operation.
/// </summary>
public sealed record MinimalRenderResult(
    string InputPath,
    string TemplatePath,
    string OutputPath,
    RasterImageSize SourceImageSize,
    RasterImageSize OutputImageSize,
    FrameThickness FrameThickness);
