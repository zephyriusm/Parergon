using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;

namespace Parergon.TemplateContractTests;

/// <summary>
/// Evaluates the bundled classic design into an ordinary container tree. This
/// is a validation fixture, not a persistent migration or the legacy layout plan.
/// Graphic boxes use current native font metrics because the old design ties
/// their height to the compact left text rows. No solved legacy coordinates are read.
/// </summary>
internal static class BundledClassicContainerFixture {
    private static readonly ArgbColor White = new(255, 255, 255, 255);
    private static readonly ArgbColor Black = new(255, 0, 0, 0);
    private static readonly NativeFontFallbacks RequiredGlyphs = new([], []);

    public static EvaluatedClassicContainerFixture Create(
        ImageMetadata metadata,
        ContainerOutputContext output,
        CanvasSide side = CanvasSide.Bottom,
        IReadOnlySet<string>? emptyTextIds = null,
        string? secondaryLogoAssetId = null,
        bool showPrimaryLogo = true,
        string? primaryLogoAssetId = null) {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json");
        var definition = new TemplateJsonSerializer().Deserialize(File.ReadAllText(path));
        var infoBar = definition.InfoBars.Single();
        var fonts = new FontRegistry();
        var logos = new LogoRegistry();
        var measurement = new NativeTextMeasurementService();
        var resolver = new MetadataTextResolver();
        var paints = new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal);
        var metrics = new Dictionary<string, TextMeasurement>(StringComparer.Ordinal);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        var leftDefinitions = infoBar.Items.OfType<TextInfoBarItem>().OrderBy(item => item.Row).ToArray();
        var combination = infoBar.Items.OfType<CombinationInfoBarItem>().Single();
        var divider = infoBar.Items.OfType<DividerInfoBarItem>().Single();
        var leftSlots = new List<LayoutChildSlot>();
        var rowHeight = 0d;

        foreach (var item in leftDefinitions) {
            AddText(item.Id, item.Content, item.Font);
            var height = (metrics[item.Id].AscenderPx - metrics[item.Id].DescenderPx) / output.PixelsPerDu;
            rowHeight += height;
            leftSlots.Add(new LayoutChildSlot(new LayoutLeaf(item.Id) { EmptyBehavior = LayoutEmptyBehavior.Keep }) {
                Height = LayoutAxisSize.Fixed(height),
            });
        }
        var rowGap = (double)infoBar.RowGapLogical;
        rowHeight += rowGap * Math.Max(0, leftSlots.Count - 1);
        var left = new LayoutContainer("classic-left-group") {
            Direction = LayoutStackDirection.Vertical,
            CrossAlignment = LayoutAlignment.Start,
            EmptyBehavior = LayoutEmptyBehavior.Keep,
            Overflow = LayoutOverflow.Visible,
            Gap = rowGap,
            Children = leftSlots,
        };
        var parameterSlots = new List<LayoutChildSlot>();
        foreach (var item in combination.Items.OfType<CombinationTextInfoBarItem>()) {
            AddText(item.Id, item.Content, item.Font);
            parameterSlots.Add(new LayoutChildSlot(new LayoutLeaf(item.Id) { EmptyBehavior = LayoutEmptyBehavior.Keep }));
        }
        var parameters = new LayoutContainer(combination.Id) {
            Direction = LayoutStackDirection.Vertical,
            CrossAlignment = combination.HorizontalAlignment switch {
                CombinationHorizontalAlignment.Start => LayoutAlignment.Start,
                CombinationHorizontalAlignment.Center => LayoutAlignment.Center,
                CombinationHorizontalAlignment.End => LayoutAlignment.End,
                _ => throw new ArgumentOutOfRangeException(nameof(definition)),
            },
            Gap = (double)combination.RowGapLogical,
            EmptyBehavior = LayoutEmptyBehavior.Keep,
            Overflow = LayoutOverflow.Visible,
            Children = parameterSlots,
        };

