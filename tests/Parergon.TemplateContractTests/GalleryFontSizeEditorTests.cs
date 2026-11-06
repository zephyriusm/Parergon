using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryFontSizeEditorTests {
    [Fact]
    public Task Enter_submits_a_normalized_draft_through_the_default_two_way_binding() => AvaloniaTestRuntime.RunAsync(() => {
        using var host = new Host();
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
    public Task Losing_focus_commits_and_clamps_without_an_extra_commit_on_unchanged_focus() => AvaloniaTestRuntime.RunAsync(() => {
        using var host = new Host();
        host.Input.SetCurrentValue(TextBox.TextProperty, "100");
        Assert.Equal("11", host.Model.Text);
        host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
        Assert.Equal("48", host.Model.Text);
        Assert.Equal("48", host.Editor.DraftText);
        Assert.False(host.Editor.CommitEdit());
    });

    [Fact]
    public Task Invalid_submission_restores_the_accepted_value_and_escape_restores_the_latest_binding_value() => AvaloniaTestRuntime.RunAsync(() => {
        using var host = new Host();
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
    public Task Selecting_a_preset_commits_immediately_and_closes_the_existing_flyout() => AvaloniaTestRuntime.RunAsync(() => {
        using var host = new Host();
        var button = host.Editor.FindControl<Button>("FontSizePresetButton")!;
        var flyout = Assert.IsType<Flyout>(button.Flyout);
        var list = Assert.IsType<ListBox>(flyout.Content);
        Assert.Equal("FontSizePresetList", list.Name);
        Assert.Equal(GalleryFontSizeInputPolicy.Presets.Select(GalleryFontSizeInputPolicy.Format), list.Items.Cast<string>());
        flyout.ShowAt(button);
        Assert.True(flyout.IsOpen);
        Assert.Equal("11", host.Model.Text);
        list.SelectedItem = "10.5";
        Assert.Equal("10.5", host.Model.Text);
        Assert.Equal("10.5", host.Editor.DraftText);
        Assert.False(flyout.IsOpen);
    });

    [Fact]
    public Task Selecting_the_displayed_preset_still_raises_one_commit_after_the_two_way_binding() => AvaloniaTestRuntime.RunAsync(() => {
        using var host = new Host();
        host.Model.Text = "12";
        var commits = 0;
        host.Editor.ValueCommitted += (_, _) => {
            commits++;
            Assert.Equal("12", host.Editor.Text);
            Assert.Equal("12", host.Model.Text);
        };
        var button = host.Editor.FindControl<Button>("FontSizePresetButton")!;
        var flyout = Assert.IsType<Flyout>(button.Flyout);
        var list = Assert.IsType<ListBox>(flyout.Content);
        flyout.ShowAt(button);
        list.SelectedItem = "12";
        Assert.Equal(1, commits);
        Assert.False(flyout.IsOpen);
        host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
        Assert.Equal(1, commits);
    });

    [Fact]
    public Task Disabled_controls_do_not_submit_and_binding_changes_discard_old_drafts_and_presets() => AvaloniaTestRuntime.RunAsync(() => {
        using var host = new Host(dataContextBinding: true);
        host.Input.SetCurrentValue(TextBox.TextProperty, "25");
        host.Editor.IsEnabled = false;
        Assert.Equal("11", host.Editor.DraftText);
        Assert.False(host.Editor.CommitEdit());
        Assert.Equal("11", host.Model.Text);
        host.Editor.IsEnabled = true;
        host.Input.SetCurrentValue(TextBox.TextProperty, "18");
        var button = host.Editor.FindControl<Button>("FontSizePresetButton")!;
        var flyout = Assert.IsType<Flyout>(button.Flyout);
        var list = Assert.IsType<ListBox>(flyout.Content);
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
    public Task Compact_layout_keeps_five_input_characters_visible_beside_the_unit_and_arrow() => AvaloniaTestRuntime.RunAsync(() => {
        using var host = new Host();
        Assert.Equal(64d, host.Editor.Bounds.Width, 1);
        Assert.Equal(32d, host.Editor.Bounds.Height, 1);
        var sample = new TextBlock { Text = "12345", FontFamily = host.Input.FontFamily, FontSize = host.Input.FontSize,
            FontStyle = host.Input.FontStyle, FontWeight = host.Input.FontWeight };
        sample.Measure(Size.Infinity);
        Assert.True(sample.DesiredSize.Width <= host.Input.Bounds.Width - host.Input.Padding.Left - host.Input.Padding.Right,
            $"Five digits need {sample.DesiredSize.Width}px but the input has {host.Input.Bounds.Width}px including padding.");
        var button = host.Editor.FindControl<Button>("FontSizePresetButton")!;
        var origin = button.TranslatePoint(default, host.Editor)!.Value;
        Assert.True(origin.X >= 0 && origin.X + button.Bounds.Width <= host.Editor.Bounds.Width);
    });

    private static KeyEventArgs KeyEvent(Key key) => new() { RoutedEvent = InputElement.KeyDownEvent, Key = key };

    private sealed class PointValue : ViewModelBase {
        private string _text = "11";
        public string Text { get => _text; set => SetProperty(ref _text, value); }
    }

    private sealed class Host : IDisposable {
        private readonly Window _window;
        private readonly IDisposable _binding;
        public Host(bool dataContextBinding = false) {
            Editor = new GalleryFontSizeEditor { DataContext = Model };
            var binding = new Binding(nameof(PointValue.Text));
            if (!dataContextBinding) binding.Source = Model;
            _binding = Editor.Bind(GalleryFontSizeEditor.TextProperty, binding);
            _window = new Window { Width = 120, Height = 80, Content = new StackPanel { Children = { Editor, new Button { Content = "Other" } } } };
            _window.Measure(new Size(120, 80));
            _window.Arrange(new Rect(0, 0, 120, 80));
            _window.UpdateLayout();
            Input = Editor.FindControl<TextBox>("FontSizeInput")!;
        }
        public PointValue Model { get; } = new();
        public GalleryFontSizeEditor Editor { get; }
        public TextBox Input { get; }
        public void Dispose() {
            ((Flyout)Editor.FindControl<Button>("FontSizePresetButton")!.Flyout!).Hide();
            _window.Content = null;
            _binding.Dispose();
            _window.Close();
        }
    }
}
