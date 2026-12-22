using Parergon.App.Models.Native;
using Parergon.App.Services.Native;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContainerNativeContractTests
{
    [Theory]
    [InlineData(7u)]
    [InlineData(8u)]
    [InlineData(9u)]
    [InlineData(10u)]
    [InlineData(11u)]
    [InlineData(12u)]
    [InlineData(14u)]
    public void ContainerRenderingRejectsMismatchedNativeContracts(uint version)
    {
        var error = Assert.Throws<NotSupportedException>(() =>
            ContainerNativeRenderer.EnsureNativeContract(() => version));
        Assert.Contains($"version {NativeRenderContract.Version}", error.Message);
        Assert.Contains($"version {version}", error.Message);
    }

    [Fact]
    public void ContainerRenderingReportsAMissingVersionEntryPoint()
    {
        var missing = new EntryPointNotFoundException("Old Native renderer");
        var error = Assert.Throws<NotSupportedException>(() =>
            ContainerNativeRenderer.EnsureNativeContract(() => throw missing));
        Assert.Same(missing, error.InnerException);
        Assert.Contains("does not expose its contract version", error.Message);
    }

    [Fact]
    public void ContainerRenderingAcceptsExactCurrentContractVersion() =>
        ContainerNativeRenderer.EnsureNativeContract(() => (uint)NativeRenderContract.Version);

    [Fact]
    public void LoadedNativeRendererReportsTheCurrentContract()
    {
        Assert.Equal(13, NativeRenderContract.Version);
        Assert.Equal((uint)NativeRenderContract.Version, NativePreviewFrameInterop.GetNativeRenderContractVersion());
    }
}
