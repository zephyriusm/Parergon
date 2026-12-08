using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Controls;

namespace Parergon.App.Views.Studio;

public partial class StudioView : UserControl
{
    private StudioWorkspaceViewModel? _workspace;
    private IInputElement?            _returnFocus;
    private TopLevel?                 _attachedTopLevel;
    private Control?                  _highlightedErrorControl;
    private object?                   _previousErrorControlToolTip;
    private bool                      _hasSavedErrorToolTip;
    private long                      _focusRequest;

    public StudioView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        InitializeOutline();
        // Leaving a text field publishes what was typed and ends that undo step.
        AddHandler(LostFocusEvent, (_, e) =>
        {
            if (e.Source is TextBox input && !ReferenceEquals(input, StudioToolbarTitleInput))
            {
                _workspace?.CompleteTyping();
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None
                                   && e.Source is TextBox { AcceptsReturn: false } input &&
                                   !ReferenceEquals(input, StudioToolbarTitleInput))
            {
                _workspace?.CompleteTyping();
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachTopLevelScaling();
        OnDataContextChanged(this, EventArgs.Empty);
        ReportPreviewViewportMetrics();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachTopLevelScaling();
        DetachWorkspace();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        CancelToolbarTitleEdit();
        DetachWorkspace();
        _workspace = DataContext as StudioWorkspaceViewModel;
        if (_workspace is not null)
        {
            _workspace.PropertyChanged     += OnWorkspacePropertyChanged;
            _workspace.ErrorFocusRequested += OnErrorFocusRequested;
            _workspace.NameFocusRequested  += OnNameFocusRequested;
            ReportPreviewViewportMetrics();
            ScheduleErrorHighlightSync();
        }

        BindOutline(_workspace);
        InitializeWhenVisible();
    }

    private void AttachTopLevelScaling()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (ReferenceEquals(_attachedTopLevel, topLevel))
        {
            return;
        }

        DetachTopLevelScaling();
        _attachedTopLevel = topLevel;
        if (_attachedTopLevel is not null)
        {
            _attachedTopLevel.ScalingChanged += OnTopLevelScalingChanged;
        }
    }

    private void DetachTopLevelScaling()
    {
        if (_attachedTopLevel is not null)
        {
            _attachedTopLevel.ScalingChanged -= OnTopLevelScalingChanged;
            _attachedTopLevel                 = null;
        }
    }

    private void OnTopLevelScalingChanged(object? sender, EventArgs e)
    {
        ReportPreviewViewportMetrics();
        UpdatePreviewHighlights();
    }

    private void ReportPreviewViewportMetrics()
    {
        if (_workspace is null)
        {
            return;
        }

        var areaBounds = StudioPreviewArea.Bounds.Size;
        if (areaBounds.Width <= 0d || areaBounds.Height <= 0d)
        {
            return;
        }

        var margin = StudioPreviewImage.Margin;
        var slotW  = Math.Max(1d, areaBounds.Width - margin.Left - margin.Right);
        var slotH  = Math.Max(1d, areaBounds.Height - margin.Top - margin.Bottom);
        var scale  = _attachedTopLevel?.RenderScaling ?? TopLevel.GetTopLevel(this)?.RenderScaling ?? 1d;
        _workspace.UpdatePreviewViewportMetrics(new Size(slotW, slotH), scale);
    }

    private void DetachWorkspace()
    {
        _focusRequest++;
        ClearHighlightedErrorControl();
        if (_workspace is not null)
        {
            _workspace.PropertyChanged     -= OnWorkspacePropertyChanged;
            _workspace.ErrorFocusRequested -= OnErrorFocusRequested;
            _workspace.NameFocusRequested  -= OnNameFocusRequested;
        }

        _workspace   = null;
        _returnFocus = null;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty)
        {
            InitializeWhenVisible();
        }
    }

    private void InitializeWhenVisible()
    {
        if (!IsVisible || _workspace is null || TopLevel.GetTopLevel(this) is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(async () =>
        {
            if (IsVisible && _workspace is { } workspace)
            {
                await workspace.InitializeAsync();
            }
        }, DispatcherPriority.Loaded);
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StudioWorkspaceViewModel.ActiveDraft) ||
            e.PropertyName == nameof(StudioWorkspaceViewModel.HasDraft))
        {
            CancelToolbarTitleEdit();
        }

        if (e.PropertyName == nameof(StudioWorkspaceViewModel.SelectedNode) && _workspace?.SelectedNode is not null)
        {
            StudioTemplateDetails.IsExpanded = false;
        }

        if (e.PropertyName is nameof(StudioWorkspaceViewModel.ErrorControlName)
            or nameof(StudioWorkspaceViewModel.ErrorMessage)
            or nameof(StudioWorkspaceViewModel.SelectedNode)
            or nameof(StudioWorkspaceViewModel.IsCanvasSelected)
            or nameof(StudioWorkspaceViewModel.ActiveDraft))
        {
            ScheduleErrorHighlightSync();
        }

