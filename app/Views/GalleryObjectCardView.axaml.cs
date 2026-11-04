using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Parergon.App.ViewModels;

namespace Parergon.App.Views;

public partial class GalleryObjectCardView : UserControl {
    private GalleryView? _galleryView;

    public GalleryObjectCardView() {
        InitializeComponent();
        DataContextChanged += (_, _) => _galleryView?.RefreshObjectCardLocation(this);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) {
        base.OnAttachedToVisualTree(e);
        _galleryView = this.FindAncestorOfType<GalleryView>();
        _galleryView?.RefreshObjectCardLocation(this);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) {
        if (DataContext is GalleryObjectCardViewModel card) _galleryView?.HideObjectLocation(card);
        Classes.Remove("located");
        _galleryView = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnCardPointerEntered(object? sender, PointerEventArgs e) {
        if (DataContext is GalleryObjectCardViewModel card) _galleryView?.ShowObjectLocation(card);
    }

    private void OnCardPointerExited(object? sender, PointerEventArgs e) {
        if (DataContext is GalleryObjectCardViewModel card) _galleryView?.HideObjectLocation(card);
    }

    private void OnFontSizeValueCommitted(object? sender, RoutedEventArgs e) {
        if (sender is GalleryFontSizeEditor editor && DataContext is GalleryObjectCardViewModel card) card.FontSizeText = editor.Text;
    }
}
