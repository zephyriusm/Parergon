using System.Text;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;

namespace Parergon.App.Services.WatermarkEditing;

/// <summary>
/// Orchestrates capability checks, pure reduction, candidate validation, and
/// result creation. The caller that owns the document/session state performs
/// the final synchronous atomic assignment of the returned candidate.
/// </summary>
public sealed class WatermarkPropertyEditService
{
    private readonly WatermarkOverrideReducer _overrideReducer;
    private readonly EffectiveTemplateBuilder _effectiveTemplateBuilder;
    private readonly WatermarkPropertyImpactResolver _impactResolver;
    private readonly LogoRegistry _logoRegistry;
    private readonly FontRegistry _fontRegistry;
    private readonly ILocalizationService _localizationService;

    public WatermarkPropertyEditService(
        WatermarkOverrideReducer overrideReducer,
        EffectiveTemplateBuilder effectiveTemplateBuilder,
        WatermarkPropertyImpactResolver impactResolver,
        LogoRegistry? logoRegistry = null,
        FontRegistry? fontRegistry = null,
        ILocalizationService? localizationService = null)
    {
        _overrideReducer = overrideReducer
            ?? throw new ArgumentNullException(nameof(overrideReducer));
        _effectiveTemplateBuilder = effectiveTemplateBuilder
            ?? throw new ArgumentNullException(nameof(effectiveTemplateBuilder));
        _impactResolver = impactResolver
            ?? throw new ArgumentNullException(nameof(impactResolver));
        _logoRegistry = logoRegistry ?? new LogoRegistry();
        _fontRegistry = fontRegistry ?? new FontRegistry();
        _localizationService = localizationService ?? LocalizationService.English;
    }

    public PropertyEditResult Apply(
        WatermarkTemplate template,
        RuntimeTemplateOverrides currentOverrides,
        ResolvedCapabilitySet resolvedCapabilities,
        long currentRevision,
        PropertyEditCommand command,
        BuiltInTemplateDefaults? defaultsOverride = null)
    {
        return ApplyCore(
            template,
            currentOverrides,
            resolvedCapabilities,
            currentRevision,
            command,
            defaultsOverride,
            reuseCandidate: false);
    }

