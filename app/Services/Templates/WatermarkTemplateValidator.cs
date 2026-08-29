using Watermark.App.Models.Images;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Templates;

/// <summary>
/// Validates the breaking version-5 template domain. Geometry, visual scale,
/// and InfoBar Grid content remain explicitly separate.
/// </summary>
public sealed class WatermarkTemplateValidator {
    private static readonly IReadOnlySet<string> SupportedConnectorSymbols = new HashSet<string>(
        ["|", "+", "×", "x", "&", "·", "/"],
        StringComparer.Ordinal);

    public IReadOnlyList<TemplateValidationError> Validate(WatermarkTemplate template) {
        ArgumentNullException.ThrowIfNull(template);

        var errors = new List<TemplateValidationError>();
        if (template.FormatVersion != TemplateJsonSerializer.CurrentFormatVersion) {
            errors.Add(new TemplateValidationError(
                "$.formatVersion",
                $"Only format version {TemplateJsonSerializer.CurrentFormatVersion} is supported."));
        }

        ValidateSlug(template.Id, "$.id", errors);
        ValidateRequiredText(template.Name, "$.name", errors);
        ValidateCanvas(template.Canvas, errors);
        ValidateBackground(template.Background, errors);
        if (template.MetadataDefaults is null) {
            errors.Add(new TemplateValidationError("$.metadataDefaults", "Metadata defaults cannot be null."));
        }

        var infoBarIds = ValidateInfoBars(template.InfoBars, errors);
        ValidateFrame(template.Frame, infoBarIds, errors);
        ValidateOverlays(template.Overlays, infoBarIds, errors);
        return errors;
    }

    private static void ValidateBackground(
        TemplateBackgroundSettings? background,
        List<TemplateValidationError> errors) {
        if (background is null) {
            return;
        }

        if (!Enum.IsDefined(background.Mode)) {
            errors.Add(new TemplateValidationError(
                "$.background.mode",
                "Unsupported background mode."));
        }

        if (background.Blur is < 0 or > 100) {
            errors.Add(new TemplateValidationError(
                "$.background.blur",
                "Background blur must be between 0 and 100."));
        }
    }

    private static void ValidateCanvas(CanvasDefinition? canvas, List<TemplateValidationError> errors) {
        if (canvas is null) {
            errors.Add(new TemplateValidationError("$.canvas", "A canvas definition is required."));
            return;
        }

        if (canvas.CoordinateSystem != CoordinateSystem.Percent) {
            errors.Add(new TemplateValidationError(
                "$.canvas.coordinateSystem",
                "Only the percent coordinate system is supported."));
        }

        if (canvas.VisualReference != VisualReference.LongEdge) {
            errors.Add(new TemplateValidationError(
                "$.canvas.visualReference",
                "Visual reference must be longEdge."));
        }
    }

    private static void ValidateFrame(
        FrameDefinition? frame,
        IReadOnlySet<string> infoBarIds,
        List<TemplateValidationError> errors) {
        if (frame is null) {
            errors.Add(new TemplateValidationError("$.frame", "A four-side frame is required."));
            return;
        }

        ValidateSide(frame.Top, "$.frame.top", infoBarIds, errors);
        ValidateSide(frame.Right, "$.frame.right", infoBarIds, errors);
        ValidateSide(frame.Bottom, "$.frame.bottom", infoBarIds, errors);
        ValidateSide(frame.Left, "$.frame.left", infoBarIds, errors);
    }

