using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Documents;

/// <summary>
/// Strict, detached persistence boundary for library schema 2, definition 8 and capability 2.
/// It validates design documents without loading fonts, photos or an output context.
/// </summary>
public sealed class TemplateDocumentSerializer {
    public const int LibrarySchemaVersion = 2;
    public const int DefinitionFormatVersion = 8;
    public const int CapabilityFormatVersion = 2;

    internal static JsonSerializerOptions Options { get; } = CreateOptions();
    private readonly TemplateDocumentValidator _validator = new();

    public TemplateLibraryDocument Deserialize(string json) {
        var document = Read<TemplateLibraryDocument>(json);
        RequireValid(_validator.Validate(document));
        return document with {
            Category = TemplateCategoryClassifier.Classify(document.CurrentRevision.Snapshot.Definition),
            CurrentRevision = document.CurrentRevision with {
                Snapshot = document.CurrentRevision.Snapshot with {
                    Definition = NormalizeDefinition(document.CurrentRevision.Snapshot.Definition),
                    Capabilities = NormalizeCapabilities(document.CurrentRevision.Snapshot.Capabilities),
                },
            },
        };
    }

    public string Serialize(TemplateLibraryDocument document) {
        ArgumentNullException.ThrowIfNull(document);
        RequireValid(_validator.Validate(document));
        var captured = Deserialize(Write(document));
        return Write(captured);
    }

    public TemplateSnapshot DeserializeSnapshot(string json) => ValidateSnapshot(Read<TemplateSnapshot>(json));

    public string SerializeSnapshot(TemplateSnapshot snapshot) {
        ArgumentNullException.ThrowIfNull(snapshot);
        RequireValid(_validator.Validate(snapshot.Definition, snapshot.Capabilities));
        return Write(DeserializeSnapshot(Write(snapshot)));
    }

    public TemplateDefinition DeserializeDefinition(string json) {
        var definition = Read<TemplateDefinition>(json);
        RequireValid(_validator.Validate(definition, EmptyCapabilities()));
        return NormalizeDefinition(definition);
    }

    public TemplateCapabilities DeserializeCapabilities(string json) {
        var capabilities = Read<TemplateCapabilities>(json);
        if (capabilities.FormatVersion != CapabilityFormatVersion) {
            throw TemplateJsonGuard.Error("$.formatVersion", $"Expected capability format {CapabilityFormatVersion}.");
        }
        if (capabilities.Rules.IsDefault) {
            throw TemplateJsonGuard.Error("$.rules", "Rules must be an array.");
        }
        return capabilities;
    }

    public TemplateSnapshot CreateSnapshot(TemplateDefinition definition, TemplateCapabilities capabilities) {
        var content = CaptureContent(definition, capabilities);
        return new TemplateSnapshot {
            ContentHash = Hash(content),
            Definition = content.Definition,
            Capabilities = content.Capabilities,
        };
    }

    public string ComputeContentHash(TemplateDefinition definition, TemplateCapabilities capabilities) => Hash(CaptureContent(definition, capabilities));

    private TemplateSnapshot ValidateSnapshot(TemplateSnapshot snapshot) {
        RequireValid(_validator.Validate(snapshot.Definition, snapshot.Capabilities));
        var content = new ContentPayload {
            Definition = NormalizeDefinition(snapshot.Definition),
            Capabilities = NormalizeCapabilities(snapshot.Capabilities),
        };
        var expected = Hash(content);
        if (snapshot.ContentHash is null || !string.Equals(snapshot.ContentHash, expected, StringComparison.OrdinalIgnoreCase)) {
            throw TemplateJsonGuard.Error("$.contentHash", "Content hash does not match the complete definition and capabilities.");
        }
        return snapshot with { Definition = content.Definition, Capabilities = content.Capabilities };
    }

    private ContentPayload CaptureContent(TemplateDefinition definition, TemplateCapabilities capabilities) {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(capabilities);
        RequireValid(_validator.Validate(definition, capabilities));
        // The round trip also rejects invalid in-memory enum values, nulls and Unicode,
        // and detaches every JsonElement from caller-owned JsonDocuments.
        var captured = Read<ContentPayload>(Write(new ContentPayload { Definition = definition, Capabilities = capabilities }));
        RequireValid(_validator.Validate(captured.Definition, captured.Capabilities));
        return captured with {
            Definition = NormalizeDefinition(captured.Definition),
            Capabilities = NormalizeCapabilities(captured.Capabilities),
        };
    }

    private static TemplateDefinition NormalizeDefinition(TemplateDefinition definition) => definition with {
        InfoBars = definition.InfoBars.Select(infoBar => infoBar with { Root = NormalizeNode(infoBar.Root, isRoot: true) }).ToImmutableArray(),
    };

    private static DesignNode NormalizeNode(DesignNode node, bool isRoot) {
        var normalized = node with { Size = isRoot ? node.Size : node.Size ?? new NodeSize() };
        return normalized is ContainerNode container
            ? container with {
                Children = container.Children.Select(child => child with { Node = NormalizeNode(child.Node, isRoot: false) }).ToImmutableArray(),
            }
            : normalized;
    }

