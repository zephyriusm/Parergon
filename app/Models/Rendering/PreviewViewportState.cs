namespace Parergon.App.Models.Rendering;

/// <summary>
/// User-owned viewport state. The effective render scale is deliberately not stored here.
/// </summary>
public sealed class PreviewViewportState
{
    public const double MinimumCustomZoom = 0.05d;
    public const double MaximumCustomZoom = 64d;

    private double _customZoom = 1d;

    public PreviewZoomMode Mode
    {
        get;
        set;
    }

    /// <summary>
    /// The multiplier relative to ActualSize. It has user-state meaning only in Custom mode.
    /// </summary>
    public double CustomZoom
    {
        get => _customZoom;
        set
        {
            if (!double.IsFinite(value) || value < MinimumCustomZoom || value > MaximumCustomZoom)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    $"Custom zoom must be finite and between {MinimumCustomZoom} and {MaximumCustomZoom}.");
            }

            _customZoom = value;
        }
    }

    /// <summary>
    /// The preview bitmap's left position relative to the viewport's left edge, in logical pixels.
    /// </summary>
    public double OffsetX
    {
        get;
        set;
    }

    /// <summary>
    /// The preview bitmap's top position relative to the viewport's top edge, in logical pixels.
    /// </summary>
    public double OffsetY
    {
        get;
        set;
    }
}
