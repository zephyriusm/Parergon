namespace Parergon.App.Models.Rendering;

/// <summary>
/// The resolved geometry and files produced by a Minimal raster render operation.
/// </summary>
public sealed record MinimalRenderResult(
    string InputPath,
    string TemplatePath,
    string OutputPath,
    RasterImageSize SourceImageSize,
    RasterImageSize OutputImageSize,
    FrameThickness FrameThickness)
{
    /// <summary>裁剪后的照片物理像素尺寸（无裁剪时等于 SourceImageSize）。</summary>
    public RasterImageSize CroppedPhotoSize
    {
        get;
        init;
    } = SourceImageSize;
}
