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
    private readonly ImageService _imageService = new(new MetadataExtractorImageMetadataSource());

    [Theory]
    [InlineData("DJI.jpg", ImageFileFormat.Jpeg)]
    [InlineData("nikon.png", ImageFileFormat.Png)]
    public void Open_decodes_supported_image_and_returns_its_dimensions_and_metadata(
        string fileName,
        ImageFileFormat expectedFormat)
    {
        var image = _imageService.Open(GetFixturePath(fileName));

        Assert.Equal(expectedFormat, image.Format);
        Assert.True(image.PixelSize.Width > 0);
        Assert.True(image.PixelSize.Height > 0);
        Assert.NotNull(image.Metadata);
        Assert.NotNull(image.Metadata.RawTags);
        Assert.NotNull(image.Metadata.Warnings);
    }

    [Fact]
    public void Open_rejects_a_non_jpeg_or_png_file_signature()
    {
        using var stream = new MemoryStream("GIF89a"u8.ToArray());

        var exception = Assert.Throws<ImageLoadException>(() => _imageService.Open(stream, "unsupported.gif"));

        Assert.Equal("unsupported.gif", exception.SourcePath);
        Assert.Contains("Only JPEG and PNG", exception.Message);
    }

    [Fact]
    public void Open_exposes_canonical_camera_metadata_from_jpeg_exif()
    {
        using var stream = new MemoryStream(CreateJpegWithExifMetadata());

        var image = _imageService.Open(stream, "metadata.jpg");

        Assert.Equal(ImageFileFormat.Jpeg, image.Format);
        Assert.Equal(64, image.PixelSize.Width);
        Assert.Equal(32, image.PixelSize.Height);
        Assert.Equal("ACME", image.Metadata.CameraMake);
        Assert.Equal("ModelX", image.Metadata.CameraModel);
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
    public void Open_isolates_embedded_profiles_from_source_and_retained_metadata_buffers(
        ImageFileFormat format,
        int profileLength)
    {
        var       expectedProfile = CreateProfileData(profileLength);
        var       sourceBytes     = CreateImageWithIccProfile(format, expectedProfile);
        var       expectedImage   = sourceBytes.ToArray();
        var       metadataSource  = new RecordingMetadataSource();
        using var stream          = new MemoryStream(sourceBytes, writable: false);

        var image = new ImageService(metadataSource).Open(stream, "owned-profile");

        var request = Assert.Single(metadataSource.Requests);
        Assert.NotNull(image.IccProfile);
        Assert.Equal(profileLength, image.IccProfile.ByteLength);
        Assert.Equal(expectedProfile, image.IccProfile.Data.ToArray());
        Assert.Equal(expectedImage, request.ImageData.ToArray());
        Assert.True(MemoryMarshal.TryGetArray(image.IccProfile.Data, out var profileStorage));
        Assert.True(MemoryMarshal.TryGetArray(request.ImageData, out var requestStorage));
        Assert.NotSame(sourceBytes, profileStorage.Array);
        Assert.NotSame(sourceBytes, requestStorage.Array);
        Assert.NotSame(requestStorage.Array, profileStorage.Array);

        Array.Fill(sourceBytes, (byte)0);
        requestStorage.AsSpan().Fill(0xEE);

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
        Assert.Equal(sourceBytes, metadataSource.Requests[0].ImageData.ToArray());
        Assert.Equal(sourceBytes, metadataSource.Requests[1].ImageData.ToArray());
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
                ? CreateJpegWithExifMetadata()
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
    public void Open_preserves_icc_metadata_key_priority_including_empty_first_values(bool emptyFirstValue)
    {
        var expectedDescription = emptyFirstValue ? string.Empty : "Primary description";
        var expectedColorSpace  = emptyFirstValue ? string.Empty : "RGB ";
        var metadata = new ImageMetadata
        {
            RawTags = new Dictionary<string, string>
            {
                ["ICC Profile.Color Space"]          = "Fourth color space",
                ["ICC Profile.Profile Color Space"]  = "Third color space",
                ["ICC_Profile:ColorSpaceData"]       = "Second color space",
                ["ICC-header:ColorSpaceData"]        = expectedColorSpace,
                ["ICC Profile.Profile Description"]  = "Third description",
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
    public void Metadata_mapper_builds_a_strongly_typed_domain_model()
    {
        var metadata = ImageMetadataMapper.Map(new Dictionary<string, string>
        {
            ["Exif IFD0.Make"]                 = "ACME",
            ["Exif IFD0.Model"]                = "ModelX",
            ["Exif SubIFD.Lens Model"]         = "Prime 50",
            ["Exif SubIFD.Focal Length"]       = "50 mm",
            ["Exif SubIFD.Exposure Time"]      = "1/125 sec",
            ["Exif SubIFD.F-Number"]           = "f/2.8",
            ["Exif SubIFD.ISO Speed Ratings"]  = "ISO 400",
            ["Exif SubIFD.Date/Time Original"] = "2026:08:11 09:30:15",
        });

        Assert.Equal("ACME", metadata.CameraMake);
        Assert.Equal("ModelX", metadata.CameraModel);
        Assert.Equal("Prime 50", metadata.LensModel);
        Assert.Equal(50d, metadata.FocalLengthMillimeters);
        Assert.Equal(1m / 125m, metadata.ShutterSpeedSeconds);
        Assert.Equal(2.8d, metadata.Aperture);
        Assert.Equal(400, metadata.Iso);
        Assert.Equal(new DateTime(2026, 8, 11, 9, 30, 15, DateTimeKind.Unspecified), metadata.DateTimeOriginal);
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

    [Fact]
    public void Icc_reader_reassembles_chunked_jpeg_profiles_in_sequence_order()
    {
        var source = new List<byte> { 0xFF, 0xD8 };
        AddJpegIccChunk(source, 2, 2, [3, 4]);
        AddJpegIccChunk(source, 1, 2, [1, 2]);
        source.AddRange([0xFF, 0xD9]);

        var profile = IccProfileReader.Extract(source.ToArray(), ImageFileFormat.Jpeg);

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, profile);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void Icc_reader_uses_the_last_duplicate_jpeg_chunk_including_empty_replacements(int replacementLength)
    {
        var source = new List<byte> { 0xFF, 0xD8 };
        AddJpegIccChunk(source, 2, 2, [4, 5]);
        AddJpegIccChunk(source, 1, 2, [90, 91, 92, 93]);
        var replacement = new byte[] { 1, 2, 3 }[..replacementLength];
        AddJpegIccChunk(source, 1, 2, replacement);
        source.AddRange([0xFF, 0xD9]);

        var profile = IccProfileReader.Extract(source.ToArray(), ImageFileFormat.Jpeg);

        Assert.Equal(replacement.Concat(new byte[] { 4, 5 }).ToArray(), profile);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Icc_reader_accepts_complete_jpeg_profiles_with_empty_chunks(bool allEmpty)
    {
        var source = new List<byte> { 0xFF, 0xD8 };
        AddJpegIccChunk(source, 2, 2, []);
        var expected = allEmpty ? Array.Empty<byte>() : new byte[] { 7 };
        AddJpegIccChunk(source, 1, 2, expected);
        source.AddRange([0xFF, 0xD9]);

        var profile = IccProfileReader.Extract(source.ToArray(), ImageFileFormat.Jpeg);

        Assert.NotNull(profile);
        Assert.Equal(expected, profile);
    }

    [Theory]
    [InlineData("sequence-zero")]
    [InlineData("count-zero")]
    [InlineData("sequence-greater-than-count")]
    [InlineData("count-mismatch")]
    [InlineData("missing-chunk")]
    [InlineData("length-one")]
    [InlineData("truncated-length")]
    [InlineData("truncated-payload")]
    [InlineData("no-profile")]
    [InlineData("wrong-signature")]
    public void Icc_reader_rejects_invalid_or_incomplete_jpeg_profiles(string error)
    {
        var source = new List<byte> { 0xFF, 0xD8 };
        switch (error)
        {
            case "sequence-zero":
                AddJpegIccChunk(source, 0, 1, [1]);
                break;
            case "count-zero":
                AddJpegIccChunk(source, 1, 0, [1]);
                break;
            case "sequence-greater-than-count":
                AddJpegIccChunk(source, 2, 1, [1]);
                break;
            case "count-mismatch":
                AddJpegIccChunk(source, 1, 2, [1]);
                AddJpegIccChunk(source, 2, 3, [2]);
                break;
            case "missing-chunk":
                AddJpegIccChunk(source, 1, 2, [1]);
                break;
            case "length-one":
                source.AddRange([0xFF, 0xE2, 0, 1]);
                break;
            case "truncated-length":
                source.AddRange([0xFF, 0xE2, 0]);
                break;
            case "truncated-payload":
                AddJpegIccChunk(source, 1, 1, [1, 2]);
                source.RemoveAt(source.Count - 1);
                break;
            case "no-profile":
                source.AddRange([0xFF, 0xD9]);
                break;
            case "wrong-signature":
                AddJpegIccChunk(source, 1, 1, [1]);
                source[0] = 0;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(error));
        }

        var profile = IccProfileReader.Extract(source.ToArray(), ImageFileFormat.Jpeg);

        Assert.Null(profile);
    }

    [Theory]
    [InlineData(0xDA, false)]
    [InlineData(0xDA, true)]
    [InlineData(0xD9, false)]
    [InlineData(0xD9, true)]
    public void Icc_reader_stops_jpeg_profile_scanning_at_sos_or_eoi(int marker, bool complete)
    {
        var source = new List<byte> { 0xFF, 0xD8 };
        var count  = (byte)(complete ? 1 : 2);
        AddJpegIccChunk(source, 1, count, [1, 2]);
        source.AddRange([0xFF, (byte)marker]);
        AddJpegIccChunk(source, (byte)(complete ? 1 : 2), count, [99]);

        var profile = IccProfileReader.Extract(source.ToArray(), ImageFileFormat.Jpeg);

        if (complete)
        {
            Assert.Equal(new byte[] { 1, 2 }, profile);
        }
        else
        {
            Assert.Null(profile);
        }
    }

    [Fact]
    public void Icc_reader_ignores_unrelated_jpeg_segments_fill_bytes_and_standalone_markers()
    {
        var source = new List<byte>
        {
            0xFF,
            0xD8,
            3,
            4,
            0xFF,
            0xFF,
            0x01,
            0xFF,
            0xD0,
            0xFF,
            0xD7
        };
        AddJpegSegment(source, 0xE2, "unrelated-data"u8);
        AddJpegSegment(source, 0xE2, "ICC_PROFILE\0"u8);
        AddJpegSegment(source, 0xE1, "ICC_PROFILE\0\0\0"u8);
        AddJpegIccChunk(source, 1, 1, [1, 2]);
        source.AddRange([0xFF, 0xFF, 0xD9]);

        var profile = IccProfileReader.Extract(source.ToArray(), ImageFileFormat.Jpeg);

        Assert.Equal(new byte[] { 1, 2 }, profile);
    }

    [Fact]
    public void Icc_reader_returns_owned_jpeg_profile_bytes_from_a_nonzero_source_slice()
    {
        var source = new List<byte> { 0xFF, 0xD8 };
        AddJpegIccChunk(source, 2, 2, [3, 4]);
        AddJpegIccChunk(source, 1, 2, [1, 2]);
        source.AddRange([0xFF, 0xD9]);
        var storage = new byte[source.Count + 18];
        source.CopyTo(storage, 11);

        var profile = IccProfileReader.Extract(storage.AsSpan(11, source.Count), ImageFileFormat.Jpeg);

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, profile);
        profile![0] = 99;
        var secondProfile = IccProfileReader.Extract(storage.AsSpan(11, source.Count), ImageFileFormat.Jpeg);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, secondProfile);
        Array.Fill(storage, (byte)0);
        Assert.Equal(new byte[] { 99, 2, 3, 4 }, profile);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, secondProfile);
    }

    [Theory]
    [InlineData(65519, 1)]
    [InlineData(1, 255)]
    public void Icc_reader_accepts_maximum_jpeg_segment_size_and_chunk_count(int chunkLength, int chunkCount)
    {
        var source   = new List<byte> { 0xFF, 0xD8 };
        var expected = new byte[chunkLength * chunkCount];
        for (var sequence = chunkCount; sequence >= 1; sequence--)
        {
            var chunk = expected.AsSpan((sequence - 1) * chunkLength, chunkLength);
            chunk.Fill((byte)sequence);
            AddJpegIccChunk(source, (byte)sequence, (byte)chunkCount, chunk);
        }

        source.AddRange([0xFF, 0xD9]);

        var profile = IccProfileReader.Extract(source.ToArray(), ImageFileFormat.Jpeg);

        Assert.Equal(expected, profile);
    }

    [Fact]
    public void Icc_reader_decompresses_png_profiles()
    {
        var profileData       = "profile-data"u8.ToArray();
        var compressedProfile = Compress(profileData);
        var payload = "display\0"u8.ToArray()
            .Append((byte)0)
            .Concat(compressedProfile)
            .ToArray();
        var source = new List<byte>
        {
            137,
            80,
            78,
            71,
            13,
            10,
            26,
            10
        };
        AddPngChunk(source, "iCCP", payload);

        var profile = IccProfileReader.Extract(source.ToArray(), ImageFileFormat.Png);

        Assert.Equal(profileData, profile);
    }

    [Fact]
    public void Open_keeps_a_retained_metadata_request_independent_after_source_disposal_and_collection()
    {
        var         expected       = CreatePngWithIccProfile("profile-data"u8);
        var         sourceBytes    = expected.ToArray();
        var         metadataSource = new RecordingMetadataSource();
        var         service        = new ImageService(metadataSource);
        LoadedImage image;
        using (var stream = new MemoryStream(sourceBytes, writable: false))
        {
            image = service.Open(stream, "retained.png");
            Assert.True(stream.CanRead);
        }

        Array.Fill(sourceBytes, (byte)0xEE);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var request = Assert.Single(metadataSource.Requests);
        Assert.Equal(expected.Length, request.ImageData.Length);
        Assert.Equal(expected, request.ImageData.ToArray());
        Assert.Equal(ImageFileFormat.Png, request.Format);
        Assert.Equal("retained.png", request.SourceName);
        Assert.Null(request.SourcePath);
        Assert.Same(metadataSource.Metadata, image.Metadata);
        Assert.NotNull(image.IccProfile);
        Assert.Equal("profile-data"u8.ToArray(), image.IccProfile.Data.ToArray());
    }

    [Fact]
    public void Open_keeps_retained_requests_from_separate_images_independent()
    {
        var jpegBytes      = CreateJpegWithExifMetadata();
        var pngBytes       = CreatePngWithIccProfile("second-profile"u8);
        var expectedJpeg   = jpegBytes.ToArray();
        var expectedPng    = pngBytes.ToArray();
        var metadataSource = new RecordingMetadataSource();
        var service        = new ImageService(metadataSource);
        using (var jpegStream = new MemoryStream(jpegBytes, writable: false))
        {
            service.Open(jpegStream, "first.jpg");
        }

        using (var pngStream = new MemoryStream(pngBytes, writable: false))
        {
            service.Open(pngStream, "second.png");
        }

        Array.Fill(jpegBytes, (byte)0);
        Array.Fill(pngBytes, (byte)0);

        Assert.Equal(2, metadataSource.Requests.Count);
        Assert.Equal(expectedJpeg, metadataSource.Requests[0].ImageData.ToArray());
        Assert.Equal(expectedPng, metadataSource.Requests[1].ImageData.ToArray());
        Assert.Equal("first.jpg", metadataSource.Requests[0].SourceName);
        Assert.Equal("second.png", metadataSource.Requests[1].SourceName);
        Assert.Equal(ImageFileFormat.Jpeg, metadataSource.Requests[0].Format);
        Assert.Equal(ImageFileFormat.Png, metadataSource.Requests[1].Format);
    }

    [Fact]
    public void Open_isolates_image_data_from_a_buffer_retained_by_a_custom_copy_operation()
    {
        var       profileData    = "profile-data"u8.ToArray();
        var       expected       = CreatePngWithIccProfile(profileData);
        using var stream         = new BufferCapturingMemoryStream(expected);
        var       metadataSource = new CapturedBufferMutatingMetadataSource(stream);

        var image = new ImageService(metadataSource).Open(stream, "captured.png");

        Assert.Equal(0, stream.CapturedBuffer![0]);
        var request = Assert.Single(metadataSource.Requests);
        Assert.Equal(expected, request.ImageData.ToArray());
        Assert.NotNull(image.IccProfile);
        Assert.Equal(profileData, image.IccProfile.Data.ToArray());
    }

    [Theory]
    [InlineData(ImageFileFormat.Jpeg)]
    [InlineData(ImageFileFormat.Png)]
    public void Open_reads_non_seekable_streams_with_partial_reads(ImageFileFormat format)
    {
        var bytes = format == ImageFileFormat.Jpeg
            ? CreateJpegWithExifMetadata()
            : CreatePngWithIccProfile("profile-data"u8);
        var       metadataSource = new RecordingMetadataSource();
        var       service        = new ImageService(metadataSource);
        using var stream         = new NonSeekableReadStream(bytes, maximumReadSize: 3);

        var image = service.Open(stream, "partial-image");

        Assert.Equal(format, image.Format);
        Assert.Equal(format == ImageFileFormat.Jpeg ? 64 : 2, image.PixelSize.Width);
        Assert.Equal(format == ImageFileFormat.Jpeg ? 32 : 1, image.PixelSize.Height);
        Assert.Equal(bytes.Length, stream.BytesRead);
        Assert.True(stream.CanRead);
        Assert.Equal(bytes, Assert.Single(metadataSource.Requests).ImageData.ToArray());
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
        Assert.Equal(stream.Length, stream.Position);
        Assert.True(stream.CanRead);
        Assert.Equal(imageBytes, Assert.Single(metadataSource.Requests).ImageData.ToArray());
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
        using var stream         = new NonSeekableReadStream(bytes, maximumReadSize: 7, failureAtEnd: failure);
        var       metadataSource = new RecordingMetadataSource();
        var       service        = new ImageService(metadataSource);

        var exception = Assert.Throws<ImageLoadException>(() => service.Open(stream, "failed.png"));

        Assert.Equal("failed.png", exception.SourcePath);
        Assert.Equal("Unable to read image stream 'failed.png'.", exception.Message);
        Assert.Same(failure, exception.InnerException);
        Assert.Equal(bytes.Length, stream.BytesRead);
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
            var inner = Assert.IsType<InvalidDataException>(exception.InnerException);
            Assert.Equal(error switch
            {
                "truncated-png" => "The PNG signature is missing.",
                "missing-ihdr" => "The PNG IHDR chunk is missing.",
                _ => "The JPEG does not contain a start-of-frame segment.",
            }, inner.Message);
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

        source.AddRange(CreateJpegWithExifMetadata().AsSpan(2).ToArray());
        return source.ToArray();
    }

    private static byte[] CreatePngWithoutIccProfile()
    {
        var source = new List<byte>
        {
            137,
            80,
            78,
            71,
            13,
            10,
            26,
            10
        };
        AddPngChunk(source, "IHDR", [
            0, 0, 0, 2,
            0, 0, 0, 1,
            8, 6, 0, 0, 0,
        ]);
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
        var segmentLength = checked((ushort)(payload.Count + 2));

        destination.Add(0xFF);
        destination.Add(0xE2);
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

    private static byte[] CreateJpegWithExifMetadata()
    {
        var tiffData = new List<byte>
        {
            0x49,
            0x49,
            0x2A,
            0x00,
            0x08,
            0x00,
            0x00,
            0x00,
            0x02,
            0x00,
            0x0F,
            0x01,
            0x02,
            0x00,
            0x05,
            0x00,
            0x00,
            0x00,
            0x26,
            0x00,
            0x00,
            0x00,
            0x10,
            0x01,
            0x02,
            0x00,
            0x07,
            0x00,
            0x00,
            0x00,
            0x2B,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
        };
        tiffData.AddRange("ACME\0"u8.ToArray());
        tiffData.AddRange("ModelX\0"u8.ToArray());

        var source = new List<byte> { 0xFF, 0xD8 };
        AddJpegSegment(source, 0xE1, "Exif\0\0"u8.ToArray().Concat(tiffData).ToArray());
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
        var source = new List<byte>
        {
            137,
            80,
            78,
            71,
            13,
            10,
            26,
            10
        };
        AddPngChunk(source, "IHDR", [
            0, 0, 0, 2,
            0, 0, 0, 1,
            8, 6, 0, 0, 0,
        ]);

        var iccPayload = "display\0"u8.ToArray()
            .Append((byte)0)
            .Concat(Compress(profileData))
            .ToArray();
        AddPngChunk(source, "iCCP", iccPayload);

        return source.ToArray();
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

    private sealed class StaticMetadataSource : IImageMetadataSource
    {
        private readonly ImageMetadata _metadata;

        public StaticMetadataSource(ImageMetadata metadata)
        {
            _metadata = metadata;
        }

        public ImageMetadata Read(ImageMetadataReadRequest request)
        {
            return _metadata;
        }
    }

    private sealed class RecordingMetadataSource : IImageMetadataSource
    {
        public List<ImageMetadataReadRequest> Requests
        {
            get;
        } = [];

        public ImageMetadata Metadata
        {
            get;
        } = new();

        public ImageMetadata Read(ImageMetadataReadRequest request)
        {
            Requests.Add(request);
            return Metadata;
        }
    }

    private sealed class BufferCapturingMemoryStream(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public byte[]? CapturedBuffer
        {
            get;
            private set;
        }

        public override void CopyTo(Stream destination, int bufferSize)
        {
            base.CopyTo(destination, bufferSize);
            CapturedBuffer = Assert.IsType<MemoryStream>(destination).GetBuffer();
        }
    }

    private sealed class CapturedBufferMutatingMetadataSource(BufferCapturingMemoryStream stream) : IImageMetadataSource
    {
        public List<ImageMetadataReadRequest> Requests
        {
            get;
        } = [];

        public ImageMetadata Read(ImageMetadataReadRequest request)
        {
            Requests.Add(request);
            stream.CapturedBuffer![0] = 0;
            return new ImageMetadata();
        }
    }

    private sealed class NonSeekableReadStream(
        byte[] bytes,
        int maximumReadSize,
        Exception? failureAtEnd = null) : Stream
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

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty)
            {
                return 0;
            }

            if (_position == bytes.Length && failureAtEnd is not null)
            {
                throw failureAtEnd;
            }

            var count = Math.Min(Math.Min(buffer.Length, maximumReadSize), bytes.Length - _position);
            bytes.AsSpan(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
