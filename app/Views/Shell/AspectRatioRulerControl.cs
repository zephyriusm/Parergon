using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Views.Shell;

/// <summary>
/// 鼠标悬停在比例滑动条上时的实时查表探测结果（纯只读）。
/// </summary>
public sealed record AspectRatioHoverProbe(
    double Ratio,
    StandardAspectRatioEntry? SnappedStandard,
    int WidthDeltaPixels,
    int HeightDeltaPixels);

/// <summary>
/// 多档位画幅光谱滑动条控件（方案 B-1）：
/// 满宽实体凹槽轨道 + 位移高亮填充段 + 滑块游标 + 真实对数坐标停靠点；
/// 刻度标签支持有限幅微调防碰撞与低优先级省略（空间足够后自动完整恢复），并支持悬停实时查表。
/// </summary>
public sealed class AspectRatioRulerControl : Control
{
    private const double TrackPadX        = 18d;
    private const double TopReadoutY      = 0d;
    private const double TrackCenterY     = 29d;
    private const double GrooveHeight     = 6d;
    private const double ThumbRadius      = 5.5d;
    private const double PhotoHalfSize    = 4.0d;
    private const double SnapThresholdPx  = 9d;
    private const double MaxLabelNudgePx  = 10d;
    private const double MinLabelGapPx    = 10d;
    private const double StopNameY        = 45d;
    private const double StopDecimalY     = 61d;

    private static readonly FontFeatureCollection TabularFeatures = FontFeatureCollection.Parse("tnum");

    public static readonly StyledProperty<AspectRatioSpectrum?> SpectrumProperty =
        AvaloniaProperty.Register<AspectRatioRulerControl, AspectRatioSpectrum?>(nameof(Spectrum));

    public static readonly StyledProperty<RasterImageSize> PrimaryPixelSizeProperty =
        AvaloniaProperty.Register<AspectRatioRulerControl, RasterImageSize>(nameof(PrimaryPixelSize));

    public static readonly StyledProperty<string?> PrimaryLabelProperty =
        AvaloniaProperty.Register<AspectRatioRulerControl, string?>(nameof(PrimaryLabel));

    public static readonly StyledProperty<string?> PhotoLabelProperty =
        AvaloniaProperty.Register<AspectRatioRulerControl, string?>(nameof(PhotoLabel));

    public static readonly StyledProperty<bool> HasCanvasProperty =
        AvaloniaProperty.Register<AspectRatioRulerControl, bool>(nameof(HasCanvas));

    public static readonly StyledProperty<int> DecimalPlacesProperty =
        AvaloniaProperty.Register<AspectRatioRulerControl, int>(nameof(DecimalPlaces), 2);

    public static readonly StyledProperty<FontFamily> FontFamilyProperty =
        TextElement.FontFamilyProperty.AddOwner<AspectRatioRulerControl>();

    public static readonly StyledProperty<IBrush?> TrackGrooveBrushProperty =
        AvaloniaProperty.Register<AspectRatioRulerControl, IBrush?>(nameof(TrackGrooveBrush));

    public static readonly StyledProperty<IBrush?> TrackBorderBrushProperty =
        AvaloniaProperty.Register<AspectRatioRulerControl, IBrush?>(nameof(TrackBorderBrush));

    public static readonly StyledProperty<IBrush?> PrimaryTextBrushProperty =
        AvaloniaProperty.Register<AspectRatioRulerControl, IBrush?>(nameof(PrimaryTextBrush));

    public static readonly StyledProperty<IBrush?> SecondaryTextBrushProperty =
        AvaloniaProperty.Register<AspectRatioRulerControl, IBrush?>(nameof(SecondaryTextBrush));

    public static readonly StyledProperty<IBrush?> TertiaryTextBrushProperty =
        AvaloniaProperty.Register<AspectRatioRulerControl, IBrush?>(nameof(TertiaryTextBrush));

    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<AspectRatioRulerControl, IBrush?>(nameof(AccentBrush));

    public static readonly StyledProperty<IBrush?> AccentForegroundBrushProperty =
        AvaloniaProperty.Register<AspectRatioRulerControl, IBrush?>(nameof(AccentForegroundBrush));

