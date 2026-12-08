using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Diagnostics;
using Parergon.App.Services;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Settings;

public enum SettingsSection
{
    General,
    Theme,
    About
}

/// <summary>设置界面中的单条三色主题预设项。</summary>
public sealed class ThemePresetItemViewModel
{
    public ThemePresetItemViewModel(
        string id,
        string displayName,
        string description,
        string? badgeText,
        IBrush accentBrush,
        IBrush backgroundBrush,
        IBrush foregroundBrush,
        bool isSelected,
        bool isUserTheme,
        IRelayCommand<string> selectCommand,
        IRelayCommand<string> deleteCommand)
    {
        Id              = id;
        DisplayName     = displayName;
        Description     = description;
        BadgeText       = badgeText;
        AccentBrush     = accentBrush;
        BackgroundBrush = backgroundBrush;
        ForegroundBrush = foregroundBrush;
        IsSelected      = isSelected;
        IsUserTheme     = isUserTheme;
        SelectCommand   = selectCommand;
        DeleteCommand   = deleteCommand;
    }

    public string Id
    {
        get;
    }

    public string DisplayName
    {
        get;
    }

    public string Description
    {
        get;
    }

    public string? BadgeText
    {
        get;
    }

    public bool HasBadge => !string.IsNullOrEmpty(BadgeText);

    public IBrush AccentBrush
    {
        get;
    }

    public IBrush BackgroundBrush
    {
        get;
    }

    public IBrush ForegroundBrush
    {
        get;
    }

    public bool IsSelected
    {
        get;
    }

    public bool IsUserTheme
    {
        get;
    }

    public IRelayCommand<string> SelectCommand
    {
        get;
    }

    public IRelayCommand<string> DeleteCommand
    {
        get;
    }
}

/// <summary>独立设置窗口视图模型：统一管理通用（语言）、主题（外观、三色预设与导入导出）以及关于信息。</summary>
public sealed class SettingsViewModel : ViewModelBase, IDisposable
{
    public const int DeveloperModeTapThreshold = 5;

    private static readonly TimeSpan TapWindow = TimeSpan.FromMilliseconds(1500);

    private readonly ILocalizationService             _localization;
    private readonly IThemeService                    _themeService;
    private readonly ApplicationConfigurationService? _configuration;
    private readonly IDiagnosticReporter              _diagnostics;
    private readonly ApplicationLogService?           _logService;
    private          SettingsSection                  _activeSection;
    private          string                           _feedbackMessage = string.Empty;
    private          bool                             _isFeedbackError;
    private          int                              _versionTapCount;
    private          DateTimeOffset                   _lastVersionTapAt = DateTimeOffset.MinValue;
    private          bool                             _disposed;

