namespace Parergon.App.Models.Logos;

/// <summary>
/// A logical fitting container selected from a logo design's intrinsic aspect
/// ratio before layout scaling or foreground color selection is applied.
/// </summary>
public sealed record LogoSizingRule(
    string Id,
    decimal MinAspectRatio,
    decimal WidthLogical,
    decimal HeightLogical)
{
    public static IReadOnlyList<LogoSizingRule> DefaultRules
    {
        get;
    } = Array.AsReadOnly(
        new[] {
            new LogoSizingRule("compact", 0m, 75m, 75m),
            new LogoSizingRule("wide", 1.9m, 160m, 40m),
        });

    public static LogoSizingRule Select(
        LogoIntrinsicSize intrinsicSize,
        IReadOnlyList<LogoSizingRule>? rules = null)
    {
        ArgumentNullException.ThrowIfNull(intrinsicSize);
        if (intrinsicSize.WidthPx <= 0m || intrinsicSize.HeightPx <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(intrinsicSize), "Logo dimensions must be positive.");
        }

        rules ??= DefaultRules;
        if (rules.Count == 0)
        {
            throw new ArgumentException("At least one logo sizing rule is required.", nameof(rules));
        }

        var aspectRatio = intrinsicSize.WidthPx / intrinsicSize.HeightPx;
        var selected = rules[0];
        foreach (var rule in rules)
        {
            if (rule.MinAspectRatio > aspectRatio)
            {
                break;
            }

            selected = rule;
        }

        return selected;
    }
}
