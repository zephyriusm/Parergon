using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Documents;

public sealed record TemplateDocumentError(string Path, string Message);

/// <summary>
/// Validates persisted design intent without consulting application defaults,
/// resource registries, a photograph, or an output context.
/// </summary>
public sealed partial class TemplateDocumentValidator
{
    public IReadOnlyList<TemplateDocumentError> Validate(TemplateDefinition definition)
    {
        TemplateValidationObserver.RecordDefinitionValidation();
        var validation = new Validation();
        validation.Definition(definition, "$.definition");
        return validation.Errors;
    }

    public IReadOnlyList<TemplateDocumentError> Validate(TemplateLibraryDocument document) =>
        ValidateAndCapture(document).Errors;

    /// <summary>直接校验模板条目元信息，不触发整棵设计树或内容哈希校验。</summary>
    public IReadOnlyList<TemplateDocumentError> Validate(TemplateEntryMetadata metadata)
    {
        var validation = new Validation();
        validation.Metadata(metadata);
        return validation.Errors;
    }

    internal IReadOnlyList<TemplateDocumentError> ValidateLibraryEnvelope(TemplateLibraryDocument document)
    {
        TemplateValidationObserver.RecordLibraryValidation();
        var validation = new Validation();
        validation.LibraryEnvelope(document);
        return validation.Errors;
    }

    internal (IReadOnlyList<TemplateDocumentError> Errors, TemplateDefinition? NormalizedDefinition,
        string? ContentHash) ValidateAndCapture(TemplateLibraryDocument document)
    {
        TemplateValidationObserver.RecordLibraryValidation();
        var validation = new Validation();
        if (!validation.LibraryEnvelope(document))
        {
            return (validation.Errors, null, null);
        }

        var snapshot = document.CurrentRevision.Snapshot;
        validation.Definition(snapshot.Definition, "$.currentRevision.snapshot.definition");
        if (validation.Errors.Count != 0)
        {
            return (validation.Errors, null, null);
        }

        try
        {
            var normalized = TemplateDocumentSerializer.NormalizeDefinition(snapshot.Definition);
            var expected   = TemplateDocumentSerializer.ComputeNormalizedContentHash(normalized);
            if (!string.Equals(snapshot.ContentHash, expected, StringComparison.OrdinalIgnoreCase))
            {
                validation.Errors.Add(new("$.currentRevision.snapshot.contentHash",
                    "Content hash does not match the complete definition."));
                return (validation.Errors, null, null);
            }

            return (validation.Errors, normalized, expected);
        }
        catch (JsonException exception)
        {
            validation.Errors.Add(new("$.currentRevision.snapshot",
                "The content cannot be represented by the document schema: " + exception.Message));
            return (validation.Errors, null, null);
        }
    }

    private sealed partial class Validation
    {
        public List<TemplateDocumentError> Errors
        {
            get;
        } = [];

        private readonly Dictionary<string, InfoBar>   _bars   = new(StringComparer.Ordinal);
        private readonly Dictionary<string, NodeEntry> _nodes  = new(StringComparer.Ordinal);
        private readonly HashSet<string>               _styles = new(StringComparer.Ordinal);

        private sealed record NodeEntry(DesignNode Node, string InfoBarId, bool IsRoot, string Path);

        public bool LibraryEnvelope(TemplateLibraryDocument? document)
        {
            if (document is null)
            {
                Error("$", "A library document is required.");
                return false;
            }

            if (document.SchemaVersion != 2)
            {
                Error("$.schemaVersion", "Only library schema version 2 is supported.");
            }

            EnumValue(document.Source, "$.source");
            Id(document.TemplateId, "$.templateId");
            if (document.Source == TemplateSourceKind.User
                && (!Guid.TryParseExact(document.TemplateId, "N", out var id) || id == Guid.Empty
                                                                              || !string.Equals(id.ToString("N"),
                                                                                  document.TemplateId,
                                                                                  StringComparison.Ordinal)))
            {
                Error("$.templateId", "A user template ID must be a nonempty lowercase GUID in N format.");
            }

            MetadataFields(document.Name, document.Description, document.Tags, document.Category,
                document.PreviewSample, document.Origin);

            if (document.EntryVersion < 1)
            {
                Error("$.entryVersion", "The entry version must be positive.");
            }

            if (document.CreatedAt == default)
            {
                Error("$.createdAt", "A creation timestamp is required.");
            }

            if (document.UpdatedAt == default || document.UpdatedAt < document.CreatedAt)
            {
                Error("$.updatedAt", "The update timestamp must not precede creation.");
            }

            if (document.CurrentRevision is not { } current)
            {
                Error("$.currentRevision", "A complete published revision is required.");
                return false;
            }

            if (!string.Equals(document.TemplateId, current.TemplateId, StringComparison.Ordinal))
            {
                Error("$.currentRevision.templateId", "The published revision must belong to this library entry.");
            }

            if (current.ContentRevision < 1)
            {
                Error("$.currentRevision.contentRevision", "The content revision must be positive.");
            }

            if (current.Snapshot is not { } snapshot)
            {
                Error("$.currentRevision.snapshot", "A complete snapshot is required.");
                return false;
            }

            if (snapshot.ContentHash is null || snapshot.ContentHash.Length != 64
                                             || snapshot.ContentHash.AsSpan()
                                                 .IndexOfAnyExcept("0123456789abcdefABCDEF") >= 0)
            {
                Error("$.currentRevision.snapshot.contentHash",
                    "The content hash must be a SHA-256 hexadecimal digest.");
            }

            return true;
        }

