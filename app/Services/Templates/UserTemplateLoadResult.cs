using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Templates;

/// <summary>
/// A file-level outcome, retaining the error type and detail for diagnostics.
/// </summary>
public sealed record UserTemplateLoadResult(
    string FilePath,
    UserTemplateDocument? Document,
    Exception? Error) {
    public bool IsSuccess => Document is not null && Error is null;
}
