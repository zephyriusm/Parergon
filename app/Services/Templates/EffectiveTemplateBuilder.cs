using System.Text;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Templates.Capabilities;

namespace Parergon.App.Services.Templates;

/// <summary>
/// Applies the explicit precedence order BuiltInDefaults &lt;
/// TemplateDefinition &lt; RuntimeOverrides without mutating either input.
/// Geometry remains intentionally unresolved: the next phase turns this
/// EffectiveTemplate into pixel coordinates.
/// </summary>
public sealed class EffectiveTemplateBuilder {
    private readonly BuiltInTemplateDefaults _defaults;
    private readonly WatermarkTemplateValidator _validator;

    public EffectiveTemplateBuilder(
        WatermarkTemplateValidator validator,
        BuiltInTemplateDefaults? defaults = null) {
        _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        _defaults = defaults ?? BuiltInTemplateDefaults.Standard;
    }

    /// <summary>
    /// Captures the application defaults that must travel with a saved template.
    /// The caller owns the returned snapshot, including its nested values.
    /// </summary>
    public BuiltInTemplateDefaults DefaultsSnapshot => new() {
        BorderPercent = _defaults.BorderPercent,
        BorderColor = _defaults.BorderColor,
        Background = _defaults.Background with { },
        MetadataDefaults = new MetadataDefaults {
            OnMissing = _defaults.MetadataDefaults.OnMissing,
        },
    };

    public EffectiveTemplate Build(
        WatermarkTemplate definition,
        RuntimeTemplateOverrides? runtimeOverrides = null,
        BuiltInTemplateDefaults? defaultsOverride = null) {
        ArgumentNullException.ThrowIfNull(definition);

        if (defaultsOverride is not null) {
            return new EffectiveTemplateBuilder(_validator, defaultsOverride)
                .Build(definition, runtimeOverrides);
        }

        var definitionErrors = _validator.Validate(definition);
        if (definitionErrors.Count != 0) {
            throw new ArgumentException(
                $"Template definition is invalid: {FormatErrors(definitionErrors)}",
                nameof(definition));
        }

        var infoBarIds = new HashSet<string>(
            definition.InfoBars.Select(static infoBar => infoBar.Id),
            StringComparer.Ordinal);
        ValidateInfoBarRuntimeOverrides(runtimeOverrides, infoBarIds);
        ValidateInfoBarSizeOverride(runtimeOverrides?.InfoBarSize, definition);
        ValidateSidebarWidthOverride(runtimeOverrides?.SidebarWidth, definition);
        if (runtimeOverrides?.LogoSizePercent is { } logoSizePercent
            && (logoSizePercent is < 0m or > 100m || logoSizePercent % 1m != 0m)) {
            throw new ArgumentOutOfRangeException(nameof(runtimeOverrides),
                "Logo size must be an integer percentage between 0 and 100.");
        }
        if (runtimeOverrides?.PhotoCorners is { } photoCorners
            && !PhotoCornersSettings.IsValidRadius(photoCorners.RadiusLogical)) {
            throw new ArgumentException(
                $"Photo corner radius must be an integer between {PhotoCornersSettings.MinimumRadiusLogical} and {PhotoCornersSettings.MaximumRadiusLogical}.",
                nameof(runtimeOverrides));
        }
        var logoSourceOverrides = ValidateLogoSourceRuntimeOverrides(
            runtimeOverrides?.Logos,
            definition);
        var defaultLogoSources = new Dictionary<(string InfoBarId, string ItemId), LogoSource>();
        foreach (var slot in new[] { LogoSlot.Logo1, LogoSlot.Logo2 }) {
            if (LogoSlotResolver.TryResolve(definition, slot, out var target) && target is not null) {
                defaultLogoSources.Add((target.InfoBarId, target.ItemId), LogoSlotResolver.GetDefaultSource(slot));
            }
        }
        var frameProjection = ResolveFrameProjection(
            definition,
            runtimeOverrides?.InfoBarPosition,
            infoBarIds);
        var frameOverrides = ProjectFrameOverrides(
            runtimeOverrides?.Frame,
            frameProjection);

        var background = BuildBackground(definition, runtimeOverrides);
        var effective = new EffectiveTemplate {
            Definition = definition,
            ResolvedPhotoCorners = runtimeOverrides?.PhotoCorners is { } corners
                ? new PhotoCornersSettings(corners.Enabled, corners.RadiusLogical)
                : null,
            ResolvedOverlays = ResolveOverlays(definition, runtimeOverrides?.OverlayPosition),
            Frame = new EffectiveFrame {
                Top = BuildSide(
                    frameProjection.GetSide(CanvasSide.Top),
                    frameOverrides?.Top,
                    CanvasSide.Top,
                    infoBarIds,
                    runtimeOverrides?.InfoBarSize,
                    runtimeOverrides?.SidebarWidth),
                Right = BuildSide(
                    frameProjection.GetSide(CanvasSide.Right),
                    frameOverrides?.Right,
                    CanvasSide.Right,
                    infoBarIds,
                    runtimeOverrides?.InfoBarSize,
                    runtimeOverrides?.SidebarWidth),
                Bottom = BuildSide(
                    frameProjection.GetSide(CanvasSide.Bottom),
                    frameOverrides?.Bottom,
                    CanvasSide.Bottom,
                    infoBarIds,
                    runtimeOverrides?.InfoBarSize,
                    runtimeOverrides?.SidebarWidth),
                Left = BuildSide(
                    frameProjection.GetSide(CanvasSide.Left),
                    frameOverrides?.Left,
                    CanvasSide.Left,
                    infoBarIds,
                    runtimeOverrides?.InfoBarSize,
                    runtimeOverrides?.SidebarWidth),
            },
            Background = background,
            InfoBars = Array.AsReadOnly(definition.InfoBars
                .Select(infoBar => BuildInfoBar(
                    infoBar,
                    FindInfoBarOverride(runtimeOverrides, infoBar.Id),
                    logoSourceOverrides,
                    defaultLogoSources,
                    background.Mode) with {
                        LegacyLogoSizePercent = FindInfoBarOverride(runtimeOverrides, infoBar.Id)?.LogoScalePercent is null
                            ? runtimeOverrides?.LogoSizePercent : null,
                    })
                .ToArray()),
        };

        return effective;
    }

