using Watermark.App.Models.Templates;
using Watermark.App.Models.Images;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Models.WatermarkEditing;
using Watermark.App.Services.Localization;
using Watermark.App.Services.Templates;

namespace Watermark.App.Services.WatermarkEditing;

/// <summary>
/// Validates and applies the complete Content Inspector draft as one managed
/// candidate. Individual reducer operations stay inside this service; callers
/// observe only one candidate, one revision, and one preview impact.
/// </summary>
public sealed class ContentSectionEditService {
    private readonly WatermarkOverrideReducer _overrideReducer;
    private readonly EffectiveTemplateBuilder _effectiveTemplateBuilder;
    private readonly ILocalizationService _localizationService;

    public ContentSectionEditService(
        WatermarkOverrideReducer overrideReducer,
        EffectiveTemplateBuilder effectiveTemplateBuilder,
        ILocalizationService? localizationService = null) {
        _overrideReducer = overrideReducer
            ?? throw new ArgumentNullException(nameof(overrideReducer));
        _effectiveTemplateBuilder = effectiveTemplateBuilder
            ?? throw new ArgumentNullException(nameof(effectiveTemplateBuilder));
        _localizationService = localizationService ?? LocalizationService.English;
    }

    public ContentSectionEditResult ApplyContentSection(
        WatermarkTemplate template,
        RuntimeTemplateOverrides currentOverrides,
        EffectiveTemplate currentEffectiveTemplate,
        ResolvedCapabilitySet resolvedCapabilities,
        long currentRevision,
        ContentSectionDraft draft,
        BuiltInTemplateDefaults? defaultsOverride = null) {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(currentOverrides);
        ArgumentNullException.ThrowIfNull(currentEffectiveTemplate);
        ArgumentNullException.ThrowIfNull(resolvedCapabilities);
        ArgumentNullException.ThrowIfNull(draft);

        var targetDefinitions = EnumerateTargets(template);
        if (!ValidateDraftShape(draft, targetDefinitions, out var shapeError)) {
            return ContentSectionEditResult.ValidationFailed(shapeError!);
        }

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var changed = false;
        foreach (var infoBarDraft in draft.InfoBars) {
            var infoBarDefinition = template.InfoBars.Single(infoBar =>
                string.Equals(infoBar.Id, infoBarDraft.InfoBarId, StringComparison.Ordinal));
            var infoBarOverride = FindInfoBarOverride(currentOverrides, infoBarDefinition.Id);
            var canEditDefault = targetDefinitions
                .Where(definition => string.Equals(
                    definition.Target.InfoBarId,
                    infoBarDefinition.Id,
                    StringComparison.Ordinal))
                .Select(definition => FindSourceCapability(
                    resolvedCapabilities,
                    definition.Target))
                .Any(IsEditableCapability);
            var currentDefault = infoBarOverride?.DefaultSeparatorOverride
                ?? new SeparatorOverride(SeparatorOverrideMode.Inherit);
            if (!canEditDefault
                && !AreSeparatorOverridesEqual(
                    currentDefault,
                    infoBarDraft.DefaultSeparator)) {
                return ContentSectionEditResult.ValidationFailed(
                    $"InfoBar '{infoBarDefinition.Id}' default separator is not editable.");
            }

            try {
                ContentSeparatorPolicyResolver.ValidateOverride(
                    infoBarDraft.DefaultSeparator,
                    $"InfoBar '{infoBarDefinition.Id}' default separator");
            }
            catch (ArgumentException exception) {
                return ContentSectionEditResult.ValidationFailed(exception.Message);
            }

            if (canEditDefault) {
                var defaultResult = _overrideReducer.Reduce(
                    template,
                    candidate,
                    new PropertyEditCommand(
                        new ContentDefaultSeparatorKey(),
                        new ContentDefaultSeparatorValue(
                            ContentSeparatorPolicyResolver.Clone(infoBarDraft.DefaultSeparator)),
                        new WatermarkPropertyTarget(infoBarDefinition.Id)),
                    new WatermarkCapabilityTarget {
                        Kind = CapabilityTargetKind.InfoBarItem,
                        InfoBarId = infoBarDefinition.Id,
                    });
                if (defaultResult.Status == ReduceStatus.Rejected) {
                    return ContentSectionEditResult.ValidationFailed(defaultResult.Error!);
                }

                if (defaultResult.Status == ReduceStatus.Changed) {
                    candidate = defaultResult.CandidateOverrides!;
                    changed = true;
                }
            }

            foreach (var slotDraft in infoBarDraft.Slots) {
                var definition = targetDefinitions.Single(item =>
                    item.TargetIdentity.Equals(slotDraft.Target));
                var sourceCapability = FindSourceCapability(
                    resolvedCapabilities,
                    definition.Target);
                var enabledCapability = FindEnabledCapability(
                    resolvedCapabilities,
                    definition.Target);
                var currentState = ResolveCurrentSlotState(
                    template,
                    currentEffectiveTemplate,
                    currentOverrides,
                    definition);
                var isEditable = IsEditableCapability(sourceCapability);
                if (!isEditable) {
                    if (!AreSlotStatesEqual(currentState, slotDraft)) {
                        return ContentSectionEditResult.ValidationFailed(
                            $"Content Slot '{slotDraft.Target.ItemId ?? slotDraft.Target.LeafId}' is read-only.",
                            slotDraft.Target);
                    }

                    continue;
                }

                var validationError = ValidateSlot(
                    slotDraft,
                    definition,
                    sourceCapability!,
                    enabledCapability);
                if (validationError is not null) {
                    return ContentSectionEditResult.ValidationFailed(
                        validationError,
                        slotDraft.Target);
                }

                if (slotDraft.Content.Segments.Count > 0) {
                    var contentResult = _overrideReducer.Reduce(
                        template,
                        candidate,
                        new PropertyEditCommand(
                            new ContentSourceKey(),
                            new ContentTextValue(
                                slotDraft.Content,
                                slotDraft.Mode,
                                ContentSeparatorPolicyResolver.Clone(slotDraft.Separator)),
                            slotDraft.Target),
                        definition.Target);
                    if (contentResult.Status == ReduceStatus.Rejected) {
                        return ContentSectionEditResult.ValidationFailed(
                            contentResult.Error!,
                            slotDraft.Target);
                    }

                    if (contentResult.Status == ReduceStatus.Changed) {
                        candidate = contentResult.CandidateOverrides!;
                        changed = true;
                    }
                }
                else if (slotDraft.IsActive
                    && !AreContentStatesEqual(currentState, slotDraft)) {
                    return ContentSectionEditResult.ValidationFailed(
                        _localizationService.Get("Validation_ActiveContentNeedsToken"),
                        slotDraft.Target);
                }

                if (definition.Target.IsOptional == true
                    && enabledCapability is { Mode: CapabilityMode.Editable }
                    && (enabledCapability.AllowDisable ?? false)) {
                    if (currentState.IsActive != slotDraft.IsActive) {
                        var activeResult = _overrideReducer.Reduce(
                            template,
                            candidate,
                            new PropertyEditCommand(
                                new ContentEnabledKey(),
                                new BoolValue(slotDraft.IsActive),
                                slotDraft.Target),
                            definition.Target);
                        if (activeResult.Status == ReduceStatus.Rejected) {
                            return ContentSectionEditResult.ValidationFailed(
                                activeResult.Error!,
                                slotDraft.Target);
                        }

                        if (activeResult.Status == ReduceStatus.Changed) {
                            candidate = activeResult.CandidateOverrides!;
                            changed = true;
                        }
                    }
                }
            }
        }

        if (!changed) {
            return ContentSectionEditResult.NoChange();
        }

        try {
            var effectiveTemplate = _effectiveTemplateBuilder.Build(template, candidate, defaultsOverride);
            return ContentSectionEditResult.Committed(
                candidate,
                effectiveTemplate,
                checked(currentRevision + 1));
        }
        catch (Exception exception) when (IsCandidateValidationFailure(exception)) {
            return ContentSectionEditResult.ValidationFailed(exception.Message);
        }
    }

