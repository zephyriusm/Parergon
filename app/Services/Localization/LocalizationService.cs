using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Resources;
using Avalonia;
using Avalonia.Threading;
using Parergon.App.Services;
using Semi.Avalonia;

namespace Parergon.App.Services.Localization;

public sealed class LocalizationService : ILocalizationService
{
    public const string EnglishCultureName = "en-US";
    public const string ChineseCultureName = "zh-CN";

    private const string ResourceBaseName = "Parergon.App.Services.Localization.Strings";

    private static readonly ResourceManager ResourceManager = new(
        ResourceBaseName,
        typeof(LocalizationService).Assembly);

    internal static ILocalizationService English
    {
        get;
    } =
        new LocalizationService(EnglishCultureName, preferencePath: null);

    private readonly string? _preferencePath;

    public LocalizationService()
        : this(new ApplicationDataPaths())
    {
    }

    internal LocalizationService(ApplicationDataPaths paths)
        : this(CreateDefaultOptions(paths))
    {
    }

    public LocalizationService(string initialCultureName, string? preferencePath)
        : this(new LocalizationOptions(
            NormalizeCultureName(initialCultureName),
            preferencePath))
    {
    }

    private LocalizationService(LocalizationOptions options)
    {
        Culture         = CultureInfo.GetCultureInfo(options.CultureName);
        _preferencePath = options.PreferencePath;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? CultureChanged;

    public CultureInfo Culture
    {
        get;
        private set;
    }

    public bool IsChinese => Culture.Name == ChineseCultureName;

    public bool IsEnglish => Culture.Name == EnglishCultureName;

    public string Get(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return ResourceManager.GetString(key, Culture) ?? key;
    }

    public string Get(string key, string fallback)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return ResourceManager.GetString(key, Culture) ?? fallback;
    }

    public string Format(string key, params object?[] arguments)
    {
        return string.Format(Culture, Get(key), arguments);
    }

    public void Initialize()
    {
        ApplyCulture();
        ApplyApplicationResources();
    }

    public void SetCulture(string cultureName)
    {
        var normalizedCultureName = NormalizeCultureName(cultureName);
        if (Culture.Name == normalizedCultureName)
        {
            return;
        }

        Culture = CultureInfo.GetCultureInfo(normalizedCultureName);
        ApplyCulture();
        ApplyApplicationResources();
        SavePreference();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Culture)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChinese)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEnglish)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        CultureChanged?.Invoke(this, EventArgs.Empty);
    }

    private static LocalizationOptions CreateDefaultOptions(ApplicationDataPaths paths)
    {
        var legacyCultureName = new LegacyApplicationDataMigration(paths).MigrateLanguagePreference();
        var preferencePath    = paths.LanguagePreferencePath;
        var cultureName = TryReadPreference(preferencePath)
                          ?? legacyCultureName
                          ?? NormalizeCultureName(CultureInfo.CurrentUICulture.Name);
        return new LocalizationOptions(cultureName, preferencePath);
    }

    private static string NormalizeCultureName(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName))
        {
            return EnglishCultureName;
        }

        try
        {
            return CultureInfo.GetCultureInfo(cultureName).TwoLetterISOLanguageName == "zh"
                ? ChineseCultureName
                : EnglishCultureName;
        }
        catch (CultureNotFoundException)
        {
            return EnglishCultureName;
        }
    }

    private static string? TryReadPreference(string path)
    {
        try
        {
            return File.Exists(path)
                ? NormalizeCultureName(File.ReadAllText(path).Trim())
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"UI language preference could not be read: {exception.Message}");
            return null;
        }
    }

    private void ApplyCulture()
    {
        CultureInfo.CurrentUICulture              = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
    }

    private void ApplyApplicationResources()
    {
        if (Application.Current is not { } application)
        {
            return;
        }

        // A resource change raises ResourcesChanged through every live visual tree. Doing
        // that off the UI thread races layout and template changes on the owner
        // thread and corrupts the child walk, so reject it deterministically.
        Dispatcher.UIThread.VerifyAccess();

        // The strings of one language live in one merged dictionary, swapped as a whole:
        // one change for every live tree instead of one per string, and none at all when
        // the language is already applied.
        var merged = application.Resources.MergedDictionaries;
        var index  = -1;
        for (var i = 0; i < merged.Count; i++)
        {
            if (merged[i] is LocalizedStrings)
            {
                index = i;
                break;
            }
        }

        if (index >= 0 && ((LocalizedStrings)merged[index]).Culture.Name == Culture.Name)
        {
            return;
        }

        SemiTheme.OverrideLocaleResources(application, Culture);

        var neutralResources = ResourceManager.GetResourceSet(
            CultureInfo.InvariantCulture,
            createIfNotExists: true,
            tryParents: true);
        if (neutralResources is null)
        {
            return;
        }

        var strings = new LocalizedStrings(Culture);
        foreach (DictionaryEntry entry in neutralResources)
        {
            if (entry.Key is string key)
            {
                strings[key] = Get(key);
            }
        }

        if (index >= 0)
        {
            merged[index] = strings;
        }
        else
        {
            merged.Add(strings);
        }
    }

    /// <summary>The interface strings of one language, as one merged resource dictionary.</summary>
    private sealed class LocalizedStrings(CultureInfo culture) : Avalonia.Controls.ResourceDictionary
    {
        public CultureInfo Culture
        {
            get;
        } = culture;
    }

    private void SavePreference()
    {
        if (string.IsNullOrWhiteSpace(_preferencePath))
        {
            return;
        }

        try
        {
            AtomicFileWriter.WriteText(_preferencePath, Culture.Name, AtomicFileWriteOptions.OverwriteReplace);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"UI language preference could not be saved: {exception.Message}");
        }
    }

    private sealed record LocalizationOptions(string CultureName, string? PreferencePath);
}
