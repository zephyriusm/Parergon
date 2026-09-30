using Watermark.App.Models.Fonts;
using Watermark.App.Models.Images;
using Watermark.App.Models.Logos;
using Watermark.App.Models.Rendering;
using Watermark.App.Models.Templates;
using Watermark.App.Services.Fonts;
using Watermark.App.Services.Icons;
using Watermark.App.Services.Logos;

namespace Watermark.App.Services.Rendering;

/// <summary>
/// Resolves every active InfoBar item to a final Managed pixel plan. This
/// class owns content resolution, exact native font measurement, LogoRegistry
/// lookup, and the physical Grid. Native Contract v8 receives no row, column,
/// order, gap, logical sizing, or registry lookup work from this pipeline.
/// </summary>
public sealed class InfoBarPlanBuilder
{
    private static readonly ArgbColor DefaultTextColor = new(255, 0, 0, 0);

    private readonly FontRegistry _fontRegistry;
    private readonly InfoBarGridResolver _gridResolver;
    private readonly LogoBrandResolver _logoBrandResolver;
    private readonly LogoRegistry _logoRegistry;
    private readonly LogoSourceResolver _logoSourceResolver;
    private readonly MetadataTextResolver _metadataTextResolver;
    private readonly ITextMeasurementService _textMeasurementService;
    private readonly IconRegistry _iconRegistry;

    public InfoBarPlanBuilder(
        MetadataTextResolver metadataTextResolver,
        FontRegistry fontRegistry,
        LogoRegistry logoRegistry,
        LogoBrandResolver logoBrandResolver,
        InfoBarGridResolver gridResolver,
        ITextMeasurementService textMeasurementService,
        LogoSourceResolver? logoSourceResolver = null,
        IconRegistry? iconRegistry = null)
    {
        _metadataTextResolver = metadataTextResolver
            ?? throw new ArgumentNullException(nameof(metadataTextResolver));
        _fontRegistry = fontRegistry ?? throw new ArgumentNullException(nameof(fontRegistry));
        _logoRegistry = logoRegistry ?? throw new ArgumentNullException(nameof(logoRegistry));
        _logoSourceResolver = logoSourceResolver ?? new LogoSourceResolver(_logoRegistry);
        _logoBrandResolver = logoBrandResolver ?? throw new ArgumentNullException(nameof(logoBrandResolver));
        _gridResolver = gridResolver ?? throw new ArgumentNullException(nameof(gridResolver));
        _textMeasurementService = textMeasurementService
            ?? throw new ArgumentNullException(nameof(textMeasurementService));
        _iconRegistry = iconRegistry ?? new IconRegistry();
    }

    public InfoBarPlanBuildResult CreateContentPlans(
        EffectiveTemplate effectiveTemplate,
        IReadOnlyList<ResolvedInfoBarPlacement> placements,
        ImageMetadata metadata,
        VisualScale visualScale)
    {
        ArgumentNullException.ThrowIfNull(effectiveTemplate);
        ArgumentNullException.ThrowIfNull(placements);
        ArgumentNullException.ThrowIfNull(metadata);

        var warnings = new List<FontRegistryWarning>(_fontRegistry.Warnings);
        var plans = placements
            .Select(placement => CreateInfoBarPlan(
                effectiveTemplate.MetadataDefaults,
                metadata,
                placement,
                visualScale,
                warnings,
                effectiveTemplate.Canvas.FixedLayout is { } fixedLayout
                    && fixedLayout.InfoBarId == placement.InfoBarId
                    ? fixedLayout.InfoLayout
                    : null))
            .ToArray();
        return new InfoBarPlanBuildResult(
            Array.AsReadOnly(plans),
            Array.AsReadOnly(warnings.Distinct().ToArray()));
    }

