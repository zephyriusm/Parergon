using Parergon.App.Models.Rendering;

namespace Parergon.App.Models.Native;

/// <summary>
/// Inputs for the command that materializes a current Native request
/// for the standalone rasterization review entry.
/// The command writes no image itself.
/// </summary>
public sealed record NativeReviewRequestCommand(
    string InputPath,
    string TemplatePath,
    string OutputPath,
    string RequestPath)
{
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

public sealed record NativeReviewRequestGenerationResult(
    string InputPath,
    string OutputPath,
    string RequestPath,
    IReadOnlyList<string> MetadataWarnings,
    IReadOnlyList<string> FontWarnings);
