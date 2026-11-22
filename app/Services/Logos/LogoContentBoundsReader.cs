using System.Collections.Concurrent;
using Parergon.App.Models.Logos;
using Parergon.App.Services.Native;

namespace Parergon.App.Services.Logos;

/// <summary>
/// Measures untinted source content through the renderer's PNG/JPEG/SVG codecs.
/// File identity keeps the result stable across preview/export scales and tint changes.
/// </summary>
public sealed class LogoContentBoundsReader
{
    private const    int                                                             MaximumCacheEntries = 128;
    private readonly ConcurrentDictionary<CacheKey, Lazy<LogoVerticalContentBounds>> _cache              = new();

    public LogoVerticalContentBounds Read(ResolvedLogo logo)
    {
        ArgumentNullException.ThrowIfNull(logo);
        try
        {
            var file = new FileInfo(logo.AbsolutePath);
            var key = new CacheKey(file.FullName, logo.Format, logo.IntrinsicSize,
                file.Length, file.LastWriteTimeUtc.Ticks);
            if (_cache.Count >= MaximumCacheEntries && !_cache.ContainsKey(key))
            {
                _cache.Clear();
            }

            return _cache.GetOrAdd(key, static entry => new Lazy<LogoVerticalContentBounds>(
                () => Measure(entry), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return LogoVerticalContentBounds.Full;
        }
    }

    private static LogoVerticalContentBounds Measure(CacheKey key)
    {
        try
        {
            var status = NativeLogoMeasurementInterop.MeasureContentBounds(key.Path, key.Format,
                decimal.ToDouble(key.Size.WidthPx), decimal.ToDouble(key.Size.HeightPx),
                out var top, out var bottom);
            return status == 0 && double.IsFinite(top) && double.IsFinite(bottom)
                   && top >= 0d && bottom <= 1d && top < bottom
                ? new LogoVerticalContentBounds(top, bottom)
                : LogoVerticalContentBounds.Full;
        }
        catch (Exception exception) when (exception is DllNotFoundException
                                              or EntryPointNotFoundException or BadImageFormatException)
        {
            return LogoVerticalContentBounds.Full;
        }
    }

    private sealed record CacheKey(
        string Path,
        LogoFormat Format,
        LogoIntrinsicSize Size,
        long Length,
        long LastWriteTicks);
}