        var primaryDefinition = infoBar.Items.OfType<LogoInfoBarItem>().Single(item => item.Id == "primary-logo");
        var primaryId = showPrimaryLogo
            ? new LogoBrandResolver(logos).ResolveAssetId(primaryLogoAssetId, metadata.CameraMake, primaryDefinition.AssetId)
            : null;
        var logoBoxes = new Dictionary<string, DuSize>(StringComparer.Ordinal);
        var standardLogoHeights = new Dictionary<string, double>(StringComparer.Ordinal);
        var rightSlots = new List<LayoutChildSlot>();
        // Legacy right anchors grow leftwards. Its physical logo order is Logo2 × Logo1.
        if (secondaryLogoAssetId is not null) {
            rightSlots.Add(Logo("secondary-logo", secondaryLogoAssetId));
        }
        if (primaryId is not null && secondaryLogoAssetId is not null) {
            var connector = infoBar.Items.OfType<ConnectorInfoBarItem>().Single();
            var referenceHeight = Math.Min(rowHeight, standardLogoHeights.Values.Max());
            // The primary standard height also participates in the old connector reference.
            referenceHeight = Math.Min(rowHeight, Math.Max(referenceHeight, StandardLogoHeight(logos.ResolveRequired(primaryId))));
            var emDu = referenceHeight * (double)connector.VisualScale;
            paints[connector.Id] = new ContainerTextPaint(connector.Symbol, infoBar.DefaultFontId!,
                new ContainerFontSize(emDu, ContainerFontSizeUnit.Du), connector.Color ?? Black);
            rightSlots.Add(new LayoutChildSlot(new LayoutLeaf(connector.Id)));
        }
        if (primaryId is not null) {
            rightSlots.Add(Logo(primaryDefinition.Id, primaryId));
        }
        var dividerWidth = Math.Max(1d, Math.Round(rowHeight * output.PixelsPerDu * (double)divider.ThicknessScale,
            MidpointRounding.AwayFromZero)) / output.PixelsPerDu;
        var dividerHeight = rowHeight * (double)divider.VisualScale;
        if (logoBoxes.Count > 0) {
            paints[divider.Id] = new ContainerRectanglePaint(new DuSize(dividerWidth, dividerHeight), divider.Color);
            rightSlots.Add(new LayoutChildSlot(new LayoutLeaf(divider.Id, LayoutLeafKind.Rule)));
        }
        rightSlots.Add(new LayoutChildSlot(parameters));
        var right = new LayoutContainer("classic-right-group") {
            Gap = (double)infoBar.ItemGapLogical,
            EmptyBehavior = LayoutEmptyBehavior.Keep,
            Overflow = LayoutOverflow.Visible,
            Children = rightSlots,
        };
        var root = new LayoutContainer("classic-root") {
            Kind = LayoutContainerKind.Grid,
            Columns = [LayoutAxisSize.Fill(), LayoutAxisSize.Fill()],
            Rows = [LayoutAxisSize.Fill()],
            Children = [
                new LayoutChildSlot(left) {
                    Column = 0, HorizontalAlignment = LayoutAlignment.Start,
                },
                new LayoutChildSlot(right) {
                    Column = 1, HorizontalAlignment = LayoutAlignment.End,
                    Height = LayoutAxisSize.Fixed(rowHeight),
                },
            ],
        };
        var originalSide = definition.Frame.Bottom;
        var placementId = "frame." + side.ToString().ToLowerInvariant();
        var thickness = new LayoutLength((double)originalSide.Percent!.Value / 100d,
            side is CanvasSide.Top or CanvasSide.Bottom ? LayoutLengthReference.PhotoHeight : LayoutLengthReference.PhotoWidth);
        var document = new ContainerPaintDocument {
            Layout = new ContainerLayoutDocument {
                InfoBars = [new LayoutInfoBar(infoBar.Id, root)],
                Placements = [new FrameContainerPlacement(placementId, infoBar.Id, LayoutAxisSize.Fixed(thickness))],
                Frame = new ContainerFrame {
                    Top = Edge(CanvasSide.Top), Right = Edge(CanvasSide.Right),
                    Bottom = Edge(CanvasSide.Bottom), Left = Edge(CanvasSide.Left),
                },
            },
            Leaves = paints,
            SurfaceColors = new Dictionary<string, ArgbColor>(StringComparer.Ordinal) {
                [placementId] = infoBar.BackgroundColor ?? White,
            },
            CanvasColor = White,
        };
        return new(document, definition, texts, metrics, rowHeight, logoBoxes, standardLogoHeights,
            dividerWidth, dividerHeight);

