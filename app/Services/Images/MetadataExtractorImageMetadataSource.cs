using MetadataExtractor;
using Parergon.App.Models.Images;

namespace Parergon.App.Services.Images;

/// <summary>
/// Current read-only metadata source backed by MetadataExtractor.
/// </summary>
public sealed class MetadataExtractorImageMetadataSource : IImageMetadataSource
{
    public ImageMetadata Read(ImageMetadataReadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var rawTags  = new Dictionary<string, string>(StringComparer.Ordinal);
        var warnings = new List<string>();

        try
        {
            using var metadataStream = new MemoryStream(request.ImageData.ToArray(), writable: false);
            var       directories    = ImageMetadataReader.ReadMetadata(metadataStream, request.SourceName);

            foreach (var directory in directories)
            {
                foreach (var tag in directory.Tags)
                {
                    if (!string.IsNullOrWhiteSpace(tag.Description))
                    {
                        rawTags[$"{directory.Name}.{tag.Name}"] = tag.Description;
                    }
                }

                foreach (var error in directory.Errors)
                {
                    warnings.Add($"{directory.Name}: {error}");
                }
            }
        }
        catch (Exception exception)
        {
            warnings.Add($"Metadata could not be read: {exception.Message}");
        }

        return ImageMetadataMapper.Map(rawTags, warnings);
    }
}
