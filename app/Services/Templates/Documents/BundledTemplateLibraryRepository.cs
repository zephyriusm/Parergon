using System.Text.Json;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Documents;

public sealed record BundledTemplateLibraryOptions
{
    public string? DirectoryPath
    {
        get;
        init;
    }
}

/// <summary>Combines developer-owned, read-only designs with the transactional user library.</summary>
public sealed class BundledTemplateLibraryRepository : ITemplateLibraryRepository
{
    private readonly TemplateLibraryRepository   _userStore;
    private readonly TemplateDocumentSerializer  _serializer;
    private readonly string?                     _directory;
    private volatile IReadOnlyList<BundledLoad>? _cachedBundled;

    public BundledTemplateLibraryRepository(TemplateLibraryRepository userStore,
        TemplateDocumentSerializer serializer, BundledTemplateLibraryOptions options)
    {
        _userStore  = userStore ?? throw new ArgumentNullException(nameof(userStore));
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        ArgumentNullException.ThrowIfNull(options);
        _directory = options.DirectoryPath is null ? null : Path.GetFullPath(options.DirectoryPath);
    }

    public async Task<IReadOnlyList<TemplateLibraryLoadResult>> LoadAllAsync(
        CancellationToken cancellationToken = default)
    {
        var bundled = await GetBundledAsync(cancellationToken).ConfigureAwait(false);
        var results = bundled
            .Select(entry => entry.Result.Document is { } document
                ? new TemplateLibraryLoadResult(entry.Result.Path, Detach(document), null)
                : entry.Result)
            .ToList();
        IReadOnlyList<TemplateLibraryLoadResult> userEntries;
        try
        {
            userEntries = await _userStore.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            results.Add(new("user-library", null, exception));
            return results;
        }

        var reserved = bundled.Where(entry => entry.TemplateId is not null)
            .Select(entry => entry.TemplateId!).ToHashSet(StringComparer.Ordinal);
        foreach (var result in userEntries)
        {
            if (result.Document is { } document && (reserved.Contains(document.TemplateId)
                                                    || document.Source != TemplateSourceKind.User))
            {
                results.Add(new(result.Path, null,
                    new JsonException("A user-library file cannot declare or shadow a bundled template identity.")));
            }
            else
            {
                results.Add(result);
            }
        }

        return results;
    }

    public async Task<TemplateLibraryDocument> LoadAsync(string templateId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        var bundled = await GetBundledAsync(cancellationToken).ConfigureAwait(false);
        var match   = bundled.FirstOrDefault(entry => entry.TemplateId == templateId);
        if (match is not null)
        {
            if (match.Result.Document is { } document)
            {
                return Detach(document);
            }

            throw match.Result.Error ?? new JsonException("The bundled template is invalid.");
        }

        var userDocument = await _userStore.LoadAsync(templateId, cancellationToken).ConfigureAwait(false);
        if (userDocument.Source != TemplateSourceKind.User)
        {
            throw new JsonException("Built-in entries must be loaded from the bundled template catalog.");
        }

        return userDocument;
    }

    public Task<TemplateLibraryDocument> CreateAsync(TemplateEntryMetadata metadata, TemplateSnapshot snapshot,
        CancellationToken cancellationToken = default) => _userStore.CreateAsync(metadata, snapshot, cancellationToken);

    public Task<TemplateLibraryDocument> SaveAsync(string templateId, long expectedEntryVersion,
        TemplateEntryMetadata metadata, TemplateSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        EnsureUserIdentity(templateId);
        return _userStore.SaveAsync(templateId, expectedEntryVersion, metadata, snapshot, cancellationToken);
    }

    public Task<TemplateLibraryDocument> RenameAsync(string templateId, long expectedEntryVersion, string name,
        CancellationToken cancellationToken = default)
    {
        EnsureUserIdentity(templateId);
        return _userStore.RenameAsync(templateId, expectedEntryVersion, name, cancellationToken);
    }

    public Task DeleteAsync(string templateId, long expectedEntryVersion, CancellationToken cancellationToken = default)
    {
        EnsureUserIdentity(templateId);
        return _userStore.DeleteAsync(templateId, expectedEntryVersion, cancellationToken);
    }

