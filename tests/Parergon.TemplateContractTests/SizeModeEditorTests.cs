using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class SizeModeEditorTests
{
    private static readonly TemplateDocumentSerializer Serializer = new();

    [Fact]
    public void Du_input_policy_enforces_whole_du_and_keeps_one_decimal_for_strokes()
    {
        Assert.True(DuInputPolicy.TryParseWhole("24", out var exact) && exact == 24);
        Assert.True(DuInputPolicy.TryParseWhole("12.4", out var down) && down == 12);
        Assert.True(DuInputPolicy.TryParseWhole("12.5", out var half) && half == 13);
        Assert.True(DuInputPolicy.TryParseWhole("0", out var zero) && zero == 0);
        Assert.False(DuInputPolicy.TryParseWhole("0", out _, allowZero: false));
        Assert.False(DuInputPolicy.TryParseWhole("0.4", out _, allowZero: false));
        Assert.True(DuInputPolicy.TryParseWhole("0.6", out var upOne, allowZero: false) && upOne == 1);
        Assert.False(DuInputPolicy.TryParseWhole("-0.4", out _, allowZero: true, allowNegative: false));
        Assert.True(DuInputPolicy.TryParseWhole("-12.5", out var neg, allowNegative: true) && neg == -13);
        Assert.False(DuInputPolicy.TryParseWhole("abc", out _));

        Assert.True(DuInputPolicy.TryParseStroke("1.5", out var stroke) && stroke == 1.5);
        Assert.True(DuInputPolicy.TryParseStroke("1.56", out var strokeRound) && strokeRound == 1.6);
        Assert.False(DuInputPolicy.TryParseStroke("-0.1", out _));
        Assert.False(DuInputPolicy.TryParseStroke("0.04", out _, allowZero: false));

        Assert.Null(DuInputPolicy.TryFormatMeasuredWhole(null));
        Assert.Null(DuInputPolicy.TryFormatMeasuredWhole(0));
        Assert.Null(DuInputPolicy.TryFormatMeasuredWhole(-5));
        Assert.Equal("184", DuInputPolicy.TryFormatMeasuredWhole(184.4));
        Assert.Equal("185", DuInputPolicy.TryFormatMeasuredWhole(184.5));
        Assert.Equal("1", DuInputPolicy.TryFormatMeasuredWhole(0.3));
    }

    [Fact]
    public Task Fixed_selection_prefills_suggested_whole_du_and_shows_mode_only_flyout() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new EditorHost(suggestedValue: "184");
            Assert.True(host.ModeLabel.IsVisible);
            Assert.Equal("Fit content", host.ModeLabel.Text);
            Assert.False(host.ValueInput.IsVisible);
            Assert.False(host.UnitLabel.IsVisible);
            Assert.False(host.Divider.IsVisible);

            var flyout = Assert.IsType<Flyout>(host.ModeButton.Flyout);
            var list   = Assert.IsType<ListBox>(flyout.Content);
            flyout.ShowAt(host.ModeButton);
            Assert.True(flyout.IsOpen);
            // 仅包含模式项（无数值预设列表）
            Assert.Equal(["content", "fixed", "fill"],
                list.Items.Cast<StudioPropertyOption>().Select(option => option.Value));

            var presenter = Assert.Single(list.GetVisualAncestors().OfType<FlyoutPresenter>());
            if (TopLevel.GetTopLevel(presenter) is { } root)
            {
                root.UpdateLayout();
            }

            presenter.UpdateLayout();
            Assert.Equal(0, presenter.MinHeight, 0.1);
            Assert.InRange(presenter.Bounds.Height, 92, 110);

            list.SelectedItem = host.Model.Options.Single(option => option.Value == "fixed");

            Assert.False(flyout.IsOpen);
            Assert.Equal("fixed", host.Model.SelectedOption.Value);
            Assert.Equal("184", host.Model.ValueText);
            Assert.Equal("184", host.ValueInput.Text);
            Assert.False(host.ModeLabel.IsVisible);
            Assert.True(host.ValueInput.IsVisible);
            Assert.True(host.UnitLabel.IsVisible);
            Assert.True(host.Divider.IsVisible);

            // 直接输入小数并提交时四舍五入为整数 du；非法输入标红并恢复旧值
            host.ValueInput.SetCurrentValue(TextBox.TextProperty, "210.6");
            host.ValueInput.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal("211", host.Model.ValueText);
            Assert.Equal("211", host.ValueInput.Text);
            Assert.DoesNotContain("invalid", host.Shell.Classes);

            host.ValueInput.SetCurrentValue(TextBox.TextProperty, "not-a-number");
            Assert.False(host.Editor.CommitValue());
            Assert.Equal("211", host.Model.ValueText);
            Assert.Equal("211", host.ValueInput.Text);
            Assert.Contains("invalid", host.Shell.Classes);

            // 切回非固定态，隐藏输入框、单位与分隔线并显示模式标签
            flyout.ShowAt(host.ModeButton);
            list.SelectedItem = host.Model.Options.Single(option => option.Value == "fill");
            Assert.Equal("fill", host.Model.SelectedOption.Value);
            Assert.True(host.ModeLabel.IsVisible);
            Assert.Equal("Fill", host.ModeLabel.Text);
            Assert.False(host.ValueInput.IsVisible);
            Assert.False(host.UnitLabel.IsVisible);
            Assert.False(host.Divider.IsVisible);
        });

    [Fact]
    public Task Empty_fixed_fallback_waits_for_valid_input_without_premature_commit_and_two_option_flyout_fits() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            IReadOnlyList<StudioPropertyOption> twoOptions =
            [
                new("content", "随内容"),
                new("fixed", "固定"),
            ];
            using var host = new EditorHost(options: twoOptions, suggestedValue: null, allowZero: false);
            var flyout    = Assert.IsType<Flyout>(host.ModeButton.Flyout);
            var list      = Assert.IsType<ListBox>(flyout.Content);
            flyout.ShowAt(host.ModeButton);
            var presenter = Assert.Single(list.GetVisualAncestors().OfType<FlyoutPresenter>());
            if (TopLevel.GetTopLevel(presenter) is { } root)
            {
                root.UpdateLayout();
            }

            presenter.UpdateLayout();
            Assert.Equal(0, presenter.MinHeight, 0.1);
            Assert.InRange(presenter.Bounds.Height, 62, 80);

            // 无建议值时切到固定：UI 展示空输入框，暂不向 ViewModel 提交空的 Fixed 状态；走过弹层关闭调度后焦点仍停留在输入框
            list.SelectedItem = twoOptions[1];
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
            Assert.False(flyout.IsOpen);
            Assert.Equal("content", host.Model.SelectedOption.Value);
            Assert.Equal("", host.Model.ValueText);
            Assert.True(host.ValueInput.IsVisible);
            Assert.Same(host.ValueInput, TopLevel.GetTopLevel(host.Shell)?.FocusManager?.GetFocusedElement());

            // 留空失焦优雅退回原模式，不标红、不改模型
            host.ValueInput.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal("content", host.Model.SelectedOption.Value);
            Assert.False(host.ValueInput.IsVisible);
            Assert.DoesNotContain("invalid", host.Shell.Classes);

            // AllowZero = false 时输入 0 标红保留，按 Esc 放弃退回原模式
            flyout.ShowAt(host.ModeButton);
            list.SelectedItem = twoOptions[1];
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
            host.ValueInput.SetCurrentValue(TextBox.TextProperty, "0");
            Assert.False(host.Editor.CommitValue());
            Assert.Contains("invalid", host.Shell.Classes);
            Assert.Equal("content", host.Model.SelectedOption.Value);
            host.ValueInput.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Assert.False(host.ValueInput.IsVisible);
            Assert.DoesNotContain("invalid", host.Shell.Classes);

            // 输入有效数值后提交：规范化为整 du 并同步写入 ValueText 与 SelectedOption
            flyout.ShowAt(host.ModeButton);
            list.SelectedItem = twoOptions[1];
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
            host.ValueInput.SetCurrentValue(TextBox.TextProperty, "64.4");
            host.ValueInput.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal("fixed", host.Model.SelectedOption.Value);
            Assert.Equal("64", host.Model.ValueText);
            Assert.Equal("64", host.ValueInput.Text);
        });

    [Fact]
    public Task Switching_to_fixed_with_preview_plan_prefills_measured_whole_du_for_object_overlay_and_bar() =>
        RunWithRenderedPreviewAsync(Classic(), async workspace =>
        {
            workspace.LiveApplyDelay = TimeSpan.FromMilliseconds(1);

            static IEnumerable<StudioNodeViewModel> Flatten(IEnumerable<StudioNodeViewModel> nodes)
            {
                foreach (var node in nodes)
                {
                    yield return node;
                    foreach (var child in Flatten(node.Children))
                    {
                        yield return child;
                    }
                }
            }

            // 1. 对象“更多 -> 宽/高”从非固定切入固定时，自动填充实测整 du，不触发 Studio_InvalidSize
            var targetNode = Flatten(workspace.RootNodes).First(item =>
                !item.IsRoot
                && item.Node is TextNode or ContainerNode
                && item.Node.Size?.Width is not FixedAxisSize
                && workspace.MeasureNodeSize(item.NodeId) is { Width: > 0 });
            var expectedNodeBox = workspace.MeasureNodeSize(targetNode.NodeId);
            Assert.NotNull(expectedNodeBox);
            var expectedNodeWidth = DuInputPolicy.FormatWhole(expectedNodeBox!.Value.Width);

            workspace.SelectedNode = targetNode;
            var objectPanel = workspace.ObjectPanel!;
            Assert.True(objectPanel.HasSizeUnderMore);
            Assert.Equal(expectedNodeWidth, objectPanel.SuggestedWidth);
            objectPanel.WidthMode = objectPanel.WidthOptions.Single(option =>
                option.Value == StudioObjectPanelViewModel.Fixed);
            Assert.Equal(expectedNodeWidth, objectPanel.Width);
            await workspace.LiveApplyWork;
            Assert.False(workspace.HasError, workspace.ErrorMessage);
            var updatedNode = workspace.SelectedNode.Node;
            Assert.Equal(double.Parse(expectedNodeWidth, CultureInfo.InvariantCulture),
                ((AbsoluteLength)Assert.IsType<FixedAxisSize>(updatedNode.Size!.Width).Value).Value);

            // 2. 整体布局信息栏厚度与浮层宽/高从随内容切入固定时，同样自动填充实测整 du
            workspace.SelectCanvasCommand.Execute(null);
            var layout = workspace.LayoutPanel!;
            Assert.True(layout.IsInfoBar && layout.IsBarContent);
            var expectedBarThickness = DuInputPolicy.FormatWhole(workspace.MeasureEdgeBarThickness(FrameSide.Bottom)!.Value);
            layout.BarMode = layout.BarModes.Single(option => option.Value == StudioLayoutPanelViewModel.Fixed);
            Assert.Equal(expectedBarThickness, layout.BarValue);
            await workspace.LiveApplyWork;
            Assert.False(workspace.HasError, workspace.ErrorMessage);
            var bar = Assert.IsType<InfoBarFrameEdge>(workspace.ActiveDraft!.WorkingDefinition.Frame.Bottom).Bar;
            Assert.Equal(double.Parse(expectedBarThickness, CultureInfo.InvariantCulture),
                ((AbsoluteLength)Assert.IsType<FixedAxisSize>(bar.Thickness).Value).Value);

            layout.AddOverlayCommand.Execute(null);
            await workspace.PreviewWork;
            layout = workspace.LayoutPanel!;
            var overlayId = layout.SelectedOverlayId!;
            var expectedOverlayWidth = DuInputPolicy.FormatWhole(workspace.MeasurePlacementSize(overlayId)!.Value.Width);
            Assert.Equal(expectedOverlayWidth, layout.SuggestedOverlayWidth);
            layout.OverlayWidthMode = layout.OverlayWidthModes.Single(option =>
                option.Value == StudioLayoutPanelViewModel.Fixed);
            Assert.Equal(expectedOverlayWidth, layout.OverlayWidth);
            await workspace.LiveApplyWork;
            Assert.False(workspace.HasError, workspace.ErrorMessage);
            var overlay = workspace.ActiveDraft.WorkingDefinition.Overlays.Single(item => item.Id == overlayId);
            Assert.Equal(double.Parse(expectedOverlayWidth, CultureInfo.InvariantCulture),
                ((AbsoluteLength)Assert.IsType<FixedAxisSize>(overlay.Width).Value).Value);
        });

    private static Task RunWithRenderedPreviewAsync(
        TemplateLibraryDocument document,
        Func<StudioWorkspaceViewModel, Task> test) =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var store        = Path.Combine(Path.GetTempPath(), "parergon-sizemode-" + Guid.NewGuid().ToString("N"));
            var localization = new LocalizationService("zh-CN", preferencePath: null);
            localization.Initialize();
            using var services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(localization)
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .AddSingleton(new TemplateLibraryStoreOptions { DirectoryPath = store })
                .BuildServiceProvider();
            try
            {
                var repository = new ControlledStudioRepository(document);
                using var workspace = new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
                    new StudioDraftFactory(Serializer, new ApplicationConfigurationService(null, null)),
                    new StudioStructureEditor(Serializer),
                    Serializer, localization, services.GetRequiredService<ITemplatePreviewService>());
                workspace.OpenDraft(StudioDraft.FromLibrary(document));
                var sample = new StudioSamplePhoto();
                await workspace.SetPreviewPhotoAsync(sample.Path, TestContext.Current.CancellationToken,
                    sample.Metadata);
                Assert.False(workspace.HasPreviewError, workspace.PreviewError);
                await test(workspace);
            }
            finally
            {
                if (Directory.Exists(store))
                {
                    Directory.Delete(store, recursive: true);
                }
            }
        });

    private static TemplateLibraryDocument Classic()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Fixtures", "classic_structure");
        var snapshot = Serializer.CreateSnapshot(
            Serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(directory, "template.json"))));
        var document = StudioTestFixtures.Document();
        return document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
    }

    private sealed class ModeModel : ViewModelBase
    {
        private StudioPropertyOption _selectedOption;
        private string               _valueText;

        public ModeModel(IReadOnlyList<StudioPropertyOption>? options = null, string initialValue = "")
        {
            Options = options ??
            [
                new("content", "Fit content"),
                new("fixed", "Fixed"),
                new("fill", "Fill"),
            ];
            _selectedOption = Options[0];
            _valueText      = initialValue;
        }

        public IReadOnlyList<StudioPropertyOption> Options { get; }

        public StudioPropertyOption SelectedOption
        {
            get => _selectedOption;
            set => SetProperty(ref _selectedOption, value);
        }

        public string ValueText
        {
            get => _valueText;
            set => SetProperty(ref _valueText, value);
        }
    }

    private sealed class EditorHost : IDisposable
    {
        private readonly Window      _window;
        private readonly IDisposable _selectedBinding;
        private readonly IDisposable _valueBinding;

        public EditorHost(
            double width = 160,
            IReadOnlyList<StudioPropertyOption>? options = null,
            string initialValue = "",
            string? suggestedValue = "120",
            bool allowZero = true)
        {
            Model = new ModeModel(options, initialValue);
            Editor = new SizeModeEditor
            {
                DataContext         = Model,
                Options             = Model.Options,
                SuggestedValue      = suggestedValue,
                AllowZero           = allowZero,
                Width               = width,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            _selectedBinding = Editor.Bind(SizeModeEditor.SelectedOptionProperty,
                new Binding(nameof(ModeModel.SelectedOption)) { Source = Model });
            _valueBinding = Editor.Bind(SizeModeEditor.ValueTextProperty,
                new Binding(nameof(ModeModel.ValueText)) { Source = Model });
            _window = new Window { Width = 240, Height = 80, Content = new StackPanel { Children = { Editor } } };
            _window.Show();
            Relayout();

            Shell      = Editor.FindControl<Border>("SizeModeShell")!;
            ModeLabel  = Editor.FindControl<TextBlock>("SizeModeLabel")!;
            ValueInput = Editor.FindControl<TextBox>("SizeModeValueInput")!;
            UnitLabel  = Editor.FindControl<TextBlock>("SizeModeUnitLabel")!;
            Divider    = Editor.FindControl<Border>("SizeModeDivider")!;
            ModeButton = Editor.FindControl<Button>("SizeModeButton")!;
        }

        public ModeModel Model { get; }
        public SizeModeEditor Editor { get; }
        public Border Shell { get; }
        public TextBlock ModeLabel { get; }
        public TextBox ValueInput { get; }
        public TextBlock UnitLabel { get; }
        public Border Divider { get; }
        public Button ModeButton { get; }

        public void Relayout()
        {
            _window.Measure(new Size(240, 80));
            _window.Arrange(new Rect(0, 0, 240, 80));
            _window.UpdateLayout();
        }

        public void Dispose()
        {
            ((Flyout)ModeButton.Flyout!).Hide();
            _window.Content = null;
            _selectedBinding.Dispose();
            _valueBinding.Dispose();
            _window.Close();
        }
    }
}
