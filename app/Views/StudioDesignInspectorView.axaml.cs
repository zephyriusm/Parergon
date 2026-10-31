using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.ViewModels;

namespace Parergon.App.Views;

public partial class StudioDesignInspectorView : UserControl {
    private StudioDesignInspectorViewModel? _inspector;

    public StudioDesignInspectorView() {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) {
        base.OnAttachedToVisualTree(e);
        OnDataContextChanged(this, EventArgs.Empty);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) {
        if (_inspector is not null) _inspector.PropertyChanged -= OnInspectorChanged;
        _inspector = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnDataContextChanged(object? sender, EventArgs e) {
        if (_inspector is not null) _inspector.PropertyChanged -= OnInspectorChanged;
        _inspector = DataContext as StudioDesignInspectorViewModel;
        if (_inspector is not null) _inspector.PropertyChanged += OnInspectorChanged;
        RequestEditorFocus();
    }

    private void OnInspectorChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(StudioDesignInspectorViewModel.FocusedEditor)) RequestEditorFocus();
    }

    private void RequestEditorFocus() {
        if (_inspector?.FocusedEditor is not { } editor) return;
        foreach (var expander in this.GetLogicalAncestors().OfType<Expander>()) expander.IsExpanded = true;
        Dispatcher.UIThread.Post(() => {
            if (!ReferenceEquals(_inspector?.FocusedEditor, editor) || !IsEffectivelyVisible) return;
            UpdateLayout();
            var border = this.GetVisualDescendants().OfType<Border>()
                .FirstOrDefault(control => control.Classes.Contains("studio-property") && ReferenceEquals(control.DataContext, editor));
            if (border is null) return;
            border.BringIntoView();
            var input = border.GetVisualDescendants().OfType<InputElement>()
                .FirstOrDefault(control => control.IsVisible && control.IsEnabled && control is TextBox or ComboBox or CheckBox or ToggleButton);
            if (input is not null) input.Focus();
            else border.Focus();
        }, DispatcherPriority.Loaded);
    }
}
