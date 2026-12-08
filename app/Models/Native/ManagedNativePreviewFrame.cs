using System.Threading;
using Parergon.App.Services.Native;

namespace Parergon.App.Models.Native;

/// <summary>
/// Owns a validated Native preview frame for deterministic managed disposal.
/// It exposes metadata and the native data pointer, but never exposes the
/// ownership handle for manual release.
/// </summary>
public sealed class ManagedNativePreviewFrame : IDisposable
{
    private readonly IntPtr                  _data;
    private          SafePreviewFrameHandle? _frameHandle;

    internal ManagedNativePreviewFrame(NativePreviewFrameRaw raw, SafePreviewFrameHandle frameHandle)
        : this(raw, frameHandle, ValidateRawForConstruction(raw, frameHandle))
    {
    }

    private ManagedNativePreviewFrame(
        NativePreviewFrameRaw raw,
        SafePreviewFrameHandle frameHandle,
        ulong rowCopyBytes)
    {
        ValidateHandle(frameHandle);
        Width        = raw.Width;
        Height       = raw.Height;
        PixelFormat  = raw.PixelFormat;
        AlphaMode    = raw.AlphaMode;
        RowStride    = raw.RowStride;
        DataSize     = raw.DataSize;
        RowCopyBytes = rowCopyBytes;
        _data        = raw.Data;
        _frameHandle = frameHandle;
    }

    internal static ManagedNativePreviewFrame CreateValidated(
        NativePreviewFrameRaw raw,
        SafePreviewFrameHandle frameHandle,
        ulong rowCopyBytes) => new(raw, frameHandle, rowCopyBytes);

    private static ulong ValidateRawForConstruction(NativePreviewFrameRaw raw, SafePreviewFrameHandle frameHandle)
    {
        ValidateHandle(frameHandle);
        if (!NativePreviewFrameValidator.TryValidate(raw, out var rowCopyBytes, out _, out var error))
        {
            throw new ArgumentException($"Native preview frame violates the ABI contract: {error}", nameof(raw));
        }

        return rowCopyBytes;
    }

    private static void ValidateHandle(SafePreviewFrameHandle frameHandle)
    {
        ArgumentNullException.ThrowIfNull(frameHandle);
        if (frameHandle.IsInvalid)
        {
            throw new ArgumentException("A managed preview frame requires a non-null ownership handle.",
                nameof(frameHandle));
        }
    }

    public uint Width
    {
        get;
    }

    public uint Height
    {
        get;
    }

    public NativePreviewPixelFormat PixelFormat
    {
        get;
    }

    public NativePreviewAlphaMode AlphaMode
    {
        get;
    }

    public ulong RowStride
    {
        get;
    }

    public ulong DataSize
    {
        get;
    }

    internal ulong RowCopyBytes
    {
        get;
    }

    public bool IsDisposed => Volatile.Read(ref _frameHandle) is null;

    /// <summary>
    /// The Native frame data pointer. Access after Dispose is prohibited.
    /// </summary>
    public IntPtr Data
    {
        get
        {
            ThrowIfDisposed();
            return _data;
        }
    }

    public void Dispose()
    {
        var frameHandle = Interlocked.Exchange(ref _frameHandle, null);
        frameHandle?.Dispose();
    }

    private void ThrowIfDisposed()
    {
        if (IsDisposed)
        {
            throw new ObjectDisposedException(nameof(ManagedNativePreviewFrame));
        }
    }
}
