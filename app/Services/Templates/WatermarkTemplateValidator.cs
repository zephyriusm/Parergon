using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Templates.Capabilities;

namespace Parergon.App.Services.Templates;

/// <summary>
/// Validates legacy layouts and v7 information-bar Logo scaling. Geometry,
/// visual scale, and InfoBar Grid content remain explicitly separate.
/// </summary>
public sealed class WatermarkTemplateValidator {
    private static readonly IReadOnlySet<string> SupportedConnectorSymbols = new HashSet<string>(
        ["|", "+", "×", "x", "&", "·", "/"],
        StringComparer.Ordinal);

    public IReadOnlyList<TemplateValidationError> Validate(WatermarkTemplate template) {
        ArgumentNullException.ThrowIfNull(template);

        var errors = new List<TemplateValidationError>();
        if (!TemplateJsonSerializer.IsSupportedFormatVersion(template.FormatVersion)) {
            errors.Add(new TemplateValidationError(
                "$.formatVersion",
                "Only format version 5, 6 or 7 is supported."));
        }

        ValidateSlug(template.Id, "$.id", errors);
        ValidateRequiredText(template.Name, "$.name", errors);
        ValidateCanvas(template.Canvas, template.FormatVersion, errors);
        ValidateBackground(template.Background, errors);
        if (template.MetadataDefaults is null) {
            errors.Add(new TemplateValidationError("$.metadataDefaults", "Metadata defaults cannot be null."));
        }

        var infoBarIds = ValidateInfoBars(template.InfoBars, template.FormatVersion, errors);
        ValidateLogoDefaults(template, errors);
        ValidateFrame(template.Frame, infoBarIds, errors);
        ValidateOverlays(template.Overlays, template.FormatVersion, template.InfoBars, infoBarIds, errors);
        ValidateContentLayouts(template, errors);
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

    private static void ValidateCanvas(
        CanvasDefinition? canvas,
        int formatVersion,
        List<TemplateValidationError> errors) {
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
            errors.Add(new TemplateValidationError("$.canvas.visualReference", "Visual reference must be longEdge."));
        }

        if (canvas.InfoBarSizeReference is { } sizeReference) {
            if (formatVersion < 6) {
                errors.Add(new TemplateValidationError("$.canvas.infoBarSizeReference",
                    "InfoBar size reference requires format version 6."));
            }
            if (!Enum.IsDefined(sizeReference)) {
                errors.Add(new TemplateValidationError("$.canvas.infoBarSizeReference", "Unsupported InfoBar size reference."));
            }
        }
        if (canvas.PhotoCornerRadiusLogical < 0m || canvas.PhotoCornerRadiusLogical > 500m) {
            errors.Add(new TemplateValidationError("$.canvas.photoCornerRadiusLogical",
                "Photo corner radius must be between 0 and 500 logical units."));
        }
        if (canvas.MinimumAspectRatio is <= 0m or > 10m) {
            errors.Add(new TemplateValidationError("$.canvas.minimumAspectRatio",
                "Minimum aspect ratio must be greater than 0 and at most 10."));
        }
        if (formatVersion < 6 && (canvas.PhotoCornerRadiusLogical != 0m || canvas.MinimumAspectRatio is not null)) {
            errors.Add(new TemplateValidationError("$.canvas", "Photo rounding and minimum aspect ratio require format version 6."));
        }
    }

