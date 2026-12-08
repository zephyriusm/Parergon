using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Controls;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>
/// <see cref="LogoSizeEditor"/> 的 Avalonia Headless 交互与样式契约特征测试。
/// </summary>
public sealed class LogoSizeEditorTests
{
    [Fact]
    public Task Unbound_defaults_use_auto_token_for_LogoSizeEditor_and_empty_for_FontSizeEditor() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var logoEditor = new LogoSizeEditor();
            var fontEditor = new FontSizeEditor();

            Assert.Equal(LogoSizePolicy.AutoToken, logoEditor.Text);
            Assert.Equal("Auto", logoEditor.DraftText);
            Assert.False(logoEditor.FindControl<TextBlock>("LogoSizeUnitLabel")!.IsVisible);

            Assert.Equal(string.Empty, fontEditor.Text);
            Assert.Equal(string.Empty, fontEditor.DraftText);
        });

    [Fact]
    public Task Keyboard_down_opens_presets_invalid_marks_shell_and_escape_restores_latest_value() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host   = new Host();
            var       shell  = host.Editor.FindControl<Border>("LogoSizeShell")!;
            var       button = host.Editor.FindControl<Button>("LogoSizePresetButton")!;
            var       flyout = Assert.IsType<Flyout>(button.Flyout);
            var       list   = Assert.IsType<ListBox>(flyout.Content);

            // 1. 在输入框按方向下键展开预设列表。
            var down = KeyEvent(Key.Down);
            host.Input.RaiseEvent(down);
            Assert.True(down.Handled);
            Assert.True(flyout.IsOpen);

            // 2. 输入非法草稿并提交，触发 invalid 样式类；再次输入立即清除。
            host.Input.SetCurrentValue(TextBox.TextProperty, "not-a-size");
            Assert.False(host.Editor.CommitEdit());
            Assert.Contains("invalid", shell.Classes);
            Assert.Equal(LogoSizePolicy.AutoToken, host.Model.Text);
            Assert.Equal("Auto", host.Editor.DraftText);

            host.Input.SetCurrentValue(TextBox.TextProperty, "42");
            Assert.DoesNotContain("invalid", shell.Classes);

            // 3. 在输入框修改草稿期间，底层绑定更新为 64；按 Escape 应恢复到最新绑定值 64 并隐藏弹层。
            host.Model.Text = "64";
            var inputEscape = KeyEvent(Key.Escape);
            host.Input.RaiseEvent(inputEscape);
            Assert.True(inputEscape.Handled);
            Assert.False(flyout.IsOpen);
            Assert.Equal("64", host.Editor.Text);
            Assert.Equal("64", host.Editor.DraftText);
            Assert.True(host.UnitLabel.IsVisible);

            // 4. 在预设列表中按 Escape 会取消当前草稿、清除 invalid 并关闭弹层。
            flyout.ShowAt(button);
            Assert.True(flyout.IsOpen);
            host.Input.SetCurrentValue(TextBox.TextProperty, "bad");
            Assert.False(host.Editor.CommitEdit());
            Assert.Contains("invalid", shell.Classes);
            host.Input.SetCurrentValue(TextBox.TextProperty, "96");

            var listEscape = KeyEvent(Key.Escape);
            list.RaiseEvent(listEscape);
            Assert.True(listEscape.Handled);
            Assert.False(flyout.IsOpen);
            Assert.Equal("64", host.Editor.DraftText);
            Assert.Equal("64", host.Model.Text);
            Assert.DoesNotContain("invalid", shell.Classes);
        });

    [Theory]
    [InlineData("AUTO")]
    [InlineData("自动")]
    public Task Typing_auto_keywords_normalizes_to_token_hides_unit_and_raises_ValueCommitted_once(string keyword) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new Host();
            host.Model.Text = "72";
            Assert.True(host.UnitLabel.IsVisible);

            var commits = 0;
            host.Editor.ValueCommitted += (_, _) => commits++;

            host.Input.SetCurrentValue(TextBox.TextProperty, keyword);
            var enter = KeyEvent(Key.Enter);
            host.Input.RaiseEvent(enter);

            Assert.True(enter.Handled);
            Assert.Equal(LogoSizePolicy.AutoToken, host.Model.Text);
            Assert.Equal("Auto", host.Editor.DraftText);
            Assert.False(host.UnitLabel.IsVisible);
            Assert.Equal(1, commits);
        });

    [Fact]
    public Task Style_setter_for_TextProperty_and_bubbling_ValueCommittedEvent_work_on_LogoSizeEditor() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var editor = new LogoSizeEditor();
            var container = new StackPanel
            {
                Styles =
                {
                    new Style(selector => selector.OfType<LogoSizeEditor>())
                    {
                        Setters = { new Setter(LogoSizeEditor.TextProperty, "48") },
                    },
                },
                Children = { editor },
            };

            object? observedSource = null;
            var     bubbleCount    = 0;
            container.AddHandler(LogoSizeEditor.ValueCommittedEvent, (_, args) =>
            {
                bubbleCount++;
                observedSource = args.Source;
            });

            var window = new Window { Width = 200, Height = 80, Content = container };
            try
            {
                window.Measure(new Size(200, 80));
                window.Arrange(new Rect(0, 0, 200, 80));
                window.UpdateLayout();

                Assert.Equal("48", editor.Text);
                Assert.Equal("48", editor.DraftText);
                Assert.True(editor.FindControl<TextBlock>("LogoSizeUnitLabel")!.IsVisible);

                var input = editor.FindControl<TextBox>("LogoSizeInput")!;
                input.SetCurrentValue(TextBox.TextProperty, "80");
                input.RaiseEvent(KeyEvent(Key.Enter));

                Assert.Equal("80", editor.Text);
                Assert.Equal(1, bubbleCount);
                Assert.Same(editor, observedSource);
            }
            finally
            {
                ((Flyout)editor.FindControl<Button>("LogoSizePresetButton")!.Flyout!).Hide();
                window.Content = null;
                window.Close();
            }
        });

    [Fact]
    public Task PresetDropdownEditorBase_Style_setter_and_ValueCommittedEvent_work_uniformly_across_subclasses() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var unboundLogo = new LogoSizeEditor();
            var unboundFont = new FontSizeEditor();
            Assert.Equal(LogoSizePolicy.AutoToken, unboundLogo.Text);
            Assert.Equal(string.Empty, unboundFont.Text);

            var styledFont = new FontSizeEditor { Unit = FontSizeUnit.Du };
            var styledLogo = new LogoSizeEditor();
            var host = new StackPanel
            {
                Styles =
                {
                    new Style(selector => selector.Is<PresetDropdownEditorBase>())
                    {
                        Setters = { new Setter(PresetDropdownEditorBase.TextProperty, "36") },
                    },
                },
                Children = { styledFont, styledLogo },
            };

            var observedSources = new List<object?>();
            host.AddHandler(PresetDropdownEditorBase.ValueCommittedEvent, (_, args) =>
                observedSources.Add(args.Source));

            var window = new Window { Width = 240, Height = 120, Content = host };
            try
            {
                window.Measure(new Size(240, 120));
                window.Arrange(new Rect(0, 0, 240, 120));
                window.UpdateLayout();

                Assert.Equal("36", styledFont.Text);
                Assert.Equal("36", styledFont.DraftText);
                Assert.Equal("36", styledLogo.Text);
                Assert.Equal("36", styledLogo.DraftText);

                var fontInput = styledFont.FindControl<TextBox>("FontSizeInput")!;
                fontInput.SetCurrentValue(TextBox.TextProperty, "40");
                fontInput.RaiseEvent(KeyEvent(Key.Enter));

                var logoInput = styledLogo.FindControl<TextBox>("LogoSizeInput")!;
                logoInput.SetCurrentValue(TextBox.TextProperty, "72");
                logoInput.RaiseEvent(KeyEvent(Key.Enter));

                Assert.Equal("40", styledFont.Text);
                Assert.Equal("72", styledLogo.Text);
                Assert.Equal(2, observedSources.Count);
                Assert.Same(styledFont, observedSources[0]);
                Assert.Same(styledLogo, observedSources[1]);
            }
            finally
            {
                ((Flyout)styledFont.FindControl<Button>("FontSizePresetButton")!.Flyout!).Hide();
                ((Flyout)styledLogo.FindControl<Button>("LogoSizePresetButton")!.Flyout!).Hide();
                window.Content = null;
                window.Close();
            }
        });

    private static KeyEventArgs KeyEvent(Key key) => new() { RoutedEvent = InputElement.KeyDownEvent, Key = key };

    private sealed class SizeModel : ViewModelBase
    {
        private string _text = LogoSizePolicy.AutoToken;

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

        public Host()
        {
            Editor = new LogoSizeEditor
            {
                DataContext = Model, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left
            };
            _binding = Editor.Bind(
                LogoSizeEditor.TextProperty,
                new Binding(nameof(SizeModel.Text)) { Source = Model });
            _window = new Window { Width = 180, Height = 80, Content = new StackPanel { Children = { Editor } } };
            _window.Measure(new Size(180, 80));
            _window.Arrange(new Rect(0, 0, 180, 80));
            _window.UpdateLayout();
            Input     = Editor.FindControl<TextBox>("LogoSizeInput")!;
            UnitLabel = Editor.FindControl<TextBlock>("LogoSizeUnitLabel")!;
        }

        public SizeModel Model
        {
            get;
        } = new();

        public LogoSizeEditor Editor
        {
            get;
        }

        public TextBox Input
        {
            get;
        }

        public TextBlock UnitLabel
        {
            get;
        }

        public void Dispose()
        {
            ((Flyout)Editor.FindControl<Button>("LogoSizePresetButton")!.Flyout!).Hide();
            _window.Content = null;
            _binding.Dispose();
            _window.Close();
        }
    }
}
