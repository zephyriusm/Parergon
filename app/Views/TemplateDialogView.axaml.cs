using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Watermark.App.ViewModels;

namespace Watermark.App.Views;

public partial class TemplateDialogView : UserControl {
    private TopLevel? _topLevel;
    private IInputElement? _returnFocus;

    public TemplateDialogView() {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        _topLevel?.AddHandler(InputElement.GotFocusEvent, OnWindowGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) {
        _topLevel?.RemoveHandler(InputElement.GotFocusEvent, OnWindowGotFocus);
        _topLevel = null;
        _returnFocus = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnWindowGotFocus(object? sender, FocusChangedEventArgs e) {
        // Remember focus before the modal layer disables the underlying UI.
        if (!IsVisible && e.Source is IInputElement input) {
            _returnFocus = input;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change) {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && IsVisible) {
            Dispatcher.UIThread.Post(() => {
                if (!IsVisible || DataContext is not TemplateBrowserViewModel browser) {
                    return;
                }
                if (browser.IsNameInputVisible) {
                    TemplateNameInput.Focus();
                    TemplateNameInput.SelectAll();
                }
                else {
                    CancelButton.Focus();
                }
            }, DispatcherPriority.Input);
        }
        else if (change.Property == IsVisibleProperty) {
            var returnFocus = _returnFocus;
            Dispatcher.UIThread.Post(() => {
                if (!IsVisible && _topLevel is not null
                    && returnFocus?.Focus() != true) {
                    _topLevel.FocusManager?.FindFirstFocusableElement()?.Focus();
                }
            }, DispatcherPriority.Input);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.Key == Key.Escape
            && DataContext is TemplateBrowserViewModel browser
            && browser.CancelCommand.CanExecute(null)) {
            browser.CancelCommand.Execute(null);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
}
