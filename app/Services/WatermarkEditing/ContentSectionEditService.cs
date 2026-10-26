using Parergon.App.Models.Templates;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;

namespace Parergon.App.Services.WatermarkEditing;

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
            var infoBarOverride = ContentRuntimeOverrideLookup.FindInfoBar(currentOverrides, infoBarDefinition.Id);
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
                && currentDefault != infoBarDraft.DefaultSeparator) {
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

        return CommitCandidate(template, candidate, currentRevision, defaultsOverride);
    }

    public static bool HasContentSectionOverrides(
        WatermarkTemplate template,
        RuntimeTemplateOverrides currentOverrides,
        RuntimeTemplateOverrides? resetBaseline = null) {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(currentOverrides);

        if (resetBaseline is not null) {
            return !RuntimeTemplateOverridesComparer.AreEqual(
                currentOverrides,
                RestoreBaselineContent(template, currentOverrides, resetBaseline));
        }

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
        BuiltInTemplateDefaults? defaultsOverride = null,
        RuntimeTemplateOverrides? resetBaseline = null) {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(currentOverrides);

        if (resetBaseline is not null) {
            var restored = RestoreBaselineContent(template, currentOverrides, resetBaseline);
            return RuntimeTemplateOverridesComparer.AreEqual(currentOverrides, restored)
                ? ContentSectionEditResult.NoChange()
                : CommitCandidate(template, restored, currentRevision, defaultsOverride);
        }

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
                && infoBarOverride.DefaultSeparatorOverride is null
                && infoBarOverride.LogoScalePercent is null) {
                candidate.InfoBars.Remove(infoBarOverride);
            }
        }

        if (!changed) {
            return ContentSectionEditResult.NoChange();
        }

        return CommitCandidate(template, candidate, currentRevision, defaultsOverride);
    }

    private static RuntimeTemplateOverrides RestoreBaselineContent(
        WatermarkTemplate template,
        RuntimeTemplateOverrides currentOverrides,
        RuntimeTemplateOverrides resetBaseline) {
        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        var baseline = RuntimeTemplateOverridesCloner.Clone(resetBaseline);
        foreach (var group in EnumerateTargets(template).GroupBy(target => target.Target.InfoBarId)) {
            var infoBarId = group.Key!;
            var baselineBar = ContentRuntimeOverrideLookup.FindInfoBar(baseline, infoBarId);
            var bar = ContentRuntimeOverrideLookup.FindInfoBar(candidate, infoBarId);
            if (bar is null) {
                if (baselineBar is null) {
                    continue;
                }

                bar = new InfoBarRuntimeOverride { InfoBarId = infoBarId };
                candidate.InfoBars.Add(bar);
            }

            bar.DefaultSeparatorOverride = baselineBar?.DefaultSeparatorOverride;
            foreach (var target in group.Select(definition => definition.Target)) {
                if (target.ItemId is { } itemId) {
                    var current = bar.Items.SingleOrDefault(item => item.ItemId == itemId);
                    var saved = baselineBar?.Items.SingleOrDefault(item => item.ItemId == itemId);
                    var restored = new InfoBarItemRuntimeOverride {
                        ItemId = itemId,
                        Active = saved?.Active,
                        FontId = saved?.FontId,
                        Italic = saved?.Italic,
                        Bold = saved?.Bold,
                        FontSizePt = saved?.FontSizePt,
                        Color = saved?.Color,
                        ContentOverride = saved?.ContentOverride,
                        ContentMode = saved?.ContentMode,
                        SeparatorOverride = saved?.SeparatorOverride,
                        LogoHeightLogical = current?.LogoHeightLogical,
                        AssetId = current?.AssetId,
                        ConnectorText = current?.ConnectorText,
                    };
                    if (current is not null) {
                        bar.Items.Remove(current);
                    }
                    if (RuntimeTemplateOverridePayload.HasItem(restored)) {
                        bar.Items.Add(restored);
                    }
                }
                else {
                    bar.Leaves.RemoveAll(leaf => leaf.CombinationItemId == target.CombinationItemId
                        && leaf.LeafId == target.LeafId);
                    var saved = baselineBar?.Leaves.SingleOrDefault(leaf =>
                        leaf.CombinationItemId == target.CombinationItemId && leaf.LeafId == target.LeafId);
                    if (saved is not null && RuntimeTemplateOverridePayload.HasLeaf(saved)) {
                        bar.Leaves.Add(saved);
                    }
                }
            }

            if (!RuntimeTemplateOverridePayload.HasInfoBar(bar)) {
                candidate.InfoBars.Remove(bar);
            }
        }

        return candidate;
    }

    private ContentSectionEditResult CommitCandidate(
        WatermarkTemplate template,
        RuntimeTemplateOverrides candidate,
        long currentRevision,
        BuiltInTemplateDefaults? defaultsOverride) {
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
            && WatermarkTargetIdentity.Matches(capability.Target, target));
    }

    private static ResolvedCapability? FindEnabledCapability(
        ResolvedCapabilitySet capabilities,
        WatermarkCapabilityTarget target) {
        return capabilities.FirstOrDefault(capability =>
            capability.PropertyKey is ContentEnabledKey
            && capability.Target is not null
            && WatermarkTargetIdentity.Matches(capability.Target, target));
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
        var infoBarOverride = ContentRuntimeOverrideLookup.FindInfoBar(currentOverrides, infoBar.Id);
        var slotOverride = ContentRuntimeOverrideLookup.FindSlot(infoBarOverride, definition.Target);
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
            && current.Separator == draft.Separator;
    }

    private static EffectiveContentTarget? FindEffectiveContent(
        EffectiveTemplate effectiveTemplate,
        WatermarkCapabilityTarget target) {
        var effective = EffectiveTextTargetLookup.Find(effectiveTemplate, target);
        return effective is { } content
            ? new EffectiveContentTarget(content.Content, content.IsActive)
            : null;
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
}
