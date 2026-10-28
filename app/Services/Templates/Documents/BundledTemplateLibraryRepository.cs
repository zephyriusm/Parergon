using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Documents;

public sealed record BundledTemplateLibraryOptions {
    public string? DirectoryPath { get; init; }
}

/// <summary>Combines developer-owned, read-only designs with the transactional user library.</summary>
public sealed class BundledTemplateLibraryRepository : ITemplateLibraryRepository {
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly TemplateLibraryRepository _userStore;
    private readonly TemplateDocumentSerializer _serializer;
    private readonly string? _directory;

    public BundledTemplateLibraryRepository(TemplateLibraryRepository userStore,
        TemplateDocumentSerializer serializer, BundledTemplateLibraryOptions options) {
        _userStore = userStore ?? throw new ArgumentNullException(nameof(userStore));
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        ArgumentNullException.ThrowIfNull(options);
        _directory = options.DirectoryPath is null ? null : Path.GetFullPath(options.DirectoryPath);
    }

    public async Task<IReadOnlyList<TemplateLibraryLoadResult>> LoadAllAsync(CancellationToken cancellationToken = default) {
        var bundled = await ReadBundledAsync(cancellationToken).ConfigureAwait(false);
        var results = bundled.Select(entry => entry.Result).ToList();
        IReadOnlyList<TemplateLibraryLoadResult> userEntries;
        try {
            userEntries = await _userStore.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            results.Add(new("user-library", null, exception));
            return results;
        }
        var reserved = bundled.Where(entry => entry.TemplateId is not null)
            .Select(entry => entry.TemplateId!).ToHashSet(StringComparer.Ordinal);
        foreach (var result in userEntries) {
            if (result.Document is { } document && (reserved.Contains(document.TemplateId)
                || document.Source != TemplateSourceKind.User)) {
                results.Add(new(result.Path, null, new JsonException("A user-library file cannot declare or shadow a bundled template identity.")));
            } else results.Add(result);
        }
        return results;
    }

    public async Task<TemplateLibraryDocument> LoadAsync(string templateId, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        var bundled = await ReadBundledAsync(cancellationToken).ConfigureAwait(false);
        var match = bundled.FirstOrDefault(entry => entry.TemplateId == templateId);
        if (match is not null) {
            if (match.Result.Document is { } document) return document;
            throw match.Result.Error ?? new JsonException("The bundled template is invalid.");
        }
        var userDocument = await _userStore.LoadAsync(templateId, cancellationToken).ConfigureAwait(false);
        if (userDocument.Source != TemplateSourceKind.User) {
            throw new JsonException("Built-in entries must be loaded from the bundled template catalog.");
        }
        return userDocument;
    }

    public Task<TemplateLibraryDocument> CreateAsync(TemplateEntryMetadata metadata, TemplateSnapshot snapshot,
        CancellationToken cancellationToken = default) => _userStore.CreateAsync(metadata, snapshot, cancellationToken);

    public Task<TemplateLibraryDocument> SaveAsync(string templateId, long expectedEntryVersion,
        TemplateEntryMetadata metadata, TemplateSnapshot snapshot, CancellationToken cancellationToken = default) {
        EnsureUserIdentity(templateId);
        return _userStore.SaveAsync(templateId, expectedEntryVersion, metadata, snapshot, cancellationToken);
    }

    public Task<TemplateLibraryDocument> RenameAsync(string templateId, long expectedEntryVersion, string name,
        CancellationToken cancellationToken = default) {
        EnsureUserIdentity(templateId);
        return _userStore.RenameAsync(templateId, expectedEntryVersion, name, cancellationToken);
    }

    public Task DeleteAsync(string templateId, long expectedEntryVersion, CancellationToken cancellationToken = default) {
        EnsureUserIdentity(templateId);
        return _userStore.DeleteAsync(templateId, expectedEntryVersion, cancellationToken);
    }

    private static void EnsureUserIdentity(string templateId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        if (templateId.StartsWith("builtin.", StringComparison.Ordinal)) {
            throw new InvalidOperationException("Bundled templates are read-only. Save the design as a new user entry.");
        }
    }

