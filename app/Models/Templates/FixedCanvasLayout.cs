using System.Text.Json.Serialization;

namespace Watermark.App.Models.Templates;

/// <summary>A rectangle expressed as percentages of the fixed design canvas.</summary>
public sealed record TemplatePercentRect(decimal X, decimal Y, decimal Width, decimal Height);

/// <summary>
/// A fixed design canvas with independent photo and information regions.
/// Geometry resolves these regions before content measurement or rasterization.
/// </summary>
public sealed class FixedCanvasLayout {
    public required int DesignWidth { get; init; }

    public required int DesignHeight { get; init; }

    public required TemplatePercentRect PhotoBounds { get; init; }

    public required TemplatePercentRect InfoBounds { get; init; }

    public required string InfoBarId { get; init; }

    public decimal PhotoCornerRadiusLogical { get; init; }

    public FixedInfoLayout? InfoLayout { get; init; }

    /// <summary>When present, extends the canvas around a photo at its source size.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SourceSizeLayout? SourceSize { get; init; }
}

/// <summary>
/// Positions a logo above camera-parameter rows on a fixed information area.
/// Percentages are relative to InfoBounds, not the photo or source image.
/// </summary>
public sealed class FixedInfoLayout {
    public required uint ParameterStartRow { get; init; }

    public required decimal LogoGapMultiplier { get; init; }

    public decimal LogoBottomInsetPercent { get; init; }

    /// <summary>Independent logo center within InfoBounds; null keeps the legacy icon alignment.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? LogoCenterXPercent { get; init; }

    public required decimal IconColumnXPercent { get; init; }

    public required decimal ValueColumnCenterXPercent { get; init; }
}
