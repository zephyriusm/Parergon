using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.Images;

namespace Parergon.App.Services.Templates.Capabilities;

/// <summary>
/// Intersects template declarations with engine support, actual template
/// targets, and the currently supported RuntimeTemplateOverrides surface.
/// </summary>
public sealed class CapabilityResolver {
    private readonly WatermarkPropertySupportRegistry _supportRegistry;
    private readonly BuiltInTemplateDefaults _defaults;

    private static readonly IReadOnlyList<CanvasSide> AllCanvasSides =
        Array.AsReadOnly([
            CanvasSide.Top,
            CanvasSide.Right,
            CanvasSide.Bottom,
            CanvasSide.Left,
        ]);

    private static readonly IReadOnlyList<BackgroundMode> AllBackgroundModes =
        Array.AsReadOnly([
            BackgroundMode.White,
            BackgroundMode.Blurry,
            BackgroundMode.Black,
        ]);

    public CapabilityResolver()
        : this(new WatermarkPropertySupportRegistry(), BuiltInTemplateDefaults.Standard) {
    }

    public CapabilityResolver(WatermarkPropertySupportRegistry supportRegistry) {
        _supportRegistry = supportRegistry
            ?? throw new ArgumentNullException(nameof(supportRegistry));
        _defaults = BuiltInTemplateDefaults.Standard;
    }

    public CapabilityResolver(
        WatermarkPropertySupportRegistry supportRegistry,
        BuiltInTemplateDefaults defaults) {
        _supportRegistry = supportRegistry
            ?? throw new ArgumentNullException(nameof(supportRegistry));
        _defaults = defaults ?? throw new ArgumentNullException(nameof(defaults));
    }

