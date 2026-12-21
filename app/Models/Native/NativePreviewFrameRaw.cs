using System.Runtime.InteropServices;

namespace Parergon.App.Models.Native;

public enum NativePreviewPixelFormat : uint
{
    Unknown = 0,
    Bgra8   = 1,
}

public enum NativePreviewAlphaMode : uint
{
    Unknown       = 0,
    Premultiplied = 1,
}

public enum NativePreviewInputPixelFormat : uint
{
    Unknown = 0,
    Rgb8    = 1,
    Rgba8   = 2,
    Rgb16   = 3,
    Rgba16  = 4,
}

public enum NativePreviewSourceImageFormat : uint
{
    Unknown = 0,
    Jpeg    = 1,
    Png     = 2,
}

public enum NativePreviewColorConfiguration : uint
{
    Unknown         = 0,
    SourceIccToSrgb = 1,
}

public enum NativePreviewImageOrientation : uint
{
    Normal                   = 1,
    FlipHorizontal           = 2,
    Rotate180                = 3,
    FlipVertical             = 4,
    Transpose                = 5,
    Rotate90Clockwise        = 6,
    Transverse               = 7,
    Rotate90CounterClockwise = 8,
}

public enum NativePreviewFrameStatus
{
    Success          = 0,
    InvalidArgument  = 1,
    InvalidContract  = 2,
    Overflow         = 3,
    AllocationFailed = 4,
    InternalError    = 5,
}

/// <summary>
/// Non-owning P/Invoke representation of a NativePreviewFrame. Copies of this
/// struct never copy FrameHandle ownership. Only the internal Raw-to-managed
/// factory may transfer a returned handle into a SafePreviewFrameHandle.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct NativePreviewFrameRaw
{
    public uint                     Width;
    public uint                     Height;
    public NativePreviewPixelFormat PixelFormat;
    public NativePreviewAlphaMode   AlphaMode;
    public ulong                    RowStride;
    public IntPtr                   Data;
    public ulong                    DataSize;
    public IntPtr                   FrameHandle;
}

/// <summary>
/// Borrowed P/Invoke input for the synchronous Native preview producer. The
/// pointed-to pixels, ICC bytes, and UTF-8 composition JSON must remain valid
/// only until the creating call returns; this struct owns none of them.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct NativePreviewRenderRequestRaw
{
    public uint                           Width;
    public uint                           Height;
    public NativePreviewInputPixelFormat  PixelFormat;
    public NativePreviewSourceImageFormat SourceImageFormat;
    public ulong                          RowStride;
    public IntPtr                         Data;
    public ulong                          DataSize;
    public IntPtr                         IccProfileData;
    public ulong                          IccProfileSize;
    public IntPtr                         CompositionJsonUtf8;
    public ulong                          CompositionJsonSize;
}

/// <summary>
/// Borrowed P/Invoke input for the synchronous Native file-preview producer.
/// Native decodes and releases prepared pixels inside the call, so this struct
/// exposes neither pixel storage nor a prepared-image ownership handle.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct NativePreviewFileRenderRequestRaw
{
    public NativePreviewSourceImageFormat SourceImageFormat;
    public IntPtr                         SourcePathUtf8;
    public ulong                          SourcePathSize;
    public IntPtr                         CompositionJsonUtf8;
    public ulong                          CompositionJsonSize;
}

/// <summary>
/// Borrowed P/Invoke request that creates a Native-owned decoded source proxy.
/// Zero TargetLongEdge requests the oriented original resolution.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct NativePreviewProxyRequestRaw
{
    public NativePreviewSourceImageFormat  SourceImageFormat;
    public NativePreviewImageOrientation   Orientation;
    public NativePreviewColorConfiguration ColorConfiguration;
    public uint                            TargetLongEdge;
    public IntPtr                          SourcePathUtf8;
    public ulong                           SourcePathSize;
}

/// <summary>
/// Non-owning ABI description of a Native source proxy. ProxyHandle ownership
/// transfers only through ManagedNativePreviewProxyFactory.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct NativePreviewProxyRaw
{
    public uint                            Width;
    public uint                            Height;
    public NativePreviewSourceImageFormat  SourceImageFormat;
    public NativePreviewColorConfiguration ColorConfiguration;
    public IntPtr                          ProxyHandle;
}

