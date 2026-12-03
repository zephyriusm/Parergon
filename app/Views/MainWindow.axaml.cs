using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Diagnostics;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels;

namespace Parergon.App.Views;

public partial class MainWindow : Window
{
    private readonly ILocalizationService _localizationService;
    private          WorkspaceViewModel?  _workspace;
    private          SettingsWindow?      _settingsWindow;
    private          IInputElement?       _returnFocus;
    private          long                 _copyFeedbackVersion;

    /// <summary>供自动化测试拦截并断言剪贴板写入内容的覆写委托。</summary>
    internal Func<string, Task>? ClipboardWriterOverride { get; set; }

    /// <summary>当前打开的独立设置窗口实例（供测试检查导航状态）。</summary>
    internal SettingsWindow? ActiveSettingsWindow => _settingsWindow;

    public MainWindow() : this(null)
    {
    }

    public MainWindow(ILocalizationService? localizationService = null)
    {
        _localizationService = localizationService ?? LocalizationService.English;
        InitializeComponent();
        GalleryWorkspaceView.SetLocalizationService(_localizationService);
        DataContextChanged += OnDataContextChanged;
        Opened             += OnOpened;
        Closing            += OnClosing;
        Closed             += OnClosed;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        DetachWorkspace();
        _workspace = DataContext as WorkspaceViewModel;
        if (_workspace is null)
        {
            return;
        }

        _workspace.CloseRequested          += OnCloseRequested;
        _workspace.PropertyChanged         += OnWorkspacePropertyChanged;
        _workspace.Gallery.PropertyChanged += OnGalleryPropertyChanged;
    }

    private void DetachWorkspace()
    {
        if (_workspace is null)
        {
            return;
        }

        _workspace.CloseRequested          -= OnCloseRequested;
        _workspace.PropertyChanged         -= OnWorkspacePropertyChanged;
        _workspace.Gallery.PropertyChanged -= OnGalleryPropertyChanged;
        _workspace                         =  null;
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(WorkspaceViewModel.IsCloseConfirmationOpen))
        {
            return;
        }

