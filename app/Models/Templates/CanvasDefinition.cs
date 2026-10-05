using System.Text.Json.Serialization;

namespace Watermark.App.Models.Templates;

/// <summary>
/// Defines the template coordinate system and visual-size reference. Geometry
/// percentages normally use their physical image axes; source-sized v6
/// frames can explicitly select the long edge for InfoBar thickness.
/// </summary>
public sealed class CanvasDefinition
{
    public required CoordinateSystem CoordinateSystem { get; init; }

    public required VisualReference VisualReference { get; init; }

    /// <summary>
    /// Optional v6 reference for structural InfoBar thickness. Omitted values
    /// retain the placement's physical image axis; longEdge uses max(W, H).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InfoBarSizeReference? InfoBarSizeReference { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal PhotoCornerRadiusLogical { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? MinimumAspectRatio { get; init; }
}
