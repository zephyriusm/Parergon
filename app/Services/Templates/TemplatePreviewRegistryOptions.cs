namespace Parergon.App.Services.Templates;

/// <summary>Location of application-owned, pre-rendered template previews.</summary>
public sealed class TemplatePreviewRegistryOptions
{
    public string DirectoryPath
    {
        get;
        init;
    } = Path.Combine(
        AppContext.BaseDirectory, "assets", "template-previews");

    public string ManifestFileName
    {
        get;
        init;
    } = "library-previews.json";
}