    private static void ValidateSide(
        FrameSideSpec? side,
        string path,
        IReadOnlySet<string> infoBarIds,
        List<TemplateValidationError> errors) {
        if (side is null) {
            errors.Add(new TemplateValidationError(path, "A frame side is required."));
            return;
        }

        if (!Enum.IsDefined(side.Type)) {
            errors.Add(new TemplateValidationError($"{path}.type", "Unsupported frame side type."));
            return;
        }

        switch (side.Type) {
            case FrameSideType.Border:
                if (side.Percent is < 0) {
                    errors.Add(new TemplateValidationError($"{path}.percent", "Border percent cannot be negative."));
                }

                if (side.InfoBarId is not null) {
                    errors.Add(new TemplateValidationError(
                        $"{path}.infoBarId",
                        "A border side cannot reference an information bar."));
                }

                break;

            case FrameSideType.InfoBar:
                if (side.Percent is null || side.Percent <= 0) {
                    errors.Add(new TemplateValidationError(
                        $"{path}.percent",
                        "An information-bar side must have a positive percent."));
                }

                if (side.Color is not null) {
                    errors.Add(new TemplateValidationError(
                        $"{path}.color",
                        "An information-bar side cannot declare a border color."));
                }

                if (string.IsNullOrWhiteSpace(side.InfoBarId)) {
                    errors.Add(new TemplateValidationError(
                        $"{path}.infoBarId",
                        "An information-bar side must reference an information bar."));
                }
                else if (!infoBarIds.Contains(side.InfoBarId)) {
                    errors.Add(new TemplateValidationError(
                        $"{path}.infoBarId",
                        $"Information bar '{side.InfoBarId}' does not exist."));
                }

                break;

            case FrameSideType.None:
                if (side.Percent is not null) {
                    errors.Add(new TemplateValidationError($"{path}.percent", "A none side must not declare a size."));
                }

                if (side.Color is not null) {
                    errors.Add(new TemplateValidationError(
                        $"{path}.color",
                        "A none side cannot declare a border color."));
                }

                if (side.InfoBarId is not null) {
                    errors.Add(new TemplateValidationError(
                        $"{path}.infoBarId",
                        "A none side cannot reference an information bar."));
                }

                break;
        }
    }

    private static IReadOnlySet<string> ValidateInfoBars(
        List<InfoBar>? infoBars,
        List<TemplateValidationError> errors) {
        var infoBarIds = new HashSet<string>(StringComparer.Ordinal);
        if (infoBars is null) {
            errors.Add(new TemplateValidationError("$.infoBars", "Information bars cannot be null."));
            return infoBarIds;
        }

        for (var index = 0; index < infoBars.Count; index++) {
            var infoBar = infoBars[index];
            var path = $"$.infoBars[{index}]";
            if (infoBar is null) {
                errors.Add(new TemplateValidationError(path, "Information bars cannot contain null values."));
                continue;
            }

            ValidateSlug(infoBar.Id, $"{path}.id", errors);
            if (!infoBarIds.Add(infoBar.Id)) {
                errors.Add(new TemplateValidationError($"{path}.id", "Information bar IDs must be unique."));
            }

            if (infoBar.ItemGapLogical < 0) {
                errors.Add(new TemplateValidationError($"{path}.itemGapLogical", "Item gap cannot be negative."));
            }

            if (infoBar.RowGapLogical < 0) {
                errors.Add(new TemplateValidationError($"{path}.rowGapLogical", "Row gap cannot be negative."));
            }

            ValidateInfoBarItems(infoBar, path, errors);
        }

        return infoBarIds;
    }

    private static void ValidateInfoBarItems(
        InfoBar infoBar,
        string infoBarPath,
        List<TemplateValidationError> errors) {
        ArgumentNullException.ThrowIfNull(infoBar);
        var items = infoBar.Items;
        var path = $"{infoBarPath}.items";
        if (items is null || items.Count == 0) {
            errors.Add(new TemplateValidationError(path, "An information bar must contain at least one item."));
            return;
        }

        var itemIds = new HashSet<string>(StringComparer.Ordinal);
        var renderItemIds = new HashSet<string>(StringComparer.Ordinal);
        var groupOrders = new HashSet<(uint Row, uint RowSpan, InfoBarColumn Column, uint Order)>();
        var requiresDefaultFont = false;
        for (var index = 0; index < items.Count; index++) {
            var item = items[index];
            var itemPath = $"{path}[{index}]";
            if (item is null) {
                errors.Add(new TemplateValidationError(itemPath, "Information-bar items cannot contain null values."));
                continue;
            }

            ValidateSlug(item.Id, $"{itemPath}.id", errors);
            if (!itemIds.Add(item.Id)) {
                errors.Add(new TemplateValidationError($"{itemPath}.id", "Information-bar item IDs must be unique."));
            }

            if (!renderItemIds.Add(item.Id)) {
                errors.Add(new TemplateValidationError($"{itemPath}.id", "Information-bar render item IDs must be unique."));
            }

            if (!item.Optional && !item.Active) {
                errors.Add(new TemplateValidationError(
                    $"{itemPath}.active",
                    "A required item must remain active; only optional items may be inactive."));
            }

            if (item.RowSpan == 0) {
                errors.Add(new TemplateValidationError($"{itemPath}.rowSpan", "Row span must be at least one."));
            }
            else if (item.Row > uint.MaxValue - item.RowSpan) {
                errors.Add(new TemplateValidationError(
                    $"{itemPath}.rowSpan",
                    "row + rowSpan exceeds the supported unsigned range."));
            }

            if (!Enum.IsDefined(item.Column)) {
                errors.Add(new TemplateValidationError($"{itemPath}.column", "Unsupported information-bar column."));
            }
            else if (!groupOrders.Add((item.Row, item.RowSpan, item.Column, item.Order))) {
                errors.Add(new TemplateValidationError(
                    $"{itemPath}.order",
                    "Order must be unique within its (row, rowSpan, column) content group."));
            }

            switch (item) {
                case LogoInfoBarItem logo:
                    ValidateLogoAssetId(logo, itemPath, errors);
                    ValidatePositiveMeasurement(logo.LogoHeightLogical, $"{itemPath}.logoHeightLogical", errors);
                    break;

                case TextInfoBarItem text:
                    ValidateTextItem(text, itemPath, errors);
                    break;

                case ConnectorInfoBarItem connector:
                    ValidateConnectorItem(connector, itemPath, errors);
                    requiresDefaultFont |= !string.Equals(connector.Symbol, "|", StringComparison.Ordinal);
                    break;

                case DividerInfoBarItem divider:
                    ValidateDividerItem(divider, itemPath, errors);
                    break;

                case CombinationInfoBarItem combination:
                    ValidateCombinationItem(combination, itemPath, renderItemIds, errors);
                    break;

                default:
                    errors.Add(new TemplateValidationError(itemPath, "Unsupported information-bar item type."));
                    break;
            }
        }

        if (infoBar.DefaultFontId is not null) {
            ValidateRequiredText(infoBar.DefaultFontId, $"{infoBarPath}.defaultFontId", errors);
        }

        if (requiresDefaultFont && string.IsNullOrWhiteSpace(infoBar.DefaultFontId)) {
            errors.Add(new TemplateValidationError(
                $"{infoBarPath}.defaultFontId",
                "An InfoBar with a Glyph Connector requires an explicit defaultFontId."));
        }

        ValidateLogicalRows(infoBar, infoBarPath, errors);
    }

