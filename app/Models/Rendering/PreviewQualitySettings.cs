namespace Parergon.App.Models.Rendering;

/// <summary>
/// Central configuration for preview quality tier selection. The current
/// values are intentionally conservative defaults and may be benchmark-tuned.
/// </summary>
public sealed class PreviewQualitySettings
{
    public static IReadOnlyList<PreviewProxyLevel> DefaultLevels
    {
        get;
    } =
    [
        PreviewProxyLevel.LongEdge1024,
        PreviewProxyLevel.LongEdge1536,
        PreviewProxyLevel.LongEdge2048,
        PreviewProxyLevel.LongEdge3072,
        PreviewProxyLevel.LongEdge4096,
        PreviewProxyLevel.LongEdge6144,
        PreviewProxyLevel.Original,
    ];

    public double OversamplingFactor
    {
        get;
        init;
    } = 1.25d;

    public double UpgradeHysteresisFactor
    {
        get;
        init;
    } = 1.10d;

    public double DowngradeHysteresisFactor
    {
        get;
        init;
    } = 0.70d;

    public TimeSpan DowngradeDelay
    {
        get;
        init;
    } = TimeSpan.FromMilliseconds(250);

    public TimeSpan TemplateDebounce
    {
        get;
        init;
    } = TimeSpan.FromMilliseconds(75);

    public IReadOnlyList<PreviewProxyLevel> Levels
    {
        get;
        init;
    } = DefaultLevels;
}