        void AddText(string id, TextContent content, FontSpec font) {
            if (font.Bold || font.Italic) {
                throw new NotSupportedException("This fixture requires registered real faces rather than synthetic style flags.");
            }
            var text = emptyTextIds?.Contains(id) == true ? string.Empty
                : resolver.Resolve(content, metadata, definition.MetadataDefaults).Text;
            var fontId = TemplateFontIdResolver.Resolve(font.FontId, infoBar.DefaultFontId);
            var face = fonts.ResolveRequired(fontId);
            // Old point labels described normalized 96-DPI logical pixels.
            // Their visual intent becomes du, never physical output pt.
            var emDu = (double)(font.FontSizePt * 96m / 72m);
            paints[id] = new ContainerTextPaint(text, fontId, new ContainerFontSize(emDu, ContainerFontSizeUnit.Du), font.Color ?? Black);
            texts[id] = text;
            metrics[id] = measurement.Measure(face.AbsolutePath, string.IsNullOrWhiteSpace(text) ? "M" : text,
                emDu * output.PixelsPerDu, face.FreeTypeFaceIndex, fontFallbacks: RequiredGlyphs);
        }

        double StandardLogoHeight(ResolvedLogo logo) {
            var aspect = (double)(logo.IntrinsicSize.WidthPx / logo.IntrinsicSize.HeightPx);
            var rule = logo.SizingRule ?? LogoSizingRule.Select(logo.IntrinsicSize);
            return Math.Min((double)rule.HeightLogical, (double)rule.WidthLogical / aspect)
                * (double)LogoSizeSettings.ResolveScale(infoBar.LogoScalePercent ?? 0m)
                * (double)(infoBar.LogoBaseScale ?? 1m);
        }

        LayoutChildSlot Logo(string id, string assetId) {
            var logo = logos.ResolveRequired(assetId);
            var standardHeight = StandardLogoHeight(logo);
            var height = Math.Min(standardHeight, rowHeight);
            var aspect = (double)(logo.IntrinsicSize.WidthPx / logo.IntrinsicSize.HeightPx);
            var box = new DuSize(height * aspect, height);
            logoBoxes[id] = box;
            standardLogoHeights[id] = standardHeight;
            paints[id] = new ContainerGraphicPaint(assetId, box);
            return new LayoutChildSlot(new LayoutLeaf(id));
        }

        ContainerFrameEdge Edge(CanvasSide edge) {
            if (edge == side) {
                return ContainerFrameEdge.InfoBar(placementId);
            }
            // Moving the information bar projects its former side to the same
            // border design as the other sides, without rotating the content.
            var percent = definition.Frame.GetSide(edge).Type == FrameSideType.Border
                ? definition.Frame.GetSide(edge).Percent!.Value : definition.Frame.Top.Percent!.Value;
            return ContainerFrameEdge.Border(new LayoutLength((double)percent * 10d));
        }
    }
}

internal sealed record EvaluatedClassicContainerFixture(
    ContainerPaintDocument Document,
    WatermarkTemplate Definition,
    IReadOnlyDictionary<string, string> Texts,
    IReadOnlyDictionary<string, TextMeasurement> Metrics,
    double CompactRowsHeightDu,
    IReadOnlyDictionary<string, DuSize> LogoDesignBoxes,
    IReadOnlyDictionary<string, double> StandardLogoHeightsDu,
    double DividerWidthDu,
    double DividerHeightDu);
