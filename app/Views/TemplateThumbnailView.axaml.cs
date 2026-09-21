using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.App.ViewModels;

namespace Watermark.App.Views;

/// <summary>
/// Reports actual viewport visibility so collapsed and offscreen previews do
/// not retain image leases or enqueue rendering work.
/// </summary>
public partial class TemplateThumbnailView : UserControl {
    private readonly List<Visual> _visibilityAncestors = [];
    private TemplateBrowserEntryViewModel? _entry;
    private Rect _effectiveViewport;
    private bool _isAttached;
    private bool _hasViewport;
    private bool? _reportedVisible;

    public TemplateThumbnailView() {
        InitializeComponent();
        EffectiveViewportChanged += OnEffectiveViewportChanged;
        DataContextChanged += delegate { UpdateEntry(); };
        SizeChanged += delegate { UpdateThumbnailVisibility(); };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        // Layout must report a viewport for this attachment before requesting
        // an image; a recycled control's previous rectangle may be unrelated.
        _hasViewport = false;
        ObserveAncestorVisibility();
        UpdateEntry();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) {
        _isAttached = false;
        _hasViewport = false;
        StopObservingAncestorVisibility();
        _entry?.SetThumbnailVisible(false);
        _entry = null;
        _reportedVisible = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void ObserveAncestorVisibility() {
        StopObservingAncestorVisibility();
        for (Visual? visual = this; visual is not null; visual = visual.GetVisualParent()) {
            _visibilityAncestors.Add(visual);
            visual.PropertyChanged += OnAncestorPropertyChanged;
        }
    }

    private void StopObservingAncestorVisibility() {
        foreach (var visual in _visibilityAncestors) {
            visual.PropertyChanged -= OnAncestorPropertyChanged;
        }
        _visibilityAncestors.Clear();
    }

    private void OnAncestorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs change) {
        if (change.Property != IsVisibleProperty) {
            return;
        }

        // An ancestor's public property notification may precede propagation
        // of its effective visibility to descendants. Hide immediately, then
        // recheck an expansion after that propagation has finished.
        UpdateThumbnailVisibility();
        if (sender is Visual { IsVisible: true }) {
            Dispatcher.UIThread.Post(() => {
                if (_isAttached) {
                    UpdateThumbnailVisibility();
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private void UpdateEntry() {
        var nextEntry = DataContext as TemplateBrowserEntryViewModel;
        if (!ReferenceEquals(nextEntry, _entry)) {
            _entry?.SetThumbnailVisible(false);
            _entry = nextEntry;
            _reportedVisible = null;
        }
        UpdateThumbnailVisibility();
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e) {
        _effectiveViewport = e.EffectiveViewport;
        _hasViewport = true;
        UpdateThumbnailVisibility();
    }

    private void UpdateThumbnailVisibility() {
        if (_entry is null) {
            return;
        }

        // EffectiveViewport uses this control's local coordinates, while
        // Bounds.Position belongs to its parent and must not be included.
        var intersection = new Rect(Bounds.Size).Intersect(_effectiveViewport);
        var visible = _isAttached && _hasViewport && IsEffectivelyVisible
            && _visibilityAncestors.All(static visual => visual.IsVisible)
            && intersection.Width > 0 && intersection.Height > 0;
        if (_reportedVisible != visible) {
            _reportedVisible = visible;
            _entry.SetThumbnailVisible(visible);
        }
    }
}
