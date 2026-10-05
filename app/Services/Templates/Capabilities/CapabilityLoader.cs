using System.Text.Json;
using System.Text.Json.Serialization;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;

namespace Watermark.App.Services.Templates.Capabilities;

/// <summary>
/// Loads and parses a template's optional capabilities.json sidecar.
/// </summary>
public sealed class CapabilityLoader {
    public const int CurrentFormatVersion = 1;

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web) {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private readonly CapabilityPropertyKeyParser _propertyKeyParser;
    private readonly CapabilityModeParser _modeParser;
    private readonly CapabilityAllowedValuesParser _allowedValuesParser;

    public CapabilityLoader()
        : this(
            new CapabilityPropertyKeyParser(),
            new CapabilityModeParser(),
            new CapabilityAllowedValuesParser()) {
    }

    public CapabilityLoader(
        CapabilityPropertyKeyParser propertyKeyParser,
        CapabilityModeParser modeParser)
        : this(
            propertyKeyParser,
            modeParser,
            new CapabilityAllowedValuesParser()) {
    }

    public CapabilityLoader(
        CapabilityPropertyKeyParser propertyKeyParser,
        CapabilityModeParser modeParser,
        CapabilityAllowedValuesParser allowedValuesParser) {
        _propertyKeyParser = propertyKeyParser ?? throw new ArgumentNullException(nameof(propertyKeyParser));
        _modeParser = modeParser ?? throw new ArgumentNullException(nameof(modeParser));
        _allowedValuesParser = allowedValuesParser
            ?? throw new ArgumentNullException(nameof(allowedValuesParser));
    }

    public CapabilityLoadResult Load(string templateDirectoryPath) {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateDirectoryPath);

        var fullDirectoryPath = Path.GetFullPath(templateDirectoryPath);
        var capabilityPath = Path.Combine(fullDirectoryPath, "capabilities.json");
        if (!File.Exists(capabilityPath)) {
            return new CapabilityLoadResult {
                Status = CapabilityLoadStatus.FileMissing,
                CapabilityPath = capabilityPath,
            };
        }

        string json;
        try {
            json = File.ReadAllText(capabilityPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            return Failure(
                capabilityPath,
                CapabilityLoadStatus.ReadError,
                new CapabilityValidationError(
                    "$",
                    $"Unable to read capability file '{capabilityPath}': {exception.Message}"));
        }

        return Parse(capabilityPath, json);
    }

    public CapabilityLoadResult Parse(string capabilityPath, string json) {
        JsonDocument document;
        try {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception) {
            return Failure(
                capabilityPath,
                CapabilityLoadStatus.InvalidJson,
                new CapabilityValidationError("$", $"Invalid capability JSON: {exception.Message}"));
        }

        using (document) {
            if (document.RootElement.ValueKind != JsonValueKind.Object) {
                return Failure(
                    capabilityPath,
                    CapabilityLoadStatus.InvalidJson,
                    new CapabilityValidationError("$", "Capability JSON root must be an object."));
            }

            if (!document.RootElement.TryGetProperty("formatVersion", out var formatVersionValue)
                || formatVersionValue.ValueKind != JsonValueKind.Number
                || !formatVersionValue.TryGetInt32(out var formatVersion)) {
                return Failure(
                    capabilityPath,
                    CapabilityLoadStatus.UnsupportedFormatVersion,
                    new CapabilityValidationError(
                        "$.formatVersion",
                        $"Capability formatVersion must be integer {CurrentFormatVersion}."));
            }

            if (formatVersion != CurrentFormatVersion) {
                return Failure(
                    capabilityPath,
                    CapabilityLoadStatus.UnsupportedFormatVersion,
                    new CapabilityValidationError(
                        "$.formatVersion",
                        $"Capability formatVersion '{formatVersion}' is unsupported. "
                        + $"Only version {CurrentFormatVersion} is supported."));
            }

            RawCapabilityDocument? rawDocument;
            try {
                rawDocument = JsonSerializer.Deserialize<RawCapabilityDocument>(
                    document.RootElement.GetRawText(),
                    SerializerOptions);
            }
            catch (Exception exception) when (exception is JsonException or NotSupportedException) {
                return Failure(
                    capabilityPath,
                    CapabilityLoadStatus.InvalidJson,
                    new CapabilityValidationError("$", $"Invalid capability JSON: {exception.Message}"));
            }

            if (rawDocument?.Properties is null) {
                return Failure(
                    capabilityPath,
                    CapabilityLoadStatus.ValidationFailed,
                    new CapabilityValidationError(
                        "$.properties",
                        "Capability document must define a properties array."));
            }

            return ParseProperties(capabilityPath, rawDocument.Properties);
        }
    }

    private CapabilityLoadResult ParseProperties(
        string capabilityPath,
        IReadOnlyList<RawCapabilityProperty?> rawProperties) {
        var definitions = new List<CapabilityDefinition>(rawProperties.Count);
        var errors = new List<CapabilityValidationError>();
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < rawProperties.Count; index++) {
            var propertyPath = $"$.properties[{index}]";
            var rawProperty = rawProperties[index];
            if (rawProperty is null) {
                errors.Add(new CapabilityValidationError(
                    propertyPath,
                    "Capability property cannot be null."));
                continue;
            }

            WatermarkPropertyKey? propertyKey = null;
            CapabilityMode? mode = null;
            IReadOnlyList<CanvasSide>? allowedValues = null;
            IReadOnlyList<OverlayAnchor>? allowedOverlayAnchors = null;
            IReadOnlyList<BackgroundMode>? allowedBackgroundModes = null;
            IReadOnlyList<ContentSourceKind>? allowedContentSources = null;
            IReadOnlyList<string>? allowedMetadataFields = null;
            IReadOnlyList<string>? allowedFontIds = null;
            if (string.IsNullOrWhiteSpace(rawProperty.Key)) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.key",
                    "Capability property key is required."));
            }
            else {
                try {
                    propertyKey = _propertyKeyParser.Parse(rawProperty.Key);
                }
                catch (CapabilityPropertyKeyParseException exception) {
                    errors.Add(new CapabilityValidationError(
                        $"{propertyPath}.key",
                        exception.Message,
                        rawProperty.Key));
                }
            }

            if (string.IsNullOrWhiteSpace(rawProperty.Mode)) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.mode",
                    "Capability property mode is required.",
                    rawProperty.Key));
            }
            else {
                try {
                    mode = _modeParser.Parse(rawProperty.Mode);
                }
                catch (CapabilityModeParseException exception) {
                    errors.Add(new CapabilityValidationError(
                        $"{propertyPath}.mode",
                        exception.Message,
                        rawProperty.Key));
                }
            }

            if (propertyKey is null || mode is null) {
                continue;
            }

            if (rawProperty.AllowedValues is not null) {
                try {
                    if (propertyKey is BackgroundModeKey) {
                        allowedBackgroundModes = _allowedValuesParser.ParseBackgroundModes(
                            propertyKey,
                            rawProperty.AllowedValues);
                    }
                    else if (propertyKey is OverlayPositionKey) {
                        allowedOverlayAnchors = _allowedValuesParser.ParseOverlayAnchors(
                            propertyKey,
                            rawProperty.AllowedValues);
                    }
                    else {
                        allowedValues = _allowedValuesParser.Parse(
                            propertyKey,
                            rawProperty.AllowedValues);
                    }
                }
                catch (CapabilityAllowedValuesParseException exception) {
                    errors.Add(new CapabilityValidationError(
                        $"{propertyPath}.allowedValues",
                        exception.Message,
                        rawProperty.Key));
                }
            }

            if (rawProperty.AllowedSources is not null) {
                try {
                    allowedContentSources = _allowedValuesParser.ParseContentSources(
                        propertyKey,
                        rawProperty.AllowedSources);
                }
                catch (CapabilityAllowedValuesParseException exception) {
                    errors.Add(new CapabilityValidationError(
                        $"{propertyPath}.allowedSources",
                        exception.Message,
                        rawProperty.Key));
                }
            }

            if (rawProperty.AllowedMetadataFields is not null) {
                try {
                    allowedMetadataFields = _allowedValuesParser.ParseMetadataFields(
                        propertyKey,
                        rawProperty.AllowedMetadataFields);
                }
                catch (CapabilityAllowedValuesParseException exception) {
                    errors.Add(new CapabilityValidationError(
                        $"{propertyPath}.allowedMetadataFields",
                        exception.Message,
                        rawProperty.Key));
                }
            }

            if (rawProperty.AllowedFontIds is not null) {
                if (propertyKey is not TypographyFontKey) {
                    errors.Add(new CapabilityValidationError(
                        $"{propertyPath}.allowedFontIds",
                        $"allowedFontIds is only supported for '{new TypographyFontKey().CanonicalName}'.",
                        rawProperty.Key));
                }
                else if (rawProperty.AllowedFontIds.Count == 0) {
                    errors.Add(new CapabilityValidationError(
                        $"{propertyPath}.allowedFontIds",
                        "Typography font capability requires at least one allowedFontId.",
                        rawProperty.Key));
                }
                else {
                    var values = new List<string>(rawProperty.AllowedFontIds.Count);
                    var seenFontIds = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var rawFontId in rawProperty.AllowedFontIds) {
                        var fontId = rawFontId?.Trim();
                        if (string.IsNullOrWhiteSpace(fontId)) {
                            errors.Add(new CapabilityValidationError(
                                $"{propertyPath}.allowedFontIds",
                                "allowedFontIds cannot contain blank values.",
                                rawProperty.Key));
                            continue;
                        }

                        if (!seenFontIds.Add(fontId)) {
                            errors.Add(new CapabilityValidationError(
                                $"{propertyPath}.allowedFontIds",
                                $"Duplicate font id '{fontId}'.",
                                rawProperty.Key));
                            continue;
                        }

                        values.Add(fontId);
                    }

                    allowedFontIds = Array.AsReadOnly(values.ToArray());
                }
            }

            var duplicateIdentity = BuildDuplicateIdentity(propertyKey, rawProperty);
            if (!seenKeys.Add(duplicateIdentity)) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.key",
                    $"Duplicate capability property key/identity '{duplicateIdentity}'.",
                    rawProperty.Key));
                continue;
            }

            definitions.Add(new CapabilityDefinition {
                PropertyKey = propertyKey,
                Mode = mode.Value,
                DisplayName = string.IsNullOrWhiteSpace(rawProperty.DisplayName)
                    ? null
                    : rawProperty.DisplayName.Trim(),
                Editable = rawProperty.Editable,
                AllowedValues = allowedValues,
                AllowedOverlayAnchors = allowedOverlayAnchors,
                AllowedBackgroundModes = allowedBackgroundModes,
                TargetInfoBarId = rawProperty.TargetInfoBarId,
                TargetItemId = rawProperty.TargetItemId,
                TargetCombinationItemId = rawProperty.TargetCombinationItemId,
                TargetLeafId = rawProperty.TargetLeafId,
                AllowedContentSources = allowedContentSources,
                AllowedMetadataFields = allowedMetadataFields,
                AllowedFontIds = allowedFontIds,
                AllowDisable = rawProperty.AllowDisable,
                AllowMetadataField = rawProperty.AllowMetadataField,
                AllowLiteralText = rawProperty.AllowLiteralText,
                AllowPreset = rawProperty.AllowPreset,
                AllowCustomTemplate = rawProperty.AllowCustomTemplate,
                Minimum = rawProperty.Minimum,
                Maximum = rawProperty.Maximum,
                Step = rawProperty.Step,
                AllowAuto = rawProperty.AllowAuto,
                AllowNone = rawProperty.AllowNone,
            });
        }

        return errors.Count == 0
            ? new CapabilityLoadResult {
                Status = CapabilityLoadStatus.Success,
                CapabilityPath = capabilityPath,
                Definitions = Array.AsReadOnly(definitions.ToArray()),
            }
            : new CapabilityLoadResult {
                Status = CapabilityLoadStatus.ValidationFailed,
                CapabilityPath = capabilityPath,
                Definitions = Array.AsReadOnly(definitions.ToArray()),
                Errors = Array.AsReadOnly(errors.ToArray()),
            };
    }

    private static string BuildDuplicateIdentity(
        WatermarkPropertyKey propertyKey,
        RawCapabilityProperty property) {
        if (propertyKey is not (ContentSourceKey
            or ContentEnabledKey
            or TypographyFontKey
            or TypographyFontSizeKey
            or TextColorKey)) {
            return propertyKey.CanonicalName;
        }

        return string.Join(
            "|",
            propertyKey.CanonicalName,
            property.TargetInfoBarId,
            property.TargetItemId,
            property.TargetCombinationItemId,
            property.TargetLeafId);
    }

    private static CapabilityLoadResult Failure(
        string capabilityPath,
        CapabilityLoadStatus status,
        params CapabilityValidationError[] errors) {
        return new CapabilityLoadResult {
            Status = status,
            CapabilityPath = capabilityPath,
            Errors = Array.AsReadOnly(errors),
        };
    }
}
