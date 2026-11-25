using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Templates;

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

    string ActiveThemeId
    {
        get;
    }

    ThemeDefinition ActiveTheme
    {
        get;
    }

    IReadOnlyList<ThemeDefinition> AvailableThemes
    {
        get;
    }

    void Initialize();

    void SetTheme(ApplicationTheme theme);

    bool SetActiveTheme(string themeId);

    ThemeImportResult ImportThemeFromFile(string sourceFilePath, bool activate = true);

    void ExportThemeToFile(string themeId, string destinationFilePath);

    bool DeleteUserTheme(string themeId);

    void ResetToDefault();
}

/// <summary>持久化深浅外观与主题预设，并通过 PerceptualColor (OKLCH + APCA) 实时热注入全站语义色。</summary>
public sealed class ThemeService : IThemeService
{
    public const ApplicationTheme DefaultTheme = ApplicationTheme.Dark;

    private readonly string?               _preferencePath;
    private readonly string?               _presetPreferencePath;
    private readonly string?               _userThemesDirectory;
    private readonly List<ThemeDefinition> _userThemes = [];
    private          ResourceDictionary?   _appliedResources;

    public ThemeService()
        : this(
            new ApplicationDataPaths().ThemePreferencePath,
            new ApplicationDataPaths().ThemePresetPreferencePath,
            new ApplicationDataPaths().ThemesDirectory)
    {
    }

    public ThemeService(string? preferencePath)
        : this(preferencePath, null, null)
    {
    }

    public ThemeService(string? preferencePath, string? presetPreferencePath, string? userThemesDirectory)
    {
        _preferencePath       = preferencePath;
        _presetPreferencePath = presetPreferencePath;
        _userThemesDirectory  = userThemesDirectory;
        Theme                 = TryReadPreference(preferencePath) ?? DefaultTheme;
        LoadUserThemes();

        var preferredId = TryReadText(presetPreferencePath);
        ActiveTheme = ResolveThemeById(preferredId) ?? ResolveThemeById(BuiltInThemes.DefaultThemeId)!;
    }

    public event EventHandler? ThemeChanged;

    public ApplicationTheme Theme
    {
        get;
        private set;
    }

    public string ActiveThemeId => ActiveTheme.Id;

    public ThemeDefinition ActiveTheme
    {
        get;
        private set;
    }

