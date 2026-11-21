using Avalonia.Threading;
using Parergon.App;
using Xunit;

namespace Parergon.TemplateContractTests;

// Every UI test shares one dispatcher thread. In a full run, synchronous view
// construction, layout and native rendering segments from parallel classes hold
// that thread for 10-40 seconds at a time, so a test that bounds the delivery of
// dispatcher continuations with a timeout measures queue depth, not behaviour.
// Such tests join this collection, which xUnit runs alone after parallel work.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class UiDispatcherTimingTestCollection
{
    public const string Name = "UI dispatcher timing";
}

internal static class AvaloniaTestRuntime
{
    private static readonly Lazy<Runtime> Shared = new(() => new Runtime());

    public static Task InitializeAsync() => Shared.Value.Ready;

    public static void EnsureInitialized()
    {
        // Assembly startup has already awaited this task. Synchronous static test
        // constructors must never initialize a second AppBuilder on their worker.
        InitializeAsync().GetAwaiter().GetResult();
    }

    public static async Task RunAsync(Action action)
    {
        await InitializeAsync().ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(action);
    }

    public static async Task RunAsync(Func<Task> action)
    {
        await InitializeAsync().ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(action);
    }

    public static Task ShutdownAsync() => Shared.IsValueCreated ? Shared.Value.ShutdownAsync() : Task.CompletedTask;

    private sealed class Runtime
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Runtime()
        {
            var thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "Avalonia contract test UI",
            };
            if (OperatingSystem.IsWindows())
            {
                thread.SetApartmentState(ApartmentState.STA);
            }
            thread.Start();
        }

        public Task Ready => _ready.Task;

        public async Task ShutdownAsync()
        {
            await Ready.ConfigureAwait(false);
            await _stop.CancelAsync().ConfigureAwait(false);
            await _stopped.Task.ConfigureAwait(false);
            _stop.Dispose();
        }

        private void Run()
        {
            try
            {
                // Keep the application's actual platform, font and renderer setup.
                // UI ownership and its message pump must live on the same thread.
                Program.BuildAvaloniaApp().SetupWithoutStarting();
                _ready.SetResult();
                Dispatcher.UIThread.MainLoop(_stop.Token);
                _stopped.SetResult();
            }
            catch (Exception exception)
            {
                _ready.TrySetException(exception);
                _stopped.SetException(exception);
            }
        }
    }
}
