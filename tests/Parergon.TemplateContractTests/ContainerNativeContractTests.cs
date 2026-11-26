using Parergon.App.Models.Native;
using Parergon.App.Services.Native;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContainerNativeContractTests
{
    [Theory]
    [InlineData(7u)]
    [InlineData(8u)]
    public void ContainerRenderingRejectsOlderNativeContracts(uint version)
    {
        var error = Assert.Throws<NotSupportedException>(() =>
            ContainerNativeRenderer.EnsureNativeContract(() => version));
        Assert.Contains("version 9 or later", error.Message);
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

    [Theory]
    [InlineData(9u)]
    [InlineData(10u)]
    public void ContainerRenderingAcceptsSupportedNativeContracts(uint version) =>
        ContainerNativeRenderer.EnsureNativeContract(() => version);

    [Fact]
    public void V8PreviewRequiresNativeContract10()
    {
        var error = Assert.Throws<NotSupportedException>(() =>
            ContainerNativeRenderer.EnsureTemplateNativeContract(() => 9));
        Assert.Contains("version 10 or later", error.Message);
        ContainerNativeRenderer.EnsureTemplateNativeContract(() => 10);
    }

    [Fact]
    public void ViewportPreviewRequiresNativeContract11()
    {
        var error = Assert.Throws<NotSupportedException>(() =>
            ContainerNativeRenderer.EnsureViewportNativeContract(() => 10));
        Assert.Contains("version 11 or later", error.Message);
        ContainerNativeRenderer.EnsureViewportNativeContract(() => 11);
    }

    [Fact]
    public void LoadedNativeRendererReportsTheCurrentContract() =>
        Assert.Equal((uint)NativeRenderContract.Version, NativePreviewFrameInterop.GetNativeRenderContractVersion());
}
