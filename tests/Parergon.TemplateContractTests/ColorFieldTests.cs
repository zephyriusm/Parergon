using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Parergon.App.Views;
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

    private static void Layout(Window window)
    {
        window.Measure(new Size(window.Width, window.Height));
        window.Arrange(new Rect(0, 0, window.Width, window.Height));
        window.UpdateLayout();
    }
}
