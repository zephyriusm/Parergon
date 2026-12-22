using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Documents;

/// <summary>
/// Strict, detached persistence boundary for library schema 2 and definition 10.
/// It validates design documents without loading fonts, photos or an output context.
/// </summary>
public sealed class TemplateDocumentSerializer
{
    public const int LibrarySchemaVersion    = 2;
    public const int DefinitionFormatVersion = 10;

    internal static JsonSerializerOptions Options
    {
        get;
    } = CreateOptions();

    private readonly TemplateDocumentValidator _validator = new();

    public TemplateLibraryDocument Deserialize(string json) => Deserialize(json, file: null);

    /// <summary>读取紧凑格式的用户模板库文件，并按当前设计内容实时计算哈希与分类。</summary>
    public TemplateLibraryDocument Deserialize(string json, string? file)
    {
        ArgumentNullException.ThrowIfNull(json);
        var (_, headerNode, definitionNode) = Compact.TemplateFileCodec.ReadLibrary(json, file);
        var header     = Read<LibraryFileHeader>(headerNode.ToJsonString());
        var definition = Read<TemplateDefinition>(definitionNode.ToJsonString());
        RequireValid(_validator.Validate(definition));
        var normalized = NormalizeDefinition(definition);
        var snapshot   = CreateSnapshotFromNormalized(normalized);
        var document = new TemplateLibraryDocument
        {
            SchemaVersion = LibrarySchemaVersion,
            TemplateId    = header.Id,
            Name          = header.Name,
            Description   = header.Description,
            Tags          = header.Tags,
            Category      = TemplateCategoryClassifier.Classify(normalized),
            Source        = header.Source,
            PreviewSample = header.PreviewSample,
            CurrentRevision =
                new TemplateRevision
                {
                    TemplateId = header.Id, ContentRevision = header.ContentRevision, Snapshot = snapshot,
                },
            EntryVersion = header.EntryVersion,
            CreatedAt    = header.CreatedAt,
            UpdatedAt    = header.UpdatedAt,
            Origin       = header.Origin,
        };
        RequireValid(_validator.ValidateLibraryEnvelope(document));
        return document;
    }

    public string Serialize(TemplateLibraryDocument document)
    {
        var validated = ValidateDocument(document);
        return SerializeValidatedDocument(validated);
    }

    internal static string SerializeValidatedDocument(TemplateLibraryDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var definition = document.CurrentRevision.Snapshot.Definition;
        var header = new LibraryFileHeader
        {
            Id              = document.TemplateId,
            Name            = document.Name,
            Description     = document.Description,
            Category        = TemplateCategoryClassifier.Classify(definition),
            Tags            = document.Tags,
            PreviewSample   = document.PreviewSample,
            Source          = document.Source,
            EntryVersion    = document.EntryVersion,
            ContentRevision = document.CurrentRevision.ContentRevision,
            CreatedAt       = document.CreatedAt,
            UpdatedAt       = document.UpdatedAt,
            Origin          = document.Origin,
        };
        try
        {
            return Compact.TemplateFileCodec.WriteLibrary(
                JsonSerializer.SerializeToNode(header, Options)!,
                JsonSerializer.SerializeToNode(definition, Options)!);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
                                              or NotSupportedException)
        {
            throw new JsonException("$: The in-memory library document cannot be represented by the file schema.",
                exception);
        }
    }

    public TemplateSnapshot DeserializeSnapshot(string json) => ValidateSnapshot(Read<TemplateSnapshot>(json));

    public string SerializeSnapshot(TemplateSnapshot snapshot) => Write(ValidateSnapshot(snapshot));

    /// <summary>Reads the text of a template file. <paramref name="file"/> names it in error messages.</summary>
    public TemplateDefinition DeserializeDefinition(string json, string? file = null) =>
        DeserializeTemplateFile(json, file).Definition;

    /// <summary>Reads a template file: its optional library header and its design.</summary>
    public TemplateFile DeserializeTemplateFile(string json, string? file = null)
    {
        ArgumentNullException.ThrowIfNull(json);
        var (schema, header, full) = Compact.TemplateFileCodec.Read(json, file);
        var definition = Read<TemplateDefinition>(full.ToJsonString());
        RequireValid(_validator.Validate(definition));
        return new TemplateFile(header is null ? null : Read<TemplateFileHeader>(header.ToJsonString()),
            NormalizeDefinition(definition)) { Schema = schema };
    }

