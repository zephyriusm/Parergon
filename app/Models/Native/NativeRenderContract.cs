using System.Text.Json.Serialization;
using Parergon.App.Models.Fonts;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;

namespace Parergon.App.Models.Native;

/// <summary>
/// Versioned data contract shared by the Managed render planner and Native
/// rasterizer. Version 11 adds optional preview-only Viewport ROI rendering.
/// Version 10 adds independent graphic opacity. Version 9 adds subpixel rectangle decoration and inner strokes;
/// version 8 added an optional independently scaled photo with
/// rounded corners and an optional full-canvas solid color. Compositions
/// without a photo retain the legacy 1:1 source copy.
/// </summary>
public static class NativeRenderContract
{
    public const int Version = 11;

    public const int DefaultJpegQuality = 95;
}

public enum NativeImageFormat
{
    Jpeg,
    Png,
}

public enum NativeConnectorRenderKind
{
    PrimitiveVerticalLine,
    Glyph,
}

public enum NativeLogoFormat
{
    Png,
    Svg,
    Jpeg,
}

public enum NativeBackgroundMode
{
    Solid,
    Image,
}

/// <summary>
/// The complete, renderer-neutral request serialized as UTF-8 JSON for Native
/// consumption.
/// </summary>
public sealed record NativeRenderRequest(
    int ContractVersion,
    NativeInputImage Input,
    NativeOutputImage Output,
    NativeCompositionPlan Composition);

public sealed record NativeInputImage(
    string Path,
    NativeImageFormat Format,
    RasterImageSize PixelSize);

public sealed record NativeOutputImage(
    string Path,
    NativeImageFormat Format,
    int? JpegQuality = null);

/// <summary>
/// Fully resolved composition geometry. Native consumes only final physical
/// pixels and filesystem resource paths.
/// </summary>
public sealed record NativeCompositionPlan
{
    public NativeCompositionPlan(
        NativeResolvedLayout layout,
        IReadOnlyList<NativeInfoBarPlan> infoBarPlacements,
        NativeBackgroundPlan? background = null,
        NativePhotoPlan? photo = null)
    {
        Layout = layout ?? throw new ArgumentNullException(nameof(layout));
        InfoBarPlacements = infoBarPlacements
                            ?? throw new ArgumentNullException(nameof(infoBarPlacements));
        Background = background ?? NativeBackgroundPlan.Default;
        Photo      = photo;
    }

    public NativeResolvedLayout Layout
    {
        get;
    }

    public IReadOnlyList<NativeInfoBarPlan> InfoBarPlacements
    {
        get;
    }

    public NativeBackgroundPlan Background
    {
        get;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativePhotoPlan? Photo
    {
        get;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AutoForegroundPalette? ForegroundPalette
    {
        get;
        init;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeRenderViewport? Viewport
    {
        get;
        init;
    }
}

/// <summary>
/// 预览专用的视口 ROI 投影描述（Contract v11）。
/// </summary>
public sealed record NativeRenderViewport(
    double VirtualCanvasWidthPx,
    double VirtualCanvasHeightPx,
    ContentPixelRect PhotoBoundsPx,
    double OriginXPx,
    double OriginYPx,
    RasterImageSize OutputSize,
    double ShadowRadiusScale = 1d);

/// <summary>The complete source is resampled into Layout.ImageBounds, without cropping.</summary>
public sealed record NativePhotoPlan(double CornerRadiusPx);

public sealed record NativeBackgroundPlan(
    NativeBackgroundMode Mode,
    double BlurIntensity,
    double ShadowIntensity)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ArgbColor? SolidColor
    {
        get;
        init;
    }

    public static NativeBackgroundPlan Default
    {
        get;
    } = new(
        NativeBackgroundMode.Solid,
        0d,
        0d);
}

public sealed record NativeResolvedLayout(
    RasterImageSize CanvasSize,
    PixelRect ImageBounds,
    NativeResolvedFrame Frame,
    IReadOnlyList<NativeResolvedOverlay> Overlays);

public sealed record NativeResolvedFrame(
    NativeResolvedFrameSide Top,
    NativeResolvedFrameSide Right,
    NativeResolvedFrameSide Bottom,
    NativeResolvedFrameSide Left);

public sealed record NativeResolvedFrameSide(
    FrameSideType Type,
    PixelRect Bounds,
    ArgbColor? Color,
    string? PlacementId);

public sealed record NativeResolvedOverlay(
    string Id,
    PixelRect Bounds,
    string PlacementId);

public sealed record NativeInfoBarPlan(
    string Id,
    ArgbColor? BackgroundColor,
    IReadOnlyList<NativeInfoBarItem> Items);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(NativeLogoInfoBarItem), "logo")]
