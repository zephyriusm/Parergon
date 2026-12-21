using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Rendering;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Views.Gallery;

/// <summary>
/// 构图裁剪视图的暗房交互覆盖层：
/// 自绘暗罩、三分线九宫格、锁定比例四角/四边手柄、可选安全区参考线与 tnum 像素胶囊，
/// 支持 60fps 拖拽平移/等比缩放与双击居中，并在所有指针按下事件中严格阻止冒泡拖走主窗口。
/// </summary>
public sealed class GalleryCropOverlayControl : Control, ICustomHitTest
{
    private const double CornerHitRadius = 14d;
    private const double EdgeHitMargin   = 10d;
    private const double CornerArmLength = 16d;
    private const double EdgeBarLength   = 22d;

    private static readonly IBrush ScrimBrush       = new SolidColorBrush(Color.FromArgb(148, 0, 0, 0));
    private static readonly IBrush GridLineBrush    = new SolidColorBrush(Color.FromArgb(96, 255, 255, 255));
    private static readonly IBrush SafeGuideBrush   = new SolidColorBrush(Color.FromArgb(140, 255, 214, 102));
    private static readonly IBrush PillBackBrush    = new SolidColorBrush(Color.FromArgb(196, 18, 18, 20));
    private static readonly IBrush PillBorderBrush  = new SolidColorBrush(Color.FromArgb(72, 255, 255, 255));
    private static readonly FontFeatureCollection TabularFeatures = FontFeatureCollection.Parse("tnum");

    private static Cursor? _topLeftCursor;
    private static Cursor? _topRightCursor;
    private static Cursor? _westEastCursor;
    private static Cursor? _northSouthCursor;
    private static Cursor? _moveCursor;

    public static readonly StyledProperty<Rect> ImageBoundsProperty =
        AvaloniaProperty.Register<GalleryCropOverlayControl, Rect>(nameof(ImageBounds));

    public static readonly StyledProperty<RasterImageSize> OrientedPixelSizeProperty =
        AvaloniaProperty.Register<GalleryCropOverlayControl, RasterImageSize>(nameof(OrientedPixelSize));

    public static readonly StyledProperty<PhotoCropSpec> CropSpecProperty =
        AvaloniaProperty.Register<GalleryCropOverlayControl, PhotoCropSpec>(nameof(CropSpec), PhotoCropSpec.None);

    public static readonly StyledProperty<bool> IsInteractiveProperty =
        AvaloniaProperty.Register<GalleryCropOverlayControl, bool>(nameof(IsInteractive), true);

    public static readonly StyledProperty<bool> ShowSafeAreaGuidesProperty =
        AvaloniaProperty.Register<GalleryCropOverlayControl, bool>(nameof(ShowSafeAreaGuides));

    private enum DragMode
    {
        None,
        Move,
        Resize,
    }

    private DragMode           _dragMode;
    private CropCornerHandle   _activeHandle;
    private IPointer?          _capturedPointer;
    private Point              _dragStartPoint;
    private PhotoCropSpec      _dragStartSpec = PhotoCropSpec.None;
    private NormalizedCropRect _dragCurrentRegion = NormalizedCropRect.FullFrame;
    private double             _lockedAspectRatio = 1d;

    static GalleryCropOverlayControl()
    {
        AffectsRender<GalleryCropOverlayControl>(
            ImageBoundsProperty,
            OrientedPixelSizeProperty,
            CropSpecProperty,
            IsInteractiveProperty,
            ShowSafeAreaGuidesProperty);
    }

    public GalleryCropOverlayControl()
    {
        Focusable = true;
    }

    public event Action<NormalizedCropRect>? LiveCropChanged;

    public event Action<PhotoCropSpec, PhotoCropSpec>? CropCommitted;

    public Rect ImageBounds
    {
        get => GetValue(ImageBoundsProperty);
        set => SetValue(ImageBoundsProperty, value);
    }

    public RasterImageSize OrientedPixelSize
    {
        get => GetValue(OrientedPixelSizeProperty);
        set => SetValue(OrientedPixelSizeProperty, value);
    }

    public PhotoCropSpec CropSpec
    {
        get => GetValue(CropSpecProperty);
        set => SetValue(CropSpecProperty, value);
    }

    public bool IsInteractive
    {
        get => GetValue(IsInteractiveProperty);
        set => SetValue(IsInteractiveProperty, value);
    }

