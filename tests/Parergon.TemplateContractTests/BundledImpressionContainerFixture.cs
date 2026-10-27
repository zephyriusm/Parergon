using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;

namespace Parergon.TemplateContractTests;

/// <summary>
/// Evaluates the bundled impression template into ordinary containers. Text
/// uses natural line boxes and explicit canvas composition/placement policies;
/// legacy ink-centering and content-driven height growth are not reused.
/// </summary>
internal static class BundledImpressionContainerFixture {
    public static ContainerPaintDocument Create(
        EffectiveTemplate template,
        ImageMetadata metadata,
        ContainerOutputContext output,
        FontRegistry fonts,
        LogoRegistry logos) {
        var bar = template.InfoBars.Single(item => item.Layout?.Type == InfoBarLayoutKind.LabelValue);
        var layout = bar.Layout!;
        var resolver = new MetadataTextResolver();
        var leaves = new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal);
        var decorations = new Dictionary<string, ContainerDecoration>(StringComparer.Ordinal);
        var values = bar.Items.OfType<EffectiveTextInfoBarItem>().ToDictionary(item => item.Id, StringComparer.Ordinal);
        var labels = bar.Items.OfType<EffectiveIconInfoBarItem>()
            .Where(item => item.IsActive && item.Label is not null).OrderBy(item => item.Row).ToArray();
        var rows = new List<LayoutAxisSize>();
        var cells = new List<LayoutChildSlot>();
        for (var index = 0; index < labels.Length; index++) {
            var label = labels[index];
            var value = values[label.Label!.FontSourceItemId];
            var font = ResolveFace(fonts, value.Font);
            var valueEm = (double)value.Font.FontSizePt * 96 / 72;
            var labelEm = valueEm * (double)label.Label.FontSizeScale;
            var foreground = value.Font.Color ?? Foreground(template.Background.Mode);
            leaves[value.Id] = new ContainerTextPaint(
                resolver.Resolve(value.Content, metadata, template.MetadataDefaults, allowLineBreaks: true).Text,
                font, new(valueEm, ContainerFontSizeUnit.Du), foreground);
            leaves[label.Id + ".label"] = new ContainerTextPaint(label.Label.Text, font,
                new(labelEm, ContainerFontSizeUnit.Du), foreground);
            var baseHeight = (double)label.HeightLogical;
            var baseWidth = baseHeight * 57 / 41;
            var horizontalPadding = Math.Max(2 / output.PixelsPerDu, labelEm * 0.5);
            var verticalPadding = Math.Max(2 / output.PixelsPerDu, labelEm * 0.4);
            // These are explicit container values, evaluated from the old
            // label's padding policy, rather than a dependency on another node.
            var labelBox = new LayoutContainer(label.Id) {
                Padding = new DuInsets(horizontalPadding, verticalPadding, horizontalPadding, verticalPadding),
                MainAlignment = LayoutAlignment.Center,
                CrossAlignment = LayoutAlignment.Center,
                Children = [new(new LayoutLeaf(label.Id + ".label"))],
            };
            // The existing Native SVG path overrides the source's 1px stroke
            // to 3px and insets its center line by 1.5px. Preserve its outside
            // radius (8 + 1.5), using an ordinary internal decoration.
            decorations[label.Id] = new ContainerDecoration(Stroke: foreground,
                StrokeWidthDu: 3 * baseHeight / 41, CornerRadiusDu: 9.5 * baseHeight / 41);
            if (index > 0) {
                rows.Add(LayoutAxisSize.Fixed((double)bar.RowGapLogical));
            }
            var row = rows.Count;
            rows.Add(LayoutAxisSize.Content());
            cells.Add(new LayoutChildSlot(labelBox) {
                Row = row, Column = 0,
                Width = LayoutAxisSize.Content(min: baseWidth),
                Height = LayoutAxisSize.Content(min: baseHeight),
                HorizontalAlignment = LayoutAlignment.Stretch,
                VerticalAlignment = LayoutAlignment.Center,
            });
            cells.Add(new LayoutChildSlot(new LayoutLeaf(value.Id) { Enabled = value.IsActive }) {
                Row = row, Column = 2,
                HorizontalAlignment = Alignment(layout.ValueAlignment),
                VerticalAlignment = LayoutAlignment.Center,
            });
        }
        var body = new LayoutContainer("impression-parameters") {
            Kind = LayoutContainerKind.Grid,
            Columns = [LayoutAxisSize.Content(), LayoutAxisSize.Fixed((double)bar.ItemGapLogical), LayoutAxisSize.Content()],
            Rows = rows,
            Children = cells,
        };
        var headerDefinition = bar.Items.OfType<EffectiveLogoInfoBarItem>().Single(item => item.Id == layout.HeaderItemId);
        var logo = ResolveLogo(headerDefinition, metadata, logos);
        var headerLeaf = new LayoutLeaf(headerDefinition.Id) { Enabled = headerDefinition.IsActive && logo is not null };
        if (logo is not null) {
            var ratio = (double)logo.IntrinsicSize.WidthPx / (double)logo.IntrinsicSize.HeightPx;
            var sizing = logo.SizingRule ?? LogoSizingRule.Select(logo.IntrinsicSize);
            var height = headerDefinition.LogoHeightLogical is { } explicitHeight
                ? (double)explicitHeight : Math.Min((double)sizing.HeightLogical, (double)sizing.WidthLogical / ratio);
            height *= (double)bar.LogoBaseScale * (double)LogoSizeSettings.ResolveScale(bar.LogoScalePercent);
            leaves[headerDefinition.Id] = new ContainerGraphicPaint(logo.AssetId, new DuSize(height * ratio, height));
        }
        var header = new LayoutContainer("impression-header") {
            Padding = new DuInsets(0, 0, 0, (double)layout.HeaderGapLogical),
            Overflow = LayoutOverflow.Visible,
            Children = [new(headerLeaf)],
        };
        var root = new LayoutContainer("impression-root") {
            Kind = LayoutContainerKind.Grid,
            Padding = DuInsets.Uniform((double)layout.PaddingLogical),
            Columns = [LayoutAxisSize.Content()],
            Rows = [LayoutAxisSize.Fill(), LayoutAxisSize.Content(), LayoutAxisSize.Fill()],
            MainAlignment = LayoutAlignment.Center,
            CrossAlignment = LayoutAlignment.Center,
            Children = [
                new(header) { Row = 0, HorizontalAlignment = Alignment(layout.HeaderAlignment), VerticalAlignment = LayoutAlignment.End },
                new(body) { Row = 1, HorizontalAlignment = LayoutAlignment.Center, VerticalAlignment = LayoutAlignment.Center },
            ],
        };
        const string placementId = "impression-placement";
        var side = Enum.GetValues<CanvasSide>().Single(side => template.Frame.GetSide(side).InfoBarId == bar.Id);
        var sideDefinition = template.Frame.GetSide(side);
        var reference = template.Canvas.InfoBarSizeReference == InfoBarSizeReference.LongEdge ? 1000
            : side is CanvasSide.Top or CanvasSide.Bottom ? output.PhotoSizeDu.Height : output.PhotoSizeDu.Width;
        var minimum = (double)sideDefinition.Percent / 100 * reference;
        var backgroundColor = template.Background.Mode == BackgroundMode.Black
            ? new ArgbColor(255, 0, 0, 0) : new ArgbColor(255, 255, 255, 255);
        return new ContainerPaintDocument {
            Layout = new ContainerLayoutDocument {
                Canvas = new ContainerCanvasPolicy {
                    MinimumAspectRatio = template.Canvas.MinimumAspectRatio is { } minimumAspectRatio
                        ? (double)minimumAspectRatio : null,
                    WidthExpansionSide = side,
                },
                InfoBars = [new(bar.Id, root)],
                Placements = [new FrameContainerPlacement(placementId, bar.Id,
                    sideDefinition.Sizing == FrameSizing.Content ? LayoutAxisSize.Content(min: minimum) : LayoutAxisSize.Fixed(minimum)) {
                    Span = LayoutFrameSpan.Canvas,
                }],
                Frame = new ContainerFrame {
                    Top = Edge(template.Frame.Top), Right = Edge(template.Frame.Right),
                    Bottom = Edge(template.Frame.Bottom), Left = Edge(template.Frame.Left),
                },
            },
            Leaves = leaves,
            Decorations = decorations,
            CanvasColor = backgroundColor,
            Background = new NativeBackgroundPlan(template.Background.Mode == BackgroundMode.Blurry
                ? NativeBackgroundMode.Image : NativeBackgroundMode.Solid,
                (double)template.Background.Blur.Value, (double)template.Background.Shadow.Value) {
                SolidColor = template.Background.Mode == BackgroundMode.Blurry ? null : backgroundColor,
            },
            PhotoCornerRadiusDu = template.PhotoCorners.Enabled ? (double)template.PhotoCorners.RadiusLogical : 0,
        };

