namespace Parergon.App.Services;

/// <summary>Current application data paths and the legacy language preference source.</summary>
internal sealed class ApplicationDataPaths
{
    public ApplicationDataPaths()
        : this(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
    {
    }

    internal ApplicationDataPaths(string localApplicationDataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localApplicationDataDirectory);
        var directory = Path.GetFullPath(localApplicationDataDirectory);
        RootDirectory       = Path.Combine(directory, "Parergon");
        LegacyRootDirectory = Path.Combine(directory, "WatermarkTools");
    }

    internal string RootDirectory
    {
        get;
    }

    internal string LegacyRootDirectory
    {
        get;
    }

    internal string SettingsPath                 => Path.Combine(RootDirectory, "settings.json");
    internal string LanguagePreferencePath       => Path.Combine(RootDirectory, "ui-language.txt");
    internal string ThemePreferencePath          => Path.Combine(RootDirectory, "ui-theme.txt");
    internal string ThemePresetPreferencePath    => Path.Combine(RootDirectory, "ui-theme-preset.txt");
    internal string ThemesDirectory              => Path.Combine(RootDirectory, "themes");
    internal string TemplateExitPreferencePath   => Path.Combine(RootDirectory, "template-exit-preference.json");
    internal string LegacyLanguagePreferencePath => Path.Combine(LegacyRootDirectory, "ui-language.txt");
    internal string TemplateLibraryDirectory     => Path.Combine(RootDirectory, "template-library");
    internal string LanguageMigrationMarkerPath  => Path.Combine(RootDirectory, ".legacy-language-migrated-v1");
}
