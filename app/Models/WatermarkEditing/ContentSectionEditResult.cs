using Watermark.App.Models.Templates;

namespace Watermark.App.Models.WatermarkEditing;

public enum ContentSectionEditStatus {
    NoChange,
    Committed,
    ValidationFailed,
}

/// <summary>
/// Result of one atomic Content Section apply. It mirrors the existing
/// PropertyEditResult state boundary without introducing a Native contract.
/// </summary>
public sealed record ContentSectionEditResult {
    private ContentSectionEditResult(
        ContentSectionEditStatus status,
        string? error,
        WatermarkPropertyTarget? errorTarget,
        RuntimeTemplateOverrides? candidateOverrides,
        EffectiveTemplate? candidateEffectiveTemplate,
        long? revision,
        PreviewImpact previewImpact) {
        Status = status;
        Error = error;
        ErrorTarget = errorTarget;
        CandidateOverrides = candidateOverrides;
        CandidateEffectiveTemplate = candidateEffectiveTemplate;
        Revision = revision;
        PreviewImpact = previewImpact;
    }

    public ContentSectionEditStatus Status { get; }

    public string? Error { get; }

    public WatermarkPropertyTarget? ErrorTarget { get; }

    public RuntimeTemplateOverrides? CandidateOverrides { get; }

    public EffectiveTemplate? CandidateEffectiveTemplate { get; }

    public long? Revision { get; }

    public PreviewImpact PreviewImpact { get; }

    public static ContentSectionEditResult NoChange() {
        return new ContentSectionEditResult(
            ContentSectionEditStatus.NoChange,
            null,
            null,
            null,
            null,
            null,
            PreviewImpact.None);
    }

    public static ContentSectionEditResult Committed(
        RuntimeTemplateOverrides candidateOverrides,
        EffectiveTemplate candidateEffectiveTemplate,
        long revision) {
        ArgumentNullException.ThrowIfNull(candidateOverrides);
        ArgumentNullException.ThrowIfNull(candidateEffectiveTemplate);
        return new ContentSectionEditResult(
            ContentSectionEditStatus.Committed,
            null,
            null,
            candidateOverrides,
            candidateEffectiveTemplate,
            revision,
            PreviewImpact.Composition);
    }

    public static ContentSectionEditResult ValidationFailed(
        string error,
        WatermarkPropertyTarget? errorTarget = null) {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new ContentSectionEditResult(
            ContentSectionEditStatus.ValidationFailed,
            error,
            errorTarget,
            null,
            null,
            null,
            PreviewImpact.None);
    }
}
