using Parergon.App.Models.Images;

namespace Parergon.App.Services.Images;

/// <summary>
/// Supplies a normalized domain metadata model from an image read request.
/// </summary>
public interface IImageMetadataSource {
    ImageMetadata Read(ImageMetadataReadRequest request);
}
