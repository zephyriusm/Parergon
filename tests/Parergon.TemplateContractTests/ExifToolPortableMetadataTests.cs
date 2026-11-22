using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services;
using Parergon.App.Services.Images;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ExifToolPortableMetadataTests
{
    [Fact]
    public void Default_image_service_reads_jpeg_exif_from_a_unicode_path_without_warnings()
    {
        var path = WriteFixture("相机 #1 (原图).jpg", CreateJpegWithExifMetadata());

        var image = new ImageService().Open(path);

        Assert.Equal(ImageFileFormat.Jpeg, image.Format);
        Assert.Equal(new RasterImageSize(1, 1), image.PixelSize);
        AssertCameraMetadata(image.Metadata);
        Assert.Equal("ModelX", image.Metadata.RawTags["IFD0:Model"]);
        Assert.Equal(Path.GetFileName(path), image.Metadata.RawTags["System:FileName"]);
    }

    [Fact]
    public void Application_services_fill_watermark_text_from_the_bundled_metadata_runtime()
    {
        var       path     = WriteFixture("水印 #2 (原图).jpg", CreateJpegWithExifMetadata());
        using var services = new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();

        var image    = services.GetRequiredService<ImageService>().Open(path);
        var snapshot = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var bar      = snapshot.Definition.InfoBars[0];
        var root     = (ContainerNode)bar.Root;
        var slot     = root.Children[0];
        var node     = (TextNode)slot.Node;
        var content = new DesignTextContent
        {
            Separator = " · ",
            Segments =
            [
                new MetadataBinding { Field = "camera.make" },
                new MetadataBinding { Field = "camera.model" },
                new MetadataBinding
                {
                    Field = "exposure.focalLength", Formatter = new NumberFormatter { Format = "0.#", Unit = "mm" }
                },
                new MetadataBinding
                {
                    Field = "exposure.aperture", Formatter = new NumberFormatter { Format = "0.#" }, Prefix = "f/"
                },
                new MetadataBinding
                {
                    Field     = "exposure.shutterSpeed",
                    Formatter = new ShutterSpeedFormatter { Precision = 0 },
                    Suffix    = "s"
                },
                new MetadataBinding
                {
                    Field = "exposure.iso", Formatter = new NumberFormatter { Format = "0" }, Prefix = "ISO"
                },
            ],
        };
        snapshot = services.GetRequiredService<TemplateDocumentSerializer>().CreateSnapshot(snapshot.Definition with
        {
            InfoBars =
            [
                bar with { Root = root with { Children = [slot with { Node = node with { Content = content } }] } }
            ],
        });
        var evaluated = services.GetRequiredService<TemplateDefinitionEvaluator>().Evaluate(snapshot, image.Metadata,
            new ContainerOutputContext(image.PixelSize, image.PixelSize));
        var text = Assert.IsType<ContainerTextPaint>(Assert.Single(evaluated.Document.Leaves).Value);

        AssertCameraMetadata(image.Metadata);
        Assert.Equal("ACME · ModelX · 50mm · f/2.8 · 1/125s · ISO400", text.Text);
        Assert.Equal(6, text.Text.Split(" · ", StringSplitOptions.None).Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Default_image_service_reads_plain_and_compressed_png_xmp_without_warnings(bool compressed)
    {
        var path = WriteFixture("编辑 #3 (副本).png", CreatePngWithXmpMetadata(compressed));

        var image = new ImageService().Open(path);

        Assert.Equal(ImageFileFormat.Png, image.Format);
        Assert.Equal(new RasterImageSize(1, 1), image.PixelSize);
        AssertCameraMetadata(image.Metadata);
        Assert.Equal("ModelX", image.Metadata.RawTags["XMP-tiff:Model"]);
        Assert.Equal(Path.GetFileName(path), image.Metadata.RawTags["System:FileName"]);
    }

    private static void AssertCameraMetadata(ImageMetadata metadata)
    {
        Assert.Empty(metadata.Warnings);
        Assert.Equal("ACME", metadata.CameraMake);
        Assert.Equal("ModelX", metadata.CameraModel);
        Assert.Equal(50d, metadata.FocalLengthMillimeters);
        Assert.Equal(2.8d, metadata.Aperture);
        Assert.Equal(0.008m, metadata.ShutterSpeedSeconds);
        Assert.Equal(400, metadata.Iso);
    }

    private static string WriteFixture(string fileName, byte[] data)
    {
        var directory = Directory.CreateTempSubdirectory("Parergon EXIF 回归 ");
        var path      = Path.Combine(directory.FullName, fileName);
        File.WriteAllBytes(path, data);
        return path;
    }

    private static byte[] CreateJpegWithExifMetadata()
    {
        using var tiff = new MemoryStream();
        using (var writer = new BinaryWriter(tiff, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write((ushort)0x4949);
            writer.Write((ushort)42);
            writer.Write(8u);
            writer.Write((ushort)3);
            WriteIfdEntry(writer, 0x010f, 2, 5, 50); // Make follows IFD0.
            WriteIfdEntry(writer, 0x0110, 2, 7, 55); // Model follows Make.
            WriteIfdEntry(writer, 0x8769, 4, 1, 62); // ExifIFD follows Model.
            writer.Write(0u);
            writer.Write("ACME\0ModelX\0"u8);
            writer.Write((ushort)4);
            WriteIfdEntry(writer, 0x829a, 5, 1, 116); // ExposureTime = 1/125.
            WriteIfdEntry(writer, 0x829d, 5, 1, 124); // FNumber = 28/10.
            WriteIfdEntry(writer, 0x8827, 3, 1, 400); // ISO is an inline SHORT.
            WriteIfdEntry(writer, 0x920a, 5, 1, 132); // FocalLength = 50/1.
            writer.Write(0u);
            foreach (var value in new uint[] { 1, 125, 28, 10, 50, 1 })
            {
                writer.Write(value);
            }
        }

        var jpeg = new List<byte> { 0xff, 0xd8 };
        AddJpegSegment(jpeg, 0xe1, [.. "Exif\0\0"u8, .. tiff.ToArray()]);
        AddJpegSegment(jpeg, 0xdb, [0, .. Enumerable.Repeat((byte)1, 64)]);
        AddJpegSegment(jpeg, 0xc0, [8, 0, 1, 0, 1, 1, 1, 0x11, 0]);

        // A single gray pixel: DC zero and AC end-of-block each use Huffman code 0.
        byte[] codeCounts = [1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        AddJpegSegment(jpeg, 0xc4, [0, .. codeCounts, 0, 0x10, .. codeCounts, 0]);
        AddJpegSegment(jpeg, 0xda, [1, 1, 0, 0, 63, 0]);
        jpeg.AddRange([0x3f, 0xff, 0xd9]);
        return jpeg.ToArray();
    }

    private static void WriteIfdEntry(BinaryWriter writer, ushort tag, ushort type, uint count, uint value)
    {
        writer.Write(tag);
        writer.Write(type);
        writer.Write(count);
        writer.Write(value);
    }

    private static void AddJpegSegment(List<byte> jpeg, byte marker, ReadOnlySpan<byte> data)
    {
        var length = checked((ushort)(data.Length + 2));
        jpeg.AddRange([0xff, marker, (byte)(length >> 8), (byte)length]);
        jpeg.AddRange(data.ToArray());
    }

    private static byte[] CreatePngWithXmpMetadata(bool compressed)
    {
        var xmp = Encoding.UTF8.GetBytes("""
                                         <x:xmpmeta xmlns:x="adobe:ns:meta/">
                                           <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                                             <rdf:Description rdf:about=""
                                                 xmlns:tiff="http://ns.adobe.com/tiff/1.0/"
                                                 xmlns:exif="http://ns.adobe.com/exif/1.0/"
                                                 tiff:Make="ACME" tiff:Model="ModelX"
                                                 exif:FocalLength="50/1" exif:FNumber="28/10" exif:ExposureTime="1/125">
                                               <exif:ISOSpeedRatings><rdf:Seq><rdf:li>400</rdf:li></rdf:Seq></exif:ISOSpeedRatings>
                                             </rdf:Description>
                                           </rdf:RDF>
                                         </x:xmpmeta>
                                         """);
        var png = new List<byte>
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
        AddPngChunk(png, "IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 2, 0, 0, 0]);
        if (compressed)
        {
            AddPngChunk(png, "zTXt", [.. "XML:com.adobe.xmp"u8, 0, 0, .. Compress(xmp)]);
        }
        else
        {
            AddPngChunk(png, "iTXt", [.. "XML:com.adobe.xmp"u8, 0, 0, 0, 0, 0, .. xmp]);
        }

        AddPngChunk(png, "IDAT", Compress([0, 128, 128, 128]));
        AddPngChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static byte[] Compress(ReadOnlySpan<byte> data)
    {
        using var output = new MemoryStream();
        using (var stream = new ZLibStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            stream.Write(data);
        }

        return output.ToArray();
    }

    private static void AddPngChunk(List<byte> png, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(number, checked((uint)data.Length));
        png.AddRange(number.ToArray());
        var payload = Encoding.ASCII.GetBytes(type).Concat(data.ToArray()).ToArray();
        png.AddRange(payload);

        var crc = uint.MaxValue;
        foreach (var value in payload)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
            }
        }

        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
        png.AddRange(number.ToArray());
    }
}
