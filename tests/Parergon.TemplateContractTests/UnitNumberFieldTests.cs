using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Controls;
using Parergon.App.Views.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class UnitNumberFieldTests
{
    [Theory]
    [InlineData(UnitNumberNormalizationMode.WholeDu, true, "12.5", true, "13")]
    [InlineData(UnitNumberNormalizationMode.WholeDu, true, "0.4", true, "0")]
    [InlineData(UnitNumberNormalizationMode.WholeDu, true, "-0.4", false, "10")]
    [InlineData(UnitNumberNormalizationMode.WholeDu, true, "-1", false, "10")]
    [InlineData(UnitNumberNormalizationMode.WholeDu, false, "0", false, "10")]
    [InlineData(UnitNumberNormalizationMode.WholeDu, false, "0.6", true, "1")]
    [InlineData(UnitNumberNormalizationMode.StrokeDu, true, "1.56", true, "1.6")]
    [InlineData(UnitNumberNormalizationMode.StrokeDu, true, "0", true, "0")]
    [InlineData(UnitNumberNormalizationMode.StrokeDu, false, "0.04", false, "10")]
    [InlineData(UnitNumberNormalizationMode.StrokeDu, false, "0.06", true, "0.1")]
    [InlineData(UnitNumberNormalizationMode.Percentage, true, "0", true, "0")]
    [InlineData(UnitNumberNormalizationMode.Percentage, true, "45.678", true, "45.68")]
    [InlineData(UnitNumberNormalizationMode.Percentage, true, "100", true, "100")]
    [InlineData(UnitNumberNormalizationMode.Percentage, true, "-1", false, "10")]
    [InlineData(UnitNumberNormalizationMode.Percentage, true, "100.1", false, "10")]
    [InlineData(UnitNumberNormalizationMode.None, true, "  abc  ", true, "  abc  ")]
    public Task Normalization_modes_validate_and_format_expected_values(
        UnitNumberNormalizationMode mode,
        bool allowZero,
        string typed,
        bool expectedAccepted,
        string expectedValue) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new FieldHost("10", mode: mode, allowZero: allowZero);
            host.Field.ValueInput.SetCurrentValue(TextBox.TextProperty, typed);

            Assert.Equal(expectedAccepted, host.Field.CommitEdit());
            Assert.Equal(expectedValue, host.Model.Text);
            Assert.Equal(expectedValue, host.Field.ValueInput.Text);
            Assert.Equal(!expectedAccepted, host.Field.Shell.Classes.Contains("invalid"));
        });

    [Fact]
    public Task AllowEmpty_placeholder_unit_visibility_and_automation_name_behave_consistently() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var requiredHost = new FieldHost("12", mode: UnitNumberNormalizationMode.WholeDu, allowEmpty: false);
            requiredHost.Field.ValueInput.SetCurrentValue(TextBox.TextProperty, "   ");
            Assert.False(requiredHost.Field.CommitEdit());
            Assert.Equal("12", requiredHost.Model.Text);
            Assert.Equal("12", requiredHost.Field.ValueInput.Text);
            Assert.Contains("invalid", requiredHost.Field.Shell.Classes);

            using var optionalHost = new FieldHost(
                "2",
                unit: "%",
                mode: UnitNumberNormalizationMode.Percentage,
                allowEmpty: true,
                placeholderText: "None");
            Assert.Equal("%", optionalHost.Field.UnitLabel.Text);
            Assert.True(optionalHost.Field.UnitLabel.IsVisible);
            Assert.Equal("None", optionalHost.Field.ValueInput.PlaceholderText);
            Assert.Equal("%", AutomationProperties.GetHelpText(optionalHost.Field));

            optionalHost.Field.ValueInput.SetCurrentValue(TextBox.TextProperty, "  ");
            Assert.True(optionalHost.Field.CommitEdit());
            Assert.Equal("", optionalHost.Model.Text);
            Assert.Equal("", optionalHost.Field.ValueInput.Text);
            Assert.DoesNotContain("invalid", optionalHost.Field.Shell.Classes);

            optionalHost.Field.Unit = "";
            Assert.False(optionalHost.Field.UnitLabel.IsVisible);
            Assert.Equal(8d, optionalHost.Field.ValueInput.Padding.Right, 0.1);
            Assert.Null(AutomationProperties.GetHelpText(optionalHost.Field));

            AutomationProperties.SetName(optionalHost.Field, "Opacity");
            Assert.Equal("Opacity", AutomationProperties.GetName(optionalHost.Field.ValueInput));

            using var nonZeroPercentHost = new FieldHost("50", unit: "%",
                mode: UnitNumberNormalizationMode.Percentage, allowZero: false);
            nonZeroPercentHost.Field.ValueInput.SetCurrentValue(TextBox.TextProperty, "0");
            Assert.False(nonZeroPercentHost.Field.CommitEdit());
            Assert.Equal("50", nonZeroPercentHost.Model.Text);
            Assert.Contains("invalid", nonZeroPercentHost.Field.Shell.Classes);

            nonZeroPercentHost.Field.ValueInput.SetCurrentValue(TextBox.TextProperty, "1.5");
            Assert.True(nonZeroPercentHost.Field.CommitEdit());
            Assert.Equal("1.5", nonZeroPercentHost.Model.Text);
            Assert.DoesNotContain("invalid", nonZeroPercentHost.Field.Shell.Classes);
        });

    [Fact]
    public Task Prefix_icon_and_text_adjust_visibility_padding_and_focus_click() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new FieldHost("12", mode: UnitNumberNormalizationMode.WholeDu);
            Assert.False(host.Field.PrefixHost.IsVisible);
            Assert.False(host.Field.PrefixIconView.IsVisible);
            Assert.False(host.Field.PrefixLabel.IsVisible);
            Assert.Equal(8d, host.Field.ValueInput.Padding.Left, 0.1);

            host.Field.PrefixText = "最小";
            host.Relayout();
            Assert.True(host.Field.PrefixHost.IsVisible);
            Assert.True(host.Field.PrefixLabel.IsVisible);
            Assert.False(host.Field.PrefixIconView.IsVisible);
            Assert.Equal("最小", host.Field.PrefixLabel.Text);
            Assert.Equal(4d, host.Field.ValueInput.Padding.Left, 0.1);

            // 点击左侧前缀区域同样聚焦并全选内部输入框。
            host.Field.Shell.RaiseEvent(new PointerPressedEventArgs(
                host.Field.Shell,
                new Pointer(0, PointerType.Mouse, true),
                host.Field.Shell,
                new Point(10, host.Field.Shell.Bounds.Height / 2),
                0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None));
            Assert.True(host.Field.ValueInput.IsFocused);
            Assert.Equal(0, host.Field.ValueInput.SelectionStart);
            Assert.Equal(2, host.Field.ValueInput.SelectionEnd);

            host.Field.PrefixIcon = StreamGeometry.Parse("M5 12h14");
            host.Relayout();
            Assert.True(host.Field.PrefixHost.IsVisible);
            Assert.True(host.Field.PrefixIconView.IsVisible);
            Assert.False(host.Field.PrefixLabel.IsVisible);
            Assert.Equal(4d, host.Field.ValueInput.Padding.Left, 0.1);

            host.Field.PrefixIcon = null;
            host.Field.PrefixText = null;
            host.Relayout();
            Assert.False(host.Field.PrefixHost.IsVisible);
            Assert.Equal(8d, host.Field.ValueInput.Padding.Left, 0.1);
        });

    [Fact]
    public Task Realtime_sync_error_recovery_escape_and_lost_focus_bubbling_preserve_typing_contract() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new FieldHost("10", mode: UnitNumberNormalizationMode.WholeDu);

            // 键入期间实时同步给绑定属性（支撑 Studio 实时预览缓冲与 HasPendingInputs）。
            host.Field.ValueInput.SetCurrentValue(TextBox.TextProperty, "24.6");
            Assert.Equal("24.6", host.Model.Text);

            var enter = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter };
            host.Field.ValueInput.RaiseEvent(enter);
            Assert.True(enter.Handled);
            Assert.Equal("25", host.Model.Text);
            Assert.Equal("25", host.Field.ValueInput.Text);
            Assert.DoesNotContain("invalid", host.Field.Shell.Classes);

            // 非法提交触发红框并回退至最近有效值。
            host.Field.ValueInput.SetCurrentValue(TextBox.TextProperty, "bad");
            Assert.Equal("bad", host.Model.Text);
            host.Field.ValueInput.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal("25", host.Model.Text);
            Assert.Equal("25", host.Field.ValueInput.Text);
            Assert.Contains("invalid", host.Field.Shell.Classes);

            // 继续键入清除 invalid 状态，Escape 回退。
            host.Field.ValueInput.SetCurrentValue(TextBox.TextProperty, "18");
            Assert.DoesNotContain("invalid", host.Field.Shell.Classes);
            var escape = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape };
            host.Field.ValueInput.RaiseEvent(escape);
            Assert.True(escape.Handled);
            Assert.Equal("25", host.Model.Text);
            Assert.Equal("25", host.Field.ValueInput.Text);

            // 失焦先在控件内归一化并写回，再不拦截事件，确保冒泡到父级完成输入提交（如 StudioView.CompleteTyping）。
            string? observedOnBubble = null;
            bool    bubbleHandled    = true;
            host.Container.AddHandler(InputElement.LostFocusEvent, (_, e) =>
            {
                observedOnBubble = host.Model.Text;
                bubbleHandled    = e.Handled;
            }, RoutingStrategies.Bubble, handledEventsToo: true);

            Assert.True(host.Field.ValueInput.Focus());
            host.Field.ValueInput.SetCurrentValue(TextBox.TextProperty, "31.6");
            Assert.True(host.NextFocusTarget.Focus());
            Assert.Equal("32", host.Model.Text);
            Assert.Equal("32", observedOnBubble);
            Assert.False(bubbleHandled);
        });

    [Fact]
    public Task Disabled_empty_value_and_datacontext_switch_do_not_corrupt_state() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new FieldHost("20", mode: UnitNumberNormalizationMode.WholeDu, dataContextBinding: true);
            host.Field.ValueInput.SetCurrentValue(TextBox.TextProperty, "99");
            Assert.Equal("99", host.Model.Text);

            // 禁用时回退未提交编辑草稿。
            host.Field.IsEnabled = false;
            Assert.Equal("20", host.Field.ValueInput.Text);
            Assert.Equal("20", host.Model.Text);
            Assert.DoesNotContain("invalid", host.Field.Shell.Classes);

            // 外部在禁用状态下绑定为空值（如自定义 Padding 禁用场景）时，不得误标红或写回旧值。
            host.Model.Text = "";
            Assert.Equal("", host.Field.ValueInput.Text);
            Assert.DoesNotContain("invalid", host.Field.Shell.Classes);

            // 切换 DataContext 时清空旧上下文缓冲记忆，不把旧节点值写给新节点。
            host.Field.IsEnabled = true;
            host.Field.ValueInput.SetCurrentValue(TextBox.TextProperty, "not-a-number");
            var replacement = new TextModel("42");
            host.Field.DataContext = replacement;
            Assert.Equal("42", host.Field.ValueInput.Text);
            Assert.DoesNotContain("invalid", host.Field.Shell.Classes);
            Assert.Equal("not-a-number", host.Model.Text);
            Assert.Equal("42", replacement.Text);

            host.Field.CancelEdit();
            Assert.Equal("42", replacement.Text);
            Assert.Equal("42", host.Field.ValueInput.Text);
        });

    [Theory]
    [InlineData(72, "123")]
    [InlineData(76, "1234")]
    public Task Narrow_widths_display_digits_beside_unit_without_clipping_or_overlap(double width, string digits) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new FieldHost(digits, width: width, mode: UnitNumberNormalizationMode.WholeDu);
            Assert.Equal(width, host.Field.Bounds.Width, 0.5);
            Assert.Equal(32d, host.Field.Bounds.Height, 0.5);

            var presenter = host.Field.ValueInput.GetVisualDescendants().OfType<TextPresenter>().First();
            var viewport  = presenter.GetVisualAncestors().OfType<ScrollContentPresenter>().First();
            Assert.True(presenter.Bounds.Width <= viewport.Bounds.Width + 0.5,
                $"Value '{digits}' width {presenter.Bounds.Width} exceeded viewport {viewport.Bounds.Width} at total width {width}.");

            var inputOrigin = host.Field.ValueInput.TranslatePoint(default, host.Field.Shell)!.Value;
            var unitOrigin  = host.Field.UnitLabel.TranslatePoint(default, host.Field.Shell)!.Value;
            Assert.True(unitOrigin.X >= inputOrigin.X + host.Field.ValueInput.Bounds.Width - 0.5);
            Assert.True(unitOrigin.X + host.Field.UnitLabel.Bounds.Width <= host.Field.Shell.Bounds.Width + 0.5);

            // 点击壳体边缘空白处聚焦并全选内部输入框。
            var hitPoint = new Point(host.Field.Shell.Bounds.Width - 2, host.Field.Shell.Bounds.Height / 2);
            host.Field.Shell.RaiseEvent(new PointerPressedEventArgs(
                host.Field.Shell,
                new Pointer(0, PointerType.Mouse, true),
                host.Field.Shell,
                hitPoint,
                0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None));
            Assert.True(host.Field.ValueInput.IsFocused);
            Assert.Equal(0, host.Field.ValueInput.SelectionStart);
            Assert.Equal(digits.Length, host.Field.ValueInput.SelectionEnd);
        });

    [Fact]
    public Task Studio_fields_use_UnitNumberField_with_overlay_names_and_error_focus_routing() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var studio = StudioMinimumLoopTests.CreateWorkspace();
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));

            var view   = new StudioView { DataContext = studio };
            var window = new Window { Content = view, Width = 1280, Height = 780, ShowInTaskbar = false };
            try
            {
                window.Show();
                await StudioInteractionViewTests.DrainAsync(window, view);

                // 画布与边线单值输入使用 UnitNumberField 并支持 LocateError 聚焦内部 TextBox。
                studio.SelectCanvasCommand.Execute(null);
                await StudioInteractionViewTests.DrainAsync(window, view);

                var photoRadius = view.FindStudioControl<UnitNumberField>("StudioPhotoRadiusInput")!;
                Assert.Equal("du", photoRadius.Unit);
                Assert.Equal(UnitNumberNormalizationMode.WholeDu, photoRadius.NormalizationMode);

                Assert.IsType<UnitNumberField>(view.FindStudioControl<Control>("StudioEdgeBorderThicknessInput"));
                Assert.Null(view.FindStudioControl<Control>("StudioEdgeBorderColorInput"));
                Assert.IsType<SizeModeEditor>(view.FindStudioControl<Control>("StudioEdgeBarThicknessInput"));
                Assert.IsType<UnitNumberField>(view.FindStudioControl<Control>("StudioEdgeBarMinInput"));
                Assert.IsType<UnitNumberField>(view.FindStudioControl<Control>("StudioEdgeBarMaxInput"));
                Assert.IsType<UnitNumberField>(view.FindStudioControl<Control>("StudioEdgeInsetXInput"));
                Assert.IsType<UnitNumberField>(view.FindStudioControl<Control>("StudioEdgeInsetYInput"));

                studio.LayoutPanel!.PhotoRadius = "NaN";
                Assert.False(studio.TryApplyInputs());
                Assert.True(studio.CanLocateError);
                photoRadius.Shell.Focus();
                studio.LocateErrorCommand.Execute(null);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                Assert.True(photoRadius.ValueInput.IsFocused);
                studio.DiscardInputsCommand.Execute(null);

                // 覆盖层 Flyout 中 OffsetX 与 InsetX 已具备正确 x:Name。
                if (!studio.LayoutPanel.HasOverlays)
                {
                    studio.LayoutPanel.AddOverlayCommand.Execute(null);
                    await studio.LiveApplyWork;
                    await StudioInteractionViewTests.DrainAsync(window, view);
                }

                var overlays = view.FindStudioControl<ItemsControl>("StudioOverlayList")!;
                var firstRow = overlays.GetVisualDescendants().OfType<Button>()
                    .First(button => button.Classes.Contains("layout-overlay"));
                var overlayFlyout = Assert.IsType<Flyout>(firstRow.Flyout);
                overlayFlyout.ShowAt(firstRow);
                await StudioInteractionViewTests.DrainAsync(window, view);
                var overlayEditor = Assert.IsType<StackPanel>(overlayFlyout.Content);
                Assert.Contains(overlayEditor.GetVisualDescendants().OfType<TextBox>(),
                    input => input.Name == "StudioOverlayOffsetXInput");
                Assert.Contains(overlayEditor.GetVisualDescendants().OfType<TextBox>(),
                    input => input.Name == "StudioOverlayInsetXInput");
                overlayFlyout.Hide();

                // 非根容器按需底框样式中的内边距（含前置图标）、边框宽/圆角与 Logo 不透明度均使用 UnitNumberField。
                studio.SelectedNode = studio.RootNodes[0];
                await StudioInteractionViewTests.DrainAsync(window, view);
                Assert.Equal("%", Assert.IsType<UnitNumberField>(view.FindStudioControl<Control>("StudioLogoOpacityInput")).Unit);
                Assert.IsType<UnitNumberField>(view.FindStudioControl<Control>("StudioStackGapInput"));

                studio.AddContainerCommand.Execute(null);
                await StudioInteractionViewTests.DrainAsync(window, view);
                studio.ObjectPanel!.AddBoxStyleCommand.Execute(null);
                await StudioInteractionViewTests.DrainAsync(window, view);
                var paddingX = Assert.IsType<UnitNumberField>(view.FindStudioControl<Control>("StudioPaddingXInput"));
                var paddingY = Assert.IsType<UnitNumberField>(view.FindStudioControl<Control>("StudioPaddingYInput"));
                Assert.NotNull(paddingX.PrefixIcon);
                Assert.NotNull(paddingY.PrefixIcon);
                var borderWidth = Assert.IsType<UnitNumberField>(view.FindStudioControl<Control>("StudioBorderWidthInput"));
                Assert.True(borderWidth.AllowEmpty);
                Assert.IsType<UnitNumberField>(view.FindStudioControl<Control>("StudioRadiusInput"));
                var separatorThickness = Assert.IsType<UnitNumberField>(view.FindStudioControl<Control>("StudioSeparatorThicknessInput"));
                Assert.Equal("du", separatorThickness.Unit);
                Assert.Equal(UnitNumberNormalizationMode.StrokeDu, separatorThickness.NormalizationMode);
                Assert.False(separatorThickness.AllowZero);
                var separatorLength = Assert.IsType<UnitNumberField>(view.FindStudioControl<Control>("StudioSeparatorLineLengthInput"));
                Assert.Equal("%", separatorLength.Unit);
                Assert.Equal(UnitNumberNormalizationMode.Percentage, separatorLength.NormalizationMode);
                Assert.False(separatorLength.AllowZero);
                var separatorScale = Assert.IsType<UnitNumberField>(view.FindStudioControl<Control>("StudioSeparatorScaleInput"));
                Assert.Equal("%", separatorScale.Unit);
                Assert.Equal(UnitNumberNormalizationMode.Percentage, separatorScale.NormalizationMode);
                Assert.False(separatorScale.AllowZero);
                Assert.IsType<TextBox>(view.FindStudioControl<Control>("StudioStyleLineHeight"));
                var borderColor = Assert.IsType<BlockColorPicker>(view.FindStudioControl<Control>("StudioBorderColor"));
                Assert.Same(borderColor, borderWidth.TrailingContent);
                Assert.False(borderWidth.TrailingDivider.IsVisible);
                studio.ObjectPanel!.BorderWidth = "2";
                await StudioInteractionViewTests.DrainAsync(window, view);
                Assert.True(borderColor.IsVisible);
                Assert.True(borderWidth.TrailingDivider.IsVisible);

                studio.AddLogoCommand.Execute(null);
                await StudioInteractionViewTests.DrainAsync(window, view);
                var logoOpacity = view.FindStudioControl<UnitNumberField>("StudioLogoOpacityInput")!;
                Assert.Equal("%", logoOpacity.Unit);
                Assert.Equal(UnitNumberNormalizationMode.Percentage, logoOpacity.NormalizationMode);
            }
            finally
            {
                window.Close();
            }
        });

    private sealed class TextModel(string initialText) : ViewModelBase
    {
        private string _text = initialText;

        public string Text
        {
            get => _text;
            set => SetProperty(ref _text, value);
        }
    }

    private sealed class FieldHost : IDisposable
    {
        private readonly Window      _window;
        private readonly IDisposable _binding;

        public FieldHost(
            string initialText,
            string unit = "du",
            UnitNumberNormalizationMode mode = UnitNumberNormalizationMode.None,
            bool allowEmpty = false,
            bool allowZero = true,
            string? placeholderText = null,
            double width = 120,
            bool dataContextBinding = false)
        {
            Model = new TextModel(initialText);
            Field = new UnitNumberField
            {
                DataContext         = Model,
                Unit                = unit,
                NormalizationMode   = mode,
                AllowEmpty          = allowEmpty,
                AllowZero           = allowZero,
                PlaceholderText     = placeholderText,
                Width               = width,
                HorizontalAlignment = HorizontalAlignment.Left,
            };

            var binding = new Binding(nameof(TextModel.Text));
            if (!dataContextBinding)
            {
                binding.Source = Model;
            }

            _binding        = Field.Bind(UnitNumberField.TextProperty, binding);
            NextFocusTarget = new Button { Content = "Next" };
            Container       = new Border
            {
                Child = new StackPanel { Children = { Field, NextFocusTarget } }
            };
            _window = new Window
            {
                Width         = 240,
                Height        = 120,
                ShowInTaskbar = false,
                Content       = Container,
            };
            _window.Show();
            Relayout();
        }

        public TextModel Model
        {
            get;
        }

        public Border Container
        {
            get;
        }

        public Button NextFocusTarget
        {
            get;
        }

        public UnitNumberField Field
        {
            get;
        }

        public void Relayout()
        {
            _window.Measure(new Size(240, 120));
            _window.Arrange(new Rect(0, 0, 240, 120));
            _window.UpdateLayout();
        }

        public void Dispose()
        {
            _window.Content = null;
            _binding.Dispose();
            _window.Close();
        }
    }
}
