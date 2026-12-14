using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Parergon.App.Models.Images;
using Parergon.App.Services.Images;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ImageServiceTests
{
    private readonly ImageService _imageService = new(new StaticMetadataSource(new ImageMetadata()));

    [Theory]
    [InlineData("DJI.jpg", ImageFileFormat.Jpeg)]
    [InlineData("nikon.png", ImageFileFormat.Png)]
    public void Open_decodes_supported_image_and_returns_its_dimensions_and_metadata(
        string fileName,
        ImageFileFormat expectedFormat)
    {
        var metadataSource = new RecordingMetadataSource();
        var service        = new ImageService(metadataSource);
        var path           = GetFixturePath(fileName);

        var image = service.Open(path);

        Assert.Equal(expectedFormat, image.Format);
        Assert.True(image.PixelSize.Width > 0);
        Assert.True(image.PixelSize.Height > 0);
        Assert.Same(metadataSource.Metadata, image.Metadata);
        var request = Assert.Single(metadataSource.Requests);
        Assert.Equal(expectedFormat, request.Format);
        Assert.Equal(Path.GetFullPath(path), request.SourceName);
        Assert.Equal(Path.GetFullPath(path), request.SourcePath);
    }

    [Fact]
    public void Open_rejects_a_non_jpeg_or_png_file_signature()
    {
        using var stream = new MemoryStream("GIF89a"u8.ToArray());

        var exception = Assert.Throws<ImageLoadException>(() => _imageService.Open(stream, "unsupported.gif"));

        Assert.Equal("unsupported.gif", exception.SourcePath);
        Assert.Equal("Only JPEG and PNG source images are supported in this phase.", exception.Message);
        Assert.Null(exception.InnerException);
    }

    [Fact]
    public void Open_exposes_raw_embedded_icc_profile_from_png()
    {
        var       profileData = "profile-data"u8.ToArray();
        using var stream      = new MemoryStream(CreatePngWithIccProfile(profileData));

        var image = _imageService.Open(stream, "profile.png");

        Assert.Equal(ImageFileFormat.Png, image.Format);
        Assert.Equal(2, image.PixelSize.Width);
        Assert.Equal(1, image.PixelSize.Height);
        Assert.NotNull(image.IccProfile);
        Assert.Equal(profileData, image.IccProfile.Data.ToArray());
    }

    [Fact]
    public void Open_maps_exiftool_icc_keys_to_the_embedded_profile_description()
    {
        var metadata = new ImageMetadata
        {
            RawTags = new Dictionary<string, string>
            {
                ["ICC_Profile:ProfileDescription"] = "sRGB IEC61966-2.1",
                ["ICC-header:ColorSpaceData"]      = "RGB ",
            },
        };
        var       imageService = new ImageService(new StaticMetadataSource(metadata));
        using var stream       = new MemoryStream(CreatePngWithIccProfile("profile-data"u8));

        var image = imageService.Open(stream, "profile.png");

        Assert.NotNull(image.IccProfile);
        Assert.Equal("sRGB IEC61966-2.1", image.IccProfile.Description);
        Assert.Equal("RGB ", image.IccProfile.ColorSpace);
    }

    [Theory]
    [InlineData(ImageFileFormat.Jpeg, 1)]
    [InlineData(ImageFileFormat.Jpeg, 257)]
    [InlineData(ImageFileFormat.Jpeg, 70000)]
    [InlineData(ImageFileFormat.Png, 1)]
    [InlineData(ImageFileFormat.Png, 257)]
    [InlineData(ImageFileFormat.Png, 70000)]
    public void Open_isolates_embedded_profiles_from_source_buffers(
        ImageFileFormat format,
        int profileLength)
    {
        var       expectedProfile = CreateProfileData(profileLength);
        var       sourceBytes     = CreateImageWithIccProfile(format, expectedProfile);
        var       metadataSource  = new RecordingMetadataSource();
        using var stream          = new MemoryStream(sourceBytes, writable: false);

        var image = new ImageService(metadataSource).Open(stream, "owned-profile");

        var request = Assert.Single(metadataSource.Requests);
        Assert.Equal(format, request.Format);
        Assert.Equal("owned-profile", request.SourceName);
        Assert.Null(request.SourcePath);
        Assert.NotNull(image.IccProfile);
        Assert.Equal(profileLength, image.IccProfile.ByteLength);
        Assert.Equal(expectedProfile, image.IccProfile.Data.ToArray());
        Assert.True(MemoryMarshal.TryGetArray(image.IccProfile.Data, out var profileStorage));
        Assert.NotSame(sourceBytes, profileStorage.Array);

        Array.Fill(sourceBytes, (byte)0);

        Assert.Equal(expectedProfile, image.IccProfile.Data.ToArray());
    }

    [Theory]
    [InlineData(ImageFileFormat.Jpeg)]
    [InlineData(ImageFileFormat.Png)]
    public void Open_returns_independent_profiles_when_the_same_source_is_opened_twice(ImageFileFormat format)
    {
        var       expectedProfile = CreateProfileData(257);
        var       sourceBytes     = CreateImageWithIccProfile(format, expectedProfile);
        var       metadataSource  = new RecordingMetadataSource();
        var       service         = new ImageService(metadataSource);
        using var stream          = new MemoryStream(sourceBytes, writable: false);
        var       first           = service.Open(stream, "first-profile");
        stream.Position = 0;

        var second = service.Open(stream, "second-profile");

        Assert.NotNull(first.IccProfile);
        Assert.NotNull(second.IccProfile);
        Assert.NotSame(first.IccProfile, second.IccProfile);
        Assert.True(MemoryMarshal.TryGetArray(first.IccProfile.Data, out var firstStorage));
        Assert.True(MemoryMarshal.TryGetArray(second.IccProfile.Data, out var secondStorage));
        Assert.NotSame(firstStorage.Array, secondStorage.Array);
        firstStorage.AsSpan().Fill(0xEE);

        Assert.Equal(expectedProfile, second.IccProfile.Data.ToArray());
        Assert.Equal(2, metadataSource.Requests.Count);
    }

    [Theory]
    [InlineData(ImageFileFormat.Jpeg)]
    [InlineData(ImageFileFormat.Png)]
    public void Open_keeps_embedded_profile_bytes_after_source_disposal_and_collection(ImageFileFormat format)
    {
        var         expectedProfile = CreateProfileData(70000);
        var         sourceBytes     = CreateImageWithIccProfile(format, expectedProfile);
        LoadedImage image;
        using (var stream = new MemoryStream(sourceBytes, writable: false))
        {
            image = new ImageService(new StaticMetadataSource(new ImageMetadata())).Open(stream, "disposed-profile");
        }

        Array.Fill(sourceBytes, (byte)0);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.NotNull(image.IccProfile);
        Assert.Equal(expectedProfile.Length, image.IccProfile.ByteLength);
        Assert.Equal(expectedProfile, image.IccProfile.Data.ToArray());
    }

    [Theory]
    [InlineData(ImageFileFormat.Jpeg, false)]
    [InlineData(ImageFileFormat.Jpeg, true)]
    [InlineData(ImageFileFormat.Png, false)]
    [InlineData(ImageFileFormat.Png, true)]
    public void Open_returns_no_profile_for_missing_or_empty_embedded_data(ImageFileFormat format, bool hasEmptyProfile)
    {
        var sourceBytes = hasEmptyProfile
            ? CreateImageWithIccProfile(format, [])
            : format == ImageFileFormat.Jpeg
                ? CreateJpegWithoutIccProfile()
                : CreatePngWithoutIccProfile();
        var metadata = new ImageMetadata
        {
            RawTags = new Dictionary<string, string>
            {
                ["ICC_Profile:ProfileDescription"] = "Metadata does not supply profile bytes",
                ["ICC-header:ColorSpaceData"]      = "RGB ",
            },
        };
        using var stream = new MemoryStream(sourceBytes, writable: false);

        var image = new ImageService(new StaticMetadataSource(metadata)).Open(stream, "no-profile");

        Assert.Null(image.IccProfile);
        Assert.Same(metadata, image.Metadata);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Open_preserves_exiftool_icc_metadata_key_priority_including_empty_first_values(bool emptyFirstValue)
    {
        var expectedDescription = emptyFirstValue ? string.Empty : "Primary description";
        var expectedColorSpace  = emptyFirstValue ? string.Empty : "RGB ";
        var metadata = new ImageMetadata
        {
            RawTags = new Dictionary<string, string>
            {
                ["ICC_Profile:ColorSpaceData"]       = "Second color space",
                ["ICC-header:ColorSpaceData"]        = expectedColorSpace,
                ["ICC_Profile:ProfileDescriptionML"] = "Second description",
                ["ICC_Profile:ProfileDescription"]   = expectedDescription,
            },
        };
        using var stream = new MemoryStream(CreatePngWithIccProfile("profile-data"u8));

        var image = new ImageService(new StaticMetadataSource(metadata)).Open(stream, "prioritized-profile.png");

        Assert.NotNull(image.IccProfile);
        Assert.Equal(expectedDescription, image.IccProfile.Description);
        Assert.Equal(expectedColorSpace, image.IccProfile.ColorSpace);
    }

    [Fact]
    public void Image_service_accepts_a_replacement_metadata_source()
    {
        var       suppliedMetadata = new ImageMetadata { CameraModel = "Future metadata source", };
        var       imageService     = new ImageService(new StaticMetadataSource(suppliedMetadata));
        using var stream           = new MemoryStream(CreatePngWithIccProfile("profile-data"u8));

        var image = imageService.Open(stream, "source.png");

        Assert.Same(suppliedMetadata, image.Metadata);
        Assert.Equal("Future metadata source", image.Metadata.CameraModel);
    }

    [Theory]
    [InlineData(ImageFileFormat.Jpeg)]
    [InlineData(ImageFileFormat.Png)]
    public void Open_reads_non_seekable_streams_with_partial_reads_without_consuming_trailing_pixel_data(
        ImageFileFormat format)
    {
        var headerAndPayload = format == ImageFileFormat.Jpeg
            ? CreateJpegWithTrailingPixelPayload(trailingBytes: 65536, out var headerLimit)
            : CreatePngWithTrailingPixelPayload(trailingBytes: 65536, out headerLimit);
        var       metadataSource = new RecordingMetadataSource();
        var       service        = new ImageService(metadataSource);
        using var stream         = new NonSeekableReadStream(headerAndPayload, maximumReadSize: 3, failAtOffset: headerLimit + 32, failure: new IOException("Trailing pixel payload should not be read."));

        var image = service.Open(stream, "streaming-image");

        Assert.Equal(format, image.Format);
        Assert.Equal(format == ImageFileFormat.Jpeg ? 64 : 2, image.PixelSize.Width);
        Assert.Equal(format == ImageFileFormat.Jpeg ? 32 : 1, image.PixelSize.Height);
        Assert.True(stream.BytesRead <= headerLimit);
        Assert.True(stream.CanRead);
        Assert.Single(metadataSource.Requests);
    }

    [Fact]
    public void Open_reads_from_the_callers_current_stream_position()
    {
        var       imageBytes = CreatePngWithIccProfile("profile-data"u8);
        var       prefix     = "ignored-prefix"u8.ToArray();
        using var stream     = new MemoryStream(prefix.Concat(imageBytes).ToArray(), writable: false);
        stream.Position = prefix.Length;
        var metadataSource = new RecordingMetadataSource();
        var service        = new ImageService(metadataSource);

        var image = service.Open(stream, "positioned.png");

        Assert.Equal(ImageFileFormat.Png, image.Format);
        Assert.Equal(2, image.PixelSize.Width);
        Assert.Equal(1, image.PixelSize.Height);
        Assert.NotNull(image.IccProfile);
        Assert.Equal("profile-data"u8.ToArray(), image.IccProfile.Data.ToArray());
        Assert.True(stream.CanRead);
        var request = Assert.Single(metadataSource.Requests);
        Assert.Equal(ImageFileFormat.Png, request.Format);
        Assert.Equal("positioned.png", request.SourceName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Open_preserves_read_failure_wrapping_before_metadata_is_called(bool notSupported)
    {
        Exception failure = notSupported
            ? new NotSupportedException("Synthetic stream read failure.")
            : new IOException("Synthetic stream read failure.");
        var       bytes          = CreatePngWithIccProfile("profile-data"u8);
        using var stream         = new NonSeekableReadStream(bytes, maximumReadSize: 5, failAtOffset: 10, failure: failure);
        var       metadataSource = new RecordingMetadataSource();
        var       service        = new ImageService(metadataSource);

        var exception = Assert.Throws<ImageLoadException>(() => service.Open(stream, "failed.png"));

        Assert.Equal("failed.png", exception.SourcePath);
        Assert.Equal("Unable to read image stream 'failed.png'.", exception.Message);
        Assert.Same(failure, exception.InnerException);
        Assert.True(stream.CanRead);
        Assert.Empty(metadataSource.Requests);
    }

    [Fact]
    public void Open_rejects_an_unreadable_stream_before_calling_metadata()
    {
        var stream = new MemoryStream();
        stream.Dispose();
        var metadataSource = new RecordingMetadataSource();
        var service        = new ImageService(metadataSource);

        var exception = Assert.Throws<ArgumentException>(() => service.Open(stream, "closed.png"));

        Assert.Equal("stream", exception.ParamName);
        Assert.StartsWith("The image stream must be readable.", exception.Message, StringComparison.Ordinal);
        Assert.Empty(metadataSource.Requests);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("unsupported")]
    [InlineData("truncated-png")]
    [InlineData("missing-ihdr")]
    [InlineData("missing-jpeg-frame")]
    public void Open_preserves_format_and_header_errors_before_calling_metadata(string error)
    {
        var bytes = error switch
        {
            "empty" => Array.Empty<byte>(),
            "unsupported" => "GIF89a"u8.ToArray(),
            "missing-jpeg-frame" => new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 },
            "truncated-png" => CreatePngWithIccProfile("profile-data"u8)[..23],
            _ => CreatePngWithIccProfile("profile-data"u8),
        };
        if (error == "missing-ihdr")
        {
            bytes[12] = (byte)'X';
        }

        using var stream         = new MemoryStream(bytes, writable: false);
        var       metadataSource = new RecordingMetadataSource();
        var       service        = new ImageService(metadataSource);

        var exception = Assert.Throws<ImageLoadException>(() => service.Open(stream, "bad-image"));

        Assert.Equal("bad-image", exception.SourcePath);
        if (error is "empty" or "unsupported")
        {
            Assert.Equal("Only JPEG and PNG source images are supported in this phase.", exception.Message);
            Assert.Null(exception.InnerException);
        }
        else
        {
            Assert.Equal("Image file 'bad-image' could not be decoded.", exception.Message);
            Assert.IsType<InvalidDataException>(exception.InnerException);
        }

        Assert.Empty(metadataSource.Requests);
    }

    private static string GetFixturePath(string fileName)
    {
        return Path.Combine(AppContext.BaseDirectory, "fixtures", fileName);
    }

    private static byte[] CreateProfileData(int length)
    {
        var data = new byte[length];
        for (var index = 0; index < data.Length; index++)
        {
            data[index] = (byte)(index * 37 + 11);
        }

        return data;
    }

    private static byte[] CreateImageWithIccProfile(ImageFileFormat format, ReadOnlySpan<byte> profileData)
    {
        if (format == ImageFileFormat.Png)
        {
            return CreatePngWithIccProfile(profileData);
        }

        const int chunkLength = 32768;
        var       chunkCount  = Math.Max(1, (profileData.Length + chunkLength - 1) / chunkLength);
        var       source      = new List<byte> { 0xFF, 0xD8 };
        for (var sequence = chunkCount; sequence >= 1; sequence--)
        {
            var offset = (sequence - 1) * chunkLength;
            var length = Math.Min(chunkLength, profileData.Length - offset);
            AddJpegIccChunk(source, (byte)sequence, (byte)chunkCount, profileData.Slice(offset, length));
        }

        source.AddRange(CreateJpegWithoutIccProfile().AsSpan(2).ToArray());
        return source.ToArray();
    }

    private static byte[] CreateJpegWithTrailingPixelPayload(int trailingBytes, out int headerLimit)
    {
        var source = new List<byte> { 0xFF, 0xD8 };
        AddJpegSegment(source, 0xC0, [
            8,
            0, 32,
            0, 64,
            1,
            1, 0x11, 0,
        ]);
        source.AddRange([0xFF, 0xDA]);
        headerLimit = source.Count;
        source.AddRange(new byte[trailingBytes]);
        source.AddRange([0xFF, 0xD9]);
        return source.ToArray();
    }

    private static byte[] CreatePngWithTrailingPixelPayload(int trailingBytes, out int headerLimit)
    {
        var source = CreatePngWithoutIccProfile().ToList();
        // IDAT 仅需读取 8 字节 chunk 头即早退，不消费后续像素负载。
        headerLimit = source.Count + 8;
        AddPngChunk(source, "IDAT", new byte[trailingBytes]);
        AddPngChunk(source, "IEND", []);
        return source.ToArray();
    }

    private static byte[] CreatePngWithoutIccProfile()
    {
        var source = new List<byte> { 137, 80, 78, 71, 13, 10, 26, 10 };
        AddPngChunk(source, "IHDR", [
            0, 0, 0, 2,
            0, 0, 0, 1,
            8, 6, 0, 0, 0,
        ]);
        return source.ToArray();
    }

    private static byte[] CreateJpegWithoutIccProfile()
    {
        var source = new List<byte> { 0xFF, 0xD8 };
        AddJpegSegment(source, 0xC0, [
            8,
            0, 32,
            0, 64,
            1,
            1, 0x11, 0,
        ]);
        source.AddRange([0xFF, 0xD9]);
        return source.ToArray();
    }

    private static byte[] CreatePngWithIccProfile(ReadOnlySpan<byte> profileData)
    {
        var source = CreatePngWithoutIccProfile().ToList();
        var iccPayload = "display\0"u8.ToArray()
            .Append((byte)0)
            .Concat(Compress(profileData))
            .ToArray();
        AddPngChunk(source, "iCCP", iccPayload);
        return source.ToArray();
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
        using (var zlibStream = new ZLibStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlibStream.Write(data);
        }

        return output.ToArray();
    }

    private sealed class StaticMetadataSource(ImageMetadata metadata) : IImageMetadataSource
    {
        public ImageMetadata Read(ImageMetadataReadRequest request) => metadata;
    }

    private sealed class RecordingMetadataSource : IImageMetadataSource
    {
        public List<ImageMetadataReadRequest> Requests { get; } = [];
        public ImageMetadata                  Metadata { get; } = new();

        public ImageMetadata Read(ImageMetadataReadRequest request)
        {
            Requests.Add(request);
            return Metadata;
        }
    }

    private sealed class NonSeekableReadStream(
        byte[] bytes,
        int maximumReadSize,
        int? failAtOffset = null,
        Exception? failure = null) : Stream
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
            if (failAtOffset is { } limit && failure is not null && _position >= limit)
            {
                throw failure;
            }

            if (_position >= bytes.Length)
            {
                return 0;
            }

            var toCopy = Math.Min(Math.Min(count, maximumReadSize), bytes.Length - _position);
            if (failAtOffset is { } failLimit && _position + toCopy > failLimit)
            {
                toCopy = failLimit - _position;
            }

            Array.Copy(bytes, _position, buffer, offset, toCopy);
            _position += toCopy;
            return toCopy;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value)                => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
