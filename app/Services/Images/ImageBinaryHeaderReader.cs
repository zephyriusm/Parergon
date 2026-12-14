using System.Buffers.Binary;
using System.IO.Compression;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Images;

[Flags]
internal enum ImageHeaderReadOptions
{
    None        = 0,
    Dimensions  = 1 << 0,
    Orientation = 1 << 1,
    IccProfile  = 1 << 2,
}

internal sealed record ImageContainerHeader(
    ImageFileFormat Format,
    RasterImageSize? Dimensions,
    int Orientation,
    byte[]? IccProfileBytes);

internal sealed class UnsupportedImageFormatException : Exception
{
    public UnsupportedImageFormatException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Single-pass streaming reader for JPEG and PNG container headers (format,
/// dimensions, EXIF orientation, and raw embedded ICC profile bytes) starting
/// from the caller's current stream position without buffering pixel payloads.
/// </summary>
internal static class ImageBinaryHeaderReader
{
    internal const int MaximumIccProfileSize = 64 * 1024 * 1024;
    private const  int DefaultOrientation    = 1;

    private static ReadOnlySpan<byte> PngSignature => [137, 80, 78, 71, 13, 10, 26, 10];

    public static ImageContainerHeader Read(Stream stream, ImageHeaderReadOptions options)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead)
        {
            throw new ArgumentException("The image stream must be readable.", nameof(stream));
        }

        // 从调用方当前 Position 顺序读取最多 8 字节识别容器魔数，绝不隐式重置 Position。
        var headerBytes = new byte[8];
        var headerRead  = ReadUpTo(stream, headerBytes);

        if (headerRead >= 3 && headerBytes[0] == 0xFF && headerBytes[1] == 0xD8 && headerBytes[2] == 0xFF)
        {
            var reader = new PrefixedStreamReader(stream, headerBytes, prefixOffset: 2, prefixCount: headerRead - 2);
            return ReadJpeg(ref reader, options);
        }

        if (headerRead == 8 && headerBytes.AsSpan().SequenceEqual(PngSignature))
        {
            return ReadPng(stream, options);
        }

        throw new UnsupportedImageFormatException("Only JPEG and PNG source images are supported.");
    }