    public static bool HasContentSectionOverrides(
        WatermarkTemplate template,
        RuntimeTemplateOverrides currentOverrides) {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(currentOverrides);

        var targetIdentities = EnumerateTargets(template)
            .Select(static definition => definition.TargetIdentity)
            .ToHashSet();
        foreach (var infoBarOverride in currentOverrides.InfoBars) {
            if (infoBarOverride is null
                || !targetIdentities.Any(target => string.Equals(
                    target.InfoBarId,
                    infoBarOverride.InfoBarId,
                    StringComparison.Ordinal))) {
                continue;
            }

            if (infoBarOverride.DefaultSeparatorOverride is not null) {
                return true;
            }

            if (infoBarOverride.Items.Any(item => item is not null
                && targetIdentities.Contains(new WatermarkPropertyTarget(
                    infoBarOverride.InfoBarId,
                    item.ItemId))
                && HasContentSectionItemPayload(item))) {
                return true;
            }

            if (infoBarOverride.Leaves.Any(leaf => leaf is not null
                && targetIdentities.Contains(new WatermarkPropertyTarget(
                    infoBarOverride.InfoBarId,
                    CombinationItemId: leaf.CombinationItemId,
                    LeafId: leaf.LeafId))
                && HasContentSectionLeafPayload(leaf))) {
                return true;
            }
        }

        return false;
    }