    /// <summary>Writes the one canonical text of a template file for this definition.</summary>
    public string SerializeDefinition(TemplateDefinition definition) =>
        SerializeTemplateFile(new TemplateFile(null, definition));

    /// <summary>The JSON Schema of a template file, generated from the table that reads and writes it.</summary>
    public static string TemplateFileSchema() => Compact.TemplateFileSchema.Generate();

    public string SerializeTemplateFile(TemplateFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var content = ValidateAndNormalizeContent(file.Definition);
        return Compact.TemplateFileCodec.Write(file.Schema,
            file.Header is null ? null : JsonSerializer.SerializeToNode(file.Header, Options),
            JsonSerializer.SerializeToNode(content.Definition, Options)!);
    }

    /// <summary>
    /// Reads a definition in the full form used inside stored snapshots and library documents,
    /// where every property is written out. Template files use <see cref="DeserializeDefinition"/>.
    /// </summary>
    public TemplateDefinition DeserializeStoredDefinition(string json)
    {
        var definition = Read<TemplateDefinition>(json);
        RequireValid(_validator.Validate(definition));
        return NormalizeDefinition(definition);
    }

    public TemplateSnapshot CreateSnapshot(TemplateDefinition definition)
    {
        var content = ValidateAndNormalizeContent(definition);
        return new TemplateSnapshot { ContentHash = Hash(content), Definition = content.Definition };
    }

    public string ComputeContentHash(TemplateDefinition definition) => Hash(ValidateAndNormalizeContent(definition));

    internal TemplateSnapshot ValidateSnapshot(TemplateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        RequireValid(_validator.Validate(snapshot.Definition));
        var content  = new ContentPayload { Definition = NormalizeDefinition(snapshot.Definition) };
        var expected = Hash(content);
        if (snapshot.ContentHash is null ||
            !string.Equals(snapshot.ContentHash, expected, StringComparison.OrdinalIgnoreCase))
        {
            throw TemplateJsonGuard.Error("$.contentHash", "Content hash does not match the complete definition.");
        }

        return snapshot with { Definition = content.Definition };
    }

    internal TemplateLibraryDocument ValidateDocument(TemplateLibraryDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var (errors, normalized, expected) = _validator.ValidateAndCapture(document);
        RequireValid(errors);
        return document with
        {
            Category = TemplateCategoryClassifier.Classify(normalized!),
            CurrentRevision = document.CurrentRevision with
            {
                Snapshot = document.CurrentRevision.Snapshot with
                {
                    ContentHash = expected!, Definition = normalized!,
                },
            },
        };
    }

    internal void ValidateLibraryEnvelope(TemplateLibraryDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        RequireValid(_validator.ValidateLibraryEnvelope(document));
    }

    internal void ValidateMetadata(TemplateEntryMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        RequireValid(_validator.Validate(metadata));
    }

    private ContentPayload ValidateAndNormalizeContent(TemplateDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        RequireValid(_validator.Validate(definition));
        return new ContentPayload { Definition = NormalizeDefinition(definition) };
    }

    internal static TemplateDefinition NormalizeDefinition(TemplateDefinition definition)
    {
        var normalized = definition.MapBars(infoBar => infoBar with { Root = NormalizeNode(infoBar.Root, isRoot: true) });
        if (normalized.Canvas.PhotoShadow is 0d)
        {
            normalized = normalized with { Canvas = normalized.Canvas with { PhotoShadow = null } };
        }

        return normalized;
    }

    private static DesignNode NormalizeNode(DesignNode node, bool isRoot)
    {
        var normalized = node with { Size = isRoot ? node.Size : node.Size ?? new NodeSize() };
        return normalized is ContainerNode container
            ? container with
            {
                Children = container.Children
                    .Select(child => child with { Node = NormalizeNode(child.Node, isRoot: false) })
                    .ToImmutableArray(),
            }
            : normalized;
    }

