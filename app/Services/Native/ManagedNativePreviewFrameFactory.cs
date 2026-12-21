using Parergon.App.Models.Native;

namespace Parergon.App.Services.Native;

/// <summary>
/// Centralizes transfer from a non-owning raw ABI frame to its unique managed
/// SafeHandle owner. Formal callers receive only the managed owner, never a
/// raw frame that could be transferred a second time.
/// </summary>
public static class ManagedNativePreviewFrameFactory
{
    public static ManagedNativePreviewFrame CreateTestFrame(
        uint width,
        uint height,
        uint rowPaddingBytes)
    {
        var status = NativePreviewFrameInterop.CreateTestFrame(
            width,
            height,
            rowPaddingBytes,
            out var raw);

        return CreateFromRaw(raw, status);
    }

    /// <summary>
    /// Creates an owned Native preview frame from a synchronous borrowed pixel
    /// request. The request itself owns no memory; callers must keep every
    /// referenced buffer alive until this method returns.
    /// </summary>
    public static ManagedNativePreviewFrame CreatePreviewFrame(
        in NativePreviewRenderRequestRaw request)
    {
        var status = NativePreviewFrameInterop.CreatePreviewFrame(in request, out var raw);

        return CreateFromRaw(raw, status);
    }

    /// <summary>
    /// Creates an owned Native preview frame by synchronously decoding a
    /// caller-supplied source file and rendering its resolved composition.
    /// The request itself owns no memory; its UTF-8 buffers must remain valid
    /// until this method returns.
    /// </summary>
    public static ManagedNativePreviewFrame CreatePreviewFrameFromFile(
        in NativePreviewFileRenderRequestRaw request)
    {
        var status = NativePreviewFrameInterop.CreatePreviewFrameFromFile(in request, out var raw);

        return CreateFromRaw(raw, status);
    }

    /// <summary>
    /// Creates an owned Native preview frame from a borrowed request over an
    /// already-owned Native preview proxy. Only ManagedNativePreviewProxy may
    /// construct that request and keeps the handle alive for this call.
    /// </summary>
    internal static ManagedNativePreviewFrame CreatePreviewFrameFromProxy(
        in NativePreviewProxyRenderRequestRaw request)
    {
        var status = NativePreviewFrameInterop.CreatePreviewFrameFromProxy(in request, out var raw);

        return CreateFromRaw(raw, status);
    }

    internal static ManagedNativePreviewFrame CreateRawPreviewFrameFromProxy(
        in NativePreviewProxyRawFrameRequestRaw request)
    {
        var status = NativePreviewFrameInterop.CreateRawPreviewFrameFromProxy(in request, out var raw);

        return CreateFromRaw(raw, status);
    }

    internal static ManagedNativePreviewFrame CreateLayeredPreviewFrameFromProxy(
        in NativePreviewProxyRenderRequestRaw request,
        out NativePreviewLayerStatisticsRaw statistics)
    {
        var status =
            NativePreviewFrameInterop.CreateLayeredPreviewFrameFromProxy(in request, out var raw, out statistics);
        return CreateFromRaw(raw, status);
    }

    private static int _hasDiagnosticV2 = 1;

    internal static ManagedNativePreviewFrame CreateDiagnosticPreviewFrameV2FromProxy(
        in NativePreviewProxyRenderRequestRaw request, bool useLayers,
        out NativePreviewDiagnosticsV2Raw statistics)
    {
        if (Volatile.Read(ref _hasDiagnosticV2) != 0)
        {
            try
            {
                var status = NativePreviewFrameInterop.CreateDiagnosticPreviewFrameV2FromProxy(
                    in request, useLayers ? 1U : 0U, out var raw, out statistics, NativePreviewDiagnosticsV2Raw.Size);
                var frame = CreateFromRaw(raw, status);
                if (statistics.Preview.StructSize != NativePreviewDiagnosticsV2Raw.Size ||
                    statistics.Preview.Version != 2)
                {
                    frame.Dispose();
                    throw new InvalidOperationException(
                        "Native preview V2 diagnostics have an incompatible size or version.");
                }

                return frame;
            }
            catch (EntryPointNotFoundException)
            {
                // Library capability is fixed for this process. Do not hide ABI,
                // contract or missing-library failures behind this V1 fallback.
                Volatile.Write(ref _hasDiagnosticV2, 0);
            }
        }

        var legacyFrame = CreateDiagnosticPreviewFrameFromProxy(in request, useLayers, out var legacy);
        statistics = new NativePreviewDiagnosticsV2Raw { Preview = legacy };
        return legacyFrame;
    }

    internal static ManagedNativePreviewFrame CreateDiagnosticPreviewFrameFromProxy(
        in NativePreviewProxyRenderRequestRaw request, bool useLayers,
        out NativePreviewDiagnosticsRaw statistics)
    {
        var status = NativePreviewFrameInterop.CreateDiagnosticPreviewFrameFromProxy(
            in request, useLayers ? 1U : 0U, out var raw, out statistics, NativePreviewDiagnosticsRaw.Size);
        var frame = CreateFromRaw(raw, status);
        if (statistics.StructSize != NativePreviewDiagnosticsRaw.Size || statistics.Version != 1)
        {
            frame.Dispose();
            throw new InvalidOperationException("Native preview diagnostics have an incompatible size or version.");
        }

        return frame;
    }

    /// <summary>
    /// Creates an owned source thumbnail frame. The source path buffer is
    /// borrowed only until the native call returns.
    /// </summary>
    public static ManagedNativePreviewFrame CreateThumbnailFrameFromFile(
        in NativeThumbnailRequestRaw request)
    {
        var status = NativePreviewFrameInterop.CreateThumbnailFrameFromFile(in request, out var raw);

        return CreateFromRaw(raw, status);
    }

    internal static ManagedNativePreviewFrame CreateFromRaw(NativePreviewFrameRaw raw)
    {
        return CreateFromRaw(raw, NativePreviewFrameStatus.Success);
    }

    internal static ManagedNativePreviewFrame CreateFromRaw(
        NativePreviewFrameRaw raw,
        NativePreviewFrameStatus creationStatus)
    {
        // Take ownership before inspecting a status or validating any other
        // raw fields. This closes every exception path after a Native return.
        var frameHandle = new SafePreviewFrameHandle(raw.FrameHandle);
        try
        {
            if (creationStatus != NativePreviewFrameStatus.Success)
            {
                var nativeDetail = NativeDiagnosticsInterop.GetLastRendererError();
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(nativeDetail)
                        ? $"Native preview frame creation failed with status '{creationStatus}'."
                        : $"Native preview frame creation failed with status '{creationStatus}': {nativeDetail}");
            }

            if (!NativePreviewFrameValidator.TryValidate(raw, out var rowCopyBytes, out _, out var error))
            {
                throw new InvalidOperationException(
                    $"Native preview frame violates the ABI contract: {error}");
            }

            return ManagedNativePreviewFrame.CreateValidated(raw, frameHandle, rowCopyBytes);
        }
        catch
        {
            frameHandle.Dispose();
            throw;
        }
    }
}
