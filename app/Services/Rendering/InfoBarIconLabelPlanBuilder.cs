using Parergon.App.Models.Fonts;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Rendering;

public sealed partial class InfoBarPlanBuilder {
    private PendingInfoBarItem[] ResolvePendingItems(
        MetadataDefaults metadataDefaults,
        ImageMetadata metadata,
        EffectiveInfoBar infoBar,
        VisualScale visualScale,
        double localScale,
        List<FontRegistryWarning> warnings,
        bool allowMultiline = false) {
        var items = new List<PendingInfoBarItem>();
        var definitions = infoBar.Items.Where(item => item.IsActive).ToArray();
        var logos = definitions.OfType<EffectiveLogoInfoBarItem>().ToDictionary(
            item => item.Id,
            item => ResolveLogoItem(item, metadata, visualScale, localScale,
                infoBar.LogoScalePercent, infoBar.LegacyLogoSizePercent,
                infoBar.LogoBaseScale), StringComparer.Ordinal);
        var visibleLogos = logos.Values.OfType<PendingLogoInfoBarItem>()
            .Where(item => item.GridItem.IsVisible).ToArray();
        var declaredLogoGroups = infoBar.Items.OfType<EffectiveLogoInfoBarItem>()
            .Select(item => (item.Row, item.RowSpan, item.Column)).ToHashSet();
        var visibleLogoCounts = visibleLogos
            .GroupBy(item => (item.GridItem.Row, item.GridItem.RowSpan, item.GridItem.Column))
            .ToDictionary(group => group.Key, group => group.Count());
        var logoReferenceHeight = definitions.OfType<EffectiveLogoInfoBarItem>()
            .Where(item => item.LogoHeightLogical is null)
            .Select(item => logos[item.Id])
            .OfType<PendingLogoInfoBarItem>()
            .Where(item => item.GridItem.IsVisible)
            .Select(item => (double?)item.TargetHeightPx)
            .Max();
        foreach (var definition in definitions) {
            var group = (definition.Row, definition.RowSpan, definition.Column);
            var visibleLogoCount = visibleLogoCounts.GetValueOrDefault(group);
            if (definition is EffectiveConnectorInfoBarItem { Id: "logo-connector" }
                && visibleLogoCount < 2) {
                continue;
            }
            // This reserved divider separates a declared logo group from its
            // metadata. Hide it before measurement when that group is empty;
            // unrelated dividers and templates without logo slots stay intact.
            if (definition is EffectiveDividerInfoBarItem { Id: "metadata-divider" }
                && declaredLogoGroups.Contains(group) && visibleLogoCount == 0) {
                continue;
            }
            var pending = definition is EffectiveLogoInfoBarItem
                ? logos[definition.Id]
                : definition is EffectiveIconInfoBarItem { Label: not null } icon
                ? ResolveLabeledIcon(icon, infoBar, metadataDefaults, metadata,
                    visualScale, localScale, warnings)
                : ResolveItem(metadataDefaults, metadata, infoBar.DefaultFontId, definition,
                    visualScale, localScale, warnings, allowMultiline, infoBar.LogoScalePercent,
                    infoBar.LegacyLogoSizePercent, logoReferenceHeight, infoBar.LogoBaseScale);
            if (pending is not null) {
                items.Add(pending);
            }
        }

        // Identical frames form one visual column even when their labels use
        // different fonts or point sizes. Keep the SVG's true aspect ratio.
        foreach (var group in items.OfType<PendingLabeledIconInfoBarItem>().GroupBy(item => item.AssetId)) {
            var height = group.Max(item => item.HeightPx);
            foreach (var item in group) {
                item.SetHeight(height);
            }
        }
        return items.ToArray();
    }

    private PendingLabeledIconInfoBarItem ResolveLabeledIcon(
        EffectiveIconInfoBarItem item,
        EffectiveInfoBar infoBar,
        MetadataDefaults metadataDefaults,
        ImageMetadata metadata,
        VisualScale visualScale,
        double localScale,
        List<FontRegistryWarning> warnings) {
        var label = item.Label ?? throw new InvalidOperationException("A labeled icon requires a label.");
        var source = infoBar.Items.OfType<EffectiveTextInfoBarItem>()
            .SingleOrDefault(candidate => candidate.Id == label.FontSourceItemId)
            ?? throw new InvalidOperationException($"Icon '{item.Id}' has no matching text font source.");
        var font = new FontSpec {
            FontId = source.Font.FontId,
            FontSizePt = source.Font.FontSizePt * label.FontSizeScale,
            Color = source.Font.Color,
            AutoForeground = source.Font.AutoForeground,
            Bold = source.Font.Bold,
            Italic = source.Font.Italic,
        };
        var content = ResolveTextContent(metadataDefaults, metadata,
            new TextContent { Segments = [new LiteralText { Value = label.Text }] },
            font, visualScale, localScale, warnings);
        var frame = _iconRegistry.ResolveRequired(item.AssetId) with {
            TintColor = content.Color,
            AutoForeground = content.AutoForeground,
        };
        var minimumHeight = ResolveVisualMeasurement(item.HeightLogical, visualScale, localScale, "Icon height");
        return new PendingLabeledIconInfoBarItem(CreateGridItem(item), frame, content, minimumHeight);
    }

