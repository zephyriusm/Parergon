namespace Parergon.App.Models.Fonts;

/// <summary>Ordered manifest family keys; glyph coverage is resolved by Native.</summary>
public sealed record FontFallbackQueues(
    IReadOnlyList<string> Chinese,
    IReadOnlyList<string> Latin);
