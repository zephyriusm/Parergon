using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;

namespace Watermark.App.Models.WatermarkEditing;

public enum PropertyEditStatus
{
    NoChange,
    Committed,
    ValidationFailed,
}

/// <summary>
/// The result of the managed property-edit pipeline. A committed result owns
/// a candidate snapshot; the state owner applies it atomically.
/// </summary>
public sealed record PropertyEditResult
{
    private PropertyEditResult(
        PropertyEditStatus status,
        WatermarkPropertyKey propertyKey,
        string? error,
        RuntimeTemplateOverrides? candidateOverrides,
        EffectiveTemplate? candidateEffectiveTemplate,
        long? revision,
        PreviewImpact previewImpact)
    {
        Status = status;
        PropertyKey = propertyKey;
        Error = error;
        CandidateOverrides = candidateOverrides;
        CandidateEffectiveTemplate = candidateEffectiveTemplate;
        Revision = revision;
        PreviewImpact = previewImpact;
    }

    public PropertyEditStatus Status { get; }

    public WatermarkPropertyKey PropertyKey { get; }

    public string? Error { get; }

    public RuntimeTemplateOverrides? CandidateOverrides { get; }

    public EffectiveTemplate? CandidateEffectiveTemplate { get; }

    public long? Revision { get; }

    public PreviewImpact PreviewImpact { get; }

    public static PropertyEditResult NoChange(WatermarkPropertyKey propertyKey)
    {
        ArgumentNullException.ThrowIfNull(propertyKey);
        return new PropertyEditResult(
            PropertyEditStatus.NoChange,
            propertyKey,
            null,
            null,
            null,
            null,
            PreviewImpact.None);
    }

    public static PropertyEditResult Committed(
        WatermarkPropertyKey propertyKey,
        RuntimeTemplateOverrides candidateOverrides,
        EffectiveTemplate candidateEffectiveTemplate,
        long revision,
        PreviewImpact previewImpact)
    {
        ArgumentNullException.ThrowIfNull(propertyKey);
        ArgumentNullException.ThrowIfNull(candidateOverrides);
        ArgumentNullException.ThrowIfNull(candidateEffectiveTemplate);
        return new PropertyEditResult(
            PropertyEditStatus.Committed,
            propertyKey,
            null,
            candidateOverrides,
            candidateEffectiveTemplate,
            revision,
            previewImpact);
    }

    public static PropertyEditResult ValidationFailed(
        WatermarkPropertyKey propertyKey,
        string error)
    {
        ArgumentNullException.ThrowIfNull(propertyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new PropertyEditResult(
            PropertyEditStatus.ValidationFailed,
            propertyKey,
            error,
            null,
            null,
            null,
            PreviewImpact.None);
    }
}
