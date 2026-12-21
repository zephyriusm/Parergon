using Avalonia.Controls;
using Avalonia.Interactivity;
using Parergon.App.ViewModels.Gallery;

namespace Parergon.App.Views.Gallery;

public partial class GalleryCropPanelView : UserControl
{
    public GalleryCropPanelView()
    {
        InitializeComponent();
    }

    private void OnExitCropModeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is GalleryWorkspaceViewModel gallery)
        {
            gallery.SetCropMode(false);
        }
    }
}
