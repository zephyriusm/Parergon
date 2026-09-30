using System.Text.Json.Serialization;

namespace Watermark.App.Models.Templates;

/// <summary>
/// Defines the template coordinate system and visual-size reference. Geometry
/// percentages do not use a shared reference: horizontal values resolve
/// against image width and vertical values against image height.
/// </summary>
public sealed class CanvasDefinition
{
    public required CoordinateSystem CoordinateSystem { get; init; }

    public required VisualReference VisualReference { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FixedCanvasLayout? FixedLayout { get; init; }
}
