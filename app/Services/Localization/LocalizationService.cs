using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Resources;
using Avalonia;
using Semi.Avalonia;

namespace Watermark.App.Services.Localization;

public sealed class LocalizationService : ILocalizationService {
    public const string EnglishCultureName = "en-US";
    public const string ChineseCultureName = "zh-CN";

    private const string ResourceBaseName = "Watermark.App.Services.Localization.Strings";
    private static readonly ResourceManager ResourceManager = new(
        ResourceBaseName,
        typeof(LocalizationService).Assembly);

    internal static ILocalizationService English { get; } =
        new LocalizationService(EnglishCultureName, preferencePath: null);

    private readonly string? _preferencePath;

    public LocalizationService()
        : this(CreateDefaultOptions()) {
    }

    public LocalizationService(string initialCultureName, string? preferencePath)
        : this(new LocalizationOptions(
            NormalizeCultureName(initialCultureName),
            preferencePath)) {
    }

    private LocalizationService(LocalizationOptions options) {
        Culture = CultureInfo.GetCultureInfo(options.CultureName);
        _preferencePath = options.PreferencePath;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? CultureChanged;

    public CultureInfo Culture { get; private set; }

    public bool IsChinese => Culture.Name == ChineseCultureName;

    public bool IsEnglish => Culture.Name == EnglishCultureName;

    public string Get(string key) {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return ResourceManager.GetString(key, Culture) ?? key;
    }

    public string Get(string key, string fallback) {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return ResourceManager.GetString(key, Culture) ?? fallback;
    }

    public string Format(string key, params object?[] arguments) {
        return string.Format(Culture, Get(key), arguments);
    }

    public void Initialize() {
        ApplyCulture();
        ApplyApplicationResources();
    }

    public void SetCulture(string cultureName) {
        var normalizedCultureName = NormalizeCultureName(cultureName);
        if (Culture.Name == normalizedCultureName) {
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

    private static LocalizationOptions CreateDefaultOptions() {
        var preferencePath = GetDefaultPreferencePath();
        var cultureName = TryReadPreference(preferencePath)
            ?? NormalizeCultureName(CultureInfo.CurrentUICulture.Name);
        return new LocalizationOptions(cultureName, preferencePath);
    }

    private static string NormalizeCultureName(string? cultureName) {
        if (string.IsNullOrWhiteSpace(cultureName)) {
            return EnglishCultureName;
        }

        try {
            return CultureInfo.GetCultureInfo(cultureName).TwoLetterISOLanguageName == "zh"
                ? ChineseCultureName
                : EnglishCultureName;
        }
        catch (CultureNotFoundException) {
            return EnglishCultureName;
        }
    }

    private static string GetDefaultPreferencePath() {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WatermarkTools",
            "ui-language.txt");
    }

    private static string? TryReadPreference(string path) {
        try {
            return File.Exists(path)
                ? NormalizeCultureName(File.ReadAllText(path).Trim())
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            Trace.WriteLine($"UI language preference could not be read: {exception.Message}");
            return null;
        }
    }

    private void ApplyCulture() {
        CultureInfo.CurrentUICulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
    }

    private void ApplyApplicationResources() {
        if (Application.Current is not { } application) {
            return;
        }

        SemiTheme.OverrideLocaleResources(application, Culture);

        var neutralResources = ResourceManager.GetResourceSet(
            CultureInfo.InvariantCulture,
            createIfNotExists: true,
            tryParents: true);
        if (neutralResources is null) {
            return;
        }

        foreach (DictionaryEntry entry in neutralResources) {
            if (entry.Key is string key) {
                application.Resources[key] = Get(key);
            }
        }
    }

    private void SavePreference() {
        if (string.IsNullOrWhiteSpace(_preferencePath)) {
            return;
        }

        try {
            var directory = Path.GetDirectoryName(_preferencePath);
            if (!string.IsNullOrWhiteSpace(directory)) {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(_preferencePath, Culture.Name);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            Trace.WriteLine($"UI language preference could not be saved: {exception.Message}");
        }
    }

    private sealed record LocalizationOptions(string CultureName, string? PreferencePath);
}
