using System.Buffers.Binary;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Images;

/// <summary>
/// Reads raster dimensions from JPEG and PNG container headers without decoding pixels.
/// </summary>
internal static class ImageDimensionReader
{
    public static RasterImageSize Read(Stream stream, ImageFileFormat format)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead)
        {
            throw new ArgumentException("The image stream must be readable.", nameof(stream));
        }

        if (stream.CanSeek)
        {
            stream.Position = 0;
        }

        return format switch
        {
            ImageFileFormat.Jpeg => ReadJpeg(stream),
            ImageFileFormat.Png => ReadPng(stream),
            _ => throw new InvalidDataException($"Unsupported image format '{format}'."),
        };
    }

    public static RasterImageSize Read(ReadOnlySpan<byte> source, ImageFileFormat format)
    {
        return format switch
        {
            ImageFileFormat.Jpeg => ReadJpeg(source),
            ImageFileFormat.Png => ReadPng(source),
            _ => throw new InvalidDataException($"Unsupported image format '{format}'."),
        };
    }

    private static RasterImageSize ReadJpeg(ReadOnlySpan<byte> source)
    {
        if (source.Length < 4 || source[0] != 0xFF || source[1] != 0xD8)
        {
            throw new InvalidDataException("The JPEG start marker is missing.");
        }

        var offset = 2;
        while (offset < source.Length)
        {
            if (source[offset] != 0xFF)
            {
                offset++;
                continue;
            }

            while (offset < source.Length && source[offset] == 0xFF)
            {
                offset++;
            }

            if (offset >= source.Length)
            {
                break;
            }

            var marker = source[offset++];
            if (marker is 0xD9 or 0xDA)
            {
                break;
            }

            if (marker is 0x01 or >= 0xD0 and <= 0xD7)
            {
                continue;
            }

            if (offset + 2 > source.Length)
            {
                break;
            }

            var segmentLength = BinaryPrimitives.ReadUInt16BigEndian(source.Slice(offset, 2));
            offset += 2;
            if (segmentLength < 2 || offset + segmentLength - 2 > source.Length)
            {
                break;
            }

            var payload = source.Slice(offset, segmentLength - 2);
            offset += segmentLength - 2;

            if (!IsStartOfFrame(marker) || payload.Length < 5)
            {
                continue;
            }

            var height = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(1, 2));
            var width  = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(3, 2));
            return new RasterImageSize(width, height);
        }

        throw new InvalidDataException("The JPEG does not contain a start-of-frame segment.");
    }

    private static RasterImageSize ReadJpeg(Stream stream)
    {
        if (ReadRequiredByte(stream) != 0xFF || ReadRequiredByte(stream) != 0xD8)
        {
            throw new InvalidDataException("The JPEG start marker is missing.");
        }

        while (true)
        {
            byte markerPrefix;
            do
            {
                markerPrefix = ReadRequiredByte(stream);
            } while (markerPrefix != 0xFF);

            byte marker;
            do
            {
                marker = ReadRequiredByte(stream);
            } while (marker == 0xFF);

            if (marker is 0xD9 or 0xDA)
            {
                break;
            }

            if (marker is 0x01 or >= 0xD0 and <= 0xD7)
            {
                continue;
            }

            var segmentLength = ReadUInt16BigEndian(stream);
            if (segmentLength < 2)
            {
                throw new InvalidDataException("The JPEG contains an invalid marker segment.");
            }

            var payloadLength = segmentLength - 2;
            if (IsStartOfFrame(marker))
            {
                if (payloadLength < 5)
                {
                    throw new InvalidDataException("The JPEG start-of-frame segment is incomplete.");
                }

                _ = ReadRequiredByte(stream);
                var height = ReadUInt16BigEndian(stream);
                var width  = ReadUInt16BigEndian(stream);
                return new RasterImageSize(width, height);
            }

            SkipRequired(stream, payloadLength);
        }

        throw new InvalidDataException("The JPEG does not contain a start-of-frame segment.");
    }

    private static RasterImageSize ReadPng(ReadOnlySpan<byte> source)
    {
        if (source.Length < 24 || !source[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
        {
            throw new InvalidDataException("The PNG signature is missing.");
        }

        var ihdrLength = BinaryPrimitives.ReadUInt32BigEndian(source.Slice(8, 4));
        if (ihdrLength != 13 || !source.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            throw new InvalidDataException("The PNG IHDR chunk is missing.");
        }

        var width  = BinaryPrimitives.ReadUInt32BigEndian(source.Slice(16, 4));
        var height = BinaryPrimitives.ReadUInt32BigEndian(source.Slice(20, 4));
        if (width > int.MaxValue || height > int.MaxValue)
        {
            throw new InvalidDataException("The PNG dimensions are too large.");
        }

        return new RasterImageSize((int)width, (int)height);
    }

    private static RasterImageSize ReadPng(Stream stream)
    {
        Span<byte> header = stackalloc byte[24];
        stream.ReadExactly(header);
        return ReadPng(header);
    }

    private static byte ReadRequiredByte(Stream stream)
    {
        var value = stream.ReadByte();
        if (value < 0)
        {
            throw new InvalidDataException("The image file ended unexpectedly.");
        }

        return (byte)value;
    }

    private static ushort ReadUInt16BigEndian(Stream stream)
    {
        Span<byte> bytes = stackalloc byte[2];
        stream.ReadExactly(bytes);
        return BinaryPrimitives.ReadUInt16BigEndian(bytes);
    }

    private static void SkipRequired(Stream stream, int bytesToSkip)
    {
        if (bytesToSkip <= 0)
        {
            return;
        }

        if (stream.CanSeek)
        {
            if (stream.Length - stream.Position < bytesToSkip)
            {
                throw new InvalidDataException("The image file ended unexpectedly.");
            }

            stream.Seek(bytesToSkip, SeekOrigin.Current);
            return;
        }

        Span<byte> buffer    = stackalloc byte[512];
        var        remaining = bytesToSkip;
        while (remaining > 0)
        {
            var read = stream.Read(buffer[..Math.Min(buffer.Length, remaining)]);
            if (read == 0)
            {
                throw new InvalidDataException("The image file ended unexpectedly.");
            }

            remaining -= read;
        }
    }

    private static bool IsStartOfFrame(byte marker)
    {
        return marker is >= 0xC0 and <= 0xC3
            or >= 0xC5 and <= 0xC7
            or >= 0xC9 and <= 0xCB
            or >= 0xCD and <= 0xCF;
    }
}
