using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels;
using Parergon.App.Views;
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
            var swatch = host.Swatches.Single(button => Equals(button.Tag, "#FFF47373"));
            Assert.Equal("#F47373", AutomationProperties.GetName(swatch));
            Click(swatch);
            Assert.True(host.Editor.ColorFlyout.IsOpen);
            Assert.Equal("#FFF47373", host.Editor.ColorText);
            Assert.Equal("#FFF47373", host.Model.ColorText);
            Assert.Equal("#F47373", host.Editor.DraftText);
            Assert.Contains("selected", swatch.Classes);
            Assert.Single(host.Swatches, button => button.Classes.Contains("selected"));
        });

    [Theory]
    [InlineData("#abc", "#FFAABBCC", "#AABBCC")]
    [InlineData("#123456", "#FF123456", "#123456")]
    [InlineData("#aBcDeF", "#FFABCDEF", "#ABCDEF")]
    [InlineData("#80112233", "#80112233", "#80112233")]
    public Task Valid_hex_publishes_live_as_argb_and_formats_only_when_the_draft_is_committed(string text,
        string expected, string formatted) => AvaloniaTestRuntime.RunAsync(() =>
    {
        using var host = new Host();
        host.Open();
        host.Editor.DraftText = text;
        Assert.Equal(text, host.Editor.DraftText);
        Assert.Equal(expected, host.Model.ColorText);
        Assert.False(host.Editor.HasDraftError);
        Assert.True(host.Editor.ColorFlyout.IsOpen);
        host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
        Assert.Equal(formatted, host.Editor.DraftText);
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
            Assert.Equal(host.Localization.Get("ColorPicker_InvalidHex"), ToolTip.GetTip(host.Input));
            host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal("#111111", host.Editor.DraftText);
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
            Assert.Equal("#80445566", host.Editor.DraftText);
            Assert.Equal(Color.FromArgb(128, 68, 85, 102), host.Editor.PreviewColor);
            Assert.False(host.Editor.HasDraftError);
            Assert.True(host.Editor.ColorFlyout.IsOpen);

            host.Model.ColorText = "#abc";
            var writes = host.Model.Writes;
            Assert.Equal("#AABBCC", host.Editor.DraftText);
            host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal("#abc", host.Model.ColorText);
            Assert.Equal(writes, host.Model.Writes);
            Assert.False(host.Editor.CommitDraft());
        });

    [Fact]
    public Task Alpha_uses_checkerboard_previews_and_text_contrast_accounts_for_transparency() =>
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

            var preview = Part<Border>(host.Panel, "ColorPreviewFill");
            var label   = Part<TextBlock>(host.Panel, "ColorPreviewLabel");
            Assert.IsType<DrawingBrush>(Assert.IsType<Border>(preview.Parent).Background);
            host.Model.ColorText = "#FF000000";
            Assert.Equal(Colors.White, Assert.IsAssignableFrom<ISolidColorBrush>(label.Foreground).Color);
            host.Model.ColorText = "#00000000";
            Assert.Equal(Colors.Black, Assert.IsAssignableFrom<ISolidColorBrush>(label.Foreground).Color);
            Assert.Equal(0, host.Editor.PreviewColor.A);
            Assert.Contains("selected", host.Swatches.Single(button => Equals(button.Tag, "#00000000")).Classes);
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
            Assert.Equal("#111111", host.Editor.DraftText);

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
            Assert.Equal("#778899", host.Editor.DraftText);
            Assert.False(host.Editor.HasDraftError);
            Click(oldSwatch);
            host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal("#FF111111", host.Model.ColorText);
            Assert.Equal("#FF778899", replacement.ColorText);
        });

    [Theory]
    [InlineData("en-US", "Automatic", "Automatic contrast")]
    [InlineData("zh-CN", "自动", "自动对比色")]
    public Task AllowsAutoContrast_replaces_555555_with_leading_diagonal_auto_swatch_keeps_transparent_and_switches_state(
        string culture, string expectedLabel, string expectedTooltip) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host(culture: culture);
            Assert.Equal(12, host.Swatches.Length);
            Assert.Contains(host.Swatches, button => Equals(button.Tag, "#FF555555"));
            Assert.Contains(host.Swatches, button => Equals(button.Tag, "#00000000"));
            Assert.DoesNotContain(host.Swatches, button => button.Name == "ColorSwatchAuto");

            host.Editor.AllowsAutoContrast = true;
            host.Open();

            // 开启自动对比色后仍保持 12 格（6×2）：首位为“自动”色块，移除 #555555，保留透明色块。
            Assert.Equal(12, host.Swatches.Length);
            Assert.Equal("ColorSwatchAuto", host.Swatches[0].Name);
            Assert.Equal(string.Empty, host.Swatches[0].Tag);
            Assert.DoesNotContain(host.Swatches, button => Equals(button.Tag, "#FF555555"));
            Assert.Contains(host.Swatches, button => Equals(button.Tag, "#00000000"));
            Assert.Equal(expectedTooltip, ToolTip.GetTip(host.Swatches[0]));
            Assert.Equal(expectedTooltip, AutomationProperties.GetName(host.Swatches[0]));

            var autoSwatch = host.Swatches[0];
            Click(autoSwatch);
            Assert.True(host.Editor.ColorFlyout.IsOpen);
            Assert.Equal(string.Empty, host.Model.ColorText);
            Assert.True(host.Editor.IsAutoContrast);
            Assert.Equal(string.Empty, host.Editor.DraftText);
            Assert.False(host.Editor.HasDraftError);
            Assert.Contains("selected", autoSwatch.Classes);
            Assert.Single(host.Swatches, button => button.Classes.Contains("selected"));
            Assert.Equal(expectedLabel, host.Input.PlaceholderText);

            var trigger = Part<Border>(host.Button, "ColorTriggerFill");
            var preview = Part<Border>(host.Panel, "ColorPreviewFill");
            var badge   = Part<Border>(host.Panel, "ColorPreviewBadge");
            var label   = Part<TextBlock>(host.Panel, "ColorPreviewLabel");
            Assert.IsType<DrawingBrush>(trigger.Background);
            Assert.IsType<DrawingBrush>(preview.Background);
            Assert.Contains("auto-contrast", badge.Classes);
            Assert.Equal(expectedLabel, label.Text);
            Assert.Equal(expectedTooltip, ToolTip.GetTip(host.Button));

            // 校验 45° 对角分裂渲染结果：左上角为亮色（白色），右下角为暗色（黑色）。
            var autoBox = Assert.IsType<Border>(autoSwatch.Content);
            autoBox.Measure(new Size(20, 20));
            autoBox.Arrange(new Rect(0, 0, 20, 20));
            using (var swatchBitmap = new RenderTargetBitmap(new PixelSize(20, 20)))
            {
                swatchBitmap.Render(autoBox);
                var (topLeftLuma, bottomRightLuma) = CornerLuminances(swatchBitmap);
                Assert.True(topLeftLuma > 200, $"Expected bright top-left pixel, got {topLeftLuma}");
                Assert.True(bottomRightLuma < 50, $"Expected dark bottom-right pixel, got {bottomRightLuma}");
            }

            // 切换到透明色块后正常退出自动对比色状态。
            var transparent = host.Swatches.Single(button => Equals(button.Tag, "#00000000"));
            Click(transparent);
            Assert.Equal("#00000000", host.Model.ColorText);
            Assert.False(host.Editor.IsAutoContrast);
            Assert.DoesNotContain("auto-contrast", badge.Classes);
            Assert.Equal("#RRGGBB", host.Input.PlaceholderText);

            // 允许用户在浮层框清空文本并回车/失焦提交回退到自动对比色，同时继续拦截非法非空色值。
            var red = host.Swatches.Single(button => Equals(button.Tag, "#FFF47373"));
            Click(red);
            Assert.Equal("#FFF47373", host.Model.ColorText);

            host.Editor.DraftText = "";
            Assert.Equal("#FFF47373", host.Model.ColorText);
            Assert.False(host.Editor.HasDraftError);
            Assert.True(host.Editor.CommitDraft());
            Assert.Equal(string.Empty, host.Model.ColorText);
            Assert.True(host.Editor.IsAutoContrast);

            host.Editor.DraftText = "#12";
            Assert.True(host.Editor.HasDraftError);
            Assert.Equal(string.Empty, host.Model.ColorText);
            Assert.False(host.Editor.CommitDraft());
            Assert.Equal(string.Empty, host.Editor.DraftText);
        });

    private static (double TopLeft, double BottomRight) CornerLuminances(Bitmap bitmap)
    {
        var stride = bitmap.PixelSize.Width * 4;
        var pixels = new byte[stride * bitmap.PixelSize.Height];
        var pin    = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height),
                pin.AddrOfPinnedObject(), pixels.Length, stride);
            double Luma(int x, int y)
            {
                var offset = y * stride + x * 4;
                return 0.2126 * pixels[offset + 2] + 0.7152 * pixels[offset + 1] + 0.0722 * pixels[offset];
            }

            return (Luma(3, 3), Luma(bitmap.PixelSize.Width - 4, bitmap.PixelSize.Height - 4));
        }
        finally
        {
            pin.Free();
        }
    }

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

        public TextBox Input  => Editor.HexInput;
        public Button  Button => Editor.FindControl<Button>("ColorPickerButton")!;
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