    public IReadOnlyList<ThemeDefinition> AvailableThemes =>
        [.. BuiltInThemes.All, .. _userThemes.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)];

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

    public bool SetActiveTheme(string themeId)
    {
        if (string.IsNullOrWhiteSpace(themeId))
        {
            return false;
        }

        var target = ResolveThemeById(themeId.Trim());
        if (target is null)
        {
            return false;
        }

        if (string.Equals(ActiveTheme.Id, target.Id, StringComparison.Ordinal))
        {
            return true;
        }

        ActiveTheme = target;
        Apply();
        SavePresetPreference();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public ThemeImportResult ImportThemeFromFile(string sourceFilePath, bool activate = true)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
        {
            return new ThemeImportResult(false, null, "Selected theme file does not exist.");
        }

        try
        {
            var info = new FileInfo(sourceFilePath);
            if (info.Length > ThemeSerializer.MaxFileSizeBytes)
            {
                return new ThemeImportResult(false, null,
                    $"Theme file exceeds maximum size of {ThemeSerializer.MaxFileSizeBytes / 1024} KB.");
            }

            var text   = File.ReadAllText(sourceFilePath);
            var parsed = ThemeSerializer.ParseAndValidate(text, allowBuiltInPrefix: false);
            if (!parsed.Success || parsed.Theme is null)
            {
                return parsed;
            }

            var imported  = parsed.Theme with { Source = ThemeSourceKind.User };
            var canonical = ThemeSerializer.Serialize(imported);

            if (!string.IsNullOrWhiteSpace(_userThemesDirectory))
            {
                var targetPath = Path.Combine(_userThemesDirectory, imported.Id + ".json");
                LegacyApplicationDataMigration.WriteAtomic(targetPath, canonical, overwrite: true);
            }

            var existingIndex = _userThemes.FindIndex(t => string.Equals(t.Id, imported.Id, StringComparison.Ordinal));
            if (existingIndex >= 0)
            {
                _userThemes[existingIndex] = imported;
            }
            else
            {
                _userThemes.Add(imported);
            }

            if (activate)
            {
                ActiveTheme = imported;
                Apply();
                SavePresetPreference();
            }

            ThemeChanged?.Invoke(this, EventArgs.Empty);
            return new ThemeImportResult(true, imported, null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new ThemeImportResult(false, null, exception.Message);
        }
    }

    public void ExportThemeToFile(string themeId, string destinationFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFilePath);
        var source = ResolveThemeById(themeId)
                     ?? throw new InvalidOperationException($"Theme '{themeId}' was not found.");
        var prepared = ThemeSerializer.PrepareForExport(source);
        var json     = ThemeSerializer.Serialize(prepared);
        LegacyApplicationDataMigration.WriteAtomic(destinationFilePath, json, overwrite: true);
    }

    public bool DeleteUserTheme(string themeId)
    {
        if (string.IsNullOrWhiteSpace(themeId))
        {
            return false;
        }

        var index = _userThemes.FindIndex(t => string.Equals(t.Id, themeId.Trim(), StringComparison.Ordinal));
        if (index < 0)
        {
            return false;
        }

        var removed = _userThemes[index];
        _userThemes.RemoveAt(index);

        if (!string.IsNullOrWhiteSpace(_userThemesDirectory))
        {
            var filePath = Path.Combine(_userThemesDirectory, removed.Id + ".json");
            try
            {
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Trace.WriteLine($"User theme file could not be deleted: {exception.Message}");
            }
        }

        if (string.Equals(ActiveTheme.Id, removed.Id, StringComparison.Ordinal))
        {
            ActiveTheme = ResolveThemeById(BuiltInThemes.DefaultThemeId)!;
            Apply();
            SavePresetPreference();
        }

        ThemeChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void ResetToDefault()
    {
        var defaultTheme = ResolveThemeById(BuiltInThemes.DefaultThemeId)!;
        var changed      = Theme != DefaultTheme || !string.Equals(ActiveTheme.Id, defaultTheme.Id, StringComparison.Ordinal);
        Theme       = DefaultTheme;
        ActiveTheme = defaultTheme;
        Apply();
        SavePreference();
        SavePresetPreference();
        if (changed)
        {
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal static ApplicationTheme? Parse(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "dark" => ApplicationTheme.Dark,
            "light" => ApplicationTheme.Light,
            _ => null,
        };

    /// <summary>根据当前主题定义与深浅外观计算完整派生语义色板（无 Avalonia 依赖，便于纯单测校验）。</summary>
    public static DerivedThemePalette BuildPalette(ThemeDefinition theme, ApplicationTheme mode)
    {
        var isLight       = mode == ApplicationTheme.Light;
        var surfaces      = isLight ? theme.Surfaces?.Light : theme.Surfaces?.Dark;
        var defaultSurf   = isLight ? new ArgbColor(255, 255, 255, 255) : new ArgbColor(255, 35, 36, 41);
        var surface       = ThemeSerializer.TryParseArgb(surfaces?.Surface, out var customSurf) ? customSurf : defaultSurf;
        var seedHex       = isLight ? theme.Accent.Light : theme.Accent.Dark;
        var seed          = ThemeSerializer.TryParseArgb(seedHex, out var parsedSeed) ? parsedSeed : PerceptualColor.DefaultDarkForeground;

        var soft          = PerceptualColor.DeriveSoftSurface(seed, surface, isLight ? 0.085 : 0.115, 0.045);
        var softHover     = PerceptualColor.DeriveSoftSurface(seed, surface, isLight ? 0.125 : 0.165, 0.055);
        var accent        = PerceptualColor.AdjustLightnessForContrast(seed, soft, 62.0);
        var accentHover   = ShiftLightness(accent, isLight ? 0.06 : -0.06);
        var accentPressed = ShiftLightness(accent, isLight ? 0.11 : -0.11);
        var accentFg      = PerceptualColor.SelectReadableForeground(accent);

        return new DerivedThemePalette(
            Surface: surface,
            AccentDefault: accent,
            AccentHover: accentHover,
            AccentPressed: accentPressed,
            AccentSoft: soft,
            AccentSoftHover: softHover,
            AccentForeground: accentFg);
    }

    private static ArgbColor ShiftLightness(ArgbColor color, double deltaL)
    {
        var lch = PerceptualColor.FromArgb(color);
        return PerceptualColor.ToArgb(new OklchColor(Math.Clamp(lch.L + deltaL, 0.04, 0.96), lch.C, lch.H), color.Alpha);
    }

    private ThemeDefinition? ResolveThemeById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return BuiltInThemes.All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.Ordinal))
               ?? _userThemes.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.Ordinal));
    }

    private void LoadUserThemes()
    {
        _userThemes.Clear();
        if (string.IsNullOrWhiteSpace(_userThemesDirectory) || !Directory.Exists(_userThemesDirectory))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(_userThemesDirectory, "*.json").OrderBy(p => p, StringComparer.Ordinal))
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length > ThemeSerializer.MaxFileSizeBytes)
                {
                    continue;
                }

                var result = ThemeSerializer.ParseAndValidate(File.ReadAllText(file), allowBuiltInPrefix: false);
                if (result.Success && result.Theme is not null &&
                    !_userThemes.Any(t => string.Equals(t.Id, result.Theme.Id, StringComparison.Ordinal)))
                {
                    _userThemes.Add(result.Theme with { Source = ThemeSourceKind.User });
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Trace.WriteLine($"Skipped unreadable user theme '{file}': {exception.Message}");
            }
        }
    }

    private static ApplicationTheme? TryReadPreference(string? path) => Parse(TryReadText(path));

    private static string? TryReadText(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"UI theme preference could not be read: {exception.Message}");
            return null;
        }
    }

    private void Apply()
    {
        if (Application.Current is not { } application)
        {
            return;
        }

        application.RequestedThemeVariant = Theme == ApplicationTheme.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var nextResources = BuildDynamicResourceDictionary(ActiveTheme, Theme);
        if (_appliedResources is not null)
        {
            application.Resources.MergedDictionaries.Remove(_appliedResources);
        }

        application.Resources.MergedDictionaries.Add(nextResources);
        _appliedResources = nextResources;
    }

    private static ResourceDictionary BuildDynamicResourceDictionary(ThemeDefinition theme, ApplicationTheme mode)
    {
        var dict    = new ResourceDictionary();
        var isLight = mode == ApplicationTheme.Light;
        var palette = BuildPalette(theme, mode);

        void SetBrush(string key, ArgbColor color) =>
            dict[key] = new SolidColorBrush(Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue));

        SetBrush("Brush.Accent.Default", palette.AccentDefault);
        SetBrush("Brush.Accent.Hover", palette.AccentHover);
        SetBrush("Brush.Accent.Pressed", palette.AccentPressed);
        SetBrush("Brush.Accent.Soft", palette.AccentSoft);
        SetBrush("Brush.Accent.SoftHover", palette.AccentSoftHover);
        SetBrush("Brush.Accent.Foreground", palette.AccentForeground);
        SetBrush("Brush.Selection.Border", palette.AccentDefault);
        SetBrush("Brush.Selection.Surface", palette.AccentSoft);
        SetBrush("Brush.Interaction.Focus", palette.AccentSoft);

        // 同步覆盖 Semi 主色系列，避免原生控件悬停或选中时回退到科技蓝。
        SetBrush("SemiColorPrimary", palette.AccentDefault);
        SetBrush("SemiColorPrimaryPointerover", palette.AccentHover);
        SetBrush("SemiColorPrimaryActive", palette.AccentPressed);
        SetBrush("SemiColorPrimaryLight", palette.AccentSoft);
        SetBrush("SemiColorPrimaryLightPointerover", palette.AccentSoftHover);
        SetBrush("SemiColorPrimaryLightActive", palette.AccentSoftHover);

        var surfaces = isLight ? theme.Surfaces?.Light : theme.Surfaces?.Dark;
        if (surfaces is not null)
        {
            void TrySetSurface(string key, string? hex)
            {
                if (ThemeSerializer.TryParseArgb(hex, out var argb))
                {
                    SetBrush(key, argb);
                }
            }

            TrySetSurface("Brush.Background.Window", surfaces.Window);
            TrySetSurface("Brush.Background.Panel", surfaces.Panel);
            TrySetSurface("Brush.Background.Surface", surfaces.Surface);
            TrySetSurface("Brush.Background.Workspace", surfaces.Workspace);
            TrySetSurface("Brush.Background.WorkspaceStage", surfaces.WorkspaceStage);
            TrySetSurface("Brush.Background.Chrome", surfaces.Chrome);
            TrySetSurface("Brush.Background.TabBar", surfaces.TabBar);
        }

        var tokenOverrides = isLight ? theme.Tokens?.Light : theme.Tokens?.Dark;
        if (tokenOverrides is not null)
        {
            foreach (var (key, hex) in tokenOverrides)
            {
                if (ThemeSerializer.AllowedTokenKeys.Contains(key) &&
                    ThemeSerializer.TryParseArgb(hex, out var argb))
                {
                    SetBrush(key, argb);
                }
            }
        }

        if (theme.Metrics is { } metrics)
        {
            if (metrics.RadiusControl.HasValue)
            {
                var r = new CornerRadius(metrics.RadiusControl.Value);
                dict["Radius.Control"]               = r;
                dict["ButtonCornerRadius"]           = r;
                dict["TextBoxDefaultCornerRadius"]   = r;
                dict["ComboBoxSelectorCornerRadius"] = r;
                dict["NumericUpDownCornerRadius"]    = r;
            }

            if (metrics.RadiusLarge.HasValue)
            {
                dict["Radius.Large"] = new CornerRadius(metrics.RadiusLarge.Value);
            }

            if (metrics.ControlHeight.HasValue)
            {
                dict["Control.Standard"] = metrics.ControlHeight.Value;
            }
        }

        return dict;
    }

    private void SavePreference() =>
        WritePreference(_preferencePath, Theme == ApplicationTheme.Dark ? "dark" : "light", "UI theme preference");

    private void SavePresetPreference() =>
        WritePreference(_presetPreferencePath, ActiveTheme.Id, "UI theme preset preference");

    private static void WritePreference(string? path, string value, string label)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            LegacyApplicationDataMigration.WriteAtomic(path, value, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"{label} could not be saved: {exception.Message}");
        }
    }
}

public readonly record struct DerivedThemePalette(
    ArgbColor Surface,
    ArgbColor AccentDefault,
    ArgbColor AccentHover,
    ArgbColor AccentPressed,
    ArgbColor AccentSoft,
    ArgbColor AccentSoftHover,
    ArgbColor AccentForeground);
