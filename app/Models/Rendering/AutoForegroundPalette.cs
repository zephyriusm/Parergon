using Parergon.App.Models.Templates;

namespace Parergon.App.Models.Rendering;

/// <summary>Shared sRGB candidates for automatic text and monochrome logos.</summary>
public sealed record AutoForegroundPalette(ArgbColor Dark, ArgbColor Light)
{
    public static AutoForegroundPalette Default
    {
        get;
    } = new(
        new ArgbColor(255, 0, 0, 0),
        new ArgbColor(255, 255, 255, 255));
}
