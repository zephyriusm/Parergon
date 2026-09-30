namespace Watermark.App.Models.Templates;

/// <summary>
/// Extends a landscape canvas around the unscaled source photo. Design-width
/// measurements stay fixed when measured information needs a wider canvas.
/// </summary>
public sealed class SourceSizeLayout {
    /// <summary>Top and bottom borders as percentages of the design width.</summary>
    public decimal BorderPercent { get; init; } = 5m;

    public decimal LandscapeRightBorderPercent { get; init; } = 6m;

    public decimal PortraitRightBorderPercent { get; init; } = 11m;

    /// <summary>Padding on all sides of information content, relative to photo height.</summary>
    public decimal InfoPaddingPercent { get; init; } = 6m;

    /// <summary>Minimum information-region width, relative to photo height.</summary>
    public decimal MinimumInfoWidthPercent { get; init; } = 40m;

    /// <summary>Distance between parameter-row centers, relative to design width.</summary>
    public decimal RowPitchPercent { get; init; } = 8m;

    /// <summary>Minimum gap between icons and values, relative to photo height.</summary>
    public decimal ItemGapPercent { get; init; } = 6m;

    /// <summary>Caps the design width when the source aspect-ratio formula is singular.</summary>
    public decimal MaxDesignWidthToPhotoHeight { get; init; } = 3m;

    /// <summary>Minimum final canvas width divided by height; must exceed one.</summary>
    public decimal MinimumLandscapeRatio { get; init; } = 1.05m;
}
