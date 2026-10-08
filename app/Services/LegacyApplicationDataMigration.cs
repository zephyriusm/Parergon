using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;

namespace Parergon.App.Services;

/// <summary>Imports valid legacy data once without replacing or moving user files.</summary>
internal sealed class LegacyApplicationDataMigration(ApplicationDataPaths paths) {
    internal string UserTemplatesSourceDirectory => paths.LegacyUserTemplatesDirectory;

    internal string? MigrateLanguagePreference() {
        string? cultureName = null;
        try {
            if (File.Exists(paths.LanguageMigrationMarkerPath)
                || !File.Exists(paths.LegacyLanguagePreferencePath)) {
                return null;
            }

            cultureName = File.ReadAllText(paths.LegacyLanguagePreferencePath).Trim();
            if (cultureName is not (LocalizationService.EnglishCultureName or LocalizationService.ChineseCultureName)) {
                Trace.WriteLine("Legacy UI language preference was not migrated because it is invalid.");
                return null;
            }

            WriteAtomic(paths.LanguagePreferencePath, cultureName, overwrite: false);
            WriteAtomic(paths.LanguageMigrationMarkerPath, "1", overwrite: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            // Keep using a readable legacy preference for this launch. A later
            // launch retries any unfinished writes before recording completion.
            Trace.WriteLine($"Legacy UI language preference migration could not finish: {exception.Message}");
        }

        return cultureName;
    }

    internal async Task MigrateUserTemplatesAsync(
        UserTemplateSerializer serializer,
        Func<UserTemplateDocument, CancellationToken, Task> writeMissingDocument,
        CancellationToken cancellationToken) {
        if (File.Exists(paths.TemplatesMigrationMarkerPath)) {
            return;
        }

        // An explicitly configured repository never starts another migration.
        var legacyRepository = new UserTemplateRepository(serializer,
            new UserTemplateStoreOptions { DirectoryPath = paths.LegacyUserTemplatesDirectory });
        var results = await legacyRepository.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        var hasValidDocument = false;
        foreach (var result in results) {
            cancellationToken.ThrowIfCancellationRequested();
            if (result.Error is JsonException) {
                Trace.WriteLine($"Legacy user template was not migrated: {result.FilePath}: {result.Error.Message}");
                continue;
            }
            if (result.Error is { } error) {
                throw new IOException($"Legacy user template could not be read: {result.FilePath}", error);
            }

            var document = result.Document!;
            hasValidDocument = true;
            var destination = Path.Combine(paths.UserTemplatesDirectory, $"{document.Id}.json");
            if (!File.Exists(destination)) {
                try {
                    await writeMissingDocument(document, cancellationToken).ConfigureAwait(false);
                }
                catch (IOException) when (File.Exists(destination)) {
                    // Another repository/process created this ID. Its new data
                    // takes precedence; an atomic create never replaces it.
                }
            }
        }

        if (hasValidDocument) {
            // Completion follows all eligible documents, including IDs already
            // present in the new store. No marker is created for an absent or
            // empty legacy store, so reading it has no filesystem side effects.
            WriteAtomic(paths.TemplatesMigrationMarkerPath, "1", overwrite: false, cancellationToken);
        }
    }

    internal static void WriteAtomic(
        string path,
        string text,
        bool overwrite,
        CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        if (!overwrite && File.Exists(path)) {
            return;
        }

        var directory = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException("Application data path has no parent directory.");
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        try {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                stream.Write(Encoding.UTF8.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (overwrite && File.Exists(path)) {
                File.Replace(temporaryPath, path, destinationBackupFileName: null);
            }
            else {
                try {
                    File.Move(temporaryPath, path);
                }
                catch (IOException) when (!overwrite && File.Exists(path)) {
                    // Concurrent creation is already complete; preserve it.
                }
            }
        }
        finally {
            try {
                File.Delete(temporaryPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
                Trace.WriteLine($"Application data temporary file could not be removed: {exception.Message}");
            }
        }
    }
}