    private async Task<IReadOnlyList<BundledLoad>> ReadBundledAsync(CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        if (_directory is null) return [];
        var results = new List<BundledLoad>();
        string[] directories;
        try {
            directories = Directory.GetDirectories(_directory);
        } catch (DirectoryNotFoundException) when (!File.Exists(_directory)) {
            return results;
        } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            return [new(null, new(_directory, null, exception))];
        }
        Array.Sort(directories, StringComparer.Ordinal);
        foreach (var directory in directories) {
            cancellationToken.ThrowIfCancellationRequested();
            var entryPath = Path.Combine(directory, "entry.json");
            string? identity = null;
            try {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) {
                    throw new IOException("Bundled template directories cannot be symbolic links or junctions.");
                }
                using var entryJson = TemplateJsonGuard.Parse(await ReadTextAsync(entryPath, cancellationToken).ConfigureAwait(false));
                var entry = entryJson.RootElement;
                TemplateJsonGuard.Object(entry, "templateId", "name", "description", "thumbnailId", "contentRevision", "createdAt", "tags", "category");
                identity = String(entry, "templateId");
                if (!identity.StartsWith("builtin.", StringComparison.Ordinal)) {
                    throw new JsonException("A bundled template ID must use the reserved builtin. namespace.");
                }
                var definition = _serializer.DeserializeDefinition(await ReadTextAsync(Path.Combine(directory, "template.json"), cancellationToken).ConfigureAwait(false));
                var capabilities = _serializer.DeserializeCapabilities(await ReadTextAsync(Path.Combine(directory, "capabilities.json"), cancellationToken).ConfigureAwait(false));
                var revision = TemplateJsonGuard.Required(entry, "contentRevision").GetInt64();
                if (!TemplateJsonGuard.Required(entry, "createdAt").TryGetDateTimeOffset(out var createdAt)) throw new JsonException("A bundled creation timestamp is required.");
                var snapshot = _serializer.CreateSnapshot(definition, capabilities);
                var document = new TemplateLibraryDocument {
                    SchemaVersion = TemplateDocumentSerializer.LibrarySchemaVersion,
                    TemplateId = identity,
                    Name = String(entry, "name"),
                    Description = String(entry, "description"),
                    ThumbnailId = String(entry, "thumbnailId"),
                    Tags = entry.TryGetProperty("tags", out var tags)
                        ? tags.Deserialize<ImmutableArray<string>>(TemplateDocumentSerializer.Options) : [],
                    Category = entry.TryGetProperty("category", out var category)
                        ? category.Deserialize<TemplateCategory>(TemplateDocumentSerializer.Options) : TemplateCategory.None,
                    Source = TemplateSourceKind.BuiltIn,
                    CurrentRevision = new TemplateRevision { TemplateId = identity, ContentRevision = revision, Snapshot = snapshot },
                    EntryVersion = 1,
                    CreatedAt = createdAt,
                    UpdatedAt = createdAt,
                };
                document = _serializer.Deserialize(_serializer.Serialize(document));
                results.Add(new(identity, new(entryPath, document, null)));
            } catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException
                or InvalidOperationException or FormatException or OverflowException) {
                results.Add(new(identity, new(entryPath, null, exception)));
            }
        }
        var duplicates = results.Where(entry => entry.TemplateId is not null).GroupBy(entry => entry.TemplateId!, StringComparer.Ordinal)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        return results.Select(entry => entry.TemplateId is { } id && duplicates.Contains(id)
            ? entry with { Result = new(entry.Result.Path, null, new JsonException($"Duplicate bundled template identity '{id}'.")) } : entry).ToArray();
    }

    private static string String(JsonElement entry, string name) {
        var value = TemplateJsonGuard.Required(entry, name);
        if (value.ValueKind != JsonValueKind.String) throw TemplateJsonGuard.Error("$." + name, "A string is required.");
        return value.GetString()!;
    }

    private static async Task<string> ReadTextAsync(string path, CancellationToken cancellationToken) {
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        try {
            return StrictUtf8.GetString(bytes);
        } catch (DecoderFallbackException exception) {
            throw new JsonException("Bundled template files must use valid UTF-8.", exception);
        }
    }

    private sealed record BundledLoad(string? TemplateId, TemplateLibraryLoadResult Result);
}
