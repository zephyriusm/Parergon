namespace Parergon.App.Models.Logos;

/// <summary>Signed group adjustment relative to the renderer's standard Logo size.</summary>
public static class LogoSizeSettings {
    public const decimal DefaultPercent = 0m;
    public const decimal MinimumPercent = -75m;
    public const decimal MaximumPercent = 75m;
    public const decimal Step = 1m;

    public static bool IsValid(decimal percent) => percent >= MinimumPercent
        && percent <= MaximumPercent && percent % Step == 0m;

    public static decimal ResolveScale(decimal percent) => 1m + percent / 100m;
}
