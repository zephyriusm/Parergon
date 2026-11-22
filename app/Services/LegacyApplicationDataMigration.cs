using System.Diagnostics;
using System.Text;
using Parergon.App.Services.Localization;

namespace Parergon.App.Services;

/// <summary>Imports the legacy language preference without replacing or moving user files.</summary>
internal sealed class LegacyApplicationDataMigration(ApplicationDataPaths paths)
{
    internal string? MigrateLanguagePreference()
    {
        string? cultureName = null;
        try
        {
            if (File.Exists(paths.LanguageMigrationMarkerPath)
                || !File.Exists(paths.LegacyLanguagePreferencePath))
            {
                return null;
            }

            cultureName = File.ReadAllText(paths.LegacyLanguagePreferencePath).Trim();
            if (cultureName is not (LocalizationService.EnglishCultureName or LocalizationService.ChineseCultureName))
            {
                Trace.WriteLine("Legacy UI language preference was not migrated because it is invalid.");
                return null;
            }

            WriteAtomic(paths.LanguagePreferencePath, cultureName, overwrite: false);
            WriteAtomic(paths.LanguageMigrationMarkerPath, "1", overwrite: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Keep using a readable legacy preference for this launch. A later
            // launch retries any unfinished writes before recording completion.
            Trace.WriteLine($"Legacy UI language preference migration could not finish: {exception.Message}");
        }

        return cultureName;
    }

    internal static void WriteAtomic(
        string path,
        string text,
        bool overwrite,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!overwrite && File.Exists(path))
        {
            return;
        }

        var directory = Path.GetDirectoryName(path)
                        ?? throw new InvalidOperationException("Application data path has no parent directory.");
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.UTF8.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (overwrite && File.Exists(path))
            {
                File.Replace(temporaryPath, path, destinationBackupFileName: null);
            }
            else
            {
                try
                {
                    File.Move(temporaryPath, path);
                }
                catch (IOException) when (!overwrite && File.Exists(path))
                {
                    // Concurrent creation is already complete; preserve it.
                }
            }
        }
        finally
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Trace.WriteLine($"Application data temporary file could not be removed: {exception.Message}");
            }
        }
    }
}
