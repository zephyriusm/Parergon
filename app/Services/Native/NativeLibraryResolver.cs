using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Parergon.App.Services.Native;

/// <summary>
/// 注册自研原生库（watermark_renderer、watermark_text_measurement）的解析器，
/// 优先从应用目录下的 native/ 子目录加载，并回退到应用根目录以兼容开发与测试布局。
/// </summary>
internal static class NativeLibraryResolver
{
    private const string RendererLibraryName        = "watermark_renderer";
    private const string TextMeasurementLibraryName = "watermark_text_measurement";

    private static int _registered;

    [ModuleInitializer]
    internal static void Initialize()
    {
        if (Interlocked.Exchange(ref _registered, 1) != 0)
        {
            return;
        }

        NativeLibrary.SetDllImportResolver(typeof(NativeLibraryResolver).Assembly, Resolve);
    }

    private static IntPtr Resolve(string libraryName, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!IsSelfOwnedNativeLibrary(libraryName))
        {
            return IntPtr.Zero;
        }

        var fileName = GetPlatformLibraryFileName(libraryName);
        var nativeSubdirectoryPath = Path.Combine(AppContext.BaseDirectory, "native", fileName);
        if (NativeLibrary.TryLoad(nativeSubdirectoryPath, out var handle))
        {
            return handle;
        }

        var rootFallbackPath = Path.Combine(AppContext.BaseDirectory, fileName);
        if (NativeLibrary.TryLoad(rootFallbackPath, out handle))
        {
            return handle;
        }

        return IntPtr.Zero;
    }

    internal static bool IsSelfOwnedNativeLibrary(string libraryName) =>
        string.Equals(libraryName, RendererLibraryName, StringComparison.Ordinal)
        || string.Equals(libraryName, TextMeasurementLibraryName, StringComparison.Ordinal);

    internal static string GetPlatformLibraryFileName(string libraryName)
    {
        if (OperatingSystem.IsWindows())
        {
            return libraryName + ".dll";
        }

        if (OperatingSystem.IsMacOS())
        {
            return "lib" + libraryName + ".dylib";
        }

        return "lib" + libraryName + ".so";
    }
}
