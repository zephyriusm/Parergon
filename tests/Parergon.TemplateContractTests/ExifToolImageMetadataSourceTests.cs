using Parergon.App.Models.Images;
using Parergon.App.Services.Images;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ExifToolImageMetadataSourceTests
{
    [Fact]
    public void Image_service_uses_exiftool_as_its_default_windows_metadata_source()
    {
        var image = new ImageService().Open(GetPhotoPath("DSC_0411-3.jpg"));

        Assert.Equal(ImageFileFormat.Jpeg, image.Format);
        Assert.Equal("NIKON CORPORATION", image.Metadata.CameraMake);
        Assert.Equal("NIKON Z 30", image.Metadata.CameraModel);
        Assert.Equal("NIKON", image.Metadata.LensMake);
        Assert.Equal("NIKKOR Z DX 50-250mm f/4.5-6.3 VR", image.Metadata.LensModel);
        Assert.Equal(135d, image.Metadata.FocalLengthMillimeters);
        Assert.Equal(202d, image.Metadata.FocalLength35Millimeters);
        Assert.Equal(320, image.Metadata.Iso);
    }

    [Fact]
    public void Exiftool_reads_xmp_png_metadata_without_using_composite_fallbacks()
    {
        var metadata = ReadPhoto("_DSC9219-2.png", ImageFileFormat.Png);

        Assert.Equal("SONY", metadata.CameraMake);
        Assert.Equal("ILCE-7M4", metadata.CameraModel);
        Assert.Equal("24-70mm F2.8 DG DN | Art 019", metadata.LensModel);
        Assert.Equal(70d, metadata.FocalLengthMillimeters);
        Assert.Equal(105d, metadata.FocalLength35Millimeters);
        Assert.Equal(50, metadata.Iso);
        Assert.Equal(0, metadata.WhiteBalance);
        Assert.Null(metadata.Flash);
        Assert.Equal(
            "sRGB IEC61966-2.1",
            metadata.RawTags["ICC_Profile:ProfileDescription"]);
    }

    [Fact]
    public void Exiftool_uses_unique_camera_model_without_inferring_the_make()
    {
        var metadata = ReadPhoto("微信图片_20260728232658_2343_2.jpg", ImageFileFormat.Jpeg);

        Assert.Equal("DJI AC003 OsmoAction4", metadata.CameraModel);
        Assert.Null(metadata.CameraMake);
        Assert.NotNull(metadata.FocalLengthMillimeters);
        Assert.InRange(metadata.FocalLengthMillimeters.Value, 3.329d, 3.331d);
        Assert.Equal(12d, metadata.FocalLength35Millimeters);
    }

    [Fact]
    public void Exiftool_resolves_iso_speed_from_sensitivity_type_when_direct_iso_is_absent()
    {
        var metadata = ReadPhoto("1786693217644.jpg", ImageFileFormat.Jpeg);

        Assert.Equal(640, metadata.Iso);
        Assert.Null(metadata.CameraMake);
    }

    [Fact]
    public void Exiftool_preserves_unicode_sourcefile_and_filename_in_json_validation()
    {
        var metadata = ReadPhoto("_DSC8013-编辑.png", ImageFileFormat.Png);

        Assert.Equal("SONY", metadata.CameraMake);
        Assert.Equal("ILCE-7M4", metadata.CameraModel);
        Assert.Equal(70d, metadata.FocalLengthMillimeters);
        Assert.Equal(70d, metadata.FocalLength35Millimeters);
    }

    [Fact]
    public void Exiftool_reads_an_absolute_unicode_path_with_spaces_and_special_characters()
    {
        var temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "RimLume ExifTool Tests 中文",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporaryDirectory);
        var targetPath = Path.Combine(temporaryDirectory, "photo #1 (测试).jpg");

        try
        {
            File.Copy(GetPhotoPath("DSC_0411-3.jpg"), targetPath);
            var metadata = new ExifToolImageMetadataSource().Read(new ImageMetadataReadRequest(
                ReadOnlyMemory<byte>.Empty,
                ImageFileFormat.Jpeg,
                targetPath,
                targetPath));

            Assert.Equal("NIKON Z 30", metadata.CameraModel);
            Assert.Empty(metadata.Warnings);
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    [Fact]
    public void Exiftool_returns_warning_and_empty_metadata_for_anonymous_stream_requests()
    {
        var metadata = new ExifToolImageMetadataSource().Read(new ImageMetadataReadRequest(
            ReadOnlyMemory<byte>.Empty,
            ImageFileFormat.Png,
            "memory.png",
            SourcePath: null));

        Assert.Null(metadata.CameraModel);
        Assert.Single(metadata.Warnings);
        Assert.Contains("physical absolute source path", metadata.Warnings[0], StringComparison.Ordinal);
        Assert.Equal(metadata.Warnings[0], metadata.ReadError);
        Assert.Equal(metadata.ReadError, new ImageMetadataOverride().ApplyTo(metadata).ReadError);
    }

    private static ImageMetadata ReadPhoto(string fileName, ImageFileFormat format)
    {
        var path = GetPhotoPath(fileName);
        return new ExifToolImageMetadataSource().Read(new ImageMetadataReadRequest(
            ReadOnlyMemory<byte>.Empty,
            format,
            path,
            path));
    }

    private static string GetPhotoPath(string fileName)
    {
        return Path.Combine(AppContext.BaseDirectory, "photos", fileName);
    }
}
