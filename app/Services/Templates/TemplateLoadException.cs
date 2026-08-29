namespace Watermark.App.Services.Templates;

/// <summary>
/// Indicates that a template file could not be read, deserialized, or validated.
/// </summary>
public sealed class TemplateLoadException : Exception {
    public TemplateLoadException(
        string templatePath,
        string message,
        Exception? innerException = null)
        : base(message, innerException) {
        TemplatePath = templatePath;
    }

    public string TemplatePath { get; }
}
