using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Localization;

internal static class LocalizedDisplayNames {
    public static string Template(
        ILocalizationService localizationService,
        string templateId,
        string fallback) {
        return templateId switch {
            "minimal" => localizationService.Get("Template_Minimal", fallback),
            "classic-camera" => localizationService.Get("Template_ClassicCamera", fallback),
            "bury-frame" => localizationService.Get("Template_BuryFrame", fallback),
            "overlay-frame" => localizationService.Get("Template_OverlayFrame", fallback),
            "impression-frame" => localizationService.Get("Template_ImpressionFrame", fallback),
            "card-frame" => localizationService.Get("Template_CardFrame", fallback),
            _ => fallback,
        };
    }

    public static string Capability(
        ILocalizationService localizationService,
        string displayName) {
        return displayName switch {
            "Primary" => localizationService.Get("Content_TargetPrimary", displayName),
            "Secondary" => localizationService.Get("Content_TargetSecondary", displayName),
            "Details" => localizationService.Get("Content_TargetDetails", displayName),
            "Caption" => localizationService.Get("Content_TargetCaption", displayName),
            "Parameters" => localizationService.Get("Content_TargetParameters", displayName),
            "Aperture" => localizationService.Get("ContentField_Aperture", displayName),
            "Shutter" => localizationService.Get("ContentField_ShutterSpeed", displayName),
            "ISO" => localizationService.Get("ContentField_Iso", displayName),
            _ => displayName,
        };
    }

    public static string InfoBar(
        ILocalizationService localizationService,
        string infoBarId,
        string fallback) {
        return infoBarId switch {
            "bottom-info" => localizationService.Get("Content_InfoBarBottom", fallback),
            "left-info" => localizationService.Get("Content_InfoBarLeft", fallback),
            "overlay-info" => localizationService.Get("Content_InfoBarOverlay", fallback),
            _ => fallback,
        };
    }

    public static string CanvasSide(
        ILocalizationService localizationService,
        global::Watermark.App.Models.Templates.CanvasSide side) {
        var key = side switch {
            global::Watermark.App.Models.Templates.CanvasSide.Top => "Position_Top",
            global::Watermark.App.Models.Templates.CanvasSide.Right => "Position_Right",
            global::Watermark.App.Models.Templates.CanvasSide.Bottom => "Position_Bottom",
            global::Watermark.App.Models.Templates.CanvasSide.Left => "Position_Left",
            _ => null,
        };
        return key is null ? side.ToString() : localizationService.Get(key, side.ToString());
    }

    public static string OverlayAnchor(
        ILocalizationService localizationService,
        global::Watermark.App.Models.Templates.OverlayAnchor anchor) {
        var key = anchor switch {
            global::Watermark.App.Models.Templates.OverlayAnchor.TopLeft => "OverlayPosition_TopLeft",
            global::Watermark.App.Models.Templates.OverlayAnchor.TopCenter => "OverlayPosition_TopCenter",
            global::Watermark.App.Models.Templates.OverlayAnchor.TopRight => "OverlayPosition_TopRight",
            global::Watermark.App.Models.Templates.OverlayAnchor.CenterLeft => "OverlayPosition_CenterLeft",
            global::Watermark.App.Models.Templates.OverlayAnchor.Center => "OverlayPosition_Center",
            global::Watermark.App.Models.Templates.OverlayAnchor.CenterRight => "OverlayPosition_CenterRight",
            global::Watermark.App.Models.Templates.OverlayAnchor.BottomLeft => "OverlayPosition_BottomLeft",
            global::Watermark.App.Models.Templates.OverlayAnchor.BottomCenter => "OverlayPosition_BottomCenter",
            global::Watermark.App.Models.Templates.OverlayAnchor.BottomRight => "OverlayPosition_BottomRight",
            _ => null,
        };
        return key is null ? anchor.ToString() : localizationService.Get(key, anchor.ToString());
    }

    public static string BackgroundMode(
        ILocalizationService localizationService,
        global::Watermark.App.Models.Templates.BackgroundMode mode) {
        var key = mode switch {
            global::Watermark.App.Models.Templates.BackgroundMode.White => "BackgroundMode_White",
            global::Watermark.App.Models.Templates.BackgroundMode.Blurry => "BackgroundMode_Blurry",
            global::Watermark.App.Models.Templates.BackgroundMode.Black => "BackgroundMode_Black",
            _ => null,
        };
        return key is null ? mode.ToString() : localizationService.Get(key, mode.ToString());
    }

    public static string ContentField(
        ILocalizationService localizationService,
        string source,
        string fallback,
        bool summary = false) {
        var key = source switch {
            "camera.make" => "ContentField_CameraMake",
            "camera.model" => "ContentField_CameraModel",
            "lens.model" => "ContentField_LensModel",
            "exposure.focalLength" when summary => "ContentField_FocalLengthSummary",
            "exposure.focalLength" => "ContentField_FocalLength",
            "exposure.focalLength35mm" => "ContentField_FocalLength35mm",
            "exposure.aperture" => "ContentField_Aperture",
            "exposure.shutterSpeed" when summary => "ContentField_ShutterSpeedSummary",
            "exposure.shutterSpeed" => "ContentField_ShutterSpeed",
            "exposure.iso" => "ContentField_Iso",
            "exposure.compensation" => "ContentField_ExposureCompensation",
            "capture.dateTimeOriginal" => "ContentField_CaptureDate",
            "exposure.mode" => "ContentField_ExposureMode",
            "exposure.meteringMode" => "ContentField_MeteringMode",
            "color.whiteBalance" => "ContentField_WhiteBalance",
            _ => null,
        };
        return key is null ? fallback : localizationService.Get(key, fallback);
    }

    public static string ContentPreset(
        ILocalizationService localizationService,
        string presetId,
        string fallback) {
        var key = presetId switch {
            "camera-model" => "ContentPreset_CameraModel",
            "lens-model" => "ContentPreset_LensModel",
            "camera-lens" => "ContentPreset_CameraLens",
            "focal-aperture-shutter-iso" => "ContentPreset_FocalApertureShutterIso",
            "focal-aperture-iso" => "ContentPreset_FocalApertureIso",
            "aperture-shutter-iso" => "ContentPreset_ApertureShutterIso",
            "focal-35mm" => "ContentPreset_Focal35mm",
            "capture-date" => "ContentPreset_CaptureDate",
            _ => null,
        };
        return key is null ? fallback : localizationService.Get(key, fallback);
    }
}
