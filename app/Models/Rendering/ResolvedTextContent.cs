namespace Watermark.App.Models.Rendering;

/// <summary>
/// Text that has already had metadata, fallback, and missing-value rules applied.
/// </summary>
public sealed record ResolvedTextContent(
    IReadOnlyList<ResolvedTextSegment> Segments,
    string Separator) {
    public bool IsEmpty => Segments.Count == 0;

    public string Text => string.Join(Separator, Segments.Select(segment => segment.Text));
}

/// <summary>
/// A visible text segment retained with its template priority for future layout decisions.
/// </summary>
public sealed record ResolvedTextSegment(string Text, int Priority);
