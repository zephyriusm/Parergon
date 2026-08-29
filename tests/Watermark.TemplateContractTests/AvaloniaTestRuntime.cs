using Watermark.App;

namespace Watermark.TemplateContractTests;

internal static class AvaloniaTestRuntime
{
    private static readonly object Sync = new();
    private static bool _isInitialized;

    public static void EnsureInitialized()
    {
        lock (Sync)
        {
            if (_isInitialized)
            {
                return;
            }

            Program.BuildAvaloniaApp().SetupWithoutStarting();
            _isInitialized = true;
        }
    }
}