        if (e.PropertyName != nameof(StudioWorkspaceViewModel.IsModalOpen))
        {
            return;
        }

        if (_workspace?.IsModalOpen == true)
        {
            _returnFocus = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            Dispatcher.UIThread.Post(() =>
            {
                if (_workspace?.IsNamingDialogOpen == true)
                {
                    StudioSaveNameInput.Focus();
                    StudioSaveNameInput.SelectAll();
                }
                else if (_workspace?.IsModalOpen == true)
                {
                    StudioCancelDialogButton.Focus();
                }
            }, DispatcherPriority.Input);
        }
        else
        {
            var returnFocus = _returnFocus;
            _returnFocus = null;
            Dispatcher.UIThread.Post(() => returnFocus?.Focus(), DispatcherPriority.Input);
        }
    }

    /// <summary>在 Studio 壳层及各子面板的独立 NameScope 中按名称查找控件。</summary>
    internal T? FindStudioControl<T>(string name) where T : Control =>
        this.FindControl<T>(name)
        ?? StudioOutlinePane.FindControl<T>(name)
        ?? StudioCanvasInspector.FindControl<T>(name)
        ?? StudioObjectInspector.FindControl<T>(name);

    private void ScheduleErrorHighlightSync() =>
        Dispatcher.UIThread.Post(SyncErrorControlHighlight, DispatcherPriority.Loaded);

    private void SyncErrorControlHighlight()
    {
        var targetName = _workspace?.ErrorControlName;
        var errorTip   = _workspace?.ErrorMessage;
        var target     = !string.IsNullOrWhiteSpace(targetName) ? FindStudioControl<Control>(targetName) : null;

        if (!ReferenceEquals(_highlightedErrorControl, target))
        {
            ClearHighlightedErrorControl();
            if (target is not null)
            {
                _previousErrorControlToolTip = ToolTip.GetTip(target);
                _hasSavedErrorToolTip        = true;
                target.Classes.Set("studio-invalid", true);
                _highlightedErrorControl = target;
            }
        }

        if (_highlightedErrorControl is not null && !string.IsNullOrWhiteSpace(errorTip))
        {
            ToolTip.SetTip(_highlightedErrorControl, errorTip);
        }
    }

    private void ClearHighlightedErrorControl()
    {
        if (_highlightedErrorControl is not { } previous)
        {
            return;
        }

        previous.Classes.Set("studio-invalid", false);
        if (_hasSavedErrorToolTip)
        {
            ToolTip.SetTip(previous, _previousErrorControlToolTip);
        }

        _highlightedErrorControl     = null;
        _previousErrorControlToolTip = null;
        _hasSavedErrorToolTip        = false;
    }

    /// <summary>A new object's name box takes the focus, so its name can be typed straight away.</summary>
    private void OnNameFocusRequested()
    {
        var request = ++_focusRequest;
        Dispatcher.UIThread.Post(() =>
        {
            if (request != _focusRequest || FindStudioControl<TextBox>("StudioNodeNameInput") is not
                    { IsEffectivelyVisible: true } input)
            {
                return;
            }

            input.BringIntoView();
            input.Focus();
            input.SelectAll();
        }, DispatcherPriority.Loaded);
    }

    private void OnStarterChosen(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        StudioNewButton.Flyout?.Hide();

    private void OnToolbarTitleClick(object? sender, RoutedEventArgs e)
    {
        if (_workspace is not { HasDraft: true } workspace)
        {
            return;
        }

        StudioToolbarTitleInput.Text       = workspace.DraftDisplayName;
        StudioToolbarTitleButton.IsVisible = false;
        StudioToolbarTitleInput.IsVisible  = true;
        StudioToolbarTitleInput.Focus();
        StudioToolbarTitleInput.SelectAll();
    }

    private void OnToolbarTitleKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitToolbarTitleEdit();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelToolbarTitleEdit();
            e.Handled = true;
        }
    }

    private void OnToolbarTitleLostFocus(object? sender, RoutedEventArgs e) => CommitToolbarTitleEdit();

    private void CommitToolbarTitleEdit()
    {
        if (!StudioToolbarTitleInput.IsVisible)
        {
            return;
        }

        var next = StudioToolbarTitleInput.Text?.Trim() ?? "";
        StudioToolbarTitleInput.IsVisible  = false;
        StudioToolbarTitleButton.IsVisible = true;
        if (_workspace is not { HasDraft: true } workspace || next.Length == 0 || next == workspace.DraftDisplayName)
        {
            return;
        }

        workspace.MetadataName = next;
        workspace.CompleteTyping();
    }

    private void CancelToolbarTitleEdit()
    {
        if (!StudioToolbarTitleInput.IsVisible)
        {
            return;
        }

        StudioToolbarTitleInput.IsVisible  = false;
        StudioToolbarTitleButton.IsVisible = true;
    }

    private void OnNamingDialogInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _workspace?.IsNamingDialogOpen != true)
        {
            return;
        }

        if (_workspace.ConfirmNameCommand.CanExecute(null))
        {
            _workspace.ConfirmNameCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnErrorFocusRequested(string controlName)
    {
        var workspace = _workspace;
        var draft     = workspace?.ActiveDraft;
        var inputs    = draft?.InputBuffers;
        var revision  = draft?.EditRevision;
        var request   = ++_focusRequest;
        var message   = workspace?.ErrorMessage;

        bool IsCurrent() => request == _focusRequest && ReferenceEquals(_workspace, workspace)
                                                     && ReferenceEquals(workspace?.ActiveDraft, draft) &&
                                                     draft is { IsClosed: false }
                                                     && ReferenceEquals(draft.InputBuffers, inputs) &&
                                                     draft.EditRevision == revision
                                                     && workspace!.CanLocateError && workspace.ErrorMessage == message;

        Dispatcher.UIThread.Post(() =>
        {
            if (!IsCurrent() || FindStudioControl<Control>(controlName) is not { } control)
            {
                return;
            }

            foreach (var expander in control.GetLogicalAncestors().OfType<Expander>())
            {
                expander.SetCurrentValue(Expander.IsExpandedProperty, true);
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (!IsCurrent() || !control.IsEffectivelyVisible)
                {
                    return;
                }

                control.BringIntoView();
                control.Focus();
                if (control is TextBox input)
                {
                    input.SelectAll();
                }
                else if (control is SizeModeEditor sizeEditor)
                {
                    sizeEditor.FocusValueInput();
                }
                else if (control is ColorModeEditor colorEditor && colorEditor.HexInput.IsEffectivelyVisible)
                {
                    colorEditor.HexInput.Focus();
                    colorEditor.HexInput.SelectAll();
                }
                else if (control is ColorField colorField && colorField.HexInput.IsEffectivelyVisible)
                {
                    colorField.HexInput.Focus();
                    colorField.HexInput.SelectAll();
                }
                else if (control is SliderValueEditor sliderEditor)
                {
                    sliderEditor.BeginEdit();
                }
                else if (control is UnitNumberField unitField)
                {
                    unitField.FocusValueInput();
                }
            }, DispatcherPriority.Loaded);
        }, DispatcherPriority.Loaded);
    }

    private void OnSamplePhotoFlyoutOpening(object? sender, EventArgs e)
    {
        // CompositeDropdownFlyoutPresenterTheme 两侧 BorderThickness=1 + Padding=4 共占 10px，扣除后与按钮外沿等宽对齐。
        var buttonWidth = StudioSamplePhotoButton.Bounds.Width;
        if (buttonWidth > 12d)
        {
            StudioSamplePhotoMenuPanel.Width = Math.Max(80d, buttonWidth - 10d);
        }
    }

    private void OnSamplePhotoMenuActionClick(object? sender, RoutedEventArgs e) =>
        StudioSamplePhotoButton.Flyout?.Hide();

    private async void OnChoosePreviewPhotoClick(object? sender, RoutedEventArgs e)
    {
        StudioSamplePhotoButton.Flyout?.Hide();
        if (_workspace is not { CanChoosePreviewPhoto: true } workspace
            || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        try
        {
            var selected = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                AllowMultiple  = false,
                FileTypeFilter = [new FilePickerFileType("JPEG / PNG") { Patterns = ["*.jpg", "*.jpeg", "*.png"] }],
            });
            if (selected.Count == 0)
            {
                return;
            }

            var path = selected[0].TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path))
            {
                workspace.ReportPreviewSelectionFailure("The selected photo must have a local file path.");
                return;
            }

            await workspace.SetPreviewPhotoAsync(path);
        }
        catch (Exception exception)
        {
            workspace.ReportPreviewSelectionFailure(exception.Message);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_workspace is null)
        {
            base.OnKeyDown(e);
            return;
        }

        IRelayCommand? command = null;
        if (e.Key == Key.Escape && _workspace.IsModalOpen)
        {
            command = _workspace.CancelDialogCommand;
        }
        else if (!_workspace.IsModalOpen && (e.KeyModifiers & KeyModifiers.Control) != 0)
        {
            var isHistoryKey = e.Key is Key.Z or Key.Y;
            if (isHistoryKey && (_workspace.HasPendingInputs
                                 || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox))
            {
                base.OnKeyDown(e);
                return;
            }

            command = e.Key switch
            {
                Key.Z when (e.KeyModifiers & KeyModifiers.Shift) != 0 => _workspace.RedoCommand,
                Key.Z => _workspace.UndoCommand,
                Key.Y => _workspace.RedoCommand,
                Key.S when (e.KeyModifiers & KeyModifiers.Shift) != 0 => _workspace.SaveAsCommand,
                Key.S => _workspace.SaveCommand,
                Key.N => _workspace.NewCommand,
                Key.OemSemicolon => _workspace.TogglePreviewGuidesCommand,
                _ => null,
            };
        }

        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }
}
