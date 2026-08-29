namespace Watermark.App.Models.Templates;

/// <summary>
/// Program-level defaults used only when a v5 template deliberately omits an
/// optional value. Structural fields such as FrameSideSpec.Type never default.
/// </summary>
public sealed class BuiltInTemplateDefaults {
    public static BuiltInTemplateDefaults Standard { get; } = new();

    public decimal BorderPercent { get; init; } = 0m;

    public ArgbColor BorderColor { get; init; } = new(255, 255, 255, 255);

    /// <summary>
    /// Background defaults apply when a template omits its optional Background
    /// object. They preserve the old white-frame behavior and provide the
    /// first logical Blur value used when Blurry is selected.
    /// </summary>
    public BackgroundSettings Background { get; init; } = new();

    public MetadataDefaults MetadataDefaults { get; init; } = new();
}
