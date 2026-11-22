namespace Parergon.App.Models.Images;

/// <summary>
/// Only source-image facts that affect thumbnail pixels participate in this
/// key. Template, preview level, viewport, and runtime overrides are excluded.
/// </summary>
public readonly record struct ThumbnailKey(
    string ImageIdentity,
    ImageFileVersion ImageVersion,
    int TargetLongEdge,
    ThumbnailColorConfiguration ColorConfiguration);

public enum ThumbnailColorConfiguration
{
    SourceIccToSrgb = 1,
}

public enum ThumbnailPriority
{
    Selected    = 0,
    Visible     = 1,
    NearVisible = 2,
    Remaining   = 3,
}

public enum ThumbnailState
{
    Placeholder,
    Loading,
    Ready,
    Failed,
}
