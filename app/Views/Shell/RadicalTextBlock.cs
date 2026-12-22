using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Parergon.App.Views.Shell;

/// <summary>
/// 支持标准数学根号横线（如 √2 带顶横线完整包围被开方数）的轻量文本控件。
/// </summary>
public sealed class RadicalTextBlock : Control
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<RadicalTextBlock, string?>(nameof(Text));

    public static readonly StyledProperty<FontFamily> FontFamilyProperty =
        TextElement.FontFamilyProperty.AddOwner<RadicalTextBlock>();

    public static readonly StyledProperty<double> FontSizeProperty =
        TextElement.FontSizeProperty.AddOwner<RadicalTextBlock>();

    public static readonly StyledProperty<FontWeight> FontWeightProperty =
        TextElement.FontWeightProperty.AddOwner<RadicalTextBlock>();

    public static readonly StyledProperty<FontStyle> FontStyleProperty =
        TextElement.FontStyleProperty.AddOwner<RadicalTextBlock>();

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<RadicalTextBlock>();

    public static readonly StyledProperty<FontFeatureCollection?> FontFeaturesProperty =
        TextElement.FontFeaturesProperty.AddOwner<RadicalTextBlock>();

    private RadicalTextRunSet? _runSet;
    private bool               _layoutDirty = true;

    static RadicalTextBlock()
    {
        AffectsMeasure<RadicalTextBlock>(
            TextProperty,
            FontFamilyProperty,
            FontSizeProperty,
            FontWeightProperty,
            FontStyleProperty,
            FontFeaturesProperty);
        AffectsRender<RadicalTextBlock>(
            TextProperty,
            FontFamilyProperty,
            FontSizeProperty,
            FontWeightProperty,
            FontStyleProperty,
            ForegroundProperty,
            FontFeaturesProperty);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public FontFamily FontFamily
    {
        get => GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public double FontSize
    {
        get => GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public FontWeight FontWeight
    {
        get => GetValue(FontWeightProperty);
        set => SetValue(FontWeightProperty, value);
    }

    public FontStyle FontStyle
    {
        get => GetValue(FontStyleProperty);
        set => SetValue(FontStyleProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public FontFeatureCollection? FontFeatures
    {
        get => GetValue(FontFeaturesProperty);
        set => SetValue(FontFeaturesProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty
            || change.Property == FontFamilyProperty
            || change.Property == FontSizeProperty
            || change.Property == FontWeightProperty
            || change.Property == FontStyleProperty
            || change.Property == ForegroundProperty
            || change.Property == FontFeaturesProperty)
        {
            _layoutDirty = true;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        EnsureLayout();
        return _runSet is null ? default : new Size(_runSet.Width, _runSet.Height);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        EnsureLayout();
        _runSet?.Draw(context, default, Foreground ?? Brushes.White);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _runSet?.Dispose();
        _runSet      = null;
        _layoutDirty = true;
    }

    private void EnsureLayout()
    {
        if (!_layoutDirty)
        {
            return;
        }

        _layoutDirty = false;
        _runSet?.Dispose();
        _runSet = RadicalTextRunSet.Build(
            Text,
            new Typeface(FontFamily, FontStyle, FontWeight),
            FontSize,
            Foreground ?? Brushes.White,
            FontFeatures);
    }
}
