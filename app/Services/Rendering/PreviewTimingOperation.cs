using System.Diagnostics;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Rendering;

/// <summary>One timing operation follows the request across UI and worker continuations.</summary>
internal sealed class PreviewTimingOperation(
    PreviewPerformanceDiagnostics owner,
    long id,
    string kind,
    string templateId,
    bool resumedSession) : IDisposable
{
    private static readonly AsyncLocal<Ambient?>                        Current    = new();
    private readonly        object                                      _sync      = new();
    private readonly        Dictionary<string, (int Calls, long Ticks)> _stages    = new(StringComparer.Ordinal);
    private readonly        long                                        _started   = Stopwatch.GetTimestamp();
    private readonly        DateTimeOffset                              _startedAt = DateTimeOffset.UtcNow;
    private                 bool                                        _completed;
    private                 bool                                        _handedOff;
    private                 long                                        _checkpoint = Stopwatch.GetTimestamp();
    private                 int                                         _sourceWidth;
    private                 int                                         _sourceHeight;
    private                 string?                                     _proxyLevel;
    private                 bool?                                       _proxyReused;
    private                 PreviewLayerTiming?                         _layers;
    private                 PreviewNativeTiming?                        _native;

    public static bool HasCurrent => Current.Value is not null;

    public static Measurement MeasureCurrent(string stage) => Current.Value is { } current
        ? new Measurement(current.Operation, $"{current.Prefix}.{stage}")
        : default;

    public static void RecordCurrentProxyReuse(bool reused) => Current.Value?.Operation.SetProxyReused(reused);

    public static void RecordCurrentLayers(PreviewLayerTiming layers)
    {
        if (Current.Value is { } current)
        {
            current.Operation._layers = layers;
        }
    }

    public static void RecordCurrentNative(PreviewNativeTiming native)
    {
        if (Current.Value is { } current)
        {
            current.Operation._native = native;
        }
    }

    public static ContextScope? EnterCurrent(string prefix) => Current.Value?.Operation.Enter(prefix);
    public Measurement Measure(string stage) => new(this, stage);
    public ContextScope Enter(string prefix) => new(this, prefix);

    public void Checkpoint(string stage)
    {
        var started = _checkpoint;
        _checkpoint = Stopwatch.GetTimestamp();
        Add(stage, started);
    }

    public void RecordElapsed(string stage, long started) => Add(stage, started);
    public void HandOff() => _handedOff = true;

    public void Dispose()
    {
        if (!_handedOff)
        {
            Complete("not-queued");
        }
    }

    public void SetSource(RasterImageSize sourceSize, PreviewProxyLevel proxyLevel)
    {
        _sourceWidth  = sourceSize.Width;
        _sourceHeight = sourceSize.Height;
        _proxyLevel   = proxyLevel.ToString();
    }

    public void SetProxyReused(bool reused) => _proxyReused = reused;

    public void Complete(string outcome, Exception? failure = null)
    {
        PreviewTimingReport report;
        lock (_sync)
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
            report = new PreviewTimingReport(id, _startedAt, kind, templateId, resumedSession, outcome,
                Stopwatch.GetElapsedTime(_started).TotalMilliseconds, _sourceWidth, _sourceHeight,
                _proxyLevel, _proxyReused, failure?.GetType().Name,
                Array.AsReadOnly(_stages.Select(pair => new PreviewStageTiming(pair.Key, pair.Value.Calls,
                    TimeSpan.FromSeconds((double)pair.Value.Ticks / Stopwatch.Frequency).TotalMilliseconds)).ToArray()))
            {
                Layers = _layers, Native = _native,
            };
        }

        owner.Publish(report);
    }

    private void Add(string stage, long started)
    {
        var elapsed = Stopwatch.GetTimestamp() - started;
        lock (_sync)
        {
            if (!_completed)
            {
                var previous = _stages.GetValueOrDefault(stage);
                _stages[stage] = (previous.Calls + 1, previous.Ticks + elapsed);
            }
        }
    }

    internal readonly struct Measurement : IDisposable
    {
        private readonly PreviewTimingOperation? _operation;
        private readonly string                  _stage;
        private readonly long                    _started;

        public Measurement(PreviewTimingOperation? operation, string stage)
        {
            _operation = operation;
            _stage     = stage;
            _started   = operation is null ? 0 : Stopwatch.GetTimestamp();
        }

        public void Dispose() => _operation?.Add(_stage, _started);
    }

    internal readonly struct ContextScope : IDisposable
    {
        private readonly Ambient? _previous;

        public ContextScope(PreviewTimingOperation operation, string prefix)
        {
            _previous     = Current.Value;
            Current.Value = new Ambient(operation, prefix);
        }

        public void Dispose() => Current.Value = _previous;
    }

    private sealed record Ambient(PreviewTimingOperation Operation, string Prefix);
}
