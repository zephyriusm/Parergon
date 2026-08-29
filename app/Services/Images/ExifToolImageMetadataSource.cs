using System.Text.Json;
using Watermark.App.Models.Images;

namespace Watermark.App.Services.Images;

/// <summary>
/// Windows production metadata backend. It never falls back to another reader:
/// absent metadata and ExifTool failures both remain explicit null/warning data.
/// </summary>
public sealed class ExifToolImageMetadataSource : IImageMetadataSource {
    private readonly ExifToolProcess _process;

    public ExifToolImageMetadataSource()
        : this(new ExifToolProcess()) {
    }

    public ExifToolImageMetadataSource(ExifToolProcess process) {
        _process = process ?? throw new ArgumentNullException(nameof(process));
    }

    public ImageMetadata Read(ImageMetadataReadRequest request) {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.SourcePath)) {
            return CreateUnavailableMetadata(
                "ExifTool metadata reading requires a physical absolute source path.");
        }

        try {
            var result = _process.Read(request.SourcePath);
            return ExifToolMetadataMapper.Map(result.Json, request.SourcePath, result.Warnings);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or InvalidDataException
            or JsonException
            or TimeoutException
            or System.ComponentModel.Win32Exception
            or InvalidOperationException) {
            return CreateUnavailableMetadata($"ExifTool metadata could not be read: {exception.Message}");
        }
    }

    private static ImageMetadata CreateUnavailableMetadata(string warning) {
        return new ImageMetadata {
            Warnings = [warning],
        };
    }
}
