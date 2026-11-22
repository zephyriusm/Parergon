namespace Parergon.App.Models.Rendering;

/// <summary>
/// An axis-aligned rectangle expressed in raster pixels, independent of any UI framework.
/// </summary>
public readonly record struct PixelRect
{
    public PixelRect(int x, int y, int width, int height)
    {
        if (width < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The width cannot be negative.");
        }

        if (height < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "The height cannot be negative.");
        }

        _ = checked(x + width);
        _ = checked(y + height);

        X      = x;
        Y      = y;
        Width  = width;
        Height = height;
    }

    public int Height
    {
        get;
    }

    public int Width
    {
        get;
    }

    public int X
    {
        get;
    }

    public int Y
    {
        get;
    }

    public static PixelRect Empty
    {
        get;
    } = new(0, 0, 0, 0);
}