    private PropertyEditResult ApplyCore(
        WatermarkTemplate template,
        RuntimeTemplateOverrides currentOverrides,
        ResolvedCapabilitySet resolvedCapabilities,
        long currentRevision,
        PropertyEditCommand command,
        BuiltInTemplateDefaults? defaultsOverride,
        bool reuseCandidate) {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(currentOverrides);
        ArgumentNullException.ThrowIfNull(resolvedCapabilities);
        ArgumentNullException.ThrowIfNull(command);

        var isContentProperty = command.PropertyKey is ContentSourceKey
            or ContentEnabledKey
            or ContentDefaultSeparatorKey;
        var isTextStyleProperty = command.PropertyKey is TypographyFontKey
            or TypographyFontSizeKey
            or TextColorKey;
        var acceptsTarget = isContentProperty || isTextStyleProperty || command.PropertyKey is LogoSizeKey;
        if (!acceptsTarget && command.Target is not null) {
            return PropertyEditResult.ValidationFailed(
                command.PropertyKey,
                $"Property '{command.PropertyKey.CanonicalName}' does not accept a content target identity.");
        }

        // Photo corners are an application setting available to every template;
        // they do not require a declaration in each template capability sidecar.
        var capability = command.PropertyKey is PhotoCornersKey
            ? new ResolvedCapability {
                PropertyKey = command.PropertyKey,
                Mode = CapabilityMode.Editable,
                Editable = true,
                Target = new WatermarkCapabilityTarget {
                    Kind = CapabilityTargetKind.Canvas,
                    DefaultPhotoCorners = PhotoCornersSettings.FromTemplate(template.Canvas),
                },
                Minimum = PhotoCornersSettings.MinimumRadiusLogical,
                Maximum = PhotoCornersSettings.MaximumRadiusLogical,
                Step = PhotoCornersSettings.RadiusStep,
            }
            : command.PropertyKey is LogoSizeKey
            ? LogoSizeCapability.Resolve(template, command.Target?.InfoBarId)
            : command.PropertyKey is LogoConnectorTextKey
            ? ResolveLogoConnectorCapability(template)
            : command.PropertyKey is ContentDefaultSeparatorKey
            ? resolvedCapabilities.FirstOrDefault(item =>
                item.PropertyKey is ContentSourceKey
                && item.Mode != CapabilityMode.Hidden
                && item.Target is not null
                && string.Equals(
                    item.Target.InfoBarId,
                    command.Target?.InfoBarId,
                    StringComparison.Ordinal))
            : acceptsTarget
                ? resolvedCapabilities.FirstOrDefault(item =>
                    item.PropertyKey == command.PropertyKey
                    && item.Target is not null
                    && command.Target is not null
                    && WatermarkTargetIdentity.Matches(item.Target, command.Target))
                : resolvedCapabilities.FirstOrDefault(
                    item => item.PropertyKey == command.PropertyKey);
        if (capability is null)
        {
            return PropertyEditResult.ValidationFailed(
                command.PropertyKey,
                acceptsTarget
                    ? _localizationService.Format(
                        "Validation_PropertyUnavailableForTarget",
                        command.PropertyKey.CanonicalName)
                    : _localizationService.Format(
                        "Validation_PropertyUnavailable",
                        command.PropertyKey.CanonicalName));
        }

        if (capability.Mode != CapabilityMode.Editable)
        {
            return PropertyEditResult.ValidationFailed(
                command.PropertyKey,
                _localizationService.Format(
                    "Validation_PropertyNotEditable",
                    command.PropertyKey.CanonicalName,
                    capability.Mode));
        }

        if (capability.Target is null)
        {
            return PropertyEditResult.ValidationFailed(
                command.PropertyKey,
                $"Property '{command.PropertyKey.CanonicalName}' has no resolved template target.");
        }

        if (!ValidatePositionCommand(command, capability, out var positionError))
        {
            return PropertyEditResult.ValidationFailed(command.PropertyKey, positionError!);
        }

        if (command.PropertyKey is PhotoCornersKey
            && (command.Value is not PhotoCornersValue corners
                || !PhotoCornersSettings.IsValidRadius(corners.RadiusLogical))) {
            return PropertyEditResult.ValidationFailed(
                command.PropertyKey,
                $"Photo corner radius must be an integer between {PhotoCornersSettings.MinimumRadiusLogical} and {PhotoCornersSettings.MaximumRadiusLogical}.");
        }

        if (!ValidateLogoCommand(command, capability, out var logoError))
        {
            return PropertyEditResult.ValidationFailed(command.PropertyKey, logoError!);
        }

        if (!ValidateLogoConnectorCommand(command, capability, out var connectorError))
        {
            return PropertyEditResult.ValidationFailed(command.PropertyKey, connectorError!);
        }

        if (!ValidatePercentageCommand(command, capability, out var percentageError))
        {
            return PropertyEditResult.ValidationFailed(command.PropertyKey, percentageError!);
        }

        if (!ValidateBackgroundCommand(command, capability, out var backgroundError))
        {
            return PropertyEditResult.ValidationFailed(command.PropertyKey, backgroundError!);
        }

        if (!ValidateContentCommand(command, capability, out var contentError))
        {
            return PropertyEditResult.ValidationFailed(command.PropertyKey, contentError!);
        }

        if (!ValidateTypographyCommand(command, capability, out var typographyError))
        {
            return PropertyEditResult.ValidationFailed(command.PropertyKey, typographyError!);
        }

        if (!ValidateTextColorCommand(command, capability, out var colorError))
        {
            return PropertyEditResult.ValidationFailed(command.PropertyKey, colorError!);
        }

        if (!TryNormalizeCommand(command, capability.Target, out var reducerCommand, out var normalizationError))
        {
            return PropertyEditResult.ValidationFailed(command.PropertyKey, normalizationError!);
        }

        var reduceResult = reuseCandidate
            ? _overrideReducer.ReduceWithOwnedCandidate(
                template, currentOverrides, reducerCommand, capability.Target)
            : _overrideReducer.Reduce(
                template, currentOverrides, reducerCommand, capability.Target);
        if (reduceResult.Status == ReduceStatus.NoChange)
        {
            return PropertyEditResult.NoChange(command.PropertyKey);
        }

        if (reduceResult.Status == ReduceStatus.Rejected)
        {
            return PropertyEditResult.ValidationFailed(
                command.PropertyKey,
                reduceResult.Error!);
        }

        try
        {
            var candidateOverrides = reduceResult.CandidateOverrides!;
            var candidateEffectiveTemplate = _effectiveTemplateBuilder.Build(
                template,
                candidateOverrides,
                defaultsOverride);
            var impact = _impactResolver.Resolve(command.PropertyKey);
            return PropertyEditResult.Committed(
                command.PropertyKey,
                candidateOverrides,
                candidateEffectiveTemplate,
                checked(currentRevision + 1),
                impact);
        }
        catch (Exception exception) when (IsCandidateValidationFailure(exception))
        {
            return PropertyEditResult.ValidationFailed(
                command.PropertyKey,
                exception.Message);
        }
    }

