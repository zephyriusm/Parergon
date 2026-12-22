using System.Globalization;
using Parergon.App.Models.Fonts;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using TextAlignment = Parergon.App.Models.Templates.Documents.TextAlignment;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Converts the evaluated container tree to the existing Native pixel contract.
/// Semantic placement geometry stays in Layout; Native receives an ordered
/// physical paint layer and does not interpret container layout or resources.
/// </summary>
public sealed partial class ContainerNativePlanBuilder(
    ContainerPlacementResolver placementResolver,
    FontRegistry fonts,
    LogoRegistry logos,
    ITextMeasurementService textMeasurement,
    LogoContentBoundsReader? logoContentBounds = null)
{
    // Legacy evaluated fixtures omit fallback declarations. Preserve their
    // explicit empty policy; v8 carries its resolved ordered faces in paint.
    private static readonly NativeFontFallbacks RequiredGlyphs = new([], []);

    private readonly ContainerPlacementResolver _placements =
        placementResolver ?? throw new ArgumentNullException(nameof(placementResolver));

    private readonly FontRegistry _fonts = fonts ?? throw new ArgumentNullException(nameof(fonts));
    private readonly LogoRegistry _logos = logos ?? throw new ArgumentNullException(nameof(logos));

    private readonly ITextMeasurementService _text =
        textMeasurement ?? throw new ArgumentNullException(nameof(textMeasurement));

    private LogoContentBoundsReader? _logoContentBounds = logoContentBounds;

    private LogoContentBoundsReader LogoContentBounds =>
        LazyInitializer.EnsureInitialized(ref _logoContentBounds, static () => new LogoContentBoundsReader());

    public ContainerNativePlan Build(ContainerPaintDocument document, ContainerOutputContext output)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Build(ValidatedPaintDocument.Validate(document), output);
    }

    public ContainerNativePlan Build(ValidatedPaintDocument validated, ContainerOutputContext output)
    {
        ArgumentNullException.ThrowIfNull(validated);
        ArgumentNullException.ThrowIfNull(output);

        var document    = validated.Document;
        var leaves      = new Dictionary<string, ContainerLeafPaint>(document.Leaves, StringComparer.Ordinal);
        var decorations = new Dictionary<string, ContainerDecoration>(document.Decorations, StringComparer.Ordinal);
        var separators  = new Dictionary<string, ArgbColor>(document.SeparatorColors, StringComparer.Ordinal);
        var glyphs      = new Dictionary<string, ContainerTextPaint>(document.GlyphSeparators, StringComparer.Ordinal);

        var (layout, measurer) = FitsText
            ? ResolveFitting(validated.Layout, output, leaves)
            : ResolveRaw(validated.Layout, output, leaves);
        var commands = new List<NativeInfoBarItem>();
        var k        = output.PixelsPerDu;
        foreach (var placement in layout.Placements)
        {
            if (!placement.Bounds.HasArea || !placement.Clip.HasArea)
            {
                continue;
            }

            var path          = $"placements[{placement.Id}]";
            var placementClip = placement.Bounds.Intersect(placement.Clip);
            if (!placementClip.HasArea)
            {
                continue;
            }

            Paint(placement.Root, path, placementClip);
        }

        // The legacy Native contract names its physical content layer an
        // overlay. All semantic frame/overlay rules were resolved above; frame
        // borders and info bars are transparent so the canvas background shows through.
        const string paintLayer = "container-paint";
        var          canvasRect = new PixelRect(0, 0, layout.CanvasPixelSize.Width, layout.CanvasPixelSize.Height);
        var          none       = new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
        var innerPhotoXDu = layout.OuterPadLeftPx == 0 ? layout.Photo.X : layout.Photo.X - layout.OuterPadLeftPx / k;
        var innerPhotoYDu = layout.OuterPadTopPx == 0 ? layout.Photo.Y : layout.Photo.Y - layout.OuterPadTopPx / k;
        var photoPixels = new PixelRect(
            checked(layout.OuterPadLeftPx + (int)Math.Floor(innerPhotoXDu * k)),
            checked(layout.OuterPadTopPx + (int)Math.Floor(innerPhotoYDu * k)),
            output.TargetPhotoSize.Width, output.TargetPhotoSize.Height);
        var nativeLayout = new NativeResolvedLayout(layout.CanvasPixelSize, photoPixels,
            new NativeResolvedFrame(none, none, none, none),
            commands.Count == 0
                ? []
                : Array.AsReadOnly(new[] { new NativeResolvedOverlay(paintLayer, canvasRect, paintLayer) }));
        var nativeSourceCrop = output.SourceCrop is { IsFullFrame: false } crop
            ? new NativeNormalizedCropRect(crop.X, crop.Y, crop.Width, crop.Height)
            : null;
        var composition = new NativeCompositionPlan(nativeLayout,
            commands.Count == 0
                ? []
                : Array.AsReadOnly(new[] { new NativeInfoBarPlan(paintLayer, null, commands.AsReadOnly()) }),
            document.Background ??
            new NativeBackgroundPlan(NativeBackgroundMode.Solid, 0) { SolidColor = document.CanvasColor },
            new NativePhotoPlan(Math.Min(document.PhotoCornerRadiusDu * k,
                    Math.Min(output.TargetPhotoSize.Width, output.TargetPhotoSize.Height) / 2d),
                nativeSourceCrop,
                ResolvePhotoShadow(document.PhotoShadowDu, k)));
        return new ContainerNativePlan(output, layout, composition);

        string CommandId() => "paint-" + commands.Count.ToString(CultureInfo.InvariantCulture);

        void Paint(LayoutBox box, string path, DuRect placementClip)
        {
            if (!box.Participates || !box.Bounds.HasArea || !box.Clip.HasArea)
            {
                return;
            }

            path += "/" + box.NodeId;
            if (decorations.TryGetValue(box.NodeId, out var decoration))
            {
                Decorate(box, decoration, path, placementClip);
            }

            if (leaves.TryGetValue(box.NodeId, out var content))
            {
                var clip = ToPixels(box.Clip, k);
                if (content is ContainerTextPaint text)
                {
                    DrawText(measurer.Texts[box.NodeId], text, box.Bounds, box.Clip);
                }
                else if (content is ContainerGraphicPaint graphic)
                {
                    var logo  = measurer.Graphics[box.NodeId];
                    var ratio = (double)logo.IntrinsicSize.WidthPx / (double)logo.IntrinsicSize.HeightPx;
                    var contentBounds = logo.Format is LogoFormat.Png or LogoFormat.Jpeg
                        ? LogoContentBounds.Read(logo)
                        : LogoVerticalContentBounds.Full;
                    if (ResolveGraphicImageRect(box.Bounds, box.Clip, ratio, k, contentBounds) is { HasArea: true } image)
                    {
                        var preserveColor = graphic.PreserveColor || graphic.TintColor is null;
                        commands.Add(new NativeLogoInfoBarItem(CommandId(), ToPixels(image, k), clip,
                            new NativeResolvedLogo(logo.AssetId, logo.AbsolutePath, MapFormat(logo.Format),
                                new NativeLogoIntrinsicSize(logo.IntrinsicSize.WidthPx, logo.IntrinsicSize.HeightPx))
                            {
                                PreserveColor = preserveColor,
                                TintColor     = preserveColor ? null : graphic.TintColor,
                                Opacity       = graphic.Opacity == 1 ? null : graphic.Opacity,
                            }));
                    }
                }
                else if (content is ContainerRectanglePaint rectangle)
                {
                    var bounds = box.Bounds;
                    if (rectangle.StrokeWidthDu is { } stroke)
                    {
                        if (!double.IsFinite(stroke) || stroke < 0)
                        {
                            throw new ContainerLayoutException(path, "Rule width must be finite and nonnegative.");
                        }

                        bounds = rectangle.HorizontalRule
                            ? new DuRect(bounds.X, bounds.Y + (bounds.Height - Math.Min(stroke, bounds.Height)) / 2,
                                bounds.Width, Math.Min(stroke, bounds.Height))
                            : new DuRect(bounds.X + (bounds.Width - Math.Min(stroke, bounds.Width)) / 2, bounds.Y,
                                Math.Min(stroke, bounds.Width), bounds.Height);
                    }

                    Rectangle(bounds, box.Clip, rectangle.Color, path);
                }
            }

            foreach (var child in box.Children)
            {
                Paint(child, path, placementClip);
            }

            var visibleSeparators = box.Separators.Where(separator => separator.HasArea).ToArray();
            if (visibleSeparators.Length > 0)
            {
                var kind = document.SeparatorKinds.GetValueOrDefault(box.NodeId, LayoutSeparatorKind.Line);
                if (kind == LayoutSeparatorKind.Glyph || glyphs.ContainsKey(box.NodeId))
                {
                    if (!glyphs.TryGetValue(box.NodeId, out var glyph))
                    {
                        throw new ContainerLayoutException(path,
                            "A generated separator requires evaluated line or glyph paint.");
                    }

                    var prepared = measurer.PrepareText(box.NodeId, glyph);
                    foreach (var separator in visibleSeparators)
                    {
                        var textBox = new DuRect(separator.X + (separator.Width - prepared.NaturalSize.Width) / 2,
                            separator.Y + (separator.Height - prepared.NaturalSize.Height) / 2,
                            prepared.NaturalSize.Width, prepared.NaturalSize.Height);
                        DrawText(prepared, glyph, textBox, box.Clip);
                    }
                }
                else
                {
                    if (!separators.TryGetValue(box.NodeId, out var color))
                    {
                        throw new ContainerLayoutException(path,
                            "A generated separator requires evaluated line or glyph paint.");
                    }

                    if (color.Alpha != 0 && box.Clip.HasArea)
                    {
                        switch (kind)
                        {
                            case LayoutSeparatorKind.Dot:
                                foreach (var separator in visibleSeparators)
                                {
                                    var physical = ToPixels(separator, k);
                                    commands.Add(new NativeDividerInfoBarItem(CommandId(), physical,
                                        ToPixels(box.Clip, k),
                                        color,
                                        new NativeRectangleDecoration(
                                            CornerRadiusPx: Math.Min(physical.Width, physical.Height) / 2.0)));
                                }

                                break;
                            case LayoutSeparatorKind.Cross:
                                var     crossPath  = CrossConnectorSvgPath();
                                var     opaqueTint = new ArgbColor(255, color.Red, color.Green, color.Blue);
                                double? opacity    = color.Alpha == 255 ? null : color.Alpha / 255.0;
                                foreach (var separator in visibleSeparators)
                                {
                                    var physical = ToPixels(separator, k);
                                    if (Math.Round(physical.Width) < 1 || Math.Round(physical.Height) < 1)
                                    {
                                        continue;
                                    }

                                    commands.Add(new NativeLogoInfoBarItem(CommandId(), physical, ToPixels(box.Clip, k),
                                        new NativeResolvedLogo("connector.cross", crossPath, NativeLogoFormat.Svg,
                                            new NativeLogoIntrinsicSize(24, 24))
                                        {
                                            PreserveColor = false, TintColor = opaqueTint, Opacity = opacity,
                                        }));
                                }

                                break;
                            default:
                                foreach (var separator in visibleSeparators)
                                {
                                    Rectangle(separator, box.Clip, color, path + ".separator");
                                }

                                break;
                        }
                    }
                }
            }
        }

        void DrawText(MeasuredText prepared, ContainerTextPaint text, DuRect bounds, DuRect clip)
        {
            var y = bounds.Y * k;
            foreach (var line in prepared.Lines)
            {
                if (!string.IsNullOrWhiteSpace(line.Text) && line.Metrics.GlyphCount > 0)
                {
                    var leftPadding = Math.Max(0, -line.Metrics.InkBounds.LeftPx);
                    var width = line.Metrics.AdvanceWidthPx + leftPadding
                                                            + Math.Max(0,
                                                                line.Metrics.InkBounds.RightPx -
                                                                line.Metrics.AdvanceWidthPx);
                    if (width > 0)
                    {
                        var freeWidth = bounds.Width * k - width;
                        var offset = text.Alignment switch
                        {
                            TextAlignment.Left => 0,
                            TextAlignment.Center => freeWidth / 2,
                            TextAlignment.Right => freeWidth,
                            _ => throw new ContainerLayoutException("text.alignment",
                                "Unsupported paragraph alignment."),
                        };
                        commands.Add(new NativeTextInfoBarItem(CommandId(),
                            new ContentPixelRect(bounds.X * k + offset + leftPadding, y + line.TopPaddingPx, width,
                                line.Metrics.LineHeightPx),
                            ToPixels(clip, k), line.Text, prepared.Font.AbsolutePath, text.Color, prepared.FontSizePx,
                            prepared.Font.FreeTypeFaceIndex, text.SyntheticItalic, text.SyntheticBold,
                            FontFallbacks: text.FontFallbacks ?? RequiredGlyphs));
                    }
                }

                y += line.HeightPx;
            }
        }

        void Decorate(LayoutBox box, ContainerDecoration decoration, string path, DuRect placementClip)
        {
            if (!double.IsFinite(decoration.CornerRadiusDu) || decoration.CornerRadiusDu < 0
                                                            || !double.IsFinite(decoration.StrokeWidthDu) ||
                                                            decoration.StrokeWidthDu < 0)
            {
                throw new ContainerLayoutException(path, "Decoration lengths must be non-negative and finite.");
            }

            var transparent = new ArgbColor(0, 0, 0, 0);
            var fill        = decoration.Background ?? transparent;
            var stroke      = decoration.Stroke;
            if (fill.Alpha == 0 && (stroke is null || stroke.Value.Alpha == 0 || decoration.StrokeWidthDu == 0))
            {
                return;
            }

            var useExpandedBorderBounds =
                box.BorderWidth > 0 && stroke is { Alpha: > 0 } && decoration.StrokeWidthDu > 0;
            var paintBounds = useExpandedBorderBounds ? box.ResolveBorderOuterBounds(placementClip) : box.Bounds;
            var paintClip   = useExpandedBorderBounds ? placementClip : box.Clip;
            if (!paintBounds.HasArea || !paintClip.HasArea)
            {
                return;
            }

            var limit = Math.Min(paintBounds.Width, paintBounds.Height) / 2;
            commands.Add(new NativeDividerInfoBarItem(CommandId(), ToPixels(paintBounds, k), ToPixels(paintClip, k),
                fill,
                new NativeRectangleDecoration(Math.Min(decoration.CornerRadiusDu, limit) * k,
                    stroke is null ? 0 : Math.Min(decoration.StrokeWidthDu, limit) * k, stroke)));
        }

        void Rectangle(DuRect bounds, DuRect clip, ArgbColor color, string path)
        {
            if (color.Alpha == 0 || !bounds.HasArea || !clip.HasArea)
            {
                return;
            }

            var physical = ToPixels(bounds, k);
            commands.Add(new NativeDividerInfoBarItem(CommandId(), physical, ToPixels(clip, k), color,
                new NativeRectangleDecoration()));
        }
    }

    internal static DuRect? ResolveGraphicImageRect(
        DuRect boxBounds,
        DuRect boxClip,
        double ratio,
        double pixelsPerDu,
        LogoVerticalContentBounds contentBounds)
    {
        var width  = Math.Min(boxBounds.Width, boxBounds.Height * ratio);
        var height = width / ratio;
        var defaultImage = new DuRect(
            boxBounds.X + (boxBounds.Width - width) / 2d,
            boxBounds.Y + (boxBounds.Height - height) / 2d,
            width,
            height);
        if (!defaultImage.HasArea)
        {
            return null;
        }

        var center = contentBounds.Center;
        if (!double.IsFinite(pixelsPerDu) || pixelsPerDu <= 0d
            || !double.IsFinite(center) || Math.Abs(center - 0.5d) <= 1e-4d
            || center is <= 0d or >= 1d)
        {
            return defaultImage;
        }

        // 以槽位与裁剪盒的交集作为安全包络，确保不透明白底不会越出自身槽位遮挡相邻节点。
        var available = boxBounds.Intersect(boxClip);
        if (!available.HasArea)
        {
            return defaultImage;
        }

        var availTopPx    = Math.Ceiling(available.Y * pixelsPerDu);
        var availBottomPx = Math.Floor(available.Bottom * pixelsPerDu);
        var availHeightPx = availBottomPx - availTopPx;
        if (availHeightPx < 1d)
        {
            return defaultImage;
        }

        var availTopDu    = availTopPx / pixelsPerDu;
        var availBottomDu = availBottomPx / pixelsPerDu;
        var boxCenterY    = boxBounds.Y + boxBounds.Height / 2d;
        var targetCenterY = boxCenterY > availTopDu && boxCenterY < availBottomDu
            ? boxCenterY
            : (availTopPx + availBottomPx) / (2d * pixelsPerDu);

        var upperDu   = targetCenterY - availTopDu;
        var lowerDu   = availBottomDu - targetCenterY;
        var maxHeight = Math.Min(upperDu / center, lowerDu / (1d - center));
        if (height > maxHeight)
        {
            var scale = maxHeight / height;
            width  *= scale;
            height *= scale;
        }

        var wPx = Math.Round(width * pixelsPerDu, MidpointRounding.AwayFromZero);
        var hPx = Math.Round(height * pixelsPerDu, MidpointRounding.AwayFromZero);
        if (wPx < 1d || hPx < 1d)
        {
            return null;
        }

        if (hPx > availHeightPx)
        {
            var scale = availHeightPx / (height * pixelsPerDu);
            width  *= scale;
            height *= scale;
            wPx     = Math.Round(width * pixelsPerDu, MidpointRounding.AwayFromZero);
            hPx     = Math.Round(height * pixelsPerDu, MidpointRounding.AwayFromZero);
            if (wPx < 1d || hPx < 1d)
            {
                return null;
            }
        }

        var heightPx      = height * pixelsPerDu;
        var maxLogicTopPx = Math.Max(availTopPx, availBottomPx - heightPx);
        var topPx         = Math.Clamp((targetCenterY - height * center) * pixelsPerDu, availTopPx, maxLogicTopPx);

        // 严格对齐 C++ resolve_raster_bounds 的中心锚定取整规则，防止光栅化结果溢出安全边界 1 px。
        var halfDelta  = (heightPx - hPx) * 0.5d;
        var yPx        = Math.Round(topPx + halfDelta, MidpointRounding.AwayFromZero);
        var clampedYPx = Math.Clamp(yPx, availTopPx, Math.Max(availTopPx, availBottomPx - hPx));
        if (clampedYPx != yPx)
        {
            topPx = Math.Clamp(clampedYPx - halfDelta, availTopPx, maxLogicTopPx);
        }

        var left = boxBounds.X + (boxBounds.Width - width) / 2d;
        var top  = topPx / pixelsPerDu;
        return new DuRect(left, top, width, height);
    }

    private static ContentPixelRect ToPixels(DuRect rect, double k) =>
        new(rect.X * k, rect.Y * k, rect.Width * k, rect.Height * k);

    private static string CrossConnectorSvgPath()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "assets", "connectors", "cross.svg");
        if (!File.Exists(path))
        {
            throw new ContainerLayoutException("separator.cross", $"Connector asset '{path}' does not exist.");
        }

        return path;
    }

    private static NativeLogoFormat MapFormat(LogoFormat format) => format switch
    {
        LogoFormat.Png => NativeLogoFormat.Png,
        LogoFormat.Svg => NativeLogoFormat.Svg,
        LogoFormat.Jpeg => NativeLogoFormat.Jpeg,
        _ => throw new ContainerLayoutException("graphic", "Unsupported registered graphic format."),
    };

    private sealed class PaintMeasurer(
        IReadOnlyDictionary<string, ContainerLeafPaint> leaves,
        ContainerOutputContext output,
        FontRegistry fonts,
        LogoRegistry logos,
        ITextMeasurementService measurement) : ILayoutLeafMeasurer
    {
        public Dictionary<string, MeasuredText> Texts
        {
            get;
        } = new(StringComparer.Ordinal);

        public Dictionary<string, ResolvedLogo> Graphics
        {
            get;
        } = new(StringComparer.Ordinal);

        public LayoutLeafMeasurement Measure(LayoutLeaf leaf)
        {
            try
            {
                return MeasureCore(leaf);
            }
            catch (Exception exception) when (exception is InvalidOperationException
                                              || exception is ArgumentException and not ContainerLayoutException)
            {
                throw new ContainerLayoutException($"nodes[{leaf.Id}]", exception.Message, exception);
            }
        }

        public MeasuredText PrepareText(string id, ContainerTextPaint text)
        {
            if (Texts.TryGetValue(id, out var prepared))
            {
                return prepared;
            }

            var path       = $"nodes[{id}]";
            var face       = text.ResolvedFont ?? fonts.ResolveRequired(text.FontId);
            var fontSizePx = output.ResolveFontSizeDu(text.FontSize, path + ".fontSize") * output.PixelsPerDu;
            if (!double.IsFinite(fontSizePx) || fontSizePx <= 0)
            {
                throw new ContainerLayoutException(path + ".fontSize",
                    "Physical font size must be positive and finite.");
            }

            if (text.LineHeightMultiplier is { } multiplier && (!double.IsFinite(multiplier) || multiplier <= 0))
            {
                throw new ContainerLayoutException(path + ".lineHeight",
                    "Line height multiplier must be positive and finite.");
            }

            if (!Enum.IsDefined(text.Alignment))
            {
                throw new ContainerLayoutException(path + ".alignment", "Unsupported paragraph alignment.");
            }

            var lines = text.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n')
                .Select(line => new TextLine(line, measurement.Measure(face.AbsolutePath,
                        line.Length == 0 ? " " : line, fontSizePx, face.FreeTypeFaceIndex,
                        text.SyntheticItalic, text.SyntheticBold, text.FontFallbacks ?? RequiredGlyphs),
                    text.LineHeightMultiplier is { } value ? value * fontSizePx : null)).ToArray();
            var width = string.IsNullOrWhiteSpace(text.Text)
                ? 0
                : lines.Max(line =>
                    line.Metrics.AdvanceWidthPx + Math.Max(0, -line.Metrics.InkBounds.LeftPx)
                                                + Math.Max(0,
                                                    line.Metrics.InkBounds.RightPx - line.Metrics.AdvanceWidthPx));
            prepared = new MeasuredText(face, fontSizePx, Array.AsReadOnly(lines),
                new DuSize(width / output.PixelsPerDu, lines.Sum(line => line.HeightPx) / output.PixelsPerDu));
            Texts.Add(id, prepared);
            return prepared;
        }

        private LayoutLeafMeasurement MeasureCore(LayoutLeaf leaf)
        {
            var path = $"nodes[{leaf.Id}]";
            if (!leaves.TryGetValue(leaf.Id, out var content))
            {
                if (leaf.Kind == LayoutLeafKind.Spacer)
                {
                    return new(DuSize.Zero, false);
                }

                throw new ContainerLayoutException(path, "A visible leaf has no evaluated paint content.");
            }

            if (content is ContainerTextPaint text)
            {
                if (string.IsNullOrWhiteSpace(text.Text) && leaf.EmptyBehavior == LayoutEmptyBehavior.Collapse)
                {
                    return new(DuSize.Zero, false);
                }

                var prepared = PrepareText(leaf.Id, text);
                return new(prepared.NaturalSize, !string.IsNullOrWhiteSpace(text.Text));
            }

            if (content is ContainerGraphicPaint graphic)
            {
                if (!Graphics.ContainsKey(leaf.Id))
                {
                    if (!double.IsFinite(graphic.Opacity) || graphic.Opacity is < 0 or > 1)
                    {
                        throw new ContainerLayoutException(path + ".opacity",
                            "Graphic opacity must be finite in 0..1.");
                    }

                    Graphics.Add(leaf.Id, graphic.ResolvedResource ?? logos.ResolveRequired(graphic.AssetId));
                }

                return new(graphic.DesignSize);
            }

            if (content is ContainerRectanglePaint rectangle)
            {
                return new(rectangle.Size, leaf.Kind == LayoutLeafKind.Content);
            }

            throw new ContainerLayoutException(path, "Unsupported evaluated leaf paint.");
        }
    }

    private sealed record TextLine(string Text, TextMeasurement Metrics, double? ExplicitLineHeight = null)
    {
        public double TopPaddingPx => Metrics.InkBounds.HasInk
            ? Math.Max(0, -Metrics.InkBounds.TopPx - Metrics.AscenderPx)
            : 0;

        public double HeightPx => ExplicitLineHeight ?? TopPaddingPx + Math.Max(Metrics.LineHeightPx,
            Metrics.InkBounds.HasInk ? Metrics.AscenderPx + Metrics.InkBounds.BottomPx : 0);
    }

    private sealed record MeasuredText(
        FontResource Font,
        double FontSizePx,
        IReadOnlyList<TextLine> Lines,
        DuSize NaturalSize);

    internal static NativePhotoShadow? ResolvePhotoShadow(double shadowDu, double pixelsPerDu)
    {
        if (shadowDu <= 0d)
        {
            return null;
        }

        var blurRadiusPx = shadowDu * pixelsPerDu;
        // 平滑饱和曲线：小值清透可见（6 du ≈ 0.50），12 du 约 0.60，大值柔和封顶 0.70，仅依赖 du 不受预览缩放影响。
        var opacity = Math.Clamp(0.32d + 0.38d * (1d - Math.Exp(-shadowDu / 9d)), 0d, 0.70d);
        return new NativePhotoShadow(blurRadiusPx, opacity);
    }
}
