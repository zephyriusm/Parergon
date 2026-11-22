namespace Parergon.App.Models.Rendering;

/// <summary>
/// A subpixel-capable final content rectangle. Structural template geometry
/// stays integer-pixel based, while measured text and its clipping retain
/// fractional pixel precision until Native rasterization.
/// </summary>
public readonly record struct ContentPixelRect
{
    public ContentPixelRect(double x, double y, double width, double height)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y))
        {
            throw new ArgumentOutOfRangeException(nameof(x), "Content rectangle origin must be finite.");
        }

        if (!double.IsFinite(width) || width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width),
                "Content rectangle width must be positive and finite.");
        }

        if (!double.IsFinite(height) || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height),
                "Content rectangle height must be positive and finite.");
        }

        if (!double.IsFinite(x + width) || !double.IsFinite(y + height))
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Content rectangle bounds must be representable.");
        }

        X      = x;
        Y      = y;
        Width  = width;
        Height = height;
    }

    public double Height
    {
        get;
    }

    public double Width
    {
        get;
    }

    public double X
    {
        get;
    }

    public double Y
    {
        get;
    }
}
