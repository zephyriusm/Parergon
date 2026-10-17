using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Services.Templates.Capabilities;

namespace Parergon.App.Services.Templates;

/// <summary>
/// Versioned persistence boundary for user templates. Preset definitions and
/// sparse edits remain separate so geometry and dynamic metadata retain their
/// original meaning. Invalid documents consistently report JsonException.
/// </summary>
public sealed class UserTemplateSerializer {
    public const int CurrentSchemaVersion = 1;
    public const int MaximumNameLength = 80;

    private static readonly JsonSerializerOptions Options = CreateOptions();
    private readonly WatermarkTemplateValidator _validator = new();
    private readonly CapabilityLoader _capabilityLoader = new();

    public UserTemplateDocument Create(
        string id,
        string name,
        string presetId,
        WatermarkTemplate template,
        ResolvedCapabilitySet capabilities,
        BuiltInTemplateDefaults defaults,
        RuntimeTemplateOverrides overrides,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt) {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(overrides);

        return Guard(() => {
            var baseline = Clone(template);
            var rawCapabilities = Clone(ProjectCapabilities(capabilities));
            var savedDefaults = Clone(defaults);
            var document = new UserTemplateDocument {
                SchemaVersion = CurrentSchemaVersion,
                Id = id,
                Name = name,
                PresetId = presetId,
                PresetRevision = ComputeRevision(baseline, rawCapabilities, savedDefaults),
                BaseTemplateSnapshot = baseline,
                CapabilitiesSnapshot = rawCapabilities,
                DefaultsSnapshot = savedDefaults,
                SavedOverrides = Clone(overrides),
                CreatedAt = createdAt,
                UpdatedAt = updatedAt,
            };
            Validate(document);
            return document;
        });
    }

    public string Serialize(UserTemplateDocument document) {
        return Prepare(document).Json;
    }

    internal (UserTemplateDocument Document, string Json, ResolvedCapabilitySet Capabilities) Prepare(
        UserTemplateDocument document) {
        ArgumentNullException.ThrowIfNull(document);
        return Guard(() => {
            // Clone first so non-null annotations, enum converters and JSON
            // collection validation apply equally to in-memory callers.
            var copy = Clone(document);
            var capabilities = Validate(copy);
            return (copy, JsonSerializer.Serialize(copy, Options), capabilities);
        });
    }

    public UserTemplateDocument Deserialize(string json) {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return Guard(() => {
            using var parsed = JsonDocument.Parse(json);
            ValidateJsonTree(parsed.RootElement, "$");
            var document = JsonSerializer.Deserialize<UserTemplateDocument>(parsed.RootElement.GetRawText(), Options)
                ?? throw new JsonException("User template document cannot be null.");
            // Previously saved corner overrides used tenths in the 0-50 range.
            // Upgrade only those valid legacy values; new edits remain integer-only.
            if (document.SavedOverrides.PhotoCorners is { RadiusLogical: var legacyRadius }
                && legacyRadius is >= 0m and <= 50m
                && legacyRadius % 0.1m == 0m
                && legacyRadius % 1m != 0m) {
                var upgraded = JsonNode.Parse(parsed.RootElement.GetRawText())!;
                upgraded["savedOverrides"]!["photoCorners"]!["radiusLogical"] =
                    decimal.Round(legacyRadius, 0, MidpointRounding.AwayFromZero);
                document = upgraded.Deserialize<UserTemplateDocument>(Options)
                    ?? throw new JsonException("User template document cannot be null.");
            }
            Validate(document);
            return document;
        });
    }

    public ResolvedCapabilitySet ResolveCapabilities(UserTemplateDocument document) {
        ArgumentNullException.ThrowIfNull(document);
        return Guard(() => {
            var copy = Clone(document);
            return Validate(copy);
        });
    }

