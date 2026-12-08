using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Controls;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ColorModeEditorTests
{
    [Fact]
    public Task Mode_switching_shows_or_hides_integrated_swatch_divider_and_hex_field() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new EditorHost();
            Assert.True(host.ModeLabel.IsVisible);
            Assert.Equal("Original colours", host.ModeLabel.Text);
            Assert.False(host.ColorPicker.IsVisible);
            Assert.False(host.HexRow.IsVisible);
            Assert.False(host.Divider.IsVisible);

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
            Assert.True(host.Divider.IsVisible);
            Assert.Equal("336699", host.HexInput.Text);

            // 切回非纯色模式时，重新隐藏色块、分隔线和 HEX 输入框并显示模式标签
            flyout.ShowAt(host.ModeButton);
            list.SelectedItem = host.Model.Options.Single(option => option.Value == "foreground");
            Assert.Equal("foreground", host.Model.SelectedOption.Value);
            Assert.True(host.ModeLabel.IsVisible);
            Assert.Equal("Follow the text colour", host.ModeLabel.Text);
            Assert.False(host.ColorPicker.IsVisible);
            Assert.False(host.HexRow.IsVisible);
            Assert.False(host.Divider.IsVisible);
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

    [Fact]
    public Task Adapts_custom_options_empty_color_automation_name_and_half_column_hex_display() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            IReadOnlyList<StudioPropertyOption> backgroundOptions =
            [
                new("none", "无"),
                new("custom_solid", "颜色"),
                new("blurred", "Defined in the template file"),
            ];
            using var host = new EditorHost(
                width: 129.5,
                options: backgroundOptions,
                initialColor: "",
                solidValue: "custom_solid",
                emptyColor: "#FFFFFFFF",
                modeAutomationName: "背景");

            Assert.Equal("背景", AutomationProperties.GetName(host.ModeButton));
            Assert.Equal("无", host.ModeLabel.Text);

            // 下拉弹层最小宽度跟随壳体宽度，但允许较长选项自然展开而不被写死宽度截断
            var flyout = Assert.IsType<Flyout>(host.ModeButton.Flyout);
            var list   = Assert.IsType<ListBox>(flyout.Content);
            flyout.ShowAt(host.ModeButton);
            Assert.True(double.IsNaN(list.Width));
            Assert.True(list.MinWidth >= 119);
            Assert.True(list.MaxWidth >= 240);

            list.SelectedItem = backgroundOptions[1];
            Assert.False(flyout.IsOpen);
            Assert.True(host.ColorPicker.IsVisible);
            Assert.True(host.HexRow.IsVisible);
            // ColorText 为空时显示 EmptyColor 兜底色 #FFFFFFFF
            Assert.Equal("#FFFFFFFF", host.ColorPicker.ColorText);
            Assert.Equal("FFFFFF", host.HexInput.Text);

            // 半栏 129.5px 宽度下以标准 13pt 字号显示六位宽大写 CCCCCC 仍不被裁切
            host.Model.ColorText = "#FFCCCCCC";
            host.Relayout();
            Assert.Equal("CCCCCC", host.HexInput.Text);
            var presenter = host.HexInput.GetVisualDescendants().OfType<TextPresenter>().First();
            var viewport  = presenter.GetVisualAncestors().OfType<ScrollContentPresenter>().First();
            Assert.Equal(13, presenter.FontSize, 0.1);
            Assert.True(presenter.Bounds.Width <= viewport.Bounds.Width,
                $"13pt HEX CCCCCC width {presenter.Bounds.Width} exceeded viewport {viewport.Bounds.Width}.");
        });

    [Fact]
    public Task Two_option_flyout_shrinks_to_content_height_without_blank_third_row() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            static FlyoutPresenter OpenFlyoutPresenter(EditorHost host)
            {
                var flyout = Assert.IsType<Flyout>(host.ModeButton.Flyout);
                var list   = Assert.IsType<ListBox>(flyout.Content);
                flyout.ShowAt(host.ModeButton);
                var presenter = Assert.Single(list.GetVisualAncestors().OfType<FlyoutPresenter>());
                if (TopLevel.GetTopLevel(presenter) is { } root)
                {
                    root.UpdateLayout();
                }

                presenter.UpdateLayout();
                return presenter;
            }

            IReadOnlyList<StudioPropertyOption> twoOptions =
            [
                new("none", "无"),
                new("solid", "颜色"),
            ];
            using var twoHost = new EditorHost(options: twoOptions);
            var twoPresenter  = OpenFlyoutPresenter(twoHost);
            Assert.Equal(0, twoPresenter.MinHeight, 0.1);
            Assert.InRange(twoPresenter.Bounds.Height, 62, 80);

            using var threeHost = new EditorHost();
            var threePresenter  = OpenFlyoutPresenter(threeHost);
            Assert.Equal(0, threePresenter.MinHeight, 0.1);
            Assert.InRange(threePresenter.Bounds.Height, 92, 110);
        });

    [Fact]
    public Task Mode_automation_name_overrides_default_resource_across_attach_and_culture_changes() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var localization = new LocalizationService("en-US", preferencePath: null);
            localization.Initialize();

            using var defaultHost = new EditorHost();
            Assert.Equal("Color", AutomationProperties.GetName(defaultHost.ModeButton));

            using var customHost = new EditorHost(modeAutomationName: "背景");
            Assert.Equal("背景", AutomationProperties.GetName(customHost.ModeButton));

            localization.SetCulture("zh-CN");
            Assert.Equal("颜色", AutomationProperties.GetName(defaultHost.ModeButton));
            Assert.Equal("背景", AutomationProperties.GetName(customHost.ModeButton));

            customHost.Editor.ModeAutomationName = null;
            Assert.Equal("颜色", AutomationProperties.GetName(customHost.ModeButton));

            localization.SetCulture("en-US");
            Assert.Equal("Color", AutomationProperties.GetName(defaultHost.ModeButton));
            Assert.Equal("Color", AutomationProperties.GetName(customHost.ModeButton));
        });

    private sealed class ModeModel : ViewModelBase
    {
        private StudioPropertyOption _selectedOption;
        private string               _colorText;

        public ModeModel(IReadOnlyList<StudioPropertyOption>? options = null, string initialColor = "#FF336699")
        {
            Options = options ??
            [
                new("none", "Original colours"),
                new("foreground", "Follow the text colour"),
                new("solid", "One colour"),
            ];
            _selectedOption = Options[0];
            _colorText      = initialColor;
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

        public EditorHost(
            double width = 160,
            IReadOnlyList<StudioPropertyOption>? options = null,
            string initialColor = "#FF336699",
            string solidValue = "solid",
            string emptyColor = "#FF000000",
            string? modeAutomationName = null)
        {
            Model = new ModeModel(options, initialColor);
            Editor = new ColorModeEditor
            {
                DataContext         = Model,
                Options             = Model.Options,
                SolidValue          = solidValue,
                EmptyColor          = emptyColor,
                ModeAutomationName  = modeAutomationName,
                Width               = width,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            };
            _selectedBinding = Editor.Bind(ColorModeEditor.SelectedOptionProperty,
                new Binding(nameof(ModeModel.SelectedOption)) { Source = Model });
            _colorBinding = Editor.Bind(ColorModeEditor.ColorTextProperty,
                new Binding(nameof(ModeModel.ColorText)) { Source = Model });
            _window = new Window { Width = 220, Height = 80, Content = new StackPanel { Children = { Editor } } };
            _window.Show();
            Relayout();

            Shell       = Editor.FindControl<Border>("ColorModeShell")!;
            ColorPicker = Editor.FindControl<BlockColorPicker>("ColorModePicker")!;
            ModeLabel   = Editor.FindControl<TextBlock>("ColorModeLabel")!;
            HexRow      = Editor.FindControl<Grid>("ColorModeHexRow")!;
            HexInput    = Editor.FindControl<TextBox>("ColorModeHexInput")!;
            Divider     = Editor.FindControl<Border>("ColorModeDivider")!;
            ModeButton  = Editor.FindControl<Button>("ColorModeButton")!;
        }

        public ModeModel Model
        {
            get;
        }

        public ColorModeEditor Editor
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

        public Border Divider
        {
            get;
        }

        public Button ModeButton
        {
            get;
        }

        public void Relayout()
        {
            _window.Measure(new Size(220, 80));
            _window.Arrange(new Rect(0, 0, 220, 80));
            _window.UpdateLayout();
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
