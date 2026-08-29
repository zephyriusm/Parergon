namespace Watermark.App.Models.Templates;

public sealed class TextContent
{
    public List<TextSegment> Segments { get; init; } = [];

    /// <summary>
    /// Inserted only between visible segments by a future renderer.
    /// </summary>
    public string Separator { get; init; } = " ";
}