    public static readonly StyledProperty<IBrush?> SurfaceBrushProperty =
        AvaloniaProperty.Register<AspectRatioRulerControl, IBrush?>(nameof(SurfaceBrush));

    private double?               _hoverNormalizedX;
    private AspectRatioHoverProbe? _activeHoverProbe;
    private string[]              _lastVisibleStopLabels = [];

    static AspectRatioRulerControl()
    {
        AffectsRender<AspectRatioRulerControl>(
            SpectrumProperty,
            PrimaryPixelSizeProperty,
            PrimaryLabelProperty,
            PhotoLabelProperty,
            HasCanvasProperty,
            DecimalPlacesProperty,
            FontFamilyProperty,
            TrackGrooveBrushProperty,
            TrackBorderBrushProperty,
            PrimaryTextBrushProperty,
            SecondaryTextBrushProperty,
            TertiaryTextBrushProperty,
            AccentBrushProperty,
            AccentForegroundBrushProperty,
            SurfaceBrushProperty);
    }

    public AspectRatioRulerControl()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public event EventHandler<AspectRatioHoverProbe?>? HoverProbeChanged;

    public AspectRatioSpectrum? Spectrum
    {
        get => GetValue(SpectrumProperty);
        set => SetValue(SpectrumProperty, value);
    }

    public RasterImageSize PrimaryPixelSize
    {
        get => GetValue(PrimaryPixelSizeProperty);
        set => SetValue(PrimaryPixelSizeProperty, value);
    }

    public string? PrimaryLabel
    {
        get => GetValue(PrimaryLabelProperty);
        set => SetValue(PrimaryLabelProperty, value);
    }

    public string? PhotoLabel
    {
        get => GetValue(PhotoLabelProperty);
        set => SetValue(PhotoLabelProperty, value);
    }

    public bool HasCanvas
    {
        get => GetValue(HasCanvasProperty);
        set => SetValue(HasCanvasProperty, value);
    }

    public int DecimalPlaces
    {
        get => GetValue(DecimalPlacesProperty);
        set => SetValue(DecimalPlacesProperty, value);
    }

