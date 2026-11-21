using Parergon.App.Models.Native;

namespace Parergon.App.Services.Native;

internal static class NativeImageOrientationMapper
{
    internal static NativePreviewImageOrientation Map(int? orientation)
    {
        return orientation is >= (int)NativePreviewImageOrientation.Normal
            and <= (int)NativePreviewImageOrientation.Rotate90CounterClockwise
            ? (NativePreviewImageOrientation)orientation.Value
            : NativePreviewImageOrientation.Normal;
    }
}
