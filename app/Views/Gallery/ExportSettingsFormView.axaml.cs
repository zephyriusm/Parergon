using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Parergon.App.ViewModels.Gallery;

namespace Parergon.App.Views.Gallery;

public partial class ExportSettingsFormView : UserControl
{
    public ExportSettingsFormView()
    {
        InitializeComponent();
    }

    /// <summary>Keeps RadioButton groups isolated when this form is mounted in both the inspector and modal.</summary>
    public string FormatGroupName
    {
        get;
    } = $"OutputFormat_{Guid.NewGuid():N}";

    private async void OnChooseOutputFolderClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not OutputEditorViewModel viewModel
            || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storageProvider)
        {
            return;
        }

        IStorageFolder? suggestedStartLocation = null;
        if (!string.IsNullOrWhiteSpace(viewModel.DestinationFolder) && Directory.Exists(viewModel.DestinationFolder))
        {
            try
            {
                suggestedStartLocation = await storageProvider.TryGetFolderFromPathAsync(viewModel.DestinationFolder);
            }
            catch
            {
                // Fall back to OS default picker start location when path lookup fails.
            }
        }

        var folders = await storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title                  = viewModel.FolderPickerTitle,
            AllowMultiple          = false,
            SuggestedStartLocation = suggestedStartLocation,
        });
        if (folders.Count == 0 || string.IsNullOrWhiteSpace(folders[0].Path.LocalPath))
        {
            return;
        }

        viewModel.DestinationFolder = folders[0].Path.LocalPath;
    }
}
