using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;

namespace Parergon.App.Services.Logos;

/// <summary>One filled or stroked shape of a logo, in the SVG's user space.</summary>
internal sealed record LogoVectorShape(
    Geometry Geometry,
    Matrix Transform,
    Color? Fill,
    Color? Stroke,
    double StrokeWidth,
    double Opacity,
    Geometry? Clip);

/// <summary>
/// A small, display-only reading of a logo SVG for inspector thumbnails: paths, basic shapes,
/// groups, transforms, solid fills and strokes, opacity and clip paths. Final rendering stays
/// with the native renderer; anything this reader does not understand is skipped, and a file
/// it cannot read yields null so the caller falls back to the logo's name.
/// </summary>
internal sealed class LogoVectorImage
{
    // Geometries are Avalonia objects owned by the thread that created them, so each UI thread keeps its own copies.
    [ThreadStatic] private static Dictionary<string, LogoVectorImage?>? _cache;
    private static readonly       XNamespace                            Svg = "http://www.w3.org/2000/svg";

    private LogoVectorImage(Rect viewBox, IReadOnlyList<LogoVectorShape> shapes)
    {
        ViewBox = viewBox;
        Shapes  = shapes;
    }

    public Rect ViewBox
    {
        get;
    }

    public IReadOnlyList<LogoVectorShape> Shapes
    {
        get;
    }

    public static LogoVectorImage? Load(string path)
    {
        var cache = _cache ??= new(StringComparer.OrdinalIgnoreCase);
        if (cache.TryGetValue(path, out var cached))
        {
            return cached;
        }

        LogoVectorImage? image;
        try
        {
            using var reader = XmlReader.Create(path,
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            image = Parse(XDocument.Load(reader));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException
                                              or FormatException)
        {
            image = null;
        }

        return cache[path] = image;
    }

    internal static LogoVectorImage? Parse(XDocument document)
    {
        if (document.Root is not { } root || root.Name.LocalName != "svg")
        {
            return null;
        }

        var viewBox = ViewBoxOf(root);
        if (viewBox.Width <= 0 || viewBox.Height <= 0)
        {
            return null;
        }

        var clips = root.Descendants()
            .Where(element => element.Name.LocalName == "clipPath" && element.Attribute("id") is not null)
            .ToDictionary(element => element.Attribute("id")!.Value, ClipGeometry, StringComparer.Ordinal);
        var shapes = new List<LogoVectorShape>();
        Walk(root, new State(Matrix.Identity, Colors.Black, null, 1, 1, null, "nonzero"), clips, shapes);
        return shapes.Count == 0 ? null : new LogoVectorImage(viewBox, shapes);
    }

    private sealed record State(
        Matrix Transform,
        Color? Fill,
        Color? Stroke,
        double StrokeWidth,
        double Opacity,
        Geometry? Clip,
        string FillRule);

    private static void Walk(XElement element, State state, IReadOnlyDictionary<string, Geometry?> clips,
        List<LogoVectorShape> shapes)
    {
        foreach (var child in element.Elements())
        {
            if (child.Name.Namespace != Svg && child.Name.Namespace != XNamespace.None)
            {
                continue;
            }

            var name = child.Name.LocalName;
            if (name is "defs" or "clipPath" or "mask" or "title" or "desc" or "metadata" or "style" or "symbol")
            {
                continue;
            }

            var local = Inherit(child, state, clips);
            if (local is null)
            {
                continue;
            }

            if (name is "g" or "svg" or "a")
            {
                Walk(child, local, clips, shapes);
                continue;
            }

            if (Shape(child, local.FillRule) is not { } geometry)
            {
                continue;
            }

            if (local.Fill is null && local.Stroke is null)
            {
                continue;
            }

            shapes.Add(new LogoVectorShape(geometry, local.Transform, local.Fill, local.Stroke, local.StrokeWidth,
                local.Opacity, local.Clip));
        }
    }

    /// <summary>The element's own presentation state, or null when it is hidden.</summary>
    private static State? Inherit(XElement element, State state, IReadOnlyDictionary<string, Geometry?> clips)
    {
        var style = Style(element);
        if (style.GetValueOrDefault("display") == "none" || style.GetValueOrDefault("visibility") == "hidden")
        {
            return null;
        }

        var transform = element.Attribute("transform") is { } attribute
            ? Transform(attribute.Value) * state.Transform
            : state.Transform;
        var opacity = state.Opacity * Number(style.GetValueOrDefault("opacity"), 1);
        var fill    = style.TryGetValue("fill", out var fillText) ? Paint(fillText, state.Fill) : state.Fill;
        if (fill is { } fillColor && style.TryGetValue("fill-opacity", out var fillOpacity))
        {
            fill = Color.FromArgb((byte)Math.Round(fillColor.A * Math.Clamp(Number(fillOpacity, 1), 0, 1)), fillColor.R,
                fillColor.G, fillColor.B);
        }

        var stroke = style.TryGetValue("stroke", out var strokeText) ? Paint(strokeText, state.Stroke) : state.Stroke;
        var strokeWidth = Number(style.GetValueOrDefault("stroke-width"), state.StrokeWidth);
        var clip = state.Clip;
        if (style.GetValueOrDefault("clip-path") is { } reference && reference.StartsWith("url(#",
                                                                      StringComparison.Ordinal)
                                                                  && clips.TryGetValue(reference[5..^1],
                                                                      out var clipGeometry) && clipGeometry is not null)
        {
            clip = clipGeometry;
        }

        return new State(transform, fill, stroke, strokeWidth, opacity, clip,
            style.GetValueOrDefault("fill-rule") ?? state.FillRule);
    }

    private static Dictionary<string, string> Style(XElement element)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var attribute in element.Attributes().Where(attribute => attribute.Name.Namespace == XNamespace.None))
        {
            values[attribute.Name.LocalName] = attribute.Value.Trim();
        }

