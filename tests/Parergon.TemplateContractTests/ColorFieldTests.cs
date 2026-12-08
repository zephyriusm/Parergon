using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Parergon.App.Views.Controls;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class ColorFieldTests
{
    [Fact]
    public Task IsCompact_toggles_compact_classes_hash_visibility_and_frame_width() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var field = new ColorField
            {
                ColorText           = "#FF336699",
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var host = new Grid
            {
                Width    = 160,
                Children = { field },
            };
            var window = new Window
            {
                Width         = 240,
                Height        = 120,
                ShowInTaskbar = false,
                Content       = host,
            };

            try
            {
                window.Show();
                Layout(window);

                var hash = field.FindControl<TextBlock>("ColorFieldHash")!;
                Assert.Same(field.FindControl<BlockColorPicker>("ColorFieldPicker"), field.ColorPicker);
                Assert.Same(field.FindControl<Border>("ColorFieldFrame"), field.Frame);
                Assert.False(field.IsCompact);
                Assert.DoesNotContain("compact", field.Classes);
                Assert.DoesNotContain("compact", field.Frame.Classes);
                Assert.True(field.HexInput.IsVisible);
                Assert.True(hash.IsVisible);
                Assert.True(field.Frame.Bounds.Width > 80);

                field.IsCompact = true;
                Layout(window);

                Assert.True(field.IsCompact);
                Assert.Contains("compact", field.Classes);
                Assert.Contains("compact", field.Frame.Classes);
                Assert.False(field.HexInput.IsVisible);
                Assert.False(hash.IsVisible);
                Assert.Equal(30d, field.Frame.Bounds.Width, 0.5);

                field.IsCompact = false;
                Layout(window);

                Assert.False(field.IsCompact);
                Assert.DoesNotContain("compact", field.Classes);
                Assert.DoesNotContain("compact", field.Frame.Classes);
                Assert.True(field.HexInput.IsVisible);
                Assert.True(hash.IsVisible);
                Assert.True(field.Frame.Bounds.Width > 80);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Valid_and_invalid_hex_commit_and_empty_color_hides_hash() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var field = new ColorField
            {
                ColorText = "#FF112233",
            };
            var window = new Window
            {
                Width         = 240,
                Height        = 120,
                ShowInTaskbar = false,
                Content       = field,
            };

            try
            {
                window.Show();
                Layout(window);

                var hash = field.FindControl<TextBlock>("ColorFieldHash")!;
                Assert.True(hash.IsVisible);
                Assert.Equal("112233", field.HexInput.Text);

                field.HexInput.Text = "f80";
                Assert.True(field.CommitHex());
                Assert.Equal("#FFFF8800", field.ColorText);
                Assert.Equal("FF8800", field.HexInput.Text);
                Assert.DoesNotContain("invalid", field.Frame.Classes);

                field.HexInput.Text = "#80112233";
                Assert.True(field.CommitHex());
                Assert.Equal("#80112233", field.ColorText);
                Assert.Equal("80112233", field.HexInput.Text);
                Assert.DoesNotContain("invalid", field.Frame.Classes);

                field.HexInput.Text = "not-a-color";
                Assert.False(field.CommitHex());
                Assert.Equal("#80112233", field.ColorText);
                Assert.Equal("80112233", field.HexInput.Text);
                Assert.Contains("invalid", field.Frame.Classes);

                field.ColorText = "";
                Layout(window);
                Assert.False(hash.IsVisible);
                Assert.Equal(string.Empty, field.HexInput.Text);
                Assert.DoesNotContain("invalid", field.Frame.Classes);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task AllowsAutoContrast_keeps_auto_picker_state_allows_clearing_hex_and_works_in_compact_mode() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var field = new ColorField
            {
                AllowsAutoContrast = true,
                EmptyColor         = "#FFA6A6A6",
                ColorText          = "",
            };
            var window = new Window
            {
                Width         = 240,
                Height        = 120,
                ShowInTaskbar = false,
                Content       = field,
            };

            try
            {
                window.Show();
                Layout(window);

                var hash = field.FindControl<TextBlock>("ColorFieldHash")!;
                Assert.True(field.ColorPicker.AllowsAutoContrast);
                Assert.Equal(string.Empty, field.ColorPicker.ColorText);
                Assert.True(field.ColorPicker.IsAutoContrast);
                Assert.False(hash.IsVisible);
                Assert.Equal(string.Empty, field.HexInput.Text);

                // 手动键入合法色值进入固定色，仅键入 "#" 仍拦截提示错误，清空回车则切回自动对比色。
                field.HexInput.Text = "2255AA";
                Assert.True(field.CommitHex());
                Assert.Equal("#FF2255AA", field.ColorText);
                Assert.False(field.ColorPicker.IsAutoContrast);
                Assert.True(hash.IsVisible);

                field.HexInput.Text = "#";
                Assert.False(field.CommitHex());
                Assert.Equal("#FF2255AA", field.ColorText);
                Assert.Contains("invalid", field.Frame.Classes);

                field.HexInput.Text = "";
                Assert.True(field.CommitHex());
                Assert.Equal(string.Empty, field.ColorText);
                Assert.True(field.ColorPicker.IsAutoContrast);
                Assert.False(hash.IsVisible);
                Assert.DoesNotContain("invalid", field.Frame.Classes);

                // 紧凑模式下点击独立“自动对比色”按钮同样能将 ColorField 切回自动对比色。
                field.IsCompact = true;
                field.ColorText = "#FF2255AA";
                Layout(window);
                Assert.False(field.ColorPicker.IsAutoContrast);

                field.ColorPicker.ColorFlyout.ShowAt(field.ColorPicker.FindControl<Button>("ColorPickerButton")!);
                try
                {
                    var panel = (Border)field.ColorPicker.ColorFlyout.Content!;
                    var autoButton = panel.GetLogicalDescendants().OfType<Button>()
                        .Single(button => button.Name == "ColorAutoContrastButton");
                    autoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(string.Empty, field.ColorText);
                    Assert.True(field.ColorPicker.IsAutoContrast);
                }
                finally
                {
                    field.ColorPicker.ColorFlyout.Hide();
                }

                // 未开启 AllowsAutoContrast 时清空输入框仍视为非法色值。
                var strict = new ColorField
                {
                    AllowsAutoContrast = false,
                    ColorText          = "#FF2255AA",
                };
                window.Content = strict;
                Layout(window);
                strict.HexInput.Text = "";
                Assert.False(strict.CommitHex());
                Assert.Equal("#FF2255AA", strict.ColorText);
                Assert.Contains("invalid", strict.Frame.Classes);
            }
            finally
            {
                window.Close();
            }
        });

    private static void Layout(Window window)
    {
        window.Measure(new Size(window.Width, window.Height));
        window.Arrange(new Rect(0, 0, window.Width, window.Height));
        window.UpdateLayout();
    }
}
