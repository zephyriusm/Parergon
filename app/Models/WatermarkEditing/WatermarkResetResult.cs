using Watermark.App.Models.Templates;

namespace Watermark.App.Models.WatermarkEditing;

public enum WatermarkResetStatus {
    NoChange,
    Committed,
    ValidationFailed,
}

/// <summary>
/// Result of one atomic reset of the active template's Watermark runtime state.
/// </summary>
public sealed record WatermarkResetResult {
    private WatermarkResetResult(
        WatermarkResetStatus status,
        string? error,
        RuntimeTemplateOverrides? candidateOverrides,
        EffectiveTemplate? candidateEffectiveTemplate,
        long? revision,
        PreviewImpact previewImpact) {
        Status = status;
        Error = error;
        CandidateOverrides = candidateOverrides;
        CandidateEffectiveTemplate = candidateEffectiveTemplate;
        Revision = revision;
        PreviewImpact = previewImpact;
    }

    public WatermarkResetStatus Status { get; }

    public string? Error { get; }

    public RuntimeTemplateOverrides? CandidateOverrides { get; }

    public EffectiveTemplate? CandidateEffectiveTemplate { get; }

    public long? Revision { get; }

    public PreviewImpact PreviewImpact { get; }

    public static WatermarkResetResult NoChange() {
        return new WatermarkResetResult(
            WatermarkResetStatus.NoChange,
            null,
            null,
            null,
            null,
            PreviewImpact.None);
    }

    public static WatermarkResetResult Committed(
        RuntimeTemplateOverrides candidateOverrides,
        EffectiveTemplate candidateEffectiveTemplate,
        long revision) {
        ArgumentNullException.ThrowIfNull(candidateOverrides);
        ArgumentNullException.ThrowIfNull(candidateEffectiveTemplate);
        return new WatermarkResetResult(
            WatermarkResetStatus.Committed,
            null,
            candidateOverrides,
            candidateEffectiveTemplate,
            revision,
            PreviewImpact.Composition | PreviewImpact.CanvasGeometry | PreviewImpact.Resource);
    }

    public static WatermarkResetResult ValidationFailed(string error) {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new WatermarkResetResult(
            WatermarkResetStatus.ValidationFailed,
            error,
            null,
            null,
            null,
            PreviewImpact.None);
    }
}