    private static void ValidateLogicalRows(
        InfoBar infoBar,
        string infoBarPath,
        List<TemplateValidationError> errors) {
        ArgumentNullException.ThrowIfNull(infoBar);
        ArgumentNullException.ThrowIfNull(infoBar.Items);

        var activeItems = infoBar.Items
            .Where(static item => item is not null && item.Active)
            .ToArray();
        if (activeItems.Length == 0) {
            errors.Add(new TemplateValidationError(
                $"{infoBarPath}.items",
                $"InfoBar '{infoBar.Id}' must contain at least one active item."));
            return;
        }

        uint rowCount = 0;
        foreach (var item in activeItems) {
            if (item is null || item.RowSpan == 0 || item.Row > uint.MaxValue - item.RowSpan) {
                return;
            }

            rowCount = Math.Max(rowCount, checked(item.Row + item.RowSpan));
        }

        for (uint row = 0; row < rowCount; row++) {
            var hasSizingItem = activeItems.Any(item => item is not null
                && item.Row == row
                && item.RowSpan == 1
                && item is TextInfoBarItem or LogoInfoBarItem or CombinationInfoBarItem);
            if (!hasSizingItem) {
                errors.Add(new TemplateValidationError(
                    $"{infoBarPath}.items",
                    $"InfoBar '{infoBar.Id}' logical row {row} has no rowSpan=1 sizing item; Text, Logo, or Combination must establish its natural height."));
            }
        }
    }

    private static void ValidateConnectorItem(
        ConnectorInfoBarItem connector,
        string path,
        List<TemplateValidationError> errors) {
        if (!IsSingleUnicodeScalar(connector.Symbol)) {
            errors.Add(new TemplateValidationError(
                $"{path}.symbol",
                "Connector symbol must contain exactly one Unicode scalar."));
        }
        else if (!SupportedConnectorSymbols.Contains(connector.Symbol)) {
            errors.Add(new TemplateValidationError(
                $"{path}.symbol",
                "Connector symbol is not supported by the initial Connector renderer."));
        }

        if (connector.VisualScale <= 0m || connector.VisualScale > 1m) {
            errors.Add(new TemplateValidationError(
                $"{path}.visualScale",
                "Connector visualScale must be greater than 0 and no greater than 1."));
        }

        if (string.Equals(connector.Symbol, "|", StringComparison.Ordinal)) {
            if (connector.ThicknessScale is null) {
                errors.Add(new TemplateValidationError(
                    $"{path}.thicknessScale",
                    "Primitive vertical Connector requires thicknessScale."));
            }
            else if (connector.ThicknessScale <= 0m || connector.ThicknessScale > 0.25m) {
                errors.Add(new TemplateValidationError(
                    $"{path}.thicknessScale",
                    "Primitive Connector thicknessScale must be greater than 0 and no greater than 0.25."));
            }
        }
        else if (connector.ThicknessScale is not null) {
            errors.Add(new TemplateValidationError(
                $"{path}.thicknessScale",
                "Glyph Connector must not declare thicknessScale."));
        }
    }

