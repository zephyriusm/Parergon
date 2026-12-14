using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Images;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ImageProbeServiceTests
{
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
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(6, false)]
    [InlineData(7, false)]
    [InlineData(8, false)]
    public void Probe_reads_both_tiff_byte_orders_and_normalizes_every_jpeg_orientation(
        int orientation, bool littleEndian)
    {
        // EXIF follows SOF so the orientation pass must start at the JPEG
        // header, regardless of where dimension reading stopped.
        WithImage(CreateJpeg(CreateExifPayload(orientation, littleEndian)), path =>
        {
            var probe = new ImageProbeService().Probe(path);

            Assert.Equal(ImageFileFormat.Jpeg, probe.Format);
            Assert.Equal(orientation, probe.Orientation);
            Assert.Equal(new RasterImageSize(64, 32), probe.EncodedPixelSize);
            Assert.Equal(orientation >= 5
                ? new RasterImageSize(32, 64)
                : new RasterImageSize(64, 32), probe.NormalizedPixelSize);
        });
    }

    [Fact]
    public void Probe_defaults_to_normal_orientation_when_jpeg_has_no_exif()
    {
        WithImage(CreateJpeg(), path =>
        {
            var probe = new ImageProbeService().Probe(path);

            Assert.Equal(1, probe.Orientation);
            Assert.Equal(new RasterImageSize(64, 32), probe.NormalizedPixelSize);
        });
    }

    [Theory]
    [InlineData("non-exif-app1")]
    [InlineData("short-tiff")]
    [InlineData("bad-byte-order")]
    [InlineData("ifd-outside-payload")]
    [InlineData("orientation-zero")]
    [InlineData("orientation-nine")]
    public void Probe_defaults_to_normal_orientation_for_unusable_exif(string error)
    {
        var payload = CreateExifPayload(6, littleEndian: true);
        switch (error)
        {
            case "non-exif-app1":
                payload[0] = (byte)'X';
                break;
            case "short-tiff":
                payload = "Exif\0\0II*\0"u8.ToArray();
                break;
            case "bad-byte-order":
                payload[6] = (byte)'X';
                break;
            case "ifd-outside-payload":
                payload[10] = 0xFF;
                break;
            case "orientation-zero":
                payload[24] = 0;
                break;
            case "orientation-nine":
                payload[24] = 9;
                break;
        }

        WithImage(CreateJpeg(payload), path =>
        {
            var probe = new ImageProbeService().Probe(path);

            Assert.Equal(1, probe.Orientation);
            Assert.Equal(new RasterImageSize(64, 32), probe.NormalizedPixelSize);
        });
    }

    [Fact]
    public void Probe_defaults_to_normal_orientation_when_app1_payload_is_truncated()
    {
        var source = CreateJpeg()[..^2].Concat(new byte[] { 0xFF, 0xE1, 0, 34, (byte)'E' }).ToArray();

        WithImage(source, path =>
        {
            var probe = new ImageProbeService().Probe(path);

            Assert.Equal(1, probe.Orientation);
            Assert.Equal(new RasterImageSize(64, 32), probe.EncodedPixelSize);
        });
    }

    [Fact]
    public void Probe_defaults_to_normal_orientation_when_app1_length_is_truncated_after_sof()
    {
        var source = CreateJpeg()[..^2].Concat(new byte[] { 0xFF, 0xE1, 0 }).ToArray();

        WithImage(source, path =>
        {
            var probe = new ImageProbeService().Probe(path);

            Assert.Equal(1, probe.Orientation);
            Assert.Equal(new RasterImageSize(64, 32), probe.EncodedPixelSize);
        });
    }

    [Fact]
    public void Probe_reads_png_dimensions_and_defaults_to_normal_orientation()
    {
        WithImage(CreatePngHeader(), path =>
        {
            var probe = new ImageProbeService().Probe(path);

            Assert.Equal(ImageFileFormat.Png, probe.Format);
            Assert.Equal(1, probe.Orientation);
            Assert.Equal(new RasterImageSize(64, 32), probe.EncodedPixelSize);
            Assert.Equal(probe.EncodedPixelSize, probe.NormalizedPixelSize);
        });
    }

    [Fact]
    public void Probe_throws_invalid_data_when_png_header_is_truncated()
    {
        WithImage(CreatePngHeader()[..^1], path =>
        {
            Assert.Throws<InvalidDataException>(() => new ImageProbeService().Probe(path));
        });
    }

    [Fact]
    public void Probe_rejects_an_unsupported_container_signature()
    {
        WithImage("GIF89a"u8.ToArray(), path =>
        {
            var exception = Assert.Throws<InvalidDataException>(() => new ImageProbeService().Probe(path));

            Assert.Equal("Only JPEG and PNG source images are supported.", exception.Message);
        });
    }

    [Fact]
    public void Probe_preserves_the_missing_file_error_and_absolute_path()
    {
        var path = Path.Combine(Path.GetTempPath(), $"Parergon-missing-{Guid.NewGuid():N}.jpg");

        var exception = Assert.Throws<FileNotFoundException>(() => new ImageProbeService().Probe(path));

        Assert.Equal(path, exception.FileName);
        Assert.Equal("The selected image file was not found.", exception.Message);
    }

    [Theory]
    [InlineData("DJI.jpg", ImageFileFormat.Jpeg)]
    [InlineData("nikon.png", ImageFileFormat.Png)]
    public void Probe_preserves_fixture_identity_and_file_version(string fileName, ImageFileFormat format)
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "fixtures", fileName));
        var file = new FileInfo(path);

        var probe = new ImageProbeService().Probe(path);

        Assert.Equal(path, probe.Identity);
        Assert.Equal(path, probe.SourcePath);
        Assert.Equal(new ImageFileVersion(file.Length, file.LastWriteTimeUtc.Ticks), probe.Version);
        Assert.Equal(format, probe.Format);
        Assert.True(probe.EncodedPixelSize.Width > 0);
        Assert.True(probe.EncodedPixelSize.Height > 0);
    }

    private static byte[] CreateJpeg(byte[]? exifPayload = null)
    {
        var source = new List<byte> { 0xFF, 0xD8 };
        AddJpegSegment(source, 0xC0, [8, 0, 32, 0, 64, 1, 1, 0x11, 0]);
        if (exifPayload is not null)
        {
            AddJpegSegment(source, 0xE1, exifPayload);
        }

        source.AddRange([0xFF, 0xD9]);
        return source.ToArray();
    }

    private static byte[] CreateExifPayload(int orientation, bool littleEndian)
    {
        // One inline SHORT orientation tag in IFD0, followed by a null next-IFD offset.
        byte[] tiff = littleEndian
            ?
            [
                (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0,
                1, 0,
                0x12, 1, 3, 0, 1, 0, 0, 0, (byte)orientation, 0, 0, 0,
                0, 0, 0, 0,
            ]
            :
            [
                (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8,
                0, 1,
                1, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0,
                0, 0, 0, 0,
            ];
        return "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
    }

    private static byte[] CreatePngHeader() =>
    [
        137, 80, 78, 71, 13, 10, 26, 10,
        0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
        0, 0, 0, 64, 0, 0, 0, 32,
    ];

    private static void AddJpegSegment(List<byte> source, byte marker, byte[] payload)
    {
        var length = payload.Length + 2;
        source.AddRange([0xFF, marker, (byte)(length >> 8), (byte)length]);
        source.AddRange(payload);
    }

    private static void WithImage(byte[] contents, Action<string> verify)
    {
        var directory = Path.Combine(Path.GetTempPath(), "Parergon Image Probe Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "image.bin");
        try
        {
            File.WriteAllBytes(path, contents);
            verify(path);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
