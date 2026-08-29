using System.Buffers.Binary;
using Watermark.App.Models.Images;
using Watermark.App.Models.Rendering;

namespace Watermark.App.Services.Images;

/// <summary>
/// Reads just the image-container facts needed for a collection item and its
/// thumbnail request. It never launches ExifTool or decodes source pixels.
/// </summary>
public sealed class ImageProbeService
{
    public ImageProbe Probe(string imagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);

        var sourcePath = Path.GetFullPath(imagePath);
        var fileInfo = new FileInfo(sourcePath);
        if (!fileInfo.Exists)
        {
            throw new FileNotFoundException("The selected image file was not found.", sourcePath);
        }

        using var stream = new FileStream(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            FileOptions.SequentialScan);
        var format = DetectFormat(stream);
        var encodedSize = ImageDimensionReader.Read(stream, format);
        var orientation = format == ImageFileFormat.Jpeg
            ? ReadJpegOrientation(sourcePath)
            : 1;
        var normalizedSize = orientation is >= 5 and <= 8
            ? new RasterImageSize(encodedSize.Height, encodedSize.Width)
            : encodedSize;

        return new ImageProbe(
            sourcePath,
            new ImageFileVersion(fileInfo.Length, fileInfo.LastWriteTimeUtc.Ticks),
            sourcePath,
            format,
            encodedSize,
            normalizedSize,
            orientation);
    }

    private static ImageFileFormat DetectFormat(Stream stream)
    {
        Span<byte> signature = stackalloc byte[8];
        stream.Position = 0;
        var read = stream.Read(signature);
        stream.Position = 0;
        if (read >= 3 && signature[..3].SequenceEqual(new byte[] { 0xFF, 0xD8, 0xFF }))
        {
            return ImageFileFormat.Jpeg;
        }

        if (read == signature.Length
            && signature.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
        {
            return ImageFileFormat.Png;
        }

        throw new InvalidDataException("Only JPEG and PNG source images are supported.");
    }

    private static int ReadJpegOrientation(string sourcePath)
    {
        using var stream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
        if (ReadByte(stream) != 0xFF || ReadByte(stream) != 0xD8)
        {
            return 1;
        }

        while (stream.Position < stream.Length)
        {
            byte prefix;
            do
            {
                prefix = ReadByte(stream);
            } while (prefix != 0xFF && stream.Position < stream.Length);

            byte marker;
            do
            {
                marker = ReadByte(stream);
            } while (marker == 0xFF && stream.Position < stream.Length);

            if (marker is 0xDA or 0xD9)
            {
                return 1;
            }

            if (marker is 0x01 or >= 0xD0 and <= 0xD7)
            {
                continue;
            }

            Span<byte> lengthBytes = stackalloc byte[2];
            stream.ReadExactly(lengthBytes);
            var length = BinaryPrimitives.ReadUInt16BigEndian(lengthBytes);
            if (length < 2 || stream.Length - stream.Position < length - 2)
            {
                return 1;
            }

            if (marker != 0xE1)
            {
                stream.Seek(length - 2, SeekOrigin.Current);
                continue;
            }

            var payload = new byte[length - 2];
            stream.ReadExactly(payload);
            if (payload.Length < 14 || !payload.AsSpan(0, 6).SequenceEqual("Exif\0\0"u8))
            {
                continue;
            }

            return ReadExifOrientation(payload.AsSpan(6));
        }

        return 1;
    }

    private static int ReadExifOrientation(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8)
        {
            return 1;
        }

        var littleEndian = tiff[0] == (byte)'I' && tiff[1] == (byte)'I';
        if ((!littleEndian && !(tiff[0] == (byte)'M' && tiff[1] == (byte)'M'))
            || ReadUInt16(tiff, 2, littleEndian) != 42)
        {
            return 1;
        }

        var ifdOffset = ReadUInt32(tiff, 4, littleEndian);
        if (ifdOffset > tiff.Length - 2)
        {
            return 1;
        }

        var entryCount = ReadUInt16(tiff, checked((int)ifdOffset), littleEndian);
        var entriesStart = checked((long)ifdOffset + 2);
        if (entriesStart + entryCount * 12L > tiff.Length)
        {
            return 1;
        }

        for (var index = 0; index < entryCount; index++)
        {
            var entryOffset = checked((int)(entriesStart + index * 12L));
            if (ReadUInt16(tiff, entryOffset, littleEndian) != 0x0112
                || ReadUInt16(tiff, entryOffset + 2, littleEndian) != 3
                || ReadUInt32(tiff, entryOffset + 4, littleEndian) != 1)
            {
                continue;
            }

            var orientation = ReadUInt16(tiff, entryOffset + 8, littleEndian);
            return orientation is >= 1 and <= 8 ? orientation : 1;
        }

        return 1;
    }

    private static byte ReadByte(Stream stream)
    {
        var value = stream.ReadByte();
        if (value < 0)
        {
            throw new InvalidDataException("The JPEG file ended unexpectedly.");
        }

        return (byte)value;
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> bytes, int offset, bool littleEndian)
    {
        if (offset < 0 || bytes.Length - offset < 2)
        {
            throw new InvalidDataException("The EXIF TIFF offset is invalid.");
        }

        return littleEndian
            ? BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..])
            : BinaryPrimitives.ReadUInt16BigEndian(bytes[offset..]);
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> bytes, int offset, bool littleEndian)
    {
        if (offset < 0 || bytes.Length - offset < 4)
        {
            throw new InvalidDataException("The EXIF TIFF offset is invalid.");
        }

        return littleEndian
            ? BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..])
            : BinaryPrimitives.ReadUInt32BigEndian(bytes[offset..]);
    }
}
