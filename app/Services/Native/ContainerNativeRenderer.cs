using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Services.Native;

/// <summary>
/// Runs the same captured physical composition through oriented Preview and Export.
/// Gallery and Studio use this renderer without the legacy EffectiveTemplate builder.
/// </summary>
public sealed class ContainerNativeRenderer(
    NativeRenderContractSerializer serializer,
    NativeImageExportWriter exporter,
    PreviewPerformanceDiagnostics? diagnostics = null,
    PreviewLevelSelector? levelSelector = null) : IDisposable
{
    private const int  MaxCachedProxies    = 4;
    private const long MaxCachedProxyBytes = 128L * 1024 * 1024;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly NativeRenderContractSerializer _serializer =
        serializer ?? throw new ArgumentNullException(nameof(serializer));

    private readonly NativeImageExportWriter _exporter = exporter ?? throw new ArgumentNullException(nameof(exporter));

    private readonly PreviewPerformanceDiagnostics _diagnostics =
        diagnostics ?? PreviewPerformanceDiagnostics.Disabled;

    private readonly PreviewLevelSelector _levelSelector =
        levelSelector ?? new PreviewLevelSelector(new PreviewQualitySettings());

    private readonly object                       _proxyLock = new();
    private readonly LinkedList<CachedProxyEntry> _proxyLru  = new();
    private          long                         _cachedProxyBytes;
    private          int                          _proxyCreationCount;
    private          bool                         _disposed;

    internal bool? LayeredPreviewOverride
    {
        get;
        set;
    }

    internal bool UseLayeredPreview =>
        LayeredPreviewOverride
        ?? ParseLayeredPreviewSetting(Environment.GetEnvironmentVariable("PARERGON_PREVIEW_LAYERS"));

    internal static bool ParseLayeredPreviewSetting(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return true;
        }

        return !string.Equals(trimmed, "0", StringComparison.Ordinal)
               && !string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase);
    }

    internal int ProxyCreationCount => Volatile.Read(ref _proxyCreationCount);

    internal int CachedProxyCount
    {
        get
        {
            lock (_proxyLock)
            {
                return _proxyLru.Count;
            }
        }
    }

    public WriteableBitmap RenderPreview(ContainerNativePlan plan, LoadedImage source,
        CancellationToken cancellationToken = default)
    {
        return RenderPreview(plan, source, maximumLongEdge: 0, cancellationToken);
    }

    public WriteableBitmap RenderPreview(ContainerNativePlan plan, LoadedImage source, int maximumLongEdge,
        CancellationToken cancellationToken = default)
    {
        return RenderPreviewCore(plan, source, new PreviewRenderTarget.FullCanvas(maximumLongEdge),
            preferredProxyLevel: null, recordDiagnostics: true, cancellationToken);
    }

    public WriteableBitmap RenderPreview(ContainerNativePlan plan, LoadedImage source, PreviewRenderTarget target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        return RenderPreviewCore(plan, source, target, preferredProxyLevel: null, recordDiagnostics: true,
            cancellationToken);
    }

    public WriteableBitmap RenderRawPreview(LoadedImage source, int maximumLongEdge = 0, double renderScaling = 1d,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (maximumLongEdge < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumLongEdge));
        }

        if (source.Metadata.Orientation is not (null or >= 1 and <= 8))
        {
            throw new ContainerLayoutException("source.orientation",
                "Source orientation must be EXIF 1 through 8 or absent.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        EnsureNativeContract();

        var oriented       = PreviewImageGeometry.GetOrientedPixelSize(source);
        var sourceLongEdge = Math.Max(oriented.Width, oriented.Height);
        PreviewProxyLevel level;
        if (maximumLongEdge <= 0 || maximumLongEdge >= sourceLongEdge)
        {
            level = PreviewProxyLevel.Original;
        }
        else
        {
            var requirement = new PreviewResolutionRequirement(true, (double)maximumLongEdge / sourceLongEdge,
                maximumLongEdge, maximumLongEdge, maximumLongEdge);
            level = _levelSelector.Select(requirement, sourceLongEdge, currentLevel: null);
        }

        using var lease = AcquireProxy(source, level);
        cancellationToken.ThrowIfCancellationRequested();
        using var frame = lease.Proxy.CreateRawFrame((uint)maximumLongEdge);
        cancellationToken.ThrowIfCancellationRequested();
        return NativePreviewFrameBitmapBridge.Create(frame, renderScaling);
    }

    internal PreviewProxyLevel SelectProxyLevel(ContainerNativePlan plan, int maximumLongEdge) =>
        SelectProxyLevel(plan, new PreviewRenderTarget.FullCanvas(maximumLongEdge));

    internal PreviewProxyLevel SelectProxyLevel(ContainerNativePlan plan, PreviewRenderTarget target)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(target);
        if (plan.Composition.Photo is null)
        {
            return PreviewProxyLevel.Original;
        }

        var sourceW        = plan.OutputContext.OrientedSourceSize.Width;
        var sourceH        = plan.OutputContext.OrientedSourceSize.Height;
        var sourceLongEdge = Math.Max(sourceW, sourceH);
        if (sourceLongEdge <= 0)
        {
            return PreviewProxyLevel.Original;
        }

        var cropW = plan.Composition.Photo.SourceCrop?.Width ?? 1d;
        var cropH = plan.Composition.Photo.SourceCrop?.Height ?? 1d;

        int ComputeEffectiveSourceLongEdge(double reqPhotoW, double reqPhotoH)
        {
            var scaleX = reqPhotoW / (sourceW * cropW);
            var scaleY = reqPhotoH / (sourceH * cropH);
            var needed = (int)Math.Ceiling(sourceLongEdge * Math.Max(scaleX, scaleY));
            return Math.Clamp(needed, 1, sourceLongEdge);
        }

        if (target is PreviewRenderTarget.Viewport viewportTarget)
        {
            var projection = ContainerPreviewPlanProjector.ProjectViewport(plan, viewportTarget);
            if (projection.RequiredPhotoSize is not { } reqSize)
            {
                return PreviewProxyLevel.LongEdge1024;
            }

            var effectiveLong = ComputeEffectiveSourceLongEdge(reqSize.Width, reqSize.Height);
            var vpReq = new PreviewResolutionRequirement(true, (double)effectiveLong / sourceLongEdge,
                effectiveLong, effectiveLong, effectiveLong);
            return _levelSelector.Select(vpReq, sourceLongEdge, currentLevel: null);
        }

        var maximumLongEdge = ((PreviewRenderTarget.FullCanvas)target).MaximumLongEdge;
        if (maximumLongEdge <= 0)
        {
            return PreviewProxyLevel.Original;
        }

        var canvasLongEdge = Math.Max(plan.Composition.Layout.CanvasSize.Width,
            plan.Composition.Layout.CanvasSize.Height);
        if (canvasLongEdge <= 0)
        {
            return PreviewProxyLevel.Original;
        }

        var displayScale = Math.Min(1d, (double)maximumLongEdge / canvasLongEdge);
        var imageBounds  = plan.Composition.Layout.ImageBounds;
        var effectiveReq = ComputeEffectiveSourceLongEdge(imageBounds.Width * displayScale,
            imageBounds.Height * displayScale);
        if (effectiveReq >= sourceLongEdge)
        {
            return PreviewProxyLevel.Original;
        }

        var requirement = new PreviewResolutionRequirement(true, (double)effectiveReq / sourceLongEdge,
            effectiveReq, effectiveReq, effectiveReq);
        return _levelSelector.Select(requirement, sourceLongEdge, currentLevel: null);
    }

    internal WriteableBitmap RenderPreviewCore(ContainerNativePlan plan, LoadedImage source, int maximumLongEdge,
        PreviewProxyLevel? preferredProxyLevel, bool recordDiagnostics, CancellationToken cancellationToken) =>
        RenderPreviewCore(plan, source, new PreviewRenderTarget.FullCanvas(maximumLongEdge),
            preferredProxyLevel, recordDiagnostics, cancellationToken);

    internal WriteableBitmap RenderPreviewCore(ContainerNativePlan plan, LoadedImage source,
        PreviewRenderTarget target, PreviewProxyLevel? preferredProxyLevel, bool recordDiagnostics,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        ValidateSource(plan, source);
        cancellationToken.ThrowIfCancellationRequested();
        EnsureNativeContract();

        if (target is PreviewRenderTarget.FullCanvas fullTarget && fullTarget.MaximumLongEdge < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(target));
        }

        var collectDiagnostics = recordDiagnostics && PreviewTimingOperation.HasCurrent;

        var effectiveLevel = (target is PreviewRenderTarget.FullCanvas { MaximumLongEdge: <= 0 }
                              || plan.Composition.Photo is null)
            ? PreviewProxyLevel.Original
            : preferredProxyLevel ?? SelectProxyLevel(plan, target);

        using var lease = AcquireProxyForRender(source, effectiveLevel, collectDiagnostics);
        cancellationToken.ThrowIfCancellationRequested();

        var    proxySize = new RasterImageSize(checked((int)lease.Proxy.Width), checked((int)lease.Proxy.Height));
        byte[] composition;
        double renderScaling;
        using (collectDiagnostics ? PreviewTimingOperation.MeasureCurrent("composition_scale_serialize") : default)
        {
            switch (target)
            {
                case PreviewRenderTarget.Viewport viewport:
                    var projected = ContainerPreviewPlanProjector.ProjectViewport(plan, viewport);
                    composition   = _serializer.SerializeCompositionUtf8(projected.Composition);
                    renderScaling = viewport.RenderScaling;
                    break;
                case PreviewRenderTarget.FullCanvas full:
                    composition = _serializer.SerializeCompositionUtf8(
                        ContainerPreviewPlanProjector.ProjectFullCanvas(plan, full.MaximumLongEdge, proxySize));
                    renderScaling = full.RenderScaling;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(target));
            }
        }

        var useLayers      = UseLayeredPreview;
        var compositionPin = default(GCHandle);
        try
        {
            compositionPin = GCHandle.Alloc(composition, GCHandleType.Pinned);
            using var frame = CreateNativeFrame(lease.Proxy, compositionPin.AddrOfPinnedObject(),
                (ulong)composition.Length, useLayers, collectDiagnostics);
            cancellationToken.ThrowIfCancellationRequested();
            using (collectDiagnostics ? PreviewTimingOperation.MeasureCurrent("bitmap_copy") : default)
            {
                return NativePreviewFrameBitmapBridge.Create(frame, renderScaling);
            }
        }
        finally
        {
            if (compositionPin.IsAllocated)
            {
                compositionPin.Free();
            }
        }
    }

    private static ManagedNativePreviewFrame CreateNativeFrame(ManagedNativePreviewProxy proxy,
        IntPtr compositionPtr, ulong compositionSize, bool useLayers, bool collectDiagnostics)
    {
        if (!collectDiagnostics)
        {
            return proxy.CreateFrame(compositionPtr, compositionSize, useLayers, out _);
        }

        var frame = proxy.CreateDiagnosticFrame(compositionPtr, compositionSize, useLayers, out var diagnostics);
        PreviewTimingOperation.RecordCurrentNative(diagnostics.ToTiming());
        if (useLayers)
        {
            var layers = diagnostics.Preview.Layers;
            PreviewTimingOperation.RecordCurrentLayers(new PreviewLayerTiming(
                layers.BaseReused != 0,
                layers.CachedPixelBytes,
                layers.CachedBases,
                layers.BaseRenderMicroseconds / 1000d,
                layers.ContentRenderMicroseconds / 1000d));
        }

        return frame;
    }

    private ProxyLease AcquireProxyForRender(LoadedImage source, PreviewProxyLevel level, bool collectDiagnostics)
    {
        using (collectDiagnostics ? PreviewTimingOperation.MeasureCurrent("proxy_acquire") : default)
        {
            var lease = AcquireProxy(source, level);
            if (collectDiagnostics)
            {
                PreviewTimingOperation.RecordCurrentProxyReuse(lease.Reused);
            }

            return lease;
        }
    }

    private ProxyLease AcquireProxy(LoadedImage source, PreviewProxyLevel requestedLevel)
    {
        var fullPath    = Path.GetFullPath(source.SourcePath);
        var orientation = (int)NativeImageOrientationMapper.Map(source.Metadata.Orientation);
        var file        = new FileInfo(fullPath);

        CachedProxyEntry?                hitEntry       = null;
        List<ManagedNativePreviewProxy>? staleToDispose = null;
        lock (_proxyLock)
        {
            if (_disposed)
            {
                return CreateEphemeralLease(source, requestedLevel);
            }

            if (file.Exists)
            {
                var length        = file.Length;
                var lastWriteTick = file.LastWriteTimeUtc.Ticks;
                EvictStaleFileVersionsLocked(fullPath, length, lastWriteTick, out staleToDispose);

                var exactKey = new ProxyCacheKey(fullPath, length, lastWriteTick, source.Format, orientation,
                    requestedLevel);
                var hitNode = FindNodeLocked(exactKey);

                // 若请求的不是原始分辨率且缓存中已有同文件更清晰代理，直接复用以避免二次解码。
                if (hitNode is null && requestedLevel != PreviewProxyLevel.Original)
                {
                    hitNode = FindBestHigherResolutionNodeLocked(fullPath, length, lastWriteTick,
                        source.Format, orientation, requestedLevel);
                }

                if (hitNode is not null)
                {
                    _proxyLru.Remove(hitNode);
                    _proxyLru.AddFirst(hitNode);
                    hitNode.Value.ActiveRentals++;
                    hitEntry = hitNode.Value;
                }
            }
        }

        DisposeRange(staleToDispose);
        if (hitEntry is not null)
        {
            return new ProxyLease(this, hitEntry, reused: true);
        }

        var created = CreateOrientedProxy(source, requestedLevel);
        if (!file.Exists)
        {
            var transientEntry = new CachedProxyEntry(default, created, 0) { ActiveRentals = 1, Evicted = true, };
            return new ProxyLease(this, transientEntry, reused: false);
        }

        var entryKey = new ProxyCacheKey(fullPath, file.Length, file.LastWriteTimeUtc.Ticks,
            source.Format, orientation, requestedLevel);
        var                              estimatedBytes = EstimateProxyBytes(created);
        CachedProxyEntry?                selectedEntry  = null;
        bool                             reused         = false;
        ManagedNativePreviewProxy?       redundantProxy = null;
        List<ManagedNativePreviewProxy>? evictedProxies = null;

        lock (_proxyLock)
        {
            if (_disposed || estimatedBytes > MaxCachedProxyBytes)
            {
                selectedEntry = new CachedProxyEntry(entryKey, created, estimatedBytes)
                {
                    ActiveRentals = 1, Evicted = true,
                };
            }
            else
            {
                var existing = FindNodeLocked(entryKey);
                if (existing is not null)
                {
                    redundantProxy = created;
                    _proxyLru.Remove(existing);
                    _proxyLru.AddFirst(existing);
                    existing.Value.ActiveRentals++;
                    selectedEntry = existing.Value;
                    reused        = true;
                }
                else
                {
                    var entry = new CachedProxyEntry(entryKey, created, estimatedBytes) { ActiveRentals = 1, };
                    _proxyLru.AddFirst(entry);
                    _cachedProxyBytes += estimatedBytes;
                    selectedEntry     =  entry;

                    while (_proxyLru.Count > MaxCachedProxies || _cachedProxyBytes > MaxCachedProxyBytes)
                    {
                        var tail = _proxyLru.Last;
                        if (tail is null)
                        {
                            break;
                        }

                        _proxyLru.RemoveLast();
                        _cachedProxyBytes  -= tail.Value.EstimatedBytes;
                        tail.Value.Evicted =  true;
                        if (tail.Value.ActiveRentals == 0)
                        {
                            evictedProxies ??= [];
                            evictedProxies.Add(tail.Value.Proxy);
                        }
                    }
                }
            }
        }

        redundantProxy?.Dispose();
        DisposeRange(evictedProxies);
        return new ProxyLease(this, selectedEntry, reused);
    }

    private ProxyLease CreateEphemeralLease(LoadedImage source, PreviewProxyLevel level)
    {
        var proxy = CreateOrientedProxy(source, level);
        var entry = new CachedProxyEntry(default, proxy, 0) { ActiveRentals = 1, Evicted = true, };
        return new ProxyLease(this, entry, reused: false);
    }

    private LinkedListNode<CachedProxyEntry>? FindNodeLocked(ProxyCacheKey key)
    {
        for (var node = _proxyLru.First; node is not null; node = node.Next)
        {
            if (node.Value.Key.Equals(key))
            {
                return node;
            }
        }

        return null;
    }

    private LinkedListNode<CachedProxyEntry>? FindBestHigherResolutionNodeLocked(string fullPath, long length,
        long lastWriteUtcTicks, ImageFileFormat format, int orientation, PreviewProxyLevel requestedLevel)
    {
        LinkedListNode<CachedProxyEntry>? best = null;
        for (var node = _proxyLru.First; node is not null; node = node.Next)
        {
            var candidateKey = node.Value.Key;
            if (!PathComparer.Equals(candidateKey.FullPath, fullPath)
                || candidateKey.FileLength != length
                || candidateKey.LastWriteUtcTicks != lastWriteUtcTicks
                || candidateKey.Format != format
                || candidateKey.Orientation != orientation)
            {
                continue;
            }

            if (candidateKey.Level != PreviewProxyLevel.Original && (int)candidateKey.Level < (int)requestedLevel)
            {
                continue;
            }

            if (best is null)
            {
                best = node;
                continue;
            }

            // 优先匹配分辨率更接近需求档位的代理，避免不必要的高像素渲染成本。
            var bestIsOriginal      = best.Value.Key.Level == PreviewProxyLevel.Original;
            var candidateIsOriginal = candidateKey.Level == PreviewProxyLevel.Original;
            if (bestIsOriginal && !candidateIsOriginal)
            {
                best = node;
            }
            else if (!bestIsOriginal && !candidateIsOriginal && (int)candidateKey.Level < (int)best.Value.Key.Level)
            {
                best = node;
            }
        }

        return best;
    }

    private void EvictStaleFileVersionsLocked(string fullPath, long length, long lastWriteUtcTicks,
        out List<ManagedNativePreviewProxy>? toDispose)
    {
        toDispose = null;
        for (var node = _proxyLru.First; node is not null;)
        {
            var next = node.Next;
            var key  = node.Value.Key;
            if (PathComparer.Equals(key.FullPath, fullPath)
                && (key.FileLength != length || key.LastWriteUtcTicks != lastWriteUtcTicks))
            {
                _proxyLru.Remove(node);
                _cachedProxyBytes  -= node.Value.EstimatedBytes;
                node.Value.Evicted =  true;
                if (node.Value.ActiveRentals == 0)
                {
                    toDispose ??= [];
                    toDispose.Add(node.Value.Proxy);
                }
            }

            node = next;
        }
    }

    private void ReleaseLease(CachedProxyEntry entry)
    {
        ManagedNativePreviewProxy? toDispose = null;
        lock (_proxyLock)
        {
            entry.ActiveRentals = Math.Max(0, entry.ActiveRentals - 1);
            if (entry.ActiveRentals == 0 && entry.Evicted)
            {
                toDispose = entry.Proxy;
            }
        }

        toDispose?.Dispose();
    }

    private static void DisposeRange(List<ManagedNativePreviewProxy>? proxies)
    {
        if (proxies is null)
        {
            return;
        }

        foreach (var proxy in proxies)
        {
            proxy.Dispose();
        }
    }

    private static long EstimateProxyBytes(ManagedNativePreviewProxy proxy) =>
        (long)proxy.Width * proxy.Height * 4L;

    private ManagedNativePreviewProxy CreateOrientedProxy(LoadedImage source, PreviewProxyLevel targetLevel)
    {
        var path = Encoding.UTF8.GetBytes(Path.GetFullPath(source.SourcePath));
        var pin  = GCHandle.Alloc(path, GCHandleType.Pinned);
        try
        {
            var request = new NativePreviewProxyRequestRaw
            {
                SourceImageFormat = source.Format switch
                {
                    ImageFileFormat.Png => NativePreviewSourceImageFormat.Png,
                    ImageFileFormat.Jpeg => NativePreviewSourceImageFormat.Jpeg,
                    _ => throw new ContainerLayoutException("source.format", "Unsupported source format."),
                },
                Orientation        = NativeImageOrientationMapper.Map(source.Metadata.Orientation),
                ColorConfiguration = NativePreviewColorConfiguration.SourceIccToSrgb,
                TargetLongEdge     = (uint)targetLevel,
                SourcePathUtf8     = pin.AddrOfPinnedObject(),
                SourcePathSize     = (ulong)path.Length,
            };
            var proxy = ManagedNativePreviewProxyFactory.CreatePreviewProxy(in request);
            Interlocked.Increment(ref _proxyCreationCount);
            return proxy;
        }
        finally
        {
            pin.Free();
        }
    }

    public NativeRenderRequest CreateExportRequest(ContainerNativePlan plan, LoadedImage source,
        NativeOutputImage output)
    {
        ValidateSource(plan, source);
        ArgumentNullException.ThrowIfNull(output);
        return new NativeRenderRequest(NativeRenderContract.Version,
            new NativeInputImage(Path.GetFullPath(source.SourcePath), source.Format switch
            {
                ImageFileFormat.Png => NativeImageFormat.Png,
                ImageFileFormat.Jpeg => NativeImageFormat.Jpeg,
                _ => throw new ContainerLayoutException("source.format", "Unsupported source format."),
            }, plan.OutputContext.OrientedSourceSize), output with { Path = Path.GetFullPath(output.Path) },
            plan.Composition);
    }

    /// <summary>
    /// Exports the validation composition. OutputContext PPI participates in
    /// font geometry but is not yet written to output-file metadata.
    /// </summary>
    public void Export(ContainerNativePlan plan, LoadedImage source, NativeOutputImage output)
    {
        EnsureNativeContract();
        _exporter.Write(CreateExportRequest(plan, source, output), source.Metadata.Orientation);
    }

    public void Dispose()
    {
        List<ManagedNativePreviewProxy>? toDispose = null;
        lock (_proxyLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var entry in _proxyLru)
            {
                entry.Evicted = true;
                if (entry.ActiveRentals == 0)
                {
                    toDispose ??= [];
                    toDispose.Add(entry.Proxy);
                }
            }

            _proxyLru.Clear();
            _cachedProxyBytes = 0;
        }

        DisposeRange(toDispose);
    }

    // Preview transports bare composition JSON, so its existing ABI cannot
    // reject mismatched contract versions by envelope. Enforce exact Contract v12.
    internal static void EnsureNativeContract(Func<uint>? queryVersion = null)
    {
        uint version;
        try
        {
            version = (queryVersion ?? NativePreviewFrameInterop.GetNativeRenderContractVersion)();
        }
        catch (EntryPointNotFoundException error)
        {
            throw new NotSupportedException(
                $"Container rendering requires Native render contract version {NativeRenderContract.Version}; the loaded renderer does not expose its contract version.",
                error);
        }

        if (version != NativeRenderContract.Version)
        {
            throw new NotSupportedException(
                $"Container rendering requires Native render contract version {NativeRenderContract.Version}; the loaded renderer reports version {version}.");
        }
    }

    private static void ValidateSource(ContainerNativePlan plan, LoadedImage source)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(source);
        if (source.Metadata.Orientation is not (null or >= 1 and <= 8))
        {
            throw new ContainerLayoutException("source.orientation",
                "Source orientation must be EXIF 1 through 8 or absent.");
        }

        if (PreviewImageGeometry.GetOrientedPixelSize(source) != plan.OutputContext.OrientedSourceSize)
        {
            throw new ContainerLayoutException("source.pixelSize",
                "The source does not match the captured output context.");
        }
    }

    private readonly record struct ProxyCacheKey(
        string FullPath,
        long FileLength,
        long LastWriteUtcTicks,
        ImageFileFormat Format,
        int Orientation,
        PreviewProxyLevel Level) : IEquatable<ProxyCacheKey>
    {
        public bool Equals(ProxyCacheKey other) =>
            PathComparer.Equals(FullPath, other.FullPath)
            && FileLength == other.FileLength
            && LastWriteUtcTicks == other.LastWriteUtcTicks
            && Format == other.Format
            && Orientation == other.Orientation
            && Level == other.Level;

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(FullPath, PathComparer);
            hash.Add(FileLength);
            hash.Add(LastWriteUtcTicks);
            hash.Add(Format);
            hash.Add(Orientation);
            hash.Add(Level);
            return hash.ToHashCode();
        }
    }

    private sealed class CachedProxyEntry(
        ProxyCacheKey key,
        ManagedNativePreviewProxy proxy,
        long estimatedBytes)
    {
        public ProxyCacheKey Key
        {
            get;
        } = key;

        public ManagedNativePreviewProxy Proxy
        {
            get;
        } = proxy;

        public long EstimatedBytes
        {
            get;
        } = estimatedBytes;

        public int ActiveRentals
        {
            get;
            set;
        }

        public bool Evicted
        {
            get;
            set;
        }
    }

    private sealed class ProxyLease(ContainerNativeRenderer owner, CachedProxyEntry entry, bool reused) : IDisposable
    {
        private int _released;

        public ManagedNativePreviewProxy Proxy  => entry.Proxy;
        public bool                      Reused => reused;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                owner.ReleaseLease(entry);
            }
        }
    }
}
