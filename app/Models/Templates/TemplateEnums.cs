namespace Parergon.App.Models.Templates;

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

public enum MissingMetadataBehavior {
    Hide,
    Fallback,
}
