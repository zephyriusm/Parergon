using Parergon.App.Models.Fonts;
using Parergon.App.Models.Native;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Logos;

namespace Parergon.App.Models.Rendering;

/// <summary>
/// Final Managed content plan for one concrete InfoBar placement. All Grid
/// coordinates and clipping are resolved before this data reaches Native.
/// </summary>
public sealed record ResolvedInfoBarRenderPlan(
    string Id,
    ArgbColor? BackgroundColor,
    IReadOnlyList<ResolvedInfoBarItem> Items);

public sealed record InfoBarPlanBuildResult(
    IReadOnlyList<ResolvedInfoBarRenderPlan> Plans,
    IReadOnlyList<FontRegistryWarning> Warnings);

/// <summary>
/// Common final pixels for one visible InfoBar item. Row, column, order, gap,
/// and logical visual sizing are deliberately absent from this Native-facing
/// representation.
/// </summary>
public abstract record ResolvedInfoBarItem(
    string Id,
    ContentPixelRect Bounds,
    ContentPixelRect ClipBounds);

/// <summary>
/// A logo with Managed-resolved final bounds and an application-owned resource
/// resolved by LogoRegistry. Native Contract v8 receives no registry lookup
/// work, only this final resource identity and its true intrinsic dimensions.
/// </summary>
public sealed record ResolvedLogoInfoBarItem(
    string Id,
    ContentPixelRect Bounds,
    ContentPixelRect ClipBounds,
    ResolvedLogo Logo)
    : ResolvedInfoBarItem(Id, Bounds, ClipBounds);

/// <summary>
/// Text already resolved from metadata and measured through the Native font
/// metrics API. Native receives only the final path, font size, bounds, and
/// clipping required to rasterize it.
/// </summary>
public sealed record ResolvedTextInfoBarItem(
    string Id,
    ContentPixelRect Bounds,
    ContentPixelRect ClipBounds,
    string Text,
    string FontPath,
    ArgbColor Color,
    double FontSizePx,
    int FontFaceIndex = 0,
    bool SyntheticItalic = false,
    bool SyntheticBold = false,
    bool AutoForeground = false,
    NativeFontFallbacks? FontFallbacks = null)
    : ResolvedInfoBarItem(Id, Bounds, ClipBounds);

public sealed record ResolvedConnectorInfoBarItem(
    string Id,
    ContentPixelRect Bounds,
    ContentPixelRect ClipBounds,
    ConnectorRenderKind RenderKind,
    ArgbColor Color,
    string? Symbol,
    string? FontPath,
    double? FontSizePx,
    int FontFaceIndex = 0,
    bool AutoForeground = false)
    : ResolvedInfoBarItem(Id, Bounds, ClipBounds);

/// <summary>
/// A primitive vertical divider. It is intentionally distinct from Connector,
/// whose semantic role is a Logo-to-Logo relation.
/// </summary>
public sealed record ResolvedDividerInfoBarItem(
    string Id,
    ContentPixelRect Bounds,
    ContentPixelRect ClipBounds,
    ArgbColor Color)
    : ResolvedInfoBarItem(Id, Bounds, ClipBounds);
