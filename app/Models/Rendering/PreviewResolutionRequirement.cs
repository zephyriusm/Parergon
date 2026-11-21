namespace Parergon.App.Models.Rendering;

/// <summary>
/// Derived physical resolution needed for a complete rendered canvas and its
/// corresponding display-oriented source proxy. Invalid is returned for unsafe
/// or incomplete geometry.
/// </summary>
public readonly record struct PreviewResolutionRequirement(
    bool IsValid,
    double CanvasPhysicalScale,
    int RequiredCanvasWidth,
    int RequiredCanvasHeight,
    int RequiredSourceLongEdge)
{
    public static PreviewResolutionRequirement Invalid
    {
        get;
    } = new(
        false,
        0d,
        0,
        0,
        0);
}
