using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;

namespace Parergon.App.Services.WatermarkEditing;

public enum ReduceStatus
{
    NoChange,
    Changed,
    Rejected,
}

public sealed record ReduceResult
{
    private ReduceResult(
        ReduceStatus status,
        WatermarkPropertyKey propertyKey,
        RuntimeTemplateOverrides? candidateOverrides,
        string? error)
    {
        Status = status;
        PropertyKey = propertyKey;
        CandidateOverrides = candidateOverrides;
        Error = error;
    }

    public ReduceStatus Status { get; }

    public WatermarkPropertyKey PropertyKey { get; }

    public RuntimeTemplateOverrides? CandidateOverrides { get; }

    public string? Error { get; }

    public static ReduceResult NoChange(WatermarkPropertyKey propertyKey)
    {
        ArgumentNullException.ThrowIfNull(propertyKey);
        return new ReduceResult(ReduceStatus.NoChange, propertyKey, null, null);
    }

    public static ReduceResult Changed(
        WatermarkPropertyKey propertyKey,
        RuntimeTemplateOverrides candidateOverrides)
    {
        ArgumentNullException.ThrowIfNull(propertyKey);
        ArgumentNullException.ThrowIfNull(candidateOverrides);
        return new ReduceResult(
            ReduceStatus.Changed,
            propertyKey,
            candidateOverrides,
            null);
    }

    public static ReduceResult Rejected(
        WatermarkPropertyKey propertyKey,
        string error)
    {
        ArgumentNullException.ThrowIfNull(propertyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new ReduceResult(ReduceStatus.Rejected, propertyKey, null, error);
    }
}

/// <summary>
/// Session-override reducer. Public calls create isolated candidate copies;
/// internal text-style operations may reuse a caller-owned candidate.
/// It never builds, commits, schedules, or renders candidates.
/// </summary>
public sealed class WatermarkOverrideReducer
{
    public ReduceResult Reduce(
        RuntimeTemplateOverrides? currentOverrides,
        PropertyEditCommand command)
    {
        return ReduceCore(null, currentOverrides, command, null, reuseCandidate: false);
    }

    public ReduceResult Reduce(
        RuntimeTemplateOverrides? currentOverrides,
        PropertyEditCommand command,
        WatermarkCapabilityTarget? target)
    {
        return ReduceCore(null, currentOverrides, command, target, reuseCandidate: false);
    }

    public ReduceResult Reduce(
        WatermarkTemplate? template,
        RuntimeTemplateOverrides? currentOverrides,
        PropertyEditCommand command,
        WatermarkCapabilityTarget? target)
    {
        return ReduceCore(template, currentOverrides, command, target, reuseCandidate: false);
    }

    /// <summary>
    /// Reuses an isolated candidate that the caller has not exposed outside its transaction.
    /// Only text-style branches may update it; other properties retain defensive copies.
    /// The caller must discard the candidate if any later operation fails.
    /// </summary>
    internal ReduceResult ReduceWithOwnedCandidate(
        WatermarkTemplate? template,
        RuntimeTemplateOverrides candidate,
        PropertyEditCommand command,
        WatermarkCapabilityTarget? target) {
        ArgumentNullException.ThrowIfNull(candidate);
        return ReduceCore(template, candidate, command, target, reuseCandidate: true);
    }

    private static ReduceResult ReduceCore(
        WatermarkTemplate? template,
        RuntimeTemplateOverrides? currentOverrides,
        PropertyEditCommand command,
        WatermarkCapabilityTarget? target,
        bool reuseCandidate) {
        ArgumentNullException.ThrowIfNull(command);

        return (command.PropertyKey, command.Value) switch
        {
            (InfoBarSizeKey or SidebarWidthKey or BackgroundBlurKey or BackgroundShadowKey or LogoSizeKey, SliderDefaultValue) =>
                ReduceSliderDefault(template, currentOverrides, command.PropertyKey, target),
            (PhotoCornersKey, PhotoCornersValue photoCorners) =>
                ReducePhotoCorners(currentOverrides, command.PropertyKey, photoCorners, target),
            (OverlayPositionKey, OverlayPositionValue overlayPosition) =>
                ReduceOverlayPosition(currentOverrides, command.PropertyKey, overlayPosition, target),
            (InfoBarPositionKey, InfoBarPositionValue position) =>
                ReduceInfoBarPosition(currentOverrides, command.PropertyKey, position, target),
            (BackgroundModeKey, BackgroundModeValue mode) =>
                ReduceBackgroundMode(currentOverrides, command.PropertyKey, mode, target),
            (BackgroundBlurKey or BackgroundShadowKey, NormalizedIntensityValue intensity) =>
                ReduceBackgroundIntensity(currentOverrides, command.PropertyKey, intensity, target),
            (InfoBarSizeKey, PercentageValue percentage) =>
                ReduceInfoBarSize(currentOverrides, command.PropertyKey, percentage, target),
            (SidebarWidthKey, PercentageValue percentage) =>
                ReduceSidebarWidth(currentOverrides, command.PropertyKey, percentage, target),
            (LogoSizeKey, PercentageValue percentage) =>
                ReduceLogoSize(currentOverrides, command.PropertyKey, percentage, target),
            (FrameColorKey { Side: { } side }, ColorValue color) =>
                ReduceFrameColor(currentOverrides, command.PropertyKey, side, color),
            (FramePercentKey { Side: { } side }, PercentageValue percentage) =>
                ReduceFramePercent(currentOverrides, command.PropertyKey, side, percentage),
            (LogoSourceKey logoKey, LogoSourceValue source) =>
                ReduceLogoSource(currentOverrides, command.PropertyKey, logoKey, source, target),
            (LogoConnectorTextKey, LogoConnectorTextValue connectorText) =>
                ReduceLogoConnectorText(currentOverrides, command.PropertyKey, connectorText, target),
            (ContentSourceKey, ContentTextValue content) =>
                ReduceContentSource(
                    template,
                    currentOverrides,
                    command.PropertyKey,
                    content,
                    target),
            (ContentEnabledKey, BoolValue enabled) =>
                ReduceContentEnabled(currentOverrides, command.PropertyKey, enabled, target),
            (ContentDefaultSeparatorKey, ContentDefaultSeparatorValue separator) =>
                ReduceContentDefaultSeparator(
                    template,
                    currentOverrides,
                    command.PropertyKey,
                    separator,
                    target),
            (TypographyFontKey, FontIdValue font) =>
                ReduceTypographyFont(
                    currentOverrides,
                    command.PropertyKey,
                    font,
                    target,
                    reuseCandidate),
            (TypographyFontSizeKey, FontSizePtValue fontSize) =>
                ReduceTypographyFontSize(
                    currentOverrides,
                    command.PropertyKey,
                    fontSize,
                    target,
                    reuseCandidate),
            (TextColorKey, ColorValue color) =>
                ReduceTextColor(
                    currentOverrides,
                    command.PropertyKey,
                    color.Color,
                    reset: false,
                    target,
                    reuseCandidate),
            (TextColorKey, ColorDefaultValue) =>
                ReduceTextColor(
                    currentOverrides,
                    command.PropertyKey,
                    null,
                    reset: true,
                    target,
                    reuseCandidate),
            (FrameColorKey, ColorValue) => ReduceResult.Rejected(
                command.PropertyKey,
                "The frame color property must resolve to one frame side."),
            (FramePercentKey, PercentageValue) => ReduceResult.Rejected(
                command.PropertyKey,
                "The frame percent property must resolve to one frame side."),
            _ => ReduceResult.Rejected(
                command.PropertyKey,
                $"Property '{command.PropertyKey.CanonicalName}' is not supported by the current RuntimeTemplateOverrides reducer."),
        };
    }

