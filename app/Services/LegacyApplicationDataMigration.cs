using System.Diagnostics;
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

            AtomicFileWriter.WriteText(paths.LanguagePreferencePath, cultureName,
                AtomicFileWriteOptions.CreateIfAbsent);
            AtomicFileWriter.WriteText(paths.LanguageMigrationMarkerPath, "1", AtomicFileWriteOptions.CreateIfAbsent);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Keep using a readable legacy preference for this launch. A later
            // launch retries any unfinished writes before recording completion.
            Trace.WriteLine($"Legacy UI language preference migration could not finish: {exception.Message}");
        }

        return cultureName;
    }
}