    private static void ValidateContentLayouts(WatermarkTemplate template, List<TemplateValidationError> errors) {
        var frame = template.Frame;
        if (frame is null) {
            return;
        }
        var sides = new[] {
            (Side: frame.Top, Name: "top"), (Side: frame.Right, Name: "right"),
            (Side: frame.Bottom, Name: "bottom"), (Side: frame.Left, Name: "left"),
        };
        foreach (var (side, name) in sides) {
            if (side is null || side.Sizing != FrameSizing.Content) {
                continue;
            }
            var path = $"$.frame.{name}.sizing";
            if (template.FormatVersion < 6) {
                errors.Add(new TemplateValidationError(path, "Content sizing requires format version 6."));
            }
            if (name is not ("left" or "right")) {
                errors.Add(new TemplateValidationError(path, "Content sizing is supported only on the left and right."));
            }
            var infoBar = template.InfoBars?.FirstOrDefault(bar => bar is not null && bar.Id == side.InfoBarId);
            if (infoBar?.Layout?.Type != InfoBarLayoutKind.LabelValue) {
                errors.Add(new TemplateValidationError(path, "Content sizing requires an information bar with labelValue layout."));
            }
        }
        if (template.Canvas?.MinimumAspectRatio is not null
            && !sides.Any(entry => entry.Side?.Sizing == FrameSizing.Content)) {
            errors.Add(new TemplateValidationError("$.canvas.minimumAspectRatio",
                "Minimum aspect ratio requires a content-sized frame side."));
        }
        if (template.InfoBars is null) {
            return;
        }
        for (var index = 0; index < template.InfoBars.Count; index++) {
            var infoBar = template.InfoBars[index];
            if (infoBar?.Layout?.Type != InfoBarLayoutKind.LabelValue) {
                continue;
            }
            var placements = sides.Where(entry => entry.Side?.Type == FrameSideType.InfoBar
                && entry.Side.InfoBarId == infoBar.Id).ToArray();
            if (placements.Length != 1 || placements[0].Side.Sizing != FrameSizing.Content) {
                errors.Add(new TemplateValidationError($"$.infoBars[{index}].layout",
                    "A labelValue information bar requires exactly one content-sized structural placement."));
            }
            if (template.Overlays?.Any(overlay => overlay is not null && overlay.InfoBarId == infoBar.Id) == true) {
                errors.Add(new TemplateValidationError($"$.infoBars[{index}].layout",
                    "A labelValue information bar cannot be referenced by an overlay."));
            }
        }
    }

