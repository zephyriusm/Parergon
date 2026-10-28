namespace Parergon.App.Services.Templates;

/// <summary>
/// Explicit storage used by historical schema-1 fixtures. The application uses
/// TemplateLibraryStoreOptions and does not register this repository.
/// </summary>
public sealed class UserTemplateStoreOptions {
    public required string DirectoryPath { get; init; }
}
