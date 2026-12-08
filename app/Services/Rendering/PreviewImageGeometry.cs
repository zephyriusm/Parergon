using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Mirrors the EXIF orientation geometry used by the Native proxy before a
/// composition is resolved. Pixel rotation itself remains wholly Native.
/// </summary>
public static class PreviewImageGeometry
{
    public static RasterImageSize GetOrientedPixelSize(LoadedImage sourceImage)
    {
        ArgumentNullException.ThrowIfNull(sourceImage);

        return sourceImage.Metadata.Orientation is 5 or 6 or 7 or 8
            ? new RasterImageSize(sourceImage.PixelSize.Height, sourceImage.PixelSize.Width)
            : sourceImage.PixelSize;
    }
}