    public SourceSizeInfoBarMeasurement MeasureSourceSizeContent(
        EffectiveTemplate effectiveTemplate,
        ImageMetadata metadata,
        VisualScale designScale,
        int photoHeightPx) {
        ArgumentNullException.ThrowIfNull(effectiveTemplate);
        ArgumentNullException.ThrowIfNull(metadata);
        if (photoHeightPx <= 0) {
            throw new ArgumentOutOfRangeException(nameof(photoHeightPx));
        }
        var layout = effectiveTemplate.Canvas.FixedLayout
            ?? throw new ArgumentException("Source-size content requires a fixed layout.", nameof(effectiveTemplate));
        var options = layout.SourceSize
            ?? throw new ArgumentException("Source-size content requires sourceSize options.", nameof(effectiveTemplate));
        var infoLayout = layout.InfoLayout
            ?? throw new ArgumentException("Source-size content requires infoLayout options.", nameof(effectiveTemplate));
        var infoBar = effectiveTemplate.InfoBars.Single(item => item.Id == layout.InfoBarId);
        var warnings = new List<FontRegistryWarning>(_fontRegistry.Warnings);
        var content = new List<SourceSizeInfoBarContent>();
        var iconScale = new VisualScale(photoHeightPx);
        foreach (var definition in infoBar.Items.Where(item => item.IsActive)) {
            var pending = ResolveItem(effectiveTemplate.MetadataDefaults, metadata, infoBar.DefaultFontId,
                definition, definition is EffectiveIconInfoBarItem ? iconScale : designScale, 1d, warnings,
                sourceSize: true);
            if (pending is null || !pending.GridItem.IsVisible) {
                continue;
            }
            var measured = pending switch {
                PendingTextInfoBarItem text => text.MeasureSourceSize(),
                PendingLogoInfoBarItem logo => logo.MeasureSourceSize(definition is EffectiveLogoInfoBarItem),
                _ => throw new NotSupportedException("Source-size information supports Logo, Icon and Text items."),
            };
            content.Add(measured);
        }
        return SourceSizeInfoBarLayout.Measure("fixed.info", infoBar.BackgroundColor, content, infoLayout,
            options, designScale, photoHeightPx, Array.AsReadOnly(warnings.Distinct().ToArray()));
    }

    private ResolvedInfoBarRenderPlan CreateInfoBarPlan(
        MetadataDefaults metadataDefaults,
        ImageMetadata metadata,
        ResolvedInfoBarPlacement placement,
        VisualScale visualScale,
        List<FontRegistryWarning> warnings,
        FixedInfoLayout? fixedInfoLayout)
    {
        ArgumentNullException.ThrowIfNull(placement);
        var infoBar = placement.InfoBar;
        ArgumentNullException.ThrowIfNull(infoBar);
        ArgumentNullException.ThrowIfNull(infoBar.Items);

        var localScale = placement.LocalScale;
        if (!double.IsFinite(localScale) || localScale <= 0d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(placement),
                "An information-bar placement requires a positive finite local scale.");
        }

        // active=false is a structural runtime/template decision. Filter it
        // before any Grid sizing, gap calculation, layout, or Native plan;
        // empty metadata remains an independent visibility decision below.
        var activeItems = infoBar.Items.Where(static item => item.IsActive).ToArray();
        if (activeItems.Length == 0)
        {
            return new ResolvedInfoBarRenderPlan(
                placement.PlacementId,
                infoBar.BackgroundColor,
                Array.Empty<ResolvedInfoBarItem>());
        }