[JsonDerivedType(typeof(NativeTextInfoBarItem), "text")]
[JsonDerivedType(typeof(NativeConnectorInfoBarItem), "connector")]
[JsonDerivedType(typeof(NativeDividerInfoBarItem), "divider")]
public abstract record NativeInfoBarItem(
    string Id,
    ContentPixelRect Bounds,
    ContentPixelRect ClipBounds);

public sealed record NativeLogoInfoBarItem(
    string Id,
    ContentPixelRect Bounds,
    ContentPixelRect ClipBounds,
    NativeResolvedLogo Logo)
    : NativeInfoBarItem(Id, Bounds, ClipBounds);

public sealed record NativeTextInfoBarItem(
    string Id,
    ContentPixelRect Bounds,
    ContentPixelRect ClipBounds,
    string Text,
    string FontPath,
    ArgbColor Color,
    double FontSizePx,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    int FontFaceIndex = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    bool SyntheticItalic = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    bool SyntheticBold = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    bool AutoForeground = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    NativeFontFallbacks? FontFallbacks = null)
    : NativeInfoBarItem(Id, Bounds, ClipBounds);

/// <summary>One registered face in a script-specific glyph fallback queue.</summary>
public sealed record NativeFontFace(
    string FontPath,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    int FontFaceIndex = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    bool SyntheticItalic = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    bool SyntheticBold = false);

public sealed record NativeFontFallbacks(
    IReadOnlyList<NativeFontFace> Chinese,
    IReadOnlyList<NativeFontFace> Latin);

/// <summary>
/// Native receives a fully classified Connector. PrimitiveVerticalLine carries
/// only final rectangles and color; Glyph additionally carries the measured
/// glyph inputs needed by the shared text rasterizer.
/// </summary>
public sealed record NativeConnectorInfoBarItem(
    string Id,
    ContentPixelRect Bounds,
    ContentPixelRect ClipBounds,
    NativeConnectorRenderKind RenderKind,
    ArgbColor Color,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Symbol,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? FontPath,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? FontSizePx,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    int FontFaceIndex = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    bool AutoForeground = false)
    : NativeInfoBarItem(Id, Bounds, ClipBounds);

public sealed record NativeDividerInfoBarItem(
    string Id,
    ContentPixelRect Bounds,
    ContentPixelRect ClipBounds,
    ArgbColor Color,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    NativeRectangleDecoration? Decoration = null)
    : NativeInfoBarItem(Id, Bounds, ClipBounds);

/// <summary>Optional internal rectangle paint; stroke lies wholly inside Bounds.</summary>
public sealed record NativeRectangleDecoration(
    double CornerRadiusPx = 0,
    double StrokeWidthPx = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    ArgbColor? StrokeColor = null);

/// <summary>
/// Native's immutable Logo input. The resource path, format, and intrinsic
/// size were resolved by Managed's LogoRegistry; Native does not discover or
/// reinterpret a template asset ID.
/// </summary>
public sealed record NativeResolvedLogo(
    string AssetId,
    string ResourcePath,
    NativeLogoFormat Format,
    NativeLogoIntrinsicSize IntrinsicSize)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Opacity
    {
        get;
        init;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ArgbColor? TintColor
    {
        get;
        init;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AutoForeground
    {
        get;
        init;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PreserveColor
    {
        get;
        init;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeLogoResource? BlackVariant
    {
        get;
        init;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeLogoResource? WhiteVariant
    {
        get;
        init;
    }
}

public sealed record NativeLogoIntrinsicSize(decimal WidthPx, decimal HeightPx);

public sealed record NativeLogoResource(
    string ResourcePath,
    NativeLogoFormat Format,
    NativeLogoIntrinsicSize IntrinsicSize);

/// <summary>
/// Managed build diagnostics intentionally stay outside the JSON payload.
/// </summary>
public sealed record NativeRenderRequestBuildResult(
    NativeRenderRequest Request,
    IReadOnlyList<FontRegistryWarning> Warnings);

/// <summary>
/// The composition-only payload used by synchronous Native preview rendering.
/// It shares the exact resolved plan semantics of export requests while omitting
/// file-output settings that Preview does not use.
/// </summary>
public sealed record NativePreviewCompositionBuildResult(
    NativeCompositionPlan Composition,
    IReadOnlyList<FontRegistryWarning> Warnings);

/// <summary>
/// Legacy logical resource shape retained only for source compatibility with
/// callers outside the v8 Logo request path.
/// </summary>
public sealed record NativeAssetReference(string Id, AssetKind Kind, string? Variant);