        if (_workspace?.IsCloseConfirmationOpen == true)
        {
            _returnFocus = FocusManager?.GetFocusedElement();
            Dispatcher.UIThread.Post(() =>
            {
                if (_workspace?.IsCloseConfirmationOpen == true)
                {
                    KeepWorkingButton.Focus();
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

    private void OnGalleryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GalleryWorkspaceViewModel.IsExportDialogOpen))
        {
            if (_workspace?.Gallery.IsExportDialogOpen == true)
            {
                _returnFocus ??= FocusManager?.GetFocusedElement();
                Dispatcher.UIThread.Post(() =>
                {
                    if (_workspace?.Gallery.IsExportDialogOpen == true)
                    {
                        var target = ExportDialogStartButton.IsEffectivelyEnabled
                            ? ExportDialogStartButton
                            : ExportDialogCancelButton;
                        target.Focus();
                    }
                }, DispatcherPriority.Input);
            }
            else if (_workspace?.IsModalOverlayOpen != true)
            {
                var returnFocus = _returnFocus;
                _returnFocus = null;
                Dispatcher.UIThread.Post(() => returnFocus?.Focus(), DispatcherPriority.Input);
            }

            return;
        }

        if (e.PropertyName != nameof(GalleryWorkspaceViewModel.IsImportErrorDialogOpen))
        {
            return;
        }

        if (_workspace?.Gallery.IsImportErrorDialogOpen == true
            && _workspace.IsCloseConfirmationOpen == false
            && _workspace.Gallery.IsExportDialogOpen == false)
        {
            _returnFocus ??= FocusManager?.GetFocusedElement();
            Dispatcher.UIThread.Post(() =>
            {
                if (_workspace?.Gallery.IsImportErrorDialogOpen == true
                    && _workspace.IsCloseConfirmationOpen == false
                    && _workspace.Gallery.IsExportDialogOpen == false)
                {
                    GalleryImportErrorDismissButton.Focus();
                }
            }, DispatcherPriority.Input);
        }
        else if (_workspace?.IsModalOverlayOpen != true)
        {
            var returnFocus = _returnFocus;
            _returnFocus = null;
            Dispatcher.UIThread.Post(() => returnFocus?.Focus(), DispatcherPriority.Input);
        }
    }

    private async void OnOpened(object? sender, EventArgs e) => await GalleryWorkspaceView.InitializeAsync();

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_workspace is not null && !_workspace.RequestClose())
        {
            e.Cancel = true;
        }
    }

    private void OnCloseRequested() => Close();

    private void OnClosed(object? sender, EventArgs e)
    {
        _settingsWindow?.Close();
        _settingsWindow = null;
        _workspace?.CompleteClose();
        DetachWorkspace();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_workspace?.IsCloseConfirmationOpen == true)
            {
                _workspace.CancelCloseCommand.Execute(null);
                e.Handled = true;
            }
            else if (_workspace?.Gallery.IsExportDialogOpen == true)
            {
                _workspace.Gallery.CancelExportDialogCommand.Execute(null);
                e.Handled = true;
            }
            else if (_workspace?.Gallery.IsImportErrorDialogOpen == true)
            {
                _workspace.Gallery.Session.DismissImportErrorDialogCommand.Execute(null);
                e.Handled = true;
            }
        }

        base.OnKeyDown(e);
    }

    private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_workspace?.CanSwitchWorkspace == false || e.Handled
                                                    || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        for (var visual = e.Source as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is Button or ToggleButton or CheckBox or ComboBox or TextBox or SelectableTextBlock
                or ListBoxItem or ScrollBar or Slider or SliderValueEditor or GridSplitter)
            {
                return;
            }
        }

        BeginMoveDrag(e);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object? sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnSettingsClick(object? sender, RoutedEventArgs e) =>
        OpenSettingsWindow(initialSection: null);

    private void OnDeveloperBadgeClick(object? sender, RoutedEventArgs e) =>
        OpenSettingsWindow(SettingsSection.General);

    private void OpenSettingsWindow(SettingsSection? initialSection)
    {
        if (_settingsWindow is not null)
        {
            if (initialSection is { } section)
            {
                _settingsWindow.ViewModel.SelectSection(section);
            }

            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(
            _localizationService,
            _workspace?.ThemeService,
            initialSection ?? SettingsSection.Theme,
            _workspace?.ConfigurationService,
            _workspace?.Diagnostics,
            _workspace?.LogService);
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            SettingsButton.Focus();
        };
        _settingsWindow.Show(this);
    }

    private async void OnCopyGalleryDiagnosticClick(object? sender, RoutedEventArgs e) =>
        await CopyDiagnosticAsync(_workspace?.Gallery.ActiveDiagnostic, GalleryCopyDiagnosticButton);

    private async void OnCopyStudioDiagnosticClick(object? sender, RoutedEventArgs e) =>
        await CopyDiagnosticAsync(_workspace?.Studio.ActiveDiagnostic, StudioCopyDiagnosticButton);

    private async void OnGalleryDiagnosticCardCopyRequested(object? sender, DiagnosticEntry entry) =>
        await CopyDiagnosticAsync(entry, GalleryCopyDiagnosticButton, (sender as DiagnosticDetailCardView)?.CopyButton);

    private async void OnStudioDiagnosticCardCopyRequested(object? sender, DiagnosticEntry entry) =>
        await CopyDiagnosticAsync(entry, StudioCopyDiagnosticButton, (sender as DiagnosticDetailCardView)?.CopyButton);

    private async Task CopyDiagnosticAsync(DiagnosticEntry? entry, params Control?[] feedbackButtons)
    {
        var text = entry?.ToClipboardText();
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        try
        {
            if (ClipboardWriterOverride is { } writer)
            {
                await writer(text);
            }
            else if (Clipboard is { } clipboard)
            {
                await clipboard.SetValueAsync(DataFormat.Text, text);
            }
            else
            {
                return;
            }
        }
        catch (Exception exception)
        {
            Trace.WriteLine($"Diagnostic clipboard copy failed: {exception}");
            return;
        }

        var version = ++_copyFeedbackVersion;
        foreach (var button in feedbackButtons)
        {
            button?.Classes.Set("copied", true);
        }

        try
        {
            await Task.Delay(1500);
        }
        catch (TaskCanceledException)
        {
            return;
        }

        if (version != _copyFeedbackVersion)
        {
            return;
        }

        foreach (var button in feedbackButtons)
        {
            button?.Classes.Set("copied", false);
        }
    }
}
