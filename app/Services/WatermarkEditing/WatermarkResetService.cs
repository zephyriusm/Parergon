using Parergon.App.Models.Templates;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;

namespace Parergon.App.Services.WatermarkEditing;

/// <summary>
/// Resets every Watermark runtime payload for one active template as a single
/// validated candidate. Template definitions and other application state are
/// never mutated by this service.
/// </summary>
public sealed class WatermarkResetService {
    private readonly EffectiveTemplateBuilder _effectiveTemplateBuilder;

    public WatermarkResetService(EffectiveTemplateBuilder effectiveTemplateBuilder) {
        _effectiveTemplateBuilder = effectiveTemplateBuilder
            ?? throw new ArgumentNullException(nameof(effectiveTemplateBuilder));
    }

    public static bool HasWatermarkOverrides(RuntimeTemplateOverrides currentOverrides) {
        ArgumentNullException.ThrowIfNull(currentOverrides);

        return currentOverrides.InfoBarPosition is not null
            || currentOverrides.LogoSizePercent is not null
            || currentOverrides.PhotoCorners is not null
            || currentOverrides.OverlayPosition is not null
            || currentOverrides.InfoBarSize is not null
            || currentOverrides.SidebarWidth is not null
            || currentOverrides.BackgroundModeOverride is not null
            || currentOverrides.BackgroundBlurOverride is not null
            || currentOverrides.BackgroundShadowOverride is not null
            || HasFramePayload(currentOverrides.Frame)
            || currentOverrides.Logos.Count > 0
            || currentOverrides.InfoBars.Any(RuntimeTemplateOverridePayload.HasInfoBar);
    }

    public WatermarkResetResult ResetWatermark(
        WatermarkTemplate template,
        RuntimeTemplateOverrides currentOverrides,
        long currentRevision,
        BuiltInTemplateDefaults? defaultsOverride = null) {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(currentOverrides);

        var candidate = RuntimeTemplateOverridesCloner.Clone(currentOverrides);
        if (!HasWatermarkOverrides(candidate)) {
            return WatermarkResetResult.NoChange();
        }

        candidate = ClearWatermarkPayloads(candidate);
        try {
            var effectiveTemplate = _effectiveTemplateBuilder.Build(template, candidate, defaultsOverride);
            return WatermarkResetResult.Committed(
                candidate,
                effectiveTemplate,
                checked(currentRevision + 1));
        }
        catch (Exception exception) when (IsCandidateValidationFailure(exception)) {
            return WatermarkResetResult.ValidationFailed(exception.Message);
        }
    }

    private static RuntimeTemplateOverrides ClearWatermarkPayloads(
        RuntimeTemplateOverrides candidate) {
        // Every currently defined RuntimeTemplateOverrides member belongs to
        // Watermark. Clear nested collections on the isolated clone, then
        // project root init-only properties to their inherited defaults.
        candidate.InfoBars.Clear();
        candidate.Logos.Clear();
        return new RuntimeTemplateOverrides {
            LogoSizePercent = null,
            PhotoCorners = null,
            OverlayPosition = null,
            InfoBarPosition = null,
            InfoBarSize = null,
            SidebarWidth = null,
            BackgroundModeOverride = null,
            BackgroundBlurOverride = null,
            BackgroundShadowOverride = null,
            Frame = null,
            InfoBars = candidate.InfoBars,
            Logos = candidate.Logos,
        };
    }

    private static bool HasFramePayload(FrameRuntimeOverrides? frame) {
        return frame is not null
            && (HasFrameSidePayload(frame.Top)
                || HasFrameSidePayload(frame.Right)
                || HasFrameSidePayload(frame.Bottom)
                || HasFrameSidePayload(frame.Left));
    }

    private static bool HasFrameSidePayload(FrameSideRuntimeOverride? side) {
        return side is not null
            && (side.Percent is not null || side.Color is not null);
    }

    private static bool IsCandidateValidationFailure(Exception exception) {
        return exception is ArgumentException
            or InvalidOperationException
            or NotSupportedException
            or OverflowException;
    }
}