    public bool ShowSafeAreaGuides
    {
        get => GetValue(ShowSafeAreaGuidesProperty);
        set => SetValue(ShowSafeAreaGuidesProperty, value);
    }

    /// <summary>
    /// 整个覆盖层区域均参与指针命中测试（含透明裁剪框内部与手柄内侧热区），
    /// 避免 Avalonia 仅对已绘制暗罩和细描边图元命中导致框内拖拽穿透到底层视图。
    /// </summary>
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var imageRect = ImageBounds;
        if (imageRect.Width <= 1d || imageRect.Height <= 1d)
        {
            return;
        }

        var spec     = CropSpec ?? PhotoCropSpec.None;
        var region   = _dragMode != DragMode.None ? _dragCurrentRegion : spec.Region;
        var cropRect = ToScreenRect(imageRect, region);
        var scaling  = Math.Max(1d, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1d);
        var px       = 1d / scaling;

        // 1. 绘制四块暗罩（覆盖整个控件区域以营造暗房聚焦感）。
        var outer = new Rect(Bounds.Size);
        DrawScrim(context, outer, cropRect);

        // 2. 绘制三分线九宫格。
        var gridPen = new Pen(GridLineBrush, px);
        for (var i = 1; i <= 2; i++)
        {
            var gx = Snap(cropRect.Left + cropRect.Width * i / 3d, scaling);
            var gy = Snap(cropRect.Top + cropRect.Height * i / 3d, scaling);
            context.DrawLine(gridPen, new Point(gx, cropRect.Top), new Point(gx, cropRect.Bottom));
            context.DrawLine(gridPen, new Point(cropRect.Left, gy), new Point(cropRect.Right, gy));
        }

        // 3. 可选安全区参考线（内缩 5% 虚线框）。
        if (ShowSafeAreaGuides && cropRect.Width > 32d && cropRect.Height > 32d)
        {
            var insetX   = cropRect.Width * 0.05d;
            var insetY   = cropRect.Height * 0.05d;
            var safeRect = new Rect(cropRect.X + insetX, cropRect.Y + insetY,
                cropRect.Width - insetX * 2d, cropRect.Height - insetY * 2d);
            var safePen = new Pen(SafeGuideBrush, px, new DashStyle([4d, 4d], 0d));
            context.DrawRectangle(safePen, safeRect);
        }

        // 4. DPR 对齐 1px 亮框。
        var borderPen = new Pen(Brushes.White, px);
        var snappedCrop = new Rect(
            Snap(cropRect.X, scaling),
            Snap(cropRect.Y, scaling),
            Math.Max(px, Snap(cropRect.Right, scaling) - Snap(cropRect.X, scaling)),
            Math.Max(px, Snap(cropRect.Bottom, scaling) - Snap(cropRect.Y, scaling)));
        context.DrawRectangle(borderPen, snappedCrop);

        // 5. 四角 L 形手柄与四边中点短杠。
        DrawHandles(context, snappedCrop, scaling);

        // 6. 顶部实时裁后像素胶囊（使用 TextLayout + tnum + DPR 对齐）。
        if (OrientedPixelSize.Width > 0 && OrientedPixelSize.Height > 0)
        {
            var cropped = PhotoCropGeometry.ComputeCroppedPixelSize(OrientedPixelSize, region);
            var label   = string.Create(CultureInfo.InvariantCulture, $"{cropped.Width} × {cropped.Height} px");
            DrawDimensionPill(context, snappedCrop, outer, label, scaling);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        // 无论点击裁剪框内外，裁剪层均吞掉左键按下事件，严防冒泡触发主窗口 BeginMoveDrag。
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            e.Handled = true;
            Focus();
        }
        else
        {
            return;
        }

        if (!IsInteractive || ImageBounds.Width <= 1d || ImageBounds.Height <= 1d)
        {
            return;
        }

        var point    = e.GetPosition(this);
        var spec     = CropSpec ?? PhotoCropSpec.None;
        var cropRect = ToScreenRect(ImageBounds, spec.Region);

        if (e.ClickCount >= 2 && cropRect.Contains(point))
        {
            var centered = PhotoCropGeometry.AlignAxis(spec.Region, CropAlignAxis.Center);
            if (!Equals(centered, spec.Region))
            {
                var next = spec with { Region = centered, ReviewState = CropReviewState.Manual };
                CropCommitted?.Invoke(spec, next);
            }

            return;
        }