    private static void EnsureUserIdentity(string templateId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        if (TemplateFileIo.IsBundledIdentity(templateId))
        {
            throw new InvalidOperationException(
                "Bundled templates are read-only. Save the design as a new user entry.");
        }
    }

    private async Task<IReadOnlyList<BundledLoad>> GetBundledAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_cachedBundled is { } cached)
        {
            return cached;
        }

        var loaded = await ReadBundledAsync(cancellationToken).ConfigureAwait(false);
        _cachedBundled = loaded;
        return loaded;
    }

    private static TemplateLibraryDocument Detach(TemplateLibraryDocument document)
    {
        var snapshot = document.CurrentRevision.Snapshot;
        return document with
        {
            CurrentRevision = document.CurrentRevision with
            {
                Snapshot = snapshot with { Definition = snapshot.Definition with { } },
            },
        };
    }

    private async Task<IReadOnlyList<BundledLoad>> ReadBundledAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_directory is null)
        {
            return [];
        }

        var      results = new List<BundledLoad>();
        string[] directories;
        try
        {
            directories = TemplateFileIo.EnumerateBundledDirectoryPaths(_directory);
        }
        catch (DirectoryNotFoundException) when (!File.Exists(_directory))
        {
            return results;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [new(null, new(_directory, null, exception))];
        }

        foreach (var directory in directories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var     templatePath = TemplateFileIo.GetBundledTemplateFilePath(directory);
            string? identity     = null;
            try
            {
                if (TemplateFileIo.IsReparsePoint(directory))
                {
                    throw new IOException("Bundled template directories cannot be symbolic links or junctions.");
                }

                var json = await TemplateFileIo.ReadStrictUtf8Async(templatePath,
                    "Bundled template files must use valid UTF-8.", cancellationToken).ConfigureAwait(false);
                var file = _serializer.DeserializeTemplateFile(json, templatePath);
                var header = file.Header ??
                             throw new JsonException(
                                 "A bundled template needs id and name at the top of template.json.");
                identity = header.Id;
                if (!TemplateFileIo.IsBundledIdentity(identity))
                {
                    throw new JsonException("A bundled template ID must use the reserved builtin. namespace.");
                }

                var snapshot = TemplateDocumentSerializer.CreateSnapshotFromNormalized(file.Definition);
                var document = new TemplateLibraryDocument
                {
                    SchemaVersion = TemplateDocumentSerializer.LibrarySchemaVersion,
                    TemplateId    = identity,
                    Name          = header.Name,
                    Description   = header.Description,
                    PreviewSample = header.PreviewSample,
                    Tags          = header.Tags,
                    Category      = TemplateCategoryClassifier.Classify(snapshot.Definition),
                    Source        = TemplateSourceKind.BuiltIn,
                    // A bundled template has no hand-kept revision: its content hash says whether it changed.
                    CurrentRevision =
                        new TemplateRevision { TemplateId = identity, ContentRevision = 1, Snapshot = snapshot },
                    EntryVersion = 1,
                    CreatedAt    = BundledTimestamp,
                    UpdatedAt    = BundledTimestamp,
                };
                _serializer.ValidateLibraryEnvelope(document);
                results.Add(new(identity, new(templatePath, document, null)));
            }
            catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException
                                                  or InvalidOperationException or FormatException or OverflowException)
            {
                results.Add(new(identity, new(templatePath, null, exception)));
            }
        }

        var duplicates = results.Where(entry => entry.TemplateId is not null)
            .GroupBy(entry => entry.TemplateId!, StringComparer.Ordinal)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        return results.Select(entry => entry.TemplateId is { } id && duplicates.Contains(id)
            ? entry with
            {
                Result = new(entry.Result.Path, null,
                    new JsonException($"Duplicate bundled template identity '{id}'."))
            }
            : entry).ToArray();
    }

    /// <summary>Bundled templates ship with the application and carry no dates of their own.</summary>
    private static readonly DateTimeOffset BundledTimestamp = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private sealed record BundledLoad(string? TemplateId, TemplateLibraryLoadResult Result);
}
