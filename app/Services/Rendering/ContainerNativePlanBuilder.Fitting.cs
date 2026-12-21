using System.Text.RegularExpressions;
using Parergon.App.Models.Rendering.Containers;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Output-time fitting. When text in an info bar needs more room than its box (a long lens name in a
/// narrow 9:16 photo), the bar's text shrinks together until it fits, but not below
/// <see cref="MinimumTextScale"/>. Still too long, a text first drops known filler words
/// (“back triple camera”) and is then cut with an ellipsis. The template is never changed.
/// </summary>
/// <summary>What output-time fitting did for one photo size.</summary>
public sealed record ContainerFitReport(double OverflowDu, double TextScale, bool Simplified, bool Truncated)
{
    public bool Fits => OverflowDu <= 0;
}

public sealed partial class ContainerNativePlanBuilder
{
    public const double MinimumTextScale = 0.8;

    /// <summary>
    /// Whether text that does not fit is shrunk, trimmed and cut at output. The application's renderer turns
    /// this on; a builder made directly lays out exactly what it is given.
    /// </summary>
    public bool FitsText
    {
        get;
        init;
    }

    private (ContainerCompositionLayout Layout, PaintMeasurer Measurer) ResolveRaw(ValidatedLayoutDocument document,
        ContainerOutputContext output, Dictionary<string, ContainerLeafPaint> leaves)
    {
        var measurer = new PaintMeasurer(leaves, output, _fonts, _logos, _text);
        return (_placements.Resolve(document, output.TargetPhotoSize, measurer, output.TargetCanvasAspectRatio),
            measurer);
    }

    private const double FitTolerance     = 0.25;
    private const int    ScaleSearchSteps = 7;
    private const string Ellipsis         = "…";

    [GeneratedRegex(@"\s*\b(?:back|front|rear)\s+(?:(?:dual|triple|quad|ultra\s+wide|wide|telephoto)\s+)*camera\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex FillerWords();

    /// <summary>Text leaves of each placement whose content is wider or taller than the box it was given, by how much (du).</summary>
    public static IReadOnlyDictionary<string, double> Overflows(ContainerCompositionLayout layout,
        IReadOnlyDictionary<string, ContainerLeafPaint> leaves, Func<string, DuSize?> natural)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var placement in layout.Placements)
        {
            if (!placement.Root.Participates)
            {
                continue;
            }

            Visit(placement.Root, placement.Root.Bounds);

            // Room is what the layout gave the text and what its containers' content areas leave of it;
            // the canvas edge is not a container, so an overlay hanging off the photo is not overflow.
            void Visit(LayoutBox box, DuRect room)
            {
                if (!box.Participates)
                {
                    return;
                }

                var allowed = box.Bounds.Intersect(room);
                if (leaves.TryGetValue(box.NodeId, out var paint) && paint is ContainerTextPaint text
                                                                  && !string.IsNullOrWhiteSpace(text.Text) &&
                                                                  natural(box.NodeId) is { } size)
                {
                    var amount = Math.Max(size.Width - Math.Max(allowed.Width, 0),
                        size.Height - Math.Max(allowed.Height, 0));
                    if (amount > FitTolerance)
                    {
                        result[box.NodeId] = amount;
                    }
                }

                foreach (var child in box.Children)
                {
                    Visit(child, box.ContentBounds.Intersect(room));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// How a document fits a photo size: the largest overflow before fitting (du), and what fitting did — the
    /// text scale it settled on, and whether it dropped filler words or cut text. Nothing is painted.
    /// </summary>
    public ContainerFitReport InspectFit(ContainerPaintDocument document, ContainerOutputContext output)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(output);
        var validated = ValidatedLayoutDocument.Validate(document.Layout);
        var leaves    = new Dictionary<string, ContainerLeafPaint>(document.Leaves, StringComparer.Ordinal);
        var trace     = new FitTrace();
        ResolveFitting(validated, output, leaves, trace);
        return new(trace.InitialOverflowDu, trace.Scale, trace.Simplified, trace.Truncated);
    }

    private sealed class FitTrace
    {
        public double InitialOverflowDu
        {
            get;
            set;
        }

        public double Scale
        {
            get;
            set;
        } = 1;

        public bool Simplified
        {
            get;
            set;
        }

        public bool Truncated
        {
            get;
            set;
        }
    }

    private (ContainerCompositionLayout Layout, PaintMeasurer Measurer) ResolveFitting(ValidatedLayoutDocument document,
        ContainerOutputContext output, Dictionary<string, ContainerLeafPaint> leaves, FitTrace? trace = null)
    {
        (ContainerCompositionLayout Layout, PaintMeasurer Measurer) Resolve()
        {
            var measurer = new PaintMeasurer(leaves, output, _fonts, _logos, _text);
            return (_placements.Resolve(document, output.TargetPhotoSize, measurer, output.TargetCanvasAspectRatio),
            measurer);
        }

        IReadOnlyDictionary<string, double> Over((ContainerCompositionLayout Layout, PaintMeasurer Measurer) state) =>
            Overflows(state.Layout, leaves,
                id => state.Measurer.Texts.TryGetValue(id, out var text) ? text.NaturalSize : null);

        var current     = Resolve();
        var overflowing = Over(current);
        if (trace is not null)
        {
            trace.InitialOverflowDu = overflowing.Count == 0 ? 0 : overflowing.Values.Max();
        }

        if (overflowing.Count == 0)
        {
            return current;
        }

        // Shrink every text of each affected placement together, to the largest scale that fits.
        var groups = current.Layout.Placements
            .Where(placement => Boxes(placement.Root).Any(box => overflowing.ContainsKey(box.NodeId)))
            .SelectMany(placement => Boxes(placement.Root).Select(box => box.NodeId))
            .Where(id => leaves.TryGetValue(id, out var paint) && paint is ContainerTextPaint)
            .ToHashSet(StringComparer.Ordinal);
        var originals = groups.ToDictionary(id => id, id => (ContainerTextPaint)leaves[id], StringComparer.Ordinal);

        void Scale(double factor)
        {
            foreach (var (id, text) in originals)
            {
                leaves[id] = text with { FontSize = text.FontSize with { Value = text.FontSize.Value * factor } };
            }
        }

        (ContainerCompositionLayout Layout, PaintMeasurer Measurer) lastState = default;
        (ContainerCompositionLayout Layout, PaintMeasurer Measurer) bestFit   = default;

        bool Fits(double factor)
        {
            Scale(factor);
            lastState = Resolve();
            var fits = !Over(lastState).Keys.Any(groups.Contains);
            if (fits)
            {
                bestFit = lastState;
            }

            return fits;
        }

        double low = MinimumTextScale, high = 1;
        if (Fits(low))
        {
            for (var step = 0; step < ScaleSearchSteps; step++)
            {
                var middle = (low + high) / 2;
                if (Fits(middle))
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }

            Scale(low);
            if (trace is not null)
            {
                trace.Scale = low;
            }

            return bestFit;
        }

        if (trace is not null)
        {
            trace.Scale = MinimumTextScale;
        }

        // At the smallest size: drop filler words, then cut what still does not fit.
        current = lastState;
        var simplifiedAny = false;
        foreach (var id in Over(current).Keys.Where(groups.Contains).ToArray())
        {
            var text       = (ContainerTextPaint)leaves[id];
            var simplified = FillerWords().Replace(text.Text, "").Trim();
            if (simplified.Length != 0 && simplified != text.Text)
            {
                leaves[id]    = text with { Text = simplified };
                simplifiedAny = true;
                if (trace is not null)
                {
                    trace.Simplified = true;
                }
            }
        }

        if (simplifiedAny)
        {
            current = Resolve();
        }

        var truncatedAny = false;
        foreach (var (id, _) in Over(current).Where(pair => groups.Contains(pair.Key)).ToArray())
        {
            var text = (ContainerTextPaint)leaves[id];
            int keep = 0, limit = text.Text.Length;
            while (keep < limit)
            {
                var middle = (keep + limit + 1) / 2;
                leaves[id] = text with { Text = text.Text[..middle].TrimEnd() + Ellipsis };
                if (Over(Resolve()).ContainsKey(id))
                {
                    limit = middle - 1;
                }
                else
                {
                    keep = middle;
                }
            }

            leaves[id]   = text with { Text = keep == 0 ? Ellipsis : text.Text[..keep].TrimEnd() + Ellipsis };
            truncatedAny = true;
            if (trace is not null)
            {
                trace.Truncated = true;
            }
        }

        return truncatedAny ? Resolve() : current;
    }

    private static IEnumerable<LayoutBox> Boxes(LayoutBox box)
    {
        if (!box.Participates)
        {
            yield break;
        }

        yield return box;
        foreach (var child in box.Children)
        {
            foreach (var item in Boxes(child))
            {
                yield return item;
            }
        }
    }
}
