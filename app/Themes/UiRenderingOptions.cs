using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Parergon.App.Themes;

/// <summary>Applies consistent text rendering to windows and their UI controls.</summary>
public sealed class UiRenderingOptions : AvaloniaObject
{
    private static readonly FontFeatureCollection TabularNumbersFeatures = FontFeatureCollection.Parse("tnum");

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<UiRenderingOptions, Visual, bool>("IsEnabled");

    public static readonly AttachedProperty<bool> UseNaturalTextProperty =
        AvaloniaProperty.RegisterAttached<UiRenderingOptions, Visual, bool>("UseNaturalText");

    public static readonly AttachedProperty<bool> UseTabularNumbersProperty =
        AvaloniaProperty.RegisterAttached<UiRenderingOptions, Control, bool>("UseTabularNumbers");

    static UiRenderingOptions()
    {
        IsEnabledProperty.Changed.AddClassHandler<Visual>((visual, _) => Apply(visual));
        UseNaturalTextProperty.Changed.AddClassHandler<Visual>((visual, _) => Apply(visual));
        UseTabularNumbersProperty.Changed.AddClassHandler<Control>((control, _) => ApplyTabularNumbers(control));
    }

    public static bool GetIsEnabled(Visual visual) => visual.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(Visual visual, bool isEnabled) =>
        visual.SetValue(IsEnabledProperty, isEnabled);

    public static bool GetUseNaturalText(Visual visual) => visual.GetValue(UseNaturalTextProperty);

    public static void SetUseNaturalText(Visual visual, bool useNaturalText) =>
        visual.SetValue(UseNaturalTextProperty, useNaturalText);

    public static bool GetUseTabularNumbers(Control control) => control.GetValue(UseTabularNumbersProperty);

    public static void SetUseTabularNumbers(Control control, bool useTabularNumbers) =>
        control.SetValue(UseTabularNumbersProperty, useTabularNumbers);

    private static void ApplyTabularNumbers(Control control)
    {
        TextElement.SetFontFeatures(control, GetUseTabularNumbers(control) ? TabularNumbersFeatures : null);
    }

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
