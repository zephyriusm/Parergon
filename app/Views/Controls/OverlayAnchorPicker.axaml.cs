using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Parergon.App.ViewModels.Gallery;

namespace Parergon.App.Views.Controls;

public partial class OverlayAnchorPicker : UserControl
{
    public OverlayAnchorPicker() => InitializeComponent();

    private void OnFlyoutOpening(object? sender, EventArgs e)
    {
        if (DataContext is GalleryFieldEditorViewModel editor)
        {
            AnchorPickerHint.Text = editor.SelectedAnchorLabel;
        }
    }

    private void OnAnchorCellClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: GalleryAnchorOption option }
            || DataContext is not GalleryFieldEditorViewModel editor)
        {
            return;
        }

        editor.SelectAnchor(option);
        AnchorPickerHint.Text = editor.SelectedAnchorLabel;
        AnchorPickerButton.Flyout?.Hide();
    }

    private void OnAnchorCellPointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is Button { DataContext: GalleryAnchorOption option })
        {
            AnchorPickerHint.Text = option.Label;
        }
    }

    private void OnAnchorCellPointerExited(object? sender, PointerEventArgs e)
    {
        if (DataContext is GalleryFieldEditorViewModel editor)
        {
            AnchorPickerHint.Text = editor.SelectedAnchorLabel;
        }
    }
}
