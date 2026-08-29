using Watermark.App.Models.Images;

namespace Watermark.App.Services.Images;

/// <summary>
/// Context supplied to a metadata backend. SourcePath is populated only for a
/// caller that opened an actual image file, which external tools require.
/// </summary>
public sealed record ImageMetadataReadRequest(
    ReadOnlyMemory<byte> ImageData,
    ImageFileFormat Format,
    string SourceName,
    string? SourcePath);
