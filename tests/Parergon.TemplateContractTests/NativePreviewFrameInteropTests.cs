using System.Runtime.InteropServices;
using System.Text;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class NativePreviewFrameInteropTests
{
    private const string IdentityComposition = """
                                               {
                                                 "layout": {
                                                   "canvasSize": { "width": 2, "height": 1 },
                                                   "imageBounds": { "x": 0, "y": 0, "width": 2, "height": 1 },
                                                   "frame": {
                                                     "top": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
                                                     "right": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
                                                     "bottom": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
                                                     "left": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null }
                                                   },
                                                   "overlays": []
                                                 },
                                                 "infoBarPlacements": []
                                               }
                                               """;

    [Fact]
    public void Create_test_frame_returns_a_valid_padded_bgra_premultiplied_frame()
    {
        var status = NativePreviewFrameInterop.CreateTestFrame(3U, 2U, 7U, out var frame);
        Assert.Equal(NativePreviewFrameStatus.Success, status);

        using var frameHandle = new SafePreviewFrameHandle(frame.FrameHandle);
        Assert.False(frameHandle.IsInvalid);

        Assert.Equal(3U, frame.Width);
        Assert.Equal(2U, frame.Height);
        Assert.Equal(NativePreviewPixelFormat.Bgra8, frame.PixelFormat);
        Assert.Equal(NativePreviewAlphaMode.Premultiplied, frame.AlphaMode);
        Assert.Equal(19UL, frame.RowStride);
        Assert.Equal(38UL, frame.DataSize);
        Assert.NotEqual(IntPtr.Zero, frame.Data);
        Assert.NotEqual(IntPtr.Zero, frame.FrameHandle);
        Assert.NotEqual(frame.Data, frame.FrameHandle);
        Assert.True(NativePreviewFrameValidator.TryValidate(frame, out var error), error);
        Assert.Equal(NativePreviewFrameStatus.Success, NativePreviewFrameInterop.ValidatePreviewFrame(in frame));
    }

    [Fact]
    public void Safe_preview_frame_handle_treats_null_as_invalid()
    {
        using var frameHandle = new SafePreviewFrameHandle(IntPtr.Zero);

        Assert.True(frameHandle.IsInvalid);
    }

    [Fact]
    public void Native_and_managed_preview_frame_layouts_match()
    {
        var status = NativePreviewFrameInterop.GetNativePreviewFrameAbiLayout(out var nativeLayout);

        Assert.Equal(NativePreviewFrameStatus.Success, status);
        Assert.Equal((uint)Marshal.SizeOf<NativePreviewFrameRaw>(), nativeLayout.StructSize);
        Assert.Equal(OffsetOf(nameof(NativePreviewFrameRaw.Width)), nativeLayout.WidthOffset);
        Assert.Equal(OffsetOf(nameof(NativePreviewFrameRaw.Height)), nativeLayout.HeightOffset);
        Assert.Equal(OffsetOf(nameof(NativePreviewFrameRaw.PixelFormat)), nativeLayout.PixelFormatOffset);
        Assert.Equal(OffsetOf(nameof(NativePreviewFrameRaw.AlphaMode)), nativeLayout.AlphaModeOffset);
        Assert.Equal(OffsetOf(nameof(NativePreviewFrameRaw.RowStride)), nativeLayout.RowStrideOffset);
        Assert.Equal(OffsetOf(nameof(NativePreviewFrameRaw.Data)), nativeLayout.DataOffset);
        Assert.Equal(OffsetOf(nameof(NativePreviewFrameRaw.DataSize)), nativeLayout.DataSizeOffset);
        Assert.Equal(OffsetOf(nameof(NativePreviewFrameRaw.FrameHandle)), nativeLayout.FrameHandleOffset);
    }

    [Fact]
    public void Native_and_managed_preview_render_request_layouts_match()
    {
        var status = NativePreviewFrameInterop.GetNativePreviewRenderRequestAbiLayout(out var nativeLayout);

        Assert.Equal(NativePreviewFrameStatus.Success, status);
        Assert.Equal((uint)Marshal.SizeOf<NativePreviewRenderRequestRaw>(), nativeLayout.StructSize);
        Assert.Equal(OffsetOfRenderRequest(nameof(NativePreviewRenderRequestRaw.Width)), nativeLayout.WidthOffset);
        Assert.Equal(OffsetOfRenderRequest(nameof(NativePreviewRenderRequestRaw.Height)), nativeLayout.HeightOffset);
        Assert.Equal(OffsetOfRenderRequest(nameof(NativePreviewRenderRequestRaw.PixelFormat)),
            nativeLayout.PixelFormatOffset);
        Assert.Equal(OffsetOfRenderRequest(nameof(NativePreviewRenderRequestRaw.SourceImageFormat)),
            nativeLayout.SourceImageFormatOffset);
        Assert.Equal(OffsetOfRenderRequest(nameof(NativePreviewRenderRequestRaw.RowStride)),
            nativeLayout.RowStrideOffset);
        Assert.Equal(OffsetOfRenderRequest(nameof(NativePreviewRenderRequestRaw.Data)), nativeLayout.DataOffset);
        Assert.Equal(OffsetOfRenderRequest(nameof(NativePreviewRenderRequestRaw.DataSize)),
            nativeLayout.DataSizeOffset);
        Assert.Equal(OffsetOfRenderRequest(nameof(NativePreviewRenderRequestRaw.IccProfileData)),
            nativeLayout.IccProfileDataOffset);
        Assert.Equal(OffsetOfRenderRequest(nameof(NativePreviewRenderRequestRaw.IccProfileSize)),
            nativeLayout.IccProfileSizeOffset);
        Assert.Equal(OffsetOfRenderRequest(nameof(NativePreviewRenderRequestRaw.CompositionJsonUtf8)),
            nativeLayout.CompositionJsonUtf8Offset);
        Assert.Equal(OffsetOfRenderRequest(nameof(NativePreviewRenderRequestRaw.CompositionJsonSize)),
            nativeLayout.CompositionJsonSizeOffset);
    }

    [Fact]
    public void Native_and_managed_preview_file_render_request_layouts_match()
    {
        var status = NativePreviewFrameInterop.GetNativePreviewFileRenderRequestAbiLayout(out var nativeLayout);

        Assert.Equal(NativePreviewFrameStatus.Success, status);
        Assert.Equal((uint)Marshal.SizeOf<NativePreviewFileRenderRequestRaw>(), nativeLayout.StructSize);
        Assert.Equal(OffsetOfFileRenderRequest(nameof(NativePreviewFileRenderRequestRaw.SourceImageFormat)),
            nativeLayout.SourceImageFormatOffset);
        Assert.Equal(OffsetOfFileRenderRequest(nameof(NativePreviewFileRenderRequestRaw.SourcePathUtf8)),
            nativeLayout.SourcePathUtf8Offset);
        Assert.Equal(OffsetOfFileRenderRequest(nameof(NativePreviewFileRenderRequestRaw.SourcePathSize)),
            nativeLayout.SourcePathSizeOffset);
        Assert.Equal(OffsetOfFileRenderRequest(nameof(NativePreviewFileRenderRequestRaw.CompositionJsonUtf8)),
            nativeLayout.CompositionJsonUtf8Offset);
        Assert.Equal(OffsetOfFileRenderRequest(nameof(NativePreviewFileRenderRequestRaw.CompositionJsonSize)),
            nativeLayout.CompositionJsonSizeOffset);
    }

    [Fact]
    public void Native_and_managed_preview_proxy_layouts_match()
    {
        Assert.Equal(
            NativePreviewFrameStatus.Success,
            NativePreviewFrameInterop.GetNativePreviewProxyRequestAbiLayout(out var requestLayout));
        Assert.Equal((uint)Marshal.SizeOf<NativePreviewProxyRequestRaw>(), requestLayout.StructSize);
        Assert.Equal(OffsetOfProxyRequest(nameof(NativePreviewProxyRequestRaw.SourceImageFormat)),
            requestLayout.SourceImageFormatOffset);
        Assert.Equal(OffsetOfProxyRequest(nameof(NativePreviewProxyRequestRaw.Orientation)),
            requestLayout.OrientationOffset);
        Assert.Equal(OffsetOfProxyRequest(nameof(NativePreviewProxyRequestRaw.ColorConfiguration)),
            requestLayout.ColorConfigurationOffset);
        Assert.Equal(OffsetOfProxyRequest(nameof(NativePreviewProxyRequestRaw.TargetLongEdge)),
            requestLayout.TargetLongEdgeOffset);
        Assert.Equal(OffsetOfProxyRequest(nameof(NativePreviewProxyRequestRaw.SourcePathUtf8)),
            requestLayout.SourcePathUtf8Offset);
        Assert.Equal(OffsetOfProxyRequest(nameof(NativePreviewProxyRequestRaw.SourcePathSize)),
            requestLayout.SourcePathSizeOffset);

        Assert.Equal(
            NativePreviewFrameStatus.Success,
            NativePreviewFrameInterop.GetNativePreviewProxyAbiLayout(out var proxyLayout));
        Assert.Equal((uint)Marshal.SizeOf<NativePreviewProxyRaw>(), proxyLayout.StructSize);
        Assert.Equal(OffsetOfProxy(nameof(NativePreviewProxyRaw.Width)), proxyLayout.WidthOffset);
        Assert.Equal(OffsetOfProxy(nameof(NativePreviewProxyRaw.Height)), proxyLayout.HeightOffset);
        Assert.Equal(OffsetOfProxy(nameof(NativePreviewProxyRaw.SourceImageFormat)),
            proxyLayout.SourceImageFormatOffset);
        Assert.Equal(OffsetOfProxy(nameof(NativePreviewProxyRaw.ColorConfiguration)),
            proxyLayout.ColorConfigurationOffset);
        Assert.Equal(OffsetOfProxy(nameof(NativePreviewProxyRaw.ProxyHandle)), proxyLayout.ProxyHandleOffset);

        Assert.Equal(
            NativePreviewFrameStatus.Success,
            NativePreviewFrameInterop.GetNativePreviewProxyRenderRequestAbiLayout(out var renderLayout));
        Assert.Equal((uint)Marshal.SizeOf<NativePreviewProxyRenderRequestRaw>(), renderLayout.StructSize);
        Assert.Equal(OffsetOfProxyRenderRequest(nameof(NativePreviewProxyRenderRequestRaw.ProxyHandle)),
            renderLayout.ProxyHandleOffset);
        Assert.Equal(OffsetOfProxyRenderRequest(nameof(NativePreviewProxyRenderRequestRaw.CompositionJsonUtf8)),
            renderLayout.CompositionJsonUtf8Offset);
        Assert.Equal(OffsetOfProxyRenderRequest(nameof(NativePreviewProxyRenderRequestRaw.CompositionJsonSize)),
            renderLayout.CompositionJsonSizeOffset);

        Assert.Equal(
            NativePreviewFrameStatus.Success,
            NativePreviewFrameInterop.GetNativePreviewProxyRawFrameRequestAbiLayout(out var rawFrameLayout));
        Assert.Equal((uint)Marshal.SizeOf<NativePreviewProxyRawFrameRequestRaw>(), rawFrameLayout.StructSize);
        Assert.Equal(
            (uint)Marshal.OffsetOf<NativePreviewProxyRawFrameRequestRaw>(
                nameof(NativePreviewProxyRawFrameRequestRaw.ProxyHandle)),
            rawFrameLayout.ProxyHandleOffset);
        Assert.Equal(
            (uint)Marshal.OffsetOf<NativePreviewProxyRawFrameRequestRaw>(
                nameof(NativePreviewProxyRawFrameRequestRaw.TargetLongEdge)),
            rawFrameLayout.TargetLongEdgeOffset);
    }

    [Fact]
    public void Managed_factory_decodes_a_source_file_and_returns_an_owned_preview_frame()
    {
        var sourcePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");
        Assert.True(File.Exists(sourcePath));

        using var pngStream = File.OpenRead(sourcePath);
        var imageSize = ImageBinaryHeaderReader.Read(
            pngStream,
            ImageHeaderReadOptions.Dimensions).Dimensions!.Value;
        using var sourcePathUtf8 = new UnmanagedBuffer(Encoding.UTF8.GetBytes(sourcePath));
        using var compositionJsonUtf8 = new UnmanagedBuffer(Encoding.UTF8.GetBytes(
            CreateIdentityComposition(imageSize.Width, imageSize.Height)));
        var request = new NativePreviewFileRenderRequestRaw
        {
            SourceImageFormat   = NativePreviewSourceImageFormat.Png,
            SourcePathUtf8      = sourcePathUtf8.Pointer,
            SourcePathSize      = (ulong)sourcePathUtf8.Length,
            CompositionJsonUtf8 = compositionJsonUtf8.Pointer,
            CompositionJsonSize = (ulong)compositionJsonUtf8.Length,
        };

        using var frame = ManagedNativePreviewFrameFactory.CreatePreviewFrameFromFile(in request);

        Assert.Equal((uint)imageSize.Width, frame.Width);
        Assert.Equal((uint)imageSize.Height, frame.Height);
        Assert.Equal(NativePreviewPixelFormat.Bgra8, frame.PixelFormat);
        Assert.Equal(NativePreviewAlphaMode.Premultiplied, frame.AlphaMode);
        Assert.NotEqual(IntPtr.Zero, frame.Data);
    }

    [Fact]
    public void Managed_proxy_normalizes_orientation_and_can_render_multiple_frames()
    {
        var sourcePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");
        Assert.True(File.Exists(sourcePath));

        using var sourcePathUtf8 = new UnmanagedBuffer(Encoding.UTF8.GetBytes(sourcePath));
        var request = new NativePreviewProxyRequestRaw
        {
            SourceImageFormat  = NativePreviewSourceImageFormat.Png,
            Orientation        = NativePreviewImageOrientation.Rotate90Clockwise,
            ColorConfiguration = NativePreviewColorConfiguration.SourceIccToSrgb,
            TargetLongEdge     = 1024U,
            SourcePathUtf8     = sourcePathUtf8.Pointer,
            SourcePathSize     = (ulong)sourcePathUtf8.Length,
        };

        using var proxy = ManagedNativePreviewProxyFactory.CreatePreviewProxy(in request);
        Assert.Equal(1024U, proxy.Width);
        Assert.Equal(1024U, proxy.Height);
        Assert.Equal(NativePreviewColorConfiguration.SourceIccToSrgb, proxy.ColorConfiguration);

        using var composition = new UnmanagedBuffer(Encoding.UTF8.GetBytes(
            CreateIdentityComposition((int)proxy.Width, (int)proxy.Height)));
        using var firstFrame  = proxy.CreateFrame(composition.Pointer, (ulong)composition.Length);
        using var secondFrame = proxy.CreateFrame(composition.Pointer, (ulong)composition.Length);

        Assert.Equal(proxy.Width, firstFrame.Width);
        Assert.Equal(proxy.Height, firstFrame.Height);
        Assert.Equal(proxy.Width, secondFrame.Width);
        Assert.Equal(proxy.Height, secondFrame.Height);
    }

    [Fact]
    public void Managed_factory_renders_borrowed_prepared_pixels_into_an_owned_preview_frame()
    {
        using var pixels = new UnmanagedBuffer([
            200, 100, 50, 128,
            10, 20, 30, 255,
            0xcd, 0xcd, 0xcd, 0xcd,
        ]);
        using var composition = new UnmanagedBuffer(Encoding.UTF8.GetBytes(IdentityComposition));
        var request = new NativePreviewRenderRequestRaw
        {
            Width               = 2U,
            Height              = 1U,
            PixelFormat         = NativePreviewInputPixelFormat.Rgba8,
            SourceImageFormat   = NativePreviewSourceImageFormat.Png,
            RowStride           = 12U,
            Data                = pixels.Pointer,
            DataSize            = (ulong)pixels.Length,
            CompositionJsonUtf8 = composition.Pointer,
            CompositionJsonSize = (ulong)composition.Length,
        };

        using var frame = ManagedNativePreviewFrameFactory.CreatePreviewFrame(in request);

        Assert.Equal(2U, frame.Width);
        Assert.Equal(1U, frame.Height);
        Assert.Equal(NativePreviewPixelFormat.Bgra8, frame.PixelFormat);
        Assert.Equal(NativePreviewAlphaMode.Premultiplied, frame.AlphaMode);
        Assert.Equal(8UL, frame.RowStride);
        Assert.Equal(8UL, frame.DataSize);
        Assert.Equal(25, Marshal.ReadByte(frame.Data, 0));
        Assert.Equal(50, Marshal.ReadByte(frame.Data, 1));
        Assert.Equal(100, Marshal.ReadByte(frame.Data, 2));
        Assert.Equal(128, Marshal.ReadByte(frame.Data, 3));
        Assert.Equal(30, Marshal.ReadByte(frame.Data, 4));
        Assert.Equal(20, Marshal.ReadByte(frame.Data, 5));
        Assert.Equal(10, Marshal.ReadByte(frame.Data, 6));
        Assert.Equal(255, Marshal.ReadByte(frame.Data, 7));
    }

    [Fact]
    public void Managed_factory_rejects_an_invalid_borrowed_render_request()
    {
        using var pixels             = new UnmanagedBuffer([0, 0, 0]);
        using var invalidComposition = new UnmanagedBuffer(Encoding.UTF8.GetBytes("{"));
        var request = new NativePreviewRenderRequestRaw
        {
            Width               = 1U,
            Height              = 1U,
            PixelFormat         = NativePreviewInputPixelFormat.Rgb8,
            SourceImageFormat   = NativePreviewSourceImageFormat.Png,
            RowStride           = 3U,
            Data                = pixels.Pointer,
            DataSize            = 3U,
            CompositionJsonUtf8 = invalidComposition.Pointer,
            CompositionJsonSize = 1U,
        };

        Assert.Throws<InvalidOperationException>(() => ManagedNativePreviewFrameFactory.CreatePreviewFrame(in request));
    }

    [Fact]
    public void Managed_validator_rejects_an_invalid_contract_without_taking_ownership()
    {
        var invalid = new NativePreviewFrameRaw
        {
            Width       = 1U,
            Height      = 1U,
            PixelFormat = NativePreviewPixelFormat.Bgra8,
            AlphaMode   = NativePreviewAlphaMode.Premultiplied,
            RowStride   = 3UL,
            Data        = new IntPtr(1),
            DataSize    = 3UL,
            FrameHandle = new IntPtr(2),
        };

        Assert.False(NativePreviewFrameValidator.TryValidate(invalid, out var error));
        Assert.NotNull(error);

        invalid.RowStride = ulong.MaxValue;
        invalid.DataSize  = ulong.MaxValue;
        invalid.Height    = 2U;
        Assert.False(NativePreviewFrameValidator.TryValidate(invalid, out error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Managed_validator_rejects_all_invalid_frame_variants_and_reports_exact_sizes()
    {
        var valid = new NativePreviewFrameRaw
        {
            Width       = 3U,
            Height      = 2U,
            PixelFormat = NativePreviewPixelFormat.Bgra8,
            AlphaMode   = NativePreviewAlphaMode.Premultiplied,
            RowStride   = 16UL,
            Data        = new IntPtr(1),
            DataSize    = 32UL,
            FrameHandle = new IntPtr(2),
        };

        Assert.True(NativePreviewFrameValidator.TryValidate(valid, out var rowCopyBytes, out var requiredDataSize,
            out var okError));
        Assert.Null(okError);
        Assert.Equal(12UL, rowCopyBytes);
        Assert.Equal(32UL, requiredDataSize);

        NativePreviewFrameRaw[] invalids =
        [
            valid with { Width = 0U },
            valid with { Height = 0U },
            valid with { PixelFormat = (NativePreviewPixelFormat)99 },
            valid with { AlphaMode = (NativePreviewAlphaMode)99 },
            valid with { Data = IntPtr.Zero },
            valid with { FrameHandle = IntPtr.Zero },
            valid with { Width = uint.MaxValue, RowStride = ulong.MaxValue, DataSize = ulong.MaxValue },
            valid with { RowStride = 11UL },
            valid with { RowStride = ulong.MaxValue / 2UL + 1UL, DataSize = ulong.MaxValue },
            valid with { DataSize = 31UL },
        ];

        foreach (var invalid in invalids)
        {
            Assert.False(NativePreviewFrameValidator.TryValidate(invalid, out var copy, out var required,
                out var error));
            Assert.Equal(0UL, copy);
            Assert.Equal(0UL, required);
            Assert.False(string.IsNullOrWhiteSpace(error));
        }
    }

    private static uint OffsetOf(string fieldName)
    {
        return checked((uint)Marshal.OffsetOf<NativePreviewFrameRaw>(fieldName).ToInt64());
    }

    private static uint OffsetOfRenderRequest(string fieldName)
    {
        return checked((uint)Marshal.OffsetOf<NativePreviewRenderRequestRaw>(fieldName).ToInt64());
    }

    private static uint OffsetOfFileRenderRequest(string fieldName)
    {
        return checked((uint)Marshal.OffsetOf<NativePreviewFileRenderRequestRaw>(fieldName).ToInt64());
    }

    private static uint OffsetOfProxyRequest(string fieldName)
    {
        return checked((uint)Marshal.OffsetOf<NativePreviewProxyRequestRaw>(fieldName).ToInt64());
    }

    private static uint OffsetOfProxy(string fieldName)
    {
        return checked((uint)Marshal.OffsetOf<NativePreviewProxyRaw>(fieldName).ToInt64());
    }

    private static uint OffsetOfProxyRenderRequest(string fieldName)
    {
        return checked((uint)Marshal.OffsetOf<NativePreviewProxyRenderRequestRaw>(fieldName).ToInt64());
    }

    private static string CreateIdentityComposition(int width, int height)
    {
        return $$"""
                 {
                   "layout": {
                     "canvasSize": { "width": {{width}}, "height": {{height}} },
                     "imageBounds": { "x": 0, "y": 0, "width": {{width}}, "height": {{height}} },
                     "frame": {
                       "top": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
                       "right": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
                       "bottom": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
                       "left": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null }
                     },
                     "overlays": []
                   },
                   "infoBarPlacements": []
                 }
                 """;
    }

    private sealed class UnmanagedBuffer : IDisposable
    {
        public UnmanagedBuffer(byte[] data)
        {
            ArgumentNullException.ThrowIfNull(data);
            if (data.Length == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(data));
            }

            Pointer = Marshal.AllocHGlobal(data.Length);
            Length  = data.Length;
            Marshal.Copy(data, 0, Pointer, data.Length);
        }

        public IntPtr Pointer
        {
            get;
            private set;
        }

        public int Length
        {
            get;
        }

        public void Dispose()
        {
            var pointer = Pointer;
            Pointer = IntPtr.Zero;
            if (pointer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(pointer);
            }
        }
    }
}
