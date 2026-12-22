using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Parergon.App.Views.Shell;

/// <summary>
/// 共享的真数学根号排版与绘制核心：被 RadicalTextBlock 与多档位比例滑动条共用，
/// 将文本中的 "√&lt;数字&gt;" 绘制为与当前字体完全同基线的连续矢量根号与顶横线。
/// </summary>
internal sealed class RadicalTextRunSet : IDisposable
{
    private readonly record struct Segment(string Text, bool IsRadical);

    private readonly record struct MeasuredRun(
        TextLayout Layout,
        bool IsRadical,
        double X,
        double TextX,
        double HookWidth,
        double OverhangRight);

    private readonly List<MeasuredRun> _runs;
    private readonly double            _fontSize;
    private readonly double            _baseline;
    private readonly double            _topPad;
    private readonly double            _strokeThickness;

    private RadicalTextRunSet(
        List<MeasuredRun> runs,
        double width,
        double height,
        double fontSize,
        double baseline,
        double topPad,
        double strokeThickness)
    {
        _runs            = runs;
        Width            = width;
        Height           = height;
        _fontSize        = fontSize;
        _baseline        = baseline;
        _topPad          = topPad;
        _strokeThickness = strokeThickness;
    }

    public double Width
    {
        get;
    }

    public double Height
    {
        get;
    }

    public static RadicalTextRunSet Build(
        string? text,
        Typeface typeface,
        double fontSize,
        IBrush foreground,
        FontFeatureCollection? fontFeatures = null)
    {
        var effectiveSize = double.IsFinite(fontSize) && fontSize > 0d ? fontSize : 12d;
        if (string.IsNullOrEmpty(text))
        {
            return new RadicalTextRunSet([], 0d, 0d, effectiveSize, 0d, 0d, 1d);
        }

        var strokeThickness = typeface.Weight >= FontWeight.SemiBold
            ? Math.Max(1.25d, effectiveSize * 0.11d)
            : typeface.Weight >= FontWeight.Medium
                ? Math.Max(1.15d, effectiveSize * 0.095d)
                : Math.Max(1.0d, effectiveSize * 0.088d);

        var segments      = ParseSegments(text);
        var hasAnyRadical = false;
        for (var i = 0; i < segments.Count; i++)
        {
            if (segments[i].IsRadical)
            {
                hasAnyRadical = true;
                break;
            }
        }

        var hookWidth     = Math.Max(5.4d, effectiveSize * 0.48d);
        var innerPadLeft  = Math.Max(0.85d, effectiveSize * 0.08d);
        var overhangRight = Math.Max(1.4d, effectiveSize * 0.13d);
        var tailGap       = Math.Max(0.5d, effectiveSize * 0.05d);

        var runs      = new List<MeasuredRun>(segments.Count);
        var cursorX   = 0d;
        var maxHeight = 0d;
        var baseline  = 0d;

        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            var layout = new TextLayout(
                seg.Text,
                typeface,
                effectiveSize,
                foreground,
                TextAlignment.Left,
                TextWrapping.NoWrap,
                fontFeatures: fontFeatures);

            var lineWidth = layout.WidthIncludingTrailingWhitespace;
            maxHeight = Math.Max(maxHeight, layout.Height);
            if (baseline <= 0d && layout.TextLines.Count > 0)
            {
                baseline = layout.TextLines[0].Baseline;
            }

            if (seg.IsRadical)
            {
                var textX = cursorX + hookWidth + innerPadLeft;
                var total = hookWidth + innerPadLeft + lineWidth + overhangRight + tailGap;
                runs.Add(new MeasuredRun(layout, true, cursorX, textX, hookWidth, overhangRight));
                cursorX += total;
            }
            else
            {
                runs.Add(new MeasuredRun(layout, false, cursorX, cursorX, 0d, 0d));
                cursorX += lineWidth;
            }
        }

        var resolvedBaseline = baseline > 0d ? baseline : effectiveSize * 0.85d;
        var topPad           = 0d;
        if (hasAnyRadical)
        {
            var capHeight = effectiveSize * 0.72d;
            var barGap    = Math.Max(1.6d, effectiveSize * 0.145d);
            var yOverbar  = resolvedBaseline - capHeight - barGap;
            topPad = Math.Max(0d, strokeThickness * 0.6d + 0.4d - yOverbar);
        }

        return new RadicalTextRunSet(
            runs,
            Math.Ceiling(cursorX),
            Math.Ceiling(maxHeight + topPad),
            effectiveSize,
            resolvedBaseline,
            topPad,
            strokeThickness);
    }

    public void Draw(DrawingContext context, Point origin, IBrush foreground)
    {
        if (_runs.Count == 0)
        {
            return;
        }

        var capHeight  = _fontSize * 0.72d;
        var digitTop   = _baseline - capHeight;
        var barGap     = Math.Max(1.6d, _fontSize * 0.145d);
        var yOverbar   = origin.Y + digitTop - barGap + _topPad;
        var yBottom    = origin.Y + _baseline - _strokeThickness * 0.2d + _topPad;
        var yHookPeak  = origin.Y + _baseline - capHeight * 0.44d + _topPad;
        var yHookStart = yHookPeak + capHeight * 0.14d;

        Pen? radicalPen = null;

        for (var i = 0; i < _runs.Count; i++)
        {
            var run = _runs[i];
            run.Layout.Draw(context, new Point(origin.X + run.TextX, origin.Y + _topPad));

            if (!run.IsRadical)
            {
                continue;
            }

            radicalPen ??= new Pen(foreground, _strokeThickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            var x0 = origin.X + run.X + _strokeThickness * 0.45d;
            var x1 = origin.X + run.X + run.HookWidth * 0.28d;
            var x2 = origin.X + run.X + run.HookWidth * 0.62d;
            var x3 = origin.X + run.X + run.HookWidth;
            var x4 = origin.X + run.TextX + run.Layout.WidthIncludingTrailingWhitespace + run.OverhangRight;

            var geometry = new StreamGeometry();
            using (var gc = geometry.Open())
            {
                gc.BeginFigure(new Point(x0, yHookStart), isFilled: false);
                gc.LineTo(new Point(x1, yHookPeak));
                gc.LineTo(new Point(x2, yBottom));
                gc.LineTo(new Point(x3, yOverbar));
                gc.LineTo(new Point(x4, yOverbar));
                gc.EndFigure(isClosed: false);
            }

            context.DrawGeometry(null, radicalPen, geometry);
        }
    }

    public void Dispose()
    {
        for (var i = 0; i < _runs.Count; i++)
        {
            _runs[i].Layout.Dispose();
        }

        _runs.Clear();
    }

    private static List<Segment> ParseSegments(string text)
    {
        var result = new List<Segment>(3);
        var start  = 0;
        var index  = 0;

        while (index < text.Length)
        {
            if (text[index] == '√' && index + 1 < text.Length && char.IsDigit(text[index + 1]))
            {
                if (index > start)
                {
                    result.Add(new Segment(text[start..index], IsRadical: false));
                }

                var numStart = index + 1;
                var numEnd   = numStart;
                while (numEnd < text.Length && (char.IsDigit(text[numEnd]) || text[numEnd] == '.'))
                {
                    numEnd++;
                }

                result.Add(new Segment(text[numStart..numEnd], IsRadical: true));
                index = numEnd;
                start = numEnd;
            }
            else
            {
                index++;
            }
        }

        if (start < text.Length)
        {
            result.Add(new Segment(text[start..], IsRadical: false));
        }

        return result;
    }
}
