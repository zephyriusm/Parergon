using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Images;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ImageBinaryHeaderReaderTests
{
    [Fact]
    public void Read_extracts_jpeg_dimensions_orientation_and_icc_when_app1_and_app2_appear_after_sof()
    {
        var source = new List<byte> { 0xFF, 0xD8 };
        AddJpegSof0(source, width: 1920, height: 1080);
        AddJpegExifOrientation(source, orientation: 6, littleEndian: true);
        AddJpegIccChunk(source, 2, 2, [3, 4]);
        AddJpegIccChunk(source, 1, 2, [1, 2]);
        source.AddRange([0xFF, 0xDA, 0x00, 0x02, 0xAA, 0xBB, 0xFF, 0xD9]);

        using var stream = new MemoryStream(source.ToArray(), writable: false);
        var header = ImageBinaryHeaderReader.Read(
            stream,
            ImageHeaderReadOptions.Dimensions | ImageHeaderReadOptions.Orientation | ImageHeaderReadOptions.IccProfile);

        Assert.Equal(ImageFileFormat.Jpeg, header.Format);
        Assert.Equal(new RasterImageSize(1920, 1080), header.Dimensions);
        Assert.Equal(6, header.Orientation);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, header.IccProfileBytes);
    }

    [Fact]
    public void Read_dimensions_only_returns_immediately_at_sof_without_reading_trailing_segments()
    {
        var prefix = new List<byte> { 0xFF, 0xD8 };
        AddJpegSof0(prefix, width: 320, height: 240);
        var sofEndOffset = prefix.Count;
        // 故意在 SOF 之后追加大量字节，验证 Dimensions-only 模式不会继续消费后续数据。
        var trailing = new byte[4096];
        var bytes    = prefix.Concat(trailing).ToArray();

        using var stream = new NonSeekableReadStream(bytes, maximumReadSize: 4, throwAfterBytes: sofEndOffset + 16);
        var       header = ImageBinaryHeaderReader.Read(stream, ImageHeaderReadOptions.Dimensions);

        Assert.Equal(ImageFileFormat.Jpeg, header.Format);
        Assert.Equal(new RasterImageSize(320, 240), header.Dimensions);
        Assert.Equal(1, header.Orientation);
        Assert.Null(header.IccProfileBytes);
        Assert.True(stream.BytesRead <= sofEndOffset);
    }

    [Fact]
    public void Read_png_dimensions_and_icc_stops_before_idat_pixel_data()
    {
        var expectedProfile = "png-icc-profile-payload"u8.ToArray();
        var source          = CreatePngWithIccProfile(width: 800, height: 600, expectedProfile);
        var beforeIdat      = source.Count;
        AddPngChunk(source, "IDAT", new byte[2048]);
        AddPngChunk(source, "IEND", []);

        using var stream = new NonSeekableReadStream(source.ToArray(), maximumReadSize: 5, throwAfterBytes: beforeIdat + 32);
        var       header = ImageBinaryHeaderReader.Read(stream, ImageHeaderReadOptions.Dimensions | ImageHeaderReadOptions.IccProfile);

        Assert.Equal(ImageFileFormat.Png, header.Format);
        Assert.Equal(new RasterImageSize(800, 600), header.Dimensions);
        Assert.Equal(1, header.Orientation);
        Assert.Equal(expectedProfile, header.IccProfileBytes);
        Assert.True(stream.BytesRead <= beforeIdat);
    }

    [Fact]
    public void Read_png_without_icc_stops_at_idat_without_consuming_pixel_payload()
    {
        var source = CreatePngWithoutIcc(width: 640, height: 480);
        var idatHeaderEnd = source.Count + 8;
        AddPngChunk(source, "IDAT", new byte[4096]);
        AddPngChunk(source, "IEND", []);

        using var stream = new NonSeekableReadStream(source.ToArray(), maximumReadSize: 7, throwAfterBytes: idatHeaderEnd + 16);
        var       header = ImageBinaryHeaderReader.Read(stream, ImageHeaderReadOptions.Dimensions | ImageHeaderReadOptions.IccProfile);

        Assert.Equal(ImageFileFormat.Png, header.Format);
        Assert.Equal(new RasterImageSize(640, 480), header.Dimensions);
        Assert.Null(header.IccProfileBytes);
        Assert.Equal(idatHeaderEnd, stream.BytesRead);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    [InlineData(7, true)]
    [InlineData(8, true)]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(6, false)]
    [InlineData(8, false)]
    public void Read_parses_exif_orientation_in_both_endiannesses(int orientation, bool littleEndian)
    {
        var source = new List<byte> { 0xFF, 0xD8 };
        AddJpegExifOrientation(source, orientation, littleEndian);
        AddJpegSof0(source, width: 100, height: 50);
        source.AddRange([0xFF, 0xD9]);

        using var stream = new MemoryStream(source.ToArray(), writable: false);
        var header = ImageBinaryHeaderReader.Read(
            stream,
            ImageHeaderReadOptions.Dimensions | ImageHeaderReadOptions.Orientation);

        Assert.Equal(orientation, header.Orientation);
        Assert.Equal(new RasterImageSize(100, 50), header.Dimensions);
    }

    [Theory]
    [InlineData("bad-byte-order")]
    [InlineData("out-of-range-ifd")]
    [InlineData("out-of-range-orientation")]
    [InlineData("truncated-exif")]
    public void Read_silently_degrades_malformed_exif_orientation_to_one(string caseName)
    {
        var source = new List<byte> { 0xFF, 0xD8 };
        byte[] exifPayload = caseName switch
        {
            "bad-byte-order" => "Exif\0\0XX\x00\x2A\x00\x00\x00\x08"u8.ToArray(),
            "out-of-range-ifd" => "Exif\0\0II\x2A\x00\xFF\xFF\x00\x00"u8.ToArray(),
            "out-of-range-orientation" => BuildExifPayload(orientation: 9, littleEndian: true),
            "truncated-exif" => "Exif\0\0II\x2A\x00\x08\x00\x00\x00\x05\x00"u8.ToArray(),
            _ => throw new ArgumentOutOfRangeException(nameof(caseName)),
        };
        AddJpegSegment(source, 0xE1, exifPayload);
        AddJpegSof0(source, width: 80, height: 60);
        source.AddRange([0xFF, 0xD9]);

        using var stream = new MemoryStream(source.ToArray(), writable: false);
        var header = ImageBinaryHeaderReader.Read(
            stream,
            ImageHeaderReadOptions.Dimensions | ImageHeaderReadOptions.Orientation);

        Assert.Equal(1, header.Orientation);
        Assert.Equal(new RasterImageSize(80, 60), header.Dimensions);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void Read_uses_last_duplicate_jpeg_icc_chunk_including_empty_replacements(int replacementLength)
    {
        var source = new List<byte> { 0xFF, 0xD8 };
        AddJpegSof0(source, 16, 16);
        AddJpegIccChunk(source, 2, 2, [4, 5]);
        AddJpegIccChunk(source, 1, 2, [90, 91, 92, 93]);
        var replacement = new byte[] { 1, 2, 3 }[..replacementLength];
        AddJpegIccChunk(source, 1, 2, replacement);
        source.AddRange([0xFF, 0xD9]);

        using var stream = new MemoryStream(source.ToArray(), writable: false);
        var       header = ImageBinaryHeaderReader.Read(stream, ImageHeaderReadOptions.Dimensions | ImageHeaderReadOptions.IccProfile);

        Assert.Equal(replacement.Concat(new byte[] { 4, 5 }).ToArray(), header.IccProfileBytes);
    }

    [Theory]
    [InlineData("sequence-zero")]
    [InlineData("count-zero")]
    [InlineData("sequence-greater-than-count")]
    [InlineData("count-mismatch")]
    [InlineData("missing-chunk")]
    [InlineData("truncated-payload")]
    public void Read_silently_degrades_invalid_jpeg_icc_to_null_without_failing_valid_image(string error)
    {
        var source = new List<byte> { 0xFF, 0xD8 };
        AddJpegSof0(source, 64, 32);
        switch (error)
        {
            case "sequence-zero":
                AddJpegIccChunk(source, 0, 1, [1]);
                source.AddRange([0xFF, 0xD9]);
                break;
            case "count-zero":
                AddJpegIccChunk(source, 1, 0, [1]);
                source.AddRange([0xFF, 0xD9]);
                break;
            case "sequence-greater-than-count":
                AddJpegIccChunk(source, 2, 1, [1]);
                source.AddRange([0xFF, 0xD9]);
                break;
            case "count-mismatch":
                AddJpegIccChunk(source, 1, 2, [1]);
                AddJpegIccChunk(source, 2, 3, [2]);
                source.AddRange([0xFF, 0xD9]);
                break;
            case "missing-chunk":
                AddJpegIccChunk(source, 1, 2, [1]);
                source.AddRange([0xFF, 0xD9]);
                break;
            case "truncated-payload":
                AddJpegIccChunk(source, 1, 1, [1, 2, 3]);
                source.RemoveAt(source.Count - 1);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(error));
        }

        using var stream = new MemoryStream(source.ToArray(), writable: false);
        var       header = ImageBinaryHeaderReader.Read(stream, ImageHeaderReadOptions.Dimensions | ImageHeaderReadOptions.IccProfile);

        Assert.Equal(new RasterImageSize(64, 32), header.Dimensions);
        Assert.Null(header.IccProfileBytes);
    }

    [Fact]
    public void Read_silently_degrades_corrupted_png_zlib_icc_to_null()
    {
        var source = CreatePngWithoutIcc(width: 40, height: 20);
        var badIccPayload = "display\0"u8.ToArray()
            .Append((byte)0)
            .Concat(new byte[] { 0x78, 0x9C, 0xFF, 0xFF, 0x00 })
            .ToArray();
        AddPngChunk(source, "iCCP", badIccPayload);
        AddPngChunk(source, "IEND", []);

        using var stream = new MemoryStream(source.ToArray(), writable: false);
        var       header = ImageBinaryHeaderReader.Read(stream, ImageHeaderReadOptions.Dimensions | ImageHeaderReadOptions.IccProfile);

        Assert.Equal(new RasterImageSize(40, 20), header.Dimensions);
        Assert.Null(header.IccProfileBytes);
    }

    [Fact]
    public void Read_rejects_oversized_png_icc_exceeding_64_mib_limit_by_degrading_to_null()
    {
        // 构造解压后超过 64 MiB 的全零压缩块（高压缩率，压缩后仅几十 KB）。
        var oversizedCompressed = CompressZeros(ImageBinaryHeaderReader.MaximumIccProfileSize + 4096);
        var iccPayload = "huge\0"u8.ToArray()
            .Append((byte)0)
            .Concat(oversizedCompressed)
            .ToArray();
        var source = CreatePngWithoutIcc(width: 10, height: 10);
        AddPngChunk(source, "iCCP", iccPayload);
        AddPngChunk(source, "IEND", []);

        using var stream = new MemoryStream(source.ToArray(), writable: false);
        var       header = ImageBinaryHeaderReader.Read(stream, ImageHeaderReadOptions.Dimensions | ImageHeaderReadOptions.IccProfile);

        Assert.Equal(new RasterImageSize(10, 10), header.Dimensions);
        Assert.Null(header.IccProfileBytes);
    }

    [Fact]
    public void Read_ignores_fill_bytes_standalone_markers_and_stops_at_sos()
    {
        var source = new List<byte>
        {
            0xFF, 0xD8,
            0xFF, 0xFF, 0x01,
            0xFF, 0xD0,
            0xFF, 0xD7,
        };
        AddJpegSegment(source, 0xE2, "unrelated-data"u8);
        AddJpegSegment(source, 0xE2, "ICC_PROFILE\0"u8);
        AddJpegSof0(source, 128, 96);
        AddJpegIccChunk(source, 1, 1, [9, 8]);
        source.AddRange([0xFF, 0xDA]);
        // SOS 之后的假 APP2 不应被扫描。
        AddJpegIccChunk(source, 1, 1, [99]);

        using var stream = new MemoryStream(source.ToArray(), writable: false);
        var       header = ImageBinaryHeaderReader.Read(stream, ImageHeaderReadOptions.Dimensions | ImageHeaderReadOptions.IccProfile);

        Assert.Equal(new RasterImageSize(128, 96), header.Dimensions);
        Assert.Equal(new byte[] { 9, 8 }, header.IccProfileBytes);
    }

    [Theory]
    [InlineData(ImageFileFormat.Jpeg)]
    [InlineData(ImageFileFormat.Png)]
    public void Read_starts_from_callers_nonzero_stream_position_without_rewinding(ImageFileFormat format)
    {
        byte[] imageBytes;
        if (format == ImageFileFormat.Jpeg)
        {
            var jpeg = new List<byte> { 0xFF, 0xD8 };
            AddJpegExifOrientation(jpeg, 8, littleEndian: false);
            AddJpegSof0(jpeg, 300, 200);
            AddJpegIccChunk(jpeg, 1, 1, [7, 8, 9]);
            jpeg.AddRange([0xFF, 0xD9]);
            imageBytes = jpeg.ToArray();
        }
        else
        {
            imageBytes = CreatePngWithIccProfile(300, 200, [7, 8, 9]).ToArray();
        }

        var       prefix = "prefix-bytes-ignored"u8.ToArray();
        using var stream = new MemoryStream(prefix.Concat(imageBytes).ToArray(), writable: false);
        stream.Position = prefix.Length;

        var header = ImageBinaryHeaderReader.Read(
            stream,
            ImageHeaderReadOptions.Dimensions | ImageHeaderReadOptions.Orientation | ImageHeaderReadOptions.IccProfile);

        Assert.Equal(format, header.Format);
        Assert.Equal(new RasterImageSize(300, 200), header.Dimensions);
        Assert.Equal(format == ImageFileFormat.Jpeg ? 8 : 1, header.Orientation);
        Assert.Equal(new byte[] { 7, 8, 9 }, header.IccProfileBytes);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("gif")]
    public void Read_throws_unsupported_format_exception_for_non_jpeg_or_png(string kind)
    {
        var       bytes  = kind == "empty" ? Array.Empty<byte>() : "GIF89a123456"u8.ToArray();
        using var stream = new MemoryStream(bytes, writable: false);

        Assert.Throws<UnsupportedImageFormatException>(() =>
            ImageBinaryHeaderReader.Read(stream, ImageHeaderReadOptions.Dimensions));
    }

    [Theory]
    [InlineData("missing-sof")]
    [InlineData("zero-jpeg-dimension")]
    [InlineData("invalid-segment-length")]
    [InlineData("truncated-before-sof")]
    [InlineData("truncated-png-ihdr")]
    [InlineData("missing-png-ihdr")]
    [InlineData("zero-png-dimension")]
    public void Read_throws_invalid_data_exception_for_corrupted_dimension_headers(string caseName)
    {
        byte[] bytes = caseName switch
        {
            "missing-sof" => [0xFF, 0xD8, 0xFF, 0xD9],
            "zero-jpeg-dimension" => BuildJpegWithSof(0, 100),
            "invalid-segment-length" => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x01],
            "truncated-before-sof" => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x01, 0x02],
            "truncated-png-ihdr" => CreatePngWithoutIcc(10, 10).Take(20).ToArray(),
            "missing-png-ihdr" => ReplacePngIhdrType(CreatePngWithoutIcc(10, 10).ToArray()),
            "zero-png-dimension" => CreatePngWithoutIcc(0, 10).ToArray(),
            _ => throw new ArgumentOutOfRangeException(nameof(caseName)),
        };

        using var stream = new MemoryStream(bytes, writable: false);
        Assert.Throws<InvalidDataException>(() => ImageBinaryHeaderReader.Read(stream, ImageHeaderReadOptions.Dimensions));
    }

    private static byte[] BuildJpegWithSof(ushort width, ushort height)
    {
        var list = new List<byte> { 0xFF, 0xD8 };
        AddJpegSof0(list, width, height);
        list.AddRange([0xFF, 0xD9]);
        return list.ToArray();
    }

    private static byte[] ReplacePngIhdrType(byte[] png)
    {
        png[12] = (byte)'X';
        return png;
    }

    private static void AddJpegSof0(ICollection<byte> destination, ushort width, ushort height)
    {
        Span<byte> payload = stackalloc byte[9];
        payload[0] = 8;
        BinaryPrimitives.WriteUInt16BigEndian(payload.Slice(1, 2), height);
        BinaryPrimitives.WriteUInt16BigEndian(payload.Slice(3, 2), width);
        payload[5] = 1;
        payload[6] = 1;
        payload[7] = 0x11;
        payload[8] = 0;
        AddJpegSegment(destination, 0xC0, payload);
    }

    private static void AddJpegExifOrientation(ICollection<byte> destination, int orientation, bool littleEndian)
    {
        AddJpegSegment(destination, 0xE1, BuildExifPayload(orientation, littleEndian));
    }

    private static byte[] BuildExifPayload(int orientation, bool littleEndian)
    {
        var tiff = new byte[26];
        tiff[0] = littleEndian ? (byte)'I' : (byte)'M';
        tiff[1] = littleEndian ? (byte)'I' : (byte)'M';
        WriteUInt16(tiff, 2, 42, littleEndian);
        WriteUInt32(tiff, 4, 8, littleEndian);
        WriteUInt16(tiff, 8, 1, littleEndian);
        WriteUInt16(tiff, 10, 0x0112, littleEndian);
        WriteUInt16(tiff, 12, 3, littleEndian);
        WriteUInt32(tiff, 14, 1, littleEndian);
        WriteUInt16(tiff, 18, (ushort)orientation, littleEndian);
        return "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
    }

    private static void WriteUInt16(byte[] buffer, int offset, ushort value, bool littleEndian)
    {
        if (littleEndian)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset, 2), value);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(offset, 2), value);
        }
    }

    private static void WriteUInt32(byte[] buffer, int offset, uint value, bool littleEndian)
    {
        if (littleEndian)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset, 4), value);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset, 4), value);
        }
    }

    private static void AddJpegIccChunk(
        ICollection<byte> destination,
        byte sequenceNumber,
        byte chunkCount,
        ReadOnlySpan<byte> profileChunk)
    {
        var payload = new List<byte>(14 + profileChunk.Length);
        payload.AddRange("ICC_PROFILE\0"u8.ToArray());
        payload.Add(sequenceNumber);
        payload.Add(chunkCount);
        payload.AddRange(profileChunk.ToArray());
        AddJpegSegment(destination, 0xE2, payload.ToArray());
    }

    private static void AddJpegSegment(ICollection<byte> destination, byte marker, ReadOnlySpan<byte> payload)
    {
        var segmentLength = checked((ushort)(payload.Length + 2));
        destination.Add(0xFF);
        destination.Add(marker);
        destination.Add((byte)(segmentLength >> 8));
        destination.Add((byte)segmentLength);
        foreach (var value in payload)
        {
            destination.Add(value);
        }
    }

    private static List<byte> CreatePngWithoutIcc(int width, int height)
    {
        var source = new List<byte> { 137, 80, 78, 71, 13, 10, 26, 10 };
        var ihdr   = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4, 4), (uint)height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        AddPngChunk(source, "IHDR", ihdr);
        return source;
    }

    private static List<byte> CreatePngWithIccProfile(int width, int height, ReadOnlySpan<byte> profileData)
    {
        var source = CreatePngWithoutIcc(width, height);
        var iccPayload = "display\0"u8.ToArray()
            .Append((byte)0)
            .Concat(Compress(profileData))
            .ToArray();
        AddPngChunk(source, "iCCP", iccPayload);
        return source;
    }

    private static void AddPngChunk(ICollection<byte> destination, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, checked((uint)data.Length));
        foreach (var value in length)
        {
            destination.Add(value);
        }

        foreach (var value in Encoding.ASCII.GetBytes(type))
        {
            destination.Add(value);
        }

        foreach (var value in data)
        {
            destination.Add(value);
        }

        destination.Add(0);
        destination.Add(0);
        destination.Add(0);
        destination.Add(0);
    }

    private static byte[] Compress(ReadOnlySpan<byte> data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return output.ToArray();
    }

    private static byte[] CompressZeros(int uncompressedLength)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            var chunk     = new byte[65536];
            var remaining = uncompressedLength;
            while (remaining > 0)
            {
                var toWrite = Math.Min(chunk.Length, remaining);
                zlib.Write(chunk, 0, toWrite);
                remaining -= toWrite;
            }
        }

        return output.ToArray();
    }

    private sealed class NonSeekableReadStream(byte[] bytes, int maximumReadSize, int? throwAfterBytes = null) : Stream
    {
        private int _position;

        public          int  BytesRead => _position;
        public override bool CanRead   => true;
        public override bool CanSeek   => false;
        public override bool CanWrite  => false;
        public override long Length    => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (throwAfterBytes is { } limit && _position >= limit)
            {
                throw new IOException("Stream read passed the allowed header boundary.");
            }

            if (_position >= bytes.Length)
            {
                return 0;
            }

            var toCopy = Math.Min(Math.Min(count, maximumReadSize), bytes.Length - _position);
            Array.Copy(bytes, _position, buffer, offset, toCopy);
            _position += toCopy;
            return toCopy;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value)                => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