    /// <summary>
    /// Validates one text-style property across multiple targets before exposing
    /// a single candidate snapshot for the caller to commit atomically.
    /// </summary>
    public PropertyEditResult ApplyBatch(
        WatermarkTemplate template,
        RuntimeTemplateOverrides currentOverrides,
        ResolvedCapabilitySet resolvedCapabilities,
        long currentRevision,
        IReadOnlyList<PropertyEditCommand> commands,
        BuiltInTemplateDefaults? defaultsOverride = null) {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(currentOverrides);
        ArgumentNullException.ThrowIfNull(resolvedCapabilities);
        ArgumentNullException.ThrowIfNull(commands);
        if (commands.Count == 0) {
            throw new ArgumentException("A text-style batch requires at least one command.", nameof(commands));
        }

        var firstCommand = commands[0];
        ArgumentNullException.ThrowIfNull(firstCommand);
        var propertyKey = firstCommand.PropertyKey;
        if (propertyKey is not (TypographyFontKey or TypographyFontSizeKey or TextColorKey)) {
            return PropertyEditResult.ValidationFailed(
                propertyKey,
                "Only text-style properties support batch editing.");
        }

        foreach (var command in commands) {
            ArgumentNullException.ThrowIfNull(command);
            if (command.PropertyKey != propertyKey) {
                return PropertyEditResult.ValidationFailed(
                    propertyKey,
                    "A text-style batch must edit the same property for every target.");
            }
        }

        var candidateOverrides = currentOverrides;
        EffectiveTemplate? candidateEffectiveTemplate = null;
        var previewImpact = PreviewImpact.None;
        foreach (var command in commands) {
            var result = ApplyCore(
                template,
                candidateOverrides,
                resolvedCapabilities,
                currentRevision,
                command,
                defaultsOverride,
                // Only a successful reduction and build established an isolated candidate.
                reuseCandidate: candidateEffectiveTemplate is not null);
            if (result.Status == PropertyEditStatus.ValidationFailed) {
                return result;
            }

            if (result.Status == PropertyEditStatus.Committed) {
                candidateOverrides = result.CandidateOverrides!;
                candidateEffectiveTemplate = result.CandidateEffectiveTemplate!;
                previewImpact |= result.PreviewImpact;
            }
        }

        return candidateEffectiveTemplate is null
            ? PropertyEditResult.NoChange(propertyKey)
            : PropertyEditResult.Committed(
                propertyKey,
                candidateOverrides,
                candidateEffectiveTemplate,
                checked(currentRevision + 1),
                previewImpact);
    }