    public FontFamily FontFamily
    {
        get => GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public IBrush? TrackGrooveBrush
    {
        get => GetValue(TrackGrooveBrushProperty);
        set => SetValue(TrackGrooveBrushProperty, value);
    }

    public IBrush? TrackBorderBrush
    {
        get => GetValue(TrackBorderBrushProperty);
        set => SetValue(TrackBorderBrushProperty, value);
    }

    public IBrush? PrimaryTextBrush
    {
        get => GetValue(PrimaryTextBrushProperty);
        set => SetValue(PrimaryTextBrushProperty, value);
    }

    public IBrush? SecondaryTextBrush
    {
        get => GetValue(SecondaryTextBrushProperty);
        set => SetValue(SecondaryTextBrushProperty, value);
    }

    public IBrush? TertiaryTextBrush
    {
        get => GetValue(TertiaryTextBrushProperty);
        set => SetValue(TertiaryTextBrushProperty, value);
    }

    public IBrush? AccentBrush
    {
        get => GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
    }

    public IBrush? AccentForegroundBrush
    {
        get => GetValue(AccentForegroundBrushProperty);
        set => SetValue(AccentForegroundBrushProperty, value);
    }

    public IBrush? SurfaceBrush
    {
        get => GetValue(SurfaceBrushProperty);
        set => SetValue(SurfaceBrushProperty, value);
    }

    /// <summary>最近一次绘制中实际显示的下方档位标签集合（供自动化测试断言避让与省略逻辑）。</summary>
    internal IReadOnlyList<string> LastVisibleStopLabels => _lastVisibleStopLabels;

    /// <summary>当前生效的悬停查表结果（未悬停时为 null）。</summary>
    internal AspectRatioHoverProbe? ActiveHoverProbe => _activeHoverProbe;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SpectrumProperty || change.Property == PrimaryPixelSizeProperty)
        {
            ClearHover();
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);
        UpdateHoverAtLocalX(pos.X);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ClearHover();
    }

    /// <summary>供自动化测试按归一化位置触发悬停查表与标准档位吸附。</summary>
    internal void SetHoverAtNormalizedPosition(double? normalizedPosition)
    {
        if (normalizedPosition is null || Bounds.Width <= TrackPadX * 2d)
        {
            ClearHover();
            return;
        }

        var span = Bounds.Width - TrackPadX * 2d;
        UpdateHoverAtLocalX(TrackPadX + Math.Clamp(normalizedPosition.Value, 0d, 1d) * span);
    }

    private void UpdateHoverAtLocalX(double x)
    {
        if (Spectrum is not { Stops.Count: > 0 } spectrum || Bounds.Width <= TrackPadX * 2d)
        {
            ClearHover();
            return;
        }

        var leftX = TrackPadX;
        var span  = Bounds.Width - TrackPadX * 2d;
        var rawT  = Math.Clamp((x - leftX) / span, 0d, 1d);
        var rawX  = leftX + rawT * span;

        // 若指针贴近某个标准画幅停靠点，自动吸附到该停靠点以精准查表
        AspectRatioSpectrumStop? snapped = null;
        var bestDist = double.PositiveInfinity;
        for (var i = 0; i < spectrum.Stops.Count; i++)
        {
            var stop  = spectrum.Stops[i];
            var stopX = leftX + stop.NormalizedPosition * span;
            var dist  = Math.Abs(rawX - stopX);
            if (dist <= SnapThresholdPx && dist < bestDist)
            {
                bestDist = dist;
                snapped  = stop;
            }
        }

        var effectiveT = snapped?.NormalizedPosition ?? rawT;
        var ratio = snapped is not null
            ? snapped.Entry.Ratio
            : AspectRatioAnalyzer.InverseRulerPosition(effectiveT, spectrum.MinRatio, spectrum.MaxRatio);
        var (deltaW, deltaH) = AspectRatioAnalyzer.ComputePixelDeltasForRatio(PrimaryPixelSize, ratio);

        var nextProbe = new AspectRatioHoverProbe(ratio, snapped?.Entry, deltaW, deltaH);
        var changed = !_hoverNormalizedX.HasValue
                      || Math.Abs(_hoverNormalizedX.Value - effectiveT) > 1e-4
                      || !Equals(_activeHoverProbe, nextProbe);
        if (!changed)
        {
            return;
        }

        _hoverNormalizedX = effectiveT;
        _activeHoverProbe = nextProbe;
        InvalidateVisual();
        HoverProbeChanged?.Invoke(this, nextProbe);
    }

    private void ClearHover()
    {
        if (!_hoverNormalizedX.HasValue && _activeHoverProbe is null)
        {
            return;
        }

        _hoverNormalizedX = null;
        _activeHoverProbe = null;
        InvalidateVisual();
        HoverProbeChanged?.Invoke(this, null);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width  = Bounds.Width;
        var height = Bounds.Height;
        if (width <= TrackPadX * 2d + 8d || height <= 20d)
        {
            return;
        }

        // 覆盖透明热区，确保整个滑动条区域都能稳定响应悬停查表。
        context.FillRectangle(Brushes.Transparent, new Rect(0d, 0d, width, height));

        if (Spectrum is not { Stops.Count: > 0 } spectrum)
        {
            _lastVisibleStopLabels = [];
            return;
        }

        var leftX   = TrackPadX;
        var rightX  = width - TrackPadX;
        var span    = Math.Max(1d, rightX - leftX);
        var grooveY = TrackCenterY - GrooveHeight * 0.5d;

        var grooveBrush  = TrackGrooveBrush ?? Brushes.DimGray;
        var borderBrush  = TrackBorderBrush ?? Brushes.Gray;
        var primaryBrush = PrimaryTextBrush ?? Brushes.White;
        var secondBrush  = SecondaryTextBrush ?? Brushes.LightGray;
        var mutedBrush   = TertiaryTextBrush ?? Brushes.Gray;
        var accentBrush  = AccentBrush ?? Brushes.DodgerBlue;
        var accentFg     = AccentForegroundBrush ?? Brushes.White;
        var surfaceBrush = SurfaceBrush ?? Brushes.Black;

        // 1. 实体滑动条圆角凹槽轨道（6px 高）
        var grooveRect = new Rect(leftX, grooveY, span, GrooveHeight);
        context.DrawRectangle(grooveBrush, new Pen(borderBrush, 1d), grooveRect, GrooveHeight * 0.5d, GrooveHeight * 0.5d);

        var primaryX = leftX + Math.Clamp(spectrum.PrimaryPosition, 0d, 1d) * span;
        double? photoX = spectrum.PhotoPosition is { } pPos
            ? leftX + Math.Clamp(pPos, 0d, 1d) * span
            : null;

        // 2. 位移高亮填充段（原图到模板成片，直观表达拉宽/收窄跨度）
        double? fillAnchorX = photoX ?? (spectrum.PhotoOutOfRangeDirection switch
        {
            < 0 => leftX,
            > 0 => rightX,
            _ => null,
        });
        if (fillAnchorX is { } anchor && Math.Abs(primaryX - anchor) >= 2d)
        {
            var fillStart = Math.Min(primaryX, anchor);
            var fillWidth = Math.Abs(primaryX - anchor);
            var fillRect  = new Rect(fillStart, grooveY + 0.5d, fillWidth, GrooveHeight - 1d);
            using (context.PushOpacity(0.36d))
            {
                context.DrawRectangle(accentBrush, null, fillRect, 2.5d, 2.5d);
            }

            using (context.PushOpacity(0.85d))
            {
                var linePen = new Pen(accentBrush, 2d, lineCap: PenLineCap.Round);
                context.DrawLine(linePen, new Point(fillStart + 1d, TrackCenterY), new Point(fillStart + fillWidth - 1d, TrackCenterY));
            }
        }

        // 3. 每个标准档位在轨道内外的精密停靠刻槽（真实对数落位）
        var strongTickPen = new Pen(secondBrush, 1.75d, lineCap: PenLineCap.Round);
        var subtleTickPen = new Pen(borderBrush, 1.25d, lineCap: PenLineCap.Round);

        for (var i = 0; i < spectrum.Stops.Count; i++)
        {
            var stop  = spectrum.Stops[i];
            var stopX = Math.Round(leftX + stop.NormalizedPosition * span) + 0.5d;
            var isKey = stop.IsAdjacentBound || stop.IsExactMatch;
            var pen   = isKey ? strongTickPen : subtleTickPen;
            var tickH = isKey ? 5d : 3.5d;
            var overlapsThumb = Math.Abs(stopX - primaryX) < ThumbRadius + 1.5d;
            var overlapsPhoto = photoX is not null && Math.Abs(stopX - photoX.Value) < PhotoHalfSize + 1.5d;

            if (!overlapsThumb)
            {
                var tickTop = overlapsPhoto ? TrackCenterY + PhotoHalfSize + 2d : grooveY + GrooveHeight + 1.5d;
                context.DrawLine(pen, new Point(stopX, tickTop), new Point(stopX, grooveY + GrooveHeight + 1.5d + tickH));
            }

            // 轨道内微小阻尼停靠点（避开主滑块与原图锚点）
            if (!overlapsThumb && !overlapsPhoto)
            {
                context.DrawEllipse(isKey ? secondBrush : mutedBrush, null, new Point(stopX, TrackCenterY), 1.5d, 1.5d);
            }
        }

        // 4. 悬停查表准星与指示环
        if (_hoverNormalizedX is { } hoverT)
        {
            var hoverX = leftX + hoverT * span;
            using (context.PushOpacity(0.55d))
            {
                var crossPen = new Pen(accentBrush, 1.25d, lineCap: PenLineCap.Round);
                context.DrawLine(crossPen, new Point(hoverX, grooveY - 4d), new Point(hoverX, grooveY + GrooveHeight + 6d));
            }

            context.DrawEllipse(surfaceBrush, new Pen(accentBrush, 1.75d), new Point(hoverX, TrackCenterY), 4d, 4d);
        }

        // 5. 原图空心圆角方块锚点（当原图落在当前光谱区间内时）
        if (photoX is { } px)
        {
            var photoRect = new Rect(px - PhotoHalfSize, TrackCenterY - PhotoHalfSize, PhotoHalfSize * 2d, PhotoHalfSize * 2d);
            context.DrawRectangle(surfaceBrush, new Pen(primaryBrush, 1.75d), photoRect, 1.75d, 1.75d);
        }

        // 6. 主滑块游标（Thumb：模拟精密实体滑块，带底色外圈与高光中心点）
        context.DrawEllipse(surfaceBrush, null, new Point(primaryX, TrackCenterY), ThumbRadius + 1.75d, ThumbRadius + 1.75d);
        context.DrawEllipse(accentBrush, null, new Point(primaryX, TrackCenterY), ThumbRadius, ThumbRadius);
        context.DrawEllipse(accentFg, null, new Point(primaryX, TrackCenterY), 2d, 2d);

        // 7. 轨道上方动态读数（成片 ▣ 1.41 与原图 □ 1.50，自动避让防重叠）
        DrawTopReadouts(context, spectrum, width, leftX, rightX, primaryX, photoX, primaryBrush, secondBrush, mutedBrush);

        // 8. 轨道下方多档位标准画幅双行标签（B-1 防碰撞微调 + 密集低优先级省略）
        DrawStopLabels(context, spectrum, width, leftX, span, grooveY + GrooveHeight, primaryBrush, secondBrush, mutedBrush, borderBrush);
    }

    private void DrawTopReadouts(
        DrawingContext context,
        AspectRatioSpectrum spectrum,
        double width,
        double leftX,
        double rightX,
        double primaryX,
        double? photoX,
        IBrush primaryBrush,
        IBrush secondBrush,
        IBrush mutedBrush)
    {
        var primaryText = PrimaryLabel;
        if (string.IsNullOrEmpty(primaryText))
        {
            return;
        }

        const double iconSize = 8d;
        const double iconGap  = 4d;
        var fontFamily  = FontFamily;
        var primaryType = new Typeface(fontFamily, FontStyle.Normal, FontWeight.SemiBold);
        var photoType   = new Typeface(fontFamily, FontStyle.Normal, FontWeight.Medium);

        using var primaryRun = RadicalTextRunSet.Build(primaryText, primaryType, 11d, primaryBrush, TabularFeatures);
        var primaryTotalW = iconSize + iconGap + primaryRun.Width;
        var primaryDrawX  = Math.Clamp(primaryX - primaryTotalW * 0.5d, 0d, Math.Max(0d, width - primaryTotalW));

        // 处理原图读数（区间内浮动或超出边缘时显示方向箭头提示）
        string? photoLabelText = null;
        double  photoDesiredX  = 0d;
        var     isOutOfRange   = false;
        var     arrowLeft      = false;
        var     arrowRight     = false;

        if (HasCanvas && !string.IsNullOrEmpty(PhotoLabel))
        {
            if (photoX is { } px)
            {
                photoLabelText = PhotoLabel;
                photoDesiredX  = px;
            }
            else if (spectrum.PhotoOutOfRangeDirection < 0)
            {
                photoLabelText = $"← {PhotoLabel}";
                photoDesiredX  = leftX;
                isOutOfRange   = true;
                arrowLeft      = true;
            }
            else if (spectrum.PhotoOutOfRangeDirection > 0)
            {
                photoLabelText = $"{PhotoLabel} →";
                photoDesiredX  = rightX;
                isOutOfRange   = true;
                arrowRight     = true;
            }
        }

        if (photoLabelText is null)
        {
            DrawReadoutWithIcon(context, primaryDrawX, TopReadoutY, primaryRun, primaryBrush, isFramed: HasCanvas, iconSize, iconGap);
            return;
        }

        var photoBrush = isOutOfRange ? mutedBrush : secondBrush;
        using var photoRun = RadicalTextRunSet.Build(photoLabelText, photoType, 11d, photoBrush, TabularFeatures);
        var showPhotoIcon = !arrowLeft && !arrowRight;
        var photoTotalW   = (showPhotoIcon ? iconSize + iconGap : 0d) + photoRun.Width;

        double photoDrawX;
        if (isOutOfRange)
        {
            photoDrawX = spectrum.PhotoOutOfRangeDirection < 0
                ? 0d
                : Math.Max(0d, width - photoTotalW);
        }
        else
        {
            photoDrawX = Math.Clamp(photoDesiredX - photoTotalW * 0.5d, 0d, Math.Max(0d, width - photoTotalW));
        }

        // 若两个顶部读数发生水平碰撞，双向柔和推开；实在过挤则只保留主读数
        const double readoutGap = 8d;
        var photoIsLeft = (photoX ?? photoDesiredX) < primaryX;
        if (photoIsLeft)
        {
            var overlap = (photoDrawX + photoTotalW + readoutGap) - primaryDrawX;
            if (overlap > 0d)
            {
                var pushLeft  = Math.Min(overlap * 0.6d, photoDrawX);
                var pushRight = Math.Min(overlap - pushLeft, Math.Max(0d, width - primaryTotalW - primaryDrawX));
                photoDrawX   -= pushLeft;
                primaryDrawX += pushRight;
            }
        }
        else
        {
            var overlap = (primaryDrawX + primaryTotalW + readoutGap) - photoDrawX;
            if (overlap > 0d)
            {
                var pushRight = Math.Min(overlap * 0.6d, Math.Max(0d, width - photoTotalW - photoDrawX));
                var pushLeft  = Math.Min(overlap - pushRight, primaryDrawX);
                photoDrawX   += pushRight;
                primaryDrawX -= pushLeft;
            }
        }

        var stillOverlaps = photoDrawX < primaryDrawX + primaryTotalW + 4d
                            && primaryDrawX < photoDrawX + photoTotalW + 4d;
        if (!stillOverlaps)
        {
            if (showPhotoIcon)
            {
                DrawReadoutWithIcon(context, photoDrawX, TopReadoutY, photoRun, photoBrush, isFramed: false, iconSize, iconGap);
            }
            else
            {
                photoRun.Draw(context, new Point(photoDrawX, TopReadoutY), photoBrush);
            }
        }

        DrawReadoutWithIcon(context, primaryDrawX, TopReadoutY, primaryRun, primaryBrush, isFramed: HasCanvas, iconSize, iconGap);
    }

    private static void DrawReadoutWithIcon(
        DrawingContext context,
        double x,
        double y,
        RadicalTextRunSet run,
        IBrush brush,
        bool isFramed,
        double iconSize,
        double iconGap)
    {
        var iconY = y + Math.Max(0d, (run.Height - iconSize) * 0.5d);
        var outer = new Rect(x + 0.5d, iconY + 0.5d, iconSize - 1d, iconSize - 1d);
        context.DrawRectangle(null, new Pen(brush, 1.15d), outer, 1.5d, 1.5d);
        if (isFramed)
        {
            var inner = new Rect(x + 2.5d, iconY + 2.5d, iconSize - 5d, iconSize - 5d);
            context.DrawRectangle(null, new Pen(brush, 1d), inner, 0.5d, 0.5d);
        }

        run.Draw(context, new Point(x + iconSize + iconGap, y), brush);
    }

    private sealed class StopLabelCandidate : IDisposable
    {
        public StopLabelCandidate(
            AspectRatioSpectrumStop stop,
            int index,
            int priority,
            double anchorX,
            RadicalTextRunSet nameRun,
            RadicalTextRunSet decimalRun,
            IBrush nameBrush,
            IBrush decimalBrush)
        {
            Stop         = stop;
            Index        = index;
            Priority     = priority;
            AnchorX      = anchorX;
            NameRun      = nameRun;
            DecimalRun   = decimalRun;
            NameBrush    = nameBrush;
            DecimalBrush = decimalBrush;
            BoxWidth     = Math.Max(nameRun.Width, decimalRun.Width);
            CenterX      = anchorX;
            IsIncluded   = true;
        }

        public AspectRatioSpectrumStop Stop         { get; }
        public int                     Index        { get; }
        public int                     Priority     { get; }
        public double                  AnchorX      { get; }
        public RadicalTextRunSet       NameRun      { get; }
        public RadicalTextRunSet       DecimalRun   { get; }
        public IBrush                  NameBrush    { get; }
        public IBrush                  DecimalBrush { get; }
        public double                  BoxWidth     { get; }
        public double                  CenterX      { get; set; }
        public bool                    IsIncluded   { get; set; }

        public void Dispose()
        {
            NameRun.Dispose();
            DecimalRun.Dispose();
        }
    }

    private void DrawStopLabels(
        DrawingContext context,
        AspectRatioSpectrum spectrum,
        double width,
        double leftX,
        double span,
        double grooveBottomY,
        IBrush primaryBrush,
        IBrush secondBrush,
        IBrush mutedBrush,
        IBrush borderBrush)
    {
        var fontFamily = FontFamily;
        var keyNameTf  = new Typeface(fontFamily, FontStyle.Normal, FontWeight.SemiBold);
        var refNameTf  = new Typeface(fontFamily, FontStyle.Normal, FontWeight.Medium);
        var decTf      = new Typeface(fontFamily, FontStyle.Normal, FontWeight.Normal);
        var decimals   = Math.Clamp(DecimalPlaces, 2, 3);

        var candidates = new List<StopLabelCandidate>(spectrum.Stops.Count);
        try
        {
            for (var i = 0; i < spectrum.Stops.Count; i++)
            {
                var stop    = spectrum.Stops[i];
                var anchorX = leftX + stop.NormalizedPosition * span;
                var isEdge  = i == 0 || i == spectrum.Stops.Count - 1;

                // 优先级：紧邻左右界（与下方卡片一一对应）> 轨道首尾端点 > 内部命中档 > 其余外侧参考档
                var priority = stop.IsAdjacentBound ? 3
                    : isEdge ? 2
                    : stop.IsExactMatch ? 1
                    : 0;

                var isKey      = stop.IsAdjacentBound || stop.IsExactMatch;
                var nameBrush  = stop.IsAdjacentBound ? primaryBrush : stop.IsExactMatch ? secondBrush : mutedBrush;
                var decBrush   = isKey ? secondBrush : mutedBrush;
                var nameTf     = isKey ? keyNameTf : refNameTf;
                var decText    = AspectRatioAnalyzer.FormatDecimal(stop.Entry.Ratio, decimals);

                var nameRun = RadicalTextRunSet.Build(stop.Entry.Label, nameTf, 11d, nameBrush, TabularFeatures);
                var decRun  = RadicalTextRunSet.Build(decText, decTf, 10d, decBrush, TabularFeatures);

                candidates.Add(new StopLabelCandidate(stop, i, priority, anchorX, nameRun, decRun, nameBrush, decBrush));
            }

            // B-1：先对全部候选标签进行有限幅微调（≤ MaxLabelNudgePx）；若密集处仍无法避免重叠，则按优先级逐步省略低优先级标签。
            ResolveLabelPositionsWithOmission(candidates, width);

            var visibleNames = new List<string>(candidates.Count);
            var leaderPen    = new Pen(borderBrush, 1d, lineCap: PenLineCap.Round);

            for (var i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (!c.IsIncluded)
                {
                    continue;
                }

                visibleNames.Add(c.Stop.Entry.Label);

                // 若标签被防碰撞逻辑向侧面微调超过 2.5px，绘制精细引导斜线指向精确刻度槽
                if (Math.Abs(c.CenterX - c.AnchorX) > 2.5d)
                {
                    context.DrawLine(
                        leaderPen,
                        new Point(c.AnchorX, grooveBottomY + 6.5d),
                        new Point(c.CenterX, StopNameY - 1.5d));
                }

                var nameX = Math.Clamp(c.CenterX - c.NameRun.Width * 0.5d, 0d, Math.Max(0d, width - c.NameRun.Width));
                var decX  = Math.Clamp(c.CenterX - c.DecimalRun.Width * 0.5d, 0d, Math.Max(0d, width - c.DecimalRun.Width));
                c.NameRun.Draw(context, new Point(nameX, StopNameY), c.NameBrush);
                c.DecimalRun.Draw(context, new Point(decX, StopDecimalY), c.DecimalBrush);
            }

            _lastVisibleStopLabels = [.. visibleNames];
        }
        finally
        {
            for (var i = 0; i < candidates.Count; i++)
            {
                candidates[i].Dispose();
            }
        }
    }

    private static void ResolveLabelPositionsWithOmission(List<StopLabelCandidate> candidates, double totalWidth)
    {
        var active = new List<StopLabelCandidate>(candidates.Count);

        while (true)
        {
            active.Clear();
            for (var i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].IsIncluded)
                {
                    active.Add(candidates[i]);
                }
            }

            if (active.Count <= 1)
            {
                if (active.Count == 1)
                {
                    var half = active[0].BoxWidth * 0.5d;
                    active[0].CenterX = Math.Clamp(active[0].AnchorX, half, Math.Max(half, totalWidth - half));
                }

                return;
            }

            // 初始化至真实锚点并约束在可见宽度内
            for (var i = 0; i < active.Count; i++)
            {
                var half = active[i].BoxWidth * 0.5d;
                active[i].CenterX = Math.Clamp(active[i].AnchorX, half, Math.Max(half, totalWidth - half));
            }

            // 最多 4 轮有限幅双向松弛微调（每项偏离自身真实锚点不超过 MaxLabelNudgePx）
            for (var pass = 0; pass < 4; pass++)
            {
                var anyAdjusted = false;
                for (var i = 0; i < active.Count - 1; i++)
                {
                    var left   = active[i];
                    var right  = active[i + 1];
                    var minGap = (left.BoxWidth + right.BoxWidth) * 0.5d + MinLabelGapPx;
                    var delta  = right.CenterX - left.CenterX;
                    if (delta >= minGap - 0.25d)
                    {
                        continue;
                    }

                    var needed    = minGap - delta;
                    var leftMin   = Math.Max(left.BoxWidth * 0.5d, left.AnchorX - MaxLabelNudgePx);
                    var rightMax  = Math.Min(totalWidth - right.BoxWidth * 0.5d, right.AnchorX + MaxLabelNudgePx);
                    var roomLeft  = Math.Max(0d, left.CenterX - leftMin);
                    var roomRight = Math.Max(0d, rightMax - right.CenterX);
                    var moveLeft  = Math.Min(needed * 0.5d, roomLeft);
                    var moveRight = Math.Min(needed - moveLeft, roomRight);
                    if (moveLeft + moveRight < needed)
                    {
                        moveLeft = Math.Min(needed - moveRight, roomLeft);
                    }

                    if (moveLeft > 0.05d || moveRight > 0.05d)
                    {
                        left.CenterX  -= moveLeft;
                        right.CenterX += moveRight;
                        anyAdjusted    = true;
                    }
                }

                if (!anyAdjusted)
                {
                    break;
                }
            }

            // 检查是否仍有冲突；若有，找出最拥挤的一对并省略优先级较低的标签，随后重算。
            StopLabelCandidate? dropTarget = null;
            var worstOverlap               = 0d;

            for (var i = 0; i < active.Count - 1; i++)
            {
                var left    = active[i];
                var right   = active[i + 1];
                var minGap  = (left.BoxWidth + right.BoxWidth) * 0.5d + MinLabelGapPx;
                var overlap = minGap - (right.CenterX - left.CenterX);
                if (overlap > 0.5d && overlap > worstOverlap)
                {
                    worstOverlap = overlap;
                    if (left.Priority != right.Priority)
                    {
                        dropTarget = left.Priority < right.Priority ? left : right;
                    }
                    else
                    {
                        // 同优先级时优先保留靠近两端或更靠近邻近卡的，省略偏内部一项
                        dropTarget = right;
                    }
                }
            }

            if (dropTarget is null)
            {
                return;
            }

            dropTarget.IsIncluded = false;
        }
    }
}