    private static ReduceResult ReducePhotoCorners(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        PhotoCornersValue value,
        WatermarkCapabilityTarget? target) {
        if (target?.Kind != CapabilityTargetKind.Canvas
            || target.DefaultPhotoCorners is not { } defaults
            || !PhotoCornersSettings.IsValidRadius(value.RadiusLogical)) {
            return ReduceResult.Rejected(
                propertyKey,
                $"Photo corners require a resolved canvas target and an integer radius between {PhotoCornersSettings.MinimumRadiusLogical} and {PhotoCornersSettings.MaximumRadiusLogical}.");
        }

        var inherited = value.Enabled == defaults.Enabled
            && value.RadiusLogical == defaults.RadiusLogical;
        var next = inherited ? null : new PhotoCornersRuntimeOverride(value.Enabled, value.RadiusLogical);
        if (currentOverrides?.PhotoCorners == next) {
            return ReduceResult.NoChange(propertyKey);
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        return ReduceResult.Changed(propertyKey, new RuntimeTemplateOverrides {
            LogoSizePercent = candidate.LogoSizePercent,
            PhotoCorners = next,
            OverlayPosition = candidate.OverlayPosition,
            InfoBarPosition = candidate.InfoBarPosition,
            InfoBarSize = candidate.InfoBarSize,
            SidebarWidth = candidate.SidebarWidth,
            BackgroundModeOverride = candidate.BackgroundModeOverride,
            BackgroundBlurOverride = candidate.BackgroundBlurOverride,
            BackgroundShadowOverride = candidate.BackgroundShadowOverride,
            Frame = candidate.Frame,
            InfoBars = candidate.InfoBars,
            Logos = candidate.Logos,
        });
    }

    private static ReduceResult ReduceOverlayPosition(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        OverlayPositionValue value,
        WatermarkCapabilityTarget? target) {
        if (target?.Kind != CapabilityTargetKind.InfoBarPlacement
            || string.IsNullOrWhiteSpace(target.OverlayId)
            || target.DefaultOverlayAnchor is not { } defaultAnchor
            || !Enum.IsDefined(value.Anchor)) {
            return ReduceResult.Rejected(
                propertyKey,
                "The overlay position property requires a resolved parameter-lines overlay placement and valid anchor.");
        }

        var currentPosition = currentOverrides?.OverlayPosition;
        if (currentPosition is null && value.Anchor == defaultAnchor
            || currentPosition is not null
                && string.Equals(currentPosition.OverlayId, target.OverlayId, StringComparison.Ordinal)
                && currentPosition.Anchor == value.Anchor && value.Anchor != defaultAnchor) {
            return ReduceResult.NoChange(propertyKey);
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        return ReduceResult.Changed(propertyKey, new RuntimeTemplateOverrides {
            LogoSizePercent = candidate.LogoSizePercent,
            PhotoCorners = candidate.PhotoCorners,
            OverlayPosition = value.Anchor == defaultAnchor
                ? null
                : new OverlayPositionRuntimeOverride {
                    OverlayId = target.OverlayId,
                    Anchor = value.Anchor,
                },
            InfoBarPosition = candidate.InfoBarPosition,
            InfoBarSize = candidate.InfoBarSize,
            SidebarWidth = candidate.SidebarWidth,
            BackgroundModeOverride = candidate.BackgroundModeOverride,
            BackgroundBlurOverride = candidate.BackgroundBlurOverride,
            BackgroundShadowOverride = candidate.BackgroundShadowOverride,
            Frame = candidate.Frame,
            InfoBars = candidate.InfoBars,
            Logos = candidate.Logos,
        });
    }

    private static ReduceResult ReduceInfoBarPosition(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        InfoBarPositionValue value,
        WatermarkCapabilityTarget? target)
    {
        if (target?.Kind != CapabilityTargetKind.InfoBarPlacement
            || string.IsNullOrWhiteSpace(target.InfoBarId)
            || target.Side is null)
        {
            return ReduceResult.Rejected(
                propertyKey,
                "The InfoBar position property requires a resolved frame InfoBar placement.");
        }

        var currentPosition = currentOverrides?.InfoBarPosition;
        if (currentPosition is not null
            && string.Equals(currentPosition.InfoBarId, target.InfoBarId, StringComparison.Ordinal)
            && currentPosition.Side == value.Position)
        {
            return ReduceResult.NoChange(propertyKey);
        }

        var defaultSide = target.Side.Value;
        if (value.Position == defaultSide && currentPosition is null)
        {
            return ReduceResult.NoChange(propertyKey);
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var candidateOverrides = new RuntimeTemplateOverrides {
            LogoSizePercent = candidate.LogoSizePercent,
            PhotoCorners = candidate.PhotoCorners,
            OverlayPosition = candidate.OverlayPosition,
            InfoBarPosition = value.Position == defaultSide
                ? null
                : new InfoBarPositionRuntimeOverride {
                    InfoBarId = target.InfoBarId,
                    Side = value.Position,
                },
            InfoBarSize = candidate.InfoBarSize,
            SidebarWidth = candidate.SidebarWidth,
            BackgroundModeOverride = candidate.BackgroundModeOverride,
            BackgroundBlurOverride = candidate.BackgroundBlurOverride,
            BackgroundShadowOverride = candidate.BackgroundShadowOverride,
            Frame = candidate.Frame,
            InfoBars = candidate.InfoBars,
            Logos = candidate.Logos,
        };
        return ReduceResult.Changed(propertyKey, candidateOverrides);
    }

    private static ReduceResult ReduceLogoSource(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        LogoSourceKey logoKey,
        LogoSourceValue value,
        WatermarkCapabilityTarget? target) {
        if (target?.Kind != CapabilityTargetKind.InfoBarItem
            || target.ItemKind != CapabilityItemKind.Logo
            || target.LogoSlot != logoKey.LogoSlot
            || string.IsNullOrWhiteSpace(target.InfoBarId)
            || string.IsNullOrWhiteSpace(target.ItemId)
            || target.DefaultLogoSource is null) {
            return ReduceResult.Rejected(
                propertyKey,
                "The Logo source property requires a resolved Logo item target.");
        }

        var currentOverride = currentOverrides?.Logos
            .Where(logo => logo is not null
                && logo.Slot == logoKey.LogoSlot
                && string.Equals(logo.InfoBarId, target.InfoBarId, StringComparison.Ordinal)
                && string.Equals(logo.ItemId, target.ItemId, StringComparison.Ordinal))
            .ToArray() ?? [];
        if (currentOverride.Length > 1) {
            return ReduceResult.Rejected(
                propertyKey,
                $"Runtime overrides contain duplicate Logo source entries for Logo slot {logoKey.Slot}.");
        }

        var legacyOverride = FindLegacyLogoOverride(currentOverrides, target);
        var hasLegacySource = legacyOverride?.Active is not null
            || legacyOverride?.AssetId is not null;
        var currentSource = currentOverride.Length == 1
            ? currentOverride[0].Source
            : ResolveLegacySource(legacyOverride, target);
        if (currentSource == value.Source
            && currentOverride.Length == 0
            && !hasLegacySource) {
            return ReduceResult.NoChange(propertyKey);
        }
        if (currentSource == value.Source
            && currentOverride.Length > 0
            && value.Source != target.DefaultLogoSource) {
            return ReduceResult.NoChange(propertyKey);
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var logos = candidate.Logos
            .Where(logo => logo is not null
                && (logo.Slot != logoKey.LogoSlot
                    || !string.Equals(logo.InfoBarId, target.InfoBarId, StringComparison.Ordinal)
                    || !string.Equals(logo.ItemId, target.ItemId, StringComparison.Ordinal)))
            .ToList();
        if (value.Source != target.DefaultLogoSource) {
            logos.Add(new LogoSourceRuntimeOverride {
                Slot = logoKey.LogoSlot,
                InfoBarId = target.InfoBarId,
                ItemId = target.ItemId,
                Source = value.Source,
            });
        }

        return ReduceResult.Changed(
            propertyKey,
            new RuntimeTemplateOverrides {
                LogoSizePercent = candidate.LogoSizePercent,
                PhotoCorners = candidate.PhotoCorners,
                OverlayPosition = candidate.OverlayPosition,
                InfoBarPosition = candidate.InfoBarPosition,
                InfoBarSize = candidate.InfoBarSize,
                SidebarWidth = candidate.SidebarWidth,
                BackgroundModeOverride = candidate.BackgroundModeOverride,
                BackgroundBlurOverride = candidate.BackgroundBlurOverride,
                BackgroundShadowOverride = candidate.BackgroundShadowOverride,
                Frame = candidate.Frame,
                InfoBars = RemoveLegacyLogoFields(candidate.InfoBars, target),
                Logos = logos,
            });
    }

    private static ReduceResult ReduceContentSource(
        WatermarkTemplate? template,
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        ContentTextValue value,
        WatermarkCapabilityTarget? target) {
        if (!IsTextContentTarget(target)
            || target!.DefaultContent is null
            || string.IsNullOrWhiteSpace(target.InfoBarId)) {
            return ReduceResult.Rejected(
                propertyKey,
                "The Content source property requires a resolved Text item or combination Text leaf target.");
        }

        TextContent normalized;
        try {
            normalized = TextContentOverrideMerger.Merge(
                target.DefaultContent,
                value.Content);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException) {
            return ReduceResult.Rejected(propertyKey, exception.Message);
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var infoBar = candidate.InfoBars
            .Where(infoBar => infoBar is not null
                && string.Equals(infoBar.InfoBarId, target.InfoBarId, StringComparison.Ordinal))
            .ToArray();
        if (infoBar.Length > 1) {
            return ReduceResult.Rejected(
                propertyKey,
                $"Runtime overrides contain duplicate information-bar ID '{target.InfoBarId}'.");
        }

        var infoBarOverride = infoBar.SingleOrDefault();
        if (target.CombinationItemId is not null || target.LeafId is not null) {
            return ReduceCombinationLeafContent(
                template,
                candidate,
                propertyKey,
                normalized,
                value,
                target,
                infoBarOverride);
        }

        return ReduceInfoBarItemContent(
            template,
            candidate,
            propertyKey,
            normalized,
            value,
            target,
            infoBarOverride);
    }

    private static ReduceResult ReduceInfoBarItemContent(
        WatermarkTemplate? template,
        RuntimeTemplateOverrides candidate,
        WatermarkPropertyKey propertyKey,
        TextContent normalized,
        ContentTextValue value,
        WatermarkCapabilityTarget target,
        InfoBarRuntimeOverride? infoBarOverride) {
        if (string.IsNullOrWhiteSpace(target.ItemId)) {
            return ReduceResult.Rejected(
                propertyKey,
                "The Content source property requires a top-level item identity.");
        }

        var items = infoBarOverride?.Items ?? [];
        var matches = items
            .Where(item => item is not null
                && string.Equals(item.ItemId, target.ItemId, StringComparison.Ordinal))
            .ToArray();
        if (matches.Length > 1) {
            return ReduceResult.Rejected(
                propertyKey,
                $"Runtime overrides contain duplicate item ID '{target.ItemId}'.");
        }

        var existing = matches.SingleOrDefault();
        var currentMode = existing?.ContentMode;
        var currentSeparator = existing?.SeparatorOverride;
        var nextMode = value.Mode ?? currentMode;
        var nextSeparator = value.SeparatorOverride ?? currentSeparator;
        var defaultMode = ContentSeparatorPolicyResolver.ResolveContentMode(
            null,
            null,
            target.DefaultContent);
        var normalizedMode = nextMode == defaultMode ? null : nextMode;
        var normalizedSeparator = NormalizeSlotSeparator(
            template,
            target,
            infoBarOverride,
            nextSeparator);
        var desiredContentOverride = TextContentUtilities.AreTokensEqual(
            normalized,
            target.DefaultContent)
            ? null
            : TextContentUtilities.Clone(normalized);
        if (AreContentOverridesEqual(existing?.ContentOverride, desiredContentOverride)
            && currentMode == normalizedMode
            && currentSeparator == normalizedSeparator) {
            return ReduceResult.NoChange(propertyKey);
        }

        var nextItems = items
            .Where(item => item is null
                || !string.Equals(item.ItemId, target.ItemId, StringComparison.Ordinal))
            .ToList();
        var contentOverride = desiredContentOverride;
        if (existing is not null
            && (existing.Active is not null
                || existing.FontId is not null
                || existing.Italic is not null
                || existing.Bold is not null
                || existing.FontSizePt is not null
                || existing.Color is not null
                || existing.LogoHeightLogical is not null
                || existing.AssetId is not null
                || contentOverride is not null
                || normalizedMode is not null
                || normalizedSeparator is not null)) {
            nextItems.Add(new InfoBarItemRuntimeOverride {
                ItemId = existing.ItemId,
                Active = existing.Active,
                FontId = existing.FontId,
                Italic = existing.Italic,
                Bold = existing.Bold,
                FontSizePt = existing.FontSizePt,
                Color = existing.Color,
                LogoHeightLogical = existing.LogoHeightLogical,
                AssetId = existing.AssetId,
                ContentOverride = contentOverride,
                ContentMode = normalizedMode,
                SeparatorOverride = normalizedSeparator is null
                    ? null
                    : ContentSeparatorPolicyResolver.Clone(normalizedSeparator),
            });
        }
        else if (contentOverride is not null
            || normalizedMode is not null
            || normalizedSeparator is not null) {
            nextItems.Add(new InfoBarItemRuntimeOverride {
                ItemId = target.ItemId,
                ContentOverride = contentOverride,
                ContentMode = normalizedMode,
                SeparatorOverride = normalizedSeparator is null
                    ? null
                    : ContentSeparatorPolicyResolver.Clone(normalizedSeparator),
            });
        }

        ReplaceInfoBarItems(candidate, target.InfoBarId!, nextItems);
        return ReduceResult.Changed(propertyKey, candidate);
    }

    private static ReduceResult ReduceTypographyFont(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        FontIdValue value,
        WatermarkCapabilityTarget? target,
        bool reuseCandidate) {
        return ReduceTypography(
            currentOverrides,
            propertyKey,
            target,
            value.FontId,
            null,
            value.Italic,
            value.Bold,
            reuseCandidate);
    }

    private static ReduceResult ReduceTypographyFontSize(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        FontSizePtValue value,
        WatermarkCapabilityTarget? target,
        bool reuseCandidate) {
        return ReduceTypography(
            currentOverrides,
            propertyKey,
            target,
            null,
            value.FontSizePt,
            reuseCandidate: reuseCandidate);
    }

    private static ReduceResult ReduceTypography(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        WatermarkCapabilityTarget? target,
        string? requestedFontId,
        decimal? requestedFontSizePt,
        bool? requestedItalic = null,
        bool? requestedBold = null,
        bool reuseCandidate = false) {
        if (!IsTextContentTarget(target)
            || string.IsNullOrWhiteSpace(target!.InfoBarId)
            || (requestedFontId is null && requestedFontSizePt is null)
            || target.DefaultFontId is null
            || target.DefaultFontSizePt is null) {
            return ReduceResult.Rejected(
                propertyKey,
                $"Property '{propertyKey.CanonicalName}' requires a complete Text target and typography default.");
        }

        var candidate = reuseCandidate
            ? currentOverrides!
            : RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var infoBarMatches = candidate.InfoBars
            .Where(infoBar => infoBar is not null
                && string.Equals(infoBar.InfoBarId, target.InfoBarId, StringComparison.Ordinal))
            .ToArray();
        if (infoBarMatches.Length > 1) {
            return ReduceResult.Rejected(
                propertyKey,
                $"Runtime overrides contain duplicate information-bar ID '{target.InfoBarId}'.");
        }

        var infoBarOverride = infoBarMatches.SingleOrDefault();
        if (target.CombinationItemId is not null || target.LeafId is not null) {
            if (string.IsNullOrWhiteSpace(target.CombinationItemId)
                || string.IsNullOrWhiteSpace(target.LeafId)) {
                return ReduceResult.Rejected(
                    propertyKey,
                    "Typography override requires a complete combination leaf identity.");
            }

            var leaves = infoBarOverride?.Leaves ?? [];
            var matches = leaves
                .Where(leaf => leaf is not null
                    && string.Equals(leaf.CombinationItemId, target.CombinationItemId, StringComparison.Ordinal)
                    && string.Equals(leaf.LeafId, target.LeafId, StringComparison.Ordinal))
                .ToArray();
            if (matches.Length > 1) {
                return ReduceResult.Rejected(
                    propertyKey,
                    $"Runtime overrides contain duplicate combination leaf identity '{target.CombinationItemId}/{target.LeafId}'.");
            }

            var existing = matches.SingleOrDefault();
            var currentFontId = existing?.FontId ?? target.DefaultFontId;
            var currentFontSizePt = existing?.FontSizePt ?? target.DefaultFontSizePt;
            var currentItalic = existing?.Italic ?? target.DefaultItalic;
            var currentBold = existing?.Bold ?? target.DefaultBold;
            var requestedCurrentFontId = requestedFontId ?? currentFontId;
            var requestedCurrentFontSizePt = requestedFontSizePt ?? currentFontSizePt;
            var requestedCurrentItalic = requestedItalic ?? currentItalic;
            var requestedCurrentBold = requestedBold ?? currentBold;
            if (string.Equals(currentFontId, requestedCurrentFontId, StringComparison.Ordinal)
                && currentFontSizePt == requestedCurrentFontSizePt
                && currentItalic == requestedCurrentItalic
                && currentBold == requestedCurrentBold) {
                return ReduceResult.NoChange(propertyKey);
            }

            var nextFontId = requestedFontId is null
                ? existing?.FontId
                : string.Equals(requestedFontId, target.DefaultFontId, StringComparison.Ordinal)
                    ? null
                    : requestedFontId;
            var nextFontSizePt = requestedFontSizePt is null
                ? existing?.FontSizePt
                : requestedFontSizePt == target.DefaultFontSizePt
                    ? null
                    : requestedFontSizePt;
            var nextItalic = requestedItalic is null
                ? existing?.Italic
                : requestedItalic == target.DefaultItalic ? null : requestedItalic;
            var nextBold = requestedBold is null
                ? existing?.Bold
                : requestedBold == target.DefaultBold ? null : requestedBold;
            var nextLeaves = leaves
                .Where(leaf => leaf is null
                    || !string.Equals(leaf.CombinationItemId, target.CombinationItemId, StringComparison.Ordinal)
                    || !string.Equals(leaf.LeafId, target.LeafId, StringComparison.Ordinal))
                .ToList();
            var nextLeaf = existing is null
                ? new InfoBarLeafRuntimeOverride {
                    CombinationItemId = target.CombinationItemId,
                    LeafId = target.LeafId,
                    FontId = nextFontId,
                    FontSizePt = nextFontSizePt,
                    Italic = nextItalic,
                    Bold = nextBold,
                }
                : new InfoBarLeafRuntimeOverride {
                    CombinationItemId = existing.CombinationItemId,
                    LeafId = existing.LeafId,
                    FontId = nextFontId,
                    FontSizePt = nextFontSizePt,
                    Italic = nextItalic,
                    Bold = nextBold,
                    Color = existing.Color,
                    ContentOverride = existing.ContentOverride,
                    ContentMode = existing.ContentMode,
                    SeparatorOverride = existing.SeparatorOverride,
                };
            if (HasLeafOverridePayload(nextLeaf)) {
                nextLeaves.Add(nextLeaf);
            }

            ReplaceInfoBarLeaves(candidate, target.InfoBarId, nextLeaves);
            return ReduceResult.Changed(propertyKey, candidate);
        }

        if (string.IsNullOrWhiteSpace(target.ItemId)) {
            return ReduceResult.Rejected(
                propertyKey,
                "Typography override requires a top-level Text item identity.");
        }

        var items = infoBarOverride?.Items ?? [];
        var itemMatches = items
            .Where(item => item is not null
                && string.Equals(item.ItemId, target.ItemId, StringComparison.Ordinal))
            .ToArray();
        if (itemMatches.Length > 1) {
            return ReduceResult.Rejected(
                propertyKey,
                $"Runtime overrides contain duplicate item ID '{target.ItemId}'.");
        }

        var existingItem = itemMatches.SingleOrDefault();
        var currentItemFontId = existingItem?.FontId ?? target.DefaultFontId;
        var currentItemFontSizePt = existingItem?.FontSizePt ?? target.DefaultFontSizePt;
        var currentItemItalic = existingItem?.Italic ?? target.DefaultItalic;
        var currentItemBold = existingItem?.Bold ?? target.DefaultBold;
        var requestedItemFontId = requestedFontId ?? currentItemFontId;
        var requestedItemFontSizePt = requestedFontSizePt ?? currentItemFontSizePt;
        var requestedItemItalic = requestedItalic ?? currentItemItalic;
        var requestedItemBold = requestedBold ?? currentItemBold;
        if (string.Equals(currentItemFontId, requestedItemFontId, StringComparison.Ordinal)
            && currentItemFontSizePt == requestedItemFontSizePt
            && currentItemItalic == requestedItemItalic
            && currentItemBold == requestedItemBold) {
            return ReduceResult.NoChange(propertyKey);
        }

        var nextItemFontId = requestedFontId is null
            ? existingItem?.FontId
            : string.Equals(requestedFontId, target.DefaultFontId, StringComparison.Ordinal)
                ? null
                : requestedFontId;
        var nextItemFontSizePt = requestedFontSizePt is null
            ? existingItem?.FontSizePt
            : requestedFontSizePt == target.DefaultFontSizePt
                ? null
                : requestedFontSizePt;
        var nextItemItalic = requestedItalic is null
            ? existingItem?.Italic
            : requestedItalic == target.DefaultItalic ? null : requestedItalic;
        var nextItemBold = requestedBold is null
            ? existingItem?.Bold
            : requestedBold == target.DefaultBold ? null : requestedBold;
        var nextItems = items
            .Where(item => item is null
                || !string.Equals(item.ItemId, target.ItemId, StringComparison.Ordinal))
            .ToList();
        var nextItem = existingItem is null
            ? new InfoBarItemRuntimeOverride {
                ItemId = target.ItemId,
                FontId = nextItemFontId,
                FontSizePt = nextItemFontSizePt,
                Italic = nextItemItalic,
                Bold = nextItemBold,
            }
            : new InfoBarItemRuntimeOverride {
                ItemId = existingItem.ItemId,
                Active = existingItem.Active,
                FontId = nextItemFontId,
                FontSizePt = nextItemFontSizePt,
                Italic = nextItemItalic,
                Bold = nextItemBold,
                Color = existingItem.Color,
                LogoHeightLogical = existingItem.LogoHeightLogical,
                AssetId = existingItem.AssetId,
                ContentOverride = existingItem.ContentOverride,
                ContentMode = existingItem.ContentMode,
                SeparatorOverride = existingItem.SeparatorOverride,
            };
        if (HasItemOverridePayload(nextItem)) {
            nextItems.Add(nextItem);
        }

        ReplaceInfoBarItems(candidate, target.InfoBarId, nextItems);
        return ReduceResult.Changed(propertyKey, candidate);
    }

    private static ReduceResult ReduceTextColor(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        ArgbColor? requestedColor,
        bool reset,
        WatermarkCapabilityTarget? target,
        bool reuseCandidate) {
        if (!IsTextContentTarget(target)
            || string.IsNullOrWhiteSpace(target!.InfoBarId)
            || (target.CombinationItemId is null) != (target.LeafId is null)) {
            return ReduceResult.Rejected(
                propertyKey,
                "The text color property requires a complete Text item or combination Text leaf target.");
        }

        if (!reset && requestedColor is null) {
            return ReduceResult.Rejected(
                propertyKey,
                "The text color property requires an explicit color or the Template Default value.");
        }

        var candidate = reuseCandidate
            ? currentOverrides!
            : RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var infoBarMatches = candidate.InfoBars
            .Where(infoBar => infoBar is not null
                && string.Equals(infoBar.InfoBarId, target.InfoBarId, StringComparison.Ordinal))
            .ToArray();
        if (infoBarMatches.Length > 1) {
            return ReduceResult.Rejected(
                propertyKey,
                $"Runtime overrides contain duplicate information-bar ID '{target.InfoBarId}'.");
        }

        var infoBarOverride = infoBarMatches.SingleOrDefault();
        if (target.CombinationItemId is not null) {
            if (string.IsNullOrWhiteSpace(target.CombinationItemId)
                || string.IsNullOrWhiteSpace(target.LeafId)) {
                return ReduceResult.Rejected(
                    propertyKey,
                    "Text color override requires a complete combination leaf identity.");
            }

            var leaves = infoBarOverride?.Leaves ?? [];
            var matches = leaves
                .Where(leaf => leaf is not null
                    && string.Equals(leaf.CombinationItemId, target.CombinationItemId, StringComparison.Ordinal)
                    && string.Equals(leaf.LeafId, target.LeafId, StringComparison.Ordinal))
                .ToArray();
            if (matches.Length > 1) {
                return ReduceResult.Rejected(
                    propertyKey,
                    $"Runtime overrides contain duplicate combination leaf identity '{target.CombinationItemId}/{target.LeafId}'.");
            }

            var existing = matches.SingleOrDefault();
            if (reset
                ? existing?.Color is null
                : existing?.Color is { } currentColor && currentColor == requestedColor!.Value) {
                return ReduceResult.NoChange(propertyKey);
            }

            var nextLeaves = leaves
                .Where(leaf => leaf is null
                    || !string.Equals(leaf.CombinationItemId, target.CombinationItemId, StringComparison.Ordinal)
                    || !string.Equals(leaf.LeafId, target.LeafId, StringComparison.Ordinal))
                .ToList();
            var nextLeaf = existing is null
                ? new InfoBarLeafRuntimeOverride {
                    CombinationItemId = target.CombinationItemId,
                    LeafId = target.LeafId,
                    Color = reset ? null : requestedColor,
                }
                : new InfoBarLeafRuntimeOverride {
                    CombinationItemId = existing.CombinationItemId,
                    LeafId = existing.LeafId,
                    FontId = existing.FontId,
                    Italic = existing.Italic,
                    Bold = existing.Bold,
                    FontSizePt = existing.FontSizePt,
                    Color = reset ? null : requestedColor,
                    ContentOverride = existing.ContentOverride,
                    ContentMode = existing.ContentMode,
                    SeparatorOverride = existing.SeparatorOverride,
                };
            if (HasLeafOverridePayload(nextLeaf)) {
                nextLeaves.Add(nextLeaf);
            }

            ReplaceInfoBarLeaves(candidate, target.InfoBarId, nextLeaves);
            return ReduceResult.Changed(propertyKey, candidate);
        }

        if (string.IsNullOrWhiteSpace(target.ItemId)) {
            return ReduceResult.Rejected(
                propertyKey,
                "Text color override requires a top-level Text item identity.");
        }

        var items = infoBarOverride?.Items ?? [];
        var itemMatches = items
            .Where(item => item is not null
                && string.Equals(item.ItemId, target.ItemId, StringComparison.Ordinal))
            .ToArray();
        if (itemMatches.Length > 1) {
            return ReduceResult.Rejected(
                propertyKey,
                $"Runtime overrides contain duplicate item ID '{target.ItemId}'.");
        }

        var existingItem = itemMatches.SingleOrDefault();
        if (reset
            ? existingItem?.Color is null
            : existingItem?.Color is { } currentItemColor && currentItemColor == requestedColor!.Value) {
            return ReduceResult.NoChange(propertyKey);
        }

        var nextItems = items
            .Where(item => item is null
                || !string.Equals(item.ItemId, target.ItemId, StringComparison.Ordinal))
            .ToList();
        var nextItem = existingItem is null
            ? new InfoBarItemRuntimeOverride {
                ItemId = target.ItemId,
                Color = reset ? null : requestedColor,
            }
            : new InfoBarItemRuntimeOverride {
                ItemId = existingItem.ItemId,
                Active = existingItem.Active,
                FontId = existingItem.FontId,
                Italic = existingItem.Italic,
                Bold = existingItem.Bold,
                FontSizePt = existingItem.FontSizePt,
                Color = reset ? null : requestedColor,
                LogoHeightLogical = existingItem.LogoHeightLogical,
                AssetId = existingItem.AssetId,
                ContentOverride = existingItem.ContentOverride,
                ContentMode = existingItem.ContentMode,
                SeparatorOverride = existingItem.SeparatorOverride,
            };
        if (HasItemOverridePayload(nextItem)) {
            nextItems.Add(nextItem);
        }

        ReplaceInfoBarItems(candidate, target.InfoBarId, nextItems);
        return ReduceResult.Changed(propertyKey, candidate);
    }

    private static ReduceResult ReduceCombinationLeafContent(
        WatermarkTemplate? template,
        RuntimeTemplateOverrides candidate,
        WatermarkPropertyKey propertyKey,
        TextContent normalized,
        ContentTextValue value,
        WatermarkCapabilityTarget target,
        InfoBarRuntimeOverride? infoBarOverride) {
        if (string.IsNullOrWhiteSpace(target.CombinationItemId)
            || string.IsNullOrWhiteSpace(target.LeafId)) {
            return ReduceResult.Rejected(
                propertyKey,
                "The Content source property requires a complete combination leaf identity.");
        }

        var leaves = infoBarOverride?.Leaves ?? [];
        var matches = leaves
            .Where(leaf => leaf is not null
                && string.Equals(leaf.CombinationItemId, target.CombinationItemId, StringComparison.Ordinal)
                && string.Equals(leaf.LeafId, target.LeafId, StringComparison.Ordinal))
            .ToArray();
        if (matches.Length > 1) {
            return ReduceResult.Rejected(
                propertyKey,
                $"Runtime overrides contain duplicate combination leaf identity '{target.CombinationItemId}/{target.LeafId}'.");
        }

        var existing = matches.SingleOrDefault();
        var currentMode = existing?.ContentMode;
        var currentSeparator = existing?.SeparatorOverride;
        var nextMode = value.Mode ?? currentMode;
        var nextSeparator = value.SeparatorOverride ?? currentSeparator;
        var defaultMode = ContentSeparatorPolicyResolver.ResolveContentMode(
            null,
            null,
            target.DefaultContent);
        var normalizedMode = nextMode == defaultMode ? null : nextMode;
        var normalizedSeparator = NormalizeSlotSeparator(
            template,
            target,
            infoBarOverride,
            nextSeparator);
        var desiredContentOverride = TextContentUtilities.AreTokensEqual(
            normalized,
            target.DefaultContent)
            ? null
            : TextContentUtilities.Clone(normalized);
        if (AreContentOverridesEqual(existing?.ContentOverride, desiredContentOverride)
            && currentMode == normalizedMode
            && currentSeparator == normalizedSeparator) {
            return ReduceResult.NoChange(propertyKey);
        }

        var nextLeaves = leaves
            .Where(leaf => leaf is null
                || !string.Equals(leaf.CombinationItemId, target.CombinationItemId, StringComparison.Ordinal)
                || !string.Equals(leaf.LeafId, target.LeafId, StringComparison.Ordinal))
            .ToList();
        var contentOverride = desiredContentOverride;
        if (existing is not null
            && (existing.FontId is not null
                || existing.Italic is not null
                || existing.Bold is not null
                || existing.FontSizePt is not null
                || existing.Color is not null
                || contentOverride is not null
                || normalizedMode is not null
                || normalizedSeparator is not null)) {
            nextLeaves.Add(new InfoBarLeafRuntimeOverride {
                CombinationItemId = existing.CombinationItemId,
                LeafId = existing.LeafId,
                FontId = existing.FontId,
                Italic = existing.Italic,
                Bold = existing.Bold,
                FontSizePt = existing.FontSizePt,
                Color = existing.Color,
                ContentOverride = contentOverride,
                ContentMode = normalizedMode,
                SeparatorOverride = normalizedSeparator is null
                    ? null
                    : ContentSeparatorPolicyResolver.Clone(normalizedSeparator),
            });
        }
        else if (contentOverride is not null
            || normalizedMode is not null
            || normalizedSeparator is not null) {
            nextLeaves.Add(new InfoBarLeafRuntimeOverride {
                CombinationItemId = target.CombinationItemId,
                LeafId = target.LeafId,
                ContentOverride = contentOverride,
                ContentMode = normalizedMode,
                SeparatorOverride = normalizedSeparator is null
                    ? null
                    : ContentSeparatorPolicyResolver.Clone(normalizedSeparator),
            });
        }

        ReplaceInfoBarLeaves(candidate, target.InfoBarId!, nextLeaves);
        return ReduceResult.Changed(propertyKey, candidate);
    }

    private static SeparatorOverride? NormalizeSlotSeparator(
        WatermarkTemplate? template,
        WatermarkCapabilityTarget target,
        InfoBarRuntimeOverride? infoBarOverride,
        SeparatorOverride? separatorOverride) {
        if (separatorOverride?.Mode != SeparatorOverrideMode.Inherit
            || template is null
            || target.DefaultContent is null
            || infoBarOverride?.DefaultSeparatorOverride?.Mode is
                SeparatorOverrideMode.Explicit or SeparatorOverrideMode.None) {
            return separatorOverride;
        }

        var infoBar = template.InfoBars.SingleOrDefault(candidate =>
            string.Equals(candidate.Id, target.InfoBarId, StringComparison.Ordinal));
        return infoBar is not null
            && string.Equals(
                target.DefaultContent.Separator ?? string.Empty,
                ContentSeparatorPolicyResolver.GetTemplateDefaultSeparator(infoBar),
                StringComparison.Ordinal)
            ? null
            : separatorOverride;
    }

    private static ReduceResult ReduceContentDefaultSeparator(
        WatermarkTemplate? template,
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        ContentDefaultSeparatorValue value,
        WatermarkCapabilityTarget? target) {
        if (template is null
            || target is null
            || string.IsNullOrWhiteSpace(target.InfoBarId)) {
            return ReduceResult.Rejected(
                propertyKey,
                "The Content default separator requires a resolved InfoBar target.");
        }

        try {
            ContentSeparatorPolicyResolver.ValidateOverride(
                value.Override,
                "InfoBar default separator");
        }
        catch (ArgumentException exception) {
            return ReduceResult.Rejected(propertyKey, exception.Message);
        }

        var infoBarDefinition = template.InfoBars.SingleOrDefault(infoBar =>
            string.Equals(infoBar.Id, target.InfoBarId, StringComparison.Ordinal));
        if (infoBarDefinition is null) {
            return ReduceResult.Rejected(
                propertyKey,
                $"Content default separator references unknown InfoBar '{target.InfoBarId}'.");
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var infoBarOverride = candidate.InfoBars.SingleOrDefault(infoBar =>
            string.Equals(infoBar.InfoBarId, target.InfoBarId, StringComparison.Ordinal));
        var currentOverride = infoBarOverride?.DefaultSeparatorOverride;
        var requestedOverride = value.Override.Mode switch {
            SeparatorOverrideMode.Inherit => null,
            SeparatorOverrideMode.Explicit
                when string.Equals(
                    value.Override.Value,
                    ContentSeparatorPolicyResolver.GetTemplateDefaultSeparator(infoBarDefinition),
                    StringComparison.Ordinal) => null,
            _ => ContentSeparatorPolicyResolver.Clone(value.Override),
        };
        if (currentOverride == requestedOverride) {
            return ReduceResult.NoChange(propertyKey);
        }

        infoBarOverride ??= new InfoBarRuntimeOverride {
            InfoBarId = target.InfoBarId,
        };
        if (!candidate.InfoBars.Contains(infoBarOverride)) {
            candidate.InfoBars.Add(infoBarOverride);
        }

        infoBarOverride.DefaultSeparatorOverride = requestedOverride;
        if (requestedOverride is not null) {
            MaterializeTemplateSeparatorDifferences(
                infoBarDefinition,
                infoBarOverride);
        }
        else {
            RemoveTemplateSeparatorOverrides(
                infoBarDefinition,
                infoBarOverride);
        }

        RemoveEmptyInfoBar(candidate, infoBarOverride);
        return ReduceResult.Changed(propertyKey, candidate);
    }

    private static void RemoveTemplateSeparatorOverrides(
        InfoBar definition,
        InfoBarRuntimeOverride infoBarOverride) {
        var defaultSeparator = ContentSeparatorPolicyResolver.GetTemplateDefaultSeparator(definition);
        foreach (var text in definition.Items.OfType<TextInfoBarItem>()) {
            var index = infoBarOverride.Items.FindIndex(item =>
                string.Equals(item.ItemId, text.Id, StringComparison.Ordinal));
            if (index < 0
                || !IsTemplateSeparatorOverride(
                    infoBarOverride.Items[index].SeparatorOverride,
                    text.Content.Separator,
                    defaultSeparator)) {
                continue;
            }

            var existing = infoBarOverride.Items[index];
                if (HasItemOverridePayloadExceptSeparator(existing)) {
                    infoBarOverride.Items[index] = new InfoBarItemRuntimeOverride {
                        ItemId = existing.ItemId,
                        Active = existing.Active,
                        FontId = existing.FontId,
                        Italic = existing.Italic,
                        Bold = existing.Bold,
                        FontSizePt = existing.FontSizePt,
                        Color = existing.Color,
                        LogoHeightLogical = existing.LogoHeightLogical,
                    AssetId = existing.AssetId,
                    ContentOverride = existing.ContentOverride,
                    ContentMode = existing.ContentMode,
                };
            }
            else {
                infoBarOverride.Items.RemoveAt(index);
            }
        }

        foreach (var combination in definition.Items.OfType<CombinationInfoBarItem>()) {
            foreach (var leaf in combination.Items.OfType<CombinationTextInfoBarItem>()) {
                var index = infoBarOverride.Leaves.FindIndex(item =>
                    string.Equals(item.CombinationItemId, combination.Id, StringComparison.Ordinal)
                    && string.Equals(item.LeafId, leaf.Id, StringComparison.Ordinal));
                if (index < 0
                    || !IsTemplateSeparatorOverride(
                        infoBarOverride.Leaves[index].SeparatorOverride,
                        leaf.Content.Separator,
                        defaultSeparator)) {
                    continue;
                }

                var existing = infoBarOverride.Leaves[index];
                if (existing.FontId is not null
                    || existing.Italic is not null
                    || existing.Bold is not null
                    || existing.FontSizePt is not null
                    || existing.Color is not null
                    || existing.ContentOverride is not null
                    || existing.ContentMode is not null) {
                    infoBarOverride.Leaves[index] = new InfoBarLeafRuntimeOverride {
                        CombinationItemId = existing.CombinationItemId,
                        LeafId = existing.LeafId,
                        FontId = existing.FontId,
                        Italic = existing.Italic,
                        Bold = existing.Bold,
                        FontSizePt = existing.FontSizePt,
                        Color = existing.Color,
                        ContentOverride = existing.ContentOverride,
                        ContentMode = existing.ContentMode,
                    };
                }
                else {
                    infoBarOverride.Leaves.RemoveAt(index);
                }
            }
        }
    }

    private static bool HasItemOverridePayloadExceptSeparator(
        InfoBarItemRuntimeOverride item) {
        return item.Active is not null
            || item.FontId is not null
            || item.Italic is not null
            || item.Bold is not null
            || item.FontSizePt is not null
            || item.Color is not null
            || item.LogoHeightLogical is not null
            || item.AssetId is not null
            || item.ContentOverride is not null
            || item.ContentMode is not null;
    }

    private static bool HasItemOverridePayload(
        InfoBarItemRuntimeOverride item) {
        return HasItemOverridePayloadExceptSeparator(item)
            || item.SeparatorOverride is not null;
    }

    private static bool HasLeafOverridePayload(
        InfoBarLeafRuntimeOverride leaf) {
        return leaf.FontId is not null
            || leaf.Italic is not null
            || leaf.Bold is not null
            || leaf.FontSizePt is not null
            || leaf.Color is not null
            || leaf.ContentOverride is not null
            || leaf.ContentMode is not null
            || leaf.SeparatorOverride is not null;
    }

    private static bool IsTemplateSeparatorOverride(
        SeparatorOverride? separatorOverride,
        string? templateSeparator,
        string defaultSeparator) {
        if (separatorOverride is null) {
            return true;
        }

        if (separatorOverride.Mode == SeparatorOverrideMode.Inherit) {
            return string.Equals(
                templateSeparator ?? string.Empty,
                defaultSeparator,
                StringComparison.Ordinal);
        }

        var effectiveSeparator = separatorOverride.Mode == SeparatorOverrideMode.None
            ? string.Empty
            : separatorOverride.Value;
        return string.Equals(
            effectiveSeparator,
            templateSeparator ?? string.Empty,
            StringComparison.Ordinal);
    }

    private static void MaterializeTemplateSeparatorDifferences(
        InfoBar definition,
        InfoBarRuntimeOverride infoBarOverride) {
        var defaultSeparator = ContentSeparatorPolicyResolver.GetTemplateDefaultSeparator(definition);
        foreach (var item in definition.Items) {
            switch (item) {
                case TextInfoBarItem text when !HasSlotSeparatorOverride(infoBarOverride, text.Id)
                    && !string.Equals(text.Content.Separator, defaultSeparator, StringComparison.Ordinal):
                    SetItemSeparatorOverride(
                        infoBarOverride,
                        text.Id,
                        new SeparatorOverride(
                            SeparatorOverrideMode.Explicit,
                            text.Content.Separator));
                    break;
                case CombinationInfoBarItem combination:
                    foreach (var leaf in combination.Items.OfType<CombinationTextInfoBarItem>()) {
                        if (HasLeafSeparatorOverride(
                                infoBarOverride,
                                combination.Id,
                                leaf.Id)
                            || string.Equals(
                                leaf.Content.Separator,
                                defaultSeparator,
                                StringComparison.Ordinal)) {
                            continue;
                        }

                        SetLeafSeparatorOverride(
                            infoBarOverride,
                            combination.Id,
                            leaf.Id,
                            new SeparatorOverride(
                                SeparatorOverrideMode.Explicit,
                                leaf.Content.Separator));
                    }

                    break;
            }
        }
    }

    private static bool HasSlotSeparatorOverride(
        InfoBarRuntimeOverride infoBarOverride,
        string itemId) {
        return infoBarOverride.Items.Any(item =>
            string.Equals(item.ItemId, itemId, StringComparison.Ordinal)
            && item.SeparatorOverride is not null);
    }

    private static bool HasLeafSeparatorOverride(
        InfoBarRuntimeOverride infoBarOverride,
        string combinationItemId,
        string leafId) {
        return infoBarOverride.Leaves.Any(leaf =>
            string.Equals(leaf.CombinationItemId, combinationItemId, StringComparison.Ordinal)
            && string.Equals(leaf.LeafId, leafId, StringComparison.Ordinal)
            && leaf.SeparatorOverride is not null);
    }

    private static void SetItemSeparatorOverride(
        InfoBarRuntimeOverride infoBarOverride,
        string itemId,
        SeparatorOverride separatorOverride) {
        var index = infoBarOverride.Items.FindIndex(item =>
            string.Equals(item.ItemId, itemId, StringComparison.Ordinal));
        if (index < 0) {
            infoBarOverride.Items.Add(new InfoBarItemRuntimeOverride {
                ItemId = itemId,
                SeparatorOverride = separatorOverride,
            });
            return;
        }

        var existing = infoBarOverride.Items[index];
        if (existing.SeparatorOverride is not null) {
            return;
        }

        infoBarOverride.Items[index] = new InfoBarItemRuntimeOverride {
            ItemId = existing.ItemId,
            Active = existing.Active,
            FontId = existing.FontId,
            Italic = existing.Italic,
            Bold = existing.Bold,
            FontSizePt = existing.FontSizePt,
            Color = existing.Color,
            LogoHeightLogical = existing.LogoHeightLogical,
            AssetId = existing.AssetId,
            ContentOverride = existing.ContentOverride,
            ContentMode = existing.ContentMode,
            SeparatorOverride = separatorOverride,
        };
    }

    private static void SetLeafSeparatorOverride(
        InfoBarRuntimeOverride infoBarOverride,
        string combinationItemId,
        string leafId,
        SeparatorOverride separatorOverride) {
        var index = infoBarOverride.Leaves.FindIndex(leaf =>
            string.Equals(leaf.CombinationItemId, combinationItemId, StringComparison.Ordinal)
            && string.Equals(leaf.LeafId, leafId, StringComparison.Ordinal));
        if (index < 0) {
            infoBarOverride.Leaves.Add(new InfoBarLeafRuntimeOverride {
                CombinationItemId = combinationItemId,
                LeafId = leafId,
                SeparatorOverride = separatorOverride,
            });
            return;
        }

        var existing = infoBarOverride.Leaves[index];
        if (existing.SeparatorOverride is not null) {
            return;
        }

        infoBarOverride.Leaves[index] = new InfoBarLeafRuntimeOverride {
            CombinationItemId = existing.CombinationItemId,
            LeafId = existing.LeafId,
            FontId = existing.FontId,
            Italic = existing.Italic,
            Bold = existing.Bold,
            FontSizePt = existing.FontSizePt,
            Color = existing.Color,
            ContentOverride = existing.ContentOverride,
            ContentMode = existing.ContentMode,
            SeparatorOverride = separatorOverride,
        };
    }

    private static bool AreContentOverridesEqual(
        TextContent? left,
        TextContent? right) {
        if (left is null || right is null) {
            return left is null && right is null;
        }

        return TextContentUtilities.AreTokensEqual(left, right);
    }

    private static ReduceResult ReduceLogoConnectorText(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        LogoConnectorTextValue value,
        WatermarkCapabilityTarget? target) {
        if (target is not { Kind: CapabilityTargetKind.InfoBarItem,
                ItemKind: CapabilityItemKind.Connector, IsOptional: true,
                InfoBarId: not null, ItemId: not null,
                DefaultActive: not null, DefaultConnectorText: not null }) {
            return ReduceResult.Rejected(propertyKey, "The Logo connector target is unavailable.");
        }

        var desiredActive = !string.IsNullOrEmpty(value.Text);
        var desiredText = desiredActive ? value.Text : target.DefaultConnectorText;
        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var infoBars = candidate.InfoBars
            .Where(infoBar => infoBar.InfoBarId == target.InfoBarId)
            .ToArray();
        if (infoBars.Length > 1) {
            return ReduceResult.Rejected(propertyKey, "Runtime overrides contain duplicate Logo connector information bars.");
        }

        var existingItems = (infoBars.SingleOrDefault()?.Items ?? [])
            .Where(item => item.ItemId == target.ItemId)
            .ToArray();
        if (existingItems.Length > 1) {
            return ReduceResult.Rejected(propertyKey, "Runtime overrides contain duplicate Logo connector items.");
        }

        var existing = existingItems.SingleOrDefault();
        var currentActive = existing?.Active ?? target.DefaultActive.Value;
        var currentText = existing?.ConnectorText ?? target.DefaultConnectorText;
        if (currentActive == desiredActive
            && string.Equals(currentText, desiredText, StringComparison.Ordinal)) {
            return ReduceResult.NoChange(propertyKey);
        }

        var nextItems = (infoBars.SingleOrDefault()?.Items ?? [])
            .Where(item => item.ItemId != target.ItemId)
            .ToList();
        bool? activeOverride = desiredActive == target.DefaultActive.Value
            ? null
            : desiredActive;
        var textOverride = string.Equals(desiredText, target.DefaultConnectorText, StringComparison.Ordinal)
            ? null
            : desiredText;
        if (activeOverride is not null || textOverride is not null) {
            nextItems.Add(new InfoBarItemRuntimeOverride {
                ItemId = target.ItemId,
                Active = activeOverride,
                ConnectorText = textOverride,
            });
        }

        ReplaceInfoBarItems(candidate, target.InfoBarId, nextItems);
        return ReduceResult.Changed(propertyKey, candidate);
    }

    private static ReduceResult ReduceContentEnabled(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        BoolValue value,
        WatermarkCapabilityTarget? target) {
        if (!IsTextContentTarget(target)
            || target!.CombinationItemId is not null
            || string.IsNullOrWhiteSpace(target.ItemId)
            || target.IsOptional != true
            || target.DefaultActive is null
            || string.IsNullOrWhiteSpace(target.InfoBarId)) {
            return ReduceResult.Rejected(
                propertyKey,
                "The Content enabled property requires an Optional top-level Text item target.");
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var infoBars = candidate.InfoBars
            .Where(infoBar => infoBar is not null
                && string.Equals(infoBar.InfoBarId, target.InfoBarId, StringComparison.Ordinal))
            .ToArray();
        if (infoBars.Length > 1) {
            return ReduceResult.Rejected(
                propertyKey,
                $"Runtime overrides contain duplicate information-bar ID '{target.InfoBarId}'.");
        }

        var infoBarOverride = infoBars.SingleOrDefault();
        var matches = (infoBarOverride?.Items ?? [])
            .Where(item => item is not null
                && string.Equals(item.ItemId, target.ItemId, StringComparison.Ordinal))
            .ToArray();
        if (matches.Length > 1) {
            return ReduceResult.Rejected(
                propertyKey,
                $"Runtime overrides contain duplicate item ID '{target.ItemId}'.");
        }

        var existing = matches.SingleOrDefault();
        var currentActive = existing?.Active ?? target.DefaultActive.Value;
        if (currentActive == value.IsEnabled) {
            return ReduceResult.NoChange(propertyKey);
        }

        var nextItems = (infoBarOverride?.Items ?? [])
            .Where(item => item is null
                || !string.Equals(item.ItemId, target.ItemId, StringComparison.Ordinal))
            .ToList();
        if (value.IsEnabled != target.DefaultActive.Value) {
            nextItems.Add(new InfoBarItemRuntimeOverride {
                ItemId = target.ItemId,
                Active = value.IsEnabled,
                FontId = existing?.FontId,
                Italic = existing?.Italic,
                Bold = existing?.Bold,
                FontSizePt = existing?.FontSizePt,
                Color = existing?.Color,
                LogoHeightLogical = existing?.LogoHeightLogical,
                AssetId = existing?.AssetId,
                ContentOverride = existing?.ContentOverride,
                ContentMode = existing?.ContentMode,
                SeparatorOverride = existing?.SeparatorOverride,
            });
        }
        else if (existing is not null
            && (existing.FontId is not null
                || existing.Italic is not null
                || existing.Bold is not null
                || existing.FontSizePt is not null
                || existing.Color is not null
                || existing.LogoHeightLogical is not null
                || existing.AssetId is not null
                || existing.ContentOverride is not null
                || existing.ContentMode is not null
                || existing.SeparatorOverride is not null)) {
            nextItems.Add(new InfoBarItemRuntimeOverride {
                ItemId = existing.ItemId,
                FontId = existing.FontId,
                Italic = existing.Italic,
                Bold = existing.Bold,
                FontSizePt = existing.FontSizePt,
                Color = existing.Color,
                LogoHeightLogical = existing.LogoHeightLogical,
                AssetId = existing.AssetId,
                ContentOverride = existing.ContentOverride,
                ContentMode = existing.ContentMode,
                SeparatorOverride = existing.SeparatorOverride,
            });
        }

        ReplaceInfoBarItems(candidate, target.InfoBarId, nextItems);
        return ReduceResult.Changed(propertyKey, candidate);
    }

    private static bool IsTextContentTarget(WatermarkCapabilityTarget? target) {
        return target?.Kind == CapabilityTargetKind.InfoBarItem
            && target.ItemKind == CapabilityItemKind.Text
            && target.DefaultContent is not null;
    }

    private static void ReplaceInfoBarItems(
        RuntimeTemplateOverrides candidate,
        string infoBarId,
        IReadOnlyList<InfoBarItemRuntimeOverride> items) {
        var infoBar = candidate.InfoBars.SingleOrDefault(value =>
            value is not null
            && string.Equals(value.InfoBarId, infoBarId, StringComparison.Ordinal));
        if (infoBar is null) {
            candidate.InfoBars.Add(new InfoBarRuntimeOverride {
                InfoBarId = infoBarId,
                Items = items.ToList(),
            });
            return;
        }

        infoBar.Items.Clear();
        infoBar.Items.AddRange(items);
        RemoveEmptyInfoBar(candidate, infoBar);
    }

    private static void ReplaceInfoBarLeaves(
        RuntimeTemplateOverrides candidate,
        string infoBarId,
        IReadOnlyList<InfoBarLeafRuntimeOverride> leaves) {
        var infoBar = candidate.InfoBars.SingleOrDefault(value =>
            value is not null
            && string.Equals(value.InfoBarId, infoBarId, StringComparison.Ordinal));
        if (infoBar is null) {
            candidate.InfoBars.Add(new InfoBarRuntimeOverride {
                InfoBarId = infoBarId,
                Leaves = leaves.ToList(),
            });
            return;
        }

        infoBar.Leaves.Clear();
        infoBar.Leaves.AddRange(leaves);
        RemoveEmptyInfoBar(candidate, infoBar);
    }

    private static void RemoveEmptyInfoBar(
        RuntimeTemplateOverrides candidate,
        InfoBarRuntimeOverride infoBar) {
        if (infoBar.Items.Count == 0
            && infoBar.Leaves.Count == 0
            && infoBar.DefaultSeparatorOverride is null
            && infoBar.LogoScalePercent is null) {
            candidate.InfoBars.Remove(infoBar);
        }
    }

    private static ReduceResult ReduceBackgroundMode(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        BackgroundModeValue value,
        WatermarkCapabilityTarget? target) {
        if (target?.Kind != CapabilityTargetKind.Background
            || target.DefaultBackgroundMode is null) {
            return ReduceResult.Rejected(
                propertyKey,
                "The Background mode property requires a resolved Background target.");
        }

        if (!Enum.IsDefined(value.Mode)) {
            return ReduceResult.Rejected(
                propertyKey,
                $"Background mode '{value.Mode}' is not supported.");
        }

        var currentMode = currentOverrides?.BackgroundModeOverride
            ?? target.DefaultBackgroundMode.Value;
        if (currentMode == value.Mode) {
            return ReduceResult.NoChange(propertyKey);
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        return ReduceResult.Changed(
            propertyKey,
            new RuntimeTemplateOverrides {
                LogoSizePercent = candidate.LogoSizePercent,
                PhotoCorners = candidate.PhotoCorners,
                OverlayPosition = candidate.OverlayPosition,
                InfoBarPosition = candidate.InfoBarPosition,
                InfoBarSize = candidate.InfoBarSize,
                SidebarWidth = candidate.SidebarWidth,
                BackgroundModeOverride = value.Mode == target.DefaultBackgroundMode.Value
                    ? null
                    : value.Mode,
                BackgroundBlurOverride = candidate.BackgroundBlurOverride,
                BackgroundShadowOverride = candidate.BackgroundShadowOverride,
                Frame = candidate.Frame,
                InfoBars = candidate.InfoBars,
                Logos = candidate.Logos,
            });
    }

    private static ReduceResult ReduceLogoSize(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        PercentageValue value,
        WatermarkCapabilityTarget? target) {
        if (target is not { Kind: CapabilityTargetKind.InfoBar, InfoBarId: not null, DefaultPercent: not null }
            || !LogoSizeSettings.IsValid(value.Percent)) {
            return ReduceResult.Rejected(propertyKey,
                $"Logo size requires an information-bar target and an integer percentage between {LogoSizeSettings.MinimumPercent} and {LogoSizeSettings.MaximumPercent}.");
        }
        var next = value.Percent == target.DefaultPercent && currentOverrides?.LogoSizePercent is null
            ? (decimal?)null : value.Percent;
        var existing = currentOverrides?.InfoBars.SingleOrDefault(bar => bar.InfoBarId == target.InfoBarId);
        if (existing?.LogoScalePercent == next) {
            return ReduceResult.NoChange(propertyKey);
        }
        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var infoBar = candidate.InfoBars.SingleOrDefault(bar => bar.InfoBarId == target.InfoBarId);
        if (infoBar is null) {
            infoBar = new InfoBarRuntimeOverride { InfoBarId = target.InfoBarId };
            candidate.InfoBars.Add(infoBar);
        }
        infoBar.LogoScalePercent = next;
        RemoveEmptyInfoBar(candidate, infoBar);
        return ReduceResult.Changed(propertyKey, candidate);
    }

    private static ReduceResult ReduceSliderDefault(
        WatermarkTemplate? template,
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        WatermarkCapabilityTarget? target) {
        if (propertyKey is LogoSizeKey) {
            return target?.DefaultPercent is { } defaultPercent
                ? ReduceLogoSize(currentOverrides, propertyKey, new PercentageValue(defaultPercent), target)
                : ReduceResult.Rejected(propertyKey, "Logo size has no template default.");
        }
        var isInfoBar = propertyKey is InfoBarSizeKey;
        var isSidebar = propertyKey is SidebarWidthKey;
        var validTarget = propertyKey switch {
            InfoBarSizeKey => template is not null
                && target is { Kind: CapabilityTargetKind.InfoBarPlacement, Side: not null, InfoBarId: not null }
                && Enum.IsDefined(target.Side.Value)
                && template.Frame.GetSide(target.Side.Value) is { Type: FrameSideType.InfoBar } side
                && string.Equals(side.InfoBarId, target.InfoBarId, StringComparison.Ordinal),
            SidebarWidthKey => template is not null
                && target?.Kind == CapabilityTargetKind.FrameBorderGroup
                && Enum.GetValues<CanvasSide>().Any(side => template.Frame.GetSide(side).Type == FrameSideType.Border),
            BackgroundBlurKey or BackgroundShadowKey => target?.Kind == CapabilityTargetKind.Background,
            _ => false,
        };
        if (!validTarget) {
            return ReduceResult.Rejected(propertyKey,
                $"Property '{propertyKey.CanonicalName}' has no valid slider reset target.");
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var frame = candidate.Frame;
        if (frame is not null && (isInfoBar || isSidebar)) {
            frame = new FrameRuntimeOverrides {
                Top = ResetSide(CanvasSide.Top),
                Right = ResetSide(CanvasSide.Right),
                Bottom = ResetSide(CanvasSide.Bottom),
                Left = ResetSide(CanvasSide.Left),
            };
            if (frame.Top is null && frame.Right is null && frame.Bottom is null && frame.Left is null) {
                frame = null;
            }
        }

        var reset = new RuntimeTemplateOverrides {
            LogoSizePercent = candidate.LogoSizePercent,
            PhotoCorners = candidate.PhotoCorners,
            OverlayPosition = candidate.OverlayPosition,
            InfoBarPosition = candidate.InfoBarPosition,
            InfoBarSize = isInfoBar && candidate.InfoBarSize?.InfoBarId == target!.InfoBarId
                ? null : candidate.InfoBarSize,
            SidebarWidth = isSidebar ? null : candidate.SidebarWidth,
            BackgroundModeOverride = candidate.BackgroundModeOverride,
            BackgroundBlurOverride = propertyKey is BackgroundBlurKey ? null : candidate.BackgroundBlurOverride,
            BackgroundShadowOverride = propertyKey is BackgroundShadowKey ? null : candidate.BackgroundShadowOverride,
            Frame = frame,
            InfoBars = candidate.InfoBars,
            Logos = candidate.Logos,
        };
        return RuntimeTemplateOverridesComparer.AreEqual(currentOverrides, reset)
            ? ReduceResult.NoChange(propertyKey)
            : ReduceResult.Changed(propertyKey, reset);

        FrameSideRuntimeOverride? ResetSide(CanvasSide side) {
            // Per-side patches follow the original template sides when the
            // InfoBar moves. Clear their size while retaining their color.
            var patch = candidate.Frame!.GetSide(side);
            var definition = template!.Frame.GetSide(side);
            var matches = isSidebar
                ? definition.Type == FrameSideType.Border
                : definition.Type == FrameSideType.InfoBar && definition.InfoBarId == target!.InfoBarId;
            if (!matches || patch?.Percent is null) {
                return patch;
            }
            return patch.Color is { } color ? new FrameSideRuntimeOverride { Color = color } : null;
        }
    }

    private static ReduceResult ReduceBackgroundIntensity(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        NormalizedIntensityValue value,
        WatermarkCapabilityTarget? target) {
        if (target?.Kind != CapabilityTargetKind.Background) {
            return ReduceResult.Rejected(
                propertyKey,
                $"The {propertyKey.CanonicalName} property requires a resolved Background target.");
        }

        var isBlur = propertyKey is BackgroundBlurKey;
        var defaultIntensity = isBlur
            ? target.DefaultBlurIntensity
            : target.DefaultShadowIntensity;
        if (defaultIntensity is null) {
            return ReduceResult.Rejected(
                propertyKey,
                $"The {propertyKey.CanonicalName} property has no Background default intensity.");
        }

        var currentIntensity = isBlur
            ? currentOverrides?.BackgroundBlurOverride ?? defaultIntensity.Value
            : currentOverrides?.BackgroundShadowOverride ?? defaultIntensity.Value;
        if (currentIntensity == value.Intensity) {
            return ReduceResult.NoChange(propertyKey);
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        return ReduceResult.Changed(
            propertyKey,
            new RuntimeTemplateOverrides {
                LogoSizePercent = candidate.LogoSizePercent,
                PhotoCorners = candidate.PhotoCorners,
                OverlayPosition = candidate.OverlayPosition,
                InfoBarPosition = candidate.InfoBarPosition,
                InfoBarSize = candidate.InfoBarSize,
                SidebarWidth = candidate.SidebarWidth,
                BackgroundModeOverride = candidate.BackgroundModeOverride,
                BackgroundBlurOverride = isBlur
                    ? value.Intensity == defaultIntensity.Value ? null : value.Intensity
                    : candidate.BackgroundBlurOverride,
                BackgroundShadowOverride = isBlur
                    ? candidate.BackgroundShadowOverride
                    : value.Intensity == defaultIntensity.Value ? null : value.Intensity,
                Frame = candidate.Frame,
                InfoBars = candidate.InfoBars,
                Logos = candidate.Logos,
            });
    }

    private static ReduceResult ReduceInfoBarSize(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        PercentageValue value,
        WatermarkCapabilityTarget? target) {
        return ReduceLogicalInfoBarSize(
            currentOverrides,
            propertyKey,
            value,
            target);
    }

    private static ReduceResult ReduceSidebarWidth(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        PercentageValue value,
        WatermarkCapabilityTarget? target) {
        if (target?.Kind != CapabilityTargetKind.FrameBorderGroup
            || target.DefaultPercent is null) {
            return ReduceResult.Rejected(
                propertyKey,
                "The Sidebar Size property requires a resolved frame border group with a default percent.");
        }

        var currentPercent = currentOverrides?.SidebarWidth?.Percent
            ?? target.DefaultPercent.Value;
        if (currentPercent == value.Percent) {
            return ReduceResult.NoChange(propertyKey);
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var sidebarOverride = value.Percent == target.DefaultPercent.Value
            ? null
            : new SidebarWidthRuntimeOverride {
                Percent = value.Percent,
            };

        return ReduceResult.Changed(
            propertyKey,
            new RuntimeTemplateOverrides {
                LogoSizePercent = candidate.LogoSizePercent,
                PhotoCorners = candidate.PhotoCorners,
                OverlayPosition = candidate.OverlayPosition,
                InfoBarPosition = candidate.InfoBarPosition,
                InfoBarSize = candidate.InfoBarSize,
                SidebarWidth = sidebarOverride,
                BackgroundModeOverride = candidate.BackgroundModeOverride,
                BackgroundBlurOverride = candidate.BackgroundBlurOverride,
                BackgroundShadowOverride = candidate.BackgroundShadowOverride,
                Frame = candidate.Frame,
                InfoBars = candidate.InfoBars,
                Logos = candidate.Logos,
            });
    }

    private static ReduceResult ReduceLogicalInfoBarSize(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        PercentageValue value,
        WatermarkCapabilityTarget? target) {
        if (target?.Kind != CapabilityTargetKind.InfoBarPlacement
            || string.IsNullOrWhiteSpace(target.InfoBarId)
            || target.Side is null
            || target.DefaultPercent is null) {
            return ReduceResult.Rejected(
                propertyKey,
                $"The {propertyKey.CanonicalName} property requires a resolved InfoBar placement with a default percent.");
        }

        var currentPercent = currentOverrides?.InfoBarSize is { } infoBarCurrent
            && string.Equals(infoBarCurrent.InfoBarId, target.InfoBarId, StringComparison.Ordinal)
            ? infoBarCurrent.Percent
            : target.DefaultPercent.Value;
        if (currentPercent == value.Percent) {
            return ReduceResult.NoChange(propertyKey);
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        InfoBarSizeRuntimeOverride? logicalOverride = value.Percent == target.DefaultPercent.Value
            ? null
            : new InfoBarSizeRuntimeOverride {
                InfoBarId = target.InfoBarId,
                Percent = value.Percent,
            };

        return ReduceResult.Changed(
            propertyKey,
            new RuntimeTemplateOverrides {
                LogoSizePercent = candidate.LogoSizePercent,
                PhotoCorners = candidate.PhotoCorners,
                OverlayPosition = candidate.OverlayPosition,
                InfoBarPosition = candidate.InfoBarPosition,
                InfoBarSize = logicalOverride,
                SidebarWidth = candidate.SidebarWidth,
                BackgroundModeOverride = candidate.BackgroundModeOverride,
                BackgroundBlurOverride = candidate.BackgroundBlurOverride,
                BackgroundShadowOverride = candidate.BackgroundShadowOverride,
                Frame = candidate.Frame,
                InfoBars = candidate.InfoBars,
                Logos = candidate.Logos,
            });
    }

    private static LogoSource ResolveLegacySource(
        InfoBarItemRuntimeOverride? legacyOverride,
        WatermarkCapabilityTarget target) {
        if (legacyOverride?.Active == false) {
            return LogoSource.None;
        }

        return !string.IsNullOrWhiteSpace(legacyOverride?.AssetId)
            ? LogoSource.Registered(legacyOverride.AssetId)
            : legacyOverride?.Active == true
                ? target.EnabledLogoSource ?? target.DefaultLogoSource!
                : target.DefaultLogoSource!;
    }

    private static InfoBarItemRuntimeOverride? FindLegacyLogoOverride(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkCapabilityTarget target) {
        var matches = currentOverrides?.InfoBars
            .Where(infoBar => string.Equals(
                infoBar.InfoBarId,
                target.InfoBarId,
                StringComparison.Ordinal))
            .SelectMany(static infoBar => infoBar.Items)
            .Where(item => string.Equals(
                item.ItemId,
                target.ItemId,
                StringComparison.Ordinal))
            .ToArray() ?? [];
        return matches.Length == 1 ? matches[0] : null;
    }

    private static List<InfoBarRuntimeOverride> RemoveLegacyLogoFields(
        IReadOnlyList<InfoBarRuntimeOverride> source,
        WatermarkCapabilityTarget target) {
        var result = new List<InfoBarRuntimeOverride>(source.Count);
        foreach (var infoBar in source) {
            if (!string.Equals(infoBar.InfoBarId, target.InfoBarId, StringComparison.Ordinal)) {
                result.Add(infoBar);
                continue;
            }

            var items = new List<InfoBarItemRuntimeOverride>(infoBar.Items.Count);
            foreach (var item in infoBar.Items) {
                if (!string.Equals(item.ItemId, target.ItemId, StringComparison.Ordinal)) {
                    items.Add(item);
                    continue;
                }

                if (item.FontId is not null
                    || item.Italic is not null
                    || item.Bold is not null
                    || item.FontSizePt is not null
                    || item.Color is not null
                    || item.LogoHeightLogical is not null
                    || item.ContentOverride is not null
                    || item.ContentMode is not null
                    || item.SeparatorOverride is not null) {
                    items.Add(new InfoBarItemRuntimeOverride {
                        ItemId = item.ItemId,
                        FontId = item.FontId,
                        Italic = item.Italic,
                        Bold = item.Bold,
                        FontSizePt = item.FontSizePt,
                        Color = item.Color,
                        LogoHeightLogical = item.LogoHeightLogical,
                        ContentOverride = item.ContentOverride,
                        ContentMode = item.ContentMode,
                        SeparatorOverride = item.SeparatorOverride,
                    });
                }
            }

            if (items.Count > 0 || infoBar.Leaves.Count > 0 || infoBar.DefaultSeparatorOverride is not null
                || infoBar.LogoScalePercent is not null) {
                result.Add(new InfoBarRuntimeOverride {
                    InfoBarId = infoBar.InfoBarId,
                    LogoScalePercent = infoBar.LogoScalePercent,
                    DefaultSeparatorOverride = infoBar.DefaultSeparatorOverride,
                    Items = items,
                    Leaves = infoBar.Leaves
                        .Select(leaf => new InfoBarLeafRuntimeOverride {
                            CombinationItemId = leaf.CombinationItemId,
                            LeafId = leaf.LeafId,
                            FontId = leaf.FontId,
                            Italic = leaf.Italic,
                            Bold = leaf.Bold,
                            FontSizePt = leaf.FontSizePt,
                            Color = leaf.Color,
                            ContentOverride = leaf.ContentOverride,
                            ContentMode = leaf.ContentMode,
                            SeparatorOverride = leaf.SeparatorOverride,
                        })
                        .ToList(),
                });
            }
        }

        return result;
    }

    private static ReduceResult ReduceFrameColor(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        CanvasSide side,
        ColorValue value)
    {
        var currentFrame = currentOverrides?.Frame ?? new FrameRuntimeOverrides();
        var currentSide = currentFrame.GetSide(side);
        if (currentSide?.Color == value.Color)
        {
            return ReduceResult.NoChange(propertyKey);
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var candidateFrame = SetSide(
            candidate.Frame ?? currentFrame,
            side,
            new FrameSideRuntimeOverride {
                Percent = currentSide?.Percent,
                Color = value.Color,
            });
        return ReduceResult.Changed(
            propertyKey,
            CreateCandidate(candidate, candidateFrame));
    }

    private static ReduceResult ReduceFramePercent(
        RuntimeTemplateOverrides? currentOverrides,
        WatermarkPropertyKey propertyKey,
        CanvasSide side,
        PercentageValue value)
    {
        var currentFrame = currentOverrides?.Frame ?? new FrameRuntimeOverrides();
        var currentSide = currentFrame.GetSide(side);
        if (currentSide?.Percent == value.Percent)
        {
            return ReduceResult.NoChange(propertyKey);
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var candidateFrame = SetSide(
            candidate.Frame ?? currentFrame,
            side,
            new FrameSideRuntimeOverride {
                Percent = value.Percent,
                Color = currentSide?.Color,
            });
        return ReduceResult.Changed(
            propertyKey,
            CreateCandidate(candidate, candidateFrame));
    }

    private static RuntimeTemplateOverrides CreateCandidate(
        RuntimeTemplateOverrides candidate,
        FrameRuntimeOverrides candidateFrame)
    {
        return new RuntimeTemplateOverrides {
            LogoSizePercent = candidate.LogoSizePercent,
            PhotoCorners = candidate.PhotoCorners,
            OverlayPosition = candidate.OverlayPosition,
            InfoBarPosition = candidate.InfoBarPosition,
            InfoBarSize = candidate.InfoBarSize,
            SidebarWidth = candidate.SidebarWidth,
            BackgroundModeOverride = candidate.BackgroundModeOverride,
            BackgroundBlurOverride = candidate.BackgroundBlurOverride,
            BackgroundShadowOverride = candidate.BackgroundShadowOverride,
            Frame = candidateFrame,
            InfoBars = candidate.InfoBars,
            Logos = candidate.Logos,
        };
    }

    private static FrameRuntimeOverrides SetSide(
        FrameRuntimeOverrides frame,
        CanvasSide side,
        FrameSideRuntimeOverride value)
    {
        return side switch
        {
            CanvasSide.Top => new FrameRuntimeOverrides {
                Top = value,
                Right = frame.Right,
                Bottom = frame.Bottom,
                Left = frame.Left,
            },
            CanvasSide.Right => new FrameRuntimeOverrides {
                Top = frame.Top,
                Right = value,
                Bottom = frame.Bottom,
                Left = frame.Left,
            },
            CanvasSide.Bottom => new FrameRuntimeOverrides {
                Top = frame.Top,
                Right = frame.Right,
                Bottom = value,
                Left = frame.Left,
            },
            CanvasSide.Left => new FrameRuntimeOverrides {
                Top = frame.Top,
                Right = frame.Right,
                Bottom = frame.Bottom,
                Left = value,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, null),
        };
    }

}
