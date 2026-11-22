namespace Parergon.App.Services.Images;

/// <summary>
/// Centralized safe first-pass values. They are deliberately independent from
/// Preview quality settings and can be tuned after measured filmstrip runs.
/// </summary>
public sealed class ThumbnailSettings
{
    public int ThumbnailLongEdge
    {
        get;
        init;
    } = 256;

    public int ThumbnailWorkerCount
    {
        get;
        init;
    } = 2;

    public int NearVisibleDistance
    {
        get;
        init;
    } = 8;

    public long CacheMaxBytes
    {
        get;
        init;
    } = 128L * 1024L * 1024L;

    public int CacheMaxEntries
    {
        get;
        init;
    } = 1024;
}
