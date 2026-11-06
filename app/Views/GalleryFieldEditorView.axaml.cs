using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Parergon.App.ViewModels;

namespace Parergon.App.Views;

public partial class GalleryFieldEditorView : UserControl {
    private long _bindingGeneration;

    public GalleryFieldEditorView() {
        InitializeComponent();
        DataContextChanged += (_, _) => _bindingGeneration++;
        DetachedFromVisualTree += (_, _) => _bindingGeneration++;
    }

    private void OnLogoTileClick(object? sender, RoutedEventArgs e) {
        if (sender is not Button { DataContext: GalleryLogoOption option } || DataContext is not GalleryFieldEditorViewModel editor) return;
        if (option.HasChildren) {
            editor.BrowsedBrand = option;
            return;
        }
        editor.SelectedLogo = option;
        GalleryLogoPickerButton.Flyout?.Hide();
    }

    /// <summary>The picker always opens on the brand level, with the current brand highlighted.</summary>
    private void OnLogoFlyoutOpening(object? sender, EventArgs e) {
        if (DataContext is GalleryFieldEditorViewModel editor) editor.BrowsedBrand = null;
    }

    private void OnLogoBrandBackClick(object? sender, RoutedEventArgs e) {
        if (DataContext is GalleryFieldEditorViewModel editor) editor.BrowsedBrand = null;
    }

    private void OnSeparatorClick(object? sender, RoutedEventArgs e) {
        if (sender is not ToggleButton { DataContext: GallerySeparatorOption option } button || DataContext is not GalleryFieldEditorViewModel editor) return;
        editor.SelectedSeparator = option;
        // The toggle flips itself on click; the option's selection is the source of truth.
        button.IsChecked = option.IsSelected;
    }

    private void OnContentSelectionChanged(object? sender, SelectionChangedEventArgs e) => QueueSelection(sender, content: true);
    private void OnModeSelectionChanged(object? sender, SelectionChangedEventArgs e) => QueueSelection(sender, content: false);

    private void QueueSelection(object? sender, bool content) {
        if (sender is not ComboBox selector || selector.DataContext is not GalleryFieldEditorViewModel editor
            || selector.SelectedItem is not GalleryFieldOption option) return;
        var generation = _bindingGeneration;
        // ItemsSource and SelectedItem can update separately while the view is rebound.
        // Only the final selection belonging to the current field may write its buffer.
        Dispatcher.UIThread.Post(() => {
            if (generation != _bindingGeneration || !ReferenceEquals(DataContext, editor)
                || !ReferenceEquals(selector.DataContext, editor) || !ReferenceEquals(selector.SelectedItem, option)
                || !editor.IsEditable || !selector.IsVisible || !selector.IsEffectivelyEnabled) return;
            if (content) {
                if (editor.IsTextContent && editor.SelectedContentOption?.Value != option.Value) editor.SelectedContentOption = option;
            } else if (editor.ShowModeSelector && editor.SelectedMode.Value != option.Value) {
                editor.SelectedMode = option;
            }
        }, DispatcherPriority.Loaded);
    }
}
