namespace Watermark.App.Models.Logos;

/// <summary>
/// Location of the application-owned logo registry.
/// </summary>
public sealed record LogoRegistryOptions(
    string LogoDirectory,
    string? ManifestPath = null);
