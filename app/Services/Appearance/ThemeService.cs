using System.Diagnostics;
using Avalonia;
using Avalonia.Styling;

namespace Parergon.App.Services.Appearance;

public enum ApplicationTheme
{
    Dark,
    Light
}

public interface IThemeService
{
    event EventHandler? ThemeChanged;

    ApplicationTheme Theme
    {
        get;
    }

    void Initialize();

    void SetTheme(ApplicationTheme theme);
}

/// <summary>Persists the UI theme and applies it as the application's Semi theme variant.</summary>
public sealed class ThemeService : IThemeService
{
    public const ApplicationTheme DefaultTheme = ApplicationTheme.Dark;

    private readonly string? _preferencePath;

    public ThemeService()
        : this(new ApplicationDataPaths().ThemePreferencePath)
    {
    }

    public ThemeService(string? preferencePath)
    {
        _preferencePath = preferencePath;
        Theme           = TryReadPreference(preferencePath) ?? DefaultTheme;
    }

    public event EventHandler? ThemeChanged;

    public ApplicationTheme Theme
    {
        get;
        private set;
    }

    public void Initialize()
    {
        Apply();
    }

    public void SetTheme(ApplicationTheme theme)
    {
        if (Theme == theme)
        {
            return;
        }

        Theme = theme;
        Apply();
        SavePreference();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    internal static ApplicationTheme? Parse(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            "dark" => ApplicationTheme.Dark,
            "light" => ApplicationTheme.Light,
            _ => null,
        };
    }

    private static ApplicationTheme? TryReadPreference(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"UI theme preference could not be read: {exception.Message}");
            return null;
        }
    }

    private void Apply()
    {
        if (Application.Current is { } application)
        {
            application.RequestedThemeVariant = Theme == ApplicationTheme.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        }
    }

    private void SavePreference()
    {
        if (string.IsNullOrWhiteSpace(_preferencePath))
        {
            return;
        }

        try
        {
            LegacyApplicationDataMigration.WriteAtomic(_preferencePath,
                Theme == ApplicationTheme.Dark ? "dark" : "light",
                overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"UI theme preference could not be saved: {exception.Message}");
        }
    }
}