    private ResolvedCapabilitySet Validate(UserTemplateDocument document) {
        if (document.SchemaVersion != CurrentSchemaVersion) {
            throw new JsonException($"Unsupported user template schemaVersion '{document.SchemaVersion}'; expected {CurrentSchemaVersion}.");
        }
        if (!Guid.TryParseExact(document.Id, "N", out var id)
            || id == Guid.Empty
            || !string.Equals(document.Id, id.ToString("N"), StringComparison.Ordinal)) {
            throw new JsonException("User template id must be a non-empty lowercase GUID in N format.");
        }
        if (string.IsNullOrWhiteSpace(document.Name)
            || document.Name.Length > MaximumNameLength
            || document.Name != document.Name.Trim()
            || document.Name.Any(char.IsControl)) {
            throw new JsonException($"User template name must be trimmed, non-empty text of at most {MaximumNameLength} characters.");
        }
        if (string.IsNullOrWhiteSpace(document.PresetId)
            || !string.Equals(document.BaseTemplateSnapshot.Id, document.PresetId, StringComparison.Ordinal)
            || string.Equals(document.Id, document.PresetId, StringComparison.Ordinal)) {
            throw new JsonException("presetId must identify the original preset definition, never the child entry.");
        }
        if (document.CreatedAt == default || document.UpdatedAt < document.CreatedAt) {
            throw new JsonException("User template timestamps must contain a creation time and updatedAt must not precede createdAt.");
        }
        if (!TemplateJsonSerializer.IsSupportedFormatVersion(document.BaseTemplateSnapshot.FormatVersion)) {
            throw new JsonException("Unsupported template snapshot formatVersion; expected 5, 6 or 7.");
        }
        if (document.CapabilitiesSnapshot.FormatVersion != CapabilityLoader.CurrentFormatVersion) {
            throw new JsonException($"Unsupported capability snapshot formatVersion; expected {CapabilityLoader.CurrentFormatVersion}.");
        }
        if (document.DefaultsSnapshot.BorderPercent is < 0m or > 100m) {
            throw new JsonException("Snapshot default borderPercent must be between 0 and 100.");
        }

        var errors = _validator.Validate(document.BaseTemplateSnapshot);
        if (errors.Count != 0) {
            throw new JsonException("Invalid template snapshot: " + string.Join("; ", errors.Select(error => $"{error.Path}: {error.Message}")));
        }
        var capabilities = ResolveCapabilitiesCore(document);
        _ = new EffectiveTemplateBuilder(_validator, document.DefaultsSnapshot)
            .Build(document.BaseTemplateSnapshot, document.SavedOverrides);
        ValidateCapabilityValues(document.SavedOverrides, capabilities);

        var expectedRevision = ComputeRevision(
            document.BaseTemplateSnapshot,
            document.CapabilitiesSnapshot,
            document.DefaultsSnapshot);
        if (document.PresetRevision is null
            || document.PresetRevision.Length != 64
            || !document.PresetRevision.All(Uri.IsHexDigit)
            || !string.Equals(document.PresetRevision, expectedRevision, StringComparison.OrdinalIgnoreCase)) {
            throw new JsonException("presetRevision does not match the saved baseline snapshots.");
        }
        return capabilities;
    }

    private ResolvedCapabilitySet ResolveCapabilitiesCore(UserTemplateDocument document) {
        var result = _capabilityLoader.Parse(
            "user-template.capabilitiesSnapshot",
            JsonSerializer.Serialize(document.CapabilitiesSnapshot, Options));
        if (!result.IsSuccess) {
            throw new JsonException("Invalid capability snapshot: " + string.Join("; ", result.Errors.Select(error => $"{error.Path}: {error.Message}")));
        }
        return new CapabilityResolver(new WatermarkPropertySupportRegistry(), document.DefaultsSnapshot)
            .Resolve(document.BaseTemplateSnapshot, result.Definitions);
    }

