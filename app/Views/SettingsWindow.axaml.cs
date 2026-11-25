using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels;

namespace Parergon.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
        : this(null, null)
    {
    }

    public SettingsWindow(
        ILocalizationService? localizationService = null,
        IThemeService? themeService = null,
        SettingsSection initialSection = SettingsSection.Theme)
    {
        InitializeComponent();
        var viewModel = new SettingsViewModel(localizationService, themeService, initialSection);
        DataContext = viewModel;
        Closed      += (_, _) => viewModel.Dispose();
    }

    public SettingsViewModel ViewModel => (SettingsViewModel)DataContext!;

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

    private void OnTitlePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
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
                new FilePickerFileType(ViewModel.ImportFileTypeLabel)
                {
                    Patterns = ["*.json"],
                }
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
                new FilePickerFileType(ViewModel.ImportFileTypeLabel)
                {
                    Patterns = ["*.json"],
                }
            ],
        });

        var path = file?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
        {
            ViewModel.ExportActiveThemeToFile(path);
        }
    }
}