    private static ResolvedCapability? ResolveLogoConnectorCapability(WatermarkTemplate template) {
        var connectors = template.InfoBars
            .SelectMany(infoBar => infoBar.Items
                .OfType<ConnectorInfoBarItem>()
                .Where(item => item.Id == "logo-connector" && item.Optional)
                .Select(item => (InfoBar: infoBar, Item: item)))
            .ToArray();
        if (connectors.Length != 1) {
            return null;
        }

        var connector = connectors[0];
        return new ResolvedCapability {
            PropertyKey = new LogoConnectorTextKey(),
            Mode = CapabilityMode.Editable,
            Editable = true,
            Target = new WatermarkCapabilityTarget {
                Kind = CapabilityTargetKind.InfoBarItem,
                InfoBarId = connector.InfoBar.Id,
                ItemId = connector.Item.Id,
                ItemKind = CapabilityItemKind.Connector,
                DefaultActive = connector.Item.Active,
                IsOptional = true,
                DefaultConnectorText = connector.Item.Symbol,
            },
        };
    }

    private bool ValidateLogoConnectorCommand(
        PropertyEditCommand command,
        ResolvedCapability capability,
        out string? error) {
        error = null;
        if (command.PropertyKey is not LogoConnectorTextKey) {
            return true;
        }

        if (capability.Target is not { Kind: CapabilityTargetKind.InfoBarItem,
                ItemKind: CapabilityItemKind.Connector, IsOptional: true,
                InfoBarId: not null, ItemId: not null, DefaultConnectorText: not null }
            || command.Value is not LogoConnectorTextValue value) {
            error = "The Logo connector is unavailable for this template.";
            return false;
        }

        var text = value.Text;
        if (text is null || text.EnumerateRunes().Count() > 12 || text.Any(char.IsControl)) {
            error = _localizationService.Get(
                "Validation_LogoConnectorText",
                "Logo delimiter must be one line of at most 12 characters.");
            return false;
        }

        return true;
    }

    private bool ValidatePositionCommand(
        PropertyEditCommand command,
        ResolvedCapability capability,
        out string? error)
    {
        error = null;
        if (command.PropertyKey is OverlayPositionKey
            && command.Value is OverlayPositionValue overlayPosition) {
            if (capability.Target is not { Kind: CapabilityTargetKind.InfoBarPlacement,
                    OverlayId: not null, DefaultOverlayAnchor: not null }
                || !Enum.IsDefined(overlayPosition.Anchor)
                || capability.AllowedOverlayAnchors is { } anchors && !anchors.Contains(overlayPosition.Anchor)) {
                error = $"Overlay position '{overlayPosition.Anchor}' is not allowed by the resolved capability.";
                return false;
            }
            return true;
        }

        if (command.PropertyKey is not InfoBarPositionKey
            || command.Value is not InfoBarPositionValue position)
        {
            return true;
        }

        if (capability.Target is not { } target
            || target.Kind != CapabilityTargetKind.InfoBarPlacement
            || string.IsNullOrWhiteSpace(target.InfoBarId)
            || target.Side is null)
        {
            error = $"Property '{command.PropertyKey.CanonicalName}' does not resolve to a frame InfoBar placement.";
            return false;
        }

        var allowedValues = capability.AllowedValues ?? [
            CanvasSide.Top,
            CanvasSide.Right,
            CanvasSide.Bottom,
            CanvasSide.Left,
        ];
        if (!allowedValues.Contains(position.Position))
        {
            error = _localizationService.Format(
                "Validation_PositionNotAllowed",
                LocalizedDisplayNames.CanvasSide(_localizationService, position.Position));
            return false;
        }

        return true;
    }

