using System.Buffers.Binary;
using System.Globalization;
using Avalonia;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Parergon.App.Models.Fonts;

namespace Parergon.App.Converters;

/// <summary>Loads font menu labels from bundled fonts or their static Regular menu subsets.</summary>
public sealed class FontPreviewConverter : IValueConverter
{
    private readonly Dictionary<(string Path, int FaceIndex), FontFamily> _families = [];
    private          PreviewFontCollection?                               _collection;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not FontResource resource || !resource.IsAvailable)
        {
            return AvaloniaProperty.UnsetValue;
        }

        var key = ResolvePreviewSource(resource);
        if (_families.TryGetValue(key, out var family))
        {
            return family;
        }

        if (_collection is null)
        {
            _collection = new PreviewFontCollection();
            FontManager.Current.AddFontCollection(_collection);
        }

        using var stream = OpenPreviewFace(key.Path, key.FaceIndex);
        if (!_collection.TryAddGlyphTypeface(stream, out var glyphTypeface))
        {
            return AvaloniaProperty.UnsetValue;
        }

        var familyName = string.IsNullOrWhiteSpace(glyphTypeface.TypographicFamilyName)
            ? glyphTypeface.FamilyName
            : glyphTypeface.TypographicFamilyName;
        family = new FontFamily($"{_collection.Key}#{familyName}");
        _families.Add(key, family);
        return family;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return BindingOperations.DoNothing;
    }

    private static (string Path, int FaceIndex) ResolvePreviewSource(FontResource resource)
    {
        // Skia's stream loader opens variable fonts at their file default, which
        // is Thin/ExtraLight for these families. The menu uses genuine Regular
        // instances while watermark rendering keeps the original font registry.
        var previewName = resource.Family switch
        {
            "Montserrat" => "Montserrat-Regular.ttf",
            "Source Han Sans SC" => "SourceHanSansSC-Regular.otf",
            "Source Han Serif SC" => "SourceHanSerifSC-Regular.otf",
            _ => null,
        };
        if (previewName is not null)
        {
            var previewPath = Path.Combine(Path.GetDirectoryName(resource.AbsolutePath)!, "previews", previewName);
            if (File.Exists(previewPath))
            {
                return (previewPath, 0);
            }
        }

        return (resource.AbsolutePath, resource.FaceIndex);
    }

    private static Stream OpenPreviewFace(string path, int faceIndex)
    {
        var source = File.OpenRead(path);
        try
        {
            Span<byte> header = stackalloc byte[12];
            source.ReadExactly(header);
            if (BinaryPrimitives.ReadUInt32BigEndian(header) != 0x74746366)
            {
                source.Position = 0;
                return source;
            }

            // Avalonia's stream loader opens the first TTC face. Extract the configured
            // member as an SFNT stream so SC fonts do not silently preview the JP face.
            var faceCount = BinaryPrimitives.ReadUInt32BigEndian(header[8..]);
            if (faceIndex < 0 || faceIndex >= faceCount)
            {
                throw new InvalidDataException("The preview font face index is out of range.");
            }

            source.Position = 12L + faceIndex * 4L;
            Span<byte> faceOffset = stackalloc byte[4];
            source.ReadExactly(faceOffset);
            source.Position = BinaryPrimitives.ReadUInt32BigEndian(faceOffset);
            source.ReadExactly(header);
            var tableCount = BinaryPrimitives.ReadUInt16BigEndian(header[4..]);
            var directory  = new byte[tableCount * 16];
            source.ReadExactly(directory);

            using var output = new MemoryStream();
            output.Write(header);
            output.Write(directory);
            long headOffset = -1;
            for (var i = 0; i < tableCount; i++)
            {
                var entry  = directory.AsSpan(i * 16, 16);
                var offset = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
                var length = BinaryPrimitives.ReadUInt32BigEndian(entry[12..]);
                if (offset > source.Length || length > source.Length - offset)
                {
                    throw new InvalidDataException("The preview font table is out of range.");
                }

                var table = new byte[checked((int)length)];
                source.Position = offset;
                source.ReadExactly(table);
                BinaryPrimitives.WriteUInt32BigEndian(entry[8..], checked((uint)output.Position));
                if (BinaryPrimitives.ReadUInt32BigEndian(entry) == 0x68656164)
                {
                    headOffset = output.Position;
                    table.AsSpan(8, 4).Clear();
                }

                output.Write(table);
                while (output.Position % 4 != 0)
                {
                    output.WriteByte(0);
                }
            }

            var bytes = output.ToArray();
            directory.CopyTo(bytes, 12);
            if (headOffset >= 0)
            {
                uint checksum = 0;
                for (var offset = 0; offset < bytes.Length; offset += 4)
                {
                    checksum = unchecked(checksum + BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset, 4)));
                }

                BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(checked((int)headOffset + 8), 4),
                    unchecked(0xB1B0AFBAu - checksum));
            }

            source.Dispose();
            return new MemoryStream(bytes, writable: false);
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }

    private sealed class PreviewFontCollection : FontCollectionBase
    {
        public override Uri Key
        {
            get;
        } = new($"fonts:WatermarkPreview-{Guid.NewGuid():N}");
    }
}
