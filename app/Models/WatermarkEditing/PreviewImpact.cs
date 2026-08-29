namespace Watermark.App.Models.WatermarkEditing;

[Flags]
public enum PreviewImpact
{
    None = 0,
    Composition = 1,
    CanvasGeometry = 2,
    Resource = 4,
}
