using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Logos;
using Parergon.App.Services.Logos;
using Parergon.App.ViewModels.Gallery;

namespace Parergon.App.Views.Controls;

/// <summary>
/// Draws a registered logo fitted inside its bounds. Monochrome logos take <see cref="Foreground"/>
/// so they stay readable in both themes; color logos keep their own colors.
/// </summary>
public sealed class LogoThumbnail : Control
{
    public static readonly StyledProperty<GalleryLogoThumbnailSource?> SourceProperty =
        AvaloniaProperty.Register<LogoThumbnail, GalleryLogoThumbnailSource?>(nameof(Source));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<LogoThumbnail, IBrush?>(nameof(Foreground), Brushes.Black);

    private object? _image;
    private string? _loadedPath;

    static LogoThumbnail() => AffectsRender<LogoThumbnail>(SourceProperty, ForegroundProperty);

    public GalleryLogoThumbnailSource? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    /// <summary>True once the current source has been read and has something to draw.</summary>
    public bool HasImage => Image() is not null;

    public override void Render(DrawingContext context)
    {
        if (Image() is not { } image || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        if (image is Bitmap bitmap)
        {
            context.DrawImage(bitmap, Fit(bitmap.Size.Width, bitmap.Size.Height));
            return;
        }

        var       vector     = (LogoVectorImage)image;
        var       target     = Fit(vector.ViewBox.Width, vector.ViewBox.Height);
        var       scale      = target.Width / vector.ViewBox.Width;
        var       monochrome = _monochrome;
        // Some artwork reaches past its viewBox (Sony "G" carries the "MASTER" lettering); only the viewBox is shown.
        using var viewBox    = context.PushClip(target);
        using var fit = context.PushTransform(Matrix.CreateTranslation(-vector.ViewBox.X, -vector.ViewBox.Y)
                                              * Matrix.CreateScale(scale, scale) *
                                              Matrix.CreateTranslation(target.X, target.Y));
        foreach (var shape in vector.Shapes)
        {
            using var transform = context.PushTransform(shape.Transform);
            using var clip      = shape.Clip is null ? (IDisposable?)null : context.PushGeometryClip(shape.Clip);
            using var opacity = shape.Opacity < 1
                ? context.PushOpacity(Math.Clamp(shape.Opacity, 0, 1))
                : (IDisposable?)null;
            var fill = shape.Fill is { } fillColor ? Paint(fillColor, monochrome) : null;
            var pen = shape.Stroke is { } strokeColor && shape.StrokeWidth > 0
                ? new Pen(Paint(strokeColor, monochrome), shape.StrokeWidth)
                : null;
            context.DrawGeometry(fill, pen, shape.Geometry);
        }
    }

    private IBrush? Paint(Color color, bool monochrome)
    {
        if (!monochrome)
        {
            return new SolidColorBrush(color);
        }

        if (color.A == 255)
        {
            return Foreground;
        }

        return Foreground is ISolidColorBrush solid
            ? new SolidColorBrush(solid.Color, solid.Opacity * color.A / 255d)
            : Foreground;
    }

    private Rect Fit(double width, double height)
    {
        if (width <= 0 || height <= 0)
        {
            return default;
        }

        var scale = Math.Min(Bounds.Width / width, Bounds.Height / height);
        var size  = new Size(width * scale, height * scale);
        return new Rect((Bounds.Width - size.Width) / 2, (Bounds.Height - size.Height) / 2, size.Width, size.Height);
    }

    private bool _monochrome;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ThemeVariantScope.ActualThemeVariantProperty)
        {
            InvalidateVisual();
        }
    }

    private object? Image()
    {
        var source = Source;
        var dark   = source?.DarkPath is not null && ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        var path   = dark ? source!.DarkPath : source?.Path;
        _monochrome = !dark && source?.IsMonochrome == true;
        if (path == _loadedPath)
        {
            return _image;
        }

        _loadedPath = path;
        var format = dark ? source!.DarkFormat : source?.Format;
        _image = path is null ? null : format == LogoFormat.Svg ? LogoVectorImage.Load(path) : LoadBitmap(path);
        return _image;
    }

    private static Bitmap? LoadBitmap(string path)
    {
        try
        {
            return new Bitmap(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
                                              or InvalidOperationException)
        {
            return null;
        }
    }
}
