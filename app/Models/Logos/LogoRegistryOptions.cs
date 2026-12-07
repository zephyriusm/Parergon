namespace Parergon.App.Models.Logos;

/// <summary>
/// Location of the application-owned and optional user-owned logo registries.
/// </summary>
public sealed record LogoRegistryOptions(
    string LogoDirectory,
    string? ManifestPath = null,
    string? UserLogoDirectory = null,
    string? UserManifestPath = null);
