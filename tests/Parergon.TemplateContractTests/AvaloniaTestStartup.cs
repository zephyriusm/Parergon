using Xunit.Sdk;
using Xunit.v3;

[assembly: TestPipelineStartup(typeof(Parergon.TemplateContractTests.AvaloniaTestStartup))]

namespace Parergon.TemplateContractTests;

public sealed class AvaloniaTestStartup : ITestPipelineStartup
{
    public async ValueTask StartAsync(IMessageSink diagnosticMessageSink)
    {
        // Discovery can construct view models with DispatcherTimer before any
        // test calls EnsureInitialized, so establish UI ownership at startup.
        await AvaloniaTestRuntime.InitializeAsync().ConfigureAwait(false);
    }

    public async ValueTask StopAsync()
    {
        await AvaloniaTestRuntime.ShutdownAsync().ConfigureAwait(false);
    }
}
