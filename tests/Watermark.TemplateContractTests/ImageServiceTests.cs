using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Watermark.App.Models.Images;
using Watermark.App.Services.Images;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class ImageServiceTests {
    private readonly ImageService _imageService = new(new MetadataExtractorImageMetadataSource());

    [Theory]
    [InlineData("DJI.jpg", ImageFileFormat.Jpeg)]
    [InlineData("nikon.png", ImageFileFormat.Png)]
    public void Open_decodes_supported_image_and_returns_its_dimensions_and_metadata(
        string fileName,
        ImageFileFormat expectedFormat) {
        var image = _imageService.Open(GetFixturePath(fileName));

        Assert.Equal(expectedFormat, image.Format);
        Assert.True(image.PixelSize.Width > 0);
        Assert.True(image.PixelSize.Height > 0);
        Assert.NotNull(image.Metadata);
        Assert.NotNull(image.Metadata.RawTags);
        Assert.NotNull(image.Metadata.Warnings);
    }

    [Fact]
    public void Open_rejects_a_non_jpeg_or_png_file_signature() {
        using var stream = new MemoryStream("GIF89a"u8.ToArray());

        var exception = Assert.Throws<ImageLoadException>(() => _imageService.Open(stream, "unsupported.gif"));

        Assert.Equal("unsupported.gif", exception.SourcePath);
        Assert.Contains("Only JPEG and PNG", exception.Message);
    }

    [Fact]
    public void Open_exposes_canonical_camera_metadata_from_jpeg_exif() {
        using var stream = new MemoryStream(CreateJpegWithExifMetadata());

        var image = _imageService.Open(stream, "metadata.jpg");

        Assert.Equal(ImageFileFormat.Jpeg, image.Format);
        Assert.Equal(64, image.PixelSize.Width);
        Assert.Equal(32, image.PixelSize.Height);
        Assert.Equal("ACME", image.Metadata.CameraMake);
        Assert.Equal("ModelX", image.Metadata.CameraModel);
    }

    [Fact]
    public void Open_exposes_raw_embedded_icc_profile_from_png() {
        var profileData = "profile-data"u8.ToArray();
        using var stream = new MemoryStream(CreatePngWithIccProfile(profileData));

        var image = _imageService.Open(stream, "profile.png");

        Assert.Equal(ImageFileFormat.Png, image.Format);
        Assert.Equal(2, image.PixelSize.Width);
        Assert.Equal(1, image.PixelSize.Height);
        Assert.NotNull(image.IccProfile);
        Assert.Equal(profileData, image.IccProfile.Data.ToArray());
    }

    [Fact]
    public void Open_maps_exiftool_icc_keys_to_the_embedded_profile_description() {
        var metadata = new ImageMetadata {
            RawTags = new Dictionary<string, string> {
                ["ICC_Profile:ProfileDescription"] = "sRGB IEC61966-2.1",
                ["ICC-header:ColorSpaceData"] = "RGB ",
            },
        };
        var imageService = new ImageService(new StaticMetadataSource(metadata));
        using var stream = new MemoryStream(CreatePngWithIccProfile("profile-data"u8));

        var image = imageService.Open(stream, "profile.png");

        Assert.NotNull(image.IccProfile);
        Assert.Equal("sRGB IEC61966-2.1", image.IccProfile.Description);
        Assert.Equal("RGB ", image.IccProfile.ColorSpace);
    }

    [Fact]
    public void Metadata_mapper_builds_a_strongly_typed_domain_model() {
        var metadata = ImageMetadataMapper.Map(new Dictionary<string, string> {
            ["Exif IFD0.Make"] = "ACME",
            ["Exif IFD0.Model"] = "ModelX",
            ["Exif SubIFD.Lens Model"] = "Prime 50",
            ["Exif SubIFD.Focal Length"] = "50 mm",
            ["Exif SubIFD.Exposure Time"] = "1/125 sec",
            ["Exif SubIFD.F-Number"] = "f/2.8",
            ["Exif SubIFD.ISO Speed Ratings"] = "ISO 400",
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
    public void Image_service_accepts_a_replacement_metadata_source() {
        var suppliedMetadata = new ImageMetadata {
            CameraModel = "Future metadata source",
        };
        var imageService = new ImageService(new StaticMetadataSource(suppliedMetadata));
        using var stream = new MemoryStream(CreatePngWithIccProfile("profile-data"u8));

        var image = imageService.Open(stream, "source.png");

        Assert.Same(suppliedMetadata, image.Metadata);
        Assert.Equal("Future metadata source", image.Metadata.CameraModel);
    }

    [Fact]
    public void Icc_reader_reassembles_chunked_jpeg_profiles_in_sequence_order() {
        var source = new List<byte> { 0xFF, 0xD8 };
        AddJpegIccChunk(source, 2, 2, [3, 4]);
        AddJpegIccChunk(source, 1, 2, [1, 2]);
        source.AddRange([0xFF, 0xD9]);

        var profile = IccProfileReader.Extract(source.ToArray(), ImageFileFormat.Jpeg);

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, profile);
    }

    [Fact]
    public void Icc_reader_decompresses_png_profiles() {
        var profileData = "profile-data"u8.ToArray();
        var compressedProfile = Compress(profileData);
        var payload = "display\0"u8.ToArray()
            .Append((byte)0)
            .Concat(compressedProfile)
            .ToArray();
        var source = new List<byte> { 137, 80, 78, 71, 13, 10, 26, 10 };
        AddPngChunk(source, "iCCP", payload);

        var profile = IccProfileReader.Extract(source.ToArray(), ImageFileFormat.Png);

        Assert.Equal(profileData, profile);
    }

    private static string GetFixturePath(string fileName) {
        return Path.Combine(AppContext.BaseDirectory, "fixtures", fileName);
    }

    private static void AddJpegIccChunk(
        ICollection<byte> destination,
        byte sequenceNumber,
        byte chunkCount,
        ReadOnlySpan<byte> profileChunk) {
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
        foreach (var value in payload) {
            destination.Add(value);
        }
    }

    private static void AddPngChunk(ICollection<byte> destination, string type, ReadOnlySpan<byte> data) {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, checked((uint)data.Length));

        foreach (var value in length) {
            destination.Add(value);
        }

        foreach (var value in Encoding.ASCII.GetBytes(type)) {
            destination.Add(value);
        }

        foreach (var value in data) {
            destination.Add(value);
        }

        destination.Add(0);
        destination.Add(0);
        destination.Add(0);
        destination.Add(0);
    }

    private static byte[] Compress(ReadOnlySpan<byte> data) {
        using var output = new MemoryStream();
        using (var zlibStream = new ZLibStream(output, CompressionLevel.SmallestSize, leaveOpen: true)) {
            zlibStream.Write(data);
        }

        return output.ToArray();
    }

    private static byte[] CreateJpegWithExifMetadata() {
        var tiffData = new List<byte> {
            0x49, 0x49, 0x2A, 0x00,
            0x08, 0x00, 0x00, 0x00,
            0x02, 0x00,
            0x0F, 0x01, 0x02, 0x00, 0x05, 0x00, 0x00, 0x00, 0x26, 0x00, 0x00, 0x00,
            0x10, 0x01, 0x02, 0x00, 0x07, 0x00, 0x00, 0x00, 0x2B, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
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

    private static byte[] CreatePngWithIccProfile(ReadOnlySpan<byte> profileData) {
        var source = new List<byte> { 137, 80, 78, 71, 13, 10, 26, 10 };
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

    private static void AddJpegSegment(ICollection<byte> destination, byte marker, ReadOnlySpan<byte> payload) {
        var segmentLength = checked((ushort)(payload.Length + 2));
        destination.Add(0xFF);
        destination.Add(marker);
        destination.Add((byte)(segmentLength >> 8));
        destination.Add((byte)segmentLength);
        foreach (var value in payload) {
            destination.Add(value);
        }
    }

    private sealed class StaticMetadataSource : IImageMetadataSource {
        private readonly ImageMetadata _metadata;

        public StaticMetadataSource(ImageMetadata metadata) {
            _metadata = metadata;
        }

        public ImageMetadata Read(ImageMetadataReadRequest request) {
            return _metadata;
        }
    }
}