    private static void ValidateInfoBarLayout(InfoBar infoBar, string path, int formatVersion, List<TemplateValidationError> errors) {
        if (infoBar.AutoForeground && formatVersion < 6) {
            errors.Add(new TemplateValidationError($"{path}.autoForeground", "Automatic foreground requires format version 6."));
        }
        if (infoBar.Layout is not { } layout) {
            return;
        }
        var layoutPath = $"{path}.layout";
        if (formatVersion < 6) {
            errors.Add(new TemplateValidationError(layoutPath, "Information-bar layouts require format version 6."));
        }
        if (!Enum.IsDefined(layout.Type)) {
            errors.Add(new TemplateValidationError($"{layoutPath}.type", "Unsupported information-bar layout."));
        }
        if (layout.PaddingLogical < 0m || layout.HeaderGapLogical < 0m) {
            errors.Add(new TemplateValidationError(layoutPath, "Layout padding and header gap cannot be negative."));
        }
        foreach (var (name, alignment) in new[] {
            ("headerAlignment", layout.HeaderAlignment), ("labelAlignment", layout.LabelAlignment),
            ("valueAlignment", layout.ValueAlignment),
        }) {
            if (!Enum.IsDefined(alignment)) {
                errors.Add(new TemplateValidationError($"{layoutPath}.{name}", "Unsupported alignment."));
            }
        }
        if (layout.HeaderItemId is not null
            && (string.IsNullOrWhiteSpace(layout.HeaderItemId)
                || infoBar.Items?.Any(item => item is not null && item.Id == layout.HeaderItemId) != true)) {
            errors.Add(new TemplateValidationError($"{layoutPath}.headerItemId", "The header must reference an item in this information bar."));
        }
        if (infoBar.Items is null) {
            return;
        }
        var slots = new HashSet<(uint Row, InfoBarColumn Column)>();
        for (var index = 0; index < infoBar.Items.Count; index++) {
            var item = infoBar.Items[index];
            if (item is null) {
                continue;
            }
            var itemPath = $"{path}.items[{index}]";
            if (item is not (LogoInfoBarItem or IconInfoBarItem or TextInfoBarItem)) {
                errors.Add(new TemplateValidationError(itemPath, "Label-value layout supports only logo, icon, and text items."));
            }
            if (item.RowSpan != 1) {
                errors.Add(new TemplateValidationError($"{itemPath}.rowSpan", "Label-value items must occupy exactly one row."));
            }
            if (item.Id == layout.HeaderItemId) {
                continue;
            }
            if (item.Column is not (InfoBarColumn.Left or InfoBarColumn.Right)) {
                errors.Add(new TemplateValidationError($"{itemPath}.column", "Label-value rows require left or right columns."));
            }
            if (!slots.Add((item.Row, item.Column))) {
                errors.Add(new TemplateValidationError(itemPath, "Each label-value row supports at most one item per column."));
            }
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

        if (!Enum.IsDefined(side.Sizing)) {
            errors.Add(new TemplateValidationError($"{path}.sizing", "Unsupported frame sizing mode."));
        }
        else if (side.Sizing == FrameSizing.Content && side.Type != FrameSideType.InfoBar) {
            errors.Add(new TemplateValidationError($"{path}.sizing", "Only information-bar sides support content sizing."));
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
                if (side.Sizing == FrameSizing.Fixed && (side.Percent is null || side.Percent <= 0)) {
                    errors.Add(new TemplateValidationError(
                        $"{path}.percent",
                        "An information-bar side must have a positive percent."));
                }
                else if (side.Percent < 0) {
                    errors.Add(new TemplateValidationError($"{path}.percent", "Information-bar percent cannot be negative."));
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
        int formatVersion,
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

            if (infoBar.LogoBaseScale is { } logoBaseScale) {
                if (formatVersion < 7) {
                    errors.Add(new TemplateValidationError($"{path}.logoBaseScale",
                        "InfoBar Logo baseline scaling requires format version 7."));
                }
                if (logoBaseScale <= 0) {
                    errors.Add(new TemplateValidationError($"{path}.logoBaseScale",
                        "Logo baseline scale must be positive."));
                }
            }

            if (infoBar.LogoScalePercent is { } logoScalePercent) {
                if (formatVersion < 7) {
                    errors.Add(new TemplateValidationError($"{path}.logoScalePercent",
                        "InfoBar Logo scaling requires format version 7."));
                }
                if (!LogoSizeSettings.IsValid(logoScalePercent)) {
                    errors.Add(new TemplateValidationError($"{path}.logoScalePercent",
                        $"Logo scale must be an integer percentage between {LogoSizeSettings.MinimumPercent} and {LogoSizeSettings.MaximumPercent}."));
                }
            }

            ValidateInfoBarLayout(infoBar, path, formatVersion, errors);
            ValidateInfoBarItems(infoBar, path, formatVersion, infoBar.Layout?.Type == InfoBarLayoutKind.LabelValue, errors);
        }

        return infoBarIds;
    }

    private static void ValidateInfoBarItems(
        InfoBar infoBar,
        string infoBarPath,
        int formatVersion,
        bool labelValue,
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
                    if (formatVersion >= 7) {
                        if (logo.LogoHeightLogical is not null) {
                            errors.Add(new TemplateValidationError($"{itemPath}.logoHeightLogical",
                                "Use infoBars[].logoScalePercent in format version 7."));
                        }
                    }
                    else {
                        ValidatePositiveMeasurement(logo.LogoHeightLogical ?? 0m, $"{itemPath}.logoHeightLogical", errors);
                    }
                    if (logo.TintColor is not null && formatVersion < 6) {
                        errors.Add(new TemplateValidationError(
                            $"{itemPath}.tintColor",
                            "Logo tint requires format version 6."));
                    }
                    if (logo.TintWithForeground && formatVersion < 6) {
                        errors.Add(new TemplateValidationError($"{itemPath}.tintWithForeground",
                            "Automatic logo tint requires format version 6."));
                    }
                    break;

                case IconInfoBarItem icon:
                    if (formatVersion < 6) {
                        errors.Add(new TemplateValidationError(itemPath, "Icon items require format version 6."));
                    }
                    ValidateRequiredText(icon.AssetId, $"{itemPath}.assetId", errors);
                    if (icon.AssetId is not null && (icon.AssetId.Contains('/') || icon.AssetId.Contains('\\'))) {
                        errors.Add(new TemplateValidationError($"{itemPath}.assetId", "Icon assetId must not contain a file path."));
                    }
                    ValidatePositiveMeasurement(icon.HeightLogical, $"{itemPath}.heightLogical", errors);
                    ValidateIconLabel(icon, items, renderItemIds, itemPath, errors);
                    break;

                case TextInfoBarItem text:
                    ValidateTextItem(text, itemPath, infoBar.DefaultFontId, errors);
                    break;

                case ConnectorInfoBarItem connector:
                    ValidateConnectorItem(connector, itemPath, errors);
                    if (connector.Color is null && !infoBar.AutoForeground) {
                        errors.Add(new TemplateValidationError($"{itemPath}.color",
                            "Connector color is required unless its InfoBar enables automatic foreground."));
                    }
                    requiresDefaultFont |= !string.Equals(connector.Symbol, "|", StringComparison.Ordinal);
                    break;

                case DividerInfoBarItem divider:
                    ValidateDividerItem(divider, itemPath, errors);
                    break;

                case CombinationInfoBarItem combination:
                    ValidateCombinationItem(combination, itemPath, infoBar.DefaultFontId, renderItemIds, errors);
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

        // Label-value layout measures only visible content and supports hidden
        // headers or parameter rows; the legacy grid still needs sizing rows.
        if (!labelValue) {
            ValidateLogicalRows(infoBar, infoBarPath, errors);
        }
    }

    private static void ValidateIconLabel(
        IconInfoBarItem icon,
        IReadOnlyList<InfoBarItem> items,
        ISet<string> renderItemIds,
        string itemPath,
        List<TemplateValidationError> errors) {
        if (icon.Label is not { } label) {
            return;
        }

        var labelPath = $"{itemPath}.label";
        if (!renderItemIds.Add($"{icon.Id}.label")) {
            errors.Add(new TemplateValidationError(
                labelPath, "The generated icon label ID must be unique across the information bar."));
        }
        ValidateRequiredText(label.Text, $"{labelPath}.text", errors);
        if (label.Text is not null && label.Text.IndexOfAny(['\r', '\n', '\u0085', '\u2028', '\u2029']) >= 0) {
            errors.Add(new TemplateValidationError(
                $"{labelPath}.text", "An icon label must contain a single line of text."));
        }

        ValidateSlug(label.FontSourceItemId, $"{labelPath}.fontSourceItemId", errors);
        if (!string.IsNullOrWhiteSpace(label.FontSourceItemId)
            && !items.Any(item => item is TextInfoBarItem
                && string.Equals(item.Id, label.FontSourceItemId, StringComparison.Ordinal))) {
            errors.Add(new TemplateValidationError(
                $"{labelPath}.fontSourceItemId",
                "An icon label must reference an independent Text item in the same information bar."));
        }

        if (label.FontSizeScale <= 0 || label.FontSizeScale > 2) {
            errors.Add(new TemplateValidationError(
                $"{labelPath}.fontSizeScale", "Icon label font size scale must be greater than 0 and at most 2."));
        }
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
                && item is TextInfoBarItem or LogoInfoBarItem or IconInfoBarItem or CombinationInfoBarItem);
            if (!hasSizingItem) {
                errors.Add(new TemplateValidationError(
                    $"{infoBarPath}.items",
                    $"InfoBar '{infoBar.Id}' logical row {row} has no rowSpan=1 sizing item; Text, Logo, Icon, or Combination must establish its natural height."));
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
        string? defaultFontId,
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
                    ValidateCombinationTextItem(text, leafPath, defaultFontId, errors);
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
        string? defaultFontId,
        List<TemplateValidationError> errors) {
        ValidateTextContent(text.Content, $"{path}.content", errors);
        ValidateFont(text.Font, $"{path}.font", defaultFontId, errors);
    }

    private static void ValidateLogoAssetId(
        LogoInfoBarItem logo,
        string path,
        List<TemplateValidationError> errors) {
        if (!string.IsNullOrWhiteSpace(logo.AssetId) && (logo.AssetId.Contains('/') || logo.AssetId.Contains('\\'))) {
            errors.Add(new TemplateValidationError(
                $"{path}.assetId",
                "Logo assetId must not contain a file path."));
        }
    }

    private static void ValidateLogoDefaults(WatermarkTemplate template, List<TemplateValidationError> errors) {
        if (template.InfoBars is null
            || template.InfoBars.Any(static infoBar => infoBar is null || infoBar.Items is null)) {
            return;
        }
        LogoSlotResolver.TryResolve(template, LogoSlot.Logo1, out var primary);
        for (var barIndex = 0; barIndex < template.InfoBars.Count; barIndex++) {
            var infoBar = template.InfoBars[barIndex];
            if (infoBar is null) {
                continue;
            }
            for (var itemIndex = 0; itemIndex < infoBar.Items.Count; itemIndex++) {
                if (infoBar.Items[itemIndex] is LogoInfoBarItem { Active: true } logo
                    && !ReferenceEquals(logo, primary?.Item)
                    && string.IsNullOrWhiteSpace(logo.AssetId)) {
                    errors.Add(new TemplateValidationError($"$.infoBars[{barIndex}].items[{itemIndex}].assetId",
                        "An active Logo item outside the Auto slot requires an assetId."));
                }
            }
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
        string? defaultFontId,
        List<TemplateValidationError> errors) {
        ValidateTextContent(text.Content, $"{path}.content", errors);
        ValidateFont(text.Font, $"{path}.font", defaultFontId, errors);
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
                    if (!MetadataValueFormats.IsSupported(metadata.Source, metadata.ValueFormat)) {
                        errors.Add(new TemplateValidationError(
                            $"{path}.segments[{index}].valueFormat",
                            "Use valueOnly for aperture, shutter speed, or ISO; labelWithSpace for aperture or ISO; "
                            + "friendlyName for camera.make. Legacy stylized is accepted for camera.model; "
                            + "camera symbols are controlled by the global setting."));
                    }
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
        string? defaultFontId,
        List<TemplateValidationError> errors) {
        if (font is null) {
            errors.Add(new TemplateValidationError(path, "Text requires a font specification."));
            return;
        }

        ValidateRequiredText(font.FontId, $"{path}.fontId", errors);
        if (!string.IsNullOrWhiteSpace(font.FontId)) {
            try {
                TemplateFontIdResolver.Resolve(font.FontId, defaultFontId);
            }
            catch (ArgumentException exception) {
                errors.Add(new TemplateValidationError($"{path}.fontId", exception.Message));
            }
        }
        ValidatePositiveMeasurement(font.FontSizePt, $"{path}.fontSizePt", errors);
    }

    private static void ValidateOverlays(
        List<TemplateOverlay>? overlays,
        int formatVersion,
        List<InfoBar>? infoBars,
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

            if (overlay.ContentLayout is { } contentLayout) {
                if (formatVersion < 6) {
                    errors.Add(new TemplateValidationError($"{path}.contentLayout", "Overlay content layout requires format version 6."));
                }
                if (!Enum.IsDefined(contentLayout)) {
                    errors.Add(new TemplateValidationError($"{path}.contentLayout", "Unsupported overlay content layout."));
                }
                if (contentLayout == OverlayContentLayout.ParameterLines
                    && infoBars?.FirstOrDefault(infoBar => infoBar is not null
                        && string.Equals(infoBar.Id, overlay.InfoBarId, StringComparison.Ordinal))?.Items
                        is { } items
                    && items.Any(item => item is not TextInfoBarItem)) {
                    errors.Add(new TemplateValidationError($"{path}.infoBarId", "Parameter-lines overlays require an information bar containing only Text items."));
                }
            }

            if (overlay.InsetLogical is { } insetLogical) {
                if (formatVersion < 6 || overlay.ContentLayout != OverlayContentLayout.ParameterLines) {
                    errors.Add(new TemplateValidationError($"{path}.insetLogical", "Overlay inset requires a format version 6 parameter-lines layout."));
                }
                if (insetLogical < 0) {
                    errors.Add(new TemplateValidationError($"{path}.insetLogical", "Overlay inset must be non-negative."));
                }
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