    private static void ValidateDividerItem(
        DividerInfoBarItem divider,
        string path,
        List<TemplateValidationError> errors) {
        if (divider.VisualScale <= 0m || divider.VisualScale > 1m) {
            errors.Add(new TemplateValidationError(
                $"{path}.visualScale",
                "Divider visualScale must be greater than 0 and no greater than 1."));
        }

        if (divider.ThicknessScale <= 0m || divider.ThicknessScale > 0.25m) {
            errors.Add(new TemplateValidationError(
                $"{path}.thicknessScale",
                "Divider thicknessScale must be greater than 0 and no greater than 0.25."));
        }
    }

    private static void ValidateCombinationItem(
        CombinationInfoBarItem combination,
        string path,
        ISet<string> renderItemIds,
        List<TemplateValidationError> errors) {
        if (!Enum.IsDefined(combination.Direction) || combination.Direction != CombinationDirection.Vertical) {
            errors.Add(new TemplateValidationError(
                $"{path}.direction",
                "Only vertical Combination direction is supported in template v5."));
        }

        if (!Enum.IsDefined(combination.HorizontalAlignment)) {
            errors.Add(new TemplateValidationError(
                $"{path}.horizontalAlignment",
                "Combination horizontalAlignment is unsupported."));
        }

        if (combination.RowGapLogical < 0m) {
            errors.Add(new TemplateValidationError(
                $"{path}.rowGapLogical",
                "Combination row gap cannot be negative."));
        }

        if (combination.Items is null || combination.Items.Count == 0) {
            errors.Add(new TemplateValidationError(
                $"{path}.items",
                "A Combination requires at least one leaf item."));
            return;
        }

        var localIds = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < combination.Items.Count; index++) {
            var leaf = combination.Items[index];
            var leafPath = $"{path}.items[{index}]";
            if (leaf is null) {
                errors.Add(new TemplateValidationError(leafPath, "Combination items cannot contain null values."));
                continue;
            }

            ValidateSlug(leaf.Id, $"{leafPath}.id", errors);
            if (!localIds.Add(leaf.Id) || !renderItemIds.Add(leaf.Id)) {
                errors.Add(new TemplateValidationError(
                    $"{leafPath}.id",
                    "Combination leaf IDs must be unique across the information bar."));
            }

            switch (leaf) {
                case CombinationTextInfoBarItem text:
                    ValidateCombinationTextItem(text, leafPath, errors);
                    break;
                default:
                    errors.Add(new TemplateValidationError(
                        leafPath,
                        "Combination supports only Text leaf items in template v5."));
                    break;
            }
        }
    }

    private static void ValidateCombinationTextItem(
        CombinationTextInfoBarItem text,
        string path,
        List<TemplateValidationError> errors) {
        ValidateTextContent(text.Content, $"{path}.content", errors);
        ValidateFont(text.Font, $"{path}.font", errors);
    }

    private static void ValidateLogoAssetId(
        LogoInfoBarItem logo,
        string path,
        List<TemplateValidationError> errors) {
        if (logo.Active && string.IsNullOrWhiteSpace(logo.AssetId)) {
            errors.Add(new TemplateValidationError(
                $"{path}.assetId",
                "An active Logo item requires an assetId."));
            return;
        }

        if (!string.IsNullOrWhiteSpace(logo.AssetId) && (logo.AssetId.Contains('/') || logo.AssetId.Contains('\\'))) {
            errors.Add(new TemplateValidationError(
                $"{path}.assetId",
                "Logo assetId must not contain a file path."));
        }
    }

    private static bool IsSingleUnicodeScalar(string? value) {
        if (string.IsNullOrEmpty(value)) {
            return false;
        }

        var runes = value.EnumerateRunes().GetEnumerator();
        return runes.MoveNext() && !runes.MoveNext();
    }

    private static void ValidateTextItem(
        TextInfoBarItem text,
        string path,
        List<TemplateValidationError> errors) {
        ValidateTextContent(text.Content, $"{path}.content", errors);
        ValidateFont(text.Font, $"{path}.font", errors);
    }

    private static void ValidateTextContent(
        TextContent? content,
        string path,
        List<TemplateValidationError> errors) {
        if (content is null || content.Segments is null || content.Segments.Count == 0) {
            errors.Add(new TemplateValidationError($"{path}.segments", "Text requires at least one segment."));
            return;
        }

        for (var index = 0; index < content.Segments.Count; index++) {
            switch (content.Segments[index]) {
                case MetadataField metadata:
                    ValidateRequiredText(metadata.Source, $"{path}.segments[{index}].source", errors);
                    if (!string.IsNullOrWhiteSpace(metadata.Source)
                        && !MetadataFieldNames.IsSupported(metadata.Source)) {
                        errors.Add(new TemplateValidationError(
                            $"{path}.segments[{index}].source",
                            $"Metadata source '{metadata.Source}' is not supported by MetadataField v2."));
                    }

                    if (metadata.OnMissing == MissingMetadataBehavior.Fallback) {
                        ValidateRequiredText(metadata.Fallback, $"{path}.segments[{index}].fallback", errors);
                    }

                    break;
                case LiteralText literal:
                    ValidateRequiredText(literal.Value, $"{path}.segments[{index}].value", errors);
                    break;
                default:
                    errors.Add(new TemplateValidationError(
                        $"{path}.segments[{index}]",
                        "Unsupported text segment type."));
                    break;
            }
        }
    }

    private static void ValidateFont(
        FontSpec? font,
        string path,
        List<TemplateValidationError> errors) {
        if (font is null) {
            errors.Add(new TemplateValidationError(path, "Text requires a font specification."));
            return;
        }

        ValidateRequiredText(font.FontId, $"{path}.fontId", errors);
        ValidatePositiveMeasurement(font.FontSizePt, $"{path}.fontSizePt", errors);
    }

    private static void ValidateOverlays(
        List<TemplateOverlay>? overlays,
        IReadOnlySet<string> infoBarIds,
        List<TemplateValidationError> errors) {
        if (overlays is null) {
            errors.Add(new TemplateValidationError("$.overlays", "Overlays cannot be null."));
            return;
        }

        var overlayIds = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < overlays.Count; index++) {
            var overlay = overlays[index];
            var path = $"$.overlays[{index}]";
            if (overlay is null) {
                errors.Add(new TemplateValidationError(path, "Overlays cannot contain null values."));
                continue;
            }

            ValidateSlug(overlay.Id, $"{path}.id", errors);
            if (!overlayIds.Add(overlay.Id)) {
                errors.Add(new TemplateValidationError($"{path}.id", "Overlay IDs must be unique."));
            }

            if (!Enum.IsDefined(overlay.Anchor)) {
                errors.Add(new TemplateValidationError($"{path}.anchor", "Unsupported overlay anchor."));
            }

            ValidatePositiveMeasurement(overlay.Width, $"{path}.width", errors);
            ValidatePositiveMeasurement(overlay.Height, $"{path}.height", errors);
            ValidateRequiredText(overlay.InfoBarId, $"{path}.infoBarId", errors);
            if (!string.IsNullOrWhiteSpace(overlay.InfoBarId) && !infoBarIds.Contains(overlay.InfoBarId)) {
                errors.Add(new TemplateValidationError(
                    $"{path}.infoBarId",
                    $"Information bar '{overlay.InfoBarId}' does not exist."));
            }
        }
    }

    private static void ValidatePositiveMeasurement(decimal value, string path, List<TemplateValidationError> errors) {
        if (value <= 0) {
            errors.Add(new TemplateValidationError(path, "Value must be greater than 0."));
        }
    }

    private static void ValidateSlug(string? value, string path, List<TemplateValidationError> errors) {
        if (string.IsNullOrWhiteSpace(value)) {
            errors.Add(new TemplateValidationError(path, "A non-empty slug is required."));
            return;
        }

        if (value[0] == '-' || value[^1] == '-') {
            errors.Add(new TemplateValidationError(path, "A slug cannot start or end with a hyphen."));
            return;
        }

        foreach (var character in value) {
            if (!(character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')) {
                errors.Add(new TemplateValidationError(
                    path,
                    "A slug may contain only lowercase letters, digits, and hyphens."));
                return;
            }
        }
    }

    private static void ValidateRequiredText(string? value, string path, List<TemplateValidationError> errors) {
        if (string.IsNullOrWhiteSpace(value)) {
            errors.Add(new TemplateValidationError(path, "A non-empty value is required."));
        }
    }
}