    private static IReadOnlyList<TemplateOverlay>? ResolveOverlays(
        WatermarkTemplate definition,
        OverlayPositionRuntimeOverride? positionOverride) {
        if (positionOverride is null) {
            return null;
        }

        if (string.IsNullOrWhiteSpace(positionOverride.OverlayId)
            || !Enum.IsDefined(positionOverride.Anchor)) {
            throw new ArgumentException("Runtime overlay position requires a valid overlay ID and anchor.", nameof(positionOverride));
        }

        var matches = definition.Overlays.Where(overlay => string.Equals(
            overlay.Id, positionOverride.OverlayId, StringComparison.Ordinal)).ToArray();
        if (matches.Length != 1 || matches[0].ContentLayout != OverlayContentLayout.ParameterLines) {
            throw new ArgumentException(
                $"Runtime overlay position must target a parameter-lines overlay '{positionOverride.OverlayId}'.",
                nameof(positionOverride));
        }

        return Array.AsReadOnly(definition.Overlays.Select(overlay =>
            string.Equals(overlay.Id, positionOverride.OverlayId, StringComparison.Ordinal)
                ? new TemplateOverlay {
                    Id = overlay.Id,
                    Anchor = positionOverride.Anchor,
                    OffsetX = overlay.OffsetX,
                    OffsetY = overlay.OffsetY,
                    Width = overlay.Width,
                    Height = overlay.Height,
                    InfoBarId = overlay.InfoBarId,
                    ContentLayout = overlay.ContentLayout,
                    InsetLogical = overlay.InsetLogical,
                }
                : overlay).ToArray());
    }

    private BackgroundSettings BuildBackground(
        WatermarkTemplate definition,
        RuntimeTemplateOverrides? runtimeOverrides) {
        var defaults = _defaults.Background;
        var templateBackground = definition.Background;
        var mode = runtimeOverrides?.BackgroundModeOverride
            ?? templateBackground?.Mode
            ?? defaults.Mode;
        if (!Enum.IsDefined(mode)) {
            throw new ArgumentException(
                $"Background mode '{mode}' is not supported.",
                nameof(runtimeOverrides));
        }

        var templateBlur = templateBackground is null
            ? defaults.Blur
            : NormalizedIntensity.FromPercent(templateBackground.Blur);

        return new BackgroundSettings {
            Mode = mode,
            Blur = runtimeOverrides?.BackgroundBlurOverride ?? templateBlur,
            Shadow = runtimeOverrides?.BackgroundShadowOverride ?? defaults.Shadow,
        };
    }

    private static FrameProjection ResolveFrameProjection(
        WatermarkTemplate definition,
        InfoBarPositionRuntimeOverride? positionOverride,
        IReadOnlySet<string> infoBarIds) {
        var originalFrame = definition.Frame;
        if (positionOverride is null) {
            return FrameProjection.From(originalFrame);
        }

        if (string.IsNullOrWhiteSpace(positionOverride.InfoBarId)
            || !infoBarIds.Contains(positionOverride.InfoBarId)) {
            throw new ArgumentException(
                $"Runtime position override references unknown information-bar ID '{positionOverride.InfoBarId}'.",
                nameof(positionOverride));
        }

        if (!Enum.IsDefined(positionOverride.Side)) {
            throw new ArgumentException(
                $"Runtime position override uses unsupported side '{positionOverride.Side}'.",
                nameof(positionOverride));
        }

        var matchingSides = EnumerateFrameSides(originalFrame)
            .Where(entry => entry.SideSpec.Type == FrameSideType.InfoBar
                && string.Equals(
                    entry.SideSpec.InfoBarId,
                    positionOverride.InfoBarId,
                    StringComparison.Ordinal))
            .Select(static entry => entry.Side)
            .ToArray();
        if (matchingSides.Length != 1) {
            throw new ArgumentException(
                $"Runtime position override requires exactly one frame placement for information bar '{positionOverride.InfoBarId}'.",
                nameof(positionOverride));
        }

        var originalSide = matchingSides[0];
        var targetSide = positionOverride.Side;
        if (originalFrame.GetSide(originalSide).Sizing == FrameSizing.Content
            && targetSide is not (CanvasSide.Left or CanvasSide.Right)) {
            throw new ArgumentException(
                "Content-sized information bars can only be placed on the left or right.",
                nameof(positionOverride));
        }
        var targetDefinition = originalFrame.GetSide(targetSide);
        if (targetDefinition.Type == FrameSideType.InfoBar
            && !string.Equals(
                targetDefinition.InfoBarId,
                positionOverride.InfoBarId,
                StringComparison.Ordinal)) {
            throw new ArgumentException(
                $"Runtime position override cannot replace the existing information bar on {targetSide}.",
                nameof(positionOverride));
        }

        return originalSide == targetSide
            ? FrameProjection.From(originalFrame, originalSide, targetSide)
            : FrameProjection.Swap(originalFrame, originalSide, targetSide);
    }

    private static FrameRuntimeOverrides? ProjectFrameOverrides(
        FrameRuntimeOverrides? frameOverrides,
        FrameProjection projection) {
        if (frameOverrides is null
            || projection.OriginalInfoBarSide is not { } originalSide
            || projection.TargetInfoBarSide is not { } targetSide
            || originalSide == targetSide) {
            return frameOverrides;
        }

        return new FrameRuntimeOverrides {
            Top = GetProjectedSideOverride(frameOverrides, CanvasSide.Top, originalSide, targetSide),
            Right = GetProjectedSideOverride(frameOverrides, CanvasSide.Right, originalSide, targetSide),
            Bottom = GetProjectedSideOverride(frameOverrides, CanvasSide.Bottom, originalSide, targetSide),
            Left = GetProjectedSideOverride(frameOverrides, CanvasSide.Left, originalSide, targetSide),
        };
    }

    private static FrameSideRuntimeOverride? GetProjectedSideOverride(
        FrameRuntimeOverrides frameOverrides,
        CanvasSide effectiveSide,
        CanvasSide originalInfoBarSide,
        CanvasSide targetInfoBarSide) {
        var sourceSide = effectiveSide switch {
            _ when effectiveSide == originalInfoBarSide => targetInfoBarSide,
            _ when effectiveSide == targetInfoBarSide => originalInfoBarSide,
            _ => effectiveSide,
        };

        return frameOverrides.GetSide(sourceSide);
    }

    private static InfoBarRuntimeOverride? FindInfoBarOverride(
        RuntimeTemplateOverrides? runtimeOverrides,
        string infoBarId) {
        var matches = runtimeOverrides?.InfoBars
            .Where(overrideValue => string.Equals(
                overrideValue.InfoBarId,
                infoBarId,
                StringComparison.Ordinal))
            .ToArray() ?? [];

        return matches.Length switch {
            0 => null,
            1 => matches[0],
            _ => throw new ArgumentException(
                $"Runtime overrides contain duplicate information-bar ID '{infoBarId}'.",
                nameof(runtimeOverrides)),
        };
    }

