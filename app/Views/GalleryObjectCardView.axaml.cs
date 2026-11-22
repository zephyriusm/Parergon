using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Parergon.App.ViewModels;

namespace Parergon.App.Views;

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
            GalleryTextColorField.Classes.Set("compact",
                (e.NewSize.Width - row.ColumnSpacing) / 2 < ColorHexMinimumWidth);
        }
    }

    private void OnColorHexKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitColorHex();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            RestoreColorHex();
            e.Handled = true;
        }
    }

    private void OnColorHexLostFocus(object? sender, RoutedEventArgs e) => CommitColorHex();

    private void CommitColorHex()
    {
        if (DataContext is not GalleryObjectCardViewModel card)
        {
            return;
        }

        var text = GalleryTextColorHex.Text ?? "";
        if (string.Equals(text.Trim().TrimStart('#'), card.ForegroundHex, StringComparison.OrdinalIgnoreCase))
        {
            RestoreColorHex();
            return;
        }

        var accepted = card.TrySetForegroundHex(text);
        GalleryTextColorField.Classes.Set("invalid", !accepted);
        if (accepted)
        {
            RestoreColorHex(keepError: false);
        }
        else
        {
            GalleryTextColorHex.SetCurrentValue(TextBox.TextProperty, card.ForegroundHex);
        }
    }

    private void RestoreColorHex(bool keepError = false)
    {
        if (!keepError)
        {
            GalleryTextColorField.Classes.Set("invalid", false);
        }

        if (DataContext is GalleryObjectCardViewModel card)
        {
            GalleryTextColorHex.SetCurrentValue(TextBox.TextProperty, card.ForegroundHex);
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