    public ResolvedCapabilitySet Resolve(
        WatermarkTemplate template,
        IReadOnlyList<CapabilityDefinition> definitions) {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(definitions);

        var resolved = new List<ResolvedCapability>(definitions.Count);
        var errors = new List<CapabilityValidationError>();
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < definitions.Count; index++) {
            var propertyPath = $"$.properties[{index}]";
            var definition = definitions[index];
            if (definition is null || definition.PropertyKey is null) {
                errors.Add(new CapabilityValidationError(
                    propertyPath,
                    "Capability definition must contain a property key."));
                continue;
            }

            var propertyKey = definition.PropertyKey;
            var duplicateIdentity = BuildDuplicateIdentity(propertyKey, definition);
            if (!seenKeys.Add(duplicateIdentity)) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.key",
                    $"Duplicate capability property key/identity '{duplicateIdentity}'.",
                    propertyKey.CanonicalName));
                continue;
            }

            if (!Enum.IsDefined(definition.Mode)) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.mode",
                    $"Unsupported capability mode value '{definition.Mode}'.",
                    propertyKey.CanonicalName));
                continue;
            }

            if (!_supportRegistry.TryGetSupport(propertyKey, out var support)) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.key",
                    $"Unknown capability property key: {propertyKey.CanonicalName}",
                    propertyKey.CanonicalName));
                continue;
            }

            var targetResolution = ResolveTarget(template, definition, propertyKey);
            var allowedValues = ResolveAllowedValues(
                definition,
                propertyKey,
                propertyPath,
                errors);
            var allowedOverlayAnchors = ResolveAllowedOverlayAnchors(
                definition,
                propertyKey,
                propertyPath,
                errors);
            var allowedBackgroundModes = ResolveAllowedBackgroundModes(
                definition,
                propertyKey,
                propertyPath,
                errors);
            var contentOptions = ResolveContentOptions(
                definition,
                propertyKey,
                targetResolution.Target,
                propertyPath,
                errors);
            var contentFlags = ResolveContentFlags(
                definition,
                propertyKey,
                targetResolution.Target,
                contentOptions.AllowedSources,
                propertyPath,
                errors);
            var allowedFontIds = ResolveAllowedFontIds(
                definition,
                propertyKey,
                propertyPath,
                errors);
            var percentageRange = ResolvePercentageRange(
                definition,
                propertyKey,
                targetResolution.Target,
                support,
                propertyPath,
                errors);
            var logoOptions = ResolveLogoOptions(
                definition,
                propertyKey,
                targetResolution.Target,
                propertyPath,
                errors);

            if (propertyKey is InfoBarPositionKey
                && targetResolution.Target?.Side is { } currentSide
                && allowedValues is not null
                && !allowedValues.Contains(currentSide)) {
                errors.Add(new CapabilityValidationError(
                    propertyPath,
                    $"Current InfoBar position '{currentSide}' is not included in allowedValues.",
                    propertyKey.CanonicalName));
            }

            if (propertyKey is OverlayPositionKey
                && targetResolution.Target?.DefaultOverlayAnchor is { } currentAnchor
                && allowedOverlayAnchors is not null
                && !allowedOverlayAnchors.Contains(currentAnchor)) {
                errors.Add(new CapabilityValidationError(
                    propertyPath,
                    $"Current overlay position '{currentAnchor}' is not included in allowedValues.",
                    propertyKey.CanonicalName));
            }

            if (propertyKey is BackgroundModeKey
                && targetResolution.Target?.DefaultBackgroundMode is { } currentMode
                && allowedBackgroundModes is not null
                && !allowedBackgroundModes.Contains(currentMode)) {
                errors.Add(new CapabilityValidationError(
                    propertyPath,
                    $"Current Background mode '{currentMode}' is not included in allowedValues.",
                    propertyKey.CanonicalName));
            }

            if (definition.Mode == CapabilityMode.Hidden) {
                resolved.Add(new ResolvedCapability {
                    PropertyKey = propertyKey,
                    Mode = definition.Mode,
                    DisplayName = definition.DisplayName,
                    Editable = definition.Editable ?? definition.Mode == CapabilityMode.Editable,
                    Target = targetResolution.Target,
                    AllowedValues = allowedValues,
                    AllowedOverlayAnchors = allowedOverlayAnchors,
                    AllowedBackgroundModes = allowedBackgroundModes,
                    TargetInfoBarId = definition.TargetInfoBarId,
                    TargetItemId = definition.TargetItemId,
                    TargetCombinationItemId = definition.TargetCombinationItemId,
                    TargetLeafId = definition.TargetLeafId,
                     AllowedContentSources = contentOptions.AllowedSources,
                     AllowedMetadataFields = contentOptions.AllowedMetadataFields,
                     AllowedFontIds = allowedFontIds,
                    AllowDisable = contentFlags.AllowDisable,
                    AllowMetadataField = contentFlags.AllowMetadataField,
                    AllowLiteralText = contentFlags.AllowLiteralText,
                    AllowPreset = contentFlags.AllowPreset,
                    AllowCustomTemplate = contentFlags.AllowCustomTemplate,
                    Minimum = percentageRange.Minimum,
                    Maximum = percentageRange.Maximum,
                    Step = percentageRange.Step,
                    AllowAuto = logoOptions.AllowAuto,
                    AllowNone = logoOptions.AllowNone,
                });
                continue;
            }

            var errorCount = errors.Count;
            if (targetResolution.Target is null) {
                errors.Add(new CapabilityValidationError(
                    propertyPath,
                    targetResolution.ErrorMessage
                        ?? $"Property '{propertyKey.CanonicalName}' does not target an existing template property.",
                    propertyKey.CanonicalName));
            }

            if (!support.EngineSupported) {
                errors.Add(new CapabilityValidationError(
                    propertyPath,
                    $"Property '{propertyKey.CanonicalName}' is not supported by the current engine.",
                    propertyKey.CanonicalName));
            }

            if (definition.Mode == CapabilityMode.Editable
                && !support.RuntimeOverrideSupported) {
                errors.Add(new CapabilityValidationError(
                    propertyPath,
                    $"Property '{propertyKey.CanonicalName}' is not supported by RuntimeTemplateOverrides.",
                    propertyKey.CanonicalName));
            }

            if (errors.Count == errorCount) {
                resolved.Add(new ResolvedCapability {
                    PropertyKey = propertyKey,
                    Mode = definition.Mode,
                    DisplayName = definition.DisplayName,
                    Editable = definition.Editable ?? definition.Mode == CapabilityMode.Editable,
                    Target = targetResolution.Target,
                    AllowedValues = allowedValues,
                    AllowedOverlayAnchors = allowedOverlayAnchors,
                    AllowedBackgroundModes = allowedBackgroundModes,
                    TargetInfoBarId = definition.TargetInfoBarId,
                    TargetItemId = definition.TargetItemId,
                    TargetCombinationItemId = definition.TargetCombinationItemId,
                    TargetLeafId = definition.TargetLeafId,
                     AllowedContentSources = contentOptions.AllowedSources,
                     AllowedMetadataFields = contentOptions.AllowedMetadataFields,
                     AllowedFontIds = allowedFontIds,
                    AllowDisable = contentFlags.AllowDisable,
                    AllowMetadataField = contentFlags.AllowMetadataField,
                    AllowLiteralText = contentFlags.AllowLiteralText,
                    AllowPreset = contentFlags.AllowPreset,
                    AllowCustomTemplate = contentFlags.AllowCustomTemplate,
                    Minimum = percentageRange.Minimum,
                    Maximum = percentageRange.Maximum,
                    Step = percentageRange.Step,
                    AllowAuto = logoOptions.AllowAuto,
                    AllowNone = logoOptions.AllowNone,
                });
            }
        }

        if (errors.Count != 0) {
            throw new CapabilityResolutionException(template.Id, errors);
        }

        return new ResolvedCapabilitySet(resolved);
    }

    private static IReadOnlyList<CanvasSide>? ResolveAllowedValues(
        CapabilityDefinition definition,
        WatermarkPropertyKey propertyKey,
        string propertyPath,
        ICollection<CapabilityValidationError> errors) {
        if (propertyKey is not InfoBarPositionKey) {
            if (definition.AllowedValues is not null) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.allowedValues",
                    $"Capability property '{propertyKey.CanonicalName}' does not support allowedValues.",
                    propertyKey.CanonicalName));
            }

            return null;
        }

        if (definition.AllowedValues is null) {
            return AllCanvasSides;
        }

        if (definition.AllowedValues.Count == 0) {
            errors.Add(new CapabilityValidationError(
                $"{propertyPath}.allowedValues",
                "Editable InfoBar position requires at least one allowed value.",
                propertyKey.CanonicalName));
            return Array.Empty<CanvasSide>();
        }

        var values = new List<CanvasSide>(definition.AllowedValues.Count);
        var seen = new HashSet<CanvasSide>();
        foreach (var value in definition.AllowedValues) {
            if (!Enum.IsDefined(value)) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.allowedValues",
                    $"Unknown InfoBar position: {value}.",
                    propertyKey.CanonicalName));
                continue;
            }

            if (!seen.Add(value)) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.allowedValues",
                    $"Duplicate InfoBar position: {value}.",
                    propertyKey.CanonicalName));
                continue;
            }

            values.Add(value);
        }

        return Array.AsReadOnly(values.ToArray());
    }

    private static IReadOnlyList<OverlayAnchor>? ResolveAllowedOverlayAnchors(
        CapabilityDefinition definition,
        WatermarkPropertyKey propertyKey,
        string propertyPath,
        ICollection<CapabilityValidationError> errors) {
        if (propertyKey is not OverlayPositionKey) {
            if (definition.AllowedOverlayAnchors is not null) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.allowedValues",
                    $"Capability property '{propertyKey.CanonicalName}' does not support overlay position allowedValues.",
                    propertyKey.CanonicalName));
            }
            return null;
        }

        if (definition.AllowedOverlayAnchors is null) {
            return Array.AsReadOnly(Enum.GetValues<OverlayAnchor>());
        }

        if (definition.AllowedOverlayAnchors.Count == 0) {
            errors.Add(new CapabilityValidationError(
                $"{propertyPath}.allowedValues",
                "Editable overlay position requires at least one allowed value.",
                propertyKey.CanonicalName));
        }

        var values = new List<OverlayAnchor>(definition.AllowedOverlayAnchors.Count);
        var seen = new HashSet<OverlayAnchor>();
        foreach (var anchor in definition.AllowedOverlayAnchors) {
            if (!Enum.IsDefined(anchor) || !seen.Add(anchor)) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.allowedValues",
                    $"Unsupported or duplicate overlay position: {anchor}.",
                    propertyKey.CanonicalName));
                continue;
            }
            values.Add(anchor);
        }

        return Array.AsReadOnly(values.ToArray());
    }

    private static IReadOnlyList<BackgroundMode>? ResolveAllowedBackgroundModes(
        CapabilityDefinition definition,
        WatermarkPropertyKey propertyKey,
        string propertyPath,
        ICollection<CapabilityValidationError> errors) {
        if (propertyKey is not BackgroundModeKey) {
            if (definition.AllowedBackgroundModes is not null) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.allowedValues",
                    $"Capability property '{propertyKey.CanonicalName}' does not support Background mode allowedValues.",
                    propertyKey.CanonicalName));
            }

            return null;
        }

        if (definition.AllowedBackgroundModes is null) {
            return AllBackgroundModes;
        }

        if (definition.AllowedBackgroundModes.Count == 0) {
            errors.Add(new CapabilityValidationError(
                $"{propertyPath}.allowedValues",
                "Editable Background mode requires at least one allowed value.",
                propertyKey.CanonicalName));
            return Array.Empty<BackgroundMode>();
        }

        var values = new List<BackgroundMode>(definition.AllowedBackgroundModes.Count);
        var seen = new HashSet<BackgroundMode>();
        foreach (var value in definition.AllowedBackgroundModes) {
            if (!Enum.IsDefined(value)) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.allowedValues",
                    $"Unknown Background mode: {value}.",
                    propertyKey.CanonicalName));
                continue;
            }

            if (!seen.Add(value)) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.allowedValues",
                    $"Duplicate Background mode: {value}.",
                    propertyKey.CanonicalName));
                continue;
            }

            values.Add(value);
        }

        return Array.AsReadOnly(values.ToArray());
    }

    private static (IReadOnlyList<ContentSourceKind>? AllowedSources,
        IReadOnlyList<string>? AllowedMetadataFields) ResolveContentOptions(
        CapabilityDefinition definition,
        WatermarkPropertyKey propertyKey,
        WatermarkCapabilityTarget? target,
        string propertyPath,
        ICollection<CapabilityValidationError> errors) {
        var isContentProperty = propertyKey is ContentSourceKey or ContentEnabledKey;
        var isTextStyleProperty = propertyKey is TypographyFontKey
            or TypographyFontSizeKey
            or TextColorKey;
        if (!isContentProperty && !isTextStyleProperty) {
            if (definition.TargetItemId is not null
                || definition.TargetCombinationItemId is not null
                || definition.TargetLeafId is not null
                || definition.AllowedContentSources is not null
                || definition.AllowedMetadataFields is not null) {
                errors.Add(new CapabilityValidationError(
                    propertyPath,
                    $"Capability property '{propertyKey.CanonicalName}' does not support Content target fields.",
                    propertyKey.CanonicalName));
            }

            return (null, null);
        }

        if (isTextStyleProperty) {
            if (definition.AllowedContentSources is not null
                || definition.AllowedMetadataFields is not null) {
                errors.Add(new CapabilityValidationError(
                    propertyPath,
                    $"Text style property '{propertyKey.CanonicalName}' does not support content source restrictions.",
                    propertyKey.CanonicalName));
            }

            return (null, null);
        }

        if (propertyKey is ContentEnabledKey) {
            if (definition.AllowedContentSources is not null
                || definition.AllowedMetadataFields is not null) {
                errors.Add(new CapabilityValidationError(
                    propertyPath,
                    "content.enabled does not support allowedSources or allowedMetadataFields.",
                    propertyKey.CanonicalName));
            }

            if (target is null
                || target.CombinationItemId is not null
                || string.IsNullOrWhiteSpace(target.ItemId)
                || target.IsOptional != true) {
                errors.Add(new CapabilityValidationError(
                    propertyPath,
                    "content.enabled must target an Optional top-level Text item.",
                    propertyKey.CanonicalName));
            }

            return (null, null);
        }

        if (target?.DefaultContent is null) {
            return (null, null);
        }

        var allowedSources = definition.AllowedContentSources ?? [
            ContentSourceKind.Metadata,
            ContentSourceKind.Text,
        ];
        var allowedMetadataFields = definition.AllowedMetadataFields ?? MetadataFieldNames.All;
        var sourceSet = new HashSet<ContentSourceKind>();
        foreach (var source in allowedSources) {
            if (!Enum.IsDefined(source) || !sourceSet.Add(source)) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.allowedSources",
                    $"Content source '{source}' is invalid or duplicated.",
                    propertyKey.CanonicalName));
            }
        }

        var metadataSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var metadataField in allowedMetadataFields) {
            if (string.IsNullOrWhiteSpace(metadataField)
                || !MetadataFieldNames.IsSupported(metadataField)
                || !metadataSet.Add(metadataField)) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.allowedMetadataFields",
                    $"Metadata field '{metadataField}' is invalid or duplicated.",
                    propertyKey.CanonicalName));
            }
        }

        foreach (var segment in target.DefaultContent.Segments) {
            switch (segment) {
                case LiteralText when !sourceSet.Contains(ContentSourceKind.Text):
                    errors.Add(new CapabilityValidationError(
                        propertyPath,
                        "The capability does not allow the template's literal content source.",
                        propertyKey.CanonicalName));
                    break;
                case MetadataField metadata when !sourceSet.Contains(ContentSourceKind.Metadata):
                    errors.Add(new CapabilityValidationError(
                        propertyPath,
                        "The capability does not allow the template's metadata content source.",
                        propertyKey.CanonicalName));
                    break;
                case MetadataField metadata when !metadataSet.Contains(metadata.Source):
                    errors.Add(new CapabilityValidationError(
                        propertyPath,
                        $"Metadata field '{metadata.Source}' is not included in allowedMetadataFields.",
                        propertyKey.CanonicalName));
                    break;
            }
        }

        return (
            Array.AsReadOnly(allowedSources.Distinct().ToArray()),
            Array.AsReadOnly(allowedMetadataFields.Distinct(StringComparer.Ordinal).ToArray()));
    }

    private static IReadOnlyList<string>? ResolveAllowedFontIds(
        CapabilityDefinition definition,
        WatermarkPropertyKey propertyKey,
        string propertyPath,
        ICollection<CapabilityValidationError> errors) {
        if (propertyKey is not TypographyFontKey) {
            if (definition.AllowedFontIds is not null) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.allowedFontIds",
                    $"Capability property '{propertyKey.CanonicalName}' does not support allowedFontIds.",
                    propertyKey.CanonicalName));
            }

            return null;
        }

        if (definition.AllowedFontIds is null) {
            return null;
        }

        var values = new List<string>(definition.AllowedFontIds.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fontId in definition.AllowedFontIds) {
            if (string.IsNullOrWhiteSpace(fontId) || !seen.Add(fontId)) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.allowedFontIds",
                    $"Font id '{fontId}' is blank or duplicated.",
                    propertyKey.CanonicalName));
                continue;
            }

            values.Add(fontId);
        }

        if (values.Count == 0) {
            errors.Add(new CapabilityValidationError(
                $"{propertyPath}.allowedFontIds",
                "Typography font capability requires at least one allowed font id.",
                propertyKey.CanonicalName));
        }

        return Array.AsReadOnly(values.ToArray());
    }

    private static (
        bool AllowDisable,
        bool AllowMetadataField,
        bool AllowLiteralText,
        bool AllowPreset,
        bool AllowCustomTemplate) ResolveContentFlags(
        CapabilityDefinition definition,
        WatermarkPropertyKey propertyKey,
        WatermarkCapabilityTarget? target,
        IReadOnlyList<ContentSourceKind>? allowedSources,
        string propertyPath,
        ICollection<CapabilityValidationError> errors) {
        var isContentSource = propertyKey is ContentSourceKey;
        var hasFlags = definition.AllowDisable is not null
            || definition.AllowMetadataField is not null
            || definition.AllowLiteralText is not null
            || definition.AllowPreset is not null
            || definition.AllowCustomTemplate is not null;
        if (!isContentSource) {
            if (hasFlags || definition.Editable is not null) {
                errors.Add(new CapabilityValidationError(
                    propertyPath,
                    $"Content editing flags are only supported by content.source, not '{propertyKey.CanonicalName}'.",
                    propertyKey.CanonicalName));
            }

            return (false, false, false, false, false);
        }

        var allowMetadataField = definition.AllowMetadataField
            ?? allowedSources?.Contains(ContentSourceKind.Metadata) == true;
        var allowLiteralText = definition.AllowLiteralText
            ?? allowedSources?.Contains(ContentSourceKind.Text) == true;
        if (allowMetadataField
            && allowedSources?.Contains(ContentSourceKind.Metadata) != true) {
            errors.Add(new CapabilityValidationError(
                $"{propertyPath}.allowMetadataField",
                "allowMetadataField requires metadata in allowedSources.",
                propertyKey.CanonicalName));
        }

        if (allowLiteralText
            && allowedSources?.Contains(ContentSourceKind.Text) != true) {
            errors.Add(new CapabilityValidationError(
                $"{propertyPath}.allowLiteralText",
                "allowLiteralText requires text in allowedSources.",
                propertyKey.CanonicalName));
        }

        if (definition.AllowDisable == true && target?.IsOptional != true) {
            errors.Add(new CapabilityValidationError(
                $"{propertyPath}.allowDisable",
                "Only Optional content targets can allow disable.",
                propertyKey.CanonicalName));
        }

        return (
            definition.AllowDisable ?? false,
            allowMetadataField,
            allowLiteralText,
            definition.AllowPreset ?? false,
            definition.AllowCustomTemplate ?? false);
    }

    private static (decimal? Minimum, decimal? Maximum, decimal? Step) ResolvePercentageRange(
        CapabilityDefinition definition,
        WatermarkPropertyKey propertyKey,
        WatermarkCapabilityTarget? target,
        WatermarkPropertySupport support,
        string propertyPath,
        ICollection<CapabilityValidationError> errors) {
        var isPercentageProperty = propertyKey is InfoBarSizeKey or SidebarWidthKey;
        var isIntensityProperty = propertyKey is BackgroundBlurKey or BackgroundShadowKey;
        var isFontSizeProperty = propertyKey is TypographyFontSizeKey;
        if (!isPercentageProperty && !isIntensityProperty && !isFontSizeProperty) {
            var isTargetedTextProperty = propertyKey is ContentSourceKey
                or ContentEnabledKey
                or TypographyFontKey
                or TypographyFontSizeKey
                or TextColorKey;
            if (!isTargetedTextProperty && propertyKey is not OverlayPositionKey
                && definition.TargetInfoBarId is not null) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.targetInfoBarId",
                    $"Capability property '{propertyKey.CanonicalName}' does not support targetInfoBarId.",
                    propertyKey.CanonicalName));
            }

            if (definition.Minimum is not null
                || definition.Maximum is not null
                || definition.Step is not null) {
                errors.Add(new CapabilityValidationError(
                    propertyPath,
                    $"Capability property '{propertyKey.CanonicalName}' does not support numeric ranges.",
                    propertyKey.CanonicalName));
            }

            return (null, null, null);
        }

        if (propertyKey is SidebarWidthKey
            && definition.Mode != CapabilityMode.Hidden
            && definition.TargetInfoBarId is not null) {
            errors.Add(new CapabilityValidationError(
                $"{propertyPath}.targetInfoBarId",
                "Sidebar size controls the frame border group and does not support targetInfoBarId.",
                propertyKey.CanonicalName));
        }

        var safeMinimum = isFontSizeProperty
            ? support.SafeFontSizeMinimum
            : isIntensityProperty
                ? support.SafeIntensityMinimum
                : support.SafePercentageMinimum;
        var safeMaximum = isFontSizeProperty
            ? support.SafeFontSizeMaximum
            : isIntensityProperty
                ? support.SafeIntensityMaximum
                : support.SafePercentageMaximum;
        if (safeMinimum is null || safeMaximum is null) {
            throw new InvalidOperationException(
                $"Numeric property '{propertyKey.CanonicalName}' has no application range.");
        }

        var minimum = definition.Minimum ?? safeMinimum;
        var maximum = definition.Maximum ?? safeMaximum;
        var step = definition.Step
            ?? (isFontSizeProperty
                ? support.DefaultFontSizeStep
                : isIntensityProperty
                    ? support.DefaultIntensityStep
                    : support.DefaultPercentageStep)
            ?? 1m;

        if (minimum >= maximum) {
            errors.Add(new CapabilityValidationError(
                $"{propertyPath}.minimum",
                isFontSizeProperty
                    ? "Font size minimum must be less than maximum."
                    : isIntensityProperty
                        ? "Intensity minimum must be less than maximum."
                        : "Percentage minimum must be less than maximum.",
                propertyKey.CanonicalName));
        }

        if (step <= 0) {
            errors.Add(new CapabilityValidationError(
                $"{propertyPath}.step",
                isFontSizeProperty
                    ? "Font size step must be greater than zero."
                    : isIntensityProperty
                        ? "Intensity step must be greater than zero."
                        : "Percentage step must be greater than zero.",
                propertyKey.CanonicalName));
        }

        if (minimum < safeMinimum || maximum > safeMaximum) {
            errors.Add(new CapabilityValidationError(
                propertyPath,
                isFontSizeProperty
                    ? $"Font size range {minimum}-{maximum}pt exceeds the application safe range {safeMinimum}-{safeMaximum}pt."
                    : isIntensityProperty
                        ? $"Intensity range {minimum}-{maximum} exceeds the application safe range {safeMinimum}-{safeMaximum}."
                        : $"Percentage range {minimum}-{maximum}% exceeds the application safe range {safeMinimum}-{safeMaximum}%.",
                propertyKey.CanonicalName));
        }

        var defaultValue = isFontSizeProperty
            ? target?.DefaultFontSizePt
            : isIntensityProperty
                ? propertyKey is BackgroundBlurKey
                    ? target?.DefaultBlurIntensity?.Percent
                    : target?.DefaultShadowIntensity?.Percent
                : target?.DefaultPercent;
        if (defaultValue is { } defaultNumericValue
            && (defaultNumericValue < minimum || defaultNumericValue > maximum)) {
            errors.Add(new CapabilityValidationError(
                propertyPath,
                isFontSizeProperty
                    ? $"Template default font size {defaultNumericValue}pt is outside the declared range {minimum}-{maximum}pt."
                    : isIntensityProperty
                        ? $"Template default intensity {defaultNumericValue} is outside the declared range {minimum}-{maximum}."
                        : $"Template default percentage {defaultNumericValue}% is outside the declared range {minimum}-{maximum}%.",
                propertyKey.CanonicalName));
        }

        return (minimum, maximum, step);
    }

    private static (bool AllowAuto, bool AllowNone) ResolveLogoOptions(
        CapabilityDefinition definition,
        WatermarkPropertyKey propertyKey,
        WatermarkCapabilityTarget? target,
        string propertyPath,
        ICollection<CapabilityValidationError> errors) {
        if (propertyKey is not LogoSourceKey logoKey) {
            if (definition.AllowAuto is not null) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.allowAuto",
                    $"Capability property '{propertyKey.CanonicalName}' does not support allowAuto.",
                    propertyKey.CanonicalName));
            }

            if (definition.AllowNone is not null) {
                errors.Add(new CapabilityValidationError(
                    $"{propertyPath}.allowNone",
                    $"Capability property '{propertyKey.CanonicalName}' does not support allowNone.",
                    propertyKey.CanonicalName));
            }

            return (false, false);
        }

        if (!logoKey.LogoSlot.IsSupported) {
            errors.Add(new CapabilityValidationError(
                $"{propertyPath}.key",
                $"Logo slot {logoKey.Slot} is unsupported. Only Logo slots 1 and 2 are available.",
                propertyKey.CanonicalName));
        }

        var allowAuto = definition.AllowAuto ?? false;
        var allowNone = definition.AllowNone ?? false;
        // Editable primary slots keep Auto usable, including older saved capability snapshots.
        if (definition.Mode == CapabilityMode.Editable && target?.DefaultLogoSource is AutoLogoSource) {
            allowAuto = true;
        }
        if (allowAuto && logoKey.Slot != 1) {
            errors.Add(new CapabilityValidationError(
                $"{propertyPath}.allowAuto",
                $"Logo slot {logoKey.Slot} does not support Auto source.",
                propertyKey.CanonicalName));
        }

        if (definition.Mode == CapabilityMode.Editable
            && target?.DefaultLogoSource is NoneLogoSource
            && !allowNone) {
            errors.Add(new CapabilityValidationError(
                $"{propertyPath}.allowNone",
                $"Logo slot {logoKey.Slot} defaults to None and must allow None.",
                propertyKey.CanonicalName));
        }

        return (allowAuto, allowNone);
    }

    private TargetResolution ResolveTarget(
        WatermarkTemplate template,
        CapabilityDefinition definition,
        WatermarkPropertyKey propertyKey) {
        return propertyKey switch {
            OverlayPositionKey => ResolveOverlayPlacement(template, definition, propertyKey),
            InfoBarPositionKey => ResolveInfoBarPlacement(template, definition, propertyKey),
            InfoBarSizeKey => ResolveInfoBarPlacement(template, definition, propertyKey),
            SidebarWidthKey => ResolveFrameBorderGroup(template, propertyKey),
            LogoSourceKey logoSource => ResolveLogoSource(template, logoSource),
            FramePercentKey framePercent => ResolveFrameSide(
                template,
                framePercent.Side,
                static side => side.Type != FrameSideType.None,
                propertyKey),
            FrameColorKey frameColor => ResolveFrameSide(
                template,
                frameColor.Side,
                static side => side.Type == FrameSideType.Border,
                propertyKey),
            BackgroundModeKey or BackgroundBlurKey or BackgroundShadowKey =>
                ResolveBackground(template, propertyKey),
            ContentSourceKey or ContentEnabledKey or TypographyFontKey or TypographyFontSizeKey or TextColorKey =>
                ResolveContentTarget(template, definition, propertyKey),
            _ => TargetResolution.Missing(propertyKey),
        };
    }

    private static TargetResolution ResolveContentTarget(
        WatermarkTemplate template,
        CapabilityDefinition definition,
        WatermarkPropertyKey propertyKey) {
        if (string.IsNullOrWhiteSpace(definition.TargetInfoBarId)) {
            return TargetResolution.Missing(
                propertyKey,
                "Content capability requires targetInfoBarId.");
        }

        var infoBar = template.InfoBars.FirstOrDefault(infoBar =>
            string.Equals(infoBar.Id, definition.TargetInfoBarId, StringComparison.Ordinal));
        if (infoBar is null) {
            return TargetResolution.Missing(
                propertyKey,
                $"Content capability references unknown InfoBar '{definition.TargetInfoBarId}'.");
        }

        var hasItemTarget = !string.IsNullOrWhiteSpace(definition.TargetItemId);
        var hasLeafTarget = !string.IsNullOrWhiteSpace(definition.TargetCombinationItemId)
            || !string.IsNullOrWhiteSpace(definition.TargetLeafId);
        if (hasItemTarget == hasLeafTarget
            || (hasItemTarget && (definition.TargetCombinationItemId is not null
                || definition.TargetLeafId is not null))) {
            return TargetResolution.Missing(
                propertyKey,
                "Content capability must target either targetItemId or targetCombinationItemId plus targetLeafId.");
        }

        if (hasItemTarget) {
            var item = infoBar.Items.FirstOrDefault(item =>
                string.Equals(item.Id, definition.TargetItemId, StringComparison.Ordinal));
            if (item is not TextInfoBarItem text) {
                return TargetResolution.Missing(
                    propertyKey,
                    $"Content capability target item '{definition.TargetItemId}' is not a Text item.");
            }

            return new TargetResolution(new WatermarkCapabilityTarget {
                Kind = CapabilityTargetKind.InfoBarItem,
                InfoBarId = infoBar.Id,
                ItemId = text.Id,
                ItemKind = CapabilityItemKind.Text,
                DefaultContent = TextContentUtilities.Clone(text.Content),
                DefaultActive = text.Active,
                IsOptional = text.Optional,
                DefaultFontId = TemplateFontIdResolver.Resolve(text.Font.FontId, infoBar.DefaultFontId),
                DefaultItalic = text.Font.Italic,
                DefaultBold = text.Font.Bold,
                DefaultFontSizePt = text.Font.FontSizePt,
                DefaultTextColor = text.Font.Color,
                DefaultAutoForeground = infoBar.AutoForeground && text.Font.Color is null,
            }, null);
        }

        if (string.IsNullOrWhiteSpace(definition.TargetCombinationItemId)
            || string.IsNullOrWhiteSpace(definition.TargetLeafId)) {
            return TargetResolution.Missing(
                propertyKey,
                "Combination content capability requires both targetCombinationItemId and targetLeafId.");
        }

        var combination = infoBar.Items.FirstOrDefault(item =>
            string.Equals(item.Id, definition.TargetCombinationItemId, StringComparison.Ordinal));
        var leaf = (combination as CombinationInfoBarItem)?.Items.FirstOrDefault(item =>
            string.Equals(item.Id, definition.TargetLeafId, StringComparison.Ordinal));
        if (leaf is not CombinationTextInfoBarItem textLeaf) {
            return TargetResolution.Missing(
                propertyKey,
                $"Content capability target leaf '{definition.TargetLeafId}' is not a Text leaf.");
        }

        return new TargetResolution(new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBarItem,
            InfoBarId = infoBar.Id,
            CombinationItemId = definition.TargetCombinationItemId,
            LeafId = textLeaf.Id,
            ItemKind = CapabilityItemKind.Text,
            DefaultContent = TextContentUtilities.Clone(textLeaf.Content),
            DefaultFontId = TemplateFontIdResolver.Resolve(textLeaf.Font.FontId, infoBar.DefaultFontId),
            DefaultItalic = textLeaf.Font.Italic,
            DefaultBold = textLeaf.Font.Bold,
            DefaultFontSizePt = textLeaf.Font.FontSizePt,
            DefaultTextColor = textLeaf.Font.Color,
            DefaultAutoForeground = infoBar.AutoForeground && textLeaf.Font.Color is null,
        }, null);
    }

    private TargetResolution ResolveBackground(
        WatermarkTemplate template,
        WatermarkPropertyKey propertyKey) {
        ArgumentNullException.ThrowIfNull(template);

        var defaults = _defaults.Background;
        var templateBackground = template.Background;
        var mode = templateBackground?.Mode ?? defaults.Mode;
        if (!Enum.IsDefined(mode)) {
            return TargetResolution.Missing(
                propertyKey,
                "The template Background mode is invalid.");
        }

        NormalizedIntensity blur;
        try {
            blur = templateBackground is null
                ? defaults.Blur
                : NormalizedIntensity.FromPercent(templateBackground.Blur);
        }
        catch (ArgumentOutOfRangeException) {
            return TargetResolution.Missing(
                propertyKey,
                "The template Background blur must be between 0 and 100.");
        }

        return new TargetResolution(new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.Background,
            DefaultBackgroundMode = mode,
            DefaultBlurIntensity = blur,
            DefaultShadowIntensity = defaults.Shadow,
        }, null);
    }

    private static TargetResolution ResolveOverlayPlacement(
        WatermarkTemplate template,
        CapabilityDefinition definition,
        WatermarkPropertyKey propertyKey) {
        var placements = template.Overlays
            .Where(overlay => overlay.ContentLayout == OverlayContentLayout.ParameterLines
                && (definition.TargetInfoBarId is null || string.Equals(
                    overlay.InfoBarId, definition.TargetInfoBarId, StringComparison.Ordinal)))
            .Select(overlay => new WatermarkCapabilityTarget {
                Kind = CapabilityTargetKind.InfoBarPlacement,
                InfoBarId = overlay.InfoBarId,
                OverlayId = overlay.Id,
                DefaultOverlayAnchor = overlay.Anchor,
            }).ToList();

        return SelectSingleTarget(
            placements,
            propertyKey,
            "The template does not contain a parameter-lines overlay placement.",
            "The property key resolves to multiple parameter-lines overlay placements.");
    }

    private static TargetResolution ResolveInfoBarPlacement(
        WatermarkTemplate template,
        CapabilityDefinition definition,
        WatermarkPropertyKey propertyKey) {
        var placements = new List<WatermarkCapabilityTarget>();
        foreach (var (side, frameSide) in EnumerateFrameSides(template.Frame)) {
            if (frameSide.Type == FrameSideType.InfoBar
                && !string.IsNullOrWhiteSpace(frameSide.InfoBarId)) {
                placements.Add(new WatermarkCapabilityTarget {
                    Kind = CapabilityTargetKind.InfoBarPlacement,
                    Side = side,
                    InfoBarId = frameSide.InfoBarId,
                    DefaultPercent = frameSide.Percent,
                });
            }
        }

        if (propertyKey is not (InfoBarPositionKey or InfoBarSizeKey)) {
            foreach (var overlay in template.Overlays) {
                if (!string.IsNullOrWhiteSpace(overlay.InfoBarId)) {
                    placements.Add(new WatermarkCapabilityTarget {
                        Kind = CapabilityTargetKind.InfoBarPlacement,
                        InfoBarId = overlay.InfoBarId,
                    });
                }
            }
        }

        if (propertyKey is InfoBarSizeKey
            && !string.IsNullOrWhiteSpace(definition.TargetInfoBarId)) {
            placements = placements
                .Where(placement => string.Equals(
                    placement.InfoBarId,
                    definition.TargetInfoBarId,
                    StringComparison.Ordinal))
                .ToList();
        }

        return SelectSingleTarget(
            placements,
            propertyKey,
            "The template does not contain an InfoBar placement.",
            "The property key resolves to multiple InfoBar placements.");
    }

    private TargetResolution ResolveFrameBorderGroup(
        WatermarkTemplate template,
        WatermarkPropertyKey propertyKey) {
        var borderSides = EnumerateFrameSides(template.Frame)
            .Where(entry => entry.SideSpec.Type == FrameSideType.Border)
            .ToArray();
        if (borderSides.Length == 0) {
            return TargetResolution.Missing(
                propertyKey,
                "The template does not contain a frame border side.");
        }

        var defaultPercent = borderSides[0].SideSpec.Percent
            ?? _defaults.BorderPercent;
        if (borderSides.Any(entry =>
                (entry.SideSpec.Percent ?? _defaults.BorderPercent)
                != defaultPercent)) {
            return TargetResolution.Missing(
                propertyKey,
                "The template frame border sides must share one default percent for a unified Sidebar Size control.");
        }

        return new TargetResolution(new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.FrameBorderGroup,
            DefaultPercent = defaultPercent,
        }, null);
    }

    private static TargetResolution ResolveLogoSource(
        WatermarkTemplate template,
        LogoSourceKey propertyKey) {
        if (!propertyKey.LogoSlot.IsSupported) {
            return TargetResolution.Missing(
                propertyKey,
                $"The template cannot resolve unsupported Logo slot {propertyKey.Slot}.");
        }

        if (!LogoSlotResolver.TryResolve(template, propertyKey.LogoSlot, out var logo)
            || logo is null) {
            var availableSlots = new[] { LogoSlot.Logo1, LogoSlot.Logo2 }
                .Where(slot => LogoSlotResolver.TryResolve(template, slot, out _))
                .Select(static slot => slot.Value)
                .ToArray();
            var count = availableSlots.Length;
            return TargetResolution.Missing(
                propertyKey,
                $"The template contains {count} Logo slot(s), but the capability targets Logo slot {propertyKey.Slot}.");
        }

        return new TargetResolution(new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBarItem,
            InfoBarId = logo.InfoBarId,
            ItemId = logo.ItemId,
            ItemKind = CapabilityItemKind.Logo,
            Slot = propertyKey.Slot,
            LogoSlot = logo.Slot,
            DefaultLogoSource = LogoSlotResolver.GetDefaultSource(logo.Slot, logo.Item),
            EnabledLogoSource = LogoSlotResolver.GetDefaultSource(logo.Slot, logo.Item, activeOverride: true),
        }, null);
    }

    private static TargetResolution ResolveFrameSide(
        WatermarkTemplate template,
        CanvasSide? requestedSide,
        Func<FrameSideSpec, bool> isEligible,
        WatermarkPropertyKey propertyKey) {
        var candidates = EnumerateFrameSides(template.Frame)
            .Where(entry => isEligible(entry.SideSpec))
            .ToArray();
        if (requestedSide is { } side) {
            var requested = candidates.FirstOrDefault(entry => entry.Side == side);
            return requested == default
                ? TargetResolution.Missing(
                    propertyKey,
                    $"The template does not contain an eligible frame target for side '{side}'.")
                : new TargetResolution(new WatermarkCapabilityTarget {
                    Kind = CapabilityTargetKind.FrameSide,
                    Side = side,
                }, null);
        }

        return SelectSingleTarget(
            candidates.Select(entry => new WatermarkCapabilityTarget {
                Kind = CapabilityTargetKind.FrameSide,
                Side = entry.Side,
            }).ToArray(),
            propertyKey,
            "The template does not contain an eligible frame target.",
            "The property key is ambiguous because it matches multiple frame sides.");
    }

    private static TargetResolution SelectSingleTarget(
        IReadOnlyList<WatermarkCapabilityTarget> targets,
        WatermarkPropertyKey propertyKey,
        string missingMessage,
        string ambiguousMessage) {
        return targets.Count switch {
            0 => TargetResolution.Missing(propertyKey, missingMessage),
            1 => new TargetResolution(targets[0], null),
            _ => TargetResolution.Missing(propertyKey, ambiguousMessage),
        };
    }

    private static string BuildDuplicateIdentity(
        WatermarkPropertyKey propertyKey,
        CapabilityDefinition definition) {
        if (propertyKey is not (ContentSourceKey
            or ContentEnabledKey
            or TypographyFontKey
            or TypographyFontSizeKey
            or TextColorKey)) {
            return propertyKey.CanonicalName;
        }

        return string.Join(
            "|",
            propertyKey.CanonicalName,
            definition.TargetInfoBarId,
            definition.TargetItemId,
            definition.TargetCombinationItemId,
            definition.TargetLeafId);
    }

    private static IEnumerable<(CanvasSide Side, FrameSideSpec SideSpec)> EnumerateFrameSides(
        FrameDefinition frame) {
        yield return (CanvasSide.Top, frame.Top);
        yield return (CanvasSide.Right, frame.Right);
        yield return (CanvasSide.Bottom, frame.Bottom);
        yield return (CanvasSide.Left, frame.Left);
    }

    private sealed record TargetResolution(
        WatermarkCapabilityTarget? Target,
        string? ErrorMessage) {
        public static TargetResolution Missing(
            WatermarkPropertyKey propertyKey,
            string? message = null) {
            return new TargetResolution(
                null,
                message ?? $"Property '{propertyKey.CanonicalName}' does not target an existing template property.");
        }
    }
}

public sealed class CapabilityResolutionException : Exception {
    public CapabilityResolutionException(
        string templateId,
        IReadOnlyList<CapabilityValidationError> errors)
        : base(FormatMessage(templateId, errors)) {
        TemplateId = templateId;
        Errors = errors;
    }

    public string TemplateId { get; }

    public IReadOnlyList<CapabilityValidationError> Errors { get; }

    private static string FormatMessage(
        string templateId,
        IReadOnlyList<CapabilityValidationError> errors) {
        var details = string.Join(
            Environment.NewLine,
            errors.Select(error => $"  {error.Path}: {error.Message}"));
        return $"Template '{templateId}' capability validation failed:{Environment.NewLine}{details}";
    }
}