    private sealed class PendingLabeledIconInfoBarItem : PendingInfoBarItem {
        private readonly ResolvedLogo _frame;
        private readonly PendingTextContent _label;
        private readonly double _aspectRatio;
        private readonly ContentPixelRect _ink;
        private InfoBarIntrinsicSize _size;

        public PendingLabeledIconInfoBarItem(
            InfoBarGridItem gridItem,
            ResolvedLogo frame,
            PendingTextContent label,
            double minimumHeight) : base(gridItem) {
            _frame = frame;
            _label = label;
            _aspectRatio = decimal.ToDouble(frame.IntrinsicSize.WidthPx / frame.IntrinsicSize.HeightPx);
            var metrics = label.Measurement;
            _ink = metrics.InkBounds.HasInk
                ? new ContentPixelRect(metrics.InkBounds.LeftPx, metrics.InkBounds.TopPx,
                    metrics.InkBounds.WidthPx, metrics.InkBounds.HeightPx)
                : new ContentPixelRect(0, -metrics.AscenderPx, metrics.AdvanceWidthPx, metrics.LineHeightPx);
            var horizontalPadding = Math.Max(2d, label.FontSizePx * 0.5d);
            var verticalPadding = Math.Max(2d, label.FontSizePx * 0.4d);
            _size = CreateSize(Math.Max(minimumHeight, Math.Max(_ink.Height + 2d * verticalPadding,
                (_ink.Width + 2d * horizontalPadding) / _aspectRatio)));
        }

        public string AssetId => _frame.AssetId;

        public double HeightPx => _size.HeightPx;

        public void SetHeight(double height) => _size = CreateSize(height);

        private InfoBarIntrinsicSize CreateSize(double height) {
            var width = height * _aspectRatio;
            if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0d || height <= 0d) {
                throw new InvalidOperationException($"Labeled icon '{GridItem.Id}' has invalid dimensions.");
            }
            return new InfoBarIntrinsicSize(width, height);
        }

        public override InfoBarRowSizingContribution GetRowSizingContribution() => GridItem.RowSpan == 1
            ? InfoBarRowSizingContribution.NonText(_size.HeightPx) : InfoBarRowSizingContribution.None;

        public override InfoBarIntrinsicSize ResolveFinalSize(ContentPixelRect spanBounds) => _size;

        public LabelValueInfoBarContent MeasureLabelValue() {
            var bounds = new ContentPixelRect(0, 0, _size.WidthPx, _size.HeightPx);
            return new LabelValueInfoBarContent(GridItem.Id, GridItem.Row, GridItem.Order, GridItem.Column,
                BuildItems(bounds, bounds), bounds, bounds);
        }

        public override IReadOnlyList<ResolvedInfoBarItem> Build(
            ResolvedInfoBarGridItem layout,
            ResolvedInfoBarGridLayout gridLayout) {
            var bounds = new ContentPixelRect(layout.X, CenterTop(layout.SpanBounds, _size.HeightPx),
                _size.WidthPx, _size.HeightPx);
            return BuildItems(bounds, layout.ClipBounds);
        }

        private IReadOnlyList<ResolvedInfoBarItem> BuildItems(ContentPixelRect bounds, ContentPixelRect clipBounds) {
            var metrics = _label.Measurement;
            // Center the visible glyphs, including italic and synthetic-bold
            // overhangs. Native receives the original shaped advance/line box.
            var textBounds = new ContentPixelRect(
                bounds.X + (bounds.Width - _ink.Width) / 2d - _ink.X,
                bounds.Y + (bounds.Height - _ink.Height) / 2d - _ink.Y - metrics.AscenderPx,
                metrics.AdvanceWidthPx, metrics.LineHeightPx);
            return [
                new ResolvedLogoInfoBarItem(GridItem.Id, bounds, clipBounds, _frame),
                new ResolvedTextInfoBarItem($"{GridItem.Id}.label", textBounds, clipBounds,
                    _label.Text!, _label.FontPath, _label.Color, _label.FontSizePx,
                    _label.FontFaceIndex, _label.SyntheticItalic, _label.SyntheticBold,
                    _label.AutoForeground, _label.FontFallbacks),
            ];
        }
    }
}