    private static RawCapabilityDocument ProjectCapabilities(ResolvedCapabilitySet capabilities) {
        return new RawCapabilityDocument {
            FormatVersion = CapabilityLoader.CurrentFormatVersion,
            Properties = capabilities.Select(static capability => (RawCapabilityProperty?)new RawCapabilityProperty {
                Key = capability.PropertyKey.CanonicalName,
                Mode = EnumName(capability.Mode),
                DisplayName = capability.DisplayName,
                Editable = capability.PropertyKey is ContentSourceKey ? capability.Editable : null,
                AllowedValues = capability.AllowedBackgroundModes?.Select(EnumName).ToList()
                    ?? capability.AllowedOverlayAnchors?.Select(EnumName).ToList()
                    ?? capability.AllowedValues?.Select(EnumName).ToList(),
                TargetInfoBarId = capability.TargetInfoBarId,
                TargetItemId = capability.TargetItemId,
                TargetCombinationItemId = capability.TargetCombinationItemId,
                TargetLeafId = capability.TargetLeafId,
                AllowedSources = capability.AllowedContentSources?.Select(EnumName).ToList(),
                AllowedMetadataFields = capability.AllowedMetadataFields?.ToList(),
                AllowedFontIds = capability.AllowedFontIds?.ToList(),
                AllowDisable = capability.PropertyKey is ContentSourceKey ? capability.AllowDisable : null,
                AllowMetadataField = capability.PropertyKey is ContentSourceKey ? capability.AllowMetadataField : null,
                AllowLiteralText = capability.PropertyKey is ContentSourceKey ? capability.AllowLiteralText : null,
                AllowPreset = capability.PropertyKey is ContentSourceKey ? capability.AllowPreset : null,
                AllowCustomTemplate = capability.PropertyKey is ContentSourceKey ? capability.AllowCustomTemplate : null,
                Minimum = capability.Minimum,
                Maximum = capability.Maximum,
                Step = capability.Step,
                AllowAuto = capability.PropertyKey is LogoSourceKey ? capability.AllowAuto : null,
                AllowNone = capability.PropertyKey is LogoSourceKey ? capability.AllowNone : null,
            }).ToList(),
        };
    }

    private static string EnumName<T>(T value) where T : struct, Enum {
        if (!Enum.IsDefined(value)) {
            throw new JsonException($"Unsupported {typeof(T).Name} value '{value}'.");
        }
        return JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
    }

    private static string ComputeRevision(
        WatermarkTemplate template,
        RawCapabilityDocument capabilities,
        BuiltInTemplateDefaults defaults) {
        var canonical = JsonSerializer.Serialize(new {
            BaseTemplateSnapshot = template,
            CapabilitiesSnapshot = capabilities,
            DefaultsSnapshot = defaults,
        }, Options);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static T Clone<T>(T value) {
        var json = JsonSerializer.Serialize(value, Options);
        using var parsed = JsonDocument.Parse(json);
        ValidateJsonTree(parsed.RootElement, "$");
        return JsonSerializer.Deserialize<T>(json, Options)
            ?? throw new JsonException("Snapshot cannot be null.");
    }

    private static T Guard<T>(Func<T> action) {
        try {
            return action();
        }
        catch (Exception exception) when (exception is ArgumentException
            or NotSupportedException or CapabilityResolutionException or FormatException) {
            throw new JsonException($"Invalid user template document: {exception.Message}", exception);
        }
    }

    internal static void ValidateResourceId(string? value, string description) {
        if (string.IsNullOrWhiteSpace(value)
            || value != value.Trim()
            || value.Any(character => character is '/' or '\\' or ':' || char.IsControl(character))
            || value is "." or "..") {
            throw new JsonException($"{description} must be a stable resource ID, not a path or URL.");
        }
    }

    private static void ValidateJsonTree(JsonElement element, string path) {
        if (element.ValueKind == JsonValueKind.Array) {
            var index = 0;
            foreach (var child in element.EnumerateArray()) {
                if (child.ValueKind == JsonValueKind.Null) {
                    throw new JsonException($"{path}[{index}] cannot be null.");
                }
                ValidateJsonTree(child, $"{path}[{index++}]");
            }
        }
        else if (element.ValueKind == JsonValueKind.Object) {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject()) {
                var childPath = $"{path}.{property.Name}";
                if (!names.Add(property.Name)) {
                    throw new JsonException($"Duplicate JSON property {childPath}.");
                }
                if (property.Value.ValueKind == JsonValueKind.Null
                    && property.Name is "tags" or "infoBars" or "overlays" or "items" or "leaves" or "logos" or "segments" or "properties") {
                    throw new JsonException($"{childPath} must be an array, not null.");
                }
                if (property.Value.ValueKind != JsonValueKind.Null
                    && property.Name is "fontId" or "defaultFontId" or "assetId") {
                    if (property.Value.ValueKind != JsonValueKind.String) {
                        throw new JsonException($"{childPath} must be a string.");
                    }
                    ValidateResourceId(property.Value.GetString(), childPath);
                }
                if (property.Name == "allowedFontIds" && property.Value.ValueKind == JsonValueKind.Array) {
                    foreach (var fontId in property.Value.EnumerateArray()) {
                        if (fontId.ValueKind != JsonValueKind.String) {
                            throw new JsonException($"{childPath} must contain resource ID strings.");
                        }
                        ValidateResourceId(fontId.GetString(), childPath);
                    }
                }
                ValidateJsonTree(property.Value, childPath);
            }
        }
    }

