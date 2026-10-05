namespace Watermark.App.Models.Templates;

public enum CoordinateSystem {
    Percent,
}

/// <summary>
/// The source-image dimension used only to scale visual design units. Geometry
/// percentages always resolve against their own physical axis.
/// </summary>
public enum VisualReference {
    LongEdge,
}

public enum FrameSizing {
    Fixed,
    Content,
}

public enum InfoBarLayoutKind {
    LabelValue,
}

public enum InfoBarSizeReference {
    ImageAxis,
    LongEdge,
}

public enum CanvasSide {
    Top,
    Right,
    Bottom,
    Left,
}

/// <summary>
/// The structural role occupied by one side of a template frame.
/// </summary>
public enum FrameSideType {
    Border,
    InfoBar,
    None,
}

/// <summary>
/// The canvas-relative anchor used by a template-defined overlay.
/// </summary>
public enum OverlayAnchor {
    TopLeft,
    TopCenter,
    TopRight,
    CenterLeft,
    Center,
    CenterRight,
    BottomLeft,
    BottomCenter,
    BottomRight,
}

public enum AssetKind {
    Logo,
    Icon,
    Font,
}

public enum InfoBarColumn {
    Left,
    Center,
    Right,
}

public enum CombinationDirection {
    Vertical,
}

public enum CombinationHorizontalAlignment {
    Start,
    Center,
    End,
}

/// <summary>
/// Native rendering category inferred by Managed code from a Connector symbol.
/// It is intentionally not a template JSON field.
/// </summary>
public enum ConnectorRenderKind {
    PrimitiveVerticalLine,
    Glyph,
}

public enum MissingMetadataBehavior {
    Hide,
    Fallback,
}
