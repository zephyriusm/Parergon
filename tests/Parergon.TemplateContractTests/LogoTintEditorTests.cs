using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LogoTintEditorTests
{
    [Fact]
    public Task Mode_switching_shows_or_hides_integrated_swatch_and_hex_field() => AvaloniaTestRuntime.RunAsync(() =>
    {
        using var host = new EditorHost();
        Assert.True(host.ModeLabel.IsVisible);
        Assert.Equal("Original colours", host.ModeLabel.Text);
        Assert.False(host.ColorPicker.IsVisible);
        Assert.False(host.HexRow.IsVisible);

        var flyout = Assert.IsType<Flyout>(host.ModeButton.Flyout);
        var list   = Assert.IsType<ListBox>(flyout.Content);
        flyout.ShowAt(host.ModeButton);
        Assert.True(flyout.IsOpen);
        list.SelectedItem = host.Model.Options.Single(option => option.Value == "solid");

        Assert.False(flyout.IsOpen);
        Assert.Equal("solid", host.Model.SelectedOption.Value);
        Assert.False(host.ModeLabel.IsVisible);
        Assert.True(host.ColorPicker.IsVisible);
        Assert.True(host.HexRow.IsVisible);
        Assert.Equal("336699", host.HexInput.Text);

        // 切回非单色模式时，重新隐藏色块和 HEX 输入框并显示模式标签
        flyout.ShowAt(host.ModeButton);
        list.SelectedItem = host.Model.Options.Single(option => option.Value == "foreground");
        Assert.Equal("foreground", host.Model.SelectedOption.Value);
        Assert.True(host.ModeLabel.IsVisible);
        Assert.Equal("Follow the text colour", host.ModeLabel.Text);
        Assert.False(host.ColorPicker.IsVisible);
        Assert.False(host.HexRow.IsVisible);
    });

    [Fact]
    public Task Direct_hex_editing_and_inline_color_picker_sync_bidirectionally_and_validate() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new EditorHost();
            host.Model.SelectedOption = host.Model.Options.Single(option => option.Value == "solid");

            // 支持直接键入 6 位/3 位/8 位十六进制并规范化
            host.HexInput.SetCurrentValue(TextBox.TextProperty, "123456");
            var enter = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter };
            host.HexInput.RaiseEvent(enter);
            Assert.True(enter.Handled);
            Assert.Equal("#FF123456", host.Model.ColorText);
            Assert.Equal("123456", host.HexInput.Text);
            Assert.Equal("#FF123456", host.ColorPicker.ColorText);

            host.HexInput.SetCurrentValue(TextBox.TextProperty, "abc");
            host.HexInput.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal("#FFAABBCC", host.Model.ColorText);
            Assert.Equal("AABBCC", host.HexInput.Text);

            host.HexInput.SetCurrentValue(TextBox.TextProperty, "#80112233");
            host.HexInput.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal("#80112233", host.Model.ColorText);
            Assert.Equal("80112233", host.HexInput.Text);

            // Esc 撤销当前输入草稿并恢复原值
            host.HexInput.SetCurrentValue(TextBox.TextProperty, "FFFFFF");
            var escape = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape };
            host.HexInput.RaiseEvent(escape);
            Assert.True(escape.Handled);
            Assert.Equal("#80112233", host.Model.ColorText);
            Assert.Equal("80112233", host.HexInput.Text);

            // 非法字符串不修改底层颜色，并标红提示
            host.HexInput.SetCurrentValue(TextBox.TextProperty, "ZZZZZZ");
            Assert.False(host.Editor.CommitHex());
            Assert.Equal("#80112233", host.Model.ColorText);
            Assert.Equal("80112233", host.HexInput.Text);
            Assert.Contains("invalid", host.Shell.Classes);

            // 通过内嵌色块选择器修改颜色，反向同步输入框与绑定属性
            host.ColorPicker.ColorFlyout.ShowAt(host.ColorPicker.FindControl<Button>("ColorPickerButton")!);
            host.ColorPicker.HexInput.SetCurrentValue(TextBox.TextProperty, "#FF445566");
            Assert.Equal("#FF445566", host.Model.ColorText);
            Assert.Equal("445566", host.HexInput.Text);
            Assert.DoesNotContain("invalid", host.Shell.Classes);
        });

    private sealed class TintModel : ViewModelBase
    {
        private StudioPropertyOption _selectedOption;
        private string               _colorText = "#FF336699";

        public TintModel()
        {
            Options =
            [
                new("none", "Original colours"),
                new("foreground", "Follow the text colour"),
                new("solid", "One colour"),
            ];
            _selectedOption = Options[0];
        }

        public IReadOnlyList<StudioPropertyOption> Options
        {
            get;
        }

        public StudioPropertyOption SelectedOption
        {
            get => _selectedOption;
            set => SetProperty(ref _selectedOption, value);
        }

        public string ColorText
        {
            get => _colorText;
            set => SetProperty(ref _colorText, value);
        }
    }

    private sealed class EditorHost : IDisposable
    {
        private readonly Window      _window;
        private readonly IDisposable _selectedBinding;
        private readonly IDisposable _colorBinding;

        public EditorHost()
        {
            Editor = new LogoTintEditor
            {
                DataContext         = Model,
                Options             = Model.Options,
                Width               = 160,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            };
            _selectedBinding = Editor.Bind(LogoTintEditor.SelectedOptionProperty,
                new Binding(nameof(TintModel.SelectedOption)) { Source = Model });
            _colorBinding = Editor.Bind(LogoTintEditor.ColorTextProperty,
                new Binding(nameof(TintModel.ColorText)) { Source = Model });
            _window = new Window { Width = 200, Height = 80, Content = new StackPanel { Children = { Editor } } };
            _window.Measure(new Size(200, 80));
            _window.Arrange(new Rect(0, 0, 200, 80));
            _window.UpdateLayout();

            Shell       = Editor.FindControl<Border>("LogoTintShell")!;
            ColorPicker = Editor.FindControl<BlockColorPicker>("LogoTintColorPicker")!;
            ModeLabel   = Editor.FindControl<TextBlock>("LogoTintModeLabel")!;
            HexRow      = Editor.FindControl<Grid>("LogoTintHexRow")!;
            HexInput    = Editor.FindControl<TextBox>("LogoTintHexInput")!;
            ModeButton  = Editor.FindControl<Button>("LogoTintModeButton")!;
        }

        public TintModel Model
        {
            get;
        } = new();

        public LogoTintEditor Editor
        {
            get;
        }

        public Border Shell
        {
            get;
        }

        public BlockColorPicker ColorPicker
        {
            get;
        }

        public TextBlock ModeLabel
        {
            get;
        }

        public Grid HexRow
        {
            get;
        }

        public TextBox HexInput
        {
            get;
        }

        public Button ModeButton
        {
            get;
        }

        public void Dispose()
        {
            ((Flyout)ModeButton.Flyout!).Hide();
            ColorPicker.ColorFlyout.Hide();
            _window.Content = null;
            _selectedBinding.Dispose();
            _colorBinding.Dispose();
            _window.Close();
        }
    }
}