    private bool ValidateLogoCommand(
        PropertyEditCommand command,
        ResolvedCapability capability,
        out string? error)
    {
        error = null;
        if (command.PropertyKey is not LogoSourceKey logoKey
            || command.Value is not LogoSourceValue logoValue)
        {
            return true;
        }

        if (capability.Target is not { } target
            || target.Kind != CapabilityTargetKind.InfoBarItem
            || target.ItemKind != CapabilityItemKind.Logo
            || target.LogoSlot != logoKey.LogoSlot
            || string.IsNullOrWhiteSpace(target.InfoBarId)
            || string.IsNullOrWhiteSpace(target.ItemId))
        {
            error = $"Property '{command.PropertyKey.CanonicalName}' does not resolve to a Logo item.";
            return false;
        }

        switch (logoValue.Source)
        {
            case AutoLogoSource when !capability.AllowAuto:
                error = _localizationService.Format(
                    "Validation_LogoAutoNotAllowed",
                    logoKey.Slot);
                return false;

            case NoneLogoSource when !capability.AllowNone:
                error = _localizationService.Format(
                    "Validation_LogoNoneNotAllowed",
                    logoKey.Slot);
                return false;

            case RegisteredLogoSource registered:
                try
                {
                    _logoRegistry.ResolveRequired(registered.AssetId);
                }
                catch (LogoResolutionException exception)
                {
                    error = exception.Message;
                    return false;
                }

                return true;

            case AutoLogoSource:
            case NoneLogoSource:
                return true;

            default:
                error = $"Logo slot {logoKey.Slot} received an unsupported LogoSource value.";
                return false;
        }
    }

    private static bool ValidatePercentageCommand(
        PropertyEditCommand command,
        ResolvedCapability capability,
        out string? error)
    {
        error = null;
        if (command.PropertyKey is not (InfoBarSizeKey or SidebarWidthKey or LogoSizeKey))
        {
            return true;
        }

        if (capability.Target is not { } target)
        {
            error = $"Property '{command.PropertyKey.CanonicalName}' does not resolve to a valid percentage target.";
            return false;
        }

        if (command.PropertyKey is LogoSizeKey
            && (target.Kind != CapabilityTargetKind.InfoBar
                || string.IsNullOrWhiteSpace(target.InfoBarId)
                || target.DefaultPercent is null
                || (command.Target is not null
                    && (command.Target.InfoBarId != target.InfoBarId
                        || command.Target.ItemId is not null
                        || command.Target.CombinationItemId is not null
                        || command.Target.LeafId is not null)))) {
            error = "Logo size requires a resolved information-bar target.";
            return false;
        }

        if (command.PropertyKey is InfoBarSizeKey
            && (target.Kind != CapabilityTargetKind.InfoBarPlacement
                || string.IsNullOrWhiteSpace(target.InfoBarId)
                || target.Side is null
                || target.DefaultPercent is null))
        {
            error = $"Property '{command.PropertyKey.CanonicalName}' does not resolve to a valid InfoBar percentage target.";
            return false;
        }

        if (command.PropertyKey is SidebarWidthKey
            && (target.Kind != CapabilityTargetKind.FrameBorderGroup
                || target.DefaultPercent is null))
        {
            error = $"Property '{command.PropertyKey.CanonicalName}' does not resolve to a valid frame border percentage target.";
            return false;
        }

        // Inheritance restores the exact template value, including defaults
        // that are not on the slider's interactive tick grid.
        if (command.Value is SliderDefaultValue) {
            return true;
        }

        if (command.Value is not PercentageValue percentage) {
            error = $"Property '{command.PropertyKey.CanonicalName}' requires a percentage value.";
            return false;
        }

        var minimum = capability.Minimum;
        var maximum = capability.Maximum;
        var step = capability.Step;
        if (minimum is null || maximum is null || step is null)
        {
            error = $"Property '{command.PropertyKey.CanonicalName}' has no complete percentage range.";
            return false;
        }

        if (percentage.Percent < minimum.Value || percentage.Percent > maximum.Value)
        {
            error = $"Property '{command.PropertyKey.CanonicalName}' must be between {minimum.Value}% and {maximum.Value}%.";
            return false;
        }

        var stepOffset = percentage.Percent - minimum.Value;
        if (stepOffset % step.Value != 0m)
        {
            error = $"Property '{command.PropertyKey.CanonicalName}' must use a {step.Value}% step starting at {minimum.Value}%.";
            return false;
        }

        return true;
    }