    public ContentSectionEditResult ResetContentSection(
        WatermarkTemplate template,
        RuntimeTemplateOverrides currentOverrides,
        long currentRevision,
        BuiltInTemplateDefaults? defaultsOverride = null) {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(currentOverrides);

        var targetIdentities = EnumerateTargets(template)
            .Select(static definition => definition.TargetIdentity)
            .ToHashSet();
        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var changed = false;
        foreach (var infoBarOverride in candidate.InfoBars.ToArray()) {
            if (infoBarOverride is null
                || !targetIdentities.Any(target => string.Equals(
                    target.InfoBarId,
                    infoBarOverride.InfoBarId,
                    StringComparison.Ordinal))) {
                continue;
            }

            if (infoBarOverride.DefaultSeparatorOverride is not null) {
                infoBarOverride.DefaultSeparatorOverride = null;
                changed = true;
            }

            for (var index = infoBarOverride.Items.Count - 1; index >= 0; index--) {
                var item = infoBarOverride.Items[index];
                if (item is null
                    || !targetIdentities.Contains(new WatermarkPropertyTarget(
                        infoBarOverride.InfoBarId,
                        item.ItemId))
                    || !HasContentSectionItemPayload(item)) {
                    continue;
                }

                changed = true;
                if (HasNonContentItemPayload(item)) {
                    infoBarOverride.Items[index] = new InfoBarItemRuntimeOverride {
                        ItemId = item.ItemId,
                        LogoHeightLogical = item.LogoHeightLogical,
                        AssetId = item.AssetId,
                    };
                }
                else {
                    infoBarOverride.Items.RemoveAt(index);
                }
            }

            for (var index = infoBarOverride.Leaves.Count - 1; index >= 0; index--) {
                var leaf = infoBarOverride.Leaves[index];
                if (leaf is null
                    || !targetIdentities.Contains(new WatermarkPropertyTarget(
                        infoBarOverride.InfoBarId,
                        CombinationItemId: leaf.CombinationItemId,
                        LeafId: leaf.LeafId))
                    || !HasContentSectionLeafPayload(leaf)) {
                    continue;
                }

                infoBarOverride.Leaves.RemoveAt(index);
                changed = true;
            }

            if (infoBarOverride.Items.Count == 0
                && infoBarOverride.Leaves.Count == 0
                && infoBarOverride.DefaultSeparatorOverride is null) {
                candidate.InfoBars.Remove(infoBarOverride);
            }
        }

        if (!changed) {
            return ContentSectionEditResult.NoChange();
        }

        try {
            var effectiveTemplate = _effectiveTemplateBuilder.Build(template, candidate, defaultsOverride);
            return ContentSectionEditResult.Committed(
                candidate,
                effectiveTemplate,
                checked(currentRevision + 1));
        }
        catch (Exception exception) when (IsCandidateValidationFailure(exception)) {
            return ContentSectionEditResult.ValidationFailed(exception.Message);
        }
    }

