using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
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

    private void OnTextSeparatorClick(object? sender, RoutedEventArgs e) {
        if (sender is not ToggleButton { DataContext: GalleryTextSeparatorOption option } button || DataContext is not GalleryFieldEditorViewModel editor) return;
        editor.SelectedTextSeparator = option;
        button.IsChecked = option.IsSelected;
    }

    /// <summary>The field list stays open, so several fields can be checked in a row.</summary>
    private void OnChoiceClick(object? sender, RoutedEventArgs e) {
        if (sender is ToggleButton { DataContext: GalleryChoiceOption option } button && DataContext is GalleryFieldEditorViewModel editor) {
            editor.SelectChoice(option);
            button.SetCurrentValue(ToggleButton.IsCheckedProperty, option.IsSelected);
        }
    }

    private void OnChipFieldClick(object? sender, RoutedEventArgs e) {
        if (sender is Button { DataContext: GalleryTextFieldOption option } && DataContext is GalleryFieldEditorViewModel editor) editor.ToggleChipField(option.Field);
    }

    private void OnChipLiteralClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not GalleryFieldEditorViewModel editor || editor.AddLiteralChip() is not { } chip) return;
        GalleryTextChipAdd.Flyout?.Hide();
        // Type straight into the new custom-text chip.
        Dispatcher.UIThread.Post(() => {
            var index = editor.TextChips.IndexOf(chip);
            if (GalleryTextChips.ContainerFromIndex(index) is { } container) container.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void OnChipRemoveClick(object? sender, RoutedEventArgs e) {
        if (sender is Button { DataContext: GalleryTextChip chip } && DataContext is GalleryFieldEditorViewModel editor) editor.RemoveChip(chip);
        e.Handled = true;
    }

    /// <summary>A click on the empty part of the box opens the field list, like a drop-down.</summary>
    private void OnChipBoxReleased(object? sender, PointerReleasedEventArgs e) {
        if (e.Handled || e.InitialPressMouseButton != MouseButton.Left || DataContext is not GalleryFieldEditorViewModel { IsEditable: true }) return;
        if (e.Source is Visual source && source.GetSelfAndVisualAncestors().Any(visual => visual is Border border && border.Classes.Contains("gallery-chip"))) return;
        GalleryTextChipAdd.Flyout?.ShowAt(GalleryTextChipAdd);
    }

    // Dragging a chip onto another moves it to that place; the move happens on release.
    private GalleryTextChip? _dragChip;
    private Point _dragStart;
    private bool _dragging;

    private void OnChipPointerPressed(object? sender, PointerPressedEventArgs e) {
        if (sender is not Border { DataContext: GalleryTextChip chip } border || !e.GetCurrentPoint(border).Properties.IsLeftButtonPressed
            || DataContext is not GalleryFieldEditorViewModel { IsEditable: true } || e.Source is Visual source && source.FindAncestorOfType<TextBox>(includeSelf: true) is not null) return;
        _dragChip = chip;
        _dragStart = e.GetPosition(GalleryTextChips);
        _dragging = false;
        e.Pointer.Capture(border);
        e.Handled = true;
    }

    private void OnChipPointerMoved(object? sender, PointerEventArgs e) {
        if (_dragChip is null || sender is not Border border) return;
        var point = e.GetPosition(GalleryTextChips);
        if (!_dragging && Math.Abs(point.X - _dragStart.X) + Math.Abs(point.Y - _dragStart.Y) < 4) return;
        _dragging = true;
        border.Opacity = 0.5;
    }

    private void OnChipPointerReleased(object? sender, PointerReleasedEventArgs e) {
        if (_dragChip is not { } chip || sender is not Border border) return;
        var dragging = _dragging;
        EndChipDrag(border);
        e.Pointer.Capture(null);
        e.Handled = true;
        if (!dragging || DataContext is not GalleryFieldEditorViewModel editor) return;
        var point = e.GetPosition(GalleryTextChips);
        for (var index = 0; index < editor.TextChips.Count; index++) {
            if (GalleryTextChips.ContainerFromIndex(index) is not { } container) continue;
            var origin = container.TranslatePoint(new Point(0, 0), GalleryTextChips) ?? default;
            if (new Rect(origin, container.Bounds.Size).Contains(point)) { editor.MoveChip(chip, index); return; }
        }
    }

    private void OnChipCaptureLost(object? sender, PointerCaptureLostEventArgs e) {
        if (sender is Border border) EndChipDrag(border);
    }

    private void EndChipDrag(Border border) {
        border.Opacity = 1;
        _dragChip = null;
        _dragging = false;
    }

    private void OnModeSelectionChanged(object? sender, SelectionChangedEventArgs e) {
        if (sender is not ComboBox selector || selector.DataContext is not GalleryFieldEditorViewModel editor
            || selector.SelectedItem is not GalleryFieldOption option) return;
        var generation = _bindingGeneration;
        // ItemsSource and SelectedItem can update separately while the view is rebound.
        // Only the final selection belonging to the current field may write its buffer.
        Dispatcher.UIThread.Post(() => {
            if (generation != _bindingGeneration || !ReferenceEquals(DataContext, editor)
                || !ReferenceEquals(selector.DataContext, editor) || !ReferenceEquals(selector.SelectedItem, option)
                || !editor.IsEditable || !selector.IsVisible || !selector.IsEffectivelyEnabled) return;
            if (editor.ShowModeSelector && editor.SelectedMode.Value != option.Value) {
                editor.SelectedMode = option;
            }
        }, DispatcherPriority.Loaded);
    }
}
