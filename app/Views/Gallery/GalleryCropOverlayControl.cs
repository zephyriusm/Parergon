using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Rendering;
using Avalonia.Styling;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Views.Gallery;

/// <summary>
/// 构图裁剪视图的交互覆盖层：
/// 自绘原图外 1px 边界线、原图内 52% 暗罩、双极暗衬三分线与安全区、锁定比例四角/四边手柄及主题化 tnum 像素胶囊，
/// 支持 60fps 拖拽平移/等比缩放与双击居中，并在所有指针按下事件中严格阻止冒泡拖走主窗口。
/// </summary>
public sealed class GalleryCropOverlayControl : Control, ICustomHitTest
{
    private const double CornerHitRadius = 14d;
    private const double EdgeHitMargin   = 10d;
    private const double CornerArmLength = 16d;
    private const double EdgeBarLength   = 22d;

    // 绘制在照片上的元素保持主题无关常量，统一使用双极暗衬确保在极暗与极亮画面上均清晰可见。
    private static readonly IBrush ScrimBrush           = new ImmutableSolidColorBrush(Color.FromArgb(133, 0, 0, 0));
    private static readonly IBrush FrameShadowBrush     = new ImmutableSolidColorBrush(Color.FromArgb(132, 0, 0, 0));
    private static readonly IBrush HandleShadowBrush    = new ImmutableSolidColorBrush(Color.FromArgb(140, 0, 0, 0));
    private static readonly IBrush GridShadowBrush      = new ImmutableSolidColorBrush(Color.FromArgb(56, 0, 0, 0));
    private static readonly IBrush GridLineBrush        = new ImmutableSolidColorBrush(Color.FromArgb(108, 255, 255, 255));
    private static readonly IBrush SafeGuideShadowBrush = new ImmutableSolidColorBrush(Color.FromArgb(72, 0, 0, 0));
    private static readonly IBrush SafeGuideBrush       = new ImmutableSolidColorBrush(Color.FromArgb(178, 255, 214, 102));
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
    private bool               _themeHooked;
    private ResolvedCropTheme? _cachedTheme;
    private FontFamily?        _cachedUiFontFamily;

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

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!_themeHooked)
        {
            ActualThemeVariantChanged += OnThemeResourcesChanged;
            if (Application.Current is { } app)
            {
                app.ResourcesChanged += OnApplicationResourcesChanged;
            }

            _themeHooked = true;
        }

        InvalidateThemeCache();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_themeHooked)
        {
            ActualThemeVariantChanged -= OnThemeResourcesChanged;
            if (Application.Current is { } app)
            {
                app.ResourcesChanged -= OnApplicationResourcesChanged;
            }

            _themeHooked = false;
        }

        _cachedTheme        = null;
        _cachedUiFontFamily = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnThemeResourcesChanged(object? sender, EventArgs e) => InvalidateThemeCache();

    private void OnApplicationResourcesChanged(object? sender, ResourcesChangedEventArgs e) => InvalidateThemeCache();

    private void InvalidateThemeCache()
    {
        _cachedTheme        = null;
        _cachedUiFontFamily = null;
        InvalidateVisual();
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
        var outer    = new Rect(Bounds.Size);
        var theme    = ResolveTheme();

        var imgLeft   = SnapEdge(imageRect.Left, scaling);
        var imgTop    = SnapEdge(imageRect.Top, scaling);
        var imgRight  = Math.Max(imgLeft + px, SnapEdge(imageRect.Right, scaling));
        var imgBottom = Math.Max(imgTop + px, SnapEdge(imageRect.Bottom, scaling));
        var snappedImage = new Rect(imgLeft, imgTop, imgRight - imgLeft, imgBottom - imgTop);

        var cropLeft   = Math.Clamp(SnapEdge(cropRect.Left, scaling), snappedImage.Left, snappedImage.Right - px);
        var cropTop    = Math.Clamp(SnapEdge(cropRect.Top, scaling), snappedImage.Top, snappedImage.Bottom - px);
        var cropRight  = Math.Clamp(SnapEdge(cropRect.Right, scaling), cropLeft + px, snappedImage.Right);
        var cropBottom = Math.Clamp(SnapEdge(cropRect.Bottom, scaling), cropTop + px, snappedImage.Bottom);
        var snappedCrop = new Rect(cropLeft, cropTop, cropRight - cropLeft, cropBottom - cropTop);

        // 1. 先绘制原图外侧 1px 边界线（居中于外扩 0.5px 处，绝不压图；满幅时由步骤 5 的外侧暗衬自然覆盖）。
        var imageBoundaryPen = new Pen(theme.ImageBoundary, px);
        context.DrawRectangle(imageBoundaryPen, snappedImage.Inflate(px * 0.5d));

        // 2. 仅在原图矩形内绘制四块 52% 暗罩（imageRect \ cropRect），避免溢出图外产生拼缝与暗区混淆。
        DrawScrim(context, snappedImage, snappedCrop);

        // 3. 绘制三分线九宫格（1px 微暗落影 + 1px 柔和白线，对齐像素中心防发虚）。
        if (snappedCrop.Width > 3d * px && snappedCrop.Height > 3d * px)
        {
            var gridShadowPen = new Pen(GridShadowBrush, px);
            var gridPen       = new Pen(GridLineBrush, px);
            var innerLeft     = snappedCrop.Left + px;
            var innerRight    = snappedCrop.Right - px;
            var innerTop      = snappedCrop.Top + px;
            var innerBottom   = snappedCrop.Bottom - px;
            for (var i = 1; i <= 2; i++)
            {
                var gx = SnapCenter(snappedCrop.Left + snappedCrop.Width * i / 3d, scaling);
                var gy = SnapCenter(snappedCrop.Top + snappedCrop.Height * i / 3d, scaling);
                if (gx + px < innerRight)
                {
                    context.DrawLine(gridShadowPen, new Point(gx + px, innerTop), new Point(gx + px, innerBottom));
                }

                if (gy + px < innerBottom)
                {
                    context.DrawLine(gridShadowPen, new Point(innerLeft, gy + px), new Point(innerRight, gy + px));
                }

                context.DrawLine(gridPen, new Point(gx, innerTop), new Point(gx, innerBottom));
                context.DrawLine(gridPen, new Point(innerLeft, gy), new Point(innerRight, gy));
            }
        }

        // 4. 可选安全区参考线（内缩 5% 虚线框；等宽同相位落影确保亮部清晰）。
        if (ShowSafeAreaGuides && snappedCrop.Width > 32d && snappedCrop.Height > 32d)
        {
            var insetX   = snappedCrop.Width * 0.05d;
            var insetY   = snappedCrop.Height * 0.05d;
            var safeLeft = SnapCenter(snappedCrop.Left + insetX, scaling);
            var safeTop  = SnapCenter(snappedCrop.Top + insetY, scaling);
            var safeRect = new Rect(
                safeLeft,
                safeTop,
                Math.Max(px, SnapCenter(snappedCrop.Right - insetX, scaling) - safeLeft),
                Math.Max(px, SnapCenter(snappedCrop.Bottom - insetY, scaling) - safeTop));
            var safeDash      = new DashStyle([4d, 4d], 0d);
            var safeShadowPen = new Pen(SafeGuideShadowBrush, px, safeDash);
            var safePen       = new Pen(SafeGuideBrush, px, safeDash);
            context.DrawRectangle(safeShadowPen, safeRect.Translate(new Vector(px, px)));
            context.DrawRectangle(safePen, safeRect);
        }

        // 5. DPR 对齐双层裁剪框：外侧 1px 暗衬（覆盖满幅边界线）+ 内侧 1px 亮白框。
        var frameShadowPen = new Pen(FrameShadowBrush, px);
        var borderPen      = new Pen(Brushes.White, px);
        context.DrawRectangle(frameShadowPen, snappedCrop.Inflate(px * 0.5d));
        var whiteFrameRect = snappedCrop.Width > 2d * px && snappedCrop.Height > 2d * px
            ? snappedCrop.Deflate(px * 0.5d)
            : snappedCrop;
        context.DrawRectangle(borderPen, whiteFrameRect);

        // 6. 四角 L 形手柄与四边中点短杠（暗底衬 + 亮白主体）。
        DrawHandles(context, whiteFrameRect, scaling);

        // 7. 顶部实时裁后像素胶囊（复用主题 Surface / Border.Strong / Text.Primary 与 Font.UI）。
        if (OrientedPixelSize.Width > 0 && OrientedPixelSize.Height > 0)
        {
            var cropped = PhotoCropGeometry.ComputeCroppedPixelSize(OrientedPixelSize, region);
            var label   = string.Create(CultureInfo.InvariantCulture, $"{cropped.Width} × {cropped.Height} px");
            DrawDimensionPill(context, snappedCrop, outer, label, scaling, theme);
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
        var px        = 1d / scaling;
        var arm       = Math.Min(CornerArmLength, Math.Min(rect.Width, rect.Height) * 0.35d);
        var thickness = Math.Max(2d, Math.Round(2.5d * scaling) / scaling);
        var shadowPen = new Pen(HandleShadowBrush, thickness + 2d * px, lineCap: PenLineCap.Square);
        var handlePen = new Pen(Brushes.White, thickness, lineCap: PenLineCap.Square);

        var barH = Math.Min(EdgeBarLength, rect.Width * 0.25d);
        var barV = Math.Min(EdgeBarLength, rect.Height * 0.25d);
        var cx   = rect.X + rect.Width * 0.5d;
        var cy   = rect.Y + rect.Height * 0.5d;

        void DrawPass(IPen pen)
        {
            // 左上
            context.DrawLine(pen, rect.TopLeft, new Point(rect.Left + arm, rect.Top));
            context.DrawLine(pen, rect.TopLeft, new Point(rect.Left, rect.Top + arm));
            // 右上
            context.DrawLine(pen, rect.TopRight, new Point(rect.Right - arm, rect.Top));
            context.DrawLine(pen, rect.TopRight, new Point(rect.Right, rect.Top + arm));
            // 左下
            context.DrawLine(pen, rect.BottomLeft, new Point(rect.Left + arm, rect.Bottom));
            context.DrawLine(pen, rect.BottomLeft, new Point(rect.Left, rect.Bottom - arm));
            // 右下
            context.DrawLine(pen, rect.BottomRight, new Point(rect.Right - arm, rect.Bottom));
            context.DrawLine(pen, rect.BottomRight, new Point(rect.Right, rect.Bottom - arm));

            // 四边中点短杠
            if (barH >= 8d)
            {
                context.DrawLine(pen, new Point(cx - barH * 0.5d, rect.Top), new Point(cx + barH * 0.5d, rect.Top));
                context.DrawLine(pen, new Point(cx - barH * 0.5d, rect.Bottom), new Point(cx + barH * 0.5d, rect.Bottom));
            }

            if (barV >= 8d)
            {
                context.DrawLine(pen, new Point(rect.Left, cy - barV * 0.5d), new Point(rect.Left, cy + barV * 0.5d));
                context.DrawLine(pen, new Point(rect.Right, cy - barV * 0.5d), new Point(rect.Right, cy + barV * 0.5d));
            }
        }

        DrawPass(shadowPen);
        DrawPass(handlePen);
    }

    private void DrawDimensionPill(
        DrawingContext context,
        Rect cropRect,
        Rect outer,
        string text,
        double scaling,
        ResolvedCropTheme theme)
    {
        var px = 1d / scaling;
        using var layout = new TextLayout(
            text,
            new Typeface(ResolveUiFontFamily(), FontStyle.Normal, FontWeight.Medium),
            12d,
            theme.PillText,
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
            SnapEdge(pillX, scaling),
            SnapEdge(pillY, scaling),
            SnapEdge(pillWidth, scaling),
            SnapEdge(pillHeight, scaling));
        var borderPen = new Pen(theme.PillBorder, px);
        context.DrawRectangle(theme.PillFill, borderPen, new RoundedRect(snappedRect.Deflate(px * 0.5d), 4d));

        var textOrigin = new Point(
            SnapEdge(snappedRect.X + (snappedRect.Width - layout.Width) * 0.5d, scaling),
            SnapEdge(snappedRect.Y + (snappedRect.Height - layout.Height) * 0.5d, scaling));
        layout.Draw(context, textOrigin);
    }

    private ResolvedCropTheme ResolveTheme()
    {
        if (_cachedTheme is not null)
        {
            return _cachedTheme;
        }

        var isDark   = ResolveIsDarkTheme();
        var variant  = ResolveThemeVariant(isDark);
        var fallback = ThemeService.BuildPalette(
            BuiltInThemes.All[0],
            isDark ? ApplicationTheme.Dark : ApplicationTheme.Light);

        IBrush ResolveBrush(string key, ArgbColor fallbackColor)
        {
            if ((this.TryFindResource(key, variant, out var value)
                 || Application.Current?.TryFindResource(key, variant, out value) == true)
                && value is IBrush brush)
            {
                return brush;
            }

            return new ImmutableSolidColorBrush(
                Color.FromArgb(fallbackColor.Alpha, fallbackColor.Red, fallbackColor.Green, fallbackColor.Blue));
        }

        _cachedTheme = new ResolvedCropTheme(
            ImageBoundary: ResolveBrush("Brush.Crop.ImageBoundary", fallback.CropImageBoundary),
            PillFill: ResolveBrush("Brush.Background.Surface", fallback.BackgroundSurface),
            PillBorder: ResolveBrush("Brush.Border.Strong", fallback.BorderStrong),
            PillText: ResolveBrush("Brush.Text.Primary", fallback.TextPrimary));
        return _cachedTheme;
    }

    private FontFamily ResolveUiFontFamily()
    {
        if (_cachedUiFontFamily is not null)
        {
            return _cachedUiFontFamily;
        }

        var variant = ResolveThemeVariant(ResolveIsDarkTheme());
        _cachedUiFontFamily = (this.TryFindResource("Font.UI", variant, out var value)
                               || Application.Current?.TryFindResource("Font.UI", variant, out value) == true)
                              && value is FontFamily fontFamily
            ? fontFamily
            : FontFamily.Default;
        return _cachedUiFontFamily;
    }

    private ThemeVariant ResolveThemeVariant(bool isDark)
    {
        var variant = ActualThemeVariant;
        if (variant == ThemeVariant.Light || variant == ThemeVariant.Dark)
        {
            return variant;
        }

        return isDark ? ThemeVariant.Dark : ThemeVariant.Light;
    }

    private bool ResolveIsDarkTheme()
    {
        var variant = ActualThemeVariant;
        if (variant == ThemeVariant.Light)
        {
            return false;
        }

        if (variant == ThemeVariant.Dark)
        {
            return true;
        }

        return Application.Current?.ActualThemeVariant != ThemeVariant.Light;
    }

    private static double SnapEdge(double value, double scaling) =>
        Math.Round(value * scaling, MidpointRounding.AwayFromZero) / scaling;

    private static double SnapCenter(double value, double scaling) =>
        (Math.Floor(value * scaling) + 0.5d) / scaling;

    private static double Distance(Point a, Point b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private sealed record ResolvedCropTheme(
        IBrush ImageBoundary,
        IBrush PillFill,
        IBrush PillBorder,
        IBrush PillText);
}
