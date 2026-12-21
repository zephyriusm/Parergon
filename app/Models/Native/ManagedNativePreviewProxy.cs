using System.Threading;
using Parergon.App.Services.Native;

namespace Parergon.App.Models.Native;

/// <summary>
/// Managed unique owner of one Native prepared source proxy. It exposes only
/// metadata; Native pixels and the proxy handle remain inaccessible to callers.
/// </summary>
public sealed class ManagedNativePreviewProxy : IDisposable
{
    private SafePreviewProxyHandle? _proxyHandle;

    internal ManagedNativePreviewProxy(NativePreviewProxyRaw raw, SafePreviewProxyHandle proxyHandle)
        : this(raw, ValidateForConstruction(raw, proxyHandle), default(ValidatedMarker))
    {
    }

    private ManagedNativePreviewProxy(
        NativePreviewProxyRaw raw,
        SafePreviewProxyHandle proxyHandle,
        ValidatedMarker _)
    {
        ValidateHandle(proxyHandle);
        Width              = raw.Width;
        Height             = raw.Height;
        SourceImageFormat  = raw.SourceImageFormat;
        ColorConfiguration = raw.ColorConfiguration;
        _proxyHandle       = proxyHandle;
    }

    internal static ManagedNativePreviewProxy CreateValidated(
        NativePreviewProxyRaw raw,
        SafePreviewProxyHandle proxyHandle) => new(raw, proxyHandle, default(ValidatedMarker));

    private static SafePreviewProxyHandle ValidateForConstruction(
        NativePreviewProxyRaw raw,
        SafePreviewProxyHandle proxyHandle)
    {
        ValidateHandle(proxyHandle);
        if (!NativePreviewProxyValidator.TryValidate(raw, out var error))
        {
            throw new ArgumentException($"Native preview proxy violates the ABI contract: {error}", nameof(raw));
        }

        return proxyHandle;
    }

    private static void ValidateHandle(SafePreviewProxyHandle proxyHandle)
    {
        ArgumentNullException.ThrowIfNull(proxyHandle);
        if (proxyHandle.IsInvalid)
        {
            throw new ArgumentException("The Native preview proxy handle cannot be null.", nameof(proxyHandle));
        }
    }

    private readonly struct ValidatedMarker;

    public uint Width
    {
        get;
    }

    public uint Height
    {
        get;
    }

    public NativePreviewSourceImageFormat SourceImageFormat
    {
        get;
    }

    public NativePreviewColorConfiguration ColorConfiguration
    {
        get;
    }

    public bool IsDisposed => Volatile.Read(ref _proxyHandle) is null;

    internal ManagedNativePreviewFrame CreateFrame(IntPtr compositionJsonUtf8, ulong compositionJsonSize) =>
        CreateFrame(compositionJsonUtf8, compositionJsonSize, false, out _);

    internal ManagedNativePreviewFrame CreateFrame(
        IntPtr compositionJsonUtf8, ulong compositionJsonSize, bool useLayeredPreview,
        out NativePreviewLayerStatisticsRaw statistics) =>
        CreateFrame(compositionJsonUtf8, compositionJsonSize, useLayeredPreview, false, out statistics, out _);

    internal ManagedNativePreviewFrame CreateDiagnosticFrame(
        IntPtr compositionJsonUtf8, ulong compositionJsonSize, bool useLayeredPreview,
        out NativePreviewDiagnosticsV2Raw diagnostics) =>
        CreateFrame(compositionJsonUtf8, compositionJsonSize, useLayeredPreview, true, out _, out diagnostics);

    internal ManagedNativePreviewFrame CreateRawFrame(uint targetLongEdge = 0)
    {
        var proxyHandle = Volatile.Read(ref _proxyHandle)
                          ?? throw new ObjectDisposedException(nameof(ManagedNativePreviewProxy));
        var addReferenceSucceeded = false;
        try
        {
            proxyHandle.DangerousAddRef(ref addReferenceSucceeded);
            if (proxyHandle.IsInvalid)
            {
                throw new ObjectDisposedException(nameof(ManagedNativePreviewProxy));
            }

            var request = new NativePreviewProxyRawFrameRequestRaw
            {
                ProxyHandle    = proxyHandle.DangerousGetHandle(),
                TargetLongEdge = targetLongEdge,
            };
            return ManagedNativePreviewFrameFactory.CreateRawPreviewFrameFromProxy(in request);
        }
        finally
        {
            if (addReferenceSucceeded)
            {
                proxyHandle.DangerousRelease();
            }
        }
    }

    private ManagedNativePreviewFrame CreateFrame(
        IntPtr compositionJsonUtf8, ulong compositionJsonSize, bool useLayeredPreview, bool collectDiagnostics,
        out NativePreviewLayerStatisticsRaw statistics, out NativePreviewDiagnosticsV2Raw diagnostics)
    {
        statistics  = default;
        diagnostics = default;
        if (compositionJsonUtf8 == IntPtr.Zero || compositionJsonSize == 0)
        {
            throw new ArgumentException("Preview composition JSON must be non-empty.", nameof(compositionJsonUtf8));
        }

        var proxyHandle = Volatile.Read(ref _proxyHandle)
                          ?? throw new ObjectDisposedException(nameof(ManagedNativePreviewProxy));
        var addReferenceSucceeded = false;
        try
        {
            proxyHandle.DangerousAddRef(ref addReferenceSucceeded);
            if (proxyHandle.IsInvalid)
            {
                throw new ObjectDisposedException(nameof(ManagedNativePreviewProxy));
            }

            var request = new NativePreviewProxyRenderRequestRaw
            {
                ProxyHandle         = proxyHandle.DangerousGetHandle(),
                CompositionJsonUtf8 = compositionJsonUtf8,
                CompositionJsonSize = compositionJsonSize,
            };
            if (collectDiagnostics)
            {
                var frame = ManagedNativePreviewFrameFactory.CreateDiagnosticPreviewFrameV2FromProxy(
                    in request, useLayeredPreview, out diagnostics);
                statistics = diagnostics.Preview.Layers;
                return frame;
            }

            return useLayeredPreview
                ? ManagedNativePreviewFrameFactory.CreateLayeredPreviewFrameFromProxy(in request, out statistics)
                : ManagedNativePreviewFrameFactory.CreatePreviewFrameFromProxy(in request);
        }
        finally
        {
            if (addReferenceSucceeded)
            {
                proxyHandle.DangerousRelease();
            }
        }
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _proxyHandle, null)?.Dispose();
    }
}
