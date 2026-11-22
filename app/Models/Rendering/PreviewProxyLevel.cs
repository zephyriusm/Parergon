namespace Parergon.App.Models.Rendering;

/// <summary>
/// Source-proxy quality tiers expressed as the display-oriented source long
/// edge. Original preserves the source's decoded original resolution.
/// </summary>
public enum PreviewProxyLevel
{
    Original     = 0,
    LongEdge1024 = 1024,
    LongEdge1536 = 1536,
    LongEdge2048 = 2048,
    LongEdge3072 = 3072,
    LongEdge4096 = 4096,
    LongEdge6144 = 6144,
}