        ContainerFrameEdge Edge(EffectiveFrameSide frameSide) => frameSide.Type switch {
            FrameSideType.None => ContainerFrameEdge.None,
            FrameSideType.Border => ContainerFrameEdge.Border(new LayoutLength((double)frameSide.Percent * 10)),
            FrameSideType.InfoBar when frameSide.InfoBarId == bar.Id => ContainerFrameEdge.InfoBar(placementId),
            _ => throw new NotSupportedException("The impression fixture expects one structural information bar."),
        };
    }

    private static string ResolveFace(FontRegistry fonts, FontSpec request) {
        var original = fonts.ResolveRequired(request.FontId);
        var italic = request.Italic || FontStyleSelector.IsItalic(original);
        var weight = request.Bold ? 700 : original.Weight;
        return fonts.AvailableResources.Single(font => font.Family == original.Family
            && font.Weight == weight && FontStyleSelector.IsItalic(font) == italic).Id;
    }

    private static ResolvedLogo? ResolveLogo(EffectiveLogoInfoBarItem definition, ImageMetadata metadata, LogoRegistry logos) {
        if (!definition.IsActive) {
            return null;
        }
        if (definition.ConfiguredSource is { } source) {
            return new LogoSourceResolver(logos).TryResolve(source, metadata.CameraMake, out var logo) ? logo : null;
        }
        var assetId = new LogoBrandResolver(logos).ResolveAssetId(definition.RuntimeAssetId, metadata.CameraMake, definition.AssetId);
        return assetId is null ? null : logos.ResolveRequired(assetId);
    }

    private static LayoutAlignment Alignment(CombinationHorizontalAlignment alignment) => alignment switch {
        CombinationHorizontalAlignment.Start => LayoutAlignment.Start,
        CombinationHorizontalAlignment.Center => LayoutAlignment.Center,
        CombinationHorizontalAlignment.End => LayoutAlignment.End,
        _ => throw new ArgumentOutOfRangeException(nameof(alignment)),
    };

    private static ArgbColor Foreground(BackgroundMode mode) => mode == BackgroundMode.White
        ? new ArgbColor(255, 0, 0, 0) : new ArgbColor(255, 255, 255, 255);
}