    private static void ValidateInfoBarRuntimeOverrides(
        RuntimeTemplateOverrides? runtimeOverrides,
        IReadOnlySet<string> knownInfoBarIds) {
        if (runtimeOverrides?.InfoBars is null) {
            return;
        }

        var seenInfoBarIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var infoBarOverride in runtimeOverrides.InfoBars) {
            if (infoBarOverride is null) {
                throw new ArgumentException(
                    "Runtime information-bar overrides cannot contain null values.",
                    nameof(runtimeOverrides));
            }

            if (string.IsNullOrWhiteSpace(infoBarOverride.InfoBarId)
                || !knownInfoBarIds.Contains(infoBarOverride.InfoBarId)) {
                throw new ArgumentException(
                    $"Runtime override references unknown information-bar ID '{infoBarOverride.InfoBarId}'.",
                    nameof(runtimeOverrides));
            }

            if (!seenInfoBarIds.Add(infoBarOverride.InfoBarId)) {
                throw new ArgumentException(
                    $"Runtime overrides contain duplicate information-bar ID '{infoBarOverride.InfoBarId}'.",
                    nameof(runtimeOverrides));
            }

            if (infoBarOverride.Items is null) {
                throw new ArgumentException(
                    $"Runtime override items for information bar '{infoBarOverride.InfoBarId}' cannot be null.",
                    nameof(runtimeOverrides));
            }

            if (infoBarOverride.Leaves is null) {
                throw new ArgumentException(
                    $"Runtime override leaves for information bar '{infoBarOverride.InfoBarId}' cannot be null.",
                    nameof(runtimeOverrides));
            }
        }
    }

    private static void ValidateInfoBarSizeOverride(
        InfoBarSizeRuntimeOverride? runtimeOverride,
        WatermarkTemplate definition) {
        if (runtimeOverride is null) {
            return;
        }

        FindUniqueInfoBarPlacement(
            definition,
            runtimeOverride.InfoBarId,
            "InfoBarSize");
        ValidateLogicalInfoBarPercent(
            runtimeOverride.Percent,
            runtimeOverride.InfoBarId,
            "InfoBarSize");
    }

    private static void ValidateSidebarWidthOverride(
        SidebarWidthRuntimeOverride? runtimeOverride,
        WatermarkTemplate definition) {
        if (runtimeOverride is null) {
            return;
        }

        if (!EnumerateFrameSides(definition.Frame)
                .Any(entry => entry.SideSpec.Type == FrameSideType.Border)) {
            throw new ArgumentException(
                "SidebarWidth override requires at least one frame border side.",
                nameof(runtimeOverride));
        }

        ValidateBorderPercent(
            runtimeOverride.Percent,
            "SidebarWidth");
    }

    private static (CanvasSide Side, FrameSideSpec SideSpec) FindUniqueInfoBarPlacement(
        WatermarkTemplate definition,
        string infoBarId,
        string propertyName) {
        if (string.IsNullOrWhiteSpace(infoBarId)) {
            throw new ArgumentException(
                $"{propertyName} override requires an InfoBar ID.",
                nameof(infoBarId));
        }

        var matches = EnumerateFrameSides(definition.Frame)
            .Where(entry => entry.SideSpec.Type == FrameSideType.InfoBar
                && string.Equals(entry.SideSpec.InfoBarId, infoBarId, StringComparison.Ordinal))
            .ToArray();
        return matches.Length switch {
            1 => matches[0],
            0 => throw new ArgumentException(
                $"{propertyName} override references unknown InfoBar '{infoBarId}'.",
                nameof(infoBarId)),
            _ => throw new ArgumentException(
                $"{propertyName} override requires exactly one frame placement for InfoBar '{infoBarId}'.",
                nameof(infoBarId)),
        };
    }

    private static void ValidateLogicalInfoBarPercent(
        decimal percent,
        string infoBarId,
        string propertyName) {
        if (percent < 0m || percent > 100m) {
            throw new ArgumentOutOfRangeException(
                nameof(percent),
                percent,
                $"{propertyName} override for InfoBar '{infoBarId}' must be at least 0 and no more than 100 percent.");
        }
    }

    private static void ValidateBorderPercent(
        decimal percent,
        string propertyName) {
        if (percent < 0m || percent > 100m) {
            throw new ArgumentOutOfRangeException(
                nameof(percent),
                percent,
                $"{propertyName} override must be at least 0 and no more than 100 percent.");
        }
    }

    private static EffectiveInfoBar BuildInfoBar(
        InfoBar definition,
        InfoBarRuntimeOverride? runtimeOverride,
        IReadOnlyDictionary<(string InfoBarId, string ItemId), LogoSourceRuntimeOverride> logoSourceOverrides,
        IReadOnlyDictionary<(string InfoBarId, string ItemId), LogoSource> defaultLogoSources,
        BackgroundMode backgroundMode) {
        ArgumentNullException.ThrowIfNull(definition);

        var itemOverrides = runtimeOverride?.Items ?? [];
        if (itemOverrides.Any(static item => item is null)) {
            throw new ArgumentException(
                $"Runtime overrides for information bar '{definition.Id}' cannot contain null items.",
                nameof(runtimeOverride));
        }
        var duplicateItemOverride = itemOverrides
            .GroupBy(static item => item.ItemId, StringComparer.Ordinal)
            .FirstOrDefault(static group => group.Count() != 1);
        if (duplicateItemOverride is not null) {
            throw new ArgumentException(
                $"Runtime overrides contain duplicate item ID '{duplicateItemOverride.Key}' for information bar '{definition.Id}'.",
                nameof(runtimeOverride));
        }

        var leafOverrides = runtimeOverride?.Leaves ?? [];
        if (leafOverrides.Any(static leaf => leaf is null)) {
            throw new ArgumentException(
                $"Runtime overrides for information bar '{definition.Id}' cannot contain null leaves.",
                nameof(runtimeOverride));
        }
        var duplicateLeafOverride = leafOverrides
            .GroupBy(static leaf => (leaf.CombinationItemId, leaf.LeafId))
            .FirstOrDefault(static group => group.Count() != 1);
        if (duplicateLeafOverride is not null) {
            throw new ArgumentException(
                $"Runtime overrides contain duplicate combination leaf identity '{duplicateLeafOverride.Key.CombinationItemId}/{duplicateLeafOverride.Key.LeafId}' for information bar '{definition.Id}'.",
                nameof(runtimeOverride));
        }

        var knownItemIds = new HashSet<string>(definition.Items.Select(static item => item.Id), StringComparer.Ordinal);
        foreach (var itemOverride in itemOverrides) {
            if (!knownItemIds.Contains(itemOverride.ItemId)) {
                throw new ArgumentException(
                    $"Runtime override references unknown item ID '{itemOverride.ItemId}' in information bar '{definition.Id}'.",
                    nameof(runtimeOverride));
            }
        }

        foreach (var leafOverride in leafOverrides) {
            var combination = definition.Items
                .OfType<CombinationInfoBarItem>()
                .FirstOrDefault(item => string.Equals(
                    item.Id,
                    leafOverride.CombinationItemId,
                    StringComparison.Ordinal));
            var leaf = combination?.Items.FirstOrDefault(item => string.Equals(
                item.Id,
                leafOverride.LeafId,
                StringComparison.Ordinal));
            if (leaf is not CombinationTextInfoBarItem) {
                throw new ArgumentException(
                    $"Runtime override references unknown or non-text combination leaf '{leafOverride.CombinationItemId}/{leafOverride.LeafId}' in information bar '{definition.Id}'.",
                    nameof(runtimeOverride));
            }

            if (leafOverride.FontId is null
                && leafOverride.Italic is null
                && leafOverride.Bold is null
                && leafOverride.FontSizePt is null
                && leafOverride.Color is null
                && leafOverride.ContentOverride is null
                && leafOverride.ContentMode is null
                && leafOverride.SeparatorOverride is null) {
                throw new ArgumentException(
                    $"Combination leaf override '{leafOverride.CombinationItemId}/{leafOverride.LeafId}' requires a typography, content, or separator override.",
                    nameof(runtimeOverride));
            }

            if (leafOverride.FontId is not null && string.IsNullOrWhiteSpace(leafOverride.FontId)) {
                throw new ArgumentException(
                    $"Combination leaf override '{leafOverride.CombinationItemId}/{leafOverride.LeafId}' cannot contain a blank fontId.",
                    nameof(runtimeOverride));
            }

            if (leafOverride.FontSizePt is <= 0) {
                throw new ArgumentOutOfRangeException(
                    nameof(runtimeOverride),
                    $"Combination leaf override '{leafOverride.CombinationItemId}/{leafOverride.LeafId}' requires a positive fontSizePt.");
            }

            if (leafOverride.SeparatorOverride is not null) {
                ContentSeparatorPolicyResolver.ValidateOverride(
                    leafOverride.SeparatorOverride,
                    "combination leaf separator");
            }
        }

        if (runtimeOverride?.DefaultSeparatorOverride is not null) {
            ContentSeparatorPolicyResolver.ValidateOverride(
                runtimeOverride.DefaultSeparatorOverride,
                "InfoBar default separator");
        }

        if (runtimeOverride?.LogoScalePercent is { } logoScalePercent
            && (!LogoSizeSettings.IsValid(logoScalePercent)
                || !definition.Items.Any(item => item is LogoInfoBarItem))) {
            throw new ArgumentException(
                $"Logo scaling for information bar '{definition.Id}' requires Logo items and an integer percentage between {LogoSizeSettings.MinimumPercent} and {LogoSizeSettings.MaximumPercent}.",
                nameof(runtimeOverride));
        }

        return new EffectiveInfoBar(
            definition.Id,
            definition.BackgroundColor,
            definition.DefaultFontId,
            definition.ItemGapLogical,
            definition.RowGapLogical,
            Array.AsReadOnly(definition.Items
                .Select(item => BuildInfoBarItem(
                    definition,
                    item,
                    itemOverrides.SingleOrDefault(overrideValue => string.Equals(
                        overrideValue.ItemId,
                        item.Id,
                        StringComparison.Ordinal)),
                    leafOverrides,
                    logoSourceOverrides.TryGetValue((definition.Id, item.Id), out var logoSourceOverride)
                        ? logoSourceOverride
                        : null,
                    defaultLogoSources.TryGetValue((definition.Id, item.Id), out var defaultLogoSource)
                        ? defaultLogoSource
                        : null,
                    runtimeOverride))
                .Select(item => ApplyForeground(item, definition.AutoForeground,
                    backgroundMode == BackgroundMode.White
                        ? AutoForegroundPalette.Default.Dark
                        : AutoForegroundPalette.Default.Light))
                .ToArray())) {
            Layout = definition.Layout,
            LogoScalePercent = runtimeOverride?.LogoScalePercent
                ?? definition.LogoScalePercent ?? LogoSizeSettings.DefaultPercent,
            AutoForeground = definition.AutoForeground,
        };
    }

    private static EffectiveInfoBarItem ApplyForeground(
        EffectiveInfoBarItem item,
        bool autoForeground,
        ArgbColor foreground) {
        return item switch {
            EffectiveTextInfoBarItem text when autoForeground => text with {
                Font = ResolveForeground(text.Font, foreground),
            },
            EffectiveCombinationInfoBarItem combination when autoForeground => combination with {
                Items = Array.AsReadOnly(combination.Items.Select(leaf => leaf with {
                    Font = ResolveForeground(leaf.Font, foreground),
                }).ToArray()),
            },
            EffectiveLogoInfoBarItem { TintWithForeground: true, TintColor: null } logo => logo with {
                TintColor = foreground,
                AutoForeground = autoForeground,
            },
            EffectiveLogoInfoBarItem { TintColor: null } logo when autoForeground => logo with {
                AutoForeground = true,
            },
            EffectiveConnectorInfoBarItem { AutoForeground: true } connector when autoForeground => connector with {
                Color = foreground,
            },
            _ => item,
        };
    }

    private static FontSpec ResolveForeground(FontSpec font, ArgbColor foreground) {
        return font.Color is not null ? font : new FontSpec {
            FontId = font.FontId,
            FontSizePt = font.FontSizePt,
            Bold = font.Bold,
            Italic = font.Italic,
            Color = foreground,
            AutoForeground = true,
        };
    }

    private static EffectiveInfoBarItem BuildInfoBarItem(
        InfoBar infoBarDefinition,
        InfoBarItem definition,
        InfoBarItemRuntimeOverride? runtimeOverride,
        IReadOnlyList<InfoBarLeafRuntimeOverride> leafOverrides,
        LogoSourceRuntimeOverride? logoSourceOverride,
        LogoSource? defaultLogoSource,
        InfoBarRuntimeOverride? infoBarRuntimeOverride) {
        ArgumentNullException.ThrowIfNull(definition);
        if (runtimeOverride?.ConnectorText is not null
            && definition is not ConnectorInfoBarItem) {
            throw new ArgumentException(
                $"Only Connector item '{definition.Id}' can receive connector text.",
                nameof(runtimeOverride));
        }

        return definition switch {
            LogoInfoBarItem logo => BuildLogoItem(logo, runtimeOverride, logoSourceOverride, defaultLogoSource),
            IconInfoBarItem icon => BuildIconItem(icon, runtimeOverride),
            TextInfoBarItem text => BuildTextItem(
                text,
                runtimeOverride,
                infoBarDefinition,
                infoBarRuntimeOverride),
            ConnectorInfoBarItem connector => BuildConnectorItem(connector, runtimeOverride),
            DividerInfoBarItem divider => BuildDividerItem(divider, runtimeOverride),
            CombinationInfoBarItem combination => BuildCombinationItem(
                combination,
                runtimeOverride,
                leafOverrides,
                infoBarDefinition,
                infoBarRuntimeOverride),
            _ => throw new NotSupportedException(
                $"Information-bar item type '{definition.GetType().Name}' is not supported."),
        };
    }

    private static IReadOnlyDictionary<(string InfoBarId, string ItemId), LogoSourceRuntimeOverride>
        ValidateLogoSourceRuntimeOverrides(
            IReadOnlyList<LogoSourceRuntimeOverride>? logoSourceOverrides,
            WatermarkTemplate definition) {
        var validated = new Dictionary<(string InfoBarId, string ItemId), LogoSourceRuntimeOverride>();
        if (logoSourceOverrides is null) {
            return validated;
        }

        var seenSlots = new HashSet<LogoSlot>();
        foreach (var logoOverride in logoSourceOverrides) {
            if (logoOverride is null) {
                throw new ArgumentException(
                    "Runtime Logo source overrides cannot contain null values.",
                    nameof(logoSourceOverrides));
            }

            if (!logoOverride.Slot.IsSupported) {
                throw new ArgumentException(
                    $"Runtime Logo source override targets unsupported Logo slot {logoOverride.Slot.Value}.",
                    nameof(logoSourceOverrides));
            }

            if (string.IsNullOrWhiteSpace(logoOverride.InfoBarId)
                || string.IsNullOrWhiteSpace(logoOverride.ItemId)) {
                throw new ArgumentException(
                    "Runtime Logo source override requires an InfoBar ID and item ID.",
                    nameof(logoSourceOverrides));
            }

            if (logoOverride.Source is null) {
                throw new ArgumentException(
                    "Runtime Logo source override requires a LogoSource value.",
                    nameof(logoSourceOverrides));
            }

            if (!LogoSlotResolver.TryResolve(definition, logoOverride.Slot, out var target)
                || target is null) {
                throw new ArgumentException(
                    $"Runtime Logo source override targets a missing Logo slot {logoOverride.Slot.Value}.",
                    nameof(logoSourceOverrides));
            }

            if (!string.Equals(target.InfoBarId, logoOverride.InfoBarId, StringComparison.Ordinal)
                || !string.Equals(target.ItemId, logoOverride.ItemId, StringComparison.Ordinal)) {
                throw new ArgumentException(
                    $"Runtime Logo source override identity does not match Logo slot {logoOverride.Slot.Value}.",
                    nameof(logoSourceOverrides));
            }

            if (!seenSlots.Add(logoOverride.Slot)) {
                throw new ArgumentException(
                    $"Runtime overrides contain duplicate Logo slot {logoOverride.Slot.Value}.",
                    nameof(logoSourceOverrides));
            }

            var key = (logoOverride.InfoBarId, logoOverride.ItemId);
            if (!validated.TryAdd(key, logoOverride)) {
                throw new ArgumentException(
                    $"Runtime overrides contain duplicate Logo source identity '{logoOverride.InfoBarId}/{logoOverride.ItemId}'.",
                    nameof(logoSourceOverrides));
            }
        }

        return validated;
    }

    private static EffectiveLogoInfoBarItem BuildLogoItem(
        LogoInfoBarItem definition,
        InfoBarItemRuntimeOverride? runtimeOverride,
        LogoSourceRuntimeOverride? logoSourceOverride,
        LogoSource? defaultLogoSource) {
        if (logoSourceOverride is not null
            && (runtimeOverride?.Active is not null || runtimeOverride?.AssetId is not null)) {
            throw new ArgumentException(
                $"Logo item '{definition.Id}' cannot receive both LogoSource and legacy Active/AssetId runtime overrides.",
                nameof(runtimeOverride));
        }

        if (runtimeOverride?.FontId is not null
            || runtimeOverride?.Italic is not null
            || runtimeOverride?.Bold is not null
            || runtimeOverride?.FontSizePt is not null
            || runtimeOverride?.Color is not null) {
            throw new ArgumentException(
                $"Logo item '{definition.Id}' cannot receive a Typography runtime override.",
                nameof(runtimeOverride));
        }

        if (runtimeOverride?.ContentOverride is not null) {
            throw new ArgumentException(
                $"Logo item '{definition.Id}' cannot receive a Content runtime override.",
                nameof(runtimeOverride));
        }

        if (runtimeOverride?.ContentMode is not null
            || runtimeOverride?.SeparatorOverride is not null) {
            throw new ArgumentException(
                $"Logo item '{definition.Id}' cannot receive Content mode or separator overrides.",
                nameof(runtimeOverride));
        }

        var isActive = logoSourceOverride is null
            ? ResolveActivity(definition, runtimeOverride)
            : logoSourceOverride.Source switch {
                NoneLogoSource => false,
                AutoLogoSource or RegisteredLogoSource => true,
                _ => throw new ArgumentException(
                    $"Logo item '{definition.Id}' has an unsupported LogoSource value.",
                    nameof(logoSourceOverride)),
            };
        if (runtimeOverride?.AssetId is not null && string.IsNullOrWhiteSpace(runtimeOverride.AssetId)) {
            throw new ArgumentException(
                $"Logo item '{definition.Id}' cannot receive a blank assetId runtime override.",
                nameof(runtimeOverride));
        }

        var logoHeightLogical = runtimeOverride?.LogoHeightLogical ?? definition.LogoHeightLogical;
        if (logoHeightLogical is <= 0) {
            throw new ArgumentOutOfRangeException(
                nameof(runtimeOverride),
                $"Logo item '{definition.Id}' requires a positive logoHeightLogical.");
        }

        // Legacy overrides retain their old fields for compatibility. New
        // LogoSource overrides atomically produce the final active/asset
        // pair and keep Auto unresolved until image metadata is available.
        var runtimeAssetId = logoSourceOverride is null
            ? runtimeOverride?.AssetId
            : null;
        var assetId = logoSourceOverride?.Source switch {
            RegisteredLogoSource registered => registered.AssetId,
            AutoLogoSource or NoneLogoSource => null,
            null => definition.AssetId,
            _ => throw new ArgumentException(
                $"Logo item '{definition.Id}' has an unsupported LogoSource value.",
                nameof(logoSourceOverride)),
        };
        if (logoSourceOverride is null
            && isActive
            && string.IsNullOrWhiteSpace(definition.AssetId)
            && string.IsNullOrWhiteSpace(runtimeAssetId)) {
            throw new ArgumentException(
                $"Active Logo item '{definition.Id}' requires an assetId or a runtime assetId override.",
                nameof(runtimeOverride));
        }

        var configuredSource = logoSourceOverride?.Source
            ?? (runtimeOverride?.Active == false
                ? LogoSource.None
                : !string.IsNullOrWhiteSpace(runtimeAssetId)
                    ? LogoSource.Registered(runtimeAssetId)
                    : runtimeOverride?.Active == true && defaultLogoSource is NoneLogoSource
                        ? LogoSource.FromTemplate(true, assetId)
                        : defaultLogoSource);
        if (configuredSource is null && (definition.TintColor is not null || definition.TintWithForeground)) {
            configuredSource = LogoSource.FromTemplate(isActive, runtimeAssetId ?? assetId);
        }
        if (configuredSource is not null) {
            isActive = configuredSource is not NoneLogoSource;
        }

        return new EffectiveLogoInfoBarItem(
            definition.Id,
            definition.Order,
            definition.Row,
            definition.RowSpan,
            definition.Column,
            assetId,
            logoHeightLogical,
            runtimeAssetId,
            isActive) {
            ConfiguredSource = configuredSource,
            TintColor = definition.TintColor,
            TintWithForeground = definition.TintWithForeground,
        };
    }

    private static EffectiveIconInfoBarItem BuildIconItem(
        IconInfoBarItem definition,
        InfoBarItemRuntimeOverride? runtimeOverride) {
        if (runtimeOverride is not null
            && (runtimeOverride.AssetId is not null || runtimeOverride.LogoHeightLogical is not null
                || runtimeOverride.FontId is not null || runtimeOverride.Italic is not null
                || runtimeOverride.Bold is not null || runtimeOverride.FontSizePt is not null
                || runtimeOverride.Color is not null || runtimeOverride.ContentOverride is not null
                || runtimeOverride.ContentMode is not null || runtimeOverride.SeparatorOverride is not null)) {
            throw new ArgumentException(
                $"Icon item '{definition.Id}' only supports an activity override; its asset and size are fixed by the template.",
                nameof(runtimeOverride));
        }
        return new EffectiveIconInfoBarItem(
            definition.Id, definition.Order, definition.Row, definition.RowSpan,
            definition.Column, definition.AssetId, definition.HeightLogical,
            ResolveActivity(definition, runtimeOverride)) {
            Label = definition.Label,
        };
    }

    private static EffectiveTextInfoBarItem BuildTextItem(
        TextInfoBarItem definition,
        InfoBarItemRuntimeOverride? runtimeOverride,
        InfoBar infoBarDefinition,
        InfoBarRuntimeOverride? infoBarRuntimeOverride) {
        if (runtimeOverride?.LogoHeightLogical is not null || runtimeOverride?.AssetId is not null) {
            throw new ArgumentException(
                $"Text item '{definition.Id}' cannot receive Logo runtime overrides.",
                nameof(runtimeOverride));
        }

        if (runtimeOverride?.SeparatorOverride is not null) {
            ContentSeparatorPolicyResolver.ValidateOverride(
                runtimeOverride.SeparatorOverride,
                "text item separator");
        }

        if (runtimeOverride?.ContentMode is { } contentMode
            && !Enum.IsDefined(contentMode)) {
            throw new ArgumentException(
                $"Text item '{definition.Id}' has an invalid Content mode.",
                nameof(runtimeOverride));
        }

        var isActive = ResolveActivity(definition, runtimeOverride);

        var fontId = runtimeOverride?.FontId ?? definition.Font.FontId;
        if (string.IsNullOrWhiteSpace(fontId)) {
            throw new ArgumentException(
                $"Text item '{definition.Id}' requires a non-blank fontId.",
                nameof(runtimeOverride));
        }
        fontId = TemplateFontIdResolver.Resolve(fontId, infoBarDefinition.DefaultFontId);

        var fontSizePt = runtimeOverride?.FontSizePt ?? definition.Font.FontSizePt;
        if (fontSizePt <= 0) {
            throw new ArgumentOutOfRangeException(
                nameof(runtimeOverride),
                $"Text item '{definition.Id}' requires a positive fontSizePt.");
        }

        var font = new FontSpec {
            FontId = fontId,
            FontSizePt = fontSizePt,
            Italic = runtimeOverride?.Italic ?? definition.Font.Italic,
            Bold = runtimeOverride?.Bold ?? definition.Font.Bold,
            Color = runtimeOverride?.Color ?? definition.Font.Color,
        };

        var content = TextContentOverrideMerger.Merge(
            definition.Content,
            runtimeOverride?.ContentOverride);
        var mode = ContentSeparatorPolicyResolver.ResolveContentMode(
            runtimeOverride?.ContentMode,
            runtimeOverride?.ContentOverride,
            definition.Content);
        content = new TextContent {
            Segments = content.Segments,
            Separator = mode == ContentMode.Custom
                ? string.Empty
                : ContentSeparatorPolicyResolver.ResolveSlotSeparator(
                    infoBarDefinition,
                    definition.Content,
                    infoBarRuntimeOverride,
                    runtimeOverride?.SeparatorOverride),
        };

        return new EffectiveTextInfoBarItem(
            definition.Id,
            definition.Order,
            definition.Row,
            definition.RowSpan,
            definition.Column,
            content,
            font,
            isActive);
    }

    private static EffectiveConnectorInfoBarItem BuildConnectorItem(
        ConnectorInfoBarItem definition,
        InfoBarItemRuntimeOverride? runtimeOverride) {
        var connectorText = runtimeOverride?.ConnectorText ?? definition.Symbol;
        if (runtimeOverride?.ConnectorText is { } text
            && (string.IsNullOrEmpty(text)
                || text.EnumerateRunes().Count() > 12
                || text.Any(char.IsControl))) {
            throw new ArgumentException(
                $"Connector item '{definition.Id}' requires at most 12 single-line characters.",
                nameof(runtimeOverride));
        }
        if (runtimeOverride?.FontId is not null
            || runtimeOverride?.Italic is not null
            || runtimeOverride?.Bold is not null
            || runtimeOverride?.FontSizePt is not null
            || runtimeOverride?.Color is not null
            || runtimeOverride?.LogoHeightLogical is not null
            || runtimeOverride?.AssetId is not null) {
            throw new ArgumentException(
                $"Connector item '{definition.Id}' cannot receive Text or Logo runtime overrides.",
                nameof(runtimeOverride));
        }

        if (runtimeOverride?.ContentOverride is not null) {
            throw new ArgumentException(
                $"Connector item '{definition.Id}' cannot receive a Content runtime override.",
                nameof(runtimeOverride));
        }

        if (runtimeOverride?.ContentMode is not null
            || runtimeOverride?.SeparatorOverride is not null) {
            throw new ArgumentException(
                $"Connector item '{definition.Id}' cannot receive Content mode or separator overrides.",
                nameof(runtimeOverride));
        }

        var isActive = ResolveActivity(definition, runtimeOverride);

        return new EffectiveConnectorInfoBarItem(
            definition.Id,
            definition.Order,
            definition.Row,
            definition.RowSpan,
            definition.Column,
            connectorText,
            definition.VisualScale,
            definition.ThicknessScale,
            definition.Color ?? AutoForegroundPalette.Default.Dark,
            isActive) {
            AutoForeground = definition.Color is null,
        };
    }

    private static EffectiveDividerInfoBarItem BuildDividerItem(
        DividerInfoBarItem definition,
        InfoBarItemRuntimeOverride? runtimeOverride) {
        if (runtimeOverride?.FontId is not null
            || runtimeOverride?.Italic is not null
            || runtimeOverride?.Bold is not null
            || runtimeOverride?.FontSizePt is not null
            || runtimeOverride?.Color is not null
            || runtimeOverride?.LogoHeightLogical is not null
            || runtimeOverride?.AssetId is not null) {
            throw new ArgumentException(
                $"Divider item '{definition.Id}' cannot receive Text or Logo runtime overrides.",
                nameof(runtimeOverride));
        }

        if (runtimeOverride?.ContentOverride is not null) {
            throw new ArgumentException(
                $"Divider item '{definition.Id}' cannot receive a Content runtime override.",
                nameof(runtimeOverride));
        }

        if (runtimeOverride?.ContentMode is not null
            || runtimeOverride?.SeparatorOverride is not null) {
            throw new ArgumentException(
                $"Divider item '{definition.Id}' cannot receive Content mode or separator overrides.",
                nameof(runtimeOverride));
        }

        return new EffectiveDividerInfoBarItem(
            definition.Id,
            definition.Order,
            definition.Row,
            definition.RowSpan,
            definition.Column,
            definition.VisualScale,
            definition.ThicknessScale,
            definition.Color,
            ResolveActivity(definition, runtimeOverride));
    }

    private static EffectiveCombinationInfoBarItem BuildCombinationItem(
        CombinationInfoBarItem definition,
        InfoBarItemRuntimeOverride? runtimeOverride,
        IReadOnlyList<InfoBarLeafRuntimeOverride> leafOverrides,
        InfoBar infoBarDefinition,
        InfoBarRuntimeOverride? infoBarRuntimeOverride) {
        if (runtimeOverride?.FontId is not null
            || runtimeOverride?.Italic is not null
            || runtimeOverride?.Bold is not null
            || runtimeOverride?.FontSizePt is not null
            || runtimeOverride?.Color is not null
            || runtimeOverride?.LogoHeightLogical is not null
            || runtimeOverride?.AssetId is not null) {
            throw new ArgumentException(
                $"Combination item '{definition.Id}' cannot receive Text or Logo runtime overrides.",
                nameof(runtimeOverride));
        }

        if (runtimeOverride?.ContentOverride is not null) {
            throw new ArgumentException(
                $"Combination item '{definition.Id}' cannot receive a Content runtime override; target a combination leaf instead.",
                nameof(runtimeOverride));
        }

        if (runtimeOverride?.ContentMode is not null
            || runtimeOverride?.SeparatorOverride is not null) {
            throw new ArgumentException(
                $"Combination item '{definition.Id}' cannot receive Content mode or separator overrides; target a combination leaf instead.",
                nameof(runtimeOverride));
        }

        var items = definition.Items
            .Select(item => item switch {
                CombinationTextInfoBarItem text => BuildCombinationTextLeaf(
                    definition.Id,
                    text,
                    leafOverrides,
                    infoBarDefinition,
                    infoBarRuntimeOverride),
                _ => throw new NotSupportedException(
                    $"Combination leaf type '{item.GetType().Name}' is not supported."),
            })
            .ToArray();

        return new EffectiveCombinationInfoBarItem(
            definition.Id,
            definition.Order,
            definition.Row,
            definition.RowSpan,
            definition.Column,
            definition.Direction,
            definition.HorizontalAlignment,
            definition.RowGapLogical,
            Array.AsReadOnly(items),
            ResolveActivity(definition, runtimeOverride));
    }

    private static EffectiveCombinationTextInfoBarItem BuildCombinationTextLeaf(
        string combinationItemId,
        CombinationTextInfoBarItem definition,
        IReadOnlyList<InfoBarLeafRuntimeOverride> leafOverrides,
        InfoBar infoBarDefinition,
        InfoBarRuntimeOverride? infoBarRuntimeOverride) {
        var leafOverride = leafOverrides.SingleOrDefault(leaf =>
            string.Equals(leaf.CombinationItemId, combinationItemId, StringComparison.Ordinal)
            && string.Equals(leaf.LeafId, definition.Id, StringComparison.Ordinal));
        if (leafOverride?.ContentMode is { } contentMode
            && !Enum.IsDefined(contentMode)) {
            throw new ArgumentException(
                $"Combination text leaf '{definition.Id}' has an invalid Content mode.",
                nameof(leafOverride));
        }
        var content = TextContentOverrideMerger.Merge(
            definition.Content,
            leafOverride?.ContentOverride);
        var mode = ContentSeparatorPolicyResolver.ResolveContentMode(
            leafOverride?.ContentMode,
            leafOverride?.ContentOverride,
            definition.Content);
        content = new TextContent {
            Segments = content.Segments,
            Separator = mode == ContentMode.Custom
                ? string.Empty
                : ContentSeparatorPolicyResolver.ResolveSlotSeparator(
                    infoBarDefinition,
                    definition.Content,
                    infoBarRuntimeOverride,
                    leafOverride?.SeparatorOverride),
        };

        var fontId = leafOverride?.FontId ?? definition.Font.FontId;
        if (string.IsNullOrWhiteSpace(fontId)) {
            throw new ArgumentException(
                $"Combination text leaf '{definition.Id}' requires a non-blank fontId.",
                nameof(leafOverride));
        }
        fontId = TemplateFontIdResolver.Resolve(fontId, infoBarDefinition.DefaultFontId);

        var fontSizePt = leafOverride?.FontSizePt ?? definition.Font.FontSizePt;
        if (fontSizePt <= 0) {
            throw new ArgumentOutOfRangeException(
                nameof(leafOverride),
                $"Combination text leaf '{definition.Id}' requires a positive fontSizePt.");
        }

        return new EffectiveCombinationTextInfoBarItem(
            definition.Id,
            content,
            new FontSpec {
                FontId = fontId,
                FontSizePt = fontSizePt,
                Italic = leafOverride?.Italic ?? definition.Font.Italic,
                Bold = leafOverride?.Bold ?? definition.Font.Bold,
                Color = leafOverride?.Color ?? definition.Font.Color,
            });
    }

    private static bool ResolveActivity(
        InfoBarItem definition,
        InfoBarItemRuntimeOverride? runtimeOverride) {
        if (runtimeOverride?.Active is not null && !definition.Optional) {
            throw new ArgumentException(
                $"Required item '{definition.Id}' cannot receive an active runtime override.",
                nameof(runtimeOverride));
        }

        var isActive = runtimeOverride?.Active ?? definition.Active;
        if (!definition.Optional && !isActive) {
            throw new ArgumentException(
                $"Required item '{definition.Id}' must remain active.",
                nameof(definition));
        }

        return isActive;
    }

    private EffectiveFrameSide BuildSide(
        FrameSideSpec definition,
        FrameSideRuntimeOverride? runtimeOverride,
        CanvasSide side,
        IReadOnlySet<string> infoBarIds,
        InfoBarSizeRuntimeOverride? infoBarSizeOverride,
        SidebarWidthRuntimeOverride? sidebarWidthOverride) {
        var type = definition.Type;
        if (!Enum.IsDefined(type)) {
            throw new ArgumentException($"Template definition for {side} has an unsupported side type.");
        }

        ValidateRuntimeOverride(runtimeOverride, type, side);

        var logicalInfoBarPercent = type == FrameSideType.InfoBar
            ? ResolveLogicalInfoBarPercent(
                definition.InfoBarId,
                infoBarSizeOverride)
            : null;
        var logicalBorderPercent = type == FrameSideType.Border
            ? sidebarWidthOverride?.Percent
            : null;
        var requestedPercent = logicalBorderPercent
            ?? logicalInfoBarPercent
            ?? runtimeOverride?.Percent
            ?? definition.Percent;
        if (requestedPercent is < 0) {
            throw new ArgumentException($"Runtime override for {side} cannot use a negative percent.");
        }

        var templatePercent = type == FrameSideType.None
            ? 0m
            : definition.Percent ?? (definition.Sizing == FrameSizing.Content ? 0m : _defaults.BorderPercent);
        var percent = type == FrameSideType.None
            ? 0m
            : requestedPercent ?? (definition.Sizing == FrameSizing.Content ? 0m : _defaults.BorderPercent);

        ArgbColor? color = type == FrameSideType.Border
            ? runtimeOverride?.Color ?? definition.Color ?? _defaults.BorderColor
            : null;
        var infoBarId = type == FrameSideType.InfoBar ? definition.InfoBarId : null;

        ValidateEffectiveSide(type, percent, color, infoBarId, side, infoBarIds);

        return new EffectiveFrameSide {
            Type = type,
            Sizing = definition.Sizing,
            Percent = percent,
            TemplatePercent = templatePercent,
            Color = color,
            InfoBarId = infoBarId,
        };
    }

    private static decimal? ResolveLogicalInfoBarPercent(
        string? infoBarId,
        InfoBarSizeRuntimeOverride? infoBarSizeOverride) {
        if (string.IsNullOrWhiteSpace(infoBarId)) {
            return null;
        }

        if (infoBarSizeOverride is not null
            && string.Equals(infoBarSizeOverride.InfoBarId, infoBarId, StringComparison.Ordinal)) {
            return infoBarSizeOverride.Percent;
        }

        return null;
    }

    private sealed class FrameProjection {
        private FrameProjection(
            FrameSideSpec top,
            FrameSideSpec right,
            FrameSideSpec bottom,
            FrameSideSpec left,
            CanvasSide? originalInfoBarSide,
            CanvasSide? targetInfoBarSide) {
            Top = top;
            Right = right;
            Bottom = bottom;
            Left = left;
            OriginalInfoBarSide = originalInfoBarSide;
            TargetInfoBarSide = targetInfoBarSide;
        }

        public FrameSideSpec Top { get; }

        public FrameSideSpec Right { get; }

        public FrameSideSpec Bottom { get; }

        public FrameSideSpec Left { get; }

        public CanvasSide? OriginalInfoBarSide { get; }

        public CanvasSide? TargetInfoBarSide { get; }

        public FrameSideSpec GetSide(CanvasSide side) {
            return side switch {
                CanvasSide.Top => Top,
                CanvasSide.Right => Right,
                CanvasSide.Bottom => Bottom,
                CanvasSide.Left => Left,
                _ => throw new ArgumentOutOfRangeException(nameof(side), side, null),
            };
        }

        public static FrameProjection From(
            FrameDefinition frame,
            CanvasSide? originalInfoBarSide = null,
            CanvasSide? targetInfoBarSide = null) {
            return new FrameProjection(
                frame.Top,
                frame.Right,
                frame.Bottom,
                frame.Left,
                originalInfoBarSide,
                targetInfoBarSide);
        }

        public static FrameProjection Swap(
            FrameDefinition frame,
            CanvasSide originalInfoBarSide,
            CanvasSide targetInfoBarSide) {
            var original = frame.GetSide(originalInfoBarSide);
            var target = frame.GetSide(targetInfoBarSide);
            return new FrameProjection(
                SwapSide(frame.Top, CanvasSide.Top, originalInfoBarSide, targetInfoBarSide, original, target),
                SwapSide(frame.Right, CanvasSide.Right, originalInfoBarSide, targetInfoBarSide, original, target),
                SwapSide(frame.Bottom, CanvasSide.Bottom, originalInfoBarSide, targetInfoBarSide, original, target),
                SwapSide(frame.Left, CanvasSide.Left, originalInfoBarSide, targetInfoBarSide, original, target),
                originalInfoBarSide,
                targetInfoBarSide);
        }

        private static FrameSideSpec SwapSide(
            FrameSideSpec sideSpec,
            CanvasSide side,
            CanvasSide originalInfoBarSide,
            CanvasSide targetInfoBarSide,
            FrameSideSpec original,
            FrameSideSpec target) {
            return side == originalInfoBarSide
                ? target
                : side == targetInfoBarSide
                    ? original
                    : sideSpec;
        }
    }

    private static void ValidateRuntimeOverride(
        FrameSideRuntimeOverride? runtimeOverride,
        FrameSideType effectiveType,
        CanvasSide side) {
        if (runtimeOverride is null) {
            return;
        }

        switch (effectiveType) {
            case FrameSideType.InfoBar when runtimeOverride.Color is not null:
                throw new ArgumentException(
                    $"Runtime override for {side} information bar cannot declare a border color.");

            case FrameSideType.None when runtimeOverride.Percent is not null
                || runtimeOverride.Color is not null:
                throw new ArgumentException(
                    $"Runtime override for {side} none side cannot declare rendering properties.");
        }
    }

    private static void ValidateEffectiveSide(
        FrameSideType type,
        decimal percent,
        ArgbColor? color,
        string? infoBarId,
        CanvasSide side,
        IReadOnlySet<string> infoBarIds) {
        switch (type) {
            case FrameSideType.Border when percent < 0:
                throw new ArgumentException($"Effective {side} border percent cannot be negative.");

            case FrameSideType.InfoBar when percent < 0:
                throw new ArgumentException($"Effective {side} information bar percent cannot be negative.");

            case FrameSideType.InfoBar when string.IsNullOrWhiteSpace(infoBarId):
                throw new ArgumentException($"Effective {side} information bar requires an infoBarId.");

            case FrameSideType.InfoBar when !infoBarIds.Contains(infoBarId):
                throw new ArgumentException(
                    $"Effective {side} information bar references unknown ID '{infoBarId}'.");

            case FrameSideType.None when percent != 0 || color is not null || infoBarId is not null:
                throw new ArgumentException($"Effective {side} none side must not carry rendering properties.");
        }
    }

    private static string FormatErrors(IReadOnlyList<TemplateValidationError> errors) {
        return string.Join(
            "; ",
            errors.Select(static error => $"{error.Path}: {error.Message}"));
    }

    private static IEnumerable<(CanvasSide Side, FrameSideSpec SideSpec)> EnumerateFrameSides(
        FrameDefinition frame) {
        yield return (CanvasSide.Top, frame.Top);
        yield return (CanvasSide.Right, frame.Right);
        yield return (CanvasSide.Bottom, frame.Bottom);
        yield return (CanvasSide.Left, frame.Left);
    }
}
