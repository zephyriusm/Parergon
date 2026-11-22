namespace Parergon.App.Models.Rendering;

/// <summary>
/// The derived transform for positioning a preview bitmap within a logical viewport.
/// </summary>
public readonly record struct PreviewViewportTransform(
    bool IsValid,
    double EffectiveScale,
    double ScaledWidth,
    double ScaledHeight,
    double OffsetX,
    double OffsetY)
{
    public static PreviewViewportTransform Invalid
    {
        get;
    } = new(false, 0d, 0d, 0d, 0d, 0d);
}
