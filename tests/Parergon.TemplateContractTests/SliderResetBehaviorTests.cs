using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Native;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Services;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class SliderResetBehaviorTests {
    [Fact]
    public Task Double_press_resets_before_child_controls_handle_the_pointer() => AvaloniaTestRuntime.RunAsync(() => {
        var child = new Border();
        var slider = new Slider {
            Value = 72d,
            Template = new FuncControlTemplate<Slider>((_, _) => child),
        };
        slider.ApplyTemplate();
        var childPresses = 0;
        child.AddHandler(InputElement.PointerPressedEvent, (_, _) => childPresses++);
        var resets = 0;
        SliderResetBehavior.SetCommand(slider, new RelayCommand(() => {
            resets++;
            slider.Value = 30d;
        }));

        child.RaiseEvent(Press(child, slider, 1));
        Assert.Equal(1, childPresses);
        var second = Press(child, slider, 2);
        child.RaiseEvent(second);

        Assert.True(second.Handled);
        Assert.Equal(1, childPresses);
        Assert.Equal(1, resets);
        Assert.Equal(30d, slider.Value);
    });

    [Fact]
    public Task Disabled_controls_right_clicks_and_removed_commands_do_not_reset() => AvaloniaTestRuntime.RunAsync(() => {
        var slider = new Slider();
        var resets = 0;
        var command = new RelayCommand(() => resets++);
        SliderResetBehavior.SetCommand(slider, command);
        slider.RaiseEvent(Press(slider, slider, 2, leftButton: false));
        slider.IsEnabled = false;
        slider.RaiseEvent(Press(slider, slider, 2));
        slider.IsEnabled = true;
        SliderResetBehavior.SetCommand(slider, new RelayCommand(() => resets++, () => false));
        slider.RaiseEvent(Press(slider, slider, 2));
        SliderResetBehavior.SetCommand(slider, null);
        slider.RaiseEvent(Press(slider, slider, 2));
        Assert.Equal(0, resets);

        SliderResetBehavior.SetCommand(slider, command);
        slider.RaiseEvent(Press(slider, slider, 2));
        Assert.Equal(1, resets);
    });

    [Fact]
    public Task Every_current_slider_resets_through_its_real_view_binding() => AvaloniaTestRuntime.RunAsync(() => {
        using var services = new ServiceCollection()
            .AddWatermarkApplication()
            .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
            .BuildServiceProvider();
        var loaded = services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "card_frame", "template.json"));
        var host = services.GetRequiredService<MainViewModel>();
        host.SetActiveTemplateEntry("slider-view", loaded.Template.Id, "Slider view", loaded.Template, loaded.Capabilities,
            new RuntimeTemplateOverrides {
                InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "bottom-info", LogoScalePercent = 42m }],
                InfoBarSize = new InfoBarSizeRuntimeOverride { InfoBarId = "bottom-info", Percent = 18m },
                SidebarWidth = new SidebarWidthRuntimeOverride { Percent = 6m },
                BackgroundModeOverride = BackgroundMode.Blurry,
                BackgroundBlurOverride = NormalizedIntensity.FromPercent(80m),
                BackgroundShadowOverride = NormalizedIntensity.FromPercent(70m),
            });
        host.IsOutputExpanded = true;
        host.OutputEditor.DestinationFolder = "C:\\Export";
        host.OutputEditor.FormatOptions.Single(option => option.Value == OutputFormatMode.Jpeg).SelectCommand.Execute(null);
        host.OutputEditor.JpegQuality = 60;
        var gallery = new GalleryView { DataContext = host };
        var window = new Window { Content = gallery };
        try {
            window.Measure(new Size(1280, 780));
            window.Arrange(new Rect(0, 0, 1280, 780));
            var sliders = window.GetVisualDescendants().OfType<Slider>().ToArray();
            Assert.Equal(6, sliders.Length);
            var baseline = services.GetRequiredService<EffectiveTemplateBuilder>().Build(loaded.Template);
            foreach (var slider in sliders) {
                var command = SliderResetBehavior.GetCommand(slider);
                Assert.NotNull(command);
                Assert.True(command.CanExecute(null));
                var press = Press(slider, slider, 2);
                slider.RaiseEvent(press);
                Assert.True(press.Handled);
            }

            Assert.Equal((double)baseline.Frame.Bottom.Percent,
                host.SpacingEditor.Editors.Single(editor => editor.PropertyKey is InfoBarSizeKey).Value);
            Assert.Equal((double)baseline.Frame.Top.Percent,
                host.SpacingEditor.Editors.Single(editor => editor.PropertyKey is SidebarWidthKey).Value);
            Assert.Equal((double)baseline.Background.Blur.Percent, host.BackgroundEditor.BlurEditor!.Value);
            Assert.Equal((double)baseline.Background.Shadow.Percent, host.BackgroundEditor.ShadowEditor!.Value);
            Assert.Equal(NativeRenderContract.DefaultJpegQuality, host.OutputEditor.JpegQuality);
            Assert.Equal(0d, host.LogoEditor.SizeEditor.Value);
            Assert.Equal("C:\\Export", host.OutputEditor.DestinationFolder);
            Assert.Equal(OutputFormatMode.Jpeg, host.OutputEditor.FormatMode);
            Assert.Equal(BackgroundMode.Blurry,
                Assert.Single(host.BackgroundEditor.ModeOptions, option => option.IsSelected).Value);
        }
        finally {
            gallery.DataContext = null;
            window.Close();
        }
    });

    private static PointerPressedEventArgs Press(Control source, Visual root, int clickCount, bool leftButton = true) =>
        new(source, new Pointer(0, PointerType.Mouse, true), root, default, 0,
            new PointerPointProperties(leftButton ? RawInputModifiers.LeftMouseButton : RawInputModifiers.RightMouseButton,
                leftButton ? PointerUpdateKind.LeftButtonPressed : PointerUpdateKind.RightButtonPressed),
            KeyModifiers.None, clickCount);
}
