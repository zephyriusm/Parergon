using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Parergon.App.ViewModels.Gallery;

namespace Parergon.App.Views.Gallery;

public partial class GalleryInspectorView : UserControl
{
    private GalleryView? _galleryView;

    public GalleryInspectorView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _galleryView = this.FindAncestorOfType<GalleryView>();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _galleryView = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnGroupAnchorPointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is Control { DataContext: GalleryObjectCardGroupViewModel { PlacementAnchorField: { } anchor } })
        {
            _galleryView?.ShowTargetLocation(anchor.Field.Target);
        }
    }

    private void OnGroupAnchorPointerExited(object? sender, PointerEventArgs e)
    {
        if (sender is Control { DataContext: GalleryObjectCardGroupViewModel { PlacementAnchorField: { } anchor } })
        {
            _galleryView?.HideTargetLocation(anchor.Field.Target);
        }
    }
}
