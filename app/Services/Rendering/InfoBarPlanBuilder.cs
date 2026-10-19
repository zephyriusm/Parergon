using Parergon.App.Models.Fonts;
using Parergon.App.Models.Native;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Icons;
using Parergon.App.Services.Logos;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Resolves every active InfoBar item to a final Managed pixel plan. This
/// class owns content resolution, exact native font measurement, LogoRegistry
/// lookup, and the physical Grid. Native Contract v8 receives no row, column,
/// order, gap, logical sizing, or registry lookup work from this pipeline.
/// </summary>
public sealed partial class InfoBarPlanBuilder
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
    private readonly LogoContentBoundsReader _logoContentBoundsReader;

    internal InfoBarPlanBuilder WithFormattingOptions(MetadataFormattingOptions options) => new(
        _metadataTextResolver.WithFormattingOptions(options), _fontRegistry, _logoRegistry,
        _logoBrandResolver, _gridResolver, _textMeasurementService, _logoSourceResolver,
        _iconRegistry, _logoContentBoundsReader);

    public InfoBarPlanBuilder(
        MetadataTextResolver metadataTextResolver,
        FontRegistry fontRegistry,
        LogoRegistry logoRegistry,
        LogoBrandResolver logoBrandResolver,
        InfoBarGridResolver gridResolver,
        ITextMeasurementService textMeasurementService,
        LogoSourceResolver? logoSourceResolver = null,
        IconRegistry? iconRegistry = null,
        LogoContentBoundsReader? logoContentBoundsReader = null)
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
        _logoContentBoundsReader = logoContentBoundsReader ?? new LogoContentBoundsReader();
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
                effectiveTemplate.Definition,
                effectiveTemplate.MetadataDefaults,
                metadata,
                placement,
                visualScale,
                warnings))
            .ToArray();
        return new InfoBarPlanBuildResult(
            Array.AsReadOnly(plans),
            Array.AsReadOnly(warnings.Distinct().ToArray()));
    }

    public LabelValueInfoBarMeasurement MeasureLabelValueContent(
        MetadataDefaults metadataDefaults,
        ImageMetadata metadata,
        EffectiveInfoBar infoBar,
        VisualScale visualScale) {
        ArgumentNullException.ThrowIfNull(metadataDefaults);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(infoBar);
        if (infoBar.Layout is not { Type: InfoBarLayoutKind.LabelValue } layout) {
            throw new ArgumentException("Label/value content requires a labelValue layout.", nameof(infoBar));
        }
        var warnings = new List<FontRegistryWarning>(_fontRegistry.Warnings);
        var content = new List<LabelValueInfoBarContent>();
        var pendingById = ResolvePendingItems(metadataDefaults, metadata, infoBar,
            visualScale, 1d, warnings, allowMultiline: true)
            .ToDictionary(item => item.GridItem.Id, StringComparer.Ordinal);
        foreach (var definition in infoBar.Items.Where(item => item.IsActive)) {
            if (!pendingById.TryGetValue(definition.Id, out var pending) || !pending.GridItem.IsVisible) {
                continue;
            }
            var alignment = definition.Id == layout.HeaderItemId
                ? layout.HeaderAlignment
                : definition.Column == InfoBarColumn.Left ? layout.LabelAlignment : layout.ValueAlignment;
            var measured = pending switch {
                PendingTextInfoBarItem text => text.MeasureLabelValue(alignment),
                PendingLogoInfoBarItem logo => logo.MeasureLabelValue(),
                PendingLabeledIconInfoBarItem icon => icon.MeasureLabelValue(),
                _ => throw new NotSupportedException("Label/value information supports Logo, Icon and Text items."),
            };
            content.Add(measured);
        }
        return LabelValueInfoBarLayout.Measure(infoBar.BackgroundColor, content, layout,
            ResolveVisualMeasurement(layout.PaddingLogical, visualScale, 1d, "InfoBar padding"),
            ResolveVisualMeasurement(layout.HeaderGapLogical, visualScale, 1d, "Header gap"),
            ResolveVisualMeasurement(infoBar.ItemGapLogical, visualScale, 1d, "Item gap"),
            ResolveVisualMeasurement(infoBar.RowGapLogical, visualScale, 1d, "Row gap"),
            Array.AsReadOnly(warnings.Distinct().ToArray()));
    }

    private ResolvedInfoBarRenderPlan CreateInfoBarPlan(
        WatermarkTemplate template,
        MetadataDefaults metadataDefaults,
        ImageMetadata metadata,
        ResolvedInfoBarPlacement placement,
        VisualScale visualScale,
        List<FontRegistryWarning> warnings)
    {
        ArgumentNullException.ThrowIfNull(placement);
        var infoBar = placement.InfoBar;
        ArgumentNullException.ThrowIfNull(infoBar);
        ArgumentNullException.ThrowIfNull(infoBar.Items);

        if (infoBar.Layout?.Type == InfoBarLayoutKind.LabelValue) {
            var measurement = MeasureLabelValueContent(metadataDefaults, metadata, infoBar, visualScale);
            warnings.AddRange(measurement.Warnings);
            return measurement.Arrange(placement.PlacementId, placement.Bounds);
        }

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

        var pendingItems = ResolvePendingItems(metadataDefaults, metadata, infoBar,
            visualScale, localScale, warnings);
        if (pendingItems.Length == 0)
        {
            return new ResolvedInfoBarRenderPlan(
                placement.PlacementId,
                infoBar.BackgroundColor,
                Array.Empty<ResolvedInfoBarItem>());
        }
        var pendingById = pendingItems.ToDictionary(item => item.GridItem.Id, StringComparer.Ordinal);
        var rowGapPx = ResolveRoundedVisualMeasurement(infoBar.RowGapLogical, visualScale, localScale, "Row gap");
        var gridItems = ResolveLogoOrder(template, infoBar.Id,
            pendingItems.Select(static item => item.GridItem).ToArray());
        var layout = _gridResolver.Resolve(
            infoBar.Id,
            placement.Bounds,
            ResolveVisualMeasurement(infoBar.ItemGapLogical, visualScale, localScale, "Item gap"),
            rowGapPx,
            gridItems,
            gridItem => pendingById[gridItem.Id].GetRowSizingContribution(),
            (gridItem, spanBounds) => pendingById[gridItem.Id] is PendingLogoInfoBarItem logo
                ? logo.ResolveFinalSize(logo.GetAvailableBounds(spanBounds, placement.Bounds))
                : pendingById[gridItem.Id].ResolveFinalSize(spanBounds),
            gridItem => pendingById[gridItem.Id] is PendingLogoInfoBarItem { CanShrinkHorizontally: true });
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
        bool allowMultiline = false,
        decimal logoScalePercent = LogoSizeSettings.DefaultPercent,
        decimal? legacyLogoSizePercent = null,
        double? logoReferenceHeightPx = null,
        decimal logoBaseScale = 1m)
    {
        ArgumentNullException.ThrowIfNull(item);

        return item switch
        {
            EffectiveLogoInfoBarItem logo => ResolveLogoItem(logo, metadata, visualScale, localScale,
                logoScalePercent, legacyLogoSizePercent, logoBaseScale),
            EffectiveIconInfoBarItem icon => ResolveIconItem(icon, visualScale, localScale),
            EffectiveTextInfoBarItem text => ResolveTextItem(
                metadataDefaults,
                metadata,
                text,
                visualScale,
                localScale,
                warnings,
                allowMultiline),
            EffectiveConnectorInfoBarItem connector => ResolveConnectorItem(connector, defaultFontId,
                connector.Id == "logo-connector" ? LogoSizeSettings.ResolveScale(logoScalePercent) : 1m,
                connector.Id == "logo-connector" ? legacyLogoSizePercent : null,
                connector.Id == "logo-connector" ? logoReferenceHeightPx : null),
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
        double localScale,
        decimal logoScalePercent,
        decimal? legacyLogoSizePercent,
        decimal logoBaseScale)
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

            return CreatePendingLogo(item, configuredLogo, visualScale, localScale,
                logoScalePercent, legacyLogoSizePercent, logoBaseScale);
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

        return CreatePendingLogo(item, logo, visualScale, localScale,
            logoScalePercent, legacyLogoSizePercent, logoBaseScale);
    }

    private PendingLogoInfoBarItem CreatePendingLogo(
        EffectiveLogoInfoBarItem item,
        ResolvedLogo logo,
        VisualScale visualScale,
        double localScale,
        decimal logoScalePercent,
        decimal? legacyLogoSizePercent,
        decimal logoBaseScale)
    {
        var aspectRatio = logo.IntrinsicSize.WidthPx / logo.IntrinsicSize.HeightPx;
        var logicalHeight = item.LogoHeightLogical;
        if (logicalHeight is null) {
            var sizing = logo.SizingRule ?? LogoSizingRule.Select(logo.IntrinsicSize);
            logicalHeight = Math.Min(sizing.HeightLogical, sizing.WidthLogical / aspectRatio);
        }
        var height = ResolveVisualMeasurement(
            logicalHeight.Value * LogoSizeSettings.ResolveScale(logoScalePercent),
            visualScale, localScale, "Logo height") * decimal.ToDouble(logoBaseScale);
        var width = height * decimal.ToDouble(aspectRatio);
        if (!double.IsFinite(width) || width <= 0d)
        {
            throw new InvalidOperationException(
                $"Logo asset '{logo.AssetId}' resolved to an invalid final width.");
        }

        return new PendingLogoInfoBarItem(
            CreateGridItem(item, legacyLogoSizePercent is not 0m), logo with {
                TintColor = item.TintColor,
                AutoForeground = item.AutoForeground,
            }, width, height, _logoContentBoundsReader.Read(logo), (double)((legacyLogoSizePercent ?? 100m) / 100m));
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
        bool allowMultiline = false)
    {
        var resolved = ResolveTextContent(
            metadataDefaults,
            metadata,
            item.Content,
            item.Font,
            visualScale,
            localScale,
            warnings,
            allowMultiline);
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
        bool allowMultiline = false)
    {
        ArgumentNullException.ThrowIfNull(contentDefinition);
        ArgumentNullException.ThrowIfNull(fontDefinition);

        var content = _metadataTextResolver.Resolve(contentDefinition, metadata, metadataDefaults,
            allowLineBreaks: allowMultiline);
        var resolution = _fontRegistry.ResolveForText(fontDefinition.FontId, content.Text);
        warnings.AddRange(resolution.Warnings);
        var fontFallbacks = _fontRegistry.ResolveGlyphFallbacks(resolution.Resource,
            fontDefinition.Bold, fontDefinition.Italic);
        var syntheticItalic = fontDefinition.Italic && !FontStyleSelector.IsItalic(resolution.Resource);
        var syntheticBold = fontDefinition.Bold && !FontStyleSelector.IsBold(resolution.Resource);
        var fontSizePx = ResolveVisualMeasurement(
            fontDefinition.FontSizePt * 96m / 72m,
            visualScale,
            localScale,
            "Font size");
        var lines = allowMultiline && !content.IsEmpty
            ? content.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n')
            : null;
        var measurementPlaceholder = fontFallbacks is { Latin.Count: 0, Chinese.Count: > 0 } ? "中" : "M";
        var measurement = _textMeasurementService.Measure(
            resolution.Resource.AbsolutePath,
            content.IsEmpty || lines is { Length: > 0 } && string.IsNullOrEmpty(lines[0])
                ? measurementPlaceholder : lines?[0] ?? content.Text,
            fontSizePx,
            resolution.Resource.FreeTypeFaceIndex,
            syntheticItalic,
            syntheticBold,
            fontFallbacks);
        var measuredLines = lines?.Select((line, index) => new PendingMeasuredTextLine(line,
            index == 0 ? measurement : _textMeasurementService.Measure(resolution.Resource.AbsolutePath,
                string.IsNullOrEmpty(line) ? measurementPlaceholder : line,
                fontSizePx, resolution.Resource.FreeTypeFaceIndex,
                syntheticItalic, syntheticBold, fontFallbacks))).ToArray();
        return new PendingTextContent(
            content.IsEmpty ? null : content.Text,
            resolution.Resource.AbsolutePath,
            fontDefinition.Color ?? DefaultTextColor,
            fontSizePx,
            measurement,
            measuredLines,
            resolution.Resource.FreeTypeFaceIndex,
            syntheticItalic,
            syntheticBold,
            fontDefinition.AutoForeground,
            fontFallbacks);
    }

    private PendingInfoBarItem? ResolveConnectorItem(
        EffectiveConnectorInfoBarItem item,
        string? defaultFontId,
        decimal logoScale,
        decimal? legacyLogoSizePercent,
        double? referenceHeightPx)
    {
        if (legacyLogoSizePercent == 0m) {
            return null;
        }
        // Standard connectors already receive a scaled reference height.
        var scale = (referenceHeightPx is null ? logoScale : 1m) * (legacyLogoSizePercent ?? 100m) / 100m;
        if (string.Equals(item.Symbol, "|", StringComparison.Ordinal)
            && item.ThicknessScale is not null)
        {
            return new PendingPrimitiveConnectorInfoBarItem(
                CreateGridItem(item),
                item.VisualScale * scale,
                (item.ThicknessScale ?? throw new InvalidOperationException(
                    $"Primitive Connector '{item.Id}' is missing thicknessScale.")) * scale,
                item.Color,
                item.AutoForeground,
                referenceHeightPx);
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
            item.VisualScale * scale,
            item.Color,
            font.AbsolutePath,
            font.FreeTypeFaceIndex,
            _textMeasurementService,
            item.AutoForeground,
            referenceHeightPx);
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
        private readonly LogoVerticalContentBounds? _contentBounds;
        private readonly double _displayScale;

        public bool CanShrinkHorizontally => _contentBounds is not null;
        public double TargetHeightPx => _size.HeightPx;

        public PendingLogoInfoBarItem(
            InfoBarGridItem gridItem,
            ResolvedLogo logo,
            double widthPx,
            double heightPx,
            LogoVerticalContentBounds? contentBounds = null,
            double displayScale = 1d)
            : base(gridItem)
        {
            _logo = logo ?? throw new ArgumentNullException(nameof(logo));
            _size = new InfoBarIntrinsicSize(widthPx, heightPx);
            _contentBounds = contentBounds;
            _displayScale = displayScale;
        }

        public override InfoBarRowSizingContribution GetRowSizingContribution()
        {
            return GridItem.RowSpan == 1
                ? InfoBarRowSizingContribution.NonText(_size.HeightPx)
                : InfoBarRowSizingContribution.None;
        }

        public LabelValueInfoBarContent MeasureLabelValue() {
            var container = new ContentPixelRect(0, 0, _size.WidthPx, _size.HeightPx);
            var size = ResolveFinalSize(container);
            var bounds = new ContentPixelRect(0, ResolveTop(container, size.HeightPx), size.WidthPx, size.HeightPx);
            // Reserve the complete row envelope even when artwork is smaller,
            // so opaque padding cannot cover the next label/value row.
            var envelope = new ContentPixelRect(0, 0, size.WidthPx, _size.HeightPx);
            return new LabelValueInfoBarContent(GridItem.Id, GridItem.Row, GridItem.Order, GridItem.Column,
                [new ResolvedLogoInfoBarItem(GridItem.Id, bounds, container, _logo)], envelope, envelope);
        }

        public ContentPixelRect GetAvailableBounds(ContentPixelRect spanBounds, PixelRect contentBounds) {
            if (_contentBounds is null) {
                return spanBounds;
            }
            var top = Math.Max(spanBounds.Y, contentBounds.Y);
            var bottom = Math.Min(spanBounds.Y + spanBounds.Height, contentBounds.Y + contentBounds.Height);
            // Entirely invisible rows will be omitted by the Grid resolver.
            return bottom > top
                ? new ContentPixelRect(spanBounds.X, top, spanBounds.Width, bottom - top)
                : spanBounds;
        }

        public override InfoBarIntrinsicSize ResolveFinalSize(ContentPixelRect spanBounds)
        {
            var available = ResolvePixelBounds(spanBounds);
            var center = _contentBounds?.Center ?? 0.5d;
            var requiredHeight = 2d * Math.Max(center, 1d - center) * _size.HeightPx;
            var scale = Math.Min(1d, available.Height / requiredHeight);
            if (CanShrinkHorizontally) {
                scale = Math.Min(scale, available.Width / _size.WidthPx);
            }
            if (!double.IsFinite(scale) || scale <= 0d)
            {
                throw new InvalidOperationException("Logo containment scale could not be represented.");
            }

            var width = _size.WidthPx * scale * _displayScale;
            var height = _size.HeightPx * scale * _displayScale;
            // A nonzero percentage can become subpixel at preview scale.
            // Native must still receive a rectangle that rounds to at least one pixel.
            return _contentBounds is null
                ? new InfoBarIntrinsicSize(width, height)
                : new InfoBarIntrinsicSize(Math.Max(0.5d, width), Math.Max(0.5d, height));
        }

        private ContentPixelRect ResolvePixelBounds(ContentPixelRect container) {
            if (_contentBounds is null) {
                return container;
            }
            // Match Native's ceil/floor clip edges before fitting the full canvas.
            var top = Math.Ceiling(container.Y);
            var bottom = Math.Floor(container.Y + container.Height);
            return bottom > top
                ? new ContentPixelRect(container.X, top, container.Width, bottom - top)
                : container;
        }

        private double ResolveTop(ContentPixelRect container, double height) {
            if (_contentBounds is null) {
                return CenterTop(container, height);
            }
            var available = ResolvePixelBounds(container);
            var top = available.Y + available.Height / 2d - height * _contentBounds.Value.Center;
            var rasterHeight = Math.Round(height, MidpointRounding.AwayFromZero);
            var lastTop = available.Y + available.Height - Math.Max(height, rasterHeight);
            // Native rounds position and size independently. Keep both the
            // logical rectangle and its rounded raster inside the same clip.
            return Math.Clamp(top, available.Y, Math.Max(available.Y, lastTop));
        }

        public override IReadOnlyList<ResolvedInfoBarItem> Build(
            ResolvedInfoBarGridItem layout,
            ResolvedInfoBarGridLayout gridLayout)
        {
            var container = _contentBounds is null ? layout.SpanBounds : layout.ClipBounds;
            var size = ResolveFinalSize(container);
            if (CanShrinkHorizontally && layout.WidthPx < size.WidthPx) {
                size = new InfoBarIntrinsicSize(Math.Max(0.5d, layout.WidthPx),
                    Math.Max(0.5d, size.HeightPx * layout.WidthPx / size.WidthPx));
            }
            var x = layout.X;
            if (CanShrinkHorizontally) {
                var left = Math.Ceiling(container.X);
                var right = Math.Floor(container.X + container.Width);
                // If fixed content already exceeds the bar, preserve the
                // group's clipped positions instead of stacking logos at an edge.
                if (right > left && x >= container.X && x < container.X + container.Width) {
                    x = Math.Clamp(x, left, right - 1d);
                    // Native rounds position and size separately, as on the vertical axis.
                    var width = Math.Min(right - x, right - Math.Round(x, MidpointRounding.AwayFromZero));
                    if (width < size.WidthPx) {
                        size = new InfoBarIntrinsicSize(width,
                            Math.Max(0.5d, size.HeightPx * width / size.WidthPx));
                    }
                }
            }
            return new ResolvedInfoBarItem[] {
                new ResolvedLogoInfoBarItem(
                    layout.Id,
                    new ContentPixelRect(
                        x,
                        ResolveTop(container, size.HeightPx),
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
                _content.HasSyntheticBold && _content.Measurement.InkBounds.HasInk
                    ? Math.Max(_content.Measurement.AscenderPx, -_content.Measurement.InkBounds.TopPx)
                    : _content.Measurement.AscenderPx,
                _content.HasSyntheticBold && _content.Measurement.InkBounds.HasInk
                    ? Math.Max(-_content.Measurement.DescenderPx, _content.Measurement.InkBounds.BottomPx)
                    : -_content.Measurement.DescenderPx);
        }

        public LabelValueInfoBarContent MeasureLabelValue(CombinationHorizontalAlignment alignment) {
            var lines = _content.Lines ?? [new PendingMeasuredTextLine(_content.Text ?? string.Empty, _content.Measurement)];
            var items = new List<ResolvedInfoBarItem>();
            var ink = new List<ContentPixelRect>();
            var lineBoxes = new List<ContentPixelRect>();
            var y = 0d;
            for (var index = 0; index < lines.Count; index++) {
                var line = lines[index];
                var metrics = line.Measurement;
                var topPadding = _content.HasSyntheticBold ? ResolveInkTopPadding(metrics) : 0d;
                var bounds = new ContentPixelRect(0, y + topPadding, metrics.AdvanceWidthPx, metrics.LineHeightPx);
                lineBoxes.Add(bounds);
                if (!string.IsNullOrEmpty(line.Text)) {
                    var visual = metrics.InkBounds.HasInk
                        ? new ContentPixelRect(metrics.InkBounds.LeftPx,
                            bounds.Y + metrics.AscenderPx + metrics.InkBounds.TopPx,
                            metrics.InkBounds.WidthPx, metrics.InkBounds.HeightPx)
                        : bounds;
                    // Each line follows its column's visual alignment, including
                    // italic overhangs and synthetic styles.
                    var x = -visual.X - visual.Width * LabelValueInfoBarLayout.AlignmentFraction(alignment);
                    bounds = new ContentPixelRect(x, bounds.Y, bounds.Width, bounds.Height);
                    visual = new ContentPixelRect(visual.X + x, visual.Y, visual.Width, visual.Height);
                    lineBoxes[^1] = bounds;
                    ink.Add(visual);
                    items.Add(new ResolvedTextInfoBarItem(index == 0 ? GridItem.Id : $"{GridItem.Id}.line-{index + 1}",
                        bounds, bounds, line.Text, _content.FontPath, _content.Color, _content.FontSizePx,
                        _content.FontFaceIndex, _content.SyntheticItalic, _content.SyntheticBold,
                        _content.AutoForeground, _content.FontFallbacks));
                }
                y += _content.HasSyntheticBold ? ResolveInkLineHeight(metrics) : metrics.LineHeightPx;
            }
            var visualBounds = LabelValueInfoBarLayout.Union(ink.Count > 0 ? ink : lineBoxes);
            var extent = LabelValueInfoBarLayout.Union(lineBoxes.Append(visualBounds));
            return new LabelValueInfoBarContent(GridItem.Id, GridItem.Row, GridItem.Order, GridItem.Column,
                items, extent, visualBounds);
        }

        public override InfoBarIntrinsicSize ResolveFinalSize(ContentPixelRect spanBounds)
        {
            return new InfoBarIntrinsicSize(
                _content.LayoutWidthPx,
                _content.LayoutHeightPx);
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
                        layout.X + _content.PenOffsetPx,
                        baseline.Value - _content.Measurement.AscenderPx,
                        _content.HasSyntheticStyle ? _content.Measurement.AdvanceWidthPx : layout.WidthPx,
                        _content.Measurement.LineHeightPx),
                    layout.ClipBounds,
                    _content.Text,
                    _content.FontPath,
                    _content.Color,
                    _content.FontSizePx,
                    _content.FontFaceIndex,
                    _content.SyntheticItalic,
                    _content.SyntheticBold,
                    _content.AutoForeground,
                    _content.FontFallbacks),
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
                            ResolveLeafX(layout.X, layout.WidthPx, content.LayoutWidthPx) + content.PenOffsetPx,
                            currentY + content.PenTopOffsetPx,
                            content.Measurement.AdvanceWidthPx,
                            content.Measurement.LineHeightPx),
                        layout.ClipBounds,
                        content.Text,
                        content.FontPath,
                        content.Color,
                        content.FontSizePx,
                        content.FontFaceIndex, content.SyntheticItalic, content.SyntheticBold,
                        content.AutoForeground, content.FontFallbacks));
                }

                currentY += content.LayoutHeightPx;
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
                .Select(static leaf => leaf.Content.LayoutWidthPx)
                .DefaultIfEmpty(1d)
                .Max();
            var height = 0d;
            for (var index = 0; index < _leaves.Count; index++)
            {
                height += _leaves[index].Content.LayoutHeightPx;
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
        private readonly double? _referenceHeightPx;
        private readonly ArgbColor _color;
        private readonly bool _autoForeground;
        private readonly decimal _thicknessScale;
        private readonly decimal _visualScale;

        public PendingPrimitiveConnectorInfoBarItem(
            InfoBarGridItem gridItem,
            decimal visualScale,
            decimal thicknessScale,
            ArgbColor color,
            bool autoForeground,
            double? referenceHeightPx)
            : base(gridItem)
        {
            _visualScale = visualScale;
            _thicknessScale = thicknessScale;
            _color = color;
            _autoForeground = autoForeground;
            _referenceHeightPx = referenceHeightPx;
        }

        public override InfoBarRowSizingContribution GetRowSizingContribution()
        {
            return InfoBarRowSizingContribution.None;
        }

        public override InfoBarIntrinsicSize ResolveFinalSize(ContentPixelRect spanBounds)
        {
            var height = Math.Min(spanBounds.Height, _referenceHeightPx ?? spanBounds.Height);
            return new InfoBarIntrinsicSize(
                ResolveRoundedPixel(height * decimal.ToDouble(_thicknessScale), "Connector thickness"),
                ResolvePositivePixel(height * decimal.ToDouble(_visualScale), "Connector height"));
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
                    null,
                    AutoForeground: _autoForeground),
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
        private readonly double? _referenceHeightPx;
        private readonly ArgbColor _color;
        private readonly bool _autoForeground;
        private readonly string _fontPath;
        private readonly int _fontFaceIndex;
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
            int fontFaceIndex,
            ITextMeasurementService measurementService,
            bool autoForeground,
            double? referenceHeightPx)
            : base(gridItem)
        {
            _symbol = symbol;
            _visualScale = visualScale;
            _color = color;
            _fontPath = fontPath;
            _fontFaceIndex = fontFaceIndex;
            _measurementService = measurementService;
            _autoForeground = autoForeground;
            _referenceHeightPx = referenceHeightPx;
        }

        public override InfoBarRowSizingContribution GetRowSizingContribution()
        {
            return InfoBarRowSizingContribution.None;
        }

        public override InfoBarIntrinsicSize ResolveFinalSize(ContentPixelRect spanBounds)
        {
            var height = Math.Min(spanBounds.Height, _referenceHeightPx ?? spanBounds.Height);
            var fontSizePx = height * decimal.ToDouble(_visualScale);
            if (!double.IsFinite(fontSizePx) || fontSizePx <= 0d)
            {
                throw new InvalidOperationException("Glyph Connector fontSizePx could not be represented.");
            }

            _fontSizePx = fontSizePx;
            _measurement = _measurementService.Measure(_fontPath, _symbol, fontSizePx, _fontFaceIndex);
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
                    _fontSizePx,
                    _fontFaceIndex,
                    _autoForeground),
            };
        }
    }

    private sealed record PendingTextContent(
        string? Text,
        string FontPath,
        ArgbColor Color,
        double FontSizePx,
        TextMeasurement Measurement,
        IReadOnlyList<PendingMeasuredTextLine>? Lines = null,
        int FontFaceIndex = 0,
        bool SyntheticItalic = false,
        bool SyntheticBold = false,
        bool AutoForeground = false,
        NativeFontFallbacks? FontFallbacks = null) {
        public bool HasSyntheticBold => SyntheticBold
            || FontFallbacks is not null && FontFallbacks.Chinese.Concat(FontFallbacks.Latin)
                .Any(font => font.SyntheticBold);
        public bool HasSyntheticStyle => SyntheticItalic || SyntheticBold
            || FontFallbacks is not null && FontFallbacks.Chinese.Concat(FontFallbacks.Latin)
                .Any(font => font.SyntheticItalic || font.SyntheticBold);
        // Preserve shaped advances while reserving room for styled ink overhangs.
        public double PenOffsetPx => HasSyntheticStyle && Measurement.InkBounds.HasInk
            ? -Math.Min(0d, Measurement.InkBounds.LeftPx) : 0d;

        public double LayoutWidthPx => HasSyntheticStyle && Measurement.InkBounds.HasInk
            ? Math.Max(Measurement.AdvanceWidthPx, Measurement.InkBounds.RightPx) + PenOffsetPx
            : Measurement.AdvanceWidthPx;

        public double PenTopOffsetPx => HasSyntheticBold ? ResolveInkTopPadding(Measurement) : 0d;

        public double LayoutHeightPx => HasSyntheticBold ? ResolveInkLineHeight(Measurement) : Measurement.LineHeightPx;
    }

    private static double ResolveInkTopPadding(TextMeasurement measurement) => measurement.InkBounds.HasInk
        ? Math.Max(0d, -measurement.InkBounds.TopPx - measurement.AscenderPx) : 0d;

    private static double ResolveInkLineHeight(TextMeasurement measurement) =>
        Math.Max(measurement.LineHeightPx, measurement.InkBounds.HasInk
            ? measurement.AscenderPx + measurement.InkBounds.BottomPx : 0d) + ResolveInkTopPadding(measurement);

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
