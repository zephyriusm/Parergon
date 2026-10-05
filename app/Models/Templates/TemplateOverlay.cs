using System.Text.Json.Serialization;

namespace Watermark.App.Models.Templates;

public enum OverlayContentLayout {
    ParameterLines,
}

/// <summary>
/// A template-defined information-bar placement over the resolved canvas.
/// This model records intent only. Horizontal percentages (offsetX and width)
/// resolve against source image width; vertical percentages (offsetY and
/// height) resolve against source image height.
/// </summary>
public sealed class TemplateOverlay {
    public required string Id { get; init; }

    public required OverlayAnchor Anchor { get; init; }

    public decimal OffsetX { get; init; }

    public decimal OffsetY { get; init; }

    public required decimal Width { get; init; }

    public required decimal Height { get; init; }

    public required string InfoBarId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OverlayContentLayout? ContentLayout { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? InsetLogical { get; init; }
}
