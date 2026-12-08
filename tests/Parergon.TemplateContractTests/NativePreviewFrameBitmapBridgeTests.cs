using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Parergon.App.Models.Native;
using Parergon.App.Services.Native;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class NativePreviewFrameBitmapBridgeTests
{
    static NativePreviewFrameBitmapBridgeTests()
    {
        AvaloniaTestRuntime.EnsureInitialized();
    }

    [Theory]
    [InlineData(0U)]
    [InlineData(7U)]
    public void Create_copies_tight_and_padded_native_rows_without_transforming_bgra_pixels(uint rowPaddingBytes)
    {
        using var frame  = ManagedNativePreviewFrameFactory.CreateTestFrame(3U, 2U, rowPaddingBytes);
        using var bitmap = NativePreviewFrameBitmapBridge.Create(frame);

        Assert.Equal(new PixelSize(3, 2), bitmap.PixelSize);
        AssertPixel(bitmap, 0, 0, 255, 127, 0, 255);
        AssertPixel(bitmap, 1, 0, 128, 64, 0, 128);
        AssertPixel(bitmap, 0, 1, 128, 64, 0, 128);
        AssertPixel(bitmap, 2, 1, 128, 64, 0, 128);
    }

    [Fact]
    public void Create_copies_a_one_by_one_frame()
    {
        using var frame  = ManagedNativePreviewFrameFactory.CreateTestFrame(1U, 1U, 0U);
        using var bitmap = NativePreviewFrameBitmapBridge.Create(frame);

        Assert.Equal(new PixelSize(1, 1), bitmap.PixelSize);
        AssertPixel(bitmap, 0, 0, 255, 127, 0, 255);
    }

    [Fact]
    public void Bitmap_remains_valid_after_its_native_frame_is_disposed()
    {
        WriteableBitmap bitmap;
        using (var frame = ManagedNativePreviewFrameFactory.CreateTestFrame(2U, 2U, 3U))
        {
            bitmap = NativePreviewFrameBitmapBridge.Create(frame);
        }

        using (bitmap)
        {
            AssertPixel(bitmap, 1, 1, 255, 127, 0, 255);
        }
    }

    [Fact]
    public void Create_rejects_a_disposed_native_frame()
    {
        var frame = ManagedNativePreviewFrameFactory.CreateTestFrame(1U, 1U, 0U);
        frame.Dispose();

        Assert.Throws<ObjectDisposedException>(() => NativePreviewFrameBitmapBridge.Create(frame));
    }

    [Fact]
    public void Copy_rows_honors_a_padded_destination_framebuffer()
    {
        using var frame       = ManagedNativePreviewFrameFactory.CreateTestFrame(2U, 2U, 0U);
        using var framebuffer = new TestLockedFramebuffer(new PixelSize(2, 2), rowBytes: 12);

        NativePreviewFrameBitmapBridge.CopyRows(frame, framebuffer);

        Assert.Equal((byte)255, framebuffer.ReadByte(0));
        Assert.Equal((byte)127, framebuffer.ReadByte(1));
        Assert.Equal((byte)128, framebuffer.ReadByte(12));
        Assert.Equal((byte)64, framebuffer.ReadByte(13));
        Assert.Equal((byte)0xcd, framebuffer.ReadByte(8));
        Assert.Equal((byte)0xcd, framebuffer.ReadByte(20));
    }

    [Fact]
    public void Copy_rows_failure_does_not_dispose_the_native_frame()
    {
        using var frame       = ManagedNativePreviewFrameFactory.CreateTestFrame(2U, 2U, 0U);
        using var framebuffer = new TestLockedFramebuffer(new PixelSize(2, 2), rowBytes: 7);

        Assert.Throws<InvalidOperationException>(() => NativePreviewFrameBitmapBridge.CopyRows(frame, framebuffer));
        Assert.False(frame.IsDisposed);
        Assert.NotEqual(IntPtr.Zero, frame.Data);
    }

    [Theory]
    [InlineData(1.0d, 96d)]
    [InlineData(1.5d, 144d)]
    [InlineData(2.0d, 192d)]
    public void Create_sets_bitmap_dpi_from_render_scaling(double renderScaling, double expectedDpi)
    {
        using var frame  = ManagedNativePreviewFrameFactory.CreateTestFrame(4U, 2U, 0U);
        using var bitmap = NativePreviewFrameBitmapBridge.Create(frame, renderScaling);

        Assert.Equal(new Vector(expectedDpi, expectedDpi), bitmap.Dpi);
        Assert.Equal(new PixelSize(4, 2), bitmap.PixelSize);
        Assert.Equal(new Size(4d / renderScaling, 2d / renderScaling), bitmap.Size);
    }

    [Fact]
    public void CreateCopyPlan_rejects_dimensions_or_row_bytes_exceeding_avalonia_int_limits()
    {
        var valid = NativePreviewFrameBitmapBridge.CreateCopyPlan(4U, 2U, 16UL);
        Assert.Equal(new PixelSize(4, 2), valid.Size);
        Assert.Equal(16UL, valid.RowCopyBytes);

        Assert.Throws<InvalidOperationException>(() =>
            NativePreviewFrameBitmapBridge.CreateCopyPlan((uint)int.MaxValue + 1U, 1U, 4UL));
        Assert.Throws<InvalidOperationException>(() =>
            NativePreviewFrameBitmapBridge.CreateCopyPlan(1U, (uint)int.MaxValue + 1U, 4UL));
        Assert.Throws<InvalidOperationException>(() =>
            NativePreviewFrameBitmapBridge.CreateCopyPlan(0x2000_0000U, 1U, 0x8000_0000UL));
    }

    private static void AssertPixel(WriteableBitmap bitmap, int x, int y, byte blue, byte green, byte red, byte alpha)
    {
        using var framebuffer = bitmap.Lock();
        Assert.Equal(PixelFormat.Bgra8888, framebuffer.Format);
        Assert.Equal(AlphaFormat.Premul, framebuffer.AlphaFormat);
        var offset = checked((y * framebuffer.RowBytes) + (x * 4));

        Assert.Equal(blue, Marshal.ReadByte(framebuffer.Address, offset));
        Assert.Equal(green, Marshal.ReadByte(framebuffer.Address, offset + 1));
        Assert.Equal(red, Marshal.ReadByte(framebuffer.Address, offset + 2));
        Assert.Equal(alpha, Marshal.ReadByte(framebuffer.Address, offset + 3));
    }

    private sealed class TestLockedFramebuffer : ILockedFramebuffer
    {
        private readonly int _byteLength;

        public TestLockedFramebuffer(PixelSize size, int rowBytes)
        {
            Size        = size;
            RowBytes    = rowBytes;
            _byteLength = checked(rowBytes * size.Height);
            Address     = Marshal.AllocHGlobal(_byteLength);
            for (var offset = 0; offset < _byteLength; ++offset)
            {
                Marshal.WriteByte(Address, offset, 0xcd);
            }
        }

        public IntPtr Address
        {
            get;
            private set;
        }

        public PixelSize Size
        {
            get;
        }

        public int RowBytes
        {
            get;
        }

        public Vector Dpi
        {
            get;
        } = new(96d, 96d);

        public PixelFormat Format
        {
            get;
        } = PixelFormat.Bgra8888;

        public AlphaFormat AlphaFormat
        {
            get;
        } = AlphaFormat.Premul;

        public byte ReadByte(int offset)
        {
            if (offset < 0 || offset >= _byteLength)
            {
                throw new ArgumentOutOfRangeException(nameof(offset));
            }

            return Marshal.ReadByte(Address, offset);
        }

        public void Dispose()
        {
            var address = Address;
            Address = IntPtr.Zero;
            if (address != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(address);
            }
        }
    }
}
