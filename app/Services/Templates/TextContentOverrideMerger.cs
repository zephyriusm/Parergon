using Parergon.App.Models.Images;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Templates;

/// <summary>
/// Builds a complete user-owned TextContent token list. Layout metadata from
/// the template remains outside this operation; generated priorities are
/// deterministic and are never exposed as an Inspector setting.
/// </summary>
public static class TextContentOverrideMerger {
    private const int GeneratedPriorityBase = 1000;

    public static TextContent Merge(
        TextContent templateContent,
        TextContent? proposedContent) {
        ArgumentNullException.ThrowIfNull(templateContent);
        if (proposedContent is null) {
            return TextContentUtilities.Clone(templateContent);
        }

        if (proposedContent.Segments is null
            || proposedContent.Segments.Count == 0) {
            throw new ArgumentException(
                "Content override must contain at least one token.",
                nameof(proposedContent));
        }

        var segments = proposedContent.Segments
            .Select((segment, index) => BuildSegment(segment, index, templateContent))
            .ToList();

        // Separator Policy is resolved by EffectiveTemplateBuilder. Keeping
        // the template separator here prevents a separator edit from being
        // mistaken for a token edit and keeps old callers source-compatible.
        return new TextContent {
            Separator = templateContent.Separator,
            Segments = segments,
        };
    }

    private static TextSegment BuildSegment(
        TextSegment? proposedSegment,
        int index,
        TextContent templateContent) {
        if (proposedSegment is null) {
            throw new ArgumentException(
                $"Content token {index} cannot be null.",
                nameof(proposedSegment));
        }

        var priority = checked(GeneratedPriorityBase - index);
        return proposedSegment switch {
            LiteralText literal => new LiteralText {
                Priority = priority,
                Value = literal.Value
                    ?? throw new ArgumentException(
                        $"Literal content token {index} cannot be null.",
                        nameof(proposedSegment)),
            },
            MetadataField metadata => BuildMetadataSegment(metadata, priority, index, templateContent),
            _ => throw new NotSupportedException(
                $"Text segment type '{proposedSegment.GetType().Name}' is not supported."),
        };
    }

    private static MetadataField BuildMetadataSegment(
        MetadataField proposedSegment,
        int priority,
        int index,
        TextContent templateContent) {
        if (string.IsNullOrWhiteSpace(proposedSegment.Source)
            || !MetadataFieldNames.IsSupported(proposedSegment.Source)) {
            throw new ArgumentException(
                $"Metadata content token {index} uses unsupported source '{proposedSegment.Source}'.",
                nameof(proposedSegment));
        }

        if (!MetadataValueFormats.IsSupported(proposedSegment.Source, proposedSegment.ValueFormat)) {
            throw new ArgumentException(
                $"Metadata content token {index} uses an unsupported valueFormat.", nameof(proposedSegment));
        }

        var valueFormat = proposedSegment.ValueFormat;
        if (valueFormat is null) {
            // Re-selecting a field retains its template's display policy.
            valueFormat = templateContent.Segments.OfType<MetadataField>()
                .FirstOrDefault(field => field.Source == proposedSegment.Source
                    && field.ValueFormat is MetadataValueFormats.FriendlyName
                        or MetadataValueFormats.LabelWithSpace
                        or MetadataValueFormats.Stylized)?.ValueFormat;
        }

        return new MetadataField {
            Priority = priority,
            Source = proposedSegment.Source,
            ValueFormat = valueFormat,
            DateFormat = string.Equals(
                proposedSegment.Source,
                MetadataFieldNames.CaptureDateTimeOriginal,
                StringComparison.Ordinal)
                ? proposedSegment.DateFormat
                : null,
            Prefix = null,
            Suffix = null,
            OnMissing = null,
            Fallback = null,
        };
    }
}
