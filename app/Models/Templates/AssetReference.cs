namespace Watermark.App.Models.Templates;

/// <summary>
/// A logical asset identifier. Resolving the identifier to a file is the responsibility of a later asset catalog.
/// </summary>
public sealed class AssetReference
{
    public required string Id { get; init; }

    public required AssetKind Kind { get; init; }

    public string? Variant { get; init; }

    /// <summary>
    /// Immutable source-pixel dimensions for a logo resource. Layout sizing
    /// uses only the ratio; the native request receives the resolved display
    /// dimensions instead.
    /// </summary>
    public AssetIntrinsicSize? IntrinsicSize { get; init; }
}

public sealed record AssetIntrinsicSize(decimal WidthPx, decimal HeightPx);
