namespace Watermark.App.Models.Native;

/// <summary>
/// Inputs for the developer-only Phase 8.6.6 command that materializes a
/// managed v8 request for the standalone Native rasterization review entry.
/// The command writes no image itself.
/// </summary>
public sealed record NativeReviewRequestCommand(
    string InputPath,
    string TemplatePath,
    string OutputPath,
    string RequestPath);

public sealed record NativeReviewRequestGenerationResult(
    string InputPath,
    string OutputPath,
    string RequestPath,
    IReadOnlyList<string> MetadataWarnings,
    IReadOnlyList<string> FontWarnings);
