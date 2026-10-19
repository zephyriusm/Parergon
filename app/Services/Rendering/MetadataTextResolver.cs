using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Resolves template text segments against strongly typed image metadata without any raster rendering.
/// </summary>
public sealed class MetadataTextResolver {
    private readonly MetadataFormatter _metadataFormatter;
    private readonly MetadataFormattingOptions? _formattingOptions;

    public MetadataTextResolver()
        : this(new MetadataFormatter()) {
    }

    public MetadataTextResolver(MetadataFormatter metadataFormatter, MetadataFormattingOptions? formattingOptions = null) {
        _metadataFormatter = metadataFormatter ?? throw new ArgumentNullException(nameof(metadataFormatter));
        _formattingOptions = formattingOptions;
    }

    internal MetadataTextResolver WithFormattingOptions(MetadataFormattingOptions options) => new(_metadataFormatter, options);

    public ResolvedTextContent Resolve(
        TextContent content,
        ImageMetadata metadata,
        MetadataDefaults metadataDefaults,
        bool allowLineBreaks = false) {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(metadataDefaults);

        var visibleSegments = new List<ResolvedTextSegment>();
        foreach (var segment in content.Segments) {
            switch (segment) {
                case LiteralText literal when !string.IsNullOrEmpty(literal.Value):
                    visibleSegments.Add(new ResolvedTextSegment(literal.Value, literal.Priority));
                    break;
                case MetadataField field:
                    var resolvedValue = ResolveMetadataField(field, metadata, metadataDefaults);
                    if (resolvedValue is not null) {
                        visibleSegments.Add(new ResolvedTextSegment(resolvedValue, field.Priority));
                    }

                    break;
                case null:
                    throw new ArgumentException("Text segments cannot contain null values.", nameof(content));
                default:
                    throw new NotSupportedException(
                        $"Text segment type '{segment.GetType().Name}' is not supported.");
            }
        }

        var resolved = new ResolvedTextContent(
            visibleSegments.AsReadOnly(),
            content.Separator ?? string.Empty);
        if (!allowLineBreaks && ContainsLineBreak(resolved.Text)) {
            throw new ArgumentException(
                "A Text item must contain one logical line and cannot contain CR or LF characters.",
                nameof(content));
        }

        return resolved;
    }

    private string? ResolveMetadataField(
        MetadataField field,
        ImageMetadata metadata,
        MetadataDefaults metadataDefaults) {
        ArgumentNullException.ThrowIfNull(field);

        var value = _metadataFormatter.Format(field.Source, metadata, field.DateFormat, field.ValueFormat, _formattingOptions);
        if (string.IsNullOrWhiteSpace(value)) {
            value = ResolveMissingValue(field, metadataDefaults);
        }

        if (value is null) {
            return null;
        }

        return string.Concat(field.Prefix, value, field.Suffix);
    }

    private static string? ResolveMissingValue(
        MetadataField field,
        MetadataDefaults metadataDefaults) {
        var behavior = field.OnMissing ?? metadataDefaults.OnMissing;
        return behavior switch {
            MissingMetadataBehavior.Hide => null,
            MissingMetadataBehavior.Fallback when !string.IsNullOrWhiteSpace(field.Fallback) => field.Fallback,
            MissingMetadataBehavior.Fallback => throw new ArgumentException(
                $"Metadata field '{field.Source}' uses fallback behavior but does not define a fallback value.",
                nameof(field)),
            _ => throw new NotSupportedException(
                $"Missing metadata behavior '{behavior}' is not supported."),
        };
    }

    private static bool ContainsLineBreak(string value) {
        return value.Contains('\r') || value.Contains('\n');
    }
}