        if (TryHitHandle(point, cropRect, out var handle))
        {
            var oriented = ResolveOrientedSize();
            _dragMode          = DragMode.Resize;
            _activeHandle      = handle;
            _dragStartPoint    = point;
            _dragStartSpec     = spec;
            _dragCurrentRegion = spec.Region;
            _lockedAspectRatio = ResolveLockedRatio(spec, oriented);
            _capturedPointer   = e.Pointer;
            e.Pointer.Capture(this);
            return;
        }

        if (cropRect.Contains(point))
        {
            _dragMode          = DragMode.Move;
            _dragStartPoint    = point;
            _dragStartSpec     = spec;
            _dragCurrentRegion = spec.Region;
            _capturedPointer   = e.Pointer;
            e.Pointer.Capture(this);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        var point = e.GetPosition(this);
        if (_dragMode == DragMode.None)
        {
            UpdateHoverCursor(point);
            return;
        }

        e.Handled = true;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || !ReferenceEquals(e.Pointer.Captured, this))
        {
            FinishDrag(commit: true, e.Pointer);
            return;
        }

        var imageRect = ImageBounds;
        if (imageRect.Width <= 1d || imageRect.Height <= 1d)
        {
            return;
        }

        NormalizedCropRect updated;
        if (_dragMode == DragMode.Move)
        {
            var dx = (point.X - _dragStartPoint.X) / imageRect.Width;
            var dy = (point.Y - _dragStartPoint.Y) / imageRect.Height;
            updated = PhotoCropGeometry.Translate(_dragStartSpec.Region, dx, dy);
        }
        else
        {
            var normX = (point.X - imageRect.X) / imageRect.Width;
            var normY = (point.Y - imageRect.Y) / imageRect.Height;
            updated = PhotoCropGeometry.ResizeCornerLocked(
                _dragStartSpec.Region,
                ResolveOrientedSize(),
                _lockedAspectRatio,
                _activeHandle,
                normX,
                normY);
        }

