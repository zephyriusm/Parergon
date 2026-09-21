namespace Watermark.App.Services.Templates;

/// <summary>
/// A dedicated storage directory. Merely configuring or reading the store does
/// not create it.
/// </summary>
public sealed class UserTemplateStoreOptions {
    public string DirectoryPath { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WatermarkTools",
        "user-templates");
}