    private static ImageContainerHeader ReadJpeg(ref PrefixedStreamReader reader, ImageHeaderReadOptions options)
    {
        var wantDimensions  = (options & ImageHeaderReadOptions.Dimensions) != 0;
        var wantOrientation = (options & ImageHeaderReadOptions.Orientation) != 0;
        var wantIcc         = (options & ImageHeaderReadOptions.IccProfile) != 0;

        RasterImageSize?                dimensions       = null;
        var                             orientation      = DefaultOrientation;
        var                             orientationFound = false;
        SortedDictionary<byte, byte[]>? iccChunks        = null;
        byte                            iccChunkCount    = 0;
        var                             iccCorrupted     = false;

        Span<byte> lengthBytes = stackalloc byte[2];
        Span<byte> sofBytes    = stackalloc byte[5];
        Span<byte> iccHeader   = stackalloc byte[14];

        while (true)
        {
            if (!TryFindNextJpegMarker(ref reader, out var marker))
            {
                break;
            }

            if (marker is 0xD9 or 0xDA)
            {
                break;
            }

            if (marker is 0x00 or 0x01 or >= 0xD0 and <= 0xD7)
            {
                continue;
            }

            if (!reader.TryReadExact(lengthBytes))
            {
                if (wantDimensions && dimensions is null)
                {
                    throw new InvalidDataException("The image file ended unexpectedly.");
                }

                iccCorrupted = true;
                break;
            }

            var segmentLength = BinaryPrimitives.ReadUInt16BigEndian(lengthBytes);
            if (segmentLength < 2)
            {
                if (wantDimensions && dimensions is null)
                {
                    throw new InvalidDataException("The JPEG contains an invalid marker segment.");
                }

                iccCorrupted = true;
                break;
            }

            var payloadLength = segmentLength - 2;

            if (IsStartOfFrame(marker) && wantDimensions && dimensions is null)
            {
                if (payloadLength < 5)
                {
                    throw new InvalidDataException("The JPEG start-of-frame segment is incomplete.");
                }

                if (!reader.TryReadExact(sofBytes))
                {
                    throw new InvalidDataException("The image file ended unexpectedly.");
                }

                var height = BinaryPrimitives.ReadUInt16BigEndian(sofBytes.Slice(1, 2));
                var width  = BinaryPrimitives.ReadUInt16BigEndian(sofBytes.Slice(3, 2));
                if (width == 0 || height == 0)
                {
                    throw new InvalidDataException("The JPEG dimensions must be positive.");
                }

                dimensions = new RasterImageSize(width, height);

                if (!wantOrientation && !wantIcc)
                {
                    return new ImageContainerHeader(ImageFileFormat.Jpeg, dimensions, DefaultOrientation, null);
                }

                if (!reader.TrySkip(payloadLength - 5))
                {
                    iccCorrupted = true;
                    break;
                }

                continue;
            }

            if (marker == 0xE1 && wantOrientation && !orientationFound)
            {
                var payload = new byte[payloadLength];
                if (!reader.TryReadExact(payload))
                {
                    if (wantDimensions && dimensions is null)
                    {
                        throw new InvalidDataException("The image file ended unexpectedly.");
                    }

                    iccCorrupted = true;
                    break;
                }

                if (payload.Length >= 14 && payload.AsSpan(0, 6).SequenceEqual("Exif\0\0"u8))
                {
                    orientation      = ReadExifOrientation(payload.AsSpan(6));
                    orientationFound = true;
                }

                continue;
            }

            if (marker == 0xE2 && wantIcc && !iccCorrupted && payloadLength >= 14)
            {
                if (!reader.TryReadExact(iccHeader))
                {
                    if (wantDimensions && dimensions is null)
                    {
                        throw new InvalidDataException("The image file ended unexpectedly.");
                    }

                    iccCorrupted = true;
                    break;
                }

                var remainingLength = payloadLength - 14;
                if (!iccHeader[..12].SequenceEqual("ICC_PROFILE\0"u8))
                {
                    if (!reader.TrySkip(remainingLength))
                    {
                        if (wantDimensions && dimensions is null)
                        {
                            throw new InvalidDataException("The image file ended unexpectedly.");
                        }

                        iccCorrupted = true;
                        break;
                    }

                    continue;
                }

                var sequenceNumber     = iccHeader[12];
                var declaredChunkCount = iccHeader[13];
                if (sequenceNumber == 0 || declaredChunkCount == 0 || sequenceNumber > declaredChunkCount
                    || (iccChunkCount != 0 && iccChunkCount != declaredChunkCount))
                {
                    iccCorrupted = true;
                    if (!reader.TrySkip(remainingLength))
                    {
                        if (wantDimensions && dimensions is null)
                        {
                            throw new InvalidDataException("The image file ended unexpectedly.");
                        }

                        break;
                    }

                    continue;
                }

                var chunkBytes = remainingLength == 0 ? Array.Empty<byte>() : new byte[remainingLength];
                if (remainingLength > 0 && !reader.TryReadExact(chunkBytes))
                {
                    if (wantDimensions && dimensions is null)
                    {
                        throw new InvalidDataException("The image file ended unexpectedly.");
                    }

                    iccCorrupted = true;
                    break;
                }

                iccChunkCount                = declaredChunkCount;
                iccChunks                  ??= new SortedDictionary<byte, byte[]>();
                iccChunks[sequenceNumber]    = chunkBytes;
                continue;
            }

            if (!reader.TrySkip(payloadLength))
            {
                if (wantDimensions && dimensions is null)
                {
                    throw new InvalidDataException("The image file ended unexpectedly.");
                }

                iccCorrupted = true;
                break;
            }
        }

        if (wantDimensions && dimensions is null)
        {
            throw new InvalidDataException("The JPEG does not contain a start-of-frame segment.");
        }

        var iccProfileBytes = wantIcc && !iccCorrupted
            ? AssembleJpegIccProfile(iccChunks, iccChunkCount)
            : null;

        return new ImageContainerHeader(ImageFileFormat.Jpeg, dimensions, orientation, iccProfileBytes);
    }

