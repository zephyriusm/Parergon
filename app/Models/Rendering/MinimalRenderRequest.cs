namespace Parergon.App.Models.Rendering;

/// <summary>
/// Input and output locations for the JPEG rendering command.
/// </summary>
public sealed record MinimalRenderRequest(
    string InputPath,
    string TemplatePath,
    string OutputPath)
{
    /// <summary>
    /// JPEG quality from 0 (lowest) to 100 (highest).
    /// </summary>
    public int JpegQuality
    {
        get;
        init;
    } = 95;

    public double? OutputPpi
    {
        get;
        init;
    }

    public CliCropOptions? Crop
    {
        get;
        init;
    }
}
