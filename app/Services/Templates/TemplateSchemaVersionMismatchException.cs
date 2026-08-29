using System.Text.Json;

namespace Watermark.App.Services.Templates;

/// <summary>
/// Signals that a template belongs to a different explicit schema version.
/// Callers can distinguish this migration boundary from malformed JSON.
/// </summary>
public sealed class TemplateSchemaVersionMismatchException : JsonException
{
    public TemplateSchemaVersionMismatchException(string message)
        : base(message)
    {
    }
}
