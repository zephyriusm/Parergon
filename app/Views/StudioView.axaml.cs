using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.ViewModels;

namespace Parergon.App.Views;

public partial class StudioView : UserControl {
    private StudioWorkspaceViewModel? _workspace;
    private IInputElement? _returnFocus;

    public StudioView() {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) {
        base.OnAttachedToVisualTree(e);
        OnDataContextChanged(this, EventArgs.Empty);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) {
        DetachWorkspace();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnDataContextChanged(object? sender, EventArgs e) {
        DetachWorkspace();
        _workspace = DataContext as StudioWorkspaceViewModel;
        if (_workspace is not null) _workspace.PropertyChanged += OnWorkspacePropertyChanged;
        InitializeWhenVisible();
    }

    private void DetachWorkspace() {
        if (_workspace is not null) _workspace.PropertyChanged -= OnWorkspacePropertyChanged;
        _workspace = null;
        _returnFocus = null;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change) {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty) InitializeWhenVisible();
    }

    private void InitializeWhenVisible() {
        if (!IsVisible || _workspace is null || TopLevel.GetTopLevel(this) is null) return;
        Dispatcher.UIThread.Post(async () => {
            if (IsVisible && _workspace is { } workspace) await workspace.InitializeAsync();
        }, DispatcherPriority.Loaded);
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName != nameof(StudioWorkspaceViewModel.IsModalOpen)) return;
        if (_workspace?.IsModalOpen == true) {
            _returnFocus = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            Dispatcher.UIThread.Post(() => {
                if (_workspace?.IsNamingDialogOpen == true) {
                    StudioSaveNameInput.Focus();
                    StudioSaveNameInput.SelectAll();
                } else if (_workspace?.IsModalOpen == true) {
                    StudioCancelDialogButton.Focus();
                }
            }, DispatcherPriority.Input);
        } else {
            var returnFocus = _returnFocus;
            _returnFocus = null;
            Dispatcher.UIThread.Post(() => returnFocus?.Focus(), DispatcherPriority.Input);
        }
    }

    private async void OnChoosePreviewPhotoClick(object? sender, RoutedEventArgs e) {
        if (_workspace is not { CanChoosePreviewPhoto: true } workspace
            || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        try {
            var selected = await storage.OpenFilePickerAsync(new FilePickerOpenOptions {
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("JPEG / PNG") { Patterns = ["*.jpg", "*.jpeg", "*.png"] }],
            });
            if (selected.Count == 0) return;
            var path = selected[0].TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path)) {
                workspace.ReportPreviewSelectionFailure("The selected photo must have a local file path.");
                return;
            }
            await workspace.SetPreviewPhotoAsync(path);
        } catch (Exception exception) {
            workspace.ReportPreviewSelectionFailure(exception.Message);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        if (_workspace is null) {
            base.OnKeyDown(e);
            return;
        }
        IRelayCommand? command = null;
        if (e.Key == Key.Escape && _workspace.IsModalOpen) {
            command = _workspace.CancelDialogCommand;
        } else if (!_workspace.IsModalOpen && (e.KeyModifiers & KeyModifiers.Control) != 0) {
            var isHistoryKey = e.Key is Key.Z or Key.Y;
            if (isHistoryKey && (_workspace.HasPendingInputs
                || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox)) {
                base.OnKeyDown(e);
                return;
            }
            command = e.Key switch {
                Key.Z when (e.KeyModifiers & KeyModifiers.Shift) != 0 => _workspace.RedoCommand,
                Key.Z => _workspace.UndoCommand,
                Key.Y => _workspace.RedoCommand,
                Key.S when (e.KeyModifiers & KeyModifiers.Shift) != 0 => _workspace.SaveAsCommand,
                Key.S => _workspace.SaveCommand,
                Key.N => _workspace.NewCommand,
                Key.Enter => _workspace.ApplyInputsCommand,
                _ => null,
            };
        }
        if (command?.CanExecute(null) == true) {
            command.Execute(null);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
}
