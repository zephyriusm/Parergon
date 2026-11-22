using Avalonia;
using Avalonia.Media;

namespace Parergon.App.Themes;

/// <summary>Applies consistent text rendering to windows and their UI controls.</summary>
public sealed class UiRenderingOptions : AvaloniaObject
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<UiRenderingOptions, Visual, bool>("IsEnabled");

    public static readonly AttachedProperty<bool> UseNaturalTextProperty =
        AvaloniaProperty.RegisterAttached<UiRenderingOptions, Visual, bool>("UseNaturalText");

    static UiRenderingOptions()
    {
        IsEnabledProperty.Changed.AddClassHandler<Visual>((visual, _) => Apply(visual));
        UseNaturalTextProperty.Changed.AddClassHandler<Visual>((visual, _) => Apply(visual));
    }

    public static bool GetIsEnabled(Visual visual) => visual.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(Visual visual, bool isEnabled) =>
        visual.SetValue(IsEnabledProperty, isEnabled);

    public static bool GetUseNaturalText(Visual visual) => visual.GetValue(UseNaturalTextProperty);

    public static void SetUseNaturalText(Visual visual, bool useNaturalText) =>
        visual.SetValue(UseNaturalTextProperty, useNaturalText);

    private static void Apply(Visual visual)
    {
        var isEnabled   = GetIsEnabled(visual);
        var hintingMode = GetUseNaturalText(visual) ? TextHintingMode.Light : TextHintingMode.Strong;
        TextOptions.SetTextRenderingMode(visual, isEnabled
            ? TextRenderingMode.Antialias
            : TextRenderingMode.Unspecified);
        TextOptions.SetTextHintingMode(visual, isEnabled
            ? hintingMode
            : TextHintingMode.Unspecified);
        TextOptions.SetBaselinePixelAlignment(visual, isEnabled
            ? BaselinePixelAlignment.Aligned
            : BaselinePixelAlignment.Unspecified);
        RenderOptions.SetEdgeMode(visual, isEnabled
            ? EdgeMode.Antialias
            : EdgeMode.Unspecified);
    }
}
