using Parergon.App.Models.Native;
using Parergon.App.Services.Native;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ManagedNativePreviewFrameTests
{
    [Fact]
    public void Create_test_frame_transfers_ownership_and_disposes_deterministically()
    {
        var frame = ManagedNativePreviewFrameFactory.CreateTestFrame(3U, 2U, 7U);

        Assert.Equal(3U, frame.Width);
        Assert.Equal(2U, frame.Height);
        Assert.Equal(NativePreviewPixelFormat.Bgra8, frame.PixelFormat);
        Assert.Equal(NativePreviewAlphaMode.Premultiplied, frame.AlphaMode);
        Assert.Equal(19UL, frame.RowStride);
        Assert.Equal(38UL, frame.DataSize);
        Assert.NotEqual(IntPtr.Zero, frame.Data);

        frame.Dispose();
        frame.Dispose();

        Assert.True(frame.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => _ = frame.Data);
    }

    [Fact]
    public void Using_disposes_the_native_frame()
    {
        ManagedNativePreviewFrame? frame;
        using (frame = ManagedNativePreviewFrameFactory.CreateTestFrame(2U, 2U, 0U))
        {
            Assert.False(frame.IsDisposed);
            Assert.NotEqual(IntPtr.Zero, frame.Data);
        }

        Assert.True(frame.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => _ = frame.Data);
    }

    [Fact]
    public void Factory_releases_an_adopted_handle_when_validation_fails()
    {
        var status = NativePreviewFrameInterop.CreateTestFrame(2U, 2U, 0U, out var raw);
        Assert.Equal(NativePreviewFrameStatus.Success, status);

        var invalidCopy = raw;
        invalidCopy.Width = 0U;

        Assert.Throws<InvalidOperationException>(() => ManagedNativePreviewFrameFactory.CreateFromRaw(invalidCopy));
    }

    [Fact]
    public void Factory_releases_an_adopted_handle_when_native_creation_reports_failure()
    {
        var status = NativePreviewFrameInterop.CreateTestFrame(2U, 2U, 0U, out var raw);
        Assert.Equal(NativePreviewFrameStatus.Success, status);

        Assert.Throws<InvalidOperationException>(() => ManagedNativePreviewFrameFactory.CreateFromRaw(
            raw,
            NativePreviewFrameStatus.InternalError));
    }

    [Fact]
    public void Null_handle_is_rejected_after_safe_handle_adoption()
    {
        Assert.Throws<InvalidOperationException>(() => ManagedNativePreviewFrameFactory.CreateFromRaw(default));
    }

    [Fact]
    public void Raw_struct_copy_does_not_create_an_additional_managed_owner()
    {
        var status = NativePreviewFrameInterop.CreateTestFrame(2U, 2U, 0U, out var raw);
        Assert.Equal(NativePreviewFrameStatus.Success, status);
        var rawCopy = raw;

        using var frame = ManagedNativePreviewFrameFactory.CreateFromRaw(raw);

        Assert.Equal(raw.FrameHandle, rawCopy.FrameHandle);
        Assert.False(typeof(IDisposable).IsAssignableFrom(typeof(NativePreviewFrameRaw)));
        Assert.NotEqual(IntPtr.Zero, frame.Data);
    }

    [Fact]
    public void Constructor_rejects_an_invalid_safe_handle()
    {
        using var handle = new SafePreviewFrameHandle(IntPtr.Zero);
        var       raw    = new NativePreviewFrameRaw { FrameHandle = new IntPtr(1), };

        Assert.Throws<ArgumentException>(() => new ManagedNativePreviewFrame(raw, handle));
    }

    [Fact]
    public void Constructor_rejects_raw_frame_violating_validator_contract()
    {
        var status = NativePreviewFrameInterop.CreateTestFrame(2U, 2U, 0U, out var raw);
        Assert.Equal(NativePreviewFrameStatus.Success, status);
        using var handle = new SafePreviewFrameHandle(raw.FrameHandle);

        var invalidStride = raw;
        invalidStride.RowStride = 7UL;
        Assert.Throws<ArgumentException>(() => new ManagedNativePreviewFrame(invalidStride, handle));

        var invalidFormat = raw;
        invalidFormat.PixelFormat = (NativePreviewPixelFormat)99;
        Assert.Throws<ArgumentException>(() => new ManagedNativePreviewFrame(invalidFormat, handle));

        var nullData = raw;
        nullData.Data = IntPtr.Zero;
        Assert.Throws<ArgumentException>(() => new ManagedNativePreviewFrame(nullData, handle));
    }
}
