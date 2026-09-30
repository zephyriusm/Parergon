namespace Watermark.App.Models.Templates;

/// <summary>
/// Deep-copy and value-comparison helpers for the polymorphic TextContent
/// model. Runtime overrides must not alias template-owned segment objects.
/// </summary>
public static class TextContentUtilities {
    public static TextContent Clone(TextContent content) {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Segments is null) {
            throw new ArgumentException(
                "TextContent segments cannot be null.",
                nameof(content));
        }

        return new TextContent {
            Separator = content.Separator,
            Segments = content.Segments
                .Select(CloneSegment)
                .ToList(),
        };
    }

    public static TextSegment CloneSegment(TextSegment? segment) {
        return segment switch {
            null => null!,
            MetadataField metadata => new MetadataField {
                Priority = metadata.Priority,
                Source = metadata.Source,
                Prefix = metadata.Prefix,
                Suffix = metadata.Suffix,
                DateFormat = metadata.DateFormat,
                ValueFormat = metadata.ValueFormat,
                OnMissing = metadata.OnMissing,
                Fallback = metadata.Fallback,
            },
            LiteralText literal => new LiteralText {
                Priority = literal.Priority,
                Value = literal.Value,
            },
            _ => throw new NotSupportedException(
                $"Text segment type '{segment.GetType().Name}' is not supported."),
        };
    }

    public static bool AreEqual(TextContent? left, TextContent? right) {
        if (ReferenceEquals(left, right)) {
            return true;
        }

        if (left is null || right is null
            || left.Segments is null
            || right.Segments is null
            || !string.Equals(left.Separator, right.Separator, StringComparison.Ordinal)
            || left.Segments.Count != right.Segments.Count) {
            return false;
        }

        return left.Segments.Zip(right.Segments).All(static pair => AreEqual(pair.First, pair.Second));
    }

    public static bool AreTokensEqual(TextContent? left, TextContent? right) {
        if (ReferenceEquals(left, right)) {
            return true;
        }

        if (left is null || right is null
            || left.Segments is null
            || right.Segments is null
            || left.Segments.Count != right.Segments.Count) {
            return false;
        }

        return left.Segments.Zip(right.Segments).All(static pair => AreTokenEqual(pair.First, pair.Second));
    }

    private static bool AreTokenEqual(TextSegment? left, TextSegment? right) {
        return (left, right) switch {
            (LiteralText leftLiteral, LiteralText rightLiteral) =>
                string.Equals(leftLiteral.Value, rightLiteral.Value, StringComparison.Ordinal),
            (MetadataField leftMetadata, MetadataField rightMetadata) =>
                string.Equals(leftMetadata.Source, rightMetadata.Source, StringComparison.Ordinal)
                && string.Equals(leftMetadata.DateFormat, rightMetadata.DateFormat, StringComparison.Ordinal)
                && string.Equals(leftMetadata.ValueFormat, rightMetadata.ValueFormat, StringComparison.Ordinal),
            _ => false,
        };
    }

    public static bool AreEqual(TextSegment? left, TextSegment? right) {
        return (left, right) switch {
            (null, null) => true,
            (MetadataField leftMetadata, MetadataField rightMetadata) =>
                leftMetadata.Priority == rightMetadata.Priority
                && string.Equals(leftMetadata.Source, rightMetadata.Source, StringComparison.Ordinal)
                && string.Equals(leftMetadata.Prefix, rightMetadata.Prefix, StringComparison.Ordinal)
                && string.Equals(leftMetadata.Suffix, rightMetadata.Suffix, StringComparison.Ordinal)
                && string.Equals(leftMetadata.DateFormat, rightMetadata.DateFormat, StringComparison.Ordinal)
                && string.Equals(leftMetadata.ValueFormat, rightMetadata.ValueFormat, StringComparison.Ordinal)
                && leftMetadata.OnMissing == rightMetadata.OnMissing
                && string.Equals(leftMetadata.Fallback, rightMetadata.Fallback, StringComparison.Ordinal),
            (LiteralText leftLiteral, LiteralText rightLiteral) =>
                leftLiteral.Priority == rightLiteral.Priority
                && string.Equals(leftLiteral.Value, rightLiteral.Value, StringComparison.Ordinal),
            _ => false,
        };
    }
}