    private bool ValidateBackgroundCommand(
        PropertyEditCommand command,
        ResolvedCapability capability,
        out string? error) {
        error = null;
        if (command.PropertyKey is BackgroundModeKey) {
            if (command.Value is not BackgroundModeValue mode
                || capability.Target?.Kind != CapabilityTargetKind.Background) {
                error = $"Property '{command.PropertyKey.CanonicalName}' does not resolve to a valid Background mode target.";
                return false;
            }

            var allowedModes = capability.AllowedBackgroundModes ?? [
                BackgroundMode.White,
                BackgroundMode.Blurry,
                BackgroundMode.Black,
            ];
            if (!Enum.IsDefined(mode.Mode) || !allowedModes.Contains(mode.Mode)) {
                error = _localizationService.Format(
                    "Validation_BackgroundModeNotAllowed",
                    LocalizedDisplayNames.BackgroundMode(_localizationService, mode.Mode));
                return false;
            }

            return true;
        }

        if (command.PropertyKey is not (BackgroundBlurKey or BackgroundShadowKey)) {
            return true;
        }

        if (capability.Target?.Kind != CapabilityTargetKind.Background) {
            error = $"Property '{command.PropertyKey.CanonicalName}' does not resolve to a valid Background intensity target.";
            return false;
        }

        if (command.Value is SliderDefaultValue) {
            return true;
        }

        if (command.Value is not NormalizedIntensityValue intensity) {
            error = $"Property '{command.PropertyKey.CanonicalName}' requires an intensity value.";
            return false;
        }

        var minimum = capability.Minimum;
        var maximum = capability.Maximum;
        var step = capability.Step;
        if (minimum is null || maximum is null || step is null) {
            error = $"Property '{command.PropertyKey.CanonicalName}' has no complete intensity range.";
            return false;
        }

        var percent = intensity.Intensity.Percent;
        if (percent < minimum.Value || percent > maximum.Value) {
            error = $"Property '{command.PropertyKey.CanonicalName}' must be between {minimum.Value} and {maximum.Value}.";
            return false;
        }

        var stepOffset = percent - minimum.Value;
        if (stepOffset % step.Value != 0m) {
            error = $"Property '{command.PropertyKey.CanonicalName}' must use a {step.Value} step starting at {minimum.Value}.";
            return false;
        }

        return true;
    }

