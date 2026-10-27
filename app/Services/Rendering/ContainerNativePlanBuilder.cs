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
        if (!double.IsFinite(document.PhotoCornerRadiusDu) || document.PhotoCornerRadiusDu < 0) {
            throw new ContainerLayoutException("photo.cornerRadius", "Photo radius must be non-negative and finite.");
        }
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
            document.Background ?? new NativeBackgroundPlan(NativeBackgroundMode.Solid, 0, 0) { SolidColor = document.CanvasColor },
            new NativePhotoPlan(Math.Min(document.PhotoCornerRadiusDu * k,
                Math.Min(output.TargetPhotoSize.Width, output.TargetPhotoSize.Height) / 2d)));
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
                                    new ContentPixelRect(box.Bounds.X * k + leftPadding, y + line.TopPaddingPx,
                                        width, line.Metrics.LineHeightPx),
                                    clip, line.Text, prepared.Font.AbsolutePath, text.Color,
                                    prepared.FontSizePx, prepared.Font.FreeTypeFaceIndex, FontFallbacks: RequiredGlyphs));
                            }
                        }
                        y += line.HeightPx;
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
            var transparent = new ArgbColor(0, 0, 0, 0);
            var fill = decoration.Background ?? transparent;
            var stroke = decoration.Stroke;
            if (fill.Alpha == 0 && (stroke is null || stroke.Value.Alpha == 0 || decoration.StrokeWidthDu == 0)) {
                return;
            }
            var limit = Math.Min(box.Bounds.Width, box.Bounds.Height) / 2;
            commands.Add(new NativeDividerInfoBarItem(CommandId(), ToPixels(box.Bounds, k), ToPixels(box.Clip, k), fill,
                new NativeRectangleDecoration(Math.Min(decoration.CornerRadiusDu, limit) * k,
                    stroke is null ? 0 : Math.Min(decoration.StrokeWidthDu, limit) * k, stroke)));
        }
        void Rectangle(DuRect bounds, DuRect clip, ArgbColor color, string path) {
            if (color.Alpha == 0 || !bounds.HasArea || !clip.HasArea) {
                return;
            }
            var physical = ToPixels(bounds, k);
            commands.Add(new NativeDividerInfoBarItem(CommandId(), physical, ToPixels(clip, k), color,
                new NativeRectangleDecoration()));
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
                    var width = string.IsNullOrWhiteSpace(text.Text) ? 0 : lines.Max(line =>
                        line.Metrics.AdvanceWidthPx + Math.Max(0, -line.Metrics.InkBounds.LeftPx)
                        + Math.Max(0, line.Metrics.InkBounds.RightPx - line.Metrics.AdvanceWidthPx));
                    prepared = new MeasuredText(face, fontSizePx, Array.AsReadOnly(lines),
                        new DuSize(width / output.PixelsPerDu, lines.Sum(line => line.HeightPx) / output.PixelsPerDu));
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

    private sealed record TextLine(string Text, TextMeasurement Metrics) {
        public double TopPaddingPx => Metrics.InkBounds.HasInk
            ? Math.Max(0, -Metrics.InkBounds.TopPx - Metrics.AscenderPx) : 0;
        public double HeightPx => TopPaddingPx + Math.Max(Metrics.LineHeightPx,
            Metrics.InkBounds.HasInk ? Metrics.AscenderPx + Metrics.InkBounds.BottomPx : 0);
    }

    private sealed record MeasuredText(FontResource Font, double FontSizePx,
        IReadOnlyList<TextLine> Lines, DuSize NaturalSize);
}