/// <summary>
/// Borrowed render request over an owned ManagedNativePreviewProxy. This raw
/// value owns neither the proxy handle nor its composition JSON.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct NativePreviewProxyRenderRequestRaw
{
    public IntPtr ProxyHandle;
    public IntPtr CompositionJsonUtf8;
    public ulong  CompositionJsonSize;
}

/// <summary>
/// Borrowed lightweight raw preview request over an owned ManagedNativePreviewProxy.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct NativePreviewProxyRawFrameRequestRaw
{
    public IntPtr ProxyHandle;
    public uint   TargetLongEdge;
}

/// <summary>
/// Borrowed request for the independent source-thumbnail native producer.
/// It intentionally has no template, preview revision, zoom, or composition
/// fields. Native returns the existing owned BGRA8 frame contract.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct NativeThumbnailRequestRaw
{
    public NativePreviewSourceImageFormat  SourceImageFormat;
    public NativePreviewImageOrientation   Orientation;
    public NativePreviewColorConfiguration ColorConfiguration;
    public uint                            TargetLongEdge;
    public IntPtr                          SourcePathUtf8;
    public ulong                           SourcePathSize;
}

/// <summary>
/// Native ABI metadata used only to verify P/Invoke layout conformance.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct NativePreviewFrameAbiLayout
{
    public uint StructSize;
    public uint WidthOffset;
    public uint HeightOffset;
    public uint PixelFormatOffset;
    public uint AlphaModeOffset;
    public uint RowStrideOffset;
    public uint DataOffset;
    public uint DataSizeOffset;
    public uint FrameHandleOffset;
}

/// <summary>
/// Native ABI metadata used only to verify preview-render request P/Invoke
/// layout conformance.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct NativePreviewRenderRequestAbiLayout
{
    public uint StructSize;
    public uint WidthOffset;
    public uint HeightOffset;
    public uint PixelFormatOffset;
    public uint SourceImageFormatOffset;
    public uint RowStrideOffset;
    public uint DataOffset;
    public uint DataSizeOffset;
    public uint IccProfileDataOffset;
    public uint IccProfileSizeOffset;
    public uint CompositionJsonUtf8Offset;
    public uint CompositionJsonSizeOffset;
}

/// <summary>
/// Native ABI metadata used only to verify file-preview request P/Invoke
/// layout conformance.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct NativePreviewFileRenderRequestAbiLayout
{
    public uint StructSize;
    public uint SourceImageFormatOffset;
    public uint SourcePathUtf8Offset;
    public uint SourcePathSizeOffset;
    public uint CompositionJsonUtf8Offset;
    public uint CompositionJsonSizeOffset;
}

[StructLayout(LayoutKind.Sequential)]
public struct NativePreviewProxyRequestAbiLayout
{
    public uint StructSize;
    public uint SourceImageFormatOffset;
    public uint OrientationOffset;
    public uint ColorConfigurationOffset;
    public uint TargetLongEdgeOffset;
    public uint SourcePathUtf8Offset;
    public uint SourcePathSizeOffset;
}

[StructLayout(LayoutKind.Sequential)]
public struct NativePreviewProxyAbiLayout
{
    public uint StructSize;
    public uint WidthOffset;
    public uint HeightOffset;
    public uint SourceImageFormatOffset;
    public uint ColorConfigurationOffset;
    public uint ProxyHandleOffset;
}

[StructLayout(LayoutKind.Sequential)]
public struct NativePreviewProxyRenderRequestAbiLayout
{
    public uint StructSize;
    public uint ProxyHandleOffset;
    public uint CompositionJsonUtf8Offset;
    public uint CompositionJsonSizeOffset;
}

[StructLayout(LayoutKind.Sequential)]
public struct NativePreviewProxyRawFrameRequestAbiLayout
{
    public uint StructSize;
    public uint ProxyHandleOffset;
    public uint TargetLongEdgeOffset;
}