        if (!Equals(updated, _dragCurrentRegion))
        {
            _dragCurrentRegion = updated;
            LiveCropChanged?.Invoke(updated);
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragMode != DragMode.None)
        {
            e.Handled = true;
            FinishDrag(commit: true, e.Pointer);
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_dragMode != DragMode.None)
        {
            FinishDrag(commit: true, e.Pointer);
        }
    }

    private void FinishDrag(bool commit, IPointer? pointer)
    {
        var mode      = _dragMode;
        var before    = _dragStartSpec;
        var finalRect = _dragCurrentRegion;
        var captured  = _capturedPointer;

        _dragMode        = DragMode.None;
        _capturedPointer = null;

        if (captured is not null && ReferenceEquals(captured.Captured, this))
        {
            captured.Capture(null);
        }

        if (pointer is not null && !ReferenceEquals(pointer, captured) && ReferenceEquals(pointer.Captured, this))
        {
            pointer.Capture(null);
        }

        if (commit && mode != DragMode.None && !Equals(before.Region, finalRect))
        {
            var review = before.Preset != CropAspectPreset.Original || !finalRect.IsFullFrame
                ? CropReviewState.Manual
                : CropReviewState.None;
            var after = before with { Region = finalRect, ReviewState = review };
            CropCommitted?.Invoke(before, after);
        }

        InvalidateVisual();
    }

    private void UpdateHoverCursor(Point point)
    {
        if (!IsInteractive || ImageBounds.Width <= 1d || ImageBounds.Height <= 1d)
        {
            Cursor = Cursor.Default;
            return;
        }

        var cropRect = ToScreenRect(ImageBounds, (CropSpec ?? PhotoCropSpec.None).Region);
        if (TryHitHandle(point, cropRect, out var handle))
        {
            Cursor = handle switch
            {
                CropCornerHandle.TopLeft or CropCornerHandle.BottomRight =>
                    _topLeftCursor ??= new Cursor(StandardCursorType.TopLeftCorner),
                CropCornerHandle.TopRight or CropCornerHandle.BottomLeft =>
                    _topRightCursor ??= new Cursor(StandardCursorType.TopRightCorner),
                CropCornerHandle.Left or CropCornerHandle.Right =>
                    _westEastCursor ??= new Cursor(StandardCursorType.SizeWestEast),
                CropCornerHandle.Top or CropCornerHandle.Bottom =>
                    _northSouthCursor ??= new Cursor(StandardCursorType.SizeNorthSouth),
                _ => Cursor.Default,
            };
            return;
        }

        Cursor = cropRect.Contains(point)
            ? _moveCursor ??= new Cursor(StandardCursorType.SizeAll)
            : Cursor.Default;
    }

    private static bool TryHitHandle(Point point, Rect cropRect, out CropCornerHandle handle)
    {
        if (Distance(point, cropRect.TopLeft) <= CornerHitRadius)
        {
            handle = CropCornerHandle.TopLeft;
            return true;
        }

        if (Distance(point, cropRect.TopRight) <= CornerHitRadius)
        {
            handle = CropCornerHandle.TopRight;
            return true;
        }

        if (Distance(point, cropRect.BottomLeft) <= CornerHitRadius)
        {
            handle = CropCornerHandle.BottomLeft;
            return true;
        }

        if (Distance(point, cropRect.BottomRight) <= CornerHitRadius)
        {
            handle = CropCornerHandle.BottomRight;
            return true;
        }

        if (point.X >= cropRect.Left && point.X <= cropRect.Right)
        {
            if (Math.Abs(point.Y - cropRect.Top) <= EdgeHitMargin)
            {
                handle = CropCornerHandle.Top;
                return true;
            }

            if (Math.Abs(point.Y - cropRect.Bottom) <= EdgeHitMargin)
            {
                handle = CropCornerHandle.Bottom;
                return true;
            }
        }

        if (point.Y >= cropRect.Top && point.Y <= cropRect.Bottom)
        {
            if (Math.Abs(point.X - cropRect.Left) <= EdgeHitMargin)
            {
                handle = CropCornerHandle.Left;
                return true;
            }

            if (Math.Abs(point.X - cropRect.Right) <= EdgeHitMargin)
            {
                handle = CropCornerHandle.Right;
                return true;
            }
        }

        handle = default;
        return false;
    }

    private RasterImageSize ResolveOrientedSize()
    {
        if (OrientedPixelSize.Width > 0 && OrientedPixelSize.Height > 0)
        {
            return OrientedPixelSize;
        }

        return new RasterImageSize(
            Math.Max(1, (int)Math.Round(ImageBounds.Width)),
            Math.Max(1, (int)Math.Round(ImageBounds.Height)));
    }

    private static double ResolveLockedRatio(PhotoCropSpec spec, RasterImageSize oriented)
    {
        if (spec.Preset != CropAspectPreset.Original)
        {
            return PhotoCropGeometry.ResolveEffectiveAspectRatio(oriented, spec.Preset, spec.Orientation);
        }

        var cropped = PhotoCropGeometry.ComputeCroppedPixelSize(oriented, spec.Region);
        return (double)cropped.Width / Math.Max(1, cropped.Height);
    }

    private static Rect ToScreenRect(Rect imageRect, NormalizedCropRect region) => new(
        imageRect.X + region.X * imageRect.Width,
        imageRect.Y + region.Y * imageRect.Height,
        region.Width * imageRect.Width,
        region.Height * imageRect.Height);

    private static void DrawScrim(DrawingContext context, Rect outer, Rect inner)
    {
        var clampedTop    = Math.Clamp(inner.Top, outer.Top, outer.Bottom);
        var clampedBottom = Math.Clamp(inner.Bottom, outer.Top, outer.Bottom);
        var clampedLeft   = Math.Clamp(inner.Left, outer.Left, outer.Right);
        var clampedRight  = Math.Clamp(inner.Right, outer.Left, outer.Right);

        if (clampedTop > outer.Top)
        {
            context.FillRectangle(ScrimBrush, new Rect(outer.Left, outer.Top, outer.Width, clampedTop - outer.Top));
        }

        if (outer.Bottom > clampedBottom)
        {
            context.FillRectangle(ScrimBrush,
                new Rect(outer.Left, clampedBottom, outer.Width, outer.Bottom - clampedBottom));
        }

        var midHeight = clampedBottom - clampedTop;
        if (midHeight > 0d)
        {
            if (clampedLeft > outer.Left)
            {
                context.FillRectangle(ScrimBrush,
                    new Rect(outer.Left, clampedTop, clampedLeft - outer.Left, midHeight));
            }

            if (outer.Right > clampedRight)
            {
                context.FillRectangle(ScrimBrush,
                    new Rect(clampedRight, clampedTop, outer.Right - clampedRight, midHeight));
            }
        }
    }

    private static void DrawHandles(DrawingContext context, Rect rect, double scaling)
    {
        var arm       = Math.Min(CornerArmLength, Math.Min(rect.Width, rect.Height) * 0.35d);
        var handlePen = new Pen(Brushes.White, Math.Max(2d, Math.Round(2.5d * scaling) / scaling), lineCap: PenLineCap.Square);

        // 左上
        context.DrawLine(handlePen, rect.TopLeft, new Point(rect.Left + arm, rect.Top));
        context.DrawLine(handlePen, rect.TopLeft, new Point(rect.Left, rect.Top + arm));
        // 右上
        context.DrawLine(handlePen, rect.TopRight, new Point(rect.Right - arm, rect.Top));
        context.DrawLine(handlePen, rect.TopRight, new Point(rect.Right, rect.Top + arm));
        // 左下
        context.DrawLine(handlePen, rect.BottomLeft, new Point(rect.Left + arm, rect.Bottom));
        context.DrawLine(handlePen, rect.BottomLeft, new Point(rect.Left, rect.Bottom - arm));
        // 右下
        context.DrawLine(handlePen, rect.BottomRight, new Point(rect.Right - arm, rect.Bottom));
        context.DrawLine(handlePen, rect.BottomRight, new Point(rect.Right, rect.Bottom - arm));

        // 四边中点短杠
        var barH = Math.Min(EdgeBarLength, rect.Width * 0.25d);
        var barV = Math.Min(EdgeBarLength, rect.Height * 0.25d);
        var cx   = rect.X + rect.Width * 0.5d;
        var cy   = rect.Y + rect.Height * 0.5d;

        if (barH >= 8d)
        {
            context.DrawLine(handlePen, new Point(cx - barH * 0.5d, rect.Top), new Point(cx + barH * 0.5d, rect.Top));
            context.DrawLine(handlePen, new Point(cx - barH * 0.5d, rect.Bottom), new Point(cx + barH * 0.5d, rect.Bottom));
        }

        if (barV >= 8d)
        {
            context.DrawLine(handlePen, new Point(rect.Left, cy - barV * 0.5d), new Point(rect.Left, cy + barV * 0.5d));
            context.DrawLine(handlePen, new Point(rect.Right, cy - barV * 0.5d), new Point(rect.Right, cy + barV * 0.5d));
        }
    }

    private static void DrawDimensionPill(DrawingContext context, Rect cropRect, Rect outer, string text, double scaling)
    {
        using var layout = new TextLayout(
            text,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Medium),
            12d,
            Brushes.White,
            TextAlignment.Center,
            TextWrapping.NoWrap,
            fontFeatures: TabularFeatures);

        const double padX = 8d;
        const double padY = 3d;
        var pillWidth  = Math.Ceiling(layout.Width) + padX * 2d;
        var pillHeight = Math.Ceiling(layout.Height) + padY * 2d;

        var pillX = Math.Clamp(
            cropRect.X + (cropRect.Width - pillWidth) * 0.5d,
            outer.Left + 6d,
            Math.Max(outer.Left + 6d, outer.Right - pillWidth - 6d));
        var preferredTop = cropRect.Top - pillHeight - 8d;
        var pillY = preferredTop >= outer.Top + 4d
            ? preferredTop
            : Math.Min(cropRect.Top + 8d, Math.Max(outer.Top + 4d, outer.Bottom - pillHeight - 4d));

        var snappedRect = new Rect(
            Snap(pillX, scaling),
            Snap(pillY, scaling),
            pillWidth,
            pillHeight);
        var borderPen = new Pen(PillBorderBrush, 1d / scaling);
        context.DrawRectangle(PillBackBrush, borderPen, new RoundedRect(snappedRect, 4d));

        var textOrigin = new Point(
            Snap(snappedRect.X + (snappedRect.Width - layout.Width) * 0.5d, scaling),
            Snap(snappedRect.Y + (snappedRect.Height - layout.Height) * 0.5d, scaling));
        layout.Draw(context, textOrigin);
    }

    private static double Snap(double value, double scaling) => Math.Round(value * scaling) / scaling;

    private static double Distance(Point a, Point b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