        var pendingItems = activeItems
            .Select(item => ResolveItem(
                metadataDefaults,
                metadata,
                infoBar.DefaultFontId,
                item,
                visualScale,
                localScale,
                warnings))
            .Where(static item => item is not null)
            .Cast<PendingInfoBarItem>()
            .ToArray();
        if (pendingItems.Length == 0)
        {
            return new ResolvedInfoBarRenderPlan(
                placement.PlacementId,
                infoBar.BackgroundColor,
                Array.Empty<ResolvedInfoBarItem>());
        }
        var pendingById = pendingItems.ToDictionary(item => item.GridItem.Id, StringComparer.Ordinal);
        var rowGapPx = ResolveRoundedVisualMeasurement(infoBar.RowGapLogical, visualScale, localScale, "Row gap");
        var gridItems = Array.AsReadOnly(pendingItems.Select(static item => item.GridItem).ToArray());
        var layout = _gridResolver.Resolve(
            infoBar.Id,
            placement.Bounds,
            ResolveVisualMeasurement(infoBar.ItemGapLogical, visualScale, localScale, "Item gap"),
            rowGapPx,
            gridItems,
            gridItem => pendingById[gridItem.Id].GetRowSizingContribution(),
            (gridItem, spanBounds) => pendingById[gridItem.Id].ResolveFinalSize(spanBounds));
        if (fixedInfoLayout is not null) {
            layout = FixedInfoBarLayoutResolver.Apply(layout, placement.Bounds, rowGapPx, gridItems,
                (gridItem, spanBounds) => pendingById[gridItem.Id].ResolveFinalSize(spanBounds), fixedInfoLayout);
        }
        var items = layout.Items
            .SelectMany(item => pendingById[item.Id].Build(item, layout))
            .ToArray();
        return new ResolvedInfoBarRenderPlan(
            placement.PlacementId,
            infoBar.BackgroundColor,
            Array.AsReadOnly(items));
    }

    private PendingInfoBarItem? ResolveItem(
        MetadataDefaults metadataDefaults,
        ImageMetadata metadata,
        string? defaultFontId,
        EffectiveInfoBarItem item,
        VisualScale visualScale,
        double localScale,
        List<FontRegistryWarning> warnings,
        bool sourceSize = false)
    {
        ArgumentNullException.ThrowIfNull(item);

        return item switch
        {
            EffectiveLogoInfoBarItem logo => ResolveLogoItem(logo, metadata, visualScale, localScale),
            EffectiveIconInfoBarItem icon => ResolveIconItem(icon, visualScale, localScale),
            EffectiveTextInfoBarItem text => ResolveTextItem(
                metadataDefaults,
                metadata,
                text,
                visualScale,
                localScale,
                warnings,
                sourceSize),
            EffectiveConnectorInfoBarItem connector => ResolveConnectorItem(connector, defaultFontId),
            EffectiveDividerInfoBarItem divider => ResolveDividerItem(divider),
            EffectiveCombinationInfoBarItem combination => ResolveCombinationItem(
                metadataDefaults,
                metadata,
                combination,
                visualScale,
                localScale,
                warnings),
            _ => throw new NotSupportedException(
                $"Information-bar item type '{item.GetType().Name}' is not supported."),
        };
    }

    private PendingLogoInfoBarItem? ResolveLogoItem(
        EffectiveLogoInfoBarItem item,
        ImageMetadata metadata,
        VisualScale visualScale,
        double localScale)
    {
        if (item.ConfiguredSource is not null)
        {
            if (!_logoSourceResolver.TryResolve(
                    item.ConfiguredSource,
                    metadata.CameraMake,
                    out var configuredLogo)
                || configuredLogo is null)
            {
                return null;
            }

            return CreatePendingLogo(item, configuredLogo, visualScale, localScale);
        }

        // Legacy template/runtime fields retain their established priority
        // chain until a typed LogoSource override is selected.
        var assetId = _logoBrandResolver.ResolveAssetId(
            item.RuntimeAssetId,
            metadata.CameraMake,
            item.AssetId);
        if (string.IsNullOrWhiteSpace(assetId))
        {
            return null;
        }

        ResolvedLogo logo;
        try
        {
            logo = _logoRegistry.ResolveRequired(assetId);
        }
        catch (LogoResolutionException)
        {
            return null;
        }

        return CreatePendingLogo(item, logo, visualScale, localScale);
    }

    private PendingLogoInfoBarItem CreatePendingLogo(
        EffectiveLogoInfoBarItem item,
        ResolvedLogo logo,
        VisualScale visualScale,
        double localScale)
    {
        var height = ResolveVisualMeasurement(item.LogoHeightLogical, visualScale, localScale, "Logo height");
        var width = height * decimal.ToDouble(
            logo.IntrinsicSize.WidthPx / logo.IntrinsicSize.HeightPx);
        if (!double.IsFinite(width) || width <= 0d)
        {
            throw new InvalidOperationException(
                $"Logo asset '{logo.AssetId}' resolved to an invalid final width.");
        }

        return new PendingLogoInfoBarItem(
            CreateGridItem(item), logo with { TintColor = item.TintColor }, width, height);
    }

    private PendingLogoInfoBarItem ResolveIconItem(
        EffectiveIconInfoBarItem item,
        VisualScale visualScale,
        double localScale) {
        var icon = _iconRegistry.ResolveRequired(item.AssetId);
        var height = ResolveVisualMeasurement(item.HeightLogical, visualScale, localScale, "Icon height");
        var width = height * decimal.ToDouble(icon.IntrinsicSize.WidthPx / icon.IntrinsicSize.HeightPx);
        if (!double.IsFinite(width) || width <= 0d || height <= 0d) {
            throw new InvalidOperationException($"Icon asset '{icon.AssetId}' resolved to an invalid size.");
        }
        return new PendingLogoInfoBarItem(CreateGridItem(item), icon, width, height);
    }

    private PendingTextInfoBarItem ResolveTextItem(
        MetadataDefaults metadataDefaults,
        ImageMetadata metadata,
        EffectiveTextInfoBarItem item,
        VisualScale visualScale,
        double localScale,
        List<FontRegistryWarning> warnings,
        bool sourceSize = false)
    {
        var resolved = ResolveTextContent(
            metadataDefaults,
            metadata,
            item.Content,
            item.Font,
            visualScale,
            localScale,
            warnings,
            sourceSize);
        return new PendingTextInfoBarItem(
            CreateGridItem(item, resolved.Text is not null),
            resolved);
    }

    private PendingCombinationInfoBarItem ResolveCombinationItem(
        MetadataDefaults metadataDefaults,
        ImageMetadata metadata,
        EffectiveCombinationInfoBarItem item,
        VisualScale visualScale,
        double localScale,
        List<FontRegistryWarning> warnings)
    {
        if (item.Direction != CombinationDirection.Vertical)
        {
            throw new NotSupportedException(
                $"Combination '{item.Id}' has unsupported direction '{item.Direction}'.");
        }

        var leaves = item.Items
            .Select(leaf => new PendingCombinationTextLeaf(
                leaf.Id,
                ResolveTextContent(
                    metadataDefaults,
                    metadata,
                    leaf.Content,
                    leaf.Font,
                    visualScale,
                    localScale,
                    warnings)))
            .ToArray();
        return new PendingCombinationInfoBarItem(
            CreateGridItem(item, leaves.Any(static leaf => leaf.Content.Text is not null)),
            item.HorizontalAlignment,
            ResolveRoundedVisualMeasurement(item.RowGapLogical, visualScale, localScale, "Combination row gap"),
            leaves);
    }

    private PendingTextContent ResolveTextContent(
        MetadataDefaults metadataDefaults,
        ImageMetadata metadata,
        TextContent contentDefinition,
        FontSpec fontDefinition,
        VisualScale visualScale,
        double localScale,
        List<FontRegistryWarning> warnings,
        bool sourceSize = false)
    {
        ArgumentNullException.ThrowIfNull(contentDefinition);
        ArgumentNullException.ThrowIfNull(fontDefinition);

        var content = _metadataTextResolver.Resolve(contentDefinition, metadata, metadataDefaults,
            allowLineBreaks: sourceSize);
        var resolution = _fontRegistry.Resolve(fontDefinition.FontId);
        warnings.AddRange(resolution.Warnings);
        var fontSizePx = ResolveVisualMeasurement(
            fontDefinition.FontSizePt * 96m / 72m,
            visualScale,
            localScale,
            "Font size");
        var lines = sourceSize && !content.IsEmpty
            ? content.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n')
            : null;
        var measurement = _textMeasurementService.Measure(
            resolution.Resource.AbsolutePath,
            content.IsEmpty || lines is { Length: > 0 } && string.IsNullOrEmpty(lines[0])
                ? "M" : lines?[0] ?? content.Text,
            fontSizePx);
        var measuredLines = lines?.Select((line, index) => new PendingMeasuredTextLine(line,
            index == 0 ? measurement : _textMeasurementService.Measure(resolution.Resource.AbsolutePath,
                string.IsNullOrEmpty(line) ? "M" : line, fontSizePx))).ToArray();
        return new PendingTextContent(
            content.IsEmpty ? null : content.Text,
            resolution.Resource.AbsolutePath,
            fontDefinition.Color ?? DefaultTextColor,
            fontSizePx,
            measurement,
            measuredLines);
    }

    private PendingInfoBarItem ResolveConnectorItem(
        EffectiveConnectorInfoBarItem item,
        string? defaultFontId)
    {
        if (string.Equals(item.Symbol, "|", StringComparison.Ordinal))
        {
            return new PendingPrimitiveConnectorInfoBarItem(
                CreateGridItem(item),
                item.VisualScale,
                item.ThicknessScale ?? throw new InvalidOperationException(
                    $"Primitive Connector '{item.Id}' is missing thicknessScale."),
                item.Color);
        }

        if (string.IsNullOrWhiteSpace(defaultFontId))
        {
            throw new InvalidOperationException(
                $"Glyph Connector '{item.Id}' requires an explicit InfoBar defaultFontId.");
        }

        var font = _fontRegistry.ResolveRequired(defaultFontId);
        return new PendingGlyphConnectorInfoBarItem(
            CreateGridItem(item),
            item.Symbol,
            item.VisualScale,
            item.Color,
            font.AbsolutePath,
            _textMeasurementService);
    }

    private static PendingDividerInfoBarItem ResolveDividerItem(EffectiveDividerInfoBarItem item)
    {
        return new PendingDividerInfoBarItem(
            CreateGridItem(item),
            item.VisualScale,
            item.ThicknessScale,
            item.Color);
    }

    private static InfoBarGridItem CreateGridItem(EffectiveInfoBarItem item, bool isVisible = true)
    {
        return new InfoBarGridItem(
            item.Id,
            item.Order,
            item.Row,
            item.RowSpan,
            item.Column,
            isVisible);
    }

    private static double ResolveVisualMeasurement(
        decimal logicalSize,
        VisualScale visualScale,
        double localScale,
        string measurementName)
    {
        if (logicalSize < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(logicalSize), $"{measurementName} cannot be negative.");
        }

        var finalPx = visualScale.ResolveLogical(logicalSize) * localScale;
        if (!double.IsFinite(finalPx) || finalPx < 0d)
        {
            throw new InvalidOperationException($"{measurementName} could not be represented as final pixels.");
        }

        return finalPx;
    }

    private static double ResolveRoundedVisualMeasurement(
        decimal logicalSize,
        VisualScale visualScale,
        double localScale,
        string measurementName)
    {
        return Math.Round(
            ResolveVisualMeasurement(logicalSize, visualScale, localScale, measurementName),
            0,
            MidpointRounding.AwayFromZero);
    }

    private abstract class PendingInfoBarItem
    {
        protected PendingInfoBarItem(InfoBarGridItem gridItem)
        {
            GridItem = gridItem ?? throw new ArgumentNullException(nameof(gridItem));
        }

        public InfoBarGridItem GridItem { get; }

        public abstract InfoBarRowSizingContribution GetRowSizingContribution();

        public abstract InfoBarIntrinsicSize ResolveFinalSize(ContentPixelRect spanBounds);

        public abstract IReadOnlyList<ResolvedInfoBarItem> Build(
            ResolvedInfoBarGridItem layout,
            ResolvedInfoBarGridLayout gridLayout);
    }

    private sealed class PendingLogoInfoBarItem : PendingInfoBarItem
    {
        private readonly ResolvedLogo _logo;
        private readonly InfoBarIntrinsicSize _size;

        public PendingLogoInfoBarItem(
            InfoBarGridItem gridItem,
            ResolvedLogo logo,
            double widthPx,
            double heightPx)
            : base(gridItem)
        {
            _logo = logo ?? throw new ArgumentNullException(nameof(logo));
            _size = new InfoBarIntrinsicSize(widthPx, heightPx);
        }

        public override InfoBarRowSizingContribution GetRowSizingContribution()
        {
            return GridItem.RowSpan == 1
                ? InfoBarRowSizingContribution.NonText(_size.HeightPx)
                : InfoBarRowSizingContribution.None;
        }

        public SourceSizeInfoBarContent MeasureSourceSize(bool isLogo) {
            var bounds = new ContentPixelRect(0, 0, _size.WidthPx, _size.HeightPx);
            return new SourceSizeInfoBarContent(GridItem.Row, GridItem.Order, false, isLogo,
                [new ResolvedLogoInfoBarItem(GridItem.Id, bounds, bounds, _logo)], bounds, bounds);
        }

        public override InfoBarIntrinsicSize ResolveFinalSize(ContentPixelRect spanBounds)
        {
            var scale = Math.Min(1d, spanBounds.Height / _size.HeightPx);
            if (!double.IsFinite(scale) || scale <= 0d)
            {
                throw new InvalidOperationException("Logo containment scale could not be represented.");
            }

            return new InfoBarIntrinsicSize(_size.WidthPx * scale, _size.HeightPx * scale);
        }

        public override IReadOnlyList<ResolvedInfoBarItem> Build(
            ResolvedInfoBarGridItem layout,
            ResolvedInfoBarGridLayout gridLayout)
        {
            var size = ResolveFinalSize(layout.SpanBounds);
            return new ResolvedInfoBarItem[] {
                new ResolvedLogoInfoBarItem(
                    layout.Id,
                    new ContentPixelRect(
                        layout.X,
                        CenterTop(layout.SpanBounds, size.HeightPx),
                        size.WidthPx,
                        size.HeightPx),
                    layout.ClipBounds,
                    _logo),
            };
        }
    }

    private sealed class PendingTextInfoBarItem : PendingInfoBarItem
    {
        private readonly PendingTextContent _content;

        public PendingTextInfoBarItem(InfoBarGridItem gridItem, PendingTextContent content)
            : base(gridItem)
        {
            _content = content ?? throw new ArgumentNullException(nameof(content));
        }

        public override InfoBarRowSizingContribution GetRowSizingContribution()
        {
            if (GridItem.RowSpan != 1)
            {
                return InfoBarRowSizingContribution.None;
            }

            return InfoBarRowSizingContribution.Text(
                _content.Measurement.AscenderPx,
                -_content.Measurement.DescenderPx);
        }

        public SourceSizeInfoBarContent MeasureSourceSize() {
            var lines = _content.Lines ?? [new PendingMeasuredTextLine(_content.Text ?? string.Empty, _content.Measurement)];
            var items = new List<ResolvedInfoBarItem>();
            var ink = new List<ContentPixelRect>();
            var lineBoxes = new List<ContentPixelRect>();
            var y = 0d;
            for (var index = 0; index < lines.Count; index++) {
                var line = lines[index];
                var metrics = line.Measurement;
                var bounds = new ContentPixelRect(0, y, metrics.AdvanceWidthPx, metrics.LineHeightPx);
                lineBoxes.Add(bounds);
                if (!string.IsNullOrEmpty(line.Text)) {
                    var visual = metrics.InkBounds.HasInk
                        ? new ContentPixelRect(metrics.InkBounds.LeftPx,
                            y + metrics.AscenderPx + metrics.InkBounds.TopPx,
                            metrics.InkBounds.WidthPx, metrics.InkBounds.HeightPx)
                        : bounds;
                    // Individual lines share the value column's visual center.
                    var x = -(visual.X + visual.Width / 2d);
                    bounds = new ContentPixelRect(x, bounds.Y, bounds.Width, bounds.Height);
                    visual = new ContentPixelRect(visual.X + x, visual.Y, visual.Width, visual.Height);
                    lineBoxes[^1] = bounds;
                    ink.Add(visual);
                    items.Add(new ResolvedTextInfoBarItem(index == 0 ? GridItem.Id : $"{GridItem.Id}.line-{index + 1}",
                        bounds, bounds, line.Text, _content.FontPath, _content.Color, _content.FontSizePx));
                }
                y += metrics.LineHeightPx;
            }
            var visualBounds = SourceSizeInfoBarLayout.Union(ink.Count > 0 ? ink : lineBoxes);
            var extent = SourceSizeInfoBarLayout.Union(lineBoxes.Append(visualBounds));
            return new SourceSizeInfoBarContent(GridItem.Row, GridItem.Order, true, false,
                items, extent, visualBounds);
        }

        public override InfoBarIntrinsicSize ResolveFinalSize(ContentPixelRect spanBounds)
        {
            return new InfoBarIntrinsicSize(
                _content.Measurement.AdvanceWidthPx,
                _content.Measurement.LineHeightPx);
        }

        public override IReadOnlyList<ResolvedInfoBarItem> Build(
            ResolvedInfoBarGridItem layout,
            ResolvedInfoBarGridLayout gridLayout)
        {
            if (_content.Text is null)
            {
                return Array.Empty<ResolvedInfoBarItem>();
            }

            var baseline = GridItem.RowSpan == 1
                ? gridLayout.GetRow(GridItem.Row).TextBaselineY
                : ResolveSpanCenteredBaseline(layout.SpanBounds);
            if (baseline is null)
            {
                throw new InvalidOperationException(
                    $"Text item '{layout.Id}' could not resolve a baseline from its logical row.");
            }

            return new ResolvedInfoBarItem[] {
                new ResolvedTextInfoBarItem(
                    layout.Id,
                    new ContentPixelRect(
                        layout.X,
                        baseline.Value - _content.Measurement.AscenderPx,
                        layout.WidthPx,
                        _content.Measurement.LineHeightPx),
                    layout.ClipBounds,
                    _content.Text,
                    _content.FontPath,
                    _content.Color,
                    _content.FontSizePx),
            };
        }

        private double ResolveSpanCenteredBaseline(ContentPixelRect spanBounds)
        {
            if (_content.Measurement.InkBounds.HasInk)
            {
                var inkTop = CenterTop(spanBounds, _content.Measurement.InkBounds.HeightPx);
                return inkTop - _content.Measurement.InkBounds.TopPx;
            }

            return CenterTop(spanBounds, _content.Measurement.LineHeightPx)
                + _content.Measurement.AscenderPx;
        }
    }

    private sealed class PendingCombinationInfoBarItem : PendingInfoBarItem
    {
        private readonly CombinationHorizontalAlignment _alignment;
        private readonly IReadOnlyList<PendingCombinationTextLeaf> _leaves;
        private readonly double _rowGapPx;

        public PendingCombinationInfoBarItem(
            InfoBarGridItem gridItem,
            CombinationHorizontalAlignment alignment,
            double rowGapPx,
            IReadOnlyList<PendingCombinationTextLeaf> leaves)
            : base(gridItem)
        {
            if (!Enum.IsDefined(alignment))
            {
                throw new ArgumentOutOfRangeException(nameof(alignment));
            }

            if (!double.IsFinite(rowGapPx) || rowGapPx < 0d)
            {
                throw new ArgumentOutOfRangeException(nameof(rowGapPx));
            }

            _alignment = alignment;
            _rowGapPx = rowGapPx;
            _leaves = leaves ?? throw new ArgumentNullException(nameof(leaves));
            if (_leaves.Count == 0)
            {
                throw new ArgumentException("A Combination requires at least one text leaf.", nameof(leaves));
            }
        }

        public override InfoBarRowSizingContribution GetRowSizingContribution()
        {
            return GridItem.RowSpan == 1
                ? InfoBarRowSizingContribution.NonText(GetNaturalSize().HeightPx)
                : InfoBarRowSizingContribution.None;
        }

        public override InfoBarIntrinsicSize ResolveFinalSize(ContentPixelRect spanBounds)
        {
            return GetNaturalSize();
        }

        public override IReadOnlyList<ResolvedInfoBarItem> Build(
            ResolvedInfoBarGridItem layout,
            ResolvedInfoBarGridLayout gridLayout)
        {
            var size = GetNaturalSize();
            var currentY = CenterTop(layout.SpanBounds, size.HeightPx);
            var items = new List<ResolvedInfoBarItem>(_leaves.Count);
            for (var index = 0; index < _leaves.Count; index++)
            {
                var leaf = _leaves[index];
                var content = leaf.Content;
                if (content.Text is not null)
                {
                    items.Add(new ResolvedTextInfoBarItem(
                        leaf.Id,
                        new ContentPixelRect(
                            ResolveLeafX(layout.X, layout.WidthPx, content.Measurement.AdvanceWidthPx),
                            currentY,
                            content.Measurement.AdvanceWidthPx,
                            content.Measurement.LineHeightPx),
                        layout.ClipBounds,
                        content.Text,
                        content.FontPath,
                        content.Color,
                        content.FontSizePx));
                }

                currentY += content.Measurement.LineHeightPx;
                if (!double.IsFinite(currentY))
                {
                    throw new InvalidOperationException("Combination leaf position could not be represented as final pixels.");
                }

                if (index < _leaves.Count - 1)
                {
                    currentY += _rowGapPx;
                    if (!double.IsFinite(currentY))
                    {
                        throw new InvalidOperationException("Combination row gap position could not be represented as final pixels.");
                    }
                }
            }

            return items;
        }

        private InfoBarIntrinsicSize GetNaturalSize()
        {
            var width = _leaves
                .Where(static leaf => leaf.Content.Text is not null)
                .Select(static leaf => leaf.Content.Measurement.AdvanceWidthPx)
                .DefaultIfEmpty(1d)
                .Max();
            var height = 0d;
            for (var index = 0; index < _leaves.Count; index++)
            {
                height += _leaves[index].Content.Measurement.LineHeightPx;
                if (!double.IsFinite(height))
                {
                    throw new InvalidOperationException("Combination natural height could not be represented as final pixels.");
                }

                if (index < _leaves.Count - 1)
                {
                    height += _rowGapPx;
                    if (!double.IsFinite(height))
                    {
                        throw new InvalidOperationException("Combination natural row gap could not be represented as final pixels.");
                    }
                }
            }

            if (!double.IsFinite(width) || width <= 0d || !double.IsFinite(height) || height <= 0d)
            {
                throw new InvalidOperationException("Combination natural size must be positive and finite.");
            }

            return new InfoBarIntrinsicSize(width, height);
        }

        private double ResolveLeafX(double left, double width, double leafWidth)
        {
            var x = _alignment switch
            {
                CombinationHorizontalAlignment.Start => left,
                CombinationHorizontalAlignment.Center => left + ((width - leafWidth) / 2d),
                CombinationHorizontalAlignment.End => left + width - leafWidth,
                _ => throw new InvalidOperationException("Combination alignment is unsupported."),
            };
            if (!double.IsFinite(x))
            {
                throw new InvalidOperationException("Combination leaf horizontal position could not be represented as final pixels.");
            }

            return x;
        }
    }

    private sealed class PendingPrimitiveConnectorInfoBarItem : PendingInfoBarItem
    {
        private readonly ArgbColor _color;
        private readonly decimal _thicknessScale;
        private readonly decimal _visualScale;

        public PendingPrimitiveConnectorInfoBarItem(
            InfoBarGridItem gridItem,
            decimal visualScale,
            decimal thicknessScale,
            ArgbColor color)
            : base(gridItem)
        {
            _visualScale = visualScale;
            _thicknessScale = thicknessScale;
            _color = color;
        }

        public override InfoBarRowSizingContribution GetRowSizingContribution()
        {
            return InfoBarRowSizingContribution.None;
        }

        public override InfoBarIntrinsicSize ResolveFinalSize(ContentPixelRect spanBounds)
        {
            return new InfoBarIntrinsicSize(
                ResolveRoundedPixel(spanBounds.Height * decimal.ToDouble(_thicknessScale), "Connector thickness"),
                ResolvePositivePixel(spanBounds.Height * decimal.ToDouble(_visualScale), "Connector height"));
        }

        public override IReadOnlyList<ResolvedInfoBarItem> Build(
            ResolvedInfoBarGridItem layout,
            ResolvedInfoBarGridLayout gridLayout)
        {
            var size = ResolveFinalSize(layout.SpanBounds);
            return new ResolvedInfoBarItem[] {
                new ResolvedConnectorInfoBarItem(
                    layout.Id,
                    new ContentPixelRect(
                        layout.X,
                        CenterTop(layout.SpanBounds, size.HeightPx),
                        size.WidthPx,
                        size.HeightPx),
                    layout.ClipBounds,
                    ConnectorRenderKind.PrimitiveVerticalLine,
                    _color,
                    null,
                    null,
                    null),
            };
        }
    }

    private sealed class PendingDividerInfoBarItem : PendingInfoBarItem
    {
        private readonly ArgbColor _color;
        private readonly decimal _thicknessScale;
        private readonly decimal _visualScale;

        public PendingDividerInfoBarItem(
            InfoBarGridItem gridItem,
            decimal visualScale,
            decimal thicknessScale,
            ArgbColor color)
            : base(gridItem)
        {
            _visualScale = visualScale;
            _thicknessScale = thicknessScale;
            _color = color;
        }

        public override InfoBarRowSizingContribution GetRowSizingContribution()
        {
            return InfoBarRowSizingContribution.None;
        }

        public override InfoBarIntrinsicSize ResolveFinalSize(ContentPixelRect spanBounds)
        {
            return new InfoBarIntrinsicSize(
                ResolveRoundedPixel(spanBounds.Height * decimal.ToDouble(_thicknessScale), "Divider thickness"),
                ResolvePositivePixel(spanBounds.Height * decimal.ToDouble(_visualScale), "Divider height"));
        }

        public override IReadOnlyList<ResolvedInfoBarItem> Build(
            ResolvedInfoBarGridItem layout,
            ResolvedInfoBarGridLayout gridLayout)
        {
            var size = ResolveFinalSize(layout.SpanBounds);
            return new ResolvedInfoBarItem[] {
                new ResolvedDividerInfoBarItem(
                    layout.Id,
                    new ContentPixelRect(
                        layout.X,
                        CenterTop(layout.SpanBounds, size.HeightPx),
                        size.WidthPx,
                        size.HeightPx),
                    layout.ClipBounds,
                    _color),
            };
        }
    }

    private sealed class PendingGlyphConnectorInfoBarItem : PendingInfoBarItem
    {
        private readonly ArgbColor _color;
        private readonly string _fontPath;
        private readonly ITextMeasurementService _measurementService;
        private readonly decimal _visualScale;
        private readonly string _symbol;
        private TextMeasurement? _measurement;
        private double? _fontSizePx;

        public PendingGlyphConnectorInfoBarItem(
            InfoBarGridItem gridItem,
            string symbol,
            decimal visualScale,
            ArgbColor color,
            string fontPath,
            ITextMeasurementService measurementService)
            : base(gridItem)
        {
            _symbol = symbol;
            _visualScale = visualScale;
            _color = color;
            _fontPath = fontPath;
            _measurementService = measurementService;
        }

        public override InfoBarRowSizingContribution GetRowSizingContribution()
        {
            return InfoBarRowSizingContribution.None;
        }

        public override InfoBarIntrinsicSize ResolveFinalSize(ContentPixelRect spanBounds)
        {
            var fontSizePx = spanBounds.Height * decimal.ToDouble(_visualScale);
            if (!double.IsFinite(fontSizePx) || fontSizePx <= 0d)
            {
                throw new InvalidOperationException("Glyph Connector fontSizePx could not be represented.");
            }

            _fontSizePx = fontSizePx;
            _measurement = _measurementService.Measure(_fontPath, _symbol, fontSizePx);
            return new InfoBarIntrinsicSize(_measurement.AdvanceWidthPx, _measurement.LineHeightPx);
        }

        public override IReadOnlyList<ResolvedInfoBarItem> Build(
            ResolvedInfoBarGridItem layout,
            ResolvedInfoBarGridLayout gridLayout)
        {
            if (_measurement is null || _fontSizePx is null)
            {
                throw new InvalidOperationException("Glyph Connector must be measured before Grid layout is materialized.");
            }

            var size = new InfoBarIntrinsicSize(
                _measurement.AdvanceWidthPx,
                _measurement.LineHeightPx);
            return new ResolvedInfoBarItem[] {
                new ResolvedConnectorInfoBarItem(
                    layout.Id,
                    new ContentPixelRect(
                        layout.X,
                        CenterTop(layout.SpanBounds, size.HeightPx),
                        size.WidthPx,
                        size.HeightPx),
                    layout.ClipBounds,
                    ConnectorRenderKind.Glyph,
                    _color,
                    _symbol,
                    _fontPath,
                    _fontSizePx),
            };
        }
    }

    private sealed record PendingTextContent(
        string? Text,
        string FontPath,
        ArgbColor Color,
        double FontSizePx,
        TextMeasurement Measurement,
        IReadOnlyList<PendingMeasuredTextLine>? Lines = null);

    private sealed record PendingMeasuredTextLine(string Text, TextMeasurement Measurement);

    private sealed record PendingCombinationTextLeaf(string Id, PendingTextContent Content);

    private static double ResolveRoundedPixel(double value, string name)
    {
        if (!double.IsFinite(value) || value <= 0d)
        {
            throw new InvalidOperationException($"{name} could not be represented as final pixels.");
        }

        return Math.Max(1d, Math.Round(value, 0, MidpointRounding.AwayFromZero));
    }

    private static double ResolvePositivePixel(double value, string name)
    {
        if (!double.IsFinite(value) || value <= 0d)
        {
            throw new InvalidOperationException($"{name} could not be represented as final pixels.");
        }

        return value;
    }

    private static double CenterTop(ContentPixelRect container, double itemHeight)
    {
        if (!double.IsFinite(itemHeight) || itemHeight <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(itemHeight), "Content height must be finite and positive.");
        }

        var top = container.Y + Math.Floor((container.Height - itemHeight) / 2d);
        if (!double.IsFinite(top))
        {
            throw new InvalidOperationException("Content vertical position could not be represented as final pixels.");
        }

        return top;
    }
}