    private bool ValidateContentCommand(
        PropertyEditCommand command,
        ResolvedCapability capability,
        out string? error) {
        error = null;
        if (command.PropertyKey is ContentDefaultSeparatorKey) {
            if (command.Value is not ContentDefaultSeparatorValue separatorValue
                || string.IsNullOrWhiteSpace(command.Target?.InfoBarId)) {
                error = "The Content default separator requires a resolved InfoBar target.";
                return false;
            }

            try {
                ContentSeparatorPolicyResolver.ValidateOverride(
                    separatorValue.Override,
                    "InfoBar default separator");
            }
            catch (ArgumentException exception) {
                error = exception.Message;
                return false;
            }

            return true;
        }

        if (command.PropertyKey is not (ContentSourceKey or ContentEnabledKey)) {
            return true;
        }

        var target = capability.Target;
        if (target is null
            || target.Kind != CapabilityTargetKind.InfoBarItem
            || target.ItemKind != CapabilityItemKind.Text
            || string.IsNullOrWhiteSpace(target.InfoBarId)) {
            error = $"Property '{command.PropertyKey.CanonicalName}' does not resolve to a Text content target.";
            return false;
        }

        if (command.PropertyKey is ContentEnabledKey) {
            if (command.Value is not BoolValue
                || target.CombinationItemId is not null
                || string.IsNullOrWhiteSpace(target.ItemId)
                || target.IsOptional != true) {
                error = "Only Optional top-level Text items can be enabled or disabled.";
                return false;
            }

            return true;
        }

        if (command.Value is not ContentTextValue contentValue
            || target.DefaultContent is null) {
            error = "Content source edits require a complete TextContent value.";
            return false;
        }

        if (contentValue.Mode is { } contentMode
            && !Enum.IsDefined(contentMode)) {
            error = _localizationService.Get("Validation_ContentModeInvalid");
            return false;
        }

        if (contentValue.Mode == ContentMode.Custom
            && capability.AllowCustomTemplate == false) {
            error = _localizationService.Get("Validation_CustomContentNotAllowed");
            return false;
        }

        if (contentValue.SeparatorOverride is not null) {
            try {
                ContentSeparatorPolicyResolver.ValidateOverride(
                    contentValue.SeparatorOverride,
                    "Slot separator");
            }
            catch (ArgumentException exception) {
                error = exception.Message;
                return false;
            }
        }

        var allowedSources = capability.AllowedContentSources ?? [
            ContentSourceKind.Metadata,
            ContentSourceKind.Text,
        ];
        var allowedMetadataFields = capability.AllowedMetadataFields
            ?? MetadataFieldNames.All;
        var allowLiteralText = capability.AllowLiteralText
            ?? allowedSources.Contains(ContentSourceKind.Text);
        var allowMetadataField = capability.AllowMetadataField
            ?? allowedSources.Contains(ContentSourceKind.Metadata);
        foreach (var segment in contentValue.Content.Segments) {
            switch (segment) {
                case LiteralText when !allowedSources.Contains(ContentSourceKind.Text)
                    || !allowLiteralText:
                    error = _localizationService.Get("Validation_LiteralTextNotAllowed");
                    return false;
                case LiteralText:
                    break;
                case MetadataField metadata:
                    if (!allowedSources.Contains(ContentSourceKind.Metadata)
                        || !allowMetadataField) {
                        error = _localizationService.Get("Validation_MetadataNotAllowed");
                        return false;
                    }

                    if (!MetadataFieldNames.IsSupported(metadata.Source)
                        || !allowedMetadataFields.Contains(metadata.Source, StringComparer.Ordinal)) {
                        error = _localizationService.Format(
                            "Validation_MetadataFieldNotAllowed",
                            metadata.Source);
                        return false;
                    }

                    break;
                case null:
                    error = _localizationService.Get("Validation_ContentSegmentsNull");
                    return false;
                default:
                    error = _localizationService.Format(
                        "Validation_TextSegmentUnsupported",
                        segment.GetType().Name);
                    return false;
            }
        }

        try {
            TextContentOverrideMerger.Merge(target.DefaultContent, contentValue.Content);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException) {
            error = exception.Message;
            return false;
        }

        return true;
    }

    private bool ValidateTypographyCommand(
        PropertyEditCommand command,
        ResolvedCapability capability,
        out string? error)
    {
        error = null;
        if (command.PropertyKey is not (TypographyFontKey or TypographyFontSizeKey))
        {
            return true;
        }

        var target = capability.Target;
        if (target is null
            || target.Kind != CapabilityTargetKind.InfoBarItem
            || target.ItemKind != CapabilityItemKind.Text
            || string.IsNullOrWhiteSpace(target.InfoBarId)
            || target.DefaultFontId is null
            || target.DefaultFontSizePt is null)
        {
            error = $"Property '{command.PropertyKey.CanonicalName}' does not resolve to a complete Text typography target.";
            return false;
        }

        if (command.PropertyKey is TypographyFontKey)
        {
            if (command.Value is not FontIdValue fontValue)
            {
                error = "Typography font edits require a registered FontId value.";
                return false;
            }

            if (!_fontRegistry.AvailableResources.Any(resource =>
                    string.Equals(resource.Id, fontValue.FontId, StringComparison.Ordinal)))
            {
                error = _localizationService.Format(
                    "Validation_FontUnavailable",
                    fontValue.FontId);
                return false;
            }

            if (capability.AllowedFontIds is not null
                && !capability.AllowedFontIds.Contains(fontValue.FontId, StringComparer.Ordinal))
            {
                error = _localizationService.Format(
                    "Validation_FontNotAllowed",
                    fontValue.FontId);
                return false;
            }

            return true;
        }

        if (command.Value is not FontSizePtValue fontSizeValue)
        {
            error = "Typography size edits require a point-size value.";
            return false;
        }

        var minimum = capability.Minimum;
        var maximum = capability.Maximum;
        var step = capability.Step;
        if (minimum is null || maximum is null || step is null)
        {
            error = "Typography font size capability has no complete range.";
            return false;
        }

        if (fontSizeValue.FontSizePt < minimum.Value
            || fontSizeValue.FontSizePt > maximum.Value)
        {
            error = $"Font size must be between {minimum.Value}pt and {maximum.Value}pt.";
            return false;
        }

        var stepOffset = fontSizeValue.FontSizePt - minimum.Value;
        if (stepOffset % step.Value != 0m)
        {
            error = $"Font size must use a {step.Value}pt step starting at {minimum.Value}pt.";
            return false;
        }

        return true;
    }

