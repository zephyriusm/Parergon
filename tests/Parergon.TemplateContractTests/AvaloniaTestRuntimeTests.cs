using Avalonia.Threading;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class AvaloniaTestRuntimeTests
{
    [Fact]
    public async Task Concurrent_initialization_keeps_a_single_dispatcher_owner()
    {
        await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => AvaloniaTestRuntime.InitializeAsync()));
        var owners = new List<int>();
        for (var index = 0; index < 3; index++)
        {
            await AvaloniaTestRuntime.RunAsync(() =>
            {
                Assert.True(Dispatcher.UIThread.CheckAccess());
                owners.Add(Environment.CurrentManagedThreadId);
            });
        }

        Assert.Single(owners.Distinct());
    }

    [Fact]
    public async Task Asynchronous_ui_continuations_return_to_the_dispatcher_owner()
    {
        await AvaloniaTestRuntime.RunAsync(async () =>
        {
            Assert.True(Dispatcher.UIThread.CheckAccess());
            var owner = Environment.CurrentManagedThreadId;

            await Task.Yield();

            Assert.True(Dispatcher.UIThread.CheckAccess());
            Assert.Equal(owner, Environment.CurrentManagedThreadId);
        });
    }

    [Fact]
    public async Task Ui_failures_propagate_to_the_test_without_being_swallowed()
    {
        var expected = new InvalidOperationException("UI delegate failure");

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AvaloniaTestRuntime.RunAsync((Action)(() => throw expected)));

        Assert.Same(expected, actual);
    }
}