    private static TemplateCapabilities NormalizeCapabilities(TemplateCapabilities capabilities) => capabilities with {
        Rules = capabilities.Rules.Select((rule, ruleIndex) => {
            var values = rule.AllowedValues.Select(value => NormalizeAllowedValue(rule.Property, value)).ToImmutableArray();
            for (var i = 0; i < values.Length; i++) {
                for (var j = 0; j < i; j++) {
                    if (JsonElement.DeepEquals(values[i], values[j])) {
                        throw TemplateJsonGuard.Error($"$.capabilities.rules[{ruleIndex}].allowedValues[{i}]",
                            "Allowed values must remain distinct after applying fixed schema defaults.");
                    }
                }
            }
            return rule with { AllowedValues = values };
        }).ToImmutableArray(),
    };

    private static JsonElement NormalizeAllowedValue(string property, JsonElement value) {
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("mode", out var mode)
            && mode.ValueKind == JsonValueKind.String && mode.GetString() == "inherit") {
            return value.Clone();
        }
        return property switch {
            "text.content" => NormalizeValue<DesignTextContent>(value),
            "text.font.familyId" or "graphic.assetId" or "formatting.locale" => NormalizeValue<string>(value),
            "text.font.weight" => NormalizeValue<int>(value),
            "text.font.slant" => NormalizeValue<FontSlant>(value),
            "text.font.fallbackFamilyIds" => NormalizeValue<ImmutableArray<string>>(value),
            "text.fontSize" => NormalizeValue<DesignFontSize>(value),
            "text.lineHeight" => NormalizeValue<LineHeight>(value),
            "text.foreground" => NormalizeValue<ForegroundSpec>(value),
            "text.align" => NormalizeValue<TextAlignment>(value),
            "node.enabled" or "formatting.cameraModelSymbols" => NormalizeValue<bool>(value),
            "node.size.width" or "node.size.height" or "placement.width" or "placement.height" or "placement.thickness" => NormalizeValue<AxisSize>(value),
            "graphic.source" => NormalizeValue<LogoSourceSpec>(value),
            "graphic.tint" => NormalizeValue<GraphicTint>(value),
            "graphic.opacity" or "container.radius" or "stack.gap" => NormalizeValue<double>(value),
            "container.padding" or "placement.inset" => NormalizeValue<Insets>(value),
            "container.background" => NormalizeValue<BackgroundSpec>(value),
            "container.border" => NormalizeValue<ContainerBorder>(value),
            "stack.separator" => NormalizeValue<SeparatorSpec>(value),
            "stack.direction" => NormalizeValue<StackDirection>(value),
            "stack.crossAlign" => NormalizeValue<CrossAlignment>(value),
            "placement.anchor" => NormalizeValue<OverlayAnchor>(value),
            "placement.offset" => NormalizeValue<DesignOffset>(value),
            "placement.reference" => NormalizeValue<OverlayReference>(value),
            "placement.clip" => NormalizeValue<OverlayClip>(value),
            "placement.emptyBehavior" => NormalizeValue<EmptyBehavior>(value),
            "formatting.onMissing" => NormalizeValue<MissingValuePolicy>(value),
            _ => throw TemplateJsonGuard.Error("$.capabilities", "Unknown capability property."),
        };
    }

    private static JsonElement NormalizeValue<T>(JsonElement value) =>
        JsonSerializer.SerializeToElement(value.Deserialize<T>(Options), Options);

    private static TemplateCapabilities EmptyCapabilities() => new() { FormatVersion = CapabilityFormatVersion, Rules = [] };

    // Only callers that have completed structural validation may use this path.
    // It does not re-enter the validator, so library integrity checks are acyclic.
    internal static string ComputeValidatedContentHash(TemplateDefinition definition, TemplateCapabilities capabilities) => Hash(new ContentPayload {
        Definition = NormalizeDefinition(definition),
        Capabilities = NormalizeCapabilities(capabilities),
    });

    private static string Hash(ContentPayload content) {
        var element = JsonSerializer.SerializeToElement(content, Options);
        return Convert.ToHexStringLower(SHA256.HashData(TemplateCanonicalJson.Encode(element)));
    }

    private static T Read<T>(string json) where T : class {
        ArgumentNullException.ThrowIfNull(json);
        using var document = TemplateJsonGuard.Parse(json);
        return document.RootElement.Deserialize<T>(Options)
            ?? throw TemplateJsonGuard.Error("$", "The document cannot be null.");
    }

    private static string Write<T>(T value) {
        try {
            var json = JsonSerializer.Serialize(value, Options);
            using var validated = TemplateJsonGuard.Parse(json);
            return json;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException) {
            throw new JsonException("$: The in-memory candidate cannot be represented by the document schema.", exception);
        }
    }

    private static void RequireValid(IReadOnlyList<TemplateDocumentError> errors) {
        if (errors.Count != 0) {
            throw TemplateJsonGuard.Error(errors[0].Path, string.Join("; ", errors.Select(error => error.Message)));
        }
    }

    private static JsonSerializerOptions CreateOptions() {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) {
            PropertyNameCaseInsensitive = false,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            AllowOutOfOrderMetadataProperties = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            MaxDepth = 128,
            WriteIndented = true,
        };
        options.Converters.Add(new DesignLengthJsonConverter());
        options.Converters.Add(new LengthReferenceJsonConverter());
        options.Converters.Add(new LineHeightJsonConverter());
        options.Converters.Add(new VisibilityJsonConverter());
        options.Converters.Add(new StyleValueJsonConverterFactory());
        options.Converters.Add(new UnicodeStringJsonConverter());
        options.Converters.Add(new StrictJsonElementConverter());
        options.Converters.Add(new StrictEnumJsonConverterFactory());
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    private sealed record ContentPayload {
        public required TemplateDefinition Definition { get; init; }
        public required TemplateCapabilities Capabilities { get; init; }
    }
}
