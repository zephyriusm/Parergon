using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.Views.Controls;

namespace Parergon.App.Views.Gallery;

public partial class GalleryObjectCardView : UserControl
{
    private GalleryView? _galleryView;

    public GalleryObjectCardView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => _galleryView?.RefreshObjectCardLocation(this);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _galleryView = this.FindAncestorOfType<GalleryView>();
        _galleryView?.RefreshObjectCardLocation(this);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (DataContext is GalleryObjectCardViewModel card)
        {
            _galleryView?.HideObjectLocation(card);
        }

        Classes.Remove("located");
        _galleryView = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnCardPointerEntered(object? sender, PointerEventArgs e)
    {
        if (DataContext is GalleryObjectCardViewModel card)
        {
            _galleryView?.ShowObjectLocation(card);
        }
    }

    private void OnCardPointerExited(object? sender, PointerEventArgs e)
    {
        if (DataContext is GalleryObjectCardViewModel card)
        {
            _galleryView?.HideObjectLocation(card);
        }
    }

    /// <summary>Width the colour field needs to show six hex digits beside its swatch.</summary>
    internal const double ColorHexMinimumWidth = 84d;

    /// <summary>The colour field has half of its row; too narrow for the value, it shows the swatch alone.</summary>
    private void OnColorRowSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is Grid row)
        {
            GalleryTextColorField.IsCompact = (e.NewSize.Width - row.ColumnSpacing) / 2 < ColorHexMinimumWidth;
        }
    }

    private void OnFontSizeValueCommitted(object? sender, RoutedEventArgs e)
    {
        if (sender is FontSizeEditor editor && DataContext is GalleryObjectCardViewModel card)
        {
            card.FontSizeText = editor.Text;
        }
    }
}
