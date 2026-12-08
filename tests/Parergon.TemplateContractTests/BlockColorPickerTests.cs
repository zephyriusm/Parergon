using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Controls;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class BlockColorPickerTests
{
    [Fact]
    public Task A_real_flyout_selects_accessible_presets_through_the_default_two_way_binding_and_stays_open() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host();
            host.Open();
            Assert.Equal("ColorPickerPanel", host.Panel.Name);
            Assert.Equal(220, host.Panel.Width);
            Assert.Equal(12, host.Swatches.Length);
            Assert.Contains(host.Swatches, button => Equals(button.Tag, "#FFFFFFFF"));
            Assert.Contains(host.Swatches, button => Equals(button.Tag, "#FFF6F5F1"));
            Assert.Contains(host.Swatches, button => Equals(button.Tag, "#FF18181B"));
            Assert.Contains(host.Swatches, button => Equals(button.Tag, "#FFC83E37"));
            Assert.Contains(host.Swatches, button => Equals(button.Tag, "#00000000"));
            Assert.All(host.Swatches, button =>
            {
                var checker = Assert.IsType<Border>(button.Content);
                var fill    = Assert.IsType<Border>(checker.Child);
                Assert.Equal(new Thickness(1), fill.BorderThickness);
            });

            var swatch = host.Swatches.Single(button => Equals(button.Tag, "#FFC83E37"));
            Assert.Equal("#C83E37", AutomationProperties.GetName(swatch));
            Click(swatch);
            Assert.True(host.Editor.ColorFlyout.IsOpen);
            Assert.Equal("#FFC83E37", host.Editor.ColorText);
            Assert.Equal("#FFC83E37", host.Model.ColorText);
            Assert.Equal("C83E37", host.Editor.DraftText);
            Assert.Equal("100", host.Editor.AlphaInput.Text);
            Assert.Contains("selected", swatch.Classes);
            Assert.Single(host.Swatches, button => button.Classes.Contains("selected"));
        });

    [Theory]
    [InlineData("#abc", "#FFAABBCC", "AABBCC", "100")]
    [InlineData("#123456", "#FF123456", "123456", "100")]
    [InlineData("aBcDeF", "#FFABCDEF", "ABCDEF", "100")]
    [InlineData("#80112233", "#80112233", "112233", "50")]
    public Task Valid_hex_publishes_live_as_argb_and_formats_only_when_the_draft_is_committed(string text,
        string expected, string formattedHex, string formattedAlpha) => AvaloniaTestRuntime.RunAsync(() =>
    {
        using var host = new Host();
        host.Open();
        host.Editor.DraftText = text;
        Assert.Equal(text, host.Editor.DraftText);
        Assert.Equal(expected, host.Model.ColorText);
        Assert.False(host.Editor.HasDraftError);
        Assert.True(host.Editor.ColorFlyout.IsOpen);
        host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
        Assert.Equal(formattedHex, host.Editor.DraftText);
        Assert.Equal(formattedAlpha, host.Editor.AlphaInput.Text);
        Assert.Equal(expected, host.Model.ColorText);
    });

    [Theory]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("#1")]
    [InlineData("#12")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("#1234567")]
    [InlineData("#1122334455")]
    [InlineData("rgb(1,2,3)")]
    public Task Partial_or_invalid_hex_never_publishes_and_failed_blur_restores_with_error_feedback(string text) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host();
            host.Open();
            host.Editor.DraftText = text;
            Assert.Equal(text, host.Editor.DraftText);
            Assert.Equal("#FF111111", host.Model.ColorText);
            Assert.True(host.Editor.HasDraftError);
            Assert.Contains("invalid", host.Input.Classes);
            Assert.Contains("invalid", host.InputWell.Classes);
            Assert.Equal(host.Localization.Get("ColorPicker_InvalidHex"), ToolTip.GetTip(host.Input));
            host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal("111111", host.Editor.DraftText);
            Assert.Equal("#FF111111", host.Model.ColorText);
            Assert.True(host.Editor.HasDraftError);
        });

    [Theory]
    [InlineData("en-US")]
    [InlineData("zh-CN")]
    public Task The_open_popup_resolves_the_same_localized_error_resource_as_the_application(string culture) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host(culture: culture);
            host.Open();
            host.Editor.DraftText = "#12";
            Assert.True(host.Editor.HasDraftError);
            var hint = host.Localization.Get("ColorPicker_InvalidHex");
            Assert.NotEqual("ColorPicker_InvalidHex", hint);
            Assert.Equal(hint, ToolTip.GetTip(host.Input));
        });

    [Fact]
    public Task
        External_reset_and_undo_replace_old_drafts_and_opening_or_blurring_does_not_rewrite_external_short_hex() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host();
            host.Open();
            host.Editor.DraftText = "#12";
            Assert.True(host.Editor.HasDraftError);
            host.Model.ColorText = "#80445566";
            Assert.Equal("445566", host.Editor.DraftText);
            Assert.Equal("50", host.Editor.AlphaInput.Text);
            Assert.Equal(Color.FromArgb(128, 68, 85, 102), host.Editor.PreviewColor);
            Assert.False(host.Editor.HasDraftError);
            Assert.True(host.Editor.ColorFlyout.IsOpen);

            host.Model.ColorText = "#abc";
            var writes = host.Model.Writes;
            Assert.Equal("AABBCC", host.Editor.DraftText);
            Assert.Equal("100", host.Editor.AlphaInput.Text);
            host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal("#abc", host.Model.ColorText);
            Assert.Equal(writes, host.Model.Writes);
            Assert.False(host.Editor.CommitDraft());
        });

    [Fact]
    public Task Alpha_uses_checkerboard_previews_alpha_badge_percent_input_and_perceptual_contrast() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host();
            host.Editor.PresetColors = ["#fff", "#80000000", "invalid", "#00000000"];
            host.Open();
            Assert.Equal(3, host.Swatches.Length);
            var alpha   = host.Swatches.Single(button => Equals(button.Tag, "#80000000"));
            var checker = Assert.IsType<Border>(alpha.Content);
            Assert.IsType<DrawingBrush>(checker.Background);
            Assert.Equal(128,
                Assert.IsAssignableFrom<ISolidColorBrush>(Assert.IsType<Border>(checker.Child).Background).Color.A);
            Click(alpha);
            Assert.Equal("#80000000", host.Model.ColorText);
            Assert.Equal(128, host.Editor.PreviewColor.A);
            Assert.True(host.Editor.ColorFlyout.IsOpen);

            var preview    = Part<Border>(host.Panel, "ColorPreviewFill");
            var label      = Part<TextBlock>(host.Panel, "ColorPreviewLabel");
            var alphaBadge = Part<Border>(host.Panel, "ColorPreviewAlphaBadge");
            var alphaLabel = Part<TextBlock>(host.Panel, "ColorPreviewAlphaLabel");
            Assert.IsType<DrawingBrush>(Assert.IsType<Border>(preview.Parent).Background);
            Assert.Equal("#000000", label.Text);
            Assert.True(alphaBadge.IsVisible);
            Assert.Equal("50%", alphaLabel.Text);

            host.Model.ColorText = "#FF000000";
            Assert.Equal(Color.Parse("#FFF8FAFC"), Assert.IsAssignableFrom<ISolidColorBrush>(label.Foreground).Color);
            Assert.False(alphaBadge.IsVisible);

            host.Model.ColorText = "#00000000";
            Assert.Equal(Color.Parse("#FF18181B"), Assert.IsAssignableFrom<ISolidColorBrush>(label.Foreground).Color);
            Assert.Equal(0, host.Editor.PreviewColor.A);
            Assert.True(alphaBadge.IsVisible);
            Assert.Equal("0%", alphaLabel.Text);
            Assert.Contains("selected", host.Swatches.Single(button => Equals(button.Tag, "#00000000")).Classes);

            // 右槽透明度百分比支持直接输入 0-100，并拦截越界或非数字输入。
            host.Model.ColorText = "#FF3B6E8C";
            host.Editor.AlphaInput.SetCurrentValue(TextBox.TextProperty, "50");
            Assert.Equal("#803B6E8C", host.Model.ColorText);
            Assert.True(alphaBadge.IsVisible);
            Assert.Equal("50%", alphaLabel.Text);

            host.Editor.AlphaInput.SetCurrentValue(TextBox.TextProperty, "0");
            Assert.True(host.Editor.CommitAlphaDraft());
            Assert.Equal("#003B6E8C", host.Model.ColorText);

            host.Editor.AlphaInput.SetCurrentValue(TextBox.TextProperty, "150");
            Assert.True(host.Editor.HasDraftError);
            Assert.Contains("invalid", host.InputWell.Classes);
            Assert.Equal("#003B6E8C", host.Model.ColorText);
            Assert.False(host.Editor.CommitAlphaDraft());
            Assert.Equal("0", host.Editor.AlphaInput.Text);
        });

    [Fact]
    public Task Disabled_or_readonly_controls_close_popups_and_stale_swatch_events_cannot_write() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host();
            host.Open();
            var swatch = host.Swatches.First();
            host.Editor.DraftText = "#12";
            host.Editor.IsEnabled = false;
            Assert.False(host.Editor.ColorFlyout.IsOpen);
            Click(swatch);
            host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal("#FF111111", host.Model.ColorText);
            Assert.Equal("111111", host.Editor.DraftText);

            host.Editor.IsEnabled = true;
            host.Open();
            host.Editor.IsReadOnly = true;
            Assert.False(host.Editor.ColorFlyout.IsOpen);
            Assert.False(host.Button.IsEffectivelyEnabled);
            Click(swatch);
            Assert.Equal("#FF111111", host.Model.ColorText);

            host.Editor.IsReadOnly = false;
            host.Open();
            host.Container.IsEnabled = false;
            Assert.False(host.Editor.ColorFlyout.IsOpen);
            Click(swatch);
            Assert.Equal("#FF111111", host.Model.ColorText);
        });

    [Fact]
    public Task Rebinding_to_another_object_closes_the_old_popup_and_discards_its_draft() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host(dataContextBinding: true);
            host.Open();
            var oldSwatch = host.Swatches.First();
            host.Editor.DraftText = "#12";
            var replacement = new ColorValue { ColorText = "#FF778899" };
            host.Editor.DataContext = replacement;
            Assert.False(host.Editor.ColorFlyout.IsOpen);
            Assert.Equal("778899", host.Editor.DraftText);
            Assert.False(host.Editor.HasDraftError);
            Click(oldSwatch);
            host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal("#FF111111", host.Model.ColorText);
            Assert.Equal("#FF778899", replacement.ColorText);
        });

    [Theory]
    [InlineData("en-US", "Automatic contrast", "Matches background contrast")]
    [InlineData("zh-CN", "自动对比色", "随背景自动黑白反色")]
    public Task AllowsAutoContrast_shows_dedicated_mode_row_dual_preview_and_keeps_full_12_presets(
        string culture, string expectedAutoLabel, string expectedHint) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host(culture: culture);
            var autoButton = Part<Button>(host.Panel, "ColorAutoContrastButton");
            Assert.False(autoButton.IsVisible);
            Assert.Equal(12, host.Swatches.Length);
            Assert.Contains(host.Swatches, button => Equals(button.Tag, "#FF3F3F46"));
            Assert.Contains(host.Swatches, button => Equals(button.Tag, "#00000000"));

            host.Editor.AllowsAutoContrast = true;
            host.Open();

            // 开启自动对比色后通过独立模式行切换，下方保留完整 12 色预设（含暖纸白 #F6F5F1 与透明色块）。
            Assert.True(autoButton.IsVisible);
            Assert.Equal(12, host.Swatches.Length);
            Assert.Contains(host.Swatches, button => Equals(button.Tag, "#FFF6F5F1"));
            Assert.Contains(host.Swatches, button => Equals(button.Tag, "#00000000"));
            Assert.Equal(expectedAutoLabel, ToolTip.GetTip(autoButton));
            Assert.Equal(expectedAutoLabel, AutomationProperties.GetName(autoButton));

            Click(autoButton);
            Assert.True(host.Editor.ColorFlyout.IsOpen);
            Assert.Equal(string.Empty, host.Model.ColorText);
            Assert.True(host.Editor.IsAutoContrast);
            Assert.Equal(string.Empty, host.Editor.DraftText);
            Assert.Equal(string.Empty, host.Editor.AlphaInput.Text);
            Assert.False(host.Editor.HasDraftError);
            Assert.Contains("selected", autoButton.Classes);
            Assert.DoesNotContain(host.Swatches, button => button.Classes.Contains("selected"));
            Assert.Equal("RRGGBB", host.Input.PlaceholderText);

            var triggerFill     = Part<Border>(host.Button, "ColorTriggerFill");
            var triggerAutoIcon = Part<Border>(host.Button, "ColorTriggerAutoIcon");
            var previewFill     = Part<Border>(host.Panel, "ColorPreviewFill");
            var autoPreview     = Part<Grid>(host.Panel, "ColorAutoPreview");
            var autoHint        = Part<TextBlock>(host.Panel, "ColorAutoPreviewHint");
            var autoRowLabel    = Part<TextBlock>(host.Panel, "ColorAutoContrastLabel");
            var autoRowCheck    = Part<PathIcon>(host.Panel, "ColorAutoContrastCheck");
            Assert.False(triggerFill.IsVisible);
            Assert.True(triggerAutoIcon.IsVisible);
            Assert.False(previewFill.IsVisible);
            Assert.True(autoPreview.IsVisible);
            Assert.Equal(expectedAutoLabel, autoRowLabel.Text);
            Assert.True(autoRowCheck.IsVisible);
            Assert.Equal(expectedHint, autoHint.Text);
            Assert.Equal(expectedAutoLabel, ToolTip.GetTip(host.Button));

            // 切换到透明色块后正常退出自动对比色状态，预览与触发器恢复纯色/透明展示。
            var transparent = host.Swatches.Single(button => Equals(button.Tag, "#00000000"));
            Click(transparent);
            Assert.Equal("#00000000", host.Model.ColorText);
            Assert.False(host.Editor.IsAutoContrast);
            Assert.DoesNotContain("selected", autoButton.Classes);
            Assert.False(autoRowCheck.IsVisible);
            Assert.True(triggerFill.IsVisible);
            Assert.False(triggerAutoIcon.IsVisible);
            Assert.True(previewFill.IsVisible);
            Assert.False(autoPreview.IsVisible);
            Assert.Equal("RRGGBB", host.Input.PlaceholderText);

            // 允许用户在浮层框清空文本并回车/失焦提交回退到自动对比色，同时继续拦截非法非空色值。
            var accent = host.Swatches.Single(button => Equals(button.Tag, "#FFC83E37"));
            Click(accent);
            Assert.Equal("#FFC83E37", host.Model.ColorText);

            host.Editor.DraftText = "";
            Assert.Equal("#FFC83E37", host.Model.ColorText);
            Assert.False(host.Editor.HasDraftError);
            Assert.True(host.Editor.CommitDraft());
            Assert.Equal(string.Empty, host.Model.ColorText);
            Assert.True(host.Editor.IsAutoContrast);
            Assert.True(autoRowCheck.IsVisible);

            host.Editor.DraftText = "#12";
            Assert.True(host.Editor.HasDraftError);
            Assert.Equal(string.Empty, host.Model.ColorText);
            Assert.False(host.Editor.CommitDraft());
            Assert.Equal(string.Empty, host.Editor.DraftText);
        });

    private static T Part<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().Single(control => control.Name == name);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private sealed class ColorValue : ViewModelBase
    {
        private string _colorText = "#FF111111";

        public int Writes
        {
            get;
            private set;
        }

        public string ColorText
        {
            get => _colorText;
            set
            {
                Writes++;
                SetProperty(ref _colorText, value);
            }
        }
    }

    private sealed class Host : IDisposable
    {
        private readonly Window      _window;
        private readonly IDisposable _binding;

        public Host(bool dataContextBinding = false, string culture = LocalizationService.EnglishCultureName)
        {
            Localization = new LocalizationService(culture, preferencePath: null);
            Localization.Initialize();
            Editor = new BlockColorPicker { DataContext = Model };
            var binding = new Binding(nameof(ColorValue.ColorText));
            if (!dataContextBinding)
            {
                binding.Source = Model;
            }

            _binding  = Editor.Bind(BlockColorPicker.ColorTextProperty, binding);
            Container = new StackPanel { Children = { Editor, new Button { Content = "Other" } } };
            _window   = new Window { Width        = 360, Height = 300, Content = Container };
            _window.Measure(new Size(360, 300));
            _window.Arrange(new Rect(0, 0, 360, 300));
            _window.UpdateLayout();
        }

        public ColorValue Model
        {
            get;
        } = new();

        public ILocalizationService Localization
        {
            get;
        }

        public BlockColorPicker Editor
        {
            get;
        }

        public StackPanel Container
        {
            get;
        }

        public TextBox Input     => Editor.HexInput;
        public Border  InputWell => Part<Border>(Panel, "ColorInputWell");
        public Button  Button    => Editor.FindControl<Button>("ColorPickerButton")!;
        public Border  Panel  => (Border)Editor.ColorFlyout.Content!;

        public Button[] Swatches => Panel.GetLogicalDescendants().OfType<Button>()
            .Where(button => button.Classes.Contains("block-color-swatch")).ToArray();

        public void Open()
        {
            Editor.ColorFlyout.ShowAt(Button);
            Assert.True(Editor.ColorFlyout.IsOpen);
        }

        public void Dispose()
        {
            Editor.ColorFlyout.Hide();
            _window.Content = null;
            _binding.Dispose();
            _window.Close();
        }
    }
}
