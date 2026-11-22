using System.Runtime.InteropServices;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Models.Native;

/// <summary>V2 has an unchanged V1 layout prefix, with a separate size/version contract.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativePreviewDiagnosticsV2Raw
{
    internal static readonly uint Size = checked((uint)Marshal.SizeOf<NativePreviewDiagnosticsV2Raw>());
    public                   NativePreviewDiagnosticsRaw Preview;
    public                   ulong ProfileResolveMicroseconds;
    public                   ulong TransformCreateMicroseconds;
    public                   ulong AlphaScanMicroseconds;
    public                   ulong SourceToXyzMicroseconds;
    public                   ulong DestinationToXyzMicroseconds;
    public                   ulong BlendMicroseconds;
    public                   ulong FromXyzMicroseconds;
    public                   ulong CopyMicroseconds;
    public                   ulong OpaqueRows;
    public                   ulong TransparentRows;
    public                   ulong MixedRows;

    public readonly PreviewNativeTiming ToTiming() => Preview.ToTiming() with
    {
        PhotoComposite = Preview.Version == 2
            ? new PreviewPhotoCompositeTiming(
                OpaqueRows, TransparentRows, MixedRows,
                Array.AsReadOnly(new[]
                {
                    new PreviewNativeStageTiming("profile_resolve", ProfileResolveMicroseconds / 1000d),
                    new PreviewNativeStageTiming("transform_create", TransformCreateMicroseconds / 1000d),
                    new PreviewNativeStageTiming("alpha_scan", AlphaScanMicroseconds / 1000d),
                    new PreviewNativeStageTiming("source_to_xyz", SourceToXyzMicroseconds / 1000d),
                    new PreviewNativeStageTiming("destination_to_xyz", DestinationToXyzMicroseconds / 1000d),
                    new PreviewNativeStageTiming("blend", BlendMicroseconds / 1000d),
                    new PreviewNativeStageTiming("from_xyz", FromXyzMicroseconds / 1000d),
                    new PreviewNativeStageTiming("copy", CopyMicroseconds / 1000d),
                }))
            : null,
    };
}
