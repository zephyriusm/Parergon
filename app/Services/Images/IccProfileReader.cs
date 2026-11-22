using System.Buffers.Binary;
using System.IO.Compression;
using Parergon.App.Models.Images;

namespace Parergon.App.Services.Images;

/// <summary>
/// Extracts raw embedded ICC profile bytes from the JPEG and PNG container formats.
/// </summary>
internal static class IccProfileReader
{
    private const int MaximumProfileSize = 64 * 1024 * 1024;

    public static byte[]? Extract(ReadOnlySpan<byte> source, ImageFileFormat format)
    {
        try
        {
            return format switch
            {
                ImageFileFormat.Jpeg => ExtractFromJpeg(source),
                ImageFileFormat.Png => ExtractFromPng(source),
                _ => null,
            };
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static byte[]? ExtractFromJpeg(ReadOnlySpan<byte> source)
    {
        if (source.Length < 4 || source[0] != 0xFF || source[1] != 0xD8)
        {
            return null;
        }

        var  chunks     = new SortedDictionary<byte, (int Offset, int Length)>();
        byte chunkCount = 0;
        var  offset     = 2;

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
                return null;
            }

            var segmentLength = BinaryPrimitives.ReadUInt16BigEndian(source.Slice(offset, 2));
            offset += 2;
            if (segmentLength < 2 || offset + segmentLength - 2 > source.Length)
            {
                return null;
            }

            var payloadOffset = offset;
            var payload       = source.Slice(payloadOffset, segmentLength - 2);
            offset += segmentLength - 2;

            if (marker != 0xE2 || payload.Length < 14 || !payload[..12].SequenceEqual("ICC_PROFILE\0"u8))
            {
                continue;
            }

            var sequenceNumber     = payload[12];
            var declaredChunkCount = payload[13];
            if (sequenceNumber == 0 || declaredChunkCount == 0 || sequenceNumber > declaredChunkCount)
            {
                return null;
            }

            if (chunkCount != 0 && chunkCount != declaredChunkCount)
            {
                return null;
            }

            chunkCount             = declaredChunkCount;
            chunks[sequenceNumber] = (payloadOffset + 14, payload.Length - 14);
        }

        if (chunkCount == 0 || chunks.Count != chunkCount)
        {
            return null;
        }

        var totalLength = 0;
        for (var sequenceNumber = 1; sequenceNumber <= chunkCount; sequenceNumber++)
        {
            if (!chunks.TryGetValue((byte)sequenceNumber, out var chunk))
            {
                return null;
            }

            totalLength = checked(totalLength + chunk.Length);
            if (totalLength > MaximumProfileSize)
            {
                return null;
            }
        }

        var profile           = new byte[totalLength];
        var destinationOffset = 0;
        for (var sequenceNumber = 1; sequenceNumber <= chunkCount; sequenceNumber++)
        {
            var chunk = chunks[(byte)sequenceNumber];
            source.Slice(chunk.Offset, chunk.Length).CopyTo(profile.AsSpan(destinationOffset));
            destinationOffset += chunk.Length;
        }

        return profile;
    }

    private static byte[]? ExtractFromPng(ReadOnlySpan<byte> source)
    {
        if (source.Length < 8 || !source[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
        {
            return null;
        }

        var offset = 8;
        while (offset + 12 <= source.Length)
        {
            var chunkLength = BinaryPrimitives.ReadUInt32BigEndian(source.Slice(offset, 4));
            offset += 4;
            if (chunkLength > int.MaxValue || offset + 4L + chunkLength + 4L > source.Length)
            {
                return null;
            }

            var chunkType = source.Slice(offset, 4);
            offset += 4;
            var chunkData = source.Slice(offset, (int)chunkLength);
            offset += (int)chunkLength + 4;

            if (!chunkType.SequenceEqual("iCCP"u8))
            {
                continue;
            }

            var profileNameTerminator = chunkData.IndexOf((byte)0);
            if (profileNameTerminator < 0 || profileNameTerminator + 2 > chunkData.Length)
            {
                return null;
            }

            if (chunkData[profileNameTerminator + 1] != 0)
            {
                return null;
            }

            return Decompress(chunkData[(profileNameTerminator + 2)..]);
        }

        return null;
    }

    private static byte[]? Decompress(ReadOnlySpan<byte> compressedData)
    {
        using var compressedStream = new MemoryStream(compressedData.ToArray(), writable: false);
        using var zlibStream       = new ZLibStream(compressedStream, CompressionMode.Decompress);
        using var output           = new MemoryStream();

        var buffer = new byte[81920];
        while (true)
        {
            var bytesRead = zlibStream.Read(buffer, 0, buffer.Length);
            if (bytesRead == 0)
            {
                break;
            }

            if (output.Length + bytesRead > MaximumProfileSize)
            {
                return null;
            }

            output.Write(buffer, 0, bytesRead);
        }

        return output.ToArray();
    }
}
