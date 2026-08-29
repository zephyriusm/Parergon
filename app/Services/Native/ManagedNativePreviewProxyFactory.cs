using Watermark.App.Models.Native;

namespace Watermark.App.Services.Native;

/// <summary>
/// Transfers a returned non-owning NativePreviewProxyRaw into its unique
/// SafeHandle owner before any potentially throwing validation occurs.
/// </summary>
public static class ManagedNativePreviewProxyFactory
{
    public static ManagedNativePreviewProxy CreatePreviewProxy(in NativePreviewProxyRequestRaw request)
    {
        var status = NativePreviewFrameInterop.CreatePreviewProxy(in request, out var raw);
        return CreateFromRaw(raw, status);
    }

    internal static ManagedNativePreviewProxy CreateFromRaw(NativePreviewProxyRaw raw)
    {
        return CreateFromRaw(raw, NativePreviewFrameStatus.Success);
    }

    internal static ManagedNativePreviewProxy CreateFromRaw(
        NativePreviewProxyRaw raw,
        NativePreviewFrameStatus creationStatus)
    {
        var proxyHandle = new SafePreviewProxyHandle(raw.ProxyHandle);
        try
        {
            if (creationStatus != NativePreviewFrameStatus.Success)
            {
                throw new InvalidOperationException(
                    $"Native preview proxy creation failed with status '{creationStatus}'.");
            }

            if (!NativePreviewProxyValidator.TryValidate(raw, out var error))
            {
                throw new InvalidOperationException(
                    $"Native preview proxy violates the ABI contract: {error}");
            }

            return new ManagedNativePreviewProxy(raw, proxyHandle);
        }
        catch
        {
            proxyHandle.Dispose();
            throw;
        }
    }
}
