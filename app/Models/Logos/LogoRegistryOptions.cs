namespace Parergon.App.Models.Logos;

/// <summary>
/// Location of the application-owned logo registry.
/// </summary>
public sealed record LogoRegistryOptions(
    string LogoDirectory,
    string? ManifestPath = null) {
    /// <summary>
    /// Fixed decoration icons retain their independent version 2 manifest.
    /// Brand logo registries always use the version 3 brand/variant schema.
    /// </summary>
    public bool UseIconManifest { get; init; }
}
