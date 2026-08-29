namespace Watermark.App.Models.Rendering;

/// <summary>
/// Input and output locations for the first Minimal raster render operation.
/// </summary>
public sealed record MinimalRenderRequest(
    string InputPath,
    string TemplatePath,
    string OutputPath)
{
    /// <summary>
    /// JPEG quality from 0 (lowest) to 100 (highest).
    /// </summary>
    public int JpegQuality { get; init; } = 95;
}