    private bool ValidateTextColorCommand(
        PropertyEditCommand command,
        ResolvedCapability capability,
        out string? error)
    {
        error = null;
        if (command.PropertyKey is not TextColorKey)
        {
            return true;
        }

        var target = capability.Target;
        if (target is null
            || target.Kind != CapabilityTargetKind.InfoBarItem
            || target.ItemKind != CapabilityItemKind.Text
            || string.IsNullOrWhiteSpace(target.InfoBarId)
            || (target.CombinationItemId is null) != (target.LeafId is null))
        {
            error = "The text color property does not resolve to a complete Text target.";
            return false;
        }

        if (command.Value is not (ColorValue or ColorDefaultValue))
        {
            error = "Text color edits require an opaque ColorValue or the Template Default value.";
            return false;
        }

        if (command.Value is ColorValue colorValue
            && colorValue.Color.Alpha != byte.MaxValue)
        {
            error = _localizationService.Get("Validation_TextColorOpaque");
            return false;
        }

        return true;
    }

    private static bool TryNormalizeCommand(
        PropertyEditCommand command,
        WatermarkCapabilityTarget target,
        out PropertyEditCommand normalizedCommand,
        out string? error)
    {
        normalizedCommand = command;
        error = null;

        switch (command.PropertyKey)
        {
            case FrameColorKey frameColor:
                return TryNormalizeFrameCommand(
                    command,
                    frameColor.Side,
                    target,
                    static side => new FrameColorKey(side),
                    out normalizedCommand,
                    out error);
            case FramePercentKey framePercent:
                return TryNormalizeFrameCommand(
                    command,
                    framePercent.Side,
                    target,
                    static side => new FramePercentKey(side),
                    out normalizedCommand,
                    out error);
            default:
                return true;
        }
    }

    private static bool TryNormalizeFrameCommand(
        PropertyEditCommand command,
        CanvasSide? requestedSide,
        WatermarkCapabilityTarget target,
        Func<CanvasSide, WatermarkPropertyKey> keyFactory,
        out PropertyEditCommand normalizedCommand,
        out string? error)
    {
        normalizedCommand = command;
        error = null;
        if (target.Kind != CapabilityTargetKind.FrameSide || target.Side is null)
        {
            error = $"Property '{command.PropertyKey.CanonicalName}' does not resolve to a frame side.";
            return false;
        }

        var targetSide = target.Side.Value;
        if (requestedSide is { } explicitSide && explicitSide != targetSide)
        {
            error = $"Property '{command.PropertyKey.CanonicalName}' resolved to an inconsistent frame target.";
            return false;
        }

        if (requestedSide is null)
        {
            normalizedCommand = new PropertyEditCommand(
                keyFactory(targetSide),
                command.Value);
        }

        return true;
    }

    private static bool IsCandidateValidationFailure(Exception exception)
    {
        return exception is ArgumentException
            or InvalidOperationException
            or NotSupportedException
            or OverflowException;
    }
}
