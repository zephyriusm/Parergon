using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Images;

namespace Parergon.App.Services.Logos;

/// <summary>
/// Reads intrinsic logical/pixel dimensions for PNG, JPEG, and SVG logo assets.
/// </summary>
internal static class LogoIntrinsicSizeReader
{
    public static LogoIntrinsicSize Read(string path, LogoFormat format)
    {
        return format switch
        {
            LogoFormat.Png => ToIntrinsicSize(ReadRasterSize(path, ImageFileFormat.Png)),
            LogoFormat.Jpeg => ToIntrinsicSize(ReadRasterSize(path, ImageFileFormat.Jpeg)),
            LogoFormat.Svg => ReadSvgSize(path),
            _ => throw new InvalidDataException($"Unsupported logo format '{format}'."),
        };
    }

    private static RasterImageSize ReadRasterSize(string path, ImageFileFormat format)
    {
        using var stream = File.OpenRead(path);
        ImageContainerHeader header;
        try
        {
            header = ImageBinaryHeaderReader.Read(stream, ImageHeaderReadOptions.Dimensions);
        }
        catch (UnsupportedImageFormatException exception)
        {
            throw new InvalidDataException(exception.Message, exception);
        }

        if (header.Format != format || header.Dimensions is not { } dimensions)
        {
            throw new InvalidDataException(
                $"Logo file format '{header.Format}' does not match expected format '{format}'.");
        }

        return dimensions;
    }

    private static LogoIntrinsicSize ToIntrinsicSize(RasterImageSize size)
    {
        if (size.Width <= 0 || size.Height <= 0)
        {
            throw new InvalidDataException("Logo dimensions must be positive.");
        }

        return new LogoIntrinsicSize(size.Width, size.Height);
    }

    private static LogoIntrinsicSize ReadSvgSize(string path)
    {
        var       settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, };
        using var stream   = File.OpenRead(path);
        using var reader   = XmlReader.Create(stream, settings);
        var       document = XDocument.Load(reader, LoadOptions.None);
        var       root     = document.Root;
        if (root is null || !string.Equals(root.Name.LocalName, "svg", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("SVG root element must be <svg>.");
        }

        var width  = TryParseSvgLength(root.Attribute("width")?.Value);
        var height = TryParseSvgLength(root.Attribute("height")?.Value);
        if (width is > 0m && height is > 0m)
        {
            return new LogoIntrinsicSize(width.Value, height.Value);
        }

        var viewBox = root.Attribute("viewBox")?.Value;
        if (string.IsNullOrWhiteSpace(viewBox))
        {
            throw new InvalidDataException("SVG must declare positive width/height or a viewBox.");
        }

        var values = viewBox.Replace(',', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (values.Length != 4
            || !decimal.TryParse(values[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            || !decimal.TryParse(values[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            || !decimal.TryParse(values[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var viewBoxWidth)
            || !decimal.TryParse(values[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var viewBoxHeight)
            || viewBoxWidth <= 0m
            || viewBoxHeight <= 0m)
        {
            throw new InvalidDataException(
                "SVG viewBox must contain four finite numeric values with positive width and height.");
        }

        return new LogoIntrinsicSize(viewBoxWidth, viewBoxHeight);
    }

    private static decimal? TryParseSvgLength(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed     = value.Trim();
        var numerator   = 1m;
        var denominator = 1m;
        if (trimmed.Length >= 2)
        {
            var suffix = trimmed[^2..].ToLowerInvariant();
            (decimal Numerator, decimal Denominator)? unit = suffix switch
            {
                "px" => (1m, 1m),
                "pt" => (96m, 72m),
                "pc" => (16m, 1m),
                "in" => (96m, 1m),
                "cm" => (96m, 2.54m),
                "mm" => (96m, 25.4m),
                _ => null,
            };
            if (unit is not null)
            {
                numerator   = unit.Value.Numerator;
                denominator = unit.Value.Denominator;
                trimmed     = trimmed[..^2].TrimEnd();
            }
        }

        if (!decimal.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var result))
        {
            return null;
        }

        try
        {
            return result * numerator / denominator;
        }
        catch (OverflowException)
        {
            return null;
        }
    }
}
