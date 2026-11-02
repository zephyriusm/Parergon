namespace Parergon.App.Models.Templates;

/// <summary>
/// Background default captured when Studio creates a new template.
/// </summary>
public enum BackgroundMode {
    White,
    Blurry,
    Black,
}

/// <summary>
/// Application background defaults. Blur is stored as a logical 0..100 value,
/// rather than a renderer pixel radius.
/// </summary>
public sealed record TemplateBackgroundSettings {
    public BackgroundMode Mode { get; init; } = BackgroundMode.White;

    public int Blur { get; init; } = 50;
}