    private string? ValidateSlot(
        ContentSlotDraft slot,
        ContentTargetDefinition definition,
        ResolvedCapability sourceCapability,
        ResolvedCapability? enabledCapability) {
        if (!Enum.IsDefined(slot.Mode)) {
            return _localizationService.Get("Validation_ContentModeInvalid");
        }

        if (slot.Mode == ContentMode.Custom
            && sourceCapability.AllowCustomTemplate != true) {
            return _localizationService.Get("Validation_CustomContentNotAllowed");
        }

        try {
            ContentSeparatorPolicyResolver.ValidateOverride(
                slot.Separator,
                "Slot separator");
        }
        catch (ArgumentException exception) {
            return exception.Message;
        }

        if (definition.Target.IsOptional != true && !slot.IsActive) {
            return _localizationService.Get("Validation_RequiredContentCannotDisable");
        }

        if (!slot.IsActive) {
            if (definition.Target.IsOptional != true
                || sourceCapability.AllowDisable != true
                || enabledCapability is not { Mode: CapabilityMode.Editable }) {
                return _localizationService.Get("Validation_ContentCannotDisable");
            }
        }
        else if (slot.Content.Segments is null || slot.Content.Segments.Count == 0) {
            return _localizationService.Get("Validation_ActiveContentNeedsToken");
        }

        if (slot.Content.Segments is null) {
            return _localizationService.Get("Validation_ContentTokensNull");
        }

        var allowedSources = sourceCapability.AllowedContentSources ?? [
            ContentSourceKind.Metadata,
            ContentSourceKind.Text,
        ];
        var allowedMetadataFields = sourceCapability.AllowedMetadataFields
            ?? MetadataFieldNames.All;
        var allowLiteralText = sourceCapability.AllowLiteralText
            ?? allowedSources.Contains(ContentSourceKind.Text);
        var allowMetadataField = sourceCapability.AllowMetadataField
            ?? allowedSources.Contains(ContentSourceKind.Metadata);
        foreach (var segment in slot.Content.Segments) {
            switch (segment) {
                case LiteralText:
                    if (!allowedSources.Contains(ContentSourceKind.Text)
                        || !allowLiteralText) {
                        return _localizationService.Get("Validation_LiteralTextNotAllowed");
                    }

                    break;
                case MetadataField metadata:
                    if (!allowedSources.Contains(ContentSourceKind.Metadata)
                        || !allowMetadataField) {
                        return _localizationService.Get("Validation_MetadataNotAllowed");
                    }

                    if (!MetadataFieldNames.IsSupported(metadata.Source)
                        || !allowedMetadataFields.Contains(metadata.Source, StringComparer.Ordinal)) {
                        return _localizationService.Format(
                            "Validation_MetadataFieldNotAllowed",
                            metadata.Source);
                    }

                    break;
                case null:
                    return _localizationService.Get("Validation_ContentSegmentsNull");
                default:
                    return _localizationService.Format(
                        "Validation_TextSegmentUnsupported",
                        segment.GetType().Name);
            }
        }

        if (slot.Content.Segments.Count > 0) {
            try {
                TextContentOverrideMerger.Merge(definition.Target.DefaultContent!, slot.Content);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException) {
                return exception.Message;
            }
        }

        return null;
    }

