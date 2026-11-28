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
    ITextMeasurementService textMeasurement)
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

    public ContainerNativePlan Build(ContainerPaintDocument document, ContainerOutputContext output)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(output);
        if (!double.IsFinite(document.PhotoCornerRadiusDu) || document.PhotoCornerRadiusDu < 0)
        {
            throw new ContainerLayoutException("photo.cornerRadius", "Photo radius must be non-negative and finite.");
        }

        var leaves      = new Dictionary<string, ContainerLeafPaint>(document.Leaves, StringComparer.Ordinal);
        var decorations = new Dictionary<string, ContainerDecoration>(document.Decorations, StringComparer.Ordinal);
        var surfaces    = new Dictionary<string, ArgbColor>(document.SurfaceColors, StringComparer.Ordinal);
        var separators  = new Dictionary<string, ArgbColor>(document.SeparatorColors, StringComparer.Ordinal);
        var glyphs      = new Dictionary<string, ContainerTextPaint>(document.GlyphSeparators, StringComparer.Ordinal);
        foreach (var side in document.FrameColors.Keys)
        {
            if (!Enum.IsDefined(side) || document.Layout.Frame.GetSide(side).Kind != FrameSideType.Border)
            {
                throw new ContainerLayoutException("paint.frameColors",
                    "Frame colors require an existing border side.");
            }
        }

        var (layout, measurer) = FitsText
            ? ResolveFitting(document.Layout, output, leaves)
            : ResolveRaw(document.Layout, output, leaves);
        ValidatePaintTargets(document.Layout, leaves.Keys, decorations.Keys, surfaces.Keys,
            separators.Keys.Concat(glyphs.Keys).Concat(document.SeparatorKinds.Keys));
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

            if (surfaces.TryGetValue(placement.Id, out var surface))
            {
                Rectangle(placement.Bounds, placement.Clip, surface, path + ".surface");
            }

            Paint(placement.Root, path, placementClip);
        }

        // The legacy Native contract names its physical content layer an
        // overlay. All semantic frame/overlay rules were resolved above.
        const string paintLayer = "container-paint";
        var          canvasRect = new PixelRect(0, 0, layout.CanvasPixelSize.Width, layout.CanvasPixelSize.Height);
        var          none       = new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
        var photoPixels = new PixelRect(checked((int)Math.Floor(layout.Photo.X * k)),
            checked((int)Math.Floor(layout.Photo.Y * k)),
            output.TargetPhotoSize.Width, output.TargetPhotoSize.Height);
        var nativeLayout = new NativeResolvedLayout(layout.CanvasPixelSize, photoPixels,
            new NativeResolvedFrame(FrameBorder(CanvasSide.Top), FrameBorder(CanvasSide.Right),
                FrameBorder(CanvasSide.Bottom), FrameBorder(CanvasSide.Left)),
            commands.Count == 0
                ? []
                : Array.AsReadOnly(new[] { new NativeResolvedOverlay(paintLayer, canvasRect, paintLayer) }));
        var composition = new NativeCompositionPlan(nativeLayout,
            commands.Count == 0
                ? []
                : Array.AsReadOnly(new[] { new NativeInfoBarPlan(paintLayer, null, commands.AsReadOnly()) }),
            document.Background ??
            new NativeBackgroundPlan(NativeBackgroundMode.Solid, 0, 0) { SolidColor = document.CanvasColor },
            new NativePhotoPlan(Math.Min(document.PhotoCornerRadiusDu * k,
                Math.Min(output.TargetPhotoSize.Width, output.TargetPhotoSize.Height) / 2d)));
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
                    var logo   = measurer.Graphics[box.NodeId];
                    var ratio  = (double)logo.IntrinsicSize.WidthPx / (double)logo.IntrinsicSize.HeightPx;
                    var width  = Math.Min(box.Bounds.Width, box.Bounds.Height * ratio);
                    var height = width / ratio;
                    var image = new DuRect(box.Bounds.X + (box.Bounds.Width - width) / 2,
                        box.Bounds.Y + (box.Bounds.Height - height) / 2, width, height);
                    if (image.HasArea)
                    {
                        commands.Add(new NativeLogoInfoBarItem(CommandId(), ToPixels(image, k), clip,
                            new NativeResolvedLogo(logo.AssetId, logo.AbsolutePath, MapFormat(logo.Format),
                                new NativeLogoIntrinsicSize(logo.IntrinsicSize.WidthPx, logo.IntrinsicSize.HeightPx))
                            {
                                PreserveColor = graphic.TintColor is null,
                                TintColor     = graphic.TintColor,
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
                                    commands.Add(new NativeDividerInfoBarItem(CommandId(), physical, ToPixels(box.Clip, k),
                                        color,
                                        new NativeRectangleDecoration(
                                            CornerRadiusPx: Math.Min(physical.Width, physical.Height) / 2.0)));
                                }

                                break;
                            case LayoutSeparatorKind.Cross:
                                var crossPath  = CrossConnectorSvgPath();
                                var opaqueTint = new ArgbColor(255, color.Red, color.Green, color.Blue);
                                double? opacity = color.Alpha == 255 ? null : color.Alpha / 255.0;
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
                                            PreserveColor = false,
                                            TintColor     = opaqueTint,
                                            Opacity       = opacity,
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

        NativeResolvedFrameSide FrameBorder(CanvasSide side)
        {
            if (document.Layout.Frame.GetSide(side).Kind != FrameSideType.Border
                || !document.FrameColors.TryGetValue(side, out var color))
            {
                return none;
            }

            var topBottomLeft  = photoPixels.X;
            var topBottomRight = photoPixels.X + photoPixels.Width;
            var bounds = side switch
            {
                CanvasSide.Top => new PixelRect(topBottomLeft, 0, Math.Max(0, topBottomRight - topBottomLeft),
                    photoPixels.Y),
                CanvasSide.Bottom => new PixelRect(topBottomLeft, photoPixels.Y + photoPixels.Height,
                    Math.Max(0, topBottomRight - topBottomLeft),
                    Math.Max(0, layout.CanvasPixelSize.Height - photoPixels.Y - photoPixels.Height)),
                CanvasSide.Left => new PixelRect(0, 0, photoPixels.X, layout.CanvasPixelSize.Height),
                CanvasSide.Right => new PixelRect(photoPixels.X + photoPixels.Width, 0,
                    Math.Max(0, layout.CanvasPixelSize.Width - photoPixels.X - photoPixels.Width),
                    layout.CanvasPixelSize.Height),
                _ => throw new ContainerLayoutException("frame", "Unsupported border side."),
            };
            return bounds.Width == 0 || bounds.Height == 0
                ? none
                : new NativeResolvedFrameSide(FrameSideType.Border, bounds, color, null);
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

            var useExpandedBorderBounds = box.BorderWidth > 0 && stroke is { Alpha: > 0 } && decoration.StrokeWidthDu > 0;
            var paintBounds             = useExpandedBorderBounds ? box.ResolveBorderOuterBounds(placementClip) : box.Bounds;
            var paintClip               = useExpandedBorderBounds ? placementClip : box.Clip;
            if (!paintBounds.HasArea || !paintClip.HasArea)
            {
                return;
            }

            var limit = Math.Min(paintBounds.Width, paintBounds.Height) / 2;
            commands.Add(new NativeDividerInfoBarItem(CommandId(), ToPixels(paintBounds, k), ToPixels(paintClip, k), fill,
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

    private static void ValidatePaintTargets(ContainerLayoutDocument layout,
        IEnumerable<string> leaves, IEnumerable<string> decorations, IEnumerable<string> surfaces,
        IEnumerable<string> separators)
    {
        var leafIds      = new HashSet<string>(StringComparer.Ordinal);
        var containerIds = new HashSet<string>(StringComparer.Ordinal);
        var separatorIds = new HashSet<string>(StringComparer.Ordinal);
        var visited      = new HashSet<LayoutNode>(ReferenceEqualityComparer.Instance);
        foreach (var bar in layout.InfoBars)
        {
            Visit(bar.Root);
        }

        Check(leaves, leafIds, "leaves");
        Check(decorations, containerIds, "decorations");
        Check(surfaces, layout.Placements.Select(placement => placement.Id).ToHashSet(StringComparer.Ordinal),
            "surfaces");
        Check(separators, separatorIds, "separators");
        return;

        void Visit(LayoutNode node)
        {
            if (!visited.Add(node))
            {
                return; // The layout validator reports cycles and ownership paths.
            }

            if (node is LayoutContainer container)
            {
                containerIds.Add(node.Id);
                if (container.Separator is not null)
                {
                    separatorIds.Add(node.Id);
                }

                foreach (var child in container.Children)
                {
                    Visit(child.Node);
                }
            }
            else
            {
                leafIds.Add(node.Id);
            }
        }

        static void Check(IEnumerable<string> supplied, HashSet<string> supported, string path)
        {
            foreach (var id in supplied)
            {
                if (!supported.Contains(id))
                {
                    throw new ContainerLayoutException($"paint.{path}[{id}]",
                        "Paint target does not exist or has the wrong node kind.");
                }
            }
        }
    }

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
}
