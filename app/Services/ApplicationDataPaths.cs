namespace Parergon.App.Services;

/// <summary>Current application data and the read-only source used during renaming.</summary>
internal sealed class ApplicationDataPaths {
    public ApplicationDataPaths()
        : this(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) {
    }

    internal ApplicationDataPaths(string localApplicationDataDirectory) {
        ArgumentException.ThrowIfNullOrWhiteSpace(localApplicationDataDirectory);
        var directory = Path.GetFullPath(localApplicationDataDirectory);
        RootDirectory = Path.Combine(directory, "Parergon");
        LegacyRootDirectory = Path.Combine(directory, "WatermarkTools");
    }

    internal string RootDirectory { get; }
    internal string LegacyRootDirectory { get; }
    internal string SettingsPath => Path.Combine(RootDirectory, "settings.json");
    internal string LanguagePreferencePath => Path.Combine(RootDirectory, "ui-language.txt");
    internal string TemplateExitPreferencePath => Path.Combine(RootDirectory, "template-exit-preference.json");
    internal string LegacyLanguagePreferencePath => Path.Combine(LegacyRootDirectory, "ui-language.txt");
    internal string UserTemplatesDirectory => Path.Combine(RootDirectory, "user-templates");
    internal string LegacyUserTemplatesDirectory => Path.Combine(LegacyRootDirectory, "user-templates");
    internal string LanguageMigrationMarkerPath => Path.Combine(RootDirectory, ".legacy-language-migrated-v1");
    internal string TemplatesMigrationMarkerPath => Path.Combine(RootDirectory, ".legacy-templates-migrated-v1");
}
