using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Settings;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Shell;

namespace Parergon.App.Views.Settings;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
        : this(null, null)
    {
    }

    public SettingsWindow(
        ILocalizationService? localizationService = null,
        IThemeService? themeService = null,
        SettingsSection initialSection = SettingsSection.Theme,
        ApplicationConfigurationService? configuration = null,
        IDiagnosticReporter? diagnostics = null,
        ApplicationLogService? logService = null,
        UpdatesViewModel? updates = null)
    {
        InitializeComponent();
        var viewModel = new SettingsViewModel(
            localizationService,
            themeService,
            initialSection,
            configuration,
            diagnostics,
            logService,
            updates);
        DataContext =  viewModel;
        Closed      += (_, _) => viewModel.Dispose();
    }

    public SettingsViewModel ViewModel => (SettingsViewModel)DataContext!;

    /// <summary>供自动化测试拦截并断言“打开日志目录”请求的覆写委托。</summary>
    internal Action<string>? OpenFolderOverride
    {
        get;
        set;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private void OnViewUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.Updates is not { HasUpdateAvailable: true } updates)
        {
            return;
        }

        updates.OpenUpdateDialogCommand.Execute(null);
        if (Owner is MainWindow owner)
        {
            Close();
            owner.Activate();
        }
    }

    private void OnTitlePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnAboutVersionPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            ViewModel.RegisterVersionTap();
            e.Handled = true;
        }
    }

    private async void OnOpenLogFolderClick(object? sender, RoutedEventArgs e)
    {
        var folder = ViewModel.LogDirectoryPath;
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(folder);
            if (OpenFolderOverride is { } overrideHandler)
            {
                overrideHandler(folder);
                return;
            }

            if (Launcher is { } launcher
                && await launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder)))
            {
                return;
            }

            Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
        }
        catch
        {
            // 外部文件管理器启动失败时静默降级，不影响设置界面交互。
        }
    }

    private async void OnImportThemeClick(object? sender, RoutedEventArgs e)
    {
        if (StorageProvider is not { CanOpen: true } provider)
        {
            return;
        }

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            Title         = ViewModel.ImportFileTypeLabel,
            FileTypeFilter =
            [
                new FilePickerFileType(ViewModel.ImportFileTypeLabel) { Patterns = ["*.json"], }
            ],
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
        {
            ViewModel.ImportThemeFromFile(path);
        }
    }

    private async void OnExportThemeClick(object? sender, RoutedEventArgs e)
    {
        if (StorageProvider is not { CanSave: true } provider)
        {
            return;
        }

        var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title             = ViewModel.ImportFileTypeLabel,
            SuggestedFileName = ViewModel.SuggestedExportFileName,
            DefaultExtension  = "json",
            FileTypeChoices =
            [
                new FilePickerFileType(ViewModel.ImportFileTypeLabel) { Patterns = ["*.json"], }
            ],
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
        {
            ViewModel.ExportActiveThemeToFile(path);
        }
    }
}
