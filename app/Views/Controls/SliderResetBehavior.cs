using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Parergon.App.Views.Controls;

/// <summary>Resets on the second press before the Slider or its Thumb can change the value.</summary>
public sealed class SliderResetBehavior : AvaloniaObject
{
    public static readonly AttachedProperty<ICommand?> CommandProperty =
        AvaloniaProperty.RegisterAttached<SliderResetBehavior, Slider, ICommand?>("Command");

    static SliderResetBehavior()
    {
        CommandProperty.Changed.AddClassHandler<Slider>((slider, _) =>
        {
            slider.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
            if (GetCommand(slider) is not null)
            {
                slider.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
            }
        });
    }

    public static ICommand? GetCommand(Slider slider) => slider.GetValue(CommandProperty);

    public static void SetCommand(Slider slider, ICommand? value) => slider.SetValue(CommandProperty, value);

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Slider { IsEffectivelyEnabled: true } slider
            || e.ClickCount != 2
            || !e.GetCurrentPoint(slider).Properties.IsLeftButtonPressed
            || GetCommand(slider) is not { } command
            || !command.CanExecute(null))
        {
            return;
        }

        e.Handled = true;
        command.Execute(null);
    }
}
