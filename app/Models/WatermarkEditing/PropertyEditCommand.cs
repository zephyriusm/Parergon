using Parergon.App.Models.Templates.Capabilities;

namespace Parergon.App.Models.WatermarkEditing;

/// <summary>
/// A domain-only request to change one typed Watermark property. It contains
/// no UI, template, preview, or Native state.
/// </summary>
public sealed record PropertyEditCommand
{
    public PropertyEditCommand(
        WatermarkPropertyKey propertyKey,
        WatermarkPropertyValue value)
        : this(propertyKey, value, null)
    {
    }

    public PropertyEditCommand(
        WatermarkPropertyKey propertyKey,
        WatermarkPropertyValue value,
        WatermarkPropertyTarget? target)
    {
        ArgumentNullException.ThrowIfNull(propertyKey);
        ArgumentNullException.ThrowIfNull(value);
        ValidateValueType(propertyKey, value);
        PropertyKey = propertyKey;
        Value = value;
        Target = target;
    }

    public WatermarkPropertyKey PropertyKey { get; }

    public WatermarkPropertyValue Value { get; }

    public WatermarkPropertyTarget? Target { get; }

    private static void ValidateValueType(
        WatermarkPropertyKey propertyKey,
        WatermarkPropertyValue value)
    {
        var isValid = propertyKey switch
        {
            PhotoCornersKey => value is PhotoCornersValue,
            OverlayPositionKey => value is OverlayPositionValue,
            InfoBarPositionKey => value is InfoBarPositionValue,
            BackgroundModeKey => value is BackgroundModeValue,
            InfoBarSizeKey or SidebarWidthKey or LogoSizeKey => value is PercentageValue or SliderDefaultValue,
            LogoSourceKey => value is LogoSourceValue,
            LogoConnectorTextKey => value is LogoConnectorTextValue,
            FramePercentKey => value is PercentageValue,
            FrameColorKey => value is ColorValue,
            BackgroundBlurKey or BackgroundShadowKey => value is NormalizedIntensityValue or SliderDefaultValue,
            ContentSourceKey => value is ContentTextValue,
            ContentEnabledKey => value is BoolValue,
            ContentDefaultSeparatorKey => value is ContentDefaultSeparatorValue,
            TypographyFontKey => value is FontIdValue,
            TypographyFontSizeKey => value is FontSizePtValue,
            TextColorKey => value is ColorValue or ColorDefaultValue,
            _ => false,
        };

        if (!isValid)
        {
            throw new ArgumentException(
                $"Value type '{value.GetType().Name}' is not valid for property '{propertyKey.CanonicalName}'.",
                nameof(value));
        }
    }
}
