using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Controls;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>
/// The size box Studio and Gallery share. Most of these run it in points, the unit whose rules are kept
/// for the coming display setting; the du tests at the end cover what the application shows today.
/// </summary>
public sealed class FontSizeEditorTests
{
    [Fact]
    public Task Enter_submits_a_normalized_draft_through_the_default_two_way_binding() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host(FontSizeUnit.Pt);
            host.Input.SetCurrentValue(TextBox.TextProperty, "12.05");
            Assert.Equal("11", host.Editor.Text);
            Assert.Equal("11", host.Model.Text);
            var enter = KeyEvent(Key.Enter);
            host.Input.RaiseEvent(enter);
            Assert.True(enter.Handled);
            Assert.Equal("12.1", host.Editor.Text);
            Assert.Equal("12.1", host.Editor.DraftText);
            Assert.Equal("12.1", host.Model.Text);
        });

    [Fact]
    public Task Losing_focus_commits_and_clamps_without_an_extra_commit_on_unchanged_focus() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host(FontSizeUnit.Pt);
            host.Input.SetCurrentValue(TextBox.TextProperty, "100");
            Assert.Equal("11", host.Model.Text);
            host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal("48", host.Model.Text);
            Assert.Equal("48", host.Editor.DraftText);
            Assert.False(host.Editor.CommitEdit());
        });

    [Fact]
    public Task Invalid_submission_restores_the_accepted_value_and_escape_restores_the_latest_binding_value() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host(FontSizeUnit.Pt);
            host.Input.SetCurrentValue(TextBox.TextProperty, "not a number");
            Assert.Equal("not a number", host.Editor.DraftText);
            Assert.False(host.Editor.CommitEdit());
            Assert.Equal("11", host.Model.Text);
            Assert.Equal("11", host.Editor.DraftText);

            host.Input.SetCurrentValue(TextBox.TextProperty, "17.");
            host.Model.Text = "22";
            Assert.Equal("17.", host.Editor.DraftText);
            var escape = KeyEvent(Key.Escape);
            host.Input.RaiseEvent(escape);
            Assert.True(escape.Handled);
            Assert.Equal("22", host.Editor.Text);
            Assert.Equal("22", host.Editor.DraftText);
            Assert.Equal("22", host.Model.Text);
        });

    [Fact]
    public Task Selecting_a_preset_commits_immediately_and_closes_the_existing_flyout() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host   = new Host(FontSizeUnit.Pt);
            var       button = host.Editor.FindControl<Button>("FontSizePresetButton")!;
            var       flyout = Assert.IsType<Flyout>(button.Flyout);
            var       list   = Assert.IsType<ListBox>(flyout.Content);
            Assert.Equal("FontSizePresetList", list.Name);
            Assert.Equal(GalleryFontSizeInputPolicy.Presets.Select(GalleryFontSizeInputPolicy.Format),
                list.Items.Cast<string>());
            flyout.ShowAt(button);
            Assert.True(flyout.IsOpen);
            Assert.Equal("11", host.Model.Text);
            list.SelectedItem = "10.5";
            Assert.Equal("10.5", host.Model.Text);
            Assert.Equal("10.5", host.Editor.DraftText);
            Assert.False(flyout.IsOpen);
        });

    [Fact]
    public Task Selecting_the_displayed_preset_still_raises_one_commit_after_the_two_way_binding() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host(FontSizeUnit.Pt);
            host.Model.Text = "12";
            var commits = 0;
            host.Editor.ValueCommitted += (_, _) =>
            {
                commits++;
                Assert.Equal("12", host.Editor.Text);
                Assert.Equal("12", host.Model.Text);
            };
            var button = host.Editor.FindControl<Button>("FontSizePresetButton")!;
            var flyout = Assert.IsType<Flyout>(button.Flyout);
            var list   = Assert.IsType<ListBox>(flyout.Content);
            flyout.ShowAt(button);
            list.SelectedItem = "12";
            Assert.Equal(1, commits);
            Assert.False(flyout.IsOpen);
            host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal(1, commits);
        });

    [Fact]
    public Task Disabled_controls_do_not_submit_and_binding_changes_discard_old_drafts_and_presets() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host(FontSizeUnit.Pt, dataContextBinding: true);
            host.Input.SetCurrentValue(TextBox.TextProperty, "25");
            host.Editor.IsEnabled = false;
            Assert.Equal("11", host.Editor.DraftText);
            Assert.False(host.Editor.CommitEdit());
            Assert.Equal("11", host.Model.Text);
            host.Editor.IsEnabled = true;
            host.Input.SetCurrentValue(TextBox.TextProperty, "18");
            var button = host.Editor.FindControl<Button>("FontSizePresetButton")!;
            var flyout = Assert.IsType<Flyout>(button.Flyout);
            var list   = Assert.IsType<ListBox>(flyout.Content);
            flyout.ShowAt(button);
            var replacement = new PointValue { Text = "24" };
            host.Editor.DataContext = replacement;
            Assert.False(flyout.IsOpen);
            host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            list.SelectedItem = "36";
            Assert.Equal("11", host.Model.Text);
            Assert.Equal("24", replacement.Text);
            Assert.Equal("24", host.Editor.DraftText);
        });

    [Fact]
    public Task Compact_layout_keeps_the_longest_size_visible_beside_the_unit_and_arrow() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host(FontSizeUnit.Pt, width: 72);
            Assert.Equal(72d, host.Editor.Bounds.Width, 1);
            Assert.Equal(32d, host.Editor.Bounds.Height, 1);
            var sample = new TextBlock
            {
                Text       = "48.5",
                FontFamily = host.Input.FontFamily,
                FontSize   = host.Input.FontSize,
                FontStyle  = host.Input.FontStyle,
                FontWeight = host.Input.FontWeight
            };
            sample.Measure(Size.Infinity);
            Assert.True(
                sample.DesiredSize.Width <=
                host.Input.Bounds.Width - host.Input.Padding.Left - host.Input.Padding.Right,
                $"The longest size needs {sample.DesiredSize.Width}px but the input has {host.Input.Bounds.Width}px including padding.");
            var button = host.Editor.FindControl<Button>("FontSizePresetButton")!;
            var origin = button.TranslatePoint(default, host.Editor)!.Value;
            Assert.True(origin.X >= 0 && origin.X + button.Bounds.Width <= host.Editor.Bounds.Width);
        });

    [Theory]
    [InlineData("16", "16")]
    [InlineData("16.4", "16")]
    [InlineData("16.5", "17")]
    [InlineData("16.49999", "16")]
    [InlineData("0.2", "1")]
    [InlineData("-3", "1")]
    [InlineData("5000", "999")]
    [InlineData("1e1", "10")]
    public Task A_size_in_du_is_a_whole_number_and_a_decimal_is_rounded_to_the_nearest(string typed, string accepted) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host();
            Assert.Equal(FontSizeUnit.Du, host.Editor.Unit);
            host.Editor.DraftText = typed;
            Assert.True(host.Editor.CommitEdit());
            Assert.Equal(accepted, host.Model.Text);
            Assert.Equal(accepted, host.Editor.DraftText);
        });

    [Fact]
    public Task The_box_shows_its_value_at_the_left_with_the_unit_and_lists_whole_du_sizes() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host(width: 110);
            Assert.Equal(Avalonia.Layout.HorizontalAlignment.Left, host.Input.HorizontalContentAlignment);
            var unit   = host.Editor.FindControl<TextBlock>("FontSizeUnitLabel")!;
            var button = host.Editor.FindControl<Button>("FontSizePresetButton")!;
            Assert.Equal("du", unit.Text);

            // Value, unit, arrow, left to right; the value starts at the left edge of the box.
            double Left(Control control) => control.TranslatePoint(default, host.Editor)!.Value.X;
            Assert.True(Left(host.Input) < 4 && Left(host.Input) < Left(unit) && Left(unit) < Left(button));
            var list    = Assert.IsType<ListBox>(Assert.IsType<Flyout>(button.Flyout).Content);
            var presets = list.Items.Cast<string>().ToArray();
            Assert.Equal(
                DuFontSizeInputPolicy.Presets.Select(value =>
                    value.ToString(System.Globalization.CultureInfo.InvariantCulture)), presets);
            Assert.All(presets, preset => Assert.True(int.TryParse(preset, out _)));
            ((Flyout)button.Flyout!).ShowAt(button);
            list.SelectedItem = "24";
            Assert.Equal("24", host.Model.Text);

            // The unit follows the property: the same box shows points with the points list.
            host.Editor.Unit = FontSizeUnit.Pt;
            Assert.Equal("pt", unit.Text);
            Assert.Equal(FontSizeDisplay.Presets(FontSizeUnit.Pt), list.Items.Cast<string>());
            Assert.Contains("10.5", list.Items.Cast<string>());
        });

    [Fact]
    public Task The_value_can_be_typed_directly_without_double_clicking() => AvaloniaTestRuntime.RunAsync(() =>
    {
        using var host = new Host();
        Assert.False(host.Input.IsReadOnly);
        Assert.True(host.Input.Focusable);
        host.Input.SetCurrentValue(TextBox.TextProperty, "20.6");
        var enter = KeyEvent(Key.Enter);
        host.Input.RaiseEvent(enter);
        Assert.True(enter.Handled);
        Assert.Equal("21", host.Model.Text);
        Assert.False(host.Input.IsReadOnly);

        // Escape puts the value back while keeping the input directly editable.
        host.Input.SetCurrentValue(TextBox.TextProperty, "30");
        host.Input.RaiseEvent(KeyEvent(Key.Escape));
        Assert.Equal(("21", "21", false), (host.Model.Text, host.Editor.DraftText, host.Input.IsReadOnly));

        // Leaving the box submits what was typed.
        host.Input.SetCurrentValue(TextBox.TextProperty, "18");
        host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
        Assert.Equal(("18", false), (host.Model.Text, host.Input.IsReadOnly));
    });

    [Fact]
    public Task Keyboard_down_opens_presets_and_preset_escape_cancels_draft_and_hides_flyout() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host   = new Host(FontSizeUnit.Pt);
            var       shell  = host.Editor.FindControl<Border>("FontSizeShell")!;
            var       button = host.Editor.FindControl<Button>("FontSizePresetButton")!;
            var       flyout = Assert.IsType<Flyout>(button.Flyout);
            var       list   = Assert.IsType<ListBox>(flyout.Content);

            // 在输入框按方向下键可展开预设列表
            var down = KeyEvent(Key.Down);
            host.Input.RaiseEvent(down);
            Assert.True(down.Handled);
            Assert.True(flyout.IsOpen);

            // 非法提交置 invalid 类，再次编辑文本即清除错误提示
            host.Input.SetCurrentValue(TextBox.TextProperty, "invalid");
            Assert.False(host.Editor.CommitEdit());
            Assert.Contains("invalid", shell.Classes);
            host.Input.SetCurrentValue(TextBox.TextProperty, "29");
            Assert.DoesNotContain("invalid", shell.Classes);

            // 在预设列表中按 Escape 会取消当前草稿并收起弹层
            var escape = KeyEvent(Key.Escape);
            list.RaiseEvent(escape);
            Assert.True(escape.Handled);
            Assert.False(flyout.IsOpen);
            Assert.Equal("11", host.Editor.DraftText);
            Assert.Equal("11", host.Model.Text);
            Assert.DoesNotContain("invalid", shell.Classes);
        });

    private static KeyEventArgs KeyEvent(Key key) => new() { RoutedEvent = InputElement.KeyDownEvent, Key = key };

    private sealed class PointValue : ViewModelBase
    {
        private string _text = "11";

        public string Text
        {
            get => _text;
            set => SetProperty(ref _text, value);
        }
    }

    private sealed class Host : IDisposable
    {
        private readonly Window      _window;
        private readonly IDisposable _binding;

        public Host(FontSizeUnit unit = FontSizeUnit.Du, bool dataContextBinding = false, double width = double.NaN)
        {
            Editor = new FontSizeEditor
            {
                DataContext         = Model,
                Unit                = unit,
                Width               = width,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left
            };
            var binding = new Binding(nameof(PointValue.Text));
            if (!dataContextBinding)
            {
                binding.Source = Model;
            }

            _binding = Editor.Bind(FontSizeEditor.TextProperty, binding);
            _window = new Window
            {
                Width   = 120,
                Height  = 80,
                Content = new StackPanel { Children = { Editor, new Button { Content = "Other" } } }
            };
            _window.Measure(new Size(120, 80));
            _window.Arrange(new Rect(0, 0, 120, 80));
            _window.UpdateLayout();
            Input = Editor.FindControl<TextBox>("FontSizeInput")!;
        }

        public PointValue Model
        {
            get;
        } = new();

        public FontSizeEditor Editor
        {
            get;
        }

        public TextBox Input
        {
            get;
        }

        public void Dispose()
        {
            ((Flyout)Editor.FindControl<Button>("FontSizePresetButton")!.Flyout!).Hide();
            _window.Content = null;
            _binding.Dispose();
            _window.Close();
        }
    }
}
