using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Templates;

/// <summary>
/// Stores one validated JSON document per ID. All operations on this repository
/// instance are serialized, and writes commit from a flushed sibling file.
/// </summary>
public sealed class UserTemplateRepository : IUserTemplateRepository {
    private readonly UserTemplateSerializer _serializer;
    private readonly string _directoryPath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Action<string, string, bool> _commitFile;
    private readonly LegacyApplicationDataMigration? _legacyMigration;

    public UserTemplateRepository(
        UserTemplateSerializer serializer,
        UserTemplateStoreOptions options)
        : this(serializer, options, CommitFile) {
    }

    internal UserTemplateRepository(
        UserTemplateSerializer serializer,
        UserTemplateStoreOptions options,
        Action<string, string, bool> commitFile) {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.DirectoryPath);
        _directoryPath = Path.GetFullPath(options.DirectoryPath);
        _commitFile = commitFile ?? throw new ArgumentNullException(nameof(commitFile));
        _legacyMigration = options.MigrationPaths is { } paths
            ? new LegacyApplicationDataMigration(paths)
            : null;
    }

    public async Task<IReadOnlyList<UserTemplateLoadResult>> LoadAllAsync(
        CancellationToken cancellationToken = default) {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try {
            var results = new List<UserTemplateLoadResult>();
            try {
                await MigrateLegacyTemplatesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
                results.Add(new UserTemplateLoadResult(_legacyMigration!.UserTemplatesSourceDirectory,
                    null, exception));
            }

            cancellationToken.ThrowIfCancellationRequested();
            string[] paths;
            try {
                paths = Directory.GetFiles(_directoryPath, "*.json", SearchOption.TopDirectoryOnly);
            }
            catch (DirectoryNotFoundException) when (!File.Exists(_directoryPath)) {
                return results;
            }

            Array.Sort(paths, StringComparer.Ordinal);
            foreach (var path in paths) {
                cancellationToken.ThrowIfCancellationRequested();
                try {
                    var document = await LoadFileAsync(path, cancellationToken).ConfigureAwait(false);
                    results.Add(new UserTemplateLoadResult(path, document, null));
                }
                catch (Exception exception) when (exception is JsonException
                    or IOException or UnauthorizedAccessException) {
                    results.Add(new UserTemplateLoadResult(path, null, exception));
                }
            }

            return results;
        }
        finally {
            _gate.Release();
        }
    }

    public async Task<UserTemplateDocument> LoadAsync(
        string id,
        CancellationToken cancellationToken = default) {
        var path = GetDocumentPath(id);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try {
            try {
                await MigrateLegacyTemplatesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when ((exception is IOException or UnauthorizedAccessException)
                && File.Exists(path)) {
                Trace.WriteLine($"Legacy user template migration remains incomplete: {exception.Message}");
            }
            return await LoadFileAsync(path, cancellationToken).ConfigureAwait(false);
        }
        finally {
            _gate.Release();
        }
    }

    public async Task CreateAsync(
        UserTemplateDocument document,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(document);
        var path = GetDocumentPath(document.Id);
        cancellationToken.ThrowIfCancellationRequested();
        var json = _serializer.Serialize(document);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try {
            await MigrateLegacyTemplatesAsync(cancellationToken).ConfigureAwait(false);
            await WriteAtomicAsync(path, json, replace: false, cancellationToken).ConfigureAwait(false);
        }
        finally {
            _gate.Release();
        }
    }

    public async Task UpdateAsync(
        UserTemplateDocument document,
        CancellationToken cancellationToken = default,
        DateTimeOffset? expectedUpdatedAt = null) {
        ArgumentNullException.ThrowIfNull(document);
        var path = GetDocumentPath(document.Id);
        cancellationToken.ThrowIfCancellationRequested();
        var json = _serializer.Serialize(document);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try {
            await MigrateLegacyTemplatesAsync(cancellationToken).ConfigureAwait(false);
            var existing = await LoadFileAsync(path, cancellationToken).ConfigureAwait(false);
            if (expectedUpdatedAt is { } expected && existing.UpdatedAt != expected) {
                throw new InvalidOperationException(
                    $"User template '{document.Id}' has changed since it was loaded. Reload it before saving.");
            }

            ValidateUpdate(existing, document);
            await WriteAtomicAsync(path, json, replace: true, cancellationToken).ConfigureAwait(false);
        }
        finally {
            _gate.Release();
        }
    }

    public async Task<UserTemplateDocument> RenameAsync(
        string id,
        string name,
        CancellationToken cancellationToken = default) {
        var path = GetDocumentPath(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try {
            await MigrateLegacyTemplatesAsync(cancellationToken).ConfigureAwait(false);
            var existing = await LoadFileAsync(path, cancellationToken).ConfigureAwait(false);
            var updatedAt = DateTimeOffset.UtcNow;
            if (updatedAt <= existing.UpdatedAt) {
                updatedAt = existing.UpdatedAt.AddTicks(1);
            }

            var renamed = existing with { Name = name, UpdatedAt = updatedAt };
            var json = _serializer.Serialize(renamed);
            await WriteAtomicAsync(path, json, replace: true, cancellationToken).ConfigureAwait(false);
            return renamed;
        }
        finally {
            _gate.Release();
        }
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default) {
        var path = GetDocumentPath(id);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try {
            await MigrateLegacyTemplatesAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Delete(path);
        }
        finally {
            _gate.Release();
        }
    }

    private Task MigrateLegacyTemplatesAsync(CancellationToken cancellationToken) {
        return _legacyMigration?.MigrateUserTemplatesAsync(_serializer,
            (document, token) => WriteAtomicAsync(GetDocumentPath(document.Id),
                _serializer.Serialize(document), replace: false, token), cancellationToken)
            ?? Task.CompletedTask;
    }

    private async Task<UserTemplateDocument> LoadFileAsync(
        string path,
        CancellationToken cancellationToken) {
        var fileId = Path.GetFileNameWithoutExtension(path);
        if (!IsValidId(fileId)) {
            throw new JsonException(
                $"User template file '{path}' must be named with a lowercase GUID in N format.");
        }

        var json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json)) {
            throw new JsonException($"User template file '{path}' is empty.");
        }

        var document = _serializer.Deserialize(json);
        if (!string.Equals(document.Id, fileId, StringComparison.Ordinal)) {
            throw new JsonException(
                $"User template file '{path}' contains ID '{document.Id}', which does not match its filename.");
        }

        return document;
    }

    private async Task WriteAtomicAsync(
        string path,
        string json,
        bool replace,
        CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_directoryPath);
        var temporaryPath = Path.Combine(_directoryPath, $".{Guid.NewGuid():N}.tmp");
        try {
            await using (var stream = new FileStream(temporaryPath, new FileStreamOptions {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous,
            })) {
                var bytes = Encoding.UTF8.GetBytes(json);
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                stream.Flush(flushToDisk: true);
            }

            // Cancellation can prevent a commit, but cannot turn a completed
            // atomic replacement into a reported failure.
            cancellationToken.ThrowIfCancellationRequested();
            _commitFile(temporaryPath, path, replace);
        }
        finally {
            try {
                File.Delete(temporaryPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
                // The original write/commit error is more actionable. An orphan
                // .tmp file is never considered a template during enumeration.
            }
        }
    }

    private string GetDocumentPath(string id) {
        if (!IsValidId(id)) {
            throw new ArgumentException(
                "A user template ID must be a lowercase GUID in N format.", nameof(id));
        }

        return Path.Combine(_directoryPath, $"{id}.json");
    }

    private static bool IsValidId(string? id) {
        return Guid.TryParseExact(id, "N", out var guid)
            && guid != Guid.Empty
            && string.Equals(id, guid.ToString("N"), StringComparison.Ordinal);
    }

    private static void ValidateUpdate(UserTemplateDocument existing, UserTemplateDocument updated) {
        if (existing.CreatedAt != updated.CreatedAt
            || !string.Equals(existing.PresetId, updated.PresetId, StringComparison.Ordinal)
            || !string.Equals(existing.PresetRevision, updated.PresetRevision, StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidOperationException(
                $"User template '{existing.Id}' must retain its creation time and original preset snapshots.");
        }

        if (updated.UpdatedAt <= existing.UpdatedAt) {
            throw new InvalidOperationException(
                $"User template '{existing.Id}' must have an update time later than its saved version.");
        }
    }

    private static void CommitFile(string temporaryPath, string path, bool replace) {
        if (replace) {
            File.Replace(temporaryPath, path, destinationBackupFileName: null);
        }
        else {
            File.Move(temporaryPath, path);
        }
    }
}