    // Only callers that have completed structural validation may use this path.
    // It does not re-enter the validator, so library integrity checks are acyclic.
    internal static string ComputeValidatedContentHash(TemplateDefinition definition) =>
        ComputeNormalizedContentHash(NormalizeDefinition(definition));

    internal static string ComputeNormalizedContentHash(TemplateDefinition normalizedDefinition) =>
        Hash(new ContentPayload { Definition = normalizedDefinition });

    internal static TemplateSnapshot CreateSnapshotFromNormalized(TemplateDefinition normalizedDefinition) =>
        new() { ContentHash = ComputeNormalizedContentHash(normalizedDefinition), Definition = normalizedDefinition };

    /// <summary>生成已校验定义的规范 JSON 字节流，用于测试与金标准比对。</summary>
    internal static byte[] EncodeValidatedCanonicalJson(TemplateDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var element = JsonSerializer.SerializeToElement(
            new ContentPayload { Definition = NormalizeDefinition(definition) },
            Options);
        return TemplateCanonicalJson.Encode(element);
    }

    private static string Hash(ContentPayload content)
    {
        TemplateValidationObserver.RecordContentHash();
        var element = JsonSerializer.SerializeToElement(content, Options);
        return Convert.ToHexStringLower(SHA256.HashData(TemplateCanonicalJson.Encode(element)));
    }

    private static T Read<T>(string json) where T : class
    {
        ArgumentNullException.ThrowIfNull(json);
        using var document = TemplateJsonGuard.Parse(json);
        return document.RootElement.Deserialize<T>(Options)
               ?? throw TemplateJsonGuard.Error("$", "The document cannot be null.");
    }

    private static string Write<T>(T value)
    {
        try
        {
            return JsonSerializer.Serialize(value, Options);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
                                              or NotSupportedException)
        {
            throw new JsonException("$: The in-memory candidate cannot be represented by the document schema.",
                exception);
        }
    }

    private static void RequireValid(IReadOnlyList<TemplateDocumentError> errors)
    {
        if (errors.Count != 0)
        {
            throw TemplateJsonGuard.Error(errors[0].Path, string.Join("; ", errors.Select(error => error.Message)));
        }
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive          = false,
            RespectNullableAnnotations           = true,
            RespectRequiredConstructorParameters = true,
            AllowOutOfOrderMetadataProperties    = true,
            UnmappedMemberHandling               = JsonUnmappedMemberHandling.Disallow,
            DefaultIgnoreCondition               = JsonIgnoreCondition.WhenWritingNull,
            MaxDepth                             = 128,
            WriteIndented                        = true,
        };
        options.Converters.Add(new DesignLengthJsonConverter());
        options.Converters.Add(new DesignFontSizeJsonConverter());
        options.Converters.Add(new LengthReferenceJsonConverter());
        options.Converters.Add(new LineHeightJsonConverter());
        options.Converters.Add(new VisibilityJsonConverter());
        options.Converters.Add(new StyleValueJsonConverterFactory());
        options.Converters.Add(new UnicodeStringJsonConverter());
        options.Converters.Add(new StrictEnumJsonConverterFactory());
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    private sealed record ContentPayload
    {
        public required TemplateDefinition Definition
        {
            get;
            init;
        }
    }

    private sealed record LibraryFileHeader
    {
        public required string Id
        {
            get;
            init;
        }

        public required string Name
        {
            get;
            init;
        }

        public string Description
        {
            get;
            init;
        } = "";

        public TemplateCategory? Category
        {
            get;
            init;
        }

        public ImmutableArray<string> Tags
        {
            get;
            init;
        } = [];

        public string? PreviewSample
        {
            get;
            init;
        }

        public TemplateSourceKind Source
        {
            get;
            init;
        } = TemplateSourceKind.User;

        public long EntryVersion
        {
            get;
            init;
        } = 1;

        public long ContentRevision
        {
            get;
            init;
        } = 1;

        public required DateTimeOffset CreatedAt
        {
            get;
            init;
        }

        public required DateTimeOffset UpdatedAt
        {
            get;
            init;
        }

        public TemplateOrigin? Origin
        {
            get;
            init;
        }
    }
}
