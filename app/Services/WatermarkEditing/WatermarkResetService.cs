using Watermark.App.Models.Templates;
using Watermark.App.Models.WatermarkEditing;
using Watermark.App.Services.Templates;

namespace Watermark.App.Services.WatermarkEditing;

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
            || currentOverrides.PhotoCorners is not null
            || currentOverrides.OverlayPosition is not null
            || currentOverrides.InfoBarSize is not null
            || currentOverrides.SidebarWidth is not null
            || currentOverrides.BackgroundModeOverride is not null
            || currentOverrides.BackgroundBlurOverride is not null
            || currentOverrides.BackgroundShadowOverride is not null
            || HasFramePayload(currentOverrides.Frame)
            || currentOverrides.Logos.Count > 0
            || currentOverrides.InfoBars.Any(HasInfoBarPayload);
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

    private static bool HasInfoBarPayload(InfoBarRuntimeOverride? infoBar) {
        return infoBar is not null
            && (infoBar.DefaultSeparatorOverride is not null
                || infoBar.Items.Any(HasItemPayload)
                || infoBar.Leaves.Any(HasLeafPayload));
    }

    private static bool HasItemPayload(InfoBarItemRuntimeOverride? item) {
        return item is not null
            && (item.Active is not null
                || item.FontId is not null
                || item.Italic is not null
                || item.Bold is not null
                || item.FontSizePt is not null
                || item.Color is not null
                || item.ContentOverride is not null
                || item.ContentMode is not null
                || item.SeparatorOverride is not null
                || item.LogoHeightLogical is not null
                || item.AssetId is not null
                || item.ConnectorText is not null);
    }

    private static bool HasLeafPayload(InfoBarLeafRuntimeOverride? leaf) {
        return leaf is not null
            && (leaf.FontId is not null
                || leaf.Italic is not null
                || leaf.Bold is not null
                || leaf.FontSizePt is not null
                || leaf.Color is not null
                || leaf.ContentOverride is not null
                || leaf.ContentMode is not null
                || leaf.SeparatorOverride is not null);
    }

    private static bool IsCandidateValidationFailure(Exception exception) {
        return exception is ArgumentException
            or InvalidOperationException
            or NotSupportedException
            or OverflowException;
    }
}
