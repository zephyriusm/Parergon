using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Views.Gallery;

/// <summary>
/// 零重解码自绘胶片条缩略图控件：
/// 成片视图按 CropRegion 局部取样绘制；构图裁剪视图绘制完整原图并叠加暗罩与 DPR 对齐双层亮框。
/// </summary>
public sealed class FilmstripThumbnailControl : Control
{
    private static readonly IBrush ScrimBrush       = new ImmutableSolidColorBrush(Color.FromArgb(133, 0, 0, 0));
    private static readonly IBrush FrameShadowBrush = new ImmutableSolidColorBrush(Color.FromArgb(128, 0, 0, 0));

    public static readonly StyledProperty<Bitmap?> SourceProperty =
        AvaloniaProperty.Register<FilmstripThumbnailControl, Bitmap?>(nameof(Source));

    public static readonly StyledProperty<NormalizedCropRect> CropRegionProperty =
        AvaloniaProperty.Register<FilmstripThumbnailControl, NormalizedCropRect>(
            nameof(CropRegion),
            NormalizedCropRect.FullFrame);

    public static readonly StyledProperty<bool> HasCropProperty =
        AvaloniaProperty.Register<FilmstripThumbnailControl, bool>(nameof(HasCrop));

    public static readonly StyledProperty<bool> IsCropModeProperty =
        AvaloniaProperty.Register<FilmstripThumbnailControl, bool>(nameof(IsCropMode));

    static FilmstripThumbnailControl()
    {
        AffectsRender<FilmstripThumbnailControl>(
            SourceProperty,
            CropRegionProperty,
            HasCropProperty,
            IsCropModeProperty);
    }

    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public NormalizedCropRect CropRegion
    {
        get => GetValue(CropRegionProperty);
        set => SetValue(CropRegionProperty, value);
    }

    public bool HasCrop
    {
        get => GetValue(HasCropProperty);
        set => SetValue(HasCropProperty, value);
    }

    public bool IsCropMode
    {
        get => GetValue(IsCropModeProperty);
        set => SetValue(IsCropModeProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (Source is not { } bitmap)
        {
            return;
        }

        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0d || bounds.Height <= 0d)
        {
            return;
        }

        var bitmapSize = bitmap.Size;
        if (bitmapSize.Width <= 0d || bitmapSize.Height <= 0d)
        {
            return;
        }

        var region = CropRegion;
        if (!IsCropMode)
        {
            var sourceRect = region.IsFullFrame
                ? new Rect(0d, 0d, bitmapSize.Width, bitmapSize.Height)
                : new Rect(
                    region.X * bitmapSize.Width,
                    region.Y * bitmapSize.Height,
                    Math.Max(1e-3, region.Width * bitmapSize.Width),
                    Math.Max(1e-3, region.Height * bitmapSize.Height));
            var destRect = FitUniform(sourceRect.Size, bounds);
            context.DrawImage(bitmap, sourceRect, destRect);
            return;
        }

        var fullSource = new Rect(0d, 0d, bitmapSize.Width, bitmapSize.Height);
        var fullDest   = FitUniform(fullSource.Size, bounds);
        context.DrawImage(bitmap, fullSource, fullDest);

        if (!HasCrop && region.IsFullFrame)
        {
            return;
        }

        var cropRect = new Rect(
            fullDest.X + region.X * fullDest.Width,
            fullDest.Y + region.Y * fullDest.Height,
            region.Width * fullDest.Width,
            region.Height * fullDest.Height);

        DrawCropScrim(context, fullDest, cropRect);

        var scaling   = Math.Max(1d, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1d);
        var thickness = 1d / scaling;
        var shadowPen = new Pen(FrameShadowBrush, thickness);
        var pen       = new Pen(Brushes.White, thickness);
        context.DrawRectangle(shadowPen, cropRect.Inflate(thickness * 0.5d));
        context.DrawRectangle(pen, cropRect.Deflate(thickness * 0.5d));
    }

    private static Rect FitUniform(Size contentSize, Rect container)
    {
        if (contentSize.Width <= 0d || contentSize.Height <= 0d
            || container.Width <= 0d || container.Height <= 0d)
        {
            return default;
        }

        var scale  = Math.Min(container.Width / contentSize.Width, container.Height / contentSize.Height);
        var width  = contentSize.Width * scale;
        var height = contentSize.Height * scale;
        var x      = container.X + (container.Width - width) * 0.5d;
        var y      = container.Y + (container.Height - height) * 0.5d;
        return new Rect(x, y, width, height);
    }

    private static void DrawCropScrim(DrawingContext context, Rect outer, Rect inner)
    {
        var topHeight = inner.Top - outer.Top;
        if (topHeight > 0d)
        {
            context.FillRectangle(ScrimBrush, new Rect(outer.Left, outer.Top, outer.Width, topHeight));
        }

        var bottomHeight = outer.Bottom - inner.Bottom;
        if (bottomHeight > 0d)
        {
            context.FillRectangle(ScrimBrush, new Rect(outer.Left, inner.Bottom, outer.Width, bottomHeight));
        }

        var leftWidth = inner.Left - outer.Left;
        if (leftWidth > 0d && inner.Height > 0d)
        {
            context.FillRectangle(ScrimBrush, new Rect(outer.Left, inner.Top, leftWidth, inner.Height));
        }

        var rightWidth = outer.Right - inner.Right;
        if (rightWidth > 0d && inner.Height > 0d)
        {
            context.FillRectangle(ScrimBrush, new Rect(inner.Right, inner.Top, rightWidth, inner.Height));
        }
    }
}