    private static void ValidateCapabilityValues(RuntimeTemplateOverrides overrides, ResolvedCapabilitySet capabilities) {
        foreach (var capability in capabilities) {
            decimal? value = capability.PropertyKey switch {
                InfoBarSizeKey => overrides.InfoBarSize?.Percent,
                SidebarWidthKey => overrides.SidebarWidth?.Percent,
                BackgroundBlurKey => overrides.BackgroundBlurOverride?.Percent,
                BackgroundShadowKey => overrides.BackgroundShadowOverride?.Percent,
                TypographyFontSizeKey => FindFontSize(overrides, capability),
                _ => null,
            };
            if (value is { } numericValue
                && (capability.Minimum is { } minimum && numericValue < minimum
                    || capability.Maximum is { } maximum && numericValue > maximum)) {
                throw new JsonException($"Saved value for '{capability.PropertyKey.CanonicalName}' is outside its declared range.");
            }
            if (capability.PropertyKey is InfoBarPositionKey
                && overrides.InfoBarPosition is { } position
                && capability.AllowedValues is { } sides && !sides.Contains(position.Side)) {
                throw new JsonException("Saved InfoBar position is not allowed by the capability snapshot.");
            }
            if (capability.PropertyKey is OverlayPositionKey
                && overrides.OverlayPosition is { } overlayPosition
                && (capability.Target?.OverlayId != overlayPosition.OverlayId
                    || capability.AllowedOverlayAnchors is { } anchors && !anchors.Contains(overlayPosition.Anchor))) {
                throw new JsonException("Saved overlay position is not allowed by the capability snapshot.");
            }
            if (capability.PropertyKey is BackgroundModeKey
                && overrides.BackgroundModeOverride is { } mode
                && capability.AllowedBackgroundModes is { } modes && !modes.Contains(mode)) {
                throw new JsonException("Saved background mode is not allowed by the capability snapshot.");
            }
        }
    }

    private static decimal? FindFontSize(RuntimeTemplateOverrides overrides, ResolvedCapability capability) {
        var target = capability.Target;
        var infoBar = overrides.InfoBars.FirstOrDefault(bar => bar.InfoBarId == target?.InfoBarId);
        return target?.LeafId is { } leafId
            ? infoBar?.Leaves.FirstOrDefault(leaf => leaf.CombinationItemId == target.CombinationItemId && leaf.LeafId == leafId)?.FontSizePt
            : infoBar?.Items.FirstOrDefault(item => item.ItemId == target?.ItemId)?.FontSizePt;
    }

    private static JsonSerializerOptions CreateOptions() {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(static typeInfo => {
            // Defaults participate in the frozen baseline. Missing fields
            // must never silently acquire new application defaults on load.
            if (typeInfo.Type == typeof(BuiltInTemplateDefaults)
                || typeInfo.Type == typeof(BackgroundSettings)
                || typeInfo.Type == typeof(MetadataDefaults)) {
                foreach (var property in typeInfo.Properties) {
                    property.IsRequired = true;
                }
            }
        });
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) {
            PropertyNameCaseInsensitive = false,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            TypeInfoResolver = resolver,
            WriteIndented = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.Converters.Add(new UserTemplateLogoSourceConverter());
        options.Converters.Add(new UserTemplateIntensityConverter());
        options.Converters.Add(new UserTemplateLogoSlotConverter());
        return options;
    }
}
