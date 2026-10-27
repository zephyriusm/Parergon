using System.Globalization;
using Parergon.App.Models.Fonts;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Converts the evaluated container tree to the existing Native pixel contract.
/// Semantic placement geometry stays in Layout; Native receives an ordered
/// physical paint layer and does not interpret container layout or resources.
/// </summary>
public sealed class ContainerNativePlanBuilder(
    ContainerPlacementResolver placementResolver,
    FontRegistry fonts,
    LogoRegistry logos,
    ITextMeasurementService textMeasurement) {
    // No fallback is declared in the evaluated paint input yet. An explicit
    // empty policy makes Native reject missing glyphs instead of drawing .notdef.
    private static readonly NativeFontFallbacks RequiredGlyphs = new([], []);
    private readonly ContainerPlacementResolver _placements = placementResolver ?? throw new ArgumentNullException(nameof(placementResolver));
    private readonly FontRegistry _fonts = fonts ?? throw new ArgumentNullException(nameof(fonts));
    private readonly LogoRegistry _logos = logos ?? throw new ArgumentNullException(nameof(logos));
    private readonly ITextMeasurementService _text = textMeasurement ?? throw new ArgumentNullException(nameof(textMeasurement));

    public ContainerNativePlan Build(ContainerPaintDocument document, ContainerOutputContext output) {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(output);
        var leaves = new Dictionary<string, ContainerLeafPaint>(document.Leaves, StringComparer.Ordinal);
        var decorations = new Dictionary<string, ContainerDecoration>(document.Decorations, StringComparer.Ordinal);
        var surfaces = new Dictionary<string, ArgbColor>(document.SurfaceColors, StringComparer.Ordinal);
        var separators = new Dictionary<string, ArgbColor>(document.SeparatorColors, StringComparer.Ordinal);
        var measurer = new PaintMeasurer(leaves, output, _fonts, _logos, _text);
        var layout = _placements.Resolve(document.Layout, output.TargetPhotoSize, measurer);
        ValidatePaintTargets(document.Layout, leaves.Keys, decorations.Keys, surfaces.Keys, separators.Keys);
        var commands = new List<NativeInfoBarItem>();
        var k = output.PixelsPerDu;
        foreach (var placement in layout.Placements) {
            if (!placement.Bounds.HasArea || !placement.Clip.HasArea) {
                continue;
            }
            var path = $"placements[{placement.Id}]";
            if (surfaces.TryGetValue(placement.Id, out var surface)) {
                Rectangle(placement.Bounds, placement.Clip, surface, path + ".surface");
            }
            Paint(placement.Root, path);
        }

        // The legacy Native contract names its physical content layer an
        // overlay. All semantic frame/overlay rules were resolved above.
        const string paintLayer = "container-paint";
        var canvasRect = new PixelRect(0, 0, layout.CanvasPixelSize.Width, layout.CanvasPixelSize.Height);
        var none = new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
        var nativeLayout = new NativeResolvedLayout(layout.CanvasPixelSize,
            new PixelRect(checked((int)Math.Floor(layout.Photo.X * k)), checked((int)Math.Floor(layout.Photo.Y * k)),
                output.TargetPhotoSize.Width, output.TargetPhotoSize.Height),
            new NativeResolvedFrame(none, none, none, none),
            commands.Count == 0 ? [] : Array.AsReadOnly(new[] { new NativeResolvedOverlay(paintLayer, canvasRect, paintLayer) }));
        var composition = new NativeCompositionPlan(nativeLayout,
            commands.Count == 0 ? [] : Array.AsReadOnly(new[] { new NativeInfoBarPlan(paintLayer, null, commands.AsReadOnly()) }),
            new NativeBackgroundPlan(NativeBackgroundMode.Solid, 0, 0) { SolidColor = document.CanvasColor },
            new NativePhotoPlan(0));
        return new ContainerNativePlan(output, layout, composition);

        string CommandId() => "paint-" + commands.Count.ToString(CultureInfo.InvariantCulture);

        void Paint(LayoutBox box, string path) {
            if (!box.Participates || !box.Bounds.HasArea || !box.Clip.HasArea) {
                return;
            }
            path += "/" + box.NodeId;
            if (decorations.TryGetValue(box.NodeId, out var decoration)) {
                Decorate(box, decoration, path);
            }
            if (leaves.TryGetValue(box.NodeId, out var content)) {
                var clip = ToPixels(box.Clip, k);
                if (content is ContainerTextPaint text) {
                    var prepared = measurer.Texts[box.NodeId];
                    var y = box.Bounds.Y * k;
                    foreach (var line in prepared.Lines) {
                        if (!string.IsNullOrWhiteSpace(line.Text) && line.Metrics.GlyphCount > 0) {
                            var leftPadding = Math.Max(0, -line.Metrics.InkBounds.LeftPx);
                            var width = line.Metrics.AdvanceWidthPx + leftPadding
                                + Math.Max(0, line.Metrics.InkBounds.RightPx - line.Metrics.AdvanceWidthPx);
                            if (width > 0) {
                                commands.Add(new NativeTextInfoBarItem(CommandId(),
                                    new ContentPixelRect(box.Bounds.X * k + leftPadding, y, width, prepared.LineHeightPx),
                                    clip, line.Text, prepared.Font.AbsolutePath, text.Color,
                                    prepared.FontSizePx, prepared.Font.FreeTypeFaceIndex, FontFallbacks: RequiredGlyphs));
                            }
                        }
                        y += prepared.LineHeightPx;
                    }
                }
                else if (content is ContainerGraphicPaint) {
                    var logo = measurer.Graphics[box.NodeId];
                    var ratio = (double)logo.IntrinsicSize.WidthPx / (double)logo.IntrinsicSize.HeightPx;
                    var width = Math.Min(box.Bounds.Width, box.Bounds.Height * ratio);
                    var height = width / ratio;
                    var image = new DuRect(box.Bounds.X + (box.Bounds.Width - width) / 2,
                        box.Bounds.Y + (box.Bounds.Height - height) / 2, width, height);
                    if (image.HasArea) {
                        commands.Add(new NativeLogoInfoBarItem(CommandId(), ToPixels(image, k), clip,
                            new NativeResolvedLogo(logo.AssetId, logo.AbsolutePath, MapFormat(logo.Format),
                                new NativeLogoIntrinsicSize(logo.IntrinsicSize.WidthPx, logo.IntrinsicSize.HeightPx)) {
                                PreserveColor = true,
                            }));
                    }
                }
                else if (content is ContainerRectanglePaint rectangle) {
                    Rectangle(box.Bounds, box.Clip, rectangle.Color, path);
                }
            }
            foreach (var child in box.Children) {
                Paint(child, path);
            }
            var visibleSeparators = box.Separators.Where(separator => separator.HasArea).ToArray();
            if (visibleSeparators.Length > 0) {
                if (!separators.TryGetValue(box.NodeId, out var color)) {
                    throw new ContainerLayoutException(path, "A generated separator requires an evaluated paint color.");
                }
                foreach (var separator in visibleSeparators) {
                    Rectangle(separator, box.Clip, color, path + ".separator");
                }
            }
        }

        void Decorate(LayoutBox box, ContainerDecoration decoration, string path) {
            if (!double.IsFinite(decoration.CornerRadiusDu) || decoration.CornerRadiusDu < 0
                || !double.IsFinite(decoration.StrokeWidthDu) || decoration.StrokeWidthDu < 0) {
                throw new ContainerLayoutException(path, "Decoration lengths must be non-negative and finite.");
            }
            if (decoration.CornerRadiusDu != 0) {
                throw new ContainerLayoutException(path, "The current Native rectangle primitive cannot render rounded container decorations.");
            }
            if (decoration.Background is { } background) {
                Rectangle(box.Bounds, box.Clip, background, path + ".background");
            }
            if (decoration.Stroke is not { } stroke || decoration.StrokeWidthDu == 0) {
                return;
            }
            var b = box.Bounds;
            var thickness = Math.Min(decoration.StrokeWidthDu, Math.Min(b.Width, b.Height) / 2);
            if (thickness * k < 1) {
                throw new ContainerLayoutException(path + ".stroke", "Subpixel inner strokes require a new Native shape primitive.");
            }
            // Use common raster edges for the four rectangles. Independent
            // rounding of their positions and widths would blend a translucent
            // stroke twice at a corner, or leave a seam between its strips.
            var physical = ToPixels(b, k);
            // The existing primitive clips to whole pixels inside the box.
            // Snap its outside edges inward first; rounding an outside edge
            // outward would let the same clip remove the right/bottom strip.
            var left = Math.Ceiling(physical.X);
            var top = Math.Ceiling(physical.Y);
            var right = Math.Floor(physical.X + physical.Width);
            var bottom = Math.Floor(physical.Y + physical.Height);
            if (right <= left || bottom <= top) {
                throw new ContainerLayoutException(path + ".stroke", "The inner stroke has no whole-pixel area inside its box.");
            }
            var innerLeft = Math.Clamp(Math.Round(left + thickness * k, MidpointRounding.AwayFromZero), left, right);
            var innerTop = Math.Clamp(Math.Round(top + thickness * k, MidpointRounding.AwayFromZero), top, bottom);
            var innerRight = Math.Clamp(Math.Round(right - thickness * k, MidpointRounding.AwayFromZero), innerLeft, right);
            var innerBottom = Math.Clamp(Math.Round(bottom - thickness * k, MidpointRounding.AwayFromZero), innerTop, bottom);
            StrokeRectangle(left, top, right - left, innerTop - top);
            StrokeRectangle(left, innerBottom, right - left, bottom - innerBottom);
            StrokeRectangle(left, innerTop, innerLeft - left, innerBottom - innerTop);
            StrokeRectangle(innerRight, innerTop, right - innerRight, innerBottom - innerTop);

            void StrokeRectangle(double x, double y, double width, double height) {
                if (width > 0 && height > 0) {
                    commands.Add(new NativeDividerInfoBarItem(CommandId(), new ContentPixelRect(x, y, width, height),
                        ToPixels(box.Clip, k), stroke));
                }
            }
        }

        void Rectangle(DuRect bounds, DuRect clip, ArgbColor color, string path) {
            if (color.Alpha == 0 || !bounds.HasArea || !clip.HasArea) {
                return;
            }
            var physical = ToPixels(bounds, k);
            if (physical.Width < 1 || physical.Height < 1) {
                throw new ContainerLayoutException(path, "Subpixel rectangles require a new Native shape primitive; their size cannot be rounded up implicitly.");
            }
            commands.Add(new NativeDividerInfoBarItem(CommandId(), physical, ToPixels(clip, k), color));
        }
    }

    private static ContentPixelRect ToPixels(DuRect rect, double k) =>
        new(rect.X * k, rect.Y * k, rect.Width * k, rect.Height * k);

    private static NativeLogoFormat MapFormat(LogoFormat format) => format switch {
        LogoFormat.Png => NativeLogoFormat.Png,
        LogoFormat.Svg => NativeLogoFormat.Svg,
        LogoFormat.Jpeg => NativeLogoFormat.Jpeg,
        _ => throw new ContainerLayoutException("graphic", "Unsupported registered graphic format."),
    };

    private static void ValidatePaintTargets(ContainerLayoutDocument layout,
        IEnumerable<string> leaves, IEnumerable<string> decorations, IEnumerable<string> surfaces, IEnumerable<string> separators) {
        var leafIds = new HashSet<string>(StringComparer.Ordinal);
        var containerIds = new HashSet<string>(StringComparer.Ordinal);
        var separatorIds = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<LayoutNode>(ReferenceEqualityComparer.Instance);
        foreach (var bar in layout.InfoBars) {
            Visit(bar.Root);
        }
        Check(leaves, leafIds, "leaves");
        Check(decorations, containerIds, "decorations");
        Check(surfaces, layout.Placements.Select(placement => placement.Id).ToHashSet(StringComparer.Ordinal), "surfaces");
        Check(separators, separatorIds, "separators");
        return;

        void Visit(LayoutNode node) {
            if (!visited.Add(node)) {
                return; // The layout validator reports cycles and ownership paths.
            }
            if (node is LayoutContainer container) {
                containerIds.Add(node.Id);
                if (container.Separator is not null) {
                    separatorIds.Add(node.Id);
                }
                foreach (var child in container.Children) {
                    Visit(child.Node);
                }
            }
            else {
                leafIds.Add(node.Id);
            }
        }

        static void Check(IEnumerable<string> supplied, HashSet<string> supported, string path) {
            foreach (var id in supplied) {
                if (!supported.Contains(id)) {
                    throw new ContainerLayoutException($"paint.{path}[{id}]", "Paint target does not exist or has the wrong node kind.");
                }
            }
        }
    }

    private sealed class PaintMeasurer(
        IReadOnlyDictionary<string, ContainerLeafPaint> leaves,
        ContainerOutputContext output,
        FontRegistry fonts,
        LogoRegistry logos,
        ITextMeasurementService measurement) : ILayoutLeafMeasurer {
        public Dictionary<string, MeasuredText> Texts { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, ResolvedLogo> Graphics { get; } = new(StringComparer.Ordinal);

        public LayoutLeafMeasurement Measure(LayoutLeaf leaf) {
            try {
                return MeasureCore(leaf);
            }
            catch (Exception exception) when (exception is InvalidOperationException
                || exception is ArgumentException and not ContainerLayoutException) {
                throw new ContainerLayoutException($"nodes[{leaf.Id}]", exception.Message, exception);
            }
        }

        private LayoutLeafMeasurement MeasureCore(LayoutLeaf leaf) {
            var path = $"nodes[{leaf.Id}]";
            if (!leaves.TryGetValue(leaf.Id, out var content)) {
                if (leaf.Kind == LayoutLeafKind.Spacer) {
                    return new(DuSize.Zero, false);
                }
                throw new ContainerLayoutException(path, "A visible leaf has no evaluated paint content.");
            }
            if (content is ContainerTextPaint text) {
                if (string.IsNullOrWhiteSpace(text.Text) && leaf.EmptyBehavior == LayoutEmptyBehavior.Collapse) {
                    return new(DuSize.Zero, false);
                }
                if (!Texts.TryGetValue(leaf.Id, out var prepared)) {
                    var face = fonts.ResolveRequired(text.FontId);
                    var fontSizePx = output.ResolveFontSizeDu(text.FontSize, path + ".fontSize") * output.PixelsPerDu;
                    if (!double.IsFinite(fontSizePx) || fontSizePx <= 0) {
                        throw new ContainerLayoutException(path + ".fontSize", "Physical font size must be positive and finite.");
                    }
                    var lines = text.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n')
                        .Select(line => new TextLine(line, measurement.Measure(face.AbsolutePath,
                            line.Length == 0 ? " " : line, fontSizePx, face.FreeTypeFaceIndex,
                            fontFallbacks: RequiredGlyphs))).ToArray();
                    var lineHeight = lines.Max(line => line.Metrics.LineHeightPx);
                    var width = string.IsNullOrWhiteSpace(text.Text) ? 0 : lines.Max(line =>
                        line.Metrics.AdvanceWidthPx + Math.Max(0, -line.Metrics.InkBounds.LeftPx)
                        + Math.Max(0, line.Metrics.InkBounds.RightPx - line.Metrics.AdvanceWidthPx));
                    prepared = new MeasuredText(face, fontSizePx, lineHeight, Array.AsReadOnly(lines),
                        new DuSize(width / output.PixelsPerDu, lines.Length * lineHeight / output.PixelsPerDu));
                    Texts.Add(leaf.Id, prepared);
                }
                return new(prepared.NaturalSize, !string.IsNullOrWhiteSpace(text.Text));
            }
            if (content is ContainerGraphicPaint graphic) {
                if (!Graphics.ContainsKey(leaf.Id)) {
                    Graphics.Add(leaf.Id, logos.ResolveRequired(graphic.AssetId));
                }
                return new(graphic.DesignSize);
            }
            if (content is ContainerRectanglePaint rectangle) {
                return new(rectangle.Size, leaf.Kind == LayoutLeafKind.Content);
            }
            throw new ContainerLayoutException(path, "Unsupported evaluated leaf paint.");
        }
    }

    private sealed record TextLine(string Text, TextMeasurement Metrics);
    private sealed record MeasuredText(FontResource Font, double FontSizePx, double LineHeightPx,
        IReadOnlyList<TextLine> Lines, DuSize NaturalSize);
}