    private bool ValidateDraftShape(
        ContentSectionDraft draft,
        IReadOnlyList<ContentTargetDefinition> definitions,
        out string? error) {
        error = null;
        var expectedGroups = definitions
            .GroupBy(definition => definition.Target.InfoBarId, StringComparer.Ordinal)
            .ToArray();
        if (draft.InfoBars.Count != expectedGroups.Length
            || draft.InfoBars.Select(infoBar => infoBar.InfoBarId)
                .Distinct(StringComparer.Ordinal)
                .Count() != draft.InfoBars.Count
            || !draft.InfoBars.Select(infoBar => infoBar.InfoBarId)
                .SequenceEqual(expectedGroups.Select(group => group.Key), StringComparer.Ordinal)) {
            error = _localizationService.Get("Validation_ContentDraftMismatch");
            return false;
        }

        foreach (var expectedGroup in expectedGroups) {
            var actualGroup = draft.InfoBars.SingleOrDefault(infoBar =>
                string.Equals(infoBar.InfoBarId, expectedGroup.Key, StringComparison.Ordinal));
            var expectedTargets = expectedGroup
                .Select(definition => definition.TargetIdentity)
                .ToArray();
            var actualTargets = actualGroup?.Slots
                .Select(slot => slot.Target)
                .ToArray();
            if (actualGroup is null
                || actualGroup.Slots.Count != expectedGroup.Count()
                || actualGroup.Slots.Select(slot => slot.Target)
                    .Distinct()
                    .Count() != actualGroup.Slots.Count
                || actualTargets is null
                || !actualTargets.SequenceEqual(expectedTargets)) {
                error = _localizationService.Format(
                    "Validation_ContentDraftInfoBarMismatch",
                    expectedGroup.Key);
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<ContentTargetDefinition> EnumerateTargets(
        WatermarkTemplate template) {
        var definitions = new List<ContentTargetDefinition>();
        foreach (var infoBar in template.InfoBars) {
            foreach (var item in infoBar.Items) {
                switch (item) {
                    case TextInfoBarItem text:
                        definitions.Add(new ContentTargetDefinition(
                            new WatermarkPropertyTarget(infoBar.Id, text.Id),
                            new WatermarkCapabilityTarget {
                                Kind = CapabilityTargetKind.InfoBarItem,
                                InfoBarId = infoBar.Id,
                                ItemId = text.Id,
                                ItemKind = CapabilityItemKind.Text,
                                DefaultContent = TextContentUtilities.Clone(text.Content),
                                DefaultActive = text.Active,
                                IsOptional = text.Optional,
                            }));
                        break;
                    case CombinationInfoBarItem combination:
                        foreach (var leaf in combination.Items.OfType<CombinationTextInfoBarItem>()) {
                            definitions.Add(new ContentTargetDefinition(
                                new WatermarkPropertyTarget(
                                    infoBar.Id,
                                    CombinationItemId: combination.Id,
                                    LeafId: leaf.Id),
                                new WatermarkCapabilityTarget {
                                    Kind = CapabilityTargetKind.InfoBarItem,
                                    InfoBarId = infoBar.Id,
                                    CombinationItemId = combination.Id,
                                    LeafId = leaf.Id,
                                    ItemKind = CapabilityItemKind.Text,
                                    DefaultContent = TextContentUtilities.Clone(leaf.Content),
                                    DefaultActive = true,
                                    IsOptional = false,
                                }));
                        }

                        break;
                }
            }
        }

        return definitions;
    }

    private static ResolvedCapability? FindSourceCapability(
        ResolvedCapabilitySet capabilities,
        WatermarkCapabilityTarget target) {
        return capabilities.FirstOrDefault(capability =>
            capability.PropertyKey is ContentSourceKey
            && capability.Target is not null
            && MatchesTarget(capability.Target, target));
    }

    private static ResolvedCapability? FindEnabledCapability(
        ResolvedCapabilitySet capabilities,
        WatermarkCapabilityTarget target) {
        return capabilities.FirstOrDefault(capability =>
            capability.PropertyKey is ContentEnabledKey
            && capability.Target is not null
            && MatchesTarget(capability.Target, target));
    }

    private static bool IsEditableCapability(ResolvedCapability? capability) {
        return capability is { Mode: CapabilityMode.Editable }
            && (capability.Editable ?? true);
    }

    private static ContentSlotState ResolveCurrentSlotState(
        WatermarkTemplate template,
        EffectiveTemplate effectiveTemplate,
        RuntimeTemplateOverrides currentOverrides,
        ContentTargetDefinition definition) {
        var infoBar = template.InfoBars.Single(infoBar =>
            string.Equals(infoBar.Id, definition.Target.InfoBarId, StringComparison.Ordinal));
        var infoBarOverride = FindInfoBarOverride(currentOverrides, infoBar.Id);
        var slotOverride = FindSlotOverride(infoBarOverride, definition.Target);
        var effectiveTarget = FindEffectiveContent(effectiveTemplate, definition.Target)!;
        return new ContentSlotState(
            effectiveTarget.Content,
            ContentSeparatorPolicyResolver.ResolveContentMode(
                slotOverride?.ContentMode,
                slotOverride?.ContentOverride,
                definition.Target.DefaultContent),
            ContentSeparatorPolicyResolver.ResolveSlotPolicyForInspector(
                infoBar,
                definition.Target.DefaultContent!,
                infoBarOverride,
                slotOverride?.SeparatorOverride),
            effectiveTarget.IsActive);
    }

    private static bool AreSlotStatesEqual(
        ContentSlotState current,
        ContentSlotDraft draft) {
        return AreContentStatesEqual(current, draft)
            && current.IsActive == draft.IsActive;
    }

    private static bool AreContentStatesEqual(
        ContentSlotState current,
        ContentSlotDraft draft) {
        return TextContentUtilities.AreTokensEqual(current.Content, draft.Content)
            && current.Mode == draft.Mode
            && AreSeparatorOverridesEqual(current.Separator, draft.Separator);
    }

    private static bool MatchesTarget(
        WatermarkCapabilityTarget left,
        WatermarkCapabilityTarget right) {
        return string.Equals(left.InfoBarId, right.InfoBarId, StringComparison.Ordinal)
            && string.Equals(left.ItemId, right.ItemId, StringComparison.Ordinal)
            && string.Equals(left.CombinationItemId, right.CombinationItemId, StringComparison.Ordinal)
            && string.Equals(left.LeafId, right.LeafId, StringComparison.Ordinal);
    }

    private static EffectiveContentTarget? FindEffectiveContent(
        EffectiveTemplate effectiveTemplate,
        WatermarkCapabilityTarget target) {
        var infoBar = effectiveTemplate.InfoBars.FirstOrDefault(infoBar =>
            string.Equals(infoBar.Id, target.InfoBarId, StringComparison.Ordinal));
        if (infoBar is null) {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(target.ItemId)) {
            var item = infoBar.Items
                .OfType<EffectiveTextInfoBarItem>()
                .FirstOrDefault(item => string.Equals(item.Id, target.ItemId, StringComparison.Ordinal));
            return item is null ? null : new EffectiveContentTarget(item.Content, item.IsActive);
        }

        var combination = infoBar.Items
            .OfType<EffectiveCombinationInfoBarItem>()
            .FirstOrDefault(item => string.Equals(item.Id, target.CombinationItemId, StringComparison.Ordinal));
        var leaf = combination?.Items.FirstOrDefault(item =>
            string.Equals(item.Id, target.LeafId, StringComparison.Ordinal));
        return leaf is EffectiveCombinationTextInfoBarItem text
            ? new EffectiveContentTarget(text.Content, true)
            : null;
    }

    private static InfoBarRuntimeOverride? FindInfoBarOverride(
        RuntimeTemplateOverrides overrides,
        string infoBarId) {
        return overrides.InfoBars.SingleOrDefault(infoBar =>
            string.Equals(infoBar.InfoBarId, infoBarId, StringComparison.Ordinal));
    }

    private static ContentRuntimeOverride? FindSlotOverride(
        InfoBarRuntimeOverride? infoBarOverride,
        WatermarkCapabilityTarget target) {
        if (infoBarOverride is null) {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(target.ItemId)) {
            var item = infoBarOverride.Items.SingleOrDefault(candidate =>
                string.Equals(candidate.ItemId, target.ItemId, StringComparison.Ordinal));
            return item is null
                ? null
                : new ContentRuntimeOverride(item.ContentOverride, item.ContentMode, item.SeparatorOverride);
        }

        var leaf = infoBarOverride.Leaves.SingleOrDefault(candidate =>
            string.Equals(candidate.CombinationItemId, target.CombinationItemId, StringComparison.Ordinal)
            && string.Equals(candidate.LeafId, target.LeafId, StringComparison.Ordinal));
        return leaf is null
            ? null
            : new ContentRuntimeOverride(leaf.ContentOverride, leaf.ContentMode, leaf.SeparatorOverride);
    }

    private static bool AreSeparatorOverridesEqual(
        SeparatorOverride? left,
        SeparatorOverride? right) {
        return left?.Mode == right?.Mode
            && string.Equals(left?.Value, right?.Value, StringComparison.Ordinal);
    }

    private static bool IsCandidateValidationFailure(Exception exception) {
        return exception is ArgumentException
            or InvalidOperationException
            or NotSupportedException
            or OverflowException;
    }

    private static bool HasContentSectionItemPayload(
        InfoBarItemRuntimeOverride item) {
        return item.Active is not null
            || item.FontId is not null
            || item.Italic is not null
            || item.Bold is not null
            || item.FontSizePt is not null
            || item.Color is not null
            || item.ContentOverride is not null
            || item.ContentMode is not null
            || item.SeparatorOverride is not null;
    }

    private static bool HasContentSectionLeafPayload(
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

    private static bool HasNonContentItemPayload(
        InfoBarItemRuntimeOverride item) {
        return item.LogoHeightLogical is not null
            || item.AssetId is not null;
    }

    private sealed record ContentTargetDefinition(
        WatermarkPropertyTarget TargetIdentity,
        WatermarkCapabilityTarget Target);

    private sealed record ContentSlotState(
        TextContent Content,
        ContentMode Mode,
        SeparatorOverride Separator,
        bool IsActive);

    private sealed record EffectiveContentTarget(TextContent Content, bool IsActive);

    private sealed record ContentRuntimeOverride(
        TextContent? ContentOverride,
        ContentMode? ContentMode,
        SeparatorOverride? SeparatorOverride);
}
