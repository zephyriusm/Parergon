namespace Parergon.App.Models.Rendering;

/// <summary>
/// Pixel dimensions of a decoded source image or rendered canvas.
/// </summary>
public readonly record struct RasterImageSize
{
    public RasterImageSize(int width, int height)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Image width must be greater than zero.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Image height must be greater than zero.");
        }

        Width  = width;
        Height = height;
    }

    public int Width
    {
        get;
    }

    public int Height
    {
        get;
    }
}
