using System.Text;
using System.Text.Json;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Documents;

/// <summary>
/// A schema-v2 store. Its fixed sibling lock is shared by all cooperating
/// processes; revisions and compare-and-swap checks happen inside that lease.
/// </summary>
public sealed class TemplateLibraryRepository : ITemplateLibraryRepository
{
    internal const          string                       LockFileName = ".template-library.lock";
    private static readonly UTF8Encoding                 Utf8         = new(false, true);
    private readonly        TemplateDocumentSerializer   _serializer;
    private readonly        string                       _directoryPath;
    private readonly        TimeProvider                 _timeProvider;
    private readonly        Action<string, string, bool> _commitFile;
    private readonly        Action<FileStream>?          _beforeFlush;

    public TemplateLibraryRepository(TemplateDocumentSerializer serializer, TemplateLibraryStoreOptions options,
        TimeProvider? timeProvider = null)
        : this(serializer, options, CommitFile, null, timeProvider)
    {
    }

    internal TemplateLibraryRepository(TemplateDocumentSerializer serializer, TemplateLibraryStoreOptions options,
        Action<string, string, bool> commitFile, Action<FileStream>? beforeFlush = null,
        TimeProvider? timeProvider = null)
    {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.DirectoryPath);
        _directoryPath = Path.GetFullPath(options.DirectoryPath);
        _timeProvider  = timeProvider ?? TimeProvider.System;
        _commitFile    = commitFile ?? throw new ArgumentNullException(nameof(commitFile));
        _beforeFlush   = beforeFlush;
    }

    public async Task<IReadOnlyList<TemplateLibraryLoadResult>> LoadAllAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var      results = new List<TemplateLibraryLoadResult>();
        string[] paths;
        try
        {
            paths = Directory.GetFiles(_directoryPath, "*.json", SearchOption.TopDirectoryOnly);
        }
        catch (DirectoryNotFoundException exception)
        {
            if (File.Exists(_directoryPath))
            {
                throw new IOException("The library store path is a file, not a directory.", exception);
            }

            return results;
        }

        Array.Sort(paths, StringComparer.Ordinal);
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                results.Add(new(path, await LoadFileAsync(path, cancellationToken).ConfigureAwait(false), null));
            }
            catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
            {
                results.Add(new(path, null, exception));
            }
        }

        return results;
    }

    public async Task<TemplateLibraryDocument> LoadAsync(string templateId,
        CancellationToken cancellationToken = default)
    {
        var path = GetDocumentPath(templateId);
        cancellationToken.ThrowIfCancellationRequested();
        return await LoadFileAsync(path, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TemplateLibraryDocument> CreateAsync(TemplateEntryMetadata metadata, TemplateSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var       templateId = Guid.NewGuid().ToString("N");
        var       candidate  = CaptureCandidate(templateId, metadata, snapshot, _timeProvider.GetUtcNow());
        var       json       = TemplateDocumentSerializer.SerializeValidatedDocument(candidate);
        using var lease      = await AcquireLeaseAsync(createDirectory: true, cancellationToken).ConfigureAwait(false);
        await WriteAtomicAsync(GetDocumentPath(templateId), json, replace: false, cancellationToken)
            .ConfigureAwait(false);
        return candidate;
    }

    public async Task<TemplateLibraryDocument> SaveAsync(string templateId, long expectedEntryVersion,
        TemplateEntryMetadata metadata, TemplateSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        var path = GetDocumentPath(templateId);
        ValidateExpectedVersion(expectedEntryVersion);
        cancellationToken.ThrowIfCancellationRequested();
        // Capture user content independently of a target that may turn out to be
        // a read-only built-in entry or to have disappeared meanwhile.
        var captured = CaptureCandidate(Guid.NewGuid().ToString("N"), metadata, snapshot, _timeProvider.GetUtcNow());
        using var lease = await AcquireWriteLeaseAsync(templateId, expectedEntryVersion, cancellationToken)
            .ConfigureAwait(false);
        var existing = await LoadExpectedAsync(path, templateId, expectedEntryVersion, cancellationToken)
            .ConfigureAwait(false);
        EnsureWritable(existing);
        var sameContent = string.Equals(captured.CurrentRevision.Snapshot.ContentHash,
            existing.CurrentRevision.Snapshot.ContentHash, StringComparison.OrdinalIgnoreCase);
        if (sameContent && TemplateEntryMetadata.FromDocument(captured)
                .HasSameValues(TemplateEntryMetadata.FromDocument(existing)))
        {
            return existing;
        }

        var updated = captured with
        {
            TemplateId = existing.TemplateId,
            CreatedAt = existing.CreatedAt,
            UpdatedAt = NextTimestamp(existing.UpdatedAt),
            EntryVersion = checked(existing.EntryVersion + 1),
            CurrentRevision = existing.CurrentRevision with
            {
                ContentRevision =
                sameContent
                    ? existing.CurrentRevision.ContentRevision
                    : checked(existing.CurrentRevision.ContentRevision + 1),
                Snapshot = sameContent ? existing.CurrentRevision.Snapshot : captured.CurrentRevision.Snapshot,
            },
        };
        _serializer.ValidateLibraryEnvelope(updated);
        var json = TemplateDocumentSerializer.SerializeValidatedDocument(updated);
        await WriteAtomicAsync(path, json, replace: true, cancellationToken).ConfigureAwait(false);
        return updated;
    }

    public async Task<TemplateLibraryDocument> RenameAsync(string templateId, long expectedEntryVersion, string name,
        CancellationToken cancellationToken = default)
    {
        var path = GetDocumentPath(templateId);
        ValidateExpectedVersion(expectedEntryVersion);
        ValidateName(name);
        cancellationToken.ThrowIfCancellationRequested();
        using var lease = await AcquireWriteLeaseAsync(templateId, expectedEntryVersion, cancellationToken)
            .ConfigureAwait(false);
        var existing = await LoadExpectedAsync(path, templateId, expectedEntryVersion, cancellationToken)
            .ConfigureAwait(false);
        EnsureWritable(existing);
        if (string.Equals(name, existing.Name, StringComparison.Ordinal))
        {
            return existing;
        }

        var updated = existing with
        {
            Name = name,
            EntryVersion = checked(existing.EntryVersion + 1),
            UpdatedAt = NextTimestamp(existing.UpdatedAt),
        };
        _serializer.ValidateLibraryEnvelope(updated);
        var json = TemplateDocumentSerializer.SerializeValidatedDocument(updated);
        await WriteAtomicAsync(path, json, replace: true, cancellationToken).ConfigureAwait(false);
        return updated;
    }

    public async Task DeleteAsync(string templateId, long expectedEntryVersion,
        CancellationToken cancellationToken = default)
    {
        var path = GetDocumentPath(templateId);
        ValidateExpectedVersion(expectedEntryVersion);
        cancellationToken.ThrowIfCancellationRequested();
        using var lease = await AcquireWriteLeaseAsync(templateId, expectedEntryVersion, cancellationToken)
            .ConfigureAwait(false);
        var existing = await LoadExpectedAsync(path, templateId, expectedEntryVersion, cancellationToken)
            .ConfigureAwait(false);
        EnsureWritable(existing);
        cancellationToken.ThrowIfCancellationRequested();
        File.Delete(path);
    }

    private TemplateLibraryDocument CaptureCandidate(string templateId, TemplateEntryMetadata metadata,
        TemplateSnapshot snapshot, DateTimeOffset timestamp)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(snapshot);
        var document = new TemplateLibraryDocument
        {
            SchemaVersion = TemplateDocumentSerializer.LibrarySchemaVersion,
            TemplateId    = templateId,
            Name          = metadata.Name,
            Description   = metadata.Description,
            Tags          = metadata.Tags,
            Category      = metadata.Category,
            PreviewSample = metadata.PreviewSample,
            Origin        = metadata.Origin,
            Source        = TemplateSourceKind.User,
            CurrentRevision =
                new TemplateRevision { TemplateId = templateId, ContentRevision = 1, Snapshot = snapshot },
            EntryVersion = 1,
            CreatedAt    = timestamp,
            UpdatedAt    = timestamp,
        };
        return _serializer.ValidateDocument(document);
    }

    private async Task<TemplateLibraryDocument> LoadExpectedAsync(string path, string templateId,
        long expectedEntryVersion, CancellationToken cancellationToken)
    {
        TemplateLibraryDocument? latest;
        try
        {
            latest = await LoadFileAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new TemplateLibraryConflictException(templateId, expectedEntryVersion, null);
        }

        if (latest.EntryVersion != expectedEntryVersion)
        {
            throw new TemplateLibraryConflictException(templateId, expectedEntryVersion, latest);
        }

        return latest;
    }

    private async Task<TemplateLibraryDocument> LoadFileAsync(string path, CancellationToken cancellationToken)
    {
        var fileId = Path.GetFileNameWithoutExtension(path);
        try
        {
            ValidateFileIdentity(fileId);
        }
        catch (ArgumentException exception)
        {
            throw new JsonException("The library filename is not a safe template ID.", exception);
        }

        await using var stream = new FileStream(path, new FileStreamOptions
        {
            Mode    = FileMode.Open,
            Access  = FileAccess.Read,
            Share   = FileShare.Read | FileShare.Delete,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
        });
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        string json;
        try
        {
            json = Utf8.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
        }
        catch (DecoderFallbackException exception)
        {
            throw new JsonException($"Library document '{path}' must be valid UTF-8.", exception);
        }

        var document = _serializer.Deserialize(json, path);
        if (!string.Equals(document.TemplateId, fileId, StringComparison.Ordinal))
        {
            throw new JsonException($"Template ID '{document.TemplateId}' does not match filename '{fileId}'.");
        }

        return document;
    }

    private async Task<FileStream> AcquireLeaseAsync(bool createDirectory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (createDirectory)
        {
            Directory.CreateDirectory(_directoryPath);
        }

        var path = Path.Combine(_directoryPath, LockFileName);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // Keep the file after closing it: deleting a lock path can let
                // another process lock a different inode for the same store.
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1);
            }
            catch (IOException exception) when (IsLockContention(exception))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<FileStream> AcquireWriteLeaseAsync(string templateId, long expectedEntryVersion,
        CancellationToken cancellationToken)
    {
        try
        {
            return await AcquireLeaseAsync(createDirectory: false, cancellationToken).ConfigureAwait(false);
        }
        catch (DirectoryNotFoundException) when (!File.Exists(_directoryPath))
        {
            throw new TemplateLibraryConflictException(templateId, expectedEntryVersion, null);
        }
    }

    private static bool IsLockContention(IOException exception)
    {
        var code = exception.HResult & 0xffff;
        return code is 32 or 33 ||
               (!OperatingSystem.IsWindows() && (code == 11 || (OperatingSystem.IsMacOS() && code == 35)));
    }

    private async Task WriteAtomicAsync(string path, string json, bool replace, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var temporaryPath = Path.Combine(_directoryPath, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporaryPath, new FileStreamOptions
                         {
                             Mode    = FileMode.CreateNew,
                             Access  = FileAccess.Write,
                             Share   = FileShare.None,
                             Options = FileOptions.Asynchronous,
                         }))
            {
                await stream.WriteAsync(Utf8.GetBytes(json), cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                _beforeFlush?.Invoke(stream);
                stream.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            _commitFile(temporaryPath, path, replace);
            // Do not check cancellation after this point: the file is committed.
        }
        finally
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // An orphan .tmp never appears in the library enumeration.
            }
        }
    }

    private string GetDocumentPath(string templateId)
    {
        ValidateFileIdentity(templateId);
        return Path.Combine(_directoryPath, templateId + ".json");
    }

    private static void ValidateFileIdentity(string? templateId)
    {
        if (string.IsNullOrWhiteSpace(templateId) || templateId != templateId.Trim() || templateId is "." or ".."
            || templateId.Any(char.IsControl) || templateId.IndexOfAny(['/', '\\', ':']) >= 0
            || templateId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("A template ID must be a safe filename identity, not a path.",
                nameof(templateId));
        }

        var stem = templateId.Split('.')[0].TrimEnd(' ', '.');
        if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                                     || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
                                 && (stem[3] is >= '1' and <= '9' or '¹' or '²' or '³')))
        {
            throw new ArgumentException("A template ID cannot use a reserved device filename.", nameof(templateId));
        }
    }

    private static void ValidateExpectedVersion(long version)
    {
        if (version < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(version), "An expected entry version must be positive.");
        }
    }

    private static void ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl))
        {
            throw new JsonException("$.name: A nonempty display name is required.");
        }

        try
        {
            _ = Utf8.GetBytes(name);
        }
        catch (EncoderFallbackException exception)
        {
            throw new JsonException("$.name: Unpaired Unicode surrogate.", exception);
        }
    }

    private static void EnsureWritable(TemplateLibraryDocument document)
    {
        if (document.Source != TemplateSourceKind.User)
        {
            throw new InvalidOperationException(
                "Built-in library entries are read-only; save a new user entry instead.");
        }
    }

    private DateTimeOffset NextTimestamp(DateTimeOffset previous)
    {
        var now = _timeProvider.GetUtcNow();
        return now > previous ? now : previous.AddTicks(1);
    }

    private static void CommitFile(string temporaryPath, string path, bool replace)
    {
        if (replace)
        {
            File.Replace(temporaryPath, path, destinationBackupFileName: null);
        }
        else
        {
            File.Move(temporaryPath, path);
        }
    }
}