    public SettingsViewModel(
        ILocalizationService? localization = null,
        IThemeService? themeService = null,
        SettingsSection initialSection = SettingsSection.Theme,
        ApplicationConfigurationService? configuration = null,
        IDiagnosticReporter? diagnostics = null,
        ApplicationLogService? logService = null,
        UpdatesViewModel? updates = null)
    {
        _localization  = localization ?? LocalizationService.English;
        _themeService  = themeService ?? ThemeService.CreateInMemory();
        _configuration = configuration;
        _diagnostics   = diagnostics ?? AppDiagnosticReporter.Shared;
        _logService    = logService;
        Updates        = updates;
        _activeSection = initialSection;

        SelectSectionCommand = new RelayCommand<SettingsSection>(SelectSection);
        ChangeLanguageCommand = new RelayCommand<string?>(culture =>
        {
            if (!string.IsNullOrWhiteSpace(culture))
            {
                _localization.SetCulture(culture);
            }
        });
        ChangeThemeCommand = new RelayCommand<ApplicationTheme>(mode => _themeService.SetTheme(mode));
        SelectThemeCommand = new RelayCommand<string>(id =>
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                ClearFeedback();
                _themeService.SetActiveTheme(id);
            }
        });
        DeleteThemeCommand = new RelayCommand<string>(id =>
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                ClearFeedback();
                _themeService.DeleteUserTheme(id);
            }
        });
        ResetThemeCommand = new RelayCommand(() =>
        {
            ClearFeedback();
            _themeService.ResetToDefault();
        });
        TapVersionCommand = new RelayCommand(RegisterVersionTap);

        _localization.CultureChanged           += OnLocalizationChanged;
        _themeService.ThemeChanged             += OnThemeChanged;
        _diagnostics.MinimumLogSeverityChanged += OnMinimumLogSeverityChanged;
        if (_configuration is not null)
        {
            _configuration.Changed += OnConfigurationChanged;
        }

        RefreshPresets();
    }

    public AboutViewModel About
    {
        get;
    } = new();

    public UpdatesViewModel? Updates
    {
        get;
    }

    public bool HasUpdates => Updates is not null;

    public ObservableCollection<ThemePresetItemViewModel> ThemePresets
    {
        get;
    } = [];

    public SettingsSection ActiveSection
    {
        get => _activeSection;
        private set
        {
            if (SetProperty(ref _activeSection, value))
            {
                OnPropertyChanged(nameof(IsGeneralSection));
                OnPropertyChanged(nameof(IsThemeSection));
                OnPropertyChanged(nameof(IsAboutSection));
            }
        }
    }

    public bool IsGeneralSection => ActiveSection == SettingsSection.General;
    public bool IsThemeSection   => ActiveSection == SettingsSection.Theme;
    public bool IsAboutSection   => ActiveSection == SettingsSection.About;

    public bool IsChineseLanguage => _localization.IsChinese;
    public bool IsEnglishLanguage => _localization.IsEnglish;

    public bool IsDarkTheme  => _themeService.Theme == ApplicationTheme.Dark;
    public bool IsLightTheme => _themeService.Theme == ApplicationTheme.Light;

    public string ActiveThemeId => _themeService.ActiveThemeId;

    public string ActiveThemeDisplayName => LocalizeThemeName(_themeService.ActiveTheme);

    public string ActiveThemeDescription => LocalizeThemeDescription(_themeService.ActiveTheme);

    /// <summary>当前外观模式的本地化名称（深色 / 浅色），供标题栏主题徽章分段显示。</summary>
    public string ActiveThemeModeName =>
        IsLightTheme ? _localization.Get("Theme_Light", "Light") : _localization.Get("Theme_Dark", "Dark");

    public string ActiveThemeBadge => $"{ActiveThemeDisplayName} · {ActiveThemeModeName}";

    private ThemeColorSet ActiveColorSet =>
        IsLightTheme ? _themeService.ActiveTheme.Light : _themeService.ActiveTheme.Dark;

    public string ActiveAccentHex     => ThemeSerializer.FormatOpaque(ActiveColorSet.Accent);
    public string ActiveBackgroundHex => ThemeSerializer.FormatOpaque(ActiveColorSet.Background);
    public string ActiveForegroundHex => ThemeSerializer.FormatOpaque(ActiveColorSet.Foreground);

    public IBrush ActiveAccentBrush     => ParseBrush(ActiveColorSet.Accent);
    public IBrush ActiveBackgroundBrush => ParseBrush(ActiveColorSet.Background);
    public IBrush ActiveForegroundBrush => ParseBrush(ActiveColorSet.Foreground);

    public string FeedbackMessage
    {
        get => _feedbackMessage;
        private set
        {
            if (SetProperty(ref _feedbackMessage, value))
            {
                OnPropertyChanged(nameof(HasFeedback));
            }
        }
    }

    public bool HasFeedback => !string.IsNullOrEmpty(FeedbackMessage);

    public bool IsFeedbackError
    {
        get => _isFeedbackError;
        private set => SetProperty(ref _isFeedbackError, value);
    }

    public IRelayCommand<SettingsSection> SelectSectionCommand
    {
        get;
    }

    public IRelayCommand<string?> ChangeLanguageCommand
    {
        get;
    }

    public IRelayCommand<ApplicationTheme> ChangeThemeCommand
    {
        get;
    }

    public IRelayCommand<string> SelectThemeCommand
    {
        get;
    }

    public IRelayCommand<string> DeleteThemeCommand
    {
        get;
    }

    public IRelayCommand ResetThemeCommand
    {
        get;
    }

    public IRelayCommand TapVersionCommand
    {
        get;
    }

    /// <summary>当前会话是否已启用 DEBUG 详细日志（仅当前运行会话有效，除非开启了持久化开发者模式）。</summary>
    public bool IsDebugLoggingEnabled
    {
        get => _diagnostics.IsDebugLoggingEnabled;
        set
        {
            if (_diagnostics.IsDebugLoggingEnabled == value)
            {
                return;
            }

            _diagnostics.SetDebugLoggingEnabled(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(ActiveLogLevelBadge));
        }
    }

    public string ActiveLogLevelBadge => IsDebugLoggingEnabled ? "Level: DEBUG" : "Level: INFO";

    public bool IsDeveloperMode => _configuration?.Configuration.Global.DeveloperMode == true;

    public string LogDirectoryPath => _logService?.LogDirectory ?? new ApplicationDataPaths().LogsDirectory;

    public string DisplayLogDirectorySummary =>
        _localization.Format(
            "Settings_LogDirectorySummary",
            DiagnosticLogFormatter.SanitizePaths(LogDirectoryPath));

    /// <summary>
    /// 在“关于”页连续快速点击版本号满 5 次时翻转持久化 <c>global.developerMode</c>，并同步当前会话日志级别。
    /// </summary>
    public void RegisterVersionTap() => RegisterVersionTap(DateTimeOffset.UtcNow);

    internal void RegisterVersionTap(DateTimeOffset nowUtc)
    {
        if (_configuration is null)
        {
            return;
        }

        if (nowUtc - _lastVersionTapAt > TapWindow)
        {
            _versionTapCount = 0;
        }

        _lastVersionTapAt = nowUtc;
        _versionTapCount++;
        if (_versionTapCount < DeveloperModeTapThreshold)
        {
            return;
        }

        _versionTapCount = 0;
        var next = !IsDeveloperMode;
        _configuration.SetDeveloperMode(next);
        _diagnostics.SetDebugLoggingEnabled(next, logChange: false);
        _diagnostics.ReportInfo(
            "App.DeveloperMode",
            $"Developer mode {(next ? "enabled" : "disabled")} via About version tap (MinLevel={_diagnostics.MinimumLogSeverity}).");
        OnPropertyChanged(nameof(IsDeveloperMode));
        OnPropertyChanged(nameof(IsDebugLoggingEnabled));
        OnPropertyChanged(nameof(ActiveLogLevelBadge));
    }

    public void SelectSection(SettingsSection section)
    {
        ActiveSection = section;
        ClearFeedback();
    }

    public bool ImportThemeFromFile(string filePath)
    {
        var result = _themeService.ImportThemeFromFile(filePath, activate: true);
        if (result.Success && result.Theme is not null)
        {
            IsFeedbackError = false;
            FeedbackMessage = _localization.Format("Settings_ThemeImportSuccess", result.Theme.Name);
            return true;
        }

        IsFeedbackError = true;
        FeedbackMessage = _localization.Format("Settings_ThemeImportFailed",
            result.ErrorMessage ?? "Invalid theme format.");
        return false;
    }

    public bool ExportActiveThemeToFile(string filePath)
    {
        try
        {
            _themeService.ExportThemeToFile(_themeService.ActiveThemeId, filePath);
            IsFeedbackError = false;
            FeedbackMessage = _localization.Format("Settings_ThemeExportSuccess", Path.GetFileName(filePath));
            return true;
        }
        catch (Exception exception)
        {
            IsFeedbackError = true;
            FeedbackMessage = _localization.Format("Settings_ThemeExportFailed", exception.Message);
            return false;
        }
    }

    public void ClearFeedback()
    {
        IsFeedbackError = false;
        FeedbackMessage = string.Empty;
    }

    public string SuggestedExportFileName
    {
        get
        {
            var id = _themeService.ActiveThemeId;
            var slug = id.StartsWith("builtin.", StringComparison.OrdinalIgnoreCase)
                ? "user." + id["builtin.".Length..] + "-custom"
                : id;
            return slug + ".parergon-theme.json";
        }
    }

    public string ImportFileTypeLabel => _localization.Get("Settings_ThemeImportFileType", "Parergon Theme JSON");

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed                              =  true;
        _localization.CultureChanged           -= OnLocalizationChanged;
        _themeService.ThemeChanged             -= OnThemeChanged;
        _diagnostics.MinimumLogSeverityChanged -= OnMinimumLogSeverityChanged;
        if (_configuration is not null)
        {
            _configuration.Changed -= OnConfigurationChanged;
        }
    }

    private void OnMinimumLogSeverityChanged(DiagnosticSeverity severity)
    {
        OnPropertyChanged(nameof(IsDebugLoggingEnabled));
        OnPropertyChanged(nameof(ActiveLogLevelBadge));
    }

    private void OnConfigurationChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsDeveloperMode));
    }

    private void OnLocalizationChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsChineseLanguage));
        OnPropertyChanged(nameof(IsEnglishLanguage));
        OnPropertyChanged(nameof(ActiveThemeDisplayName));
        OnPropertyChanged(nameof(ActiveThemeDescription));
        OnPropertyChanged(nameof(ActiveThemeModeName));
        OnPropertyChanged(nameof(ActiveThemeBadge));
        OnPropertyChanged(nameof(DisplayLogDirectorySummary));
        RefreshPresets();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(IsLightTheme));
        OnPropertyChanged(nameof(ActiveThemeId));
        OnPropertyChanged(nameof(ActiveThemeDisplayName));
        OnPropertyChanged(nameof(ActiveThemeDescription));
        OnPropertyChanged(nameof(ActiveThemeModeName));
        OnPropertyChanged(nameof(ActiveThemeBadge));
        OnPropertyChanged(nameof(ActiveAccentHex));
        OnPropertyChanged(nameof(ActiveBackgroundHex));
        OnPropertyChanged(nameof(ActiveForegroundHex));
        OnPropertyChanged(nameof(ActiveAccentBrush));
        OnPropertyChanged(nameof(ActiveBackgroundBrush));
        OnPropertyChanged(nameof(ActiveForegroundBrush));
        RefreshPresets();
    }

    private void RefreshPresets()
    {
        ThemePresets.Clear();
        foreach (var theme in _themeService.AvailableThemes)
        {
            var colors = IsLightTheme ? theme.Light : theme.Dark;

            var isDefault = string.Equals(theme.Id, BuiltInThemes.DefaultThemeId, StringComparison.Ordinal);
            var isUser    = theme.Source == ThemeSourceKind.User;
            string? badge = isDefault
                ? _localization.Get("Settings_ThemeDefaultBadge", "Default")
                : isUser
                    ? _localization.Get("Settings_ThemeCustomBadge", "Imported")
                    : null;

            ThemePresets.Add(new ThemePresetItemViewModel(
                id: theme.Id,
                displayName: LocalizeThemeName(theme),
                description: LocalizeThemeDescription(theme),
                badgeText: badge,
                accentBrush: ParseBrush(colors.Accent),
                backgroundBrush: ParseBrush(colors.Background),
                foregroundBrush: ParseBrush(colors.Foreground),
                isSelected: string.Equals(theme.Id, _themeService.ActiveThemeId, StringComparison.Ordinal),
                isUserTheme: isUser,
                selectCommand: SelectThemeCommand,
                deleteCommand: DeleteThemeCommand));
        }
    }

    private static IBrush ParseBrush(string hex) =>
        ThemeSerializer.TryParseArgb(hex, out var argb)
            ? new SolidColorBrush(Color.FromArgb(argb.Alpha, argb.Red, argb.Green, argb.Blue))
            : Brushes.Gray;

    private string LocalizeThemeName(ThemeDefinition theme) => theme.Id switch
    {
        BuiltInThemes.ClassicThemeId => _localization.Get("ThemePreset_Classic_Name", theme.Name),
        BuiltInThemes.ObsidianThemeId => _localization.Get("ThemePreset_Obsidian_Name", theme.Name),
        BuiltInThemes.AmberThemeId => _localization.Get("ThemePreset_Amber_Name", theme.Name),
        BuiltInThemes.SlateThemeId => _localization.Get("ThemePreset_Slate_Name", theme.Name),
        BuiltInThemes.CrimsonThemeId => _localization.Get("ThemePreset_Crimson_Name", theme.Name),
        _ => theme.Name,
    };

    private string LocalizeThemeDescription(ThemeDefinition theme) => theme.Id switch
    {
        BuiltInThemes.ClassicThemeId => _localization.Get("ThemePreset_Classic_Desc", theme.Description ?? ""),
        BuiltInThemes.ObsidianThemeId => _localization.Get("ThemePreset_Obsidian_Desc", theme.Description ?? ""),
        BuiltInThemes.AmberThemeId => _localization.Get("ThemePreset_Amber_Desc", theme.Description ?? ""),
        BuiltInThemes.SlateThemeId => _localization.Get("ThemePreset_Slate_Desc", theme.Description ?? ""),
        BuiltInThemes.CrimsonThemeId => _localization.Get("ThemePreset_Crimson_Desc", theme.Description ?? ""),
        _ => theme.Description ?? "",
    };
}
