using Watermark.App.Models.Native;

namespace Watermark.App.Services.Native;

/// <summary>
/// Validates the non-owning Managed view of the Native preview-proxy ABI.
/// </summary>
public static class NativePreviewProxyValidator
{
    public static bool TryValidate(NativePreviewProxyRaw proxy, out string? error)
    {
        if (proxy.Width == 0 || proxy.Height == 0)
        {
            error = "Preview proxy dimensions must be positive.";
            return false;
        }

        if (proxy.SourceImageFormat is not (NativePreviewSourceImageFormat.Jpeg or NativePreviewSourceImageFormat.Png))
        {
            error = "Preview proxy source format is unsupported.";
            return false;
        }

        if (proxy.ColorConfiguration != NativePreviewColorConfiguration.SourceIccToSrgb)
        {
            error = "Preview proxy color configuration is unsupported.";
            return false;
        }

        if (proxy.ProxyHandle == IntPtr.Zero)
        {
            error = "Preview proxy ownership handle must be non-null.";
            return false;
        }

        error = null;
        return true;
    }
}
