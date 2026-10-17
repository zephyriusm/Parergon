using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;

namespace Parergon.App.Services.Templates.Capabilities;

/// <summary>
/// Application-level support facts for domain properties. It intentionally
/// contains no Avalonia control or editor information.
/// </summary>
public sealed record WatermarkPropertySupport(
    CapabilityTargetKind TargetKind,
    bool EngineSupported,
    bool RuntimeOverrideSupported)
{
    public PreviewImpact PreviewImpact { get; init; }

    /// <summary>
    /// Application safe range for percentage properties. The unit is the
    /// existing 0-100 FrameSideSpec.Percent unit, not a normalized fraction.
    /// </summary>
    public decimal? SafePercentageMinimum { get; init; }

    public decimal? SafePercentageMaximum { get; init; }

    public decimal? DefaultPercentageStep { get; init; }

    /// <summary>
    /// Normalized intensity capabilities use a 0..100 Inspector range while
    /// their domain value is stored as 0..1.
    /// </summary>
    public decimal? SafeIntensityMinimum { get; init; }

    public decimal? SafeIntensityMaximum { get; init; }

    public decimal? DefaultIntensityStep { get; init; }

    public decimal? SafeFontSizeMinimum { get; init; }

    public decimal? SafeFontSizeMaximum { get; init; }

    public decimal? DefaultFontSizeStep { get; init; }
}

public sealed class WatermarkPropertySupportRegistry {
    public bool TryGetSupport(
        WatermarkPropertyKey propertyKey,
        out WatermarkPropertySupport support) {
        ArgumentNullException.ThrowIfNull(propertyKey);

        support = propertyKey switch {
            PhotoCornersKey => new WatermarkPropertySupport(
                CapabilityTargetKind.Canvas,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Composition,
                },
            LogoSizeKey => new WatermarkPropertySupport(
                CapabilityTargetKind.InfoBar,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Composition | PreviewImpact.CanvasGeometry,
                },
            OverlayPositionKey => new WatermarkPropertySupport(
                CapabilityTargetKind.InfoBarPlacement,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Composition,
                },
            InfoBarPositionKey => new WatermarkPropertySupport(
                CapabilityTargetKind.InfoBarPlacement,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Composition | PreviewImpact.CanvasGeometry,
                },
            InfoBarSizeKey => new WatermarkPropertySupport(
                CapabilityTargetKind.InfoBarPlacement,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Composition | PreviewImpact.CanvasGeometry,
                    SafePercentageMinimum = 0m,
                    SafePercentageMaximum = 40m,
                    DefaultPercentageStep = 1m,
                },
            SidebarWidthKey => new WatermarkPropertySupport(
                CapabilityTargetKind.FrameBorderGroup,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Composition | PreviewImpact.CanvasGeometry,
                    SafePercentageMinimum = 0m,
                    SafePercentageMaximum = 40m,
                    DefaultPercentageStep = 1m,
                },
            LogoSourceKey => new WatermarkPropertySupport(
                CapabilityTargetKind.InfoBarItem,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Resource | PreviewImpact.Composition,
                },
            LogoConnectorTextKey => new WatermarkPropertySupport(
                CapabilityTargetKind.InfoBarItem,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Composition,
                },
            FramePercentKey => new WatermarkPropertySupport(
                CapabilityTargetKind.FrameSide,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Composition | PreviewImpact.CanvasGeometry,
                },
            FrameColorKey => new WatermarkPropertySupport(
                CapabilityTargetKind.FrameSide,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Composition,
                },
            BackgroundModeKey => new WatermarkPropertySupport(
                CapabilityTargetKind.Background,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Composition,
                },
            BackgroundBlurKey or BackgroundShadowKey => new WatermarkPropertySupport(
                CapabilityTargetKind.Background,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Composition,
                    SafeIntensityMinimum = 0m,
                    SafeIntensityMaximum = 100m,
                    DefaultIntensityStep = 1m,
                },
            ContentSourceKey or ContentEnabledKey or ContentDefaultSeparatorKey => new WatermarkPropertySupport(
                CapabilityTargetKind.InfoBarItem,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Composition,
                },
            TypographyFontKey or TypographyFontSizeKey => new WatermarkPropertySupport(
                CapabilityTargetKind.InfoBarItem,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Composition,
                    SafeFontSizeMinimum = 6m,
                    SafeFontSizeMaximum = 72m,
                    DefaultFontSizeStep = 1m,
                },
            TextColorKey => new WatermarkPropertySupport(
                CapabilityTargetKind.InfoBarItem,
                EngineSupported: true,
                RuntimeOverrideSupported: true) {
                    PreviewImpact = PreviewImpact.Composition,
                },
            _ => null!,
        };

        return support is not null;
    }
}