    private static ImageContainerHeader ReadPng(Stream stream, ImageHeaderReadOptions options)
    {
        var wantDimensions = (options & ImageHeaderReadOptions.Dimensions) != 0;
        var wantIcc        = (options & ImageHeaderReadOptions.IccProfile) != 0;

        Span<byte> chunkHeader = stackalloc byte[8];
        if (!TryReadExact(stream, chunkHeader))
        {
            throw new InvalidDataException("The PNG IHDR chunk is missing.");
        }

        var ihdrLength = BinaryPrimitives.ReadUInt32BigEndian(chunkHeader[..4]);
        if (ihdrLength != 13 || !chunkHeader.Slice(4, 4).SequenceEqual("IHDR"u8))
        {
            throw new InvalidDataException("The PNG IHDR chunk is missing.");
        }

        Span<byte> ihdrDimensions = stackalloc byte[8];
        if (!TryReadExact(stream, ihdrDimensions))
        {
            throw new InvalidDataException("The PNG IHDR chunk is incomplete.");
        }

        RasterImageSize? dimensions = null;
        if (wantDimensions)
        {
            var width  = BinaryPrimitives.ReadUInt32BigEndian(ihdrDimensions[..4]);
            var height = BinaryPrimitives.ReadUInt32BigEndian(ihdrDimensions.Slice(4, 4));
            if (width == 0 || height == 0 || width > int.MaxValue || height > int.MaxValue)
            {
                throw new InvalidDataException("The PNG dimensions are invalid.");
            }

            dimensions = new RasterImageSize((int)width, (int)height);
        }

        if (!wantIcc)
        {
            return new ImageContainerHeader(ImageFileFormat.Png, dimensions, DefaultOrientation, null);
        }

        // 跳过 IHDR 剩余 5 字节元数据与 4 字节 CRC；若后续块遇到截断则静默降级 ICC 为 null。
        if (!TrySkip(stream, 9))
        {
            return new ImageContainerHeader(ImageFileFormat.Png, dimensions, DefaultOrientation, null);
        }

        byte[]? iccProfileBytes = null;
        while (TryReadExact(stream, chunkHeader))
        {
            var chunkLength = BinaryPrimitives.ReadUInt32BigEndian(chunkHeader[..4]);
            var chunkType   = chunkHeader.Slice(4, 4);

            if (chunkType.SequenceEqual("IDAT"u8) || chunkType.SequenceEqual("IEND"u8))
            {
                break;
            }

            if (chunkLength > int.MaxValue)
            {
                break;
            }

            var dataLength = (int)chunkLength;
            if (chunkType.SequenceEqual("iCCP"u8))
            {
                // 限制单个 iCCP 块压缩负载尺寸，避免畸形头触发过大内存分配。
                if (dataLength > MaximumIccProfileSize + 1024)
                {
                    break;
                }

                var chunkData = new byte[dataLength];
                if (!TryReadExact(stream, chunkData))
                {
                    break;
                }

                iccProfileBytes = DecodePngIccChunk(chunkData);
                break;
            }

            if (!TrySkip(stream, (long)dataLength + 4L))
            {
                break;
            }
        }

        return new ImageContainerHeader(ImageFileFormat.Png, dimensions, DefaultOrientation, iccProfileBytes);
    }

    private static bool TryFindNextJpegMarker(ref PrefixedStreamReader reader, out byte marker)
    {
        marker = 0;
        while (true)
        {
            if (!reader.TryReadByte(out var value))
            {
                return false;
            }

            if (value == 0xFF)
            {
                break;
            }
        }

        while (true)
        {
            if (!reader.TryReadByte(out var value))
            {
                return false;
            }

            if (value != 0xFF)
            {
                marker = value;
                return true;
            }
        }
    }

    private static byte[]? AssembleJpegIccProfile(SortedDictionary<byte, byte[]>? chunks, byte chunkCount)
    {
        if (chunkCount == 0 || chunks is null || chunks.Count != chunkCount)
        {
            return null;
        }

        var totalLength = 0;
        for (var sequence = 1; sequence <= chunkCount; sequence++)
        {
            if (!chunks.TryGetValue((byte)sequence, out var chunk))
            {
                return null;
            }

            if (chunk.Length > MaximumIccProfileSize - totalLength)
            {
                return null;
            }

            totalLength += chunk.Length;
        }

        var profile = new byte[totalLength];
        var offset  = 0;
        for (var sequence = 1; sequence <= chunkCount; sequence++)
        {
            var chunk = chunks[(byte)sequence];
            chunk.CopyTo(profile.AsSpan(offset));
            offset += chunk.Length;
        }

        return profile;
    }

    private static byte[]? DecodePngIccChunk(ReadOnlySpan<byte> chunkData)
    {
        var profileNameTerminator = chunkData.IndexOf((byte)0);
        if (profileNameTerminator < 0 || profileNameTerminator + 2 > chunkData.Length)
        {
            return null;
        }

        if (chunkData[profileNameTerminator + 1] != 0)
        {
            return null;
        }

        return DecompressZlib(chunkData[(profileNameTerminator + 2)..]);
    }

    private static byte[]? DecompressZlib(ReadOnlySpan<byte> compressedData)
    {
        try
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

                if (output.Length + bytesRead > MaximumIccProfileSize)
                {
                    return null;
                }

                output.Write(buffer, 0, bytesRead);
            }

            return output.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static int ReadExifOrientation(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8)
        {
            return DefaultOrientation;
        }

        var littleEndian = tiff[0] == (byte)'I' && tiff[1] == (byte)'I';
        if ((!littleEndian && !(tiff[0] == (byte)'M' && tiff[1] == (byte)'M'))
            || ReadUInt16(tiff, 2, littleEndian) != 42)
        {
            return DefaultOrientation;
        }

