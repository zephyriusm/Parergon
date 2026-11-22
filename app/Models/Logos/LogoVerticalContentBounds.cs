namespace Parergon.App.Models.Logos;

/// <summary>Top and exclusive bottom edges, normalized to the original image height.</summary>
public readonly record struct LogoVerticalContentBounds(double Top, double Bottom)
{
    public static LogoVerticalContentBounds Full
    {
        get;
    } = new(0d, 1d);

    public double Center => (Top + Bottom) / 2d;
}