        public void Metadata(TemplateEntryMetadata? metadata)
        {
            if (metadata is null)
            {
                Error("$", "Template entry metadata is required.");
                return;
            }

            MetadataFields(metadata.Name, metadata.Description, metadata.Tags, metadata.Category,
                metadata.PreviewSample, metadata.Origin);
        }

        private void MetadataFields(string? name, string? description, ImmutableArray<string> tags,
            TemplateCategory category, string? previewSample, TemplateOrigin? origin)
        {
            EnumValue(category, "$.category");
            Id(name, "$.name");
            Text(description, "$.description");
            UniqueIds(tags, "$.tags");
            if (previewSample is not null)
            {
                ResourceId(previewSample, "$.previewSample");
            }

            if (origin is not null)
            {
                Origin(origin);
            }
        }

        private void Origin(TemplateOrigin origin)
        {
            if (origin.TemplateId is not null)
            {
                Id(origin.TemplateId, "$.origin.templateId");
            }

            if (origin.DraftId is not null)
            {
                Id(origin.DraftId, "$.origin.draftId");
            }

            if (origin.TemplateName is not null)
            {
                Id(origin.TemplateName, "$.origin.templateName");
                if (origin.TemplateId is null)
                {
                    Error("$.origin.templateName", "An origin name requires a template ID.");
                }
            }

            if (origin.InstanceId is not null)
            {
                Id(origin.InstanceId, "$.origin.instanceId");
            }

            if (origin.ContentRevision is { } revision && (revision < 1 || origin.TemplateId is null))
            {
                Error("$.origin.contentRevision", "A positive origin revision requires a template ID.");
            }

            if (origin.TemplateId is null && origin.DraftId is null && origin.InstanceId is null)
            {
                Error("$.origin", "An origin must identify its source.");
            }
        }

        private void Error(string path, string message) => Errors.Add(new(path, message));

        private bool Id([NotNullWhen(true)] string? value, string path)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
            {
                Error(path, "An identifier must be nonempty and contain no control characters.");
                return false;
            }

            return Unicode(value, path);
        }

        private void ResourceId(string? value, string path)
        {
            if (Id(value, path) && (value != value.Trim() || value is "." or ".."
                                                          || value.IndexOfAny(['/', '\\', ':']) >= 0))
            {
                Error(path, "A registered resource ID is required, not a path or URL.");
            }
        }

        private void ResourceIds(ImmutableArray<string> values, string path)
        {
            UniqueIds(values, path);
            if (!values.IsDefault)
            {
                for (var i = 0; i < values.Length; i++)
                {
                    ResourceId(values[i], $"{path}[{i}]");
                }
            }
        }

        private bool Unicode(string? value, string path)
        {
            if (value is null)
            {
                Error(path, "A string is required.");
                return false;
            }

            for (var i = 0; i < value.Length; i++)
            {
                if (char.IsHighSurrogate(value[i]))
                {
                    if (++i >= value.Length || !char.IsLowSurrogate(value[i]))
                    {
                        Error(path, "Unpaired Unicode surrogate.");
                        return false;
                    }
                }
                else if (char.IsLowSurrogate(value[i]))
                {
                    Error(path, "Unpaired Unicode surrogate.");
                    return false;
                }
            }

            return true;
        }

        private void Text(string? value, string path)
        {
            if (value is null)
            {
                Error(path, "A string is required; null does not mean an omitted declaration.");
            }
            else
            {
                Unicode(value, path);
            }
        }

        private void EnumValue<T>(T value, string path) where T : struct, Enum
        {
            if (!Enum.IsDefined(value))
            {
                Error(path, "The enum value is not supported.");
            }
        }

        private void Nonnegative(double value, string path)
        {
            if (!double.IsFinite(value) || value < 0)
            {
                Error(path, "A finite nonnegative value is required.");
            }
        }

        private void Positive(double value, string path)
        {
            if (!double.IsFinite(value) || value <= 0)
            {
                Error(path, "A finite positive value is required.");
            }
        }

        private void UnitInterval(double value, string path)
        {
            if (!double.IsFinite(value) || value < 0 || value > 1)
            {
                Error(path, "The value must be finite and between 0 and 1.");
            }
        }

        private void Color(string? value, string path)
        {
            if (value is null || value.Length != 9 || value[0] != '#'
                || value.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") >= 0)
            {
                Error(path, "A color must have the form #AARRGGBB.");
            }
        }

        private bool Array<T>(ImmutableArray<T> value, string path)
        {
            if (value.IsDefault)
            {
                Error(path, "An array must be initialized; null is not an empty array.");
                return false;
            }

            return true;
        }

        private void MetadataField(string? value, string path)
        {
            if (!MetadataFieldNames.IsSupported(value))
            {
                Error(path, "The field is not a supported MetadataField v2 name.");
            }
        }

        private void Locale(string? value, string path)
        {
            if (value == "invariant")
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                Error(path, "An explicit locale or invariant is required.");
                return;
            }

            if (!Unicode(value, path))
            {
                return;
            }

            try
            {
                var culture = CultureInfo.GetCultureInfo(value);
                if (culture.Name.Length == 0)
                {
                    Error(path, "Use invariant to request the invariant locale.");
                }
            }
            catch (CultureNotFoundException)
            {
                Error(path, "The locale is not recognized.");
            }
        }

        private void UniqueIds(ImmutableArray<string> values, string path)
        {
            if (!Array(values, path))
            {
                return;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < values.Length; i++)
            {
                if (Id(values[i], $"{path}[{i}]") && !seen.Add(values[i]))
                {
                    Error($"{path}[{i}]", "The identifier is duplicated.");
                }
            }
        }
    }
}