        var ifdOffset = ReadUInt32(tiff, 4, littleEndian);
        if (ifdOffset > (uint)(tiff.Length - 2))
        {
            return DefaultOrientation;
        }

        var entryCount   = ReadUInt16(tiff, (int)ifdOffset, littleEndian);
        var entriesStart = (long)ifdOffset + 2L;
        if (entriesStart + entryCount * 12L > tiff.Length)
        {
            return DefaultOrientation;
        }

        for (var index = 0; index < entryCount; index++)
        {
            var entryOffset = (int)(entriesStart + index * 12L);
            if (ReadUInt16(tiff, entryOffset, littleEndian) != 0x0112
                || ReadUInt16(tiff, entryOffset + 2, littleEndian) != 3
                || ReadUInt32(tiff, entryOffset + 4, littleEndian) != 1)
            {
                continue;
            }

            var orientation = ReadUInt16(tiff, entryOffset + 8, littleEndian);
            return orientation is >= 1 and <= 8 ? orientation : DefaultOrientation;
        }

        return DefaultOrientation;
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> bytes, int offset, bool littleEndian)
    {
        return littleEndian
            ? BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..])
            : BinaryPrimitives.ReadUInt16BigEndian(bytes[offset..]);
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> bytes, int offset, bool littleEndian)
    {
        return littleEndian
            ? BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..])
            : BinaryPrimitives.ReadUInt32BigEndian(bytes[offset..]);
    }

    private static bool IsStartOfFrame(byte marker)
    {
        return marker is >= 0xC0 and <= 0xC3
            or >= 0xC5 and <= 0xC7
            or >= 0xC9 and <= 0xCB
            or >= 0xCD and <= 0xCF;
    }

    private static int ReadUpTo(Stream stream, Span<byte> destination)
    {
        var total = 0;
        while (total < destination.Length)
        {
            var read = stream.Read(destination[total..]);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static bool TryReadExact(Stream stream, Span<byte> destination)
    {
        return ReadUpTo(stream, destination) == destination.Length;
    }

    private static bool TrySkip(Stream stream, long bytesToSkip)
    {
        if (bytesToSkip <= 0)
        {
            return true;
        }

        if (stream.CanSeek)
        {
            var remaining = stream.Length - stream.Position;
            if (remaining < bytesToSkip)
            {
                return false;
            }

            stream.Seek(bytesToSkip, SeekOrigin.Current);
            return true;
        }

        Span<byte> buffer = stackalloc byte[512];
        var        left   = bytesToSkip;
        while (left > 0)
        {
            var toRead = (int)Math.Min(buffer.Length, left);
            var read   = stream.Read(buffer[..toRead]);
            if (read == 0)
            {
                return false;
            }

            left -= read;
        }

        return true;
    }

    private struct PrefixedStreamReader
    {
        private readonly Stream _stream;
        private readonly byte[] _prefix;
        private          int    _prefixOffset;
        private          int    _prefixRemaining;

        public PrefixedStreamReader(Stream stream, byte[] prefix, int prefixOffset, int prefixCount)
        {
            _stream          = stream;
            _prefix          = prefix;
            _prefixOffset    = prefixOffset;
            _prefixRemaining = prefixCount;
        }

        public bool TryReadByte(out byte value)
        {
            if (_prefixRemaining > 0)
            {
                value = _prefix[_prefixOffset++];
                _prefixRemaining--;
                return true;
            }

            var read = _stream.ReadByte();
            if (read < 0)
            {
                value = 0;
                return false;
            }

            value = (byte)read;
            return true;
        }

        public bool TryReadExact(Span<byte> destination)
        {
            var offset = 0;
            if (_prefixRemaining > 0)
            {
                var toCopy = Math.Min(_prefixRemaining, destination.Length);
                _prefix.AsSpan(_prefixOffset, toCopy).CopyTo(destination);
                _prefixOffset    += toCopy;
                _prefixRemaining -= toCopy;
                offset           += toCopy;
            }

            if (offset == destination.Length)
            {
                return true;
            }

            return ImageBinaryHeaderReader.TryReadExact(_stream, destination[offset..]);
        }

        public bool TrySkip(long bytesToSkip)
        {
            if (bytesToSkip <= 0)
            {
                return true;
            }

            if (_prefixRemaining > 0)
            {
                var consume = (int)Math.Min(_prefixRemaining, bytesToSkip);
                _prefixOffset    += consume;
                _prefixRemaining -= consume;
                bytesToSkip      -= consume;
            }

            return ImageBinaryHeaderReader.TrySkip(_stream, bytesToSkip);
        }
    }
}