        if (element.Attribute("style")?.Value is { } inline)
        {
            foreach (var declaration in inline.Split(';',
                         StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var colon = declaration.IndexOf(':');
                if (colon > 0)
                {
                    values[declaration[..colon].Trim()] = declaration[(colon + 1)..].Trim();
                }
            }
        }

        return values;
    }

    private static Color? Paint(string value, Color? inherited)
    {
        if (value is "none" or "transparent")
        {
            return null;
        }

        if (value is "currentColor" or "inherit")
        {
            return inherited ?? Colors.Black;
        }

        if (value.StartsWith("url(", StringComparison.Ordinal))
        {
            return inherited ?? Colors.Black;
        }

        if (value.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && value.EndsWith(')'))
        {
            var parts = value[4..^1].Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length == 3 && parts.All(part =>
                    byte.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
            {
                return Color.FromRgb(byte.Parse(parts[0], CultureInfo.InvariantCulture),
                    byte.Parse(parts[1], CultureInfo.InvariantCulture),
                    byte.Parse(parts[2], CultureInfo.InvariantCulture));
            }
        }

        return Color.TryParse(value, out var color) ? color : inherited;
    }

    private static Geometry? Shape(XElement element, string fillRule)
    {
        double Attribute(string name) => Number(element.Attribute(name)?.Value, 0);
        var evenOdd = fillRule == "evenodd";
        try
        {
            switch (element.Name.LocalName)
            {
                case "path" when element.Attribute("d")?.Value is { Length: > 0 } data:
                    return Geometry.Parse((evenOdd ? "F0 " : "F1 ") + data);
                case "rect" when Attribute("width") > 0 && Attribute("height") > 0:
                    var radius = Math.Max(Attribute("rx"), Attribute("ry"));
                    return new RectangleGeometry(
                        new Rect(Attribute("x"), Attribute("y"), Attribute("width"), Attribute("height")), radius,
                        radius);
                case "circle" when Attribute("r") > 0:
                    return new EllipseGeometry(new Rect(Attribute("cx") - Attribute("r"),
                        Attribute("cy") - Attribute("r"), Attribute("r") * 2, Attribute("r") * 2));
                case "ellipse" when Attribute("rx") > 0 && Attribute("ry") > 0:
                    return new EllipseGeometry(new Rect(Attribute("cx") - Attribute("rx"),
                        Attribute("cy") - Attribute("ry"), Attribute("rx") * 2, Attribute("ry") * 2));
                case "polygon" or "polyline" when element.Attribute("points")?.Value is { Length: > 0 } points:
                    var numbers = Numbers(points);
                    if (numbers.Count < 4)
                    {
                        return null;
                    }

                    var data2 = "M" + string.Join(" L", Enumerable.Range(0, numbers.Count / 2)
                        .Select(index => string.Create(CultureInfo.InvariantCulture,
                            $"{numbers[index * 2]},{numbers[index * 2 + 1]}")));
                    return Geometry.Parse((evenOdd ? "F0 " : "F1 ") + data2 +
                                          (element.Name.LocalName == "polygon" ? " Z" : ""));
            }
        }
        catch (Exception exception) when (exception is FormatException or InvalidDataException or ArgumentException
                                              or InvalidOperationException)
        {
            return null;
        }

        return null;
    }

    private static Geometry? ClipGeometry(XElement clipPath)
    {
        var group = new GeometryGroup();
        foreach (var child in clipPath.Elements())
        {
            if (Shape(child, Style(child).GetValueOrDefault("clip-rule") ?? "nonzero") is not { } geometry)
            {
                continue;
            }

            if (child.Attribute("transform") is { } transform)
            {
                geometry.Transform = new MatrixTransform(Transform(transform.Value));
            }

            group.Children.Add(geometry);
        }

        return group.Children.Count == 0 ? null : group;
    }

    private static Rect ViewBoxOf(XElement root)
    {
        var box = Numbers(root.Attribute("viewBox")?.Value ?? "");
        if (box.Count == 4)
        {
            return new Rect(box[0], box[1], box[2], box[3]);
        }

        return new Rect(0, 0, Number(root.Attribute("width")?.Value, 0), Number(root.Attribute("height")?.Value, 0));
    }

    /// <summary>
    /// SVG "A B" applies B first; Avalonia multiplies row vectors, so the combined matrix is B × A.
    /// </summary>
    internal static Matrix Transform(string text)
    {
        var result = Matrix.Identity;
        var index  = 0;
        while (index < text.Length)
        {
            var open = text.IndexOf('(', index);
            if (open < 0)
            {
                break;
            }

            var close = text.IndexOf(')', open);
            if (close < 0)
            {
                break;
            }

            var name = text[index..open].Trim(' ', ',', '\t', '\r', '\n');
            var v    = Numbers(text[(open + 1)..close]);
            double At(int i, double fallback) => i < v.Count ? v[i] : fallback;
            var matrix = name switch
            {
                "matrix" when v.Count == 6 => new Matrix(v[0], v[1], v[2], v[3], v[4], v[5]),
                "translate" => Matrix.CreateTranslation(At(0, 0), At(1, 0)),
                "scale" => Matrix.CreateScale(At(0, 1), At(1, At(0, 1))),
                "rotate" => Matrix.CreateTranslation(-At(1, 0), -At(2, 0)) * Matrix.CreateRotation(At(0, 0) * Math.PI /
                                                                               180)
                                                                           * Matrix.CreateTranslation(At(1, 0),
                                                                               At(2, 0)),
                "skewX" => new Matrix(1, 0, Math.Tan(At(0, 0) * Math.PI / 180), 1, 0, 0),
                "skewY" => new Matrix(1, Math.Tan(At(0, 0) * Math.PI / 180), 0, 1, 0, 0),
                _ => Matrix.Identity,
            };
            result = matrix * result;
            index  = close + 1;
        }

        return result;
    }

    private static List<double> Numbers(string text)
    {
        var values = new List<double>();
        foreach (var part in text.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                values.Add(value);
            }
        }

        return values;
    }

    private static double Number(string? text, double fallback)
    {
        var trimmed = text?.Trim().TrimEnd('x', 'p').TrimEnd('%');
        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
               double.IsFinite(value)
            ? value
            : fallback;
    }
}
