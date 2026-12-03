using System.Runtime.InteropServices;
using System.Text;

namespace Parergon.App.Services.Native;

/// <summary>
/// 封装 <c>watermark_renderer</c> 与 <c>watermark_text_measurement</c> 两个原生动态库的日志汇聚与最后错误详情互操作边界。
/// </summary>
internal static class NativeDiagnosticsInterop
{
    private const string RendererLibraryName        = "watermark_renderer";
    private const string TextMeasurementLibraryName = "watermark_text_measurement";
    private const int    InitialErrorBufferBytes    = 2048;

    private static int _rendererSinkSupported = 1;
    private static int _textSinkSupported     = 1;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void NativeLogSinkCallback(
        uint level,
        IntPtr categoryUtf8,
        uint categorySize,
        IntPtr messageUtf8,
        uint messageSize,
        uint nativeThreadId);

    public static bool TryConfigureRendererSink(NativeLogSinkCallback? callback, uint minimumLevel)
    {
        if (Volatile.Read(ref _rendererSinkSupported) == 0)
        {
            return false;
        }

        try
        {
            SetRendererMinimumLogLevelNative(minimumLevel);
            SetRendererLogSinkNative(callback);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException
                                       or EntryPointNotFoundException
                                       or BadImageFormatException)
        {
            Volatile.Write(ref _rendererSinkSupported, 0);
            return false;
        }
    }

    public static bool TrySetRendererMinimumLogLevel(uint minimumLevel)
    {
        if (Volatile.Read(ref _rendererSinkSupported) == 0)
        {
            return false;
        }

        try
        {
            SetRendererMinimumLogLevelNative(minimumLevel);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException
                                       or EntryPointNotFoundException
                                       or BadImageFormatException)
        {
            Volatile.Write(ref _rendererSinkSupported, 0);
            return false;
        }
    }

    public static string GetLastRendererError()
    {
        if (Volatile.Read(ref _rendererSinkSupported) == 0)
        {
            return string.Empty;
        }

        try
        {
            return ReadUtf8FromNative(GetLastRendererErrorNative);
        }
        catch (Exception ex) when (ex is DllNotFoundException
                                       or EntryPointNotFoundException
                                       or BadImageFormatException)
        {
            Volatile.Write(ref _rendererSinkSupported, 0);
            return string.Empty;
        }
    }

    public static bool TryConfigureTextSink(NativeLogSinkCallback? callback, uint minimumLevel)
    {
        if (Volatile.Read(ref _textSinkSupported) == 0)
        {
            return false;
        }

        try
        {
            SetTextMinimumLogLevelNative(minimumLevel);
            SetTextLogSinkNative(callback);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException
                                       or EntryPointNotFoundException
                                       or BadImageFormatException)
        {
            Volatile.Write(ref _textSinkSupported, 0);
            return false;
        }
    }

    public static bool TrySetTextMinimumLogLevel(uint minimumLevel)
    {
        if (Volatile.Read(ref _textSinkSupported) == 0)
        {
            return false;
        }

        try
        {
            SetTextMinimumLogLevelNative(minimumLevel);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException
                                       or EntryPointNotFoundException
                                       or BadImageFormatException)
        {
            Volatile.Write(ref _textSinkSupported, 0);
            return false;
        }
    }

    public static string GetLastTextError()
    {
        if (Volatile.Read(ref _textSinkSupported) == 0)
        {
            return string.Empty;
        }

        try
        {
            return ReadUtf8FromNative(GetLastTextErrorNative);
        }
        catch (Exception ex) when (ex is DllNotFoundException
                                       or EntryPointNotFoundException
                                       or BadImageFormatException)
        {
            Volatile.Write(ref _textSinkSupported, 0);
            return string.Empty;
        }
    }

    private delegate uint CopyErrorDelegate([Out] byte[]? buffer, uint capacity);

    private static string ReadUtf8FromNative(CopyErrorDelegate reader)
    {
        var initialBuffer = new byte[InitialErrorBufferBytes];
        var written       = reader(initialBuffer, (uint)initialBuffer.Length);
        if (written == 0)
        {
            return string.Empty;
        }

        if (written < initialBuffer.Length - 1)
        {
            return Encoding.UTF8.GetString(initialBuffer, 0, (int)written).Trim();
        }

        var fullLength = reader(null, 0);
        if (fullLength == 0)
        {
            return string.Empty;
        }

        var exactBuffer  = new byte[checked((int)fullLength + 1)];
        var exactWritten = reader(exactBuffer, (uint)exactBuffer.Length);
        return exactWritten == 0
            ? string.Empty
            : Encoding.UTF8.GetString(exactBuffer, 0, (int)exactWritten).Trim();
    }

    [DllImport(
        RendererLibraryName,
        EntryPoint = "set_native_renderer_log_sink",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    private static extern void SetRendererLogSinkNative(NativeLogSinkCallback? callback);

    [DllImport(
        RendererLibraryName,
        EntryPoint = "set_native_renderer_minimum_log_level",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    private static extern void SetRendererMinimumLogLevelNative(uint minimumLevel);

    [DllImport(
        RendererLibraryName,
        EntryPoint = "get_last_native_renderer_error_utf8",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    private static extern uint GetLastRendererErrorNative([Out] byte[]? buffer, uint capacity);

    [DllImport(
        TextMeasurementLibraryName,
        EntryPoint = "watermark_set_text_log_sink",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    private static extern void SetTextLogSinkNative(NativeLogSinkCallback? callback);

    [DllImport(
        TextMeasurementLibraryName,
        EntryPoint = "watermark_set_text_minimum_log_level",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    private static extern void SetTextMinimumLogLevelNative(uint minimumLevel);

    [DllImport(
        TextMeasurementLibraryName,
        EntryPoint = "watermark_get_last_text_error_utf8",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    private static extern uint GetLastTextErrorNative([Out] byte[]? buffer, uint capacity);
}
