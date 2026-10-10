namespace Parergon.App.Models.WatermarkEditing;

/// <summary>
/// In-memory Content Inspector state, including unvalidated input. Restoring it
/// does not apply a content edit or change the effective template.
/// </summary>
public sealed class ContentEditorSessionState {
    public ContentSectionDraft? Draft { get; init; }

    public WatermarkPropertyTarget? SelectedTarget { get; init; }

    public List<WatermarkPropertyTarget>? SelectedTargets { get; init; }

    public bool IsTextStyleEditorOpen { get; init; }

    public string? Error { get; init; }

    public List<ContentInfoBarSessionState> InfoBars { get; init; } = [];

    public ContentEditorSessionState Clone() {
        return Copy(includeDraft: true);
    }

    public ContentEditorSessionState WithoutDraft() {
        return Copy(includeDraft: false);
    }

    private ContentEditorSessionState Copy(bool includeDraft) {
        return new ContentEditorSessionState {
            Draft = includeDraft ? Draft?.Clone() : null,
            SelectedTarget = SelectedTarget is null ? null : SelectedTarget with { },
            SelectedTargets = SelectedTargets?.Select(target => target with { }).ToList(),
            IsTextStyleEditorOpen = IsTextStyleEditorOpen,
            Error = includeDraft ? Error : null,
            InfoBars = InfoBars.Select(infoBar => infoBar.Copy(includeDraft)).ToList(),
        };
    }
}

public sealed record ContentInfoBarSessionState {
    public required string InfoBarId { get; init; }

    public string? Error { get; init; }

    public string? CustomDefaultSeparator { get; init; }

    public bool IsCustomDefaultSeparatorSelected { get; init; }

    public List<ContentSlotSessionState> Slots { get; init; } = [];

    internal ContentInfoBarSessionState Copy(bool includeDraft) {
        return this with {
            Error = includeDraft ? Error : null,
            CustomDefaultSeparator = includeDraft ? CustomDefaultSeparator : null,
            IsCustomDefaultSeparatorSelected = includeDraft && IsCustomDefaultSeparatorSelected,
            Slots = Slots.Select(slot => slot with {
                Target = slot.Target with { },
                Error = includeDraft ? slot.Error : null,
                CustomSeparator = includeDraft ? slot.CustomSeparator : null,
                IsCustomSeparatorSelected = includeDraft && slot.IsCustomSeparatorSelected,
            }).ToList(),
        };
    }
}

public sealed record ContentSlotSessionState {
    public required WatermarkPropertyTarget Target { get; init; }

    public string? Error { get; init; }

    public string? CustomSeparator { get; init; }

    public bool IsCustomSeparatorSelected { get; init; }

    public bool IsAdvancedEditorVisible { get; init; }
}
