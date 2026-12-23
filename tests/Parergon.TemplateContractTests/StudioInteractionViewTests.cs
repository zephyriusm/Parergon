using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Controls;
using Parergon.App.Views.Gallery;
using Parergon.App.Views.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class StudioInteractionViewTests
{
    [Fact]
    public Task Toolbar_and_draft_feedback_remain_available_when_the_library_is_collapsed() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService("en-US", preferencePath: null);
            localization.Initialize();
            using var studio = StudioMinimumLoopTests.CreateWorkspace();
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
            var view   = new StudioView { DataContext = studio };
            var window = new Window { Content         = view, Width = 1280, Height = 780, ShowInTaskbar = false };
            try
            {
                window.Show();
                Arrange(window, view);
                Assert.False(studio.IsLibraryExpanded);
                Assert.True(view.FindStudioControl<Button>("StudioNewButton")!.IsEffectivelyVisible);
                Assert.True(view.FindStudioControl<Button>("StudioTemplatesButton")!.IsEffectivelyVisible);
                var closeDraft = view.FindStudioControl<Button>("StudioCloseDraftButton")!;
                Assert.True(closeDraft.IsEffectivelyVisible);
                Assert.Same(studio.CloseDraftCommand, closeDraft.Command);
                var deleteTemplate = view.FindStudioControl<Button>("StudioDeleteTemplateButton")!;
                Assert.True(deleteTemplate.IsEffectivelyVisible);
                Assert.True(deleteTemplate.IsEffectivelyEnabled);
                Assert.Same(studio.DeleteCurrentTemplateCommand, deleteTemplate.Command);
                Assert.True(ToolTip.GetShowOnDisabled(deleteTemplate));
                var status = view.FindStudioControl<TextBlock>("StudioDraftState")!;
                Assert.Equal(studio.DraftStateText, status.Text);
                var savedStatus = status.Text;
                var more        = view.FindStudioControl<Button>("StudioMoreActionsButton")!;
                more.Flyout!.ShowAt(more);
                await DrainAsync(window, view);
                var menu = Assert.IsType<MenuFlyout>(more.Flyout);
                Assert.Equal(4, menu.Items.Count);
                Assert.Same(studio.SaveAsCommand, Assert.IsType<MenuItem>(menu.Items[0]).Command);
                Assert.Same(studio.SaveCopyCommand, Assert.IsType<MenuItem>(menu.Items[1]).Command);
                Assert.IsType<Separator>(menu.Items[2]);
                Assert.Same(studio.SaveAndApplyToGalleryCommand, Assert.IsType<MenuItem>(menu.Items[3]).Command);
                menu.Hide();

                studio.MetadataName = "";
                Assert.True(studio.HasPendingInputs);
                Assert.NotEqual(savedStatus, status.Text);
                Assert.False(studio.TryApplyInputs());
                await DrainAsync(window, view);
                Assert.True(studio.CanLocateError);
                Assert.True(view.FindStudioControl<Expander>("StudioTemplateDetails")!.IsExpanded);
                var name = view.FindStudioControl<TextBox>("StudioTemplateNameInput")!;
                Assert.Same(name, window.FocusManager!.GetFocusedElement());
                Assert.Equal("", name.Text);
                Assert.Equal(0, studio.ActiveDraft!.EditRevision);
                Capture(view, "studio-interaction-name-error");

                name.SetCurrentValue(TextBox.TextProperty, "A revised design");
                Assert.True(studio.TryApplyInputs(), studio.ErrorMessage);
                Assert.False(studio.HasPendingInputs);
                Assert.True(studio.HasUnsavedChanges);
                Assert.False(studio.CanLocateError);
                Assert.NotEqual(savedStatus, status.Text);
                await studio.SaveCommand.ExecuteAsync(null);
                Assert.False(studio.HasUnsavedChanges);
                Assert.Equal(savedStatus, status.Text);
                Capture(view, "studio-interaction-saved");

                // Unmodified generated drafts prompt with a centred naming dialog; Enter confirms, while inline renaming skips the prompt.
                studio.NewCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.Equal("Untitled template", studio.DraftDisplayName);
                await studio.SaveCommand.ExecuteAsync(null);
                await DrainAsync(window, view);
                Assert.True(studio.IsNamingDialogOpen);
                var saveNameInput = view.FindStudioControl<TextBox>("StudioSaveNameInput")!;
                Assert.True(saveNameInput.IsEffectivelyVisible);
                Assert.Equal("Untitled template", saveNameInput.Text);
                Capture(view, "studio-naming-dialog");
                studio.CancelDialogCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.False(studio.IsNamingDialogOpen);

                var titleButton = view.FindStudioControl<Button>("StudioToolbarTitleButton")!;
                var titleInput  = view.FindStudioControl<TextBox>("StudioToolbarTitleInput")!;
                Assert.True(titleButton.IsVisible);
                Assert.False(titleInput.IsVisible);
                titleButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await DrainAsync(window, view);
                Assert.False(titleButton.IsVisible);
                Assert.True(titleInput.IsVisible);
                titleInput.SetCurrentValue(TextBox.TextProperty, "Toolbar named");
                titleInput.RaiseEvent(new Avalonia.Input.KeyEventArgs
                {
                    RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter
                });
                await DrainAsync(window, view);
                Assert.True(titleButton.IsVisible);
                Assert.False(titleInput.IsVisible);
                Assert.Equal("Toolbar named", studio.DraftDisplayName);
                await studio.SaveCommand.ExecuteAsync(null);
                Assert.False(studio.IsNamingDialogOpen);
                Assert.False(studio.HasError, studio.ErrorMessage);
                Assert.False(studio.HasUnsavedChanges);
                Assert.Equal("Toolbar named", studio.ActiveDraft!.Metadata.Name);

                studio.NewCommand.Execute(null);
                await DrainAsync(window, view);
                await studio.SaveCommand.ExecuteAsync(null);
                await DrainAsync(window, view);
                Assert.True(studio.IsNamingDialogOpen);
                saveNameInput.SetCurrentValue(TextBox.TextProperty, "Enter named");
                saveNameInput.RaiseEvent(new Avalonia.Input.KeyEventArgs
                {
                    RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter
                });
                await (studio.ConfirmNameCommand.ExecutionTask ?? Task.CompletedTask);
                await DrainAsync(window, view);
                Assert.False(studio.IsNamingDialogOpen);
                Assert.False(studio.HasError, studio.ErrorMessage);
                Assert.False(studio.HasUnsavedChanges);
                Assert.Equal("Enter named", studio.ActiveDraft!.Metadata.Name);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Delayed_error_navigation_cannot_focus_a_replacement_drafts_field() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            new LocalizationService("en-US", preferencePath: null).Initialize();
            using var studio = StudioMinimumLoopTests.CreateWorkspace();
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
            var view   = new StudioView { DataContext = studio };
            var window = new Window { Content         = view, Width = 1280, Height = 780, ShowInTaskbar = false };
            try
            {
                window.Show();
                Arrange(window, view);
                var previous = studio.ActiveDraft;
                studio.MetadataName = "";
                Assert.False(studio.TryApplyInputs());
                studio.DiscardInputsCommand.Execute(null);
                studio.CloseDraftCommand.Execute(null);
                studio.NewCommand.Execute(null);
                Assert.NotSame(previous, studio.ActiveDraft);

                await DrainAsync(window, view);

                Assert.False(view.FindStudioControl<Expander>("StudioTemplateDetails")!.IsExpanded);
                Assert.NotSame(view.FindStudioControl<TextBox>("StudioTemplateNameInput"),
                    window.FocusManager!.GetFocusedElement());
                Assert.False(studio.CanLocateError);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task The_right_panel_shows_one_short_panel_for_the_selected_kind_of_object() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            new LocalizationService("zh-CN", preferencePath: null).Initialize();
            using var studio = StudioMinimumLoopTests.CreateWorkspace();
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
            var view   = new StudioView { DataContext = studio };
            var window = new Window { Content         = view, Width = 1280, Height = 780, ShowInTaskbar = false };
            bool Shown(string name) => view.FindStudioControl<Control>(name)!.IsEffectivelyVisible;
            try
            {
                window.Show();
                // 右侧检查器包含三页签（属性 | Gallery 预览 | 照片信息），属性页内部不拆分多页签、不显示旧式 BoxGroup/FullInspector。
                var inspectorTabs = view.FindStudioControl<TabControl>("StudioInspectorTabs");
                Assert.NotNull(inspectorTabs);
                Assert.Equal(3, inspectorTabs.Items.Count);
                Assert.Null(view.FindStudioControl<Expander>("StudioBoxGroup"));
                Assert.Null(view.FindStudioControl<Expander>("StudioFullInspector"));
                // The centre switches between the info bar and the finished photo; there is no PPI input.
                Assert.True(Shown("StudioCentreMode"));
                Assert.Null(view.FindStudioControl<TextBox>("StudioPreviewPpiInput"));

                studio.SelectedNode = studio.RootNodes[0].Children[0];
                await DrainAsync(window, view);
                Assert.Null(view.FindStudioControl<Expander>("StudioMoreGroup"));
                Assert.Null(view.FindStudioControl<Control>("StudioSizeWidthInput"));
                Assert.Null(view.FindStudioControl<Control>("StudioWhenEmptyInput"));
                Assert.Null(view.FindStudioControl<Control>("StudioOverflowInput"));
                Assert.Null(view.FindStudioControl<Control>("StudioVisibleFieldInput"));
                Assert.Null(view.FindStudioControl<ComboBox>("StudioStyleFamily")!.ContextMenu);
                Assert.True(Shown("StudioNodeNameInput") && Shown("StudioNodeEnabledToggle") &&
                            Shown("StudioLabelGroup") && Shown("StudioLabelModeInput") &&
                            Shown("StudioTextStyleGroup"));

                // 标题栏右侧眼睛按钮控制节点启用/禁用状态。
                var enabledToggle = view.FindStudioControl<ToggleButton>("StudioNodeEnabledToggle")!;
                Assert.True(studio.NodeEditor!.Enabled && enabledToggle.IsChecked == true);
                enabledToggle.IsChecked = false;
                await DrainAsync(window, view);
                Assert.False(studio.NodeEditor.Enabled);
                enabledToggle.IsChecked = true;
                await DrainAsync(window, view);
                Assert.True(studio.NodeEditor.Enabled);

                // 标签区已上提至内容下方，切换到带框时展开名称输入框并可留空自动生成短码。
                var labelModeControl = view.FindStudioControl<Control>("StudioLabelModeInput")!;
                Assert.False(Shown("StudioLabelTextInput"));
                view.FindStudioControl<RadioButton>("StudioLabelOutline")!.Command!.Execute(null);
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.False(studio.HasError, studio.ErrorMessage);
                Assert.True(Shown("StudioLabelTextInput"));
                var labelTextControl = view.FindStudioControl<Control>("StudioLabelTextInput")!;
                Assert.Equal(labelModeControl.Bounds.Width, labelTextControl.Bounds.Width, 1.0);
                view.FindStudioControl<RadioButton>("StudioLabelNone")!.Command!.Execute(null);
                await studio.LiveApplyWork;
                await DrainAsync(window, view);

                // Alignment moves the lines inside the text's box. This text is as wide as its line, so there is none
                // to offer and italic takes the left half; parent vertical + cross stretch brings the alignment back.
                Assert.False(studio.TextStyleEditor!.ShowsAlignment || Shown("StudioStyleAlign"));
                Assert.True(Shown("StudioStyleItalic"));
                Assert.Equal(view.FindStudioControl<Control>("StudioStyleLineHeight")!.TranslatePoint(default, view)!.Value.X,
                    view.FindStudioControl<Control>("StudioStyleItalic")!.TranslatePoint(default, view)!.Value.X, 3.0);
                studio.SelectedNode = studio.RootNodes[0];
                studio.NodeEditor!.StackDirection = StackDirection.Vertical;
                studio.NodeEditor.AlignHorizontalCommand.Execute("Stretch");
                await studio.LiveApplyWork;
                studio.SelectedNode = studio.RootNodes[0].Children[0];
                await DrainAsync(window, view);
                Assert.False(studio.HasError, studio.ErrorMessage);
                Assert.True(studio.TextStyleEditor!.ShowsAlignment);
                // The colour is one field: the swatch for the picker and the value beside it, on the row of the size and the alignment.
                var colour = view.FindStudioControl<ColorField>("StudioStyleColor")!;
                Assert.True(Shown("StudioStyleColor") && Shown("StudioStyleAlign"));
                Assert.True(colour.AllowsAutoContrast);
                Assert.True(colour.ColorPicker.AllowsAutoContrast);
                Assert.False(view.FindStudioControl<ColorField>("StudioCanvasBackgroundInput")!.AllowsAutoContrast);
                Assert.Null(view.FindStudioControl<Control>("StudioEdgeBorderColorInput"));
                Assert.True(view.FindStudioControl<BlockColorPicker>("StudioBorderColor")!.AllowsAutoContrast);
                Assert.Equal(ColorField.Shorten(studio.TextStyleEditor!.Color), colour.HexInput.Text);
                // A typed value is taken when it is a colour and refused, with the old one back, when it is not.
                var before = studio.TextStyleEditor!.Color;
                colour.HexInput.Text = "zzz";
                Assert.False(colour.CommitHex());
                Assert.Equal((before, ColorField.Shorten(before)),
                    (studio.TextStyleEditor!.Color, colour.HexInput.Text));
                colour.HexInput.Text = "2255aa";
                Assert.True(colour.CommitHex());
                await DrainAsync(window, view);
                Assert.Equal("#FF2255AA", studio.TextStyleEditor!.Color);
                Assert.Equal("2255AA", view.FindStudioControl<ColorField>("StudioStyleColor")!.HexInput.Text);
                // 前景色支持清空回退为自动对比色，且控件图标随之切换。
                colour.HexInput.Text = "";
                Assert.True(colour.CommitHex());
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.False(studio.HasError, studio.ErrorMessage);
                Assert.Equal(string.Empty, studio.TextStyleEditor!.Color);
                Assert.True(colour.ColorPicker.IsAutoContrast);
                Assert.IsType<AutoContrastForeground>(
                    ((TextNode)studio.SelectedNode!.Node).TextStyle!.Foreground!.Value);
                colour.HexInput.Text = "CCCCCC";
                Assert.True(colour.CommitHex());
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                var styleColourTyped = colour.HexInput.GetVisualDescendants()
                    .OfType<Avalonia.Controls.Presenters.TextPresenter>().First();
                Assert.Equal(13, styleColourTyped.FontSize, 0.1);
                Assert.True(
                    styleColourTyped.Bounds.Width <= styleColourTyped.GetVisualAncestors()
                        .OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().First().Bounds.Width,
                    $"The style colour value is {styleColourTyped.Bounds.Width} wide.");
                Assert.True(view.FindStudioControl<Control>("StudioStyleAlign")!.Bounds.Width >= 80);
                // Font across the panel; then weight | size, line height | colour, alignment | italic in equal halves.
                Assert.Null(view.FindStudioControl<Control>("StudioStyleBold"));
                var family = view.FindStudioControl<ComboBox>("StudioStyleFamily")!;
                var weight = view.FindStudioControl<ComboBox>("StudioStyleWeight")!;
                var size   = view.FindStudioControl<FontSizeEditor>("StudioStyleFontSize")!;
                // The size box is the one Gallery uses: du, a list of common sizes, and whole numbers when typed.
                Assert.Equal(FontSizeUnit.Du, size.Unit);
                Assert.Equal(studio.TextStyleEditor!.FontSize, size.Text);
                var sizeBefore = size.Text;
                size.DraftText = "27.5";
                Assert.True(size.CommitEdit());
                await DrainAsync(window, view);
                Assert.Equal(("28", "28"), (studio.TextStyleEditor!.FontSize, size.Text));
                Assert.False(studio.HasError, studio.ErrorMessage);
                size.DraftText = "abc";
                Assert.False(size.CommitEdit());
                Assert.Equal("28", studio.TextStyleEditor!.FontSize);
                size.DraftText = sizeBefore;
                Assert.True(size.CommitEdit());
                await DrainAsync(window, view);
                var lineHeight = view.FindStudioControl<TextBox>("StudioStyleLineHeight")!;
                var alignment  = view.FindStudioControl<Control>("StudioStyleAlign")!;
                Assert.True(Shown("StudioStyleWeight") && Shown("StudioStyleFontSize") &&
                            Shown("StudioStyleLineHeight") && Shown("StudioStyleItalic"));
                Assert.Equal(studio.TextStyleEditor!.Weight, weight.SelectedItem);
                Assert.True(weight.ItemCount >= 2);
                double Top(Control control) => control.TranslatePoint(default, view)!.Value.Y;
                double Left(Control control) => control.TranslatePoint(default, view)!.Value.X;
                Assert.True(Top(family) < Top(weight) && Top(weight) < Top(lineHeight) &&
                            Top(lineHeight) < Top(alignment));
                Assert.Equal(Top(weight), Top(size), 1.0);
                Assert.Equal(Top(lineHeight), Top(colour), 1.0);
                Assert.Equal(Top(alignment), Top(view.FindStudioControl<Control>("StudioStyleItalic")!), 3.0);
                Assert.Equal(weight.Bounds.Width, size.Bounds.Width, 1.0);
                Assert.Equal(lineHeight.Bounds.Width, colour.Bounds.Width, 1.0);
                Assert.Equal(lineHeight.Bounds.Width, alignment.Bounds.Width, 1.0);
                Assert.Equal(Left(family), Left(weight), 1.0);
                Assert.Equal(family.Bounds.Width, weight.Bounds.Width + 8 + size.Bounds.Width, 1.0);
                var contentChipBox = view.FindStudioControl<GalleryFieldEditorView>("StudioContentChips")!
                    .FindControl<Border>("GalleryTextChipBox")!;
                var contentChipAdd = view.FindStudioControl<GalleryFieldEditorView>("StudioContentChips")!
                    .FindControl<Button>("GalleryTextChipAdd")!;
                AssertChevronCenter(contentChipBox, contentChipAdd.GetVisualDescendants().OfType<PathIcon>().Single());
                AssertChevronCenter(family, family.GetVisualDescendants().OfType<PathIcon>().Single(icon => icon.Name == "DropDownGlyph"));
                AssertChevronCenter(weight, weight.GetVisualDescendants().OfType<PathIcon>().Single(icon => icon.Name == "DropDownGlyph"));
                AssertChevronCenter(size, size.FindControl<PathIcon>("FontSizeChevronIcon")!);
                Assert.Equal(
                    ChevronCenterX(contentChipAdd.GetVisualDescendants().OfType<PathIcon>().Single(), view),
                    ChevronCenterX(family.GetVisualDescendants().OfType<PathIcon>().Single(icon => icon.Name == "DropDownGlyph"), view),
                    1.0);
                Assert.Equal(
                    ChevronCenterX(family.GetVisualDescendants().OfType<PathIcon>().Single(icon => icon.Name == "DropDownGlyph"), view),
                    ChevronCenterX(size.FindControl<PathIcon>("FontSizeChevronIcon")!, view),
                    1.0);
                // Six hex digits still fit in the half-width colour field.
                Assert.True(colour.HexInput.Bounds.Width > 0 && colour.Bounds.Width >= 96);
                Assert.False(Shown("StudioLogoSourceInput") || Shown("StudioLogoSizeInput"));
                Capture(view, "studio-panel-text");

                // 恢复根容器为横向居中排列以便后续检查容器、Logo 与信息栏交互。
                studio.SelectedNode = studio.RootNodes[0];
                studio.NodeEditor!.StackDirection = StackDirection.Horizontal;
                studio.NodeEditor.AlignHorizontalCommand.Execute("Center");
                studio.NodeEditor.AlignVerticalCommand.Execute("Center");
                await studio.LiveApplyWork;
                await DrainAsync(window, view);

                studio.AddLogoCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.True(Shown("StudioLogoSourceInput") && Shown("StudioLogoTintInput") &&
                            Shown("StudioLogoSizeInput") && Shown("StudioLogoOpacityInput"));
                Assert.False(Shown("StudioTextStyleGroup") || Shown("StudioLabelModeInput"));
                var logoSource  = view.FindStudioControl<Control>("StudioLogoSourceInput")!;
                var logoTint    = view.FindStudioControl<ColorModeEditor>("StudioLogoTintInput")!;
                var logoOpacity = view.FindStudioControl<Control>("StudioLogoOpacityInput")!;
                var logoSize    = view.FindStudioControl<Control>("StudioLogoSizeInput")!;
                foreach (var control in new Control[] { logoTint, logoOpacity, logoSize })
                {
                    Assert.Equal(logoSource.Bounds.Width, control.Bounds.Width, 1.0);
                    Assert.Equal(Left(logoSource) + logoSource.Bounds.Width, Left(control) + control.Bounds.Width, 1.0);
                }

                var logoSourceChevron = logoSource.GetVisualDescendants().OfType<PathIcon>().Single(icon => icon.Name == "DropDownGlyph");
                var logoTintChevron   = logoTint.FindControl<Button>("ColorModeButton")!.GetVisualDescendants().OfType<PathIcon>().Single();
                var logoSizeChevron   = logoSize.FindControl<PathIcon>("LogoSizeChevronIcon")!;
                AssertChevronCenter(logoSource, logoSourceChevron);
                AssertChevronCenter(logoTint, logoTintChevron);
                AssertChevronCenter(logoSize, logoSizeChevron);
                Assert.Equal(ChevronCenterX(logoSourceChevron, view), ChevronCenterX(logoTintChevron, view), 1.0);
                Assert.Equal(ChevronCenterX(logoSourceChevron, view), ChevronCenterX(logoSizeChevron, view), 1.0);

                Capture(view, "studio-panel-logo");

                studio.ObjectPanel!.Tint = studio.ObjectPanel.TintOptions.Single(option => option.Value == "solid");
                studio.ObjectPanel!.TintColor = "#FFCCCCCC";
                await DrainAsync(window, view);
                foreach (var control in new Control[] { logoTint, logoOpacity, logoSize })
                {
                    Assert.Equal(logoSource.Bounds.Width, control.Bounds.Width, 1.0);
                    Assert.Equal(Left(logoSource) + logoSource.Bounds.Width, Left(control) + control.Bounds.Width, 1.0);
                }

                var logoTintTyped = logoTint.HexInput.GetVisualDescendants()
                    .OfType<Avalonia.Controls.Presenters.TextPresenter>().First();
                Assert.Equal("CCCCCC", logoTint.HexInput.Text);
                Assert.Equal(13, logoTintTyped.FontSize, 0.1);
                Assert.True(
                    logoTintTyped.Bounds.Width <= logoTintTyped.GetVisualAncestors()
                        .OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().First().Bounds.Width,
                    $"The logo tint hex value is {logoTintTyped.Bounds.Width} wide.");
                Capture(view, "studio-panel-logo-solid");

                studio.SelectedNode = studio.RootNodes[0];
                await DrainAsync(window, view);
                Assert.True(Shown("StudioInfoBarGroup") && Shown("StudioInfoBarSizeSummary") &&
                            Shown("StudioEditInWholeLayoutButton"));
                // 信息栏根不再展示背景设置、底框样式与内边距（信息栏背景由整体画布统一管理）。
                Assert.False(Shown("StudioCardSwitch") || Shown("StudioBoxStyleGroup") ||
                             Shown("StudioPaddingXInput") || Shown("StudioPaddingYInput"));
                Assert.Null(view.FindStudioControl<Control>("StudioBarBackgroundInput"));
                Assert.False(studio.HasError, studio.ErrorMessage);
                // 排列按钮包含两端分布，并且撑满与两端分布按钮随方向切换位置。
                Assert.True(Shown("StudioAlignHorizontal") && Shown("StudioAlignVertical"));
                Assert.True(Shown("StudioAlignSpaceBetweenHorizontal") && !Shown("StudioAlignSpaceBetweenVertical"));
                Assert.True(Shown("StudioAlignStretchHeight") && !Shown("StudioAlignStretchWidth"));
                foreach (var name in new[]
                         {
                             "StudioAlignLeft", "StudioAlignCenter", "StudioAlignRight",
                             "StudioAlignSpaceBetweenHorizontal", "StudioAlignStretchWidth",
                             "StudioAlignTop", "StudioAlignMiddle", "StudioAlignBottom",
                             "StudioAlignSpaceBetweenVertical", "StudioAlignStretchHeight"
                         })
                {
                    var button = view.FindStudioControl<RadioButton>(name)!;
                    Assert.True(ToolTip.GetServiceEnabled(button) && ToolTip.GetShowOnDisabled(button), name);
                    Assert.NotNull(ToolTip.GetTip(button));
                }

                Capture(view, "studio-panel-infobar");
                studio.NodeEditor!.StackDirection = Parergon.App.Models.Templates.Documents.StackDirection.Vertical;
                await DrainAsync(window, view);
                Assert.True(Shown("StudioAlignStretchWidth") && !Shown("StudioAlignStretchHeight"));
                Assert.True(Shown("StudioAlignSpaceBetweenVertical") && !Shown("StudioAlignSpaceBetweenHorizontal"));
                Capture(view, "studio-panel-infobar-vertical");
                studio.NodeEditor!.StackDirection = Parergon.App.Models.Templates.Documents.StackDirection.Horizontal;
                await DrainAsync(window, view);

                studio.AddContainerCommand.Execute(null);
                await DrainAsync(window, view);
                var createdContainerId = studio.SelectedNode!.NodeId;
                Assert.True(Shown("StudioCardSwitch") && Shown("StudioBoxStyleGroup") &&
                            Shown("StudioAddBoxStyleButton"));
                // 新建空容器隐藏文字样式与分隔符；卡片开关紧跟对象名称之下，无文字时显示对应提示。
                Assert.False(Shown("StudioTextStyleGroup") || Shown("StudioSeparatorGroup") ||
                             Shown("StudioBoxStyleContent") || Shown("StudioRemoveBoxStyleButton"));
                var nameBox        = view.FindStudioControl<TextBox>("StudioNodeNameInput")!;
                var cardSwitch     = view.FindStudioControl<CheckBox>("StudioCardSwitch")!;
                var cardSwitchHint = view.FindStudioControl<TextBlock>("StudioCardSwitchHintText")!;
                var arrangement    = view.FindStudioControl<Control>("StudioArrangementGroup")!;
                Assert.True(cardSwitch.TranslatePoint(default, view)!.Value.Y > nameBox.TranslatePoint(default, view)!.Value.Y);
                Assert.True(cardSwitch.TranslatePoint(default, view)!.Value.Y < arrangement.TranslatePoint(default, view)!.Value.Y);
                var noTextHint = cardSwitchHint.Text!;
                Assert.False(string.IsNullOrWhiteSpace(noTextHint));

                // 点击底框样式 [+] 仅展开不产生脏草稿；展开后按“内边距 → 背景/边框”排列，设定边框后色块内嵌壳体且圆角在底部自然展开不推挤上方。
                view.FindStudioControl<Button>("StudioAddBoxStyleButton")!.Command!.Execute(null);
                await DrainAsync(window, view);
                Assert.False(studio.HasPendingInputs);
                Assert.True(Shown("StudioBoxStyleContent") && Shown("StudioRemoveBoxStyleButton"));
                Assert.False(Shown("StudioRadiusInput") || Shown("StudioBorderColor"));
                var containerBg     = view.FindStudioControl<ColorModeEditor>("StudioBackgroundInput")!;
                var containerBorder = view.FindStudioControl<UnitNumberField>("StudioBorderWidthInput")!;
                var paddingXInput   = view.FindStudioControl<UnitNumberField>("StudioPaddingXInput")!;
                var paddingYInput   = view.FindStudioControl<UnitNumberField>("StudioPaddingYInput")!;
                var radiusInput     = view.FindStudioControl<UnitNumberField>("StudioRadiusInput")!;
                Assert.Equal(containerBg.Bounds.Width, containerBorder.Bounds.Width, 1.0);
                Assert.Equal(containerBg.Bounds.Width, paddingXInput.Bounds.Width, 0.5);
                Assert.Equal(containerBorder.Bounds.Width, paddingYInput.Bounds.Width, 0.5);
                Assert.False(containerBorder.TrailingDivider.IsVisible);
                var paddingTopBefore = paddingXInput.TranslatePoint(default, view)!.Value.Y;
                var bgTopBefore      = containerBg.TranslatePoint(default, view)!.Value.Y;
                var borderWidthBefore = containerBorder.Bounds.Width;
                Assert.True(paddingTopBefore < bgTopBefore);
                var containerBgChevron = containerBg.FindControl<Button>("ColorModeButton")!.GetVisualDescendants().OfType<PathIcon>().Single();
                AssertChevronCenter(containerBg, containerBgChevron);

                studio.ObjectPanel!.BorderWidth = "1";
                await DrainAsync(window, view);
                Assert.True(Shown("StudioRadiusInput") && Shown("StudioBorderColor"));
                var borderColorPicker = view.FindStudioControl<BlockColorPicker>("StudioBorderColor")!;
                Assert.Same(borderColorPicker, containerBorder.TrailingContent);
                Assert.True(containerBorder.TrailingDivider.IsVisible);
                Assert.True(borderColorPicker.IsAutoContrast);
                // 颜色选择按钮合并进边框线输入壳体后，外宽不变且不推挤上方内边距与背景行。
                Assert.Equal(borderWidthBefore, containerBorder.Bounds.Width, 0.1);
                Assert.Equal(containerBg.Bounds.Width, containerBorder.Bounds.Width, 1.0);
                Assert.Equal(paddingTopBefore, paddingXInput.TranslatePoint(default, view)!.Value.Y, 0.1);
                Assert.Equal(bgTopBefore, containerBg.TranslatePoint(default, view)!.Value.Y, 0.1);
                Assert.True(bgTopBefore < radiusInput.TranslatePoint(default, view)!.Value.Y);
                Assert.Equal(("8", "4"), (studio.ObjectPanel.PaddingX, studio.ObjectPanel.PaddingY));
                await studio.LiveApplyWork;
                Assert.IsType<AutoContrastForeground>(
                    Assert.IsType<ContainerNode>(studio.SelectedNode!.Node).Border!.Foreground);
                Assert.Equal(new Insets { Left = 8, Right = 8, Top = 4, Bottom = 4 },
                    Assert.IsType<ContainerNode>(studio.SelectedNode!.Node).Padding);

                Assert.False(containerBg.HexInput.IsEffectivelyVisible);
                studio.ObjectPanel!.Background = studio.ObjectPanel.BackgroundOptions
                    .Single(option => option.Value == StudioObjectPanelViewModel.Solid);
                await DrainAsync(window, view);
                Assert.Equal(containerBorder.Bounds.Width, containerBg.Bounds.Width, 1.0);
                Assert.True(containerBg.HexInput.IsEffectivelyVisible);
                Assert.Equal("FFFFFF", containerBg.HexInput.Text);
                studio.ObjectPanel!.BackgroundColor = "#FFCCCCCC";
                await DrainAsync(window, view);
                var containerBgTyped = containerBg.HexInput.GetVisualDescendants()
                    .OfType<Avalonia.Controls.Presenters.TextPresenter>().First();
                Assert.Equal("CCCCCC", containerBg.HexInput.Text);
                Assert.Equal(13, containerBgTyped.FontSize, 0.1);
                Assert.True(
                    containerBgTyped.Bounds.Width <= containerBgTyped.GetVisualAncestors()
                        .OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().First().Bounds.Width,
                    $"The container background hex value is {containerBgTyped.Bounds.Width} wide.");
                await studio.LiveApplyWork;
                Assert.False(studio.HasError, studio.ErrorMessage);
                // 点击底框样式 [−] 清除全部底框设置并收起。
                view.FindStudioControl<Button>("StudioRemoveBoxStyleButton")!.Command!.Execute(null);
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.False(studio.HasError, studio.ErrorMessage);
                Assert.False(Shown("StudioBoxStyleContent") || Shown("StudioRemoveBoxStyleButton"));
                Assert.True(Shown("StudioAddBoxStyleButton"));
                Capture(view, "studio-panel-container");

                // 放入两个纯 Logo 子项：显示分隔符 4 等分分段按钮（无字符按钮），并按堆叠方向切换线条图标。
                StudioNodeViewModel? FindById(IEnumerable<StudioNodeViewModel> nodes, string id)
                {
                    foreach (var n in nodes)
                    {
                        if (n.NodeId == id)
                        {
                            return n;
                        }

                        var child = FindById(n.Children, id);
                        if (child is not null)
                        {
                            return child;
                        }
                    }

                    return null;
                }

                studio.AddLogoCommand.Execute(null);
                studio.AddLogoCommand.Execute(null);
                studio.SelectedNode = FindById(studio.RootNodes, createdContainerId);
                await DrainAsync(window, view);

                Assert.True(Shown("StudioSeparatorGroup") && Shown("StudioSeparatorModeInput"));
                Assert.False(Shown("StudioTextStyleGroup") || Shown("StudioSeparatorGlyph") ||
                             Shown("StudioSeparatorColor") || Shown("StudioSeparatorTextInput"));
                var fourSegments = new[]
                {
                    view.FindStudioControl<RadioButton>("StudioSeparatorNone")!,
                    view.FindStudioControl<RadioButton>("StudioSeparatorLine")!,
                    view.FindStudioControl<RadioButton>("StudioSeparatorCross")!,
                    view.FindStudioControl<RadioButton>("StudioSeparatorDot")!,
                };
                Assert.All(fourSegments, btn => Assert.Equal(fourSegments[0].Bounds.Width, btn.Bounds.Width, 1.0));
                var lineIcons = fourSegments[1].GetVisualDescendants().OfType<PathIcon>().ToArray();
                Assert.Equal(2, lineIcons.Length);
                Assert.True(lineIcons[0].IsEffectivelyVisible && !lineIcons[1].IsEffectivelyVisible);

                studio.ObjectPanel!.SetSeparatorLineCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.True(Shown("StudioSeparatorThicknessInput") && Shown("StudioSeparatorLineLengthInput") &&
                            Shown("StudioSeparatorColor"));
                Assert.False(Shown("StudioSeparatorScaleInput") || Shown("StudioSeparatorTextInput"));
                var separatorColorField = view.FindStudioControl<ColorField>("StudioSeparatorColor")!;
                Assert.True(separatorColorField.AllowsAutoContrast);
                var lineColour = separatorColorField.HexInput;
                Assert.Equal("A6A6A6", lineColour.Text);
                studio.ObjectPanel!.SeparatorColor = "#FFCCCCCC";
                await DrainAsync(window, view);
                var typed = lineColour.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>()
                    .First();
                Assert.Equal("CCCCCC", lineColour.Text);
                Assert.True(
                    typed.Bounds.Width <= typed.GetVisualAncestors()
                        .OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().First().Bounds.Width,
                    $"The colour value is {typed.Bounds.Width} wide.");
                // 分隔符前景色同样支持通过界面清空切换为自动对比色。
                lineColour.Text = "";
                Assert.True(separatorColorField.CommitHex());
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.Equal(string.Empty, studio.ObjectPanel!.SeparatorColor);
                Assert.True(separatorColorField.ColorPicker.IsAutoContrast);
                studio.ObjectPanel!.SeparatorColor = "#FFCCCCCC";
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Capture(view, "studio-panel-container-line");

                // 切换堆叠方向时线条图标实时随方向翻转，切回横向恢复竖线图标。
                studio.NodeEditor!.StackDirection = Parergon.App.Models.Templates.Documents.StackDirection.Vertical;
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.True(!lineIcons[0].IsEffectivelyVisible && lineIcons[1].IsEffectivelyVisible);
                studio.NodeEditor!.StackDirection = Parergon.App.Models.Templates.Documents.StackDirection.Horizontal;
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.True(lineIcons[0].IsEffectivelyVisible && !lineIcons[1].IsEffectivelyVisible);

                // 切换到叉号与圆点显示百分比比例，加入文字对象后同时放开文字样式、字符分隔符与对应提示。
                studio.ObjectPanel!.SetSeparatorCrossCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.True(Shown("StudioSeparatorScaleInput") && Shown("StudioSeparatorColor") &&
                            !Shown("StudioSeparatorThicknessInput") && !Shown("StudioSeparatorLineLengthInput"));
                Assert.Equal("32", view.FindStudioControl<UnitNumberField>("StudioSeparatorScaleInput")!.Text);

                studio.ObjectPanel!.SetSeparatorDotCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.Equal("12", view.FindStudioControl<UnitNumberField>("StudioSeparatorScaleInput")!.Text);

                studio.ObjectPanel!.SeparatorColor = "";
                studio.ObjectPanel!.SetSeparatorNoneCommand.Execute(null);
                await studio.LiveApplyWork;
                studio.SelectedNode = FindById(studio.RootNodes, createdContainerId)!.Children[0];
                studio.AddTextCommand.Execute(null);
                studio.SelectedNode = FindById(studio.RootNodes, createdContainerId);
                await DrainAsync(window, view);
                Assert.True(Shown("StudioTextStyleGroup") && Shown("StudioSeparatorGlyph"));
                Assert.NotEqual(noTextHint, cardSwitchHint.Text);
                studio.ObjectPanel!.SetSeparatorGlyphCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.True(Shown("StudioSeparatorTextInput") && !Shown("StudioSeparatorColor"));
                studio.ObjectPanel!.SetSeparatorNoneCommand.Execute(null);
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.False(Shown("StudioInfoBarGroup"));

                // The whole layout: the four edges, the selected edge's values, the canvas and the overlays.
                studio.SelectCanvasCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.True(Shown("StudioLayoutPanel") && Shown("StudioLayoutDiagram") && Shown("StudioEdgeKind") &&
                            Shown("StudioPhotoRadiusInput") && Shown("StudioTemplateDetails"));
                // No object is selected, so none of an object's own groups shows, empty or not.
                Assert.False(Shown("StudioObjectPanel") || Shown("StudioTextStyleGroup") ||
                             Shown("StudioInfoBarGroup") || Shown("StudioLabelGroup")
                             || Shown("StudioArrangementGroup") || Shown("StudioSeparatorGroup") ||
                             Shown("StudioBoxStyleGroup"));
                Assert.Null(view.FindStudioControl<Control>("StudioMoreGroup"));
                Assert.Equal(studio.LayoutPanel!.IsInfoBar, Shown("StudioEdgeBarGroup"));
                Capture(view, "studio-panel-layout");
                studio.LayoutPanel!.TopEdge.SelectCommand.Execute(null);
                await DrainAsync(window, view);
                Capture(view, "studio-panel-layout-top");
                Assert.Null(view.FindStudioControl<Expander>("StudioLayoutMore"));
                Assert.True(Shown("StudioMissingInput") && Shown("StudioModelSymbolsSwitch"));
                Assert.False(Shown("StudioWidenGroup"));
                studio.LayoutPanel!.RightEdge.SelectCommand.Execute(null);
                studio.LayoutPanel.SetInfoBarCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.True(Shown("StudioWidenGroup") && Shown("StudioEdgeSpanSwitch"));
                view.FindStudioControl<RadioButton>("StudioEdgeSpanCanvas")!.Command!.Execute(null);
                await DrainAsync(window, view);
                Assert.True(studio.LayoutPanel!.SpansCanvas);
                Capture(view, "studio-panel-layout-side");

                // An overlay's details open in a popup below its row, inside the right panel, never over the picture.
                studio.LayoutPanel!.AddOverlayCommand.Execute(null);
                await DrainAsync(window, view);
                var row = view.FindStudioControl<ItemsControl>("StudioOverlayList")!.GetVisualDescendants().OfType<Button>()
                    .First(button => button.Flyout is not null);
                row.Command!.Execute(null);
                row.Flyout!.ShowAt(row);
                await DrainAsync(window, view);
                var editor = (Control)((Flyout)row.Flyout).Content!;
                Assert.True(editor.IsEffectivelyVisible);
                var preview      = view.FindStudioControl<Control>("StudioPreviewArea")!;
                var previewRight = preview.PointToScreen(new Point(preview.Bounds.Width, 0)).X;
                Assert.True(editor.PointToScreen(new Point(0, 0)).X >= previewRight,
                    "The popup must not cover the preview.");
                Capture(view, "studio-panel-layout-overlay");
                if (editor.GetVisualAncestors().LastOrDefault() is { } popup)
                {
                    Capture(popup, "studio-overlay-popup");
                }

                var newButtonChevron = view.FindStudioControl<Button>("StudioNewButton")!
                    .GetVisualDescendants().OfType<PathIcon>()
                    .Single(icon => !icon.Bounds.Width.Equals(14.0) && icon.Width == 12.0);
                Assert.Equal(12.0, newButtonChevron.Bounds.Height, 0.5);

                row.Flyout.Hide();
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task New_offers_five_starting_layouts_on_the_start_page_and_under_the_new_button() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            new LocalizationService("zh-CN", preferencePath: null).Initialize();
            using var studio = StudioMinimumLoopTests.CreateWorkspace();
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            var view   = new StudioView { DataContext = studio };
            var window = new Window { Content         = view, Width = 1280, Height = 780, ShowInTaskbar = false };
            try
            {
                window.Show();
                await DrainAsync(window, view);
                var starters = view.GetVisualDescendants().OfType<ItemsControl>()
                    .Single(control => control.Name == "StudioNewStarters");
                Assert.Equal(5, starters.GetVisualDescendants().OfType<StudioStarterTile>().Count());
                Capture(view, "studio-start-page");

                studio.NewCommand.Execute(null);
                await DrainAsync(window, view);
                var button = view.FindStudioControl<Button>("StudioNewButton")!;
                button.Flyout!.ShowAt(button);
                await DrainAsync(window, view);
                var panel = (Control)((Flyout)button.Flyout).Content!;
                Assert.Equal(5, panel.GetVisualDescendants().OfType<StudioStarterTile>().Count());
                if (panel.GetVisualAncestors().LastOrDefault() is { } popup)
                {
                    Capture(popup, "studio-new-popup");
                }

                button.Flyout.Hide();
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Template_drawer_filters_starter_layouts_while_new_flyout_keeps_all_five() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService("zh-CN", preferencePath: null);
            localization.Initialize();
            var repository = new ControlledStudioRepository(StudioTestFixtures.Document());
            var serializer = new TemplateDocumentSerializer();
            using var studio = new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
                new StudioDraftFactory(serializer, new ApplicationConfigurationService(null, null)),
                new StudioStructureEditor(serializer), serializer, localization);
            studio.OpenDraft(studio.CreateLibraryDraft(StudioTestFixtures.Document(builtIn: true)));
            studio.IsLibraryExpanded = true;

            var view   = new StudioView { DataContext = studio };
            var window = new Window { Content         = view, Width = 1280, Height = 780, ShowInTaskbar = false };
            try
            {
                window.Show();
                await DrainAsync(window, view);

                var drawer = view.GetVisualDescendants().OfType<Border>()
                    .Single(control => control.Name == "StudioTemplateDrawer");
                Assert.True(drawer.IsEffectivelyVisible);

                var starters = drawer.GetVisualDescendants().OfType<ItemsControl>()
                    .Single(control => control.Name == "StudioNewStarters");
                var startersHeader = drawer.GetVisualDescendants().OfType<TextBlock>()
                    .Single(control => control.Name == "StudioNewStartersHeader");
                var filterButtons = drawer.GetVisualDescendants().OfType<ItemsControl>()
                    .Single(control => control.Name == "StudioTemplateFilters")
                    .GetVisualDescendants().OfType<Button>()
                    .ToArray();

                Assert.Equal(
                    [
                        StudioStarterLayouts.TopBottom, StudioStarterLayouts.LeftRight, StudioStarterLayouts.Overlay,
                        StudioStarterLayouts.Composite, StudioStarterLayouts.Frame,
                    ],
                    starters.GetVisualDescendants().OfType<StudioStarterTile>()
                        .Select(tile => ((StudioStarterOption)tile.DataContext!).Key));

                var verticalButton = filterButtons.Single(button =>
                    button.DataContext is GalleryTemplateFilterViewModel
                    {
                        Category: TemplateCategory.Vertical
                    });
                verticalButton.Command!.Execute(null);
                await DrainAsync(window, view);

                Assert.True(startersHeader.IsEffectivelyVisible);
                var filteredTiles = starters.GetVisualDescendants().OfType<StudioStarterTile>().ToArray();
                var singleTile    = Assert.Single(filteredTiles);
                Assert.Equal(StudioStarterLayouts.LeftRight, ((StudioStarterOption)singleTile.DataContext!).Key);

                var newButton = view.FindStudioControl<Button>("StudioNewButton")!;
                newButton.Flyout!.ShowAt(newButton);
                await DrainAsync(window, view);
                var flyoutPanel = (Control)((Flyout)newButton.Flyout).Content!;
                Assert.Equal(5, flyoutPanel.GetVisualDescendants().OfType<StudioStarterTile>().Count());
                newButton.Flyout.Hide();

                var searchBox = drawer.GetVisualDescendants().OfType<TextBox>()
                    .Single(control => control.Name == "StudioTemplateSearch");
                searchBox.Text = "nothing like it";
                await DrainAsync(window, view);

                Assert.False(startersHeader.IsEffectivelyVisible);
                Assert.False(starters.IsEffectivelyVisible);
                Assert.Empty(starters.GetVisualDescendants().OfType<StudioStarterTile>());
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Toolbar_delete_button_locks_for_built_in_draft_and_confirms_for_saved_user_template() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService("zh-CN", preferencePath: null);
            localization.Initialize();
            var userDocument = StudioTestFixtures.Document();
            var repository   = new ControlledStudioRepository(userDocument);
            var serializer   = new TemplateDocumentSerializer();
            using var studio = new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
                new StudioDraftFactory(serializer, new ApplicationConfigurationService(null, null)),
                new StudioStructureEditor(serializer), serializer, localization);
            var view   = new StudioView { DataContext = studio };
            var window = new Window { Content         = view, Width = 1280, Height = 780, ShowInTaskbar = false };
            try
            {
                window.Show();
                // 1. 内置模板副本：删除按钮存在且置灰锁定，显示内置不可删提示 Tooltip。
                studio.OpenDraft(studio.CreateLibraryDraft(StudioTestFixtures.Document(builtIn: true)));
                await DrainAsync(window, view);
                var deleteButton = view.FindStudioControl<Button>("StudioDeleteTemplateButton")!;
                var closeButton  = view.FindStudioControl<Button>("StudioCloseDraftButton")!;
                Assert.True(deleteButton.IsEffectivelyVisible);
                Assert.False(deleteButton.IsEffectivelyEnabled);
                Assert.Contains(":disabled", deleteButton.Classes);
                Assert.True(ToolTip.GetShowOnDisabled(deleteButton));
                Assert.Equal("内置模板与未保存副本不可删除。", ToolTip.GetTip(deleteButton));
                Assert.DoesNotContain("studio-close-draft", closeButton.Classes);
                Capture(view, "studio-toolbar-delete-disabled");

                // 2. 已保存用户模板：删除按钮启用，点击后居中确认框主按钮应用危险红色样式。
                studio.CloseDraftCommand.Execute(null);
                await studio.InitializeAsync(TestContext.Current.CancellationToken);
                await studio.OpenTemplateCommand.ExecuteAsync(Assert.Single(studio.LibraryEntries));
                await DrainAsync(window, view);
                Assert.True(deleteButton.IsEffectivelyEnabled);
                Assert.DoesNotContain(":disabled", deleteButton.Classes);
                Assert.Equal("删除模板", ToolTip.GetTip(deleteButton));
                Capture(view, "studio-toolbar-delete-enabled");

                deleteButton.Command!.Execute(null);
                await DrainAsync(window, view);
                Assert.True(studio.IsLibraryDialogOpen);
                Assert.True(studio.IsLibraryDelete);
                var confirmDelete = view.FindStudioControl<Button>("StudioConfirmLibraryButton")!;
                Assert.True(confirmDelete.IsEffectivelyVisible);
                Assert.Contains("studio-danger-confirm", confirmDelete.Classes);
                Capture(view, "studio-delete-current-dialog");

                await studio.ConfirmLibraryOperationCommand.ExecuteAsync(null);
                await DrainAsync(window, view);
                Assert.False(studio.IsModalOpen);
                Assert.False(studio.HasDraft);
                Assert.Equal(userDocument.TemplateId, repository.DeletedTemplateId);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Canvas_background_plan_b_and_segmented_tracks_behave_consistently() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService("zh-CN", preferencePath: null);
            localization.Initialize();
            using var studio = StudioMinimumLoopTests.CreateWorkspace();
            studio.LiveApplyDelay = TimeSpan.FromMilliseconds(1);
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));

            var view   = new StudioView { DataContext = studio };
            var window = new Window { Content = view, Width = 1280, Height = 780, ShowInTaskbar = false };
            try
            {
                window.Show();
                await DrainAsync(window, view);

                studio.SelectCanvasCommand.Execute(null);
                await DrainAsync(window, view);

                var layout = studio.LayoutPanel!;
                Assert.False(layout.HasChanges);
                Assert.False(studio.HasUnsavedChanges);

                var modeTrack   = view.FindStudioControl<Border>("StudioCanvasBackgroundMode")!;
                var solidBtn    = view.FindStudioControl<RadioButton>("StudioCanvasBackgroundSolid")!;
                var blurredBtn  = view.FindStudioControl<RadioButton>("StudioCanvasBackgroundBlurred")!;
                var colorField  = view.FindStudioControl<ColorField>("StudioCanvasBackgroundInput")!;
                var blurGroup   = view.FindStudioControl<Grid>("StudioCanvasBlurGroup")!;
                var blurSlider  = view.FindStudioControl<Slider>("StudioCanvasBlurSlider")!;
                var blurEditor  = view.FindStudioControl<SliderValueEditor>("StudioCanvasBlurValueInput")!;
                var photoRadius = view.FindStudioControl<UnitNumberField>("StudioPhotoRadiusInput")!;

                Assert.Contains("segment-track", modeTrack.Classes);
                Assert.Contains("inspector-segment", solidBtn.Classes);
                Assert.Contains("inspector-segment", blurredBtn.Classes);
                Assert.True(solidBtn.IsChecked == true);
                Assert.True(colorField.IsEffectivelyVisible);
                Assert.False(blurGroup.IsEffectivelyVisible);

                var photoRadiusTopBefore = photoRadius.TranslatePoint(default, view)!.Value.Y;

                // 切换为模糊照片：同位参数行高度不变，照片圆角位置不跳动。
                blurredBtn.Command!.Execute(null);
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.True(blurredBtn.IsChecked == true);
                Assert.False(colorField.IsEffectivelyVisible);
                Assert.True(blurGroup.IsEffectivelyVisible);
                Assert.Equal(50d, blurSlider.Value);
                Assert.Equal("50%", blurEditor.DisplayText);
                Assert.Equal(photoRadiusTopBefore, photoRadius.TranslatePoint(default, view)!.Value.Y, 0.5);

                // 滑块调整模糊度
                blurSlider.Value = 72d;
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.Equal("72%", blurEditor.DisplayText);
                Assert.Equal(72d, Assert.IsType<BlurredPhotoBackground>(studio.ActiveDraft!.WorkingDefinition.Background).Blur);

                // 数值编辑提交模糊度
                Assert.True(blurEditor.BeginEdit());
                blurEditor.DraftText = "65";
                Assert.True(blurEditor.CommitEdit());
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.Equal(65d, blurSlider.Value);
                Assert.Equal("65%", blurEditor.DisplayText);
                Assert.Equal(65d, Assert.IsType<BlurredPhotoBackground>(studio.ActiveDraft.WorkingDefinition.Background).Blur);

                // 双击滑块复位 50%
                blurSlider.RaiseEvent(new PointerPressedEventArgs(
                    blurSlider,
                    new Pointer(0, PointerType.Mouse, true),
                    blurSlider,
                    default,
                    0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                    KeyModifiers.None,
                    2));
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.Equal(50d, blurSlider.Value);
                Assert.Equal("50%", blurEditor.DisplayText);
                Assert.Equal(50d, Assert.IsType<BlurredPhotoBackground>(studio.ActiveDraft.WorkingDefinition.Background).Blur);

                // 切回纯色并编辑 ColorField
                solidBtn.Command!.Execute(null);
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.True(colorField.IsEffectivelyVisible);
                Assert.False(blurGroup.IsEffectivelyVisible);
                Assert.Equal(photoRadiusTopBefore, photoRadius.TranslatePoint(default, view)!.Value.Y, 0.5);

                colorField.HexInput.Text = "224466";
                Assert.True(colorField.CommitHex());
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.Equal("#FF224466", Assert.IsType<SolidBackground>(studio.ActiveDraft.WorkingDefinition.Background).Color);

                // 导出表单分段控件改用 Border.segment-track，无 inspector-segmented 残留
                using var exportServices = new ServiceCollection()
                    .AddWatermarkApplication()
                    .AddSingleton<ILocalizationService>(localization)
                    .AddSingleton(new ApplicationConfigurationService(null, null))
                    .BuildServiceProvider();
                var workspace  = exportServices.GetRequiredService<WorkspaceViewModel>();
                var exportView = new ExportSettingsFormView { DataContext = workspace.Gallery.Session.OutputEditor };
                window.Content = exportView;
                Arrange(window, exportView);
                var formatTrack = Assert.Single(exportView.GetVisualDescendants().OfType<Border>(),
                    border => border.Classes.Contains("segment-track"));
                var formatButtons = formatTrack.GetVisualDescendants().OfType<RadioButton>().ToArray();
                Assert.True(formatButtons.Length >= 2);
                Assert.All(formatButtons, radio => Assert.Contains("inspector-segment", radio.Classes));
                Assert.DoesNotContain(exportView.GetVisualDescendants().OfType<Control>(),
                    control => control.Classes.Contains("inspector-segmented"));
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Studio_inspector_uses_standard_label_column_tiers_and_split_subviews() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService("zh-CN", preferencePath: null);
            localization.Initialize();
            using var studio = StudioMinimumLoopTests.CreateWorkspace();
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));

            var view   = new StudioView { DataContext = studio };
            var window = new Window { Content = view, Width = 1280, Height = 780, ShowInTaskbar = false };
            try
            {
                window.Show();
                await DrainAsync(window, view);

                Assert.Single(view.GetVisualDescendants().OfType<StudioOutlinePaneView>());
                var canvasInspector = Assert.Single(view.GetVisualDescendants().OfType<StudioCanvasInspectorView>());
                Assert.Single(view.GetVisualDescendants().OfType<StudioObjectInspectorView>());

                // 整体布局面板：统一 72px 标签基线，所有右侧输入/复合控件与背景分段右对齐
                studio.SelectCanvasCommand.Execute(null);
                await DrainAsync(window, view);

                Assert.Null(view.FindControl<Grid>("StudioCanvasSettingsGrid"));
                var canvasSettings = view.FindStudioControl<Grid>("StudioCanvasSettingsGrid")!;
                Assert.Equal(new GridLength(72), canvasSettings.ColumnDefinitions[0].Width);

                var detailsExpander = view.FindStudioControl<Expander>("StudioTemplateDetails")!;
                detailsExpander.IsExpanded = true;
                await DrainAsync(window, view);
                var detailsGrid = Assert.IsType<Grid>(detailsExpander.Content);
                Assert.Equal(new GridLength(72), detailsGrid.ColumnDefinitions[0].Width);

                // Studio 检查器正向双轨对齐：TemplateDetails 手风琴零负边距、6px 圆角热区、50%,50% 折叠箭头且左右溢出主轴 6px
                var detailsHeader = detailsExpander.GetVisualDescendants().OfType<ToggleButton>()
                    .First(toggle => toggle.Name == "ExpanderHeader");
                var detailsSurface = detailsHeader.GetVisualDescendants().OfType<Border>()
                    .First(border => border.Name == "PART_HeaderSurface");
                var detailsDivider = detailsExpander.GetVisualDescendants().OfType<Border>()
                    .First(border => border.Name == "PART_TopDivider");
                var detailsChevron = detailsHeader.GetVisualDescendants().OfType<PathIcon>()
                    .First(icon => icon.Name == "PART_ExpandChevron");
                Assert.Equal(0.0, detailsHeader.Margin.Left, 0.1);
                Assert.Equal(0.0, detailsHeader.Margin.Right, 0.1);
                Assert.True(detailsHeader.CornerRadius.TopLeft >= 6.0);
                Assert.Equal(HorizontalAlignment.Stretch, detailsHeader.HorizontalContentAlignment);
                Assert.Equal(RelativePoint.Center, detailsChevron.RenderTransformOrigin);
                var templateNameInput = view.FindStudioControl<TextBox>("StudioTemplateNameInput")!;
                Assert.Equal(6.0,
                    detailsDivider.TranslatePoint(default, canvasInspector)!.Value.X -
                    detailsSurface.TranslatePoint(default, canvasInspector)!.Value.X,
                    1.0);
                Assert.Equal(6.0,
                    detailsSurface.TranslatePoint(new Point(detailsSurface.Bounds.Width, 0), canvasInspector)!.Value.X -
                    templateNameInput.TranslatePoint(new Point(templateNameInput.Bounds.Width, 0), canvasInspector)!.Value.X,
                    1.0);

                studio.LayoutPanel!.BottomEdge.SelectCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.True(studio.LayoutPanel.IsInfoBar);
                double RightEdgeX(Control control) =>
                    control.TranslatePoint(new Point(control.Bounds.Width, 0), canvasInspector)!.Value.X;
                var bgRight      = RightEdgeX(view.FindStudioControl<Control>("StudioCanvasBackgroundMode")!);
                var radiusInput  = view.FindStudioControl<UnitNumberField>("StudioPhotoRadiusInput")!;
                var shadowInput  = view.FindStudioControl<UnitNumberField>("StudioPhotoShadowInput")!;
                Assert.Equal(bgRight, RightEdgeX(shadowInput), 1.0);
                Assert.True(RightEdgeX(radiusInput) < RightEdgeX(shadowInput));
                var barGroup = view.FindStudioControl<StackPanel>("StudioEdgeBarGroup")!;
                var barGrids = barGroup.Children.OfType<Grid>().ToArray();
                Assert.Equal(4, barGrids.Length);
                Assert.All(barGrids, grid => Assert.Equal(new GridLength(72), grid.ColumnDefinitions[0].Width));
                Assert.Equal(bgRight, RightEdgeX(view.FindStudioControl<SizeModeEditor>("StudioEdgeBarThicknessInput")!), 1.0);
                var barMax = view.FindStudioControl<UnitNumberField>("StudioEdgeBarMaxInput")!;
                Assert.Equal(bgRight, RightEdgeX(barMax), 1.0);
                Assert.Equal(bgRight, RightEdgeX(view.FindStudioControl<UnitNumberField>("StudioEdgeInsetYInput")!), 1.0);

                studio.LayoutPanel.TopEdge.SelectCommand.Execute(null);
                studio.LayoutPanel.SetBorderCommand.Execute(null);
                await DrainAsync(window, view);
                // 四边示意图：上、下边解除全局 32px 定高并按内容自适应，两行文字在边框与内边距内垂直对称居中不贴底；左、右边维持 92px
                void AssertHorizontalEdgeCentered(Button edge)
                {
                    Assert.True(double.IsNaN(edge.Height));
                    Assert.True(edge.Bounds.Height >= 48.0);
                    var stack     = Assert.IsType<StackPanel>(edge.Content);
                    var origin    = stack.TranslatePoint(default, edge)!.Value;
                    var topGap    = origin.Y;
                    var bottomGap = edge.Bounds.Height - (origin.Y + stack.Bounds.Height);
                    Assert.True(topGap >= edge.BorderThickness.Top + edge.Padding.Top - 0.5);
                    Assert.True(bottomGap >= edge.BorderThickness.Bottom + edge.Padding.Bottom - 0.5);
                    Assert.InRange(Math.Abs(topGap - bottomGap), 0.0, 1.5);
                }

                AssertHorizontalEdgeCentered(view.FindStudioControl<Button>("StudioLayoutEdgeTop")!);
                AssertHorizontalEdgeCentered(view.FindStudioControl<Button>("StudioLayoutEdgeBottom")!);
                Assert.Equal(92.0, view.FindStudioControl<Button>("StudioLayoutEdgeLeft")!.Bounds.Height, 0.5);
                Assert.Equal(92.0, view.FindStudioControl<Button>("StudioLayoutEdgeRight")!.Bounds.Height, 0.5);

                var borderGroup = view.FindStudioControl<StackPanel>("StudioEdgeBorderGroup")!;
                var borderGrid  = borderGroup.Children.OfType<Grid>().First();
                Assert.Equal(new GridLength(72), borderGrid.ColumnDefinitions[0].Width);
                Assert.Equal(bgRight, RightEdgeX(view.FindStudioControl<UnitNumberField>("StudioEdgeBorderThicknessInput")!), 1.0);
                Assert.Null(view.FindStudioControl<Control>("StudioEdgeBorderColorInput"));
                studio.UndoCommand.Execute(null);
                await DrainAsync(window, view);

                // 信息条根与 Logo / Spacer / 线条：统一 72px 单列标签宽，检查器标题与启用开关遵循正向双轨
                studio.SelectedNode = studio.RootNodes[0];
                await DrainAsync(window, view);
                var inspectorTitle = view.FindStudioControl<TextBlock>("StudioInspectorTitle")!;
                var enabledToggle  = view.FindStudioControl<ToggleButton>("StudioNodeEnabledToggle")!;
                var nodeNameInput  = view.FindStudioControl<TextBox>("StudioNodeNameInput")!;
                Assert.Equal(0.0, enabledToggle.Margin.Right, 0.1);
                Assert.Equal(
                    nodeNameInput.TranslatePoint(default, view)!.Value.X,
                    inspectorTitle.TranslatePoint(default, view)!.Value.X,
                    1.0);
                Assert.Equal(6.0,
                    enabledToggle.TranslatePoint(new Point(enabledToggle.Bounds.Width, 0), view)!.Value.X -
                    nodeNameInput.TranslatePoint(new Point(nodeNameInput.Bounds.Width, 0), view)!.Value.X,
                    1.0);
                Assert.Null(view.FindStudioControl<Control>("StudioBarBackgroundInput"));

                studio.AddLogoCommand.Execute(null);
                await DrainAsync(window, view);
                var logoGrid = Assert.IsType<Grid>(view.FindStudioControl<Control>("StudioLogoSourceInput")!.Parent);
                Assert.Equal(new GridLength(72), logoGrid.ColumnDefinitions[0].Width);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Studio_photo_info_tab_keeps_built_in_sample_read_only_and_allows_editing_custom_photo() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var services = new ServiceCollection()
                .AddWatermarkApplication()
                .AddSingleton<ApplicationConfigurationService>(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();
            using var studio = services.GetRequiredService<StudioWorkspaceViewModel>();
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
            await studio.PreviewWork;

            // 默认样张可见完整 EXIF 且可复制，但处于只读锁定态、禁止编辑与批量修改
            Assert.True(studio.IsPreviewSample);
            Assert.True(studio.ImageData.HasFields);
            Assert.True(studio.ImageData.CanCopy);
            Assert.True(studio.ImageData.IsReadOnlyLocked);
            Assert.True(studio.ImageData.HasReadOnlyNotice);
            Assert.False(studio.ImageData.CanEdit);
            Assert.False(studio.ImageData.BeginEditCommand.CanExecute(null));
            Assert.False(studio.ImageData.AllowBatchEdit);

            // 切换到自定义照片后解锁编辑，修改作者与 GPS 实时生效并支持恢复原图 EXIF
            var customPhoto = Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");
            await studio.SetPreviewPhotoAsync(customPhoto, TestContext.Current.CancellationToken);
            Assert.False(studio.IsPreviewSample);
            Assert.False(studio.ImageData.IsReadOnlyLocked);
            Assert.True(studio.ImageData.CanEdit);
            Assert.True(studio.ImageData.BeginEditCommand.CanExecute(null));

            studio.ImageData.BeginEditCommand.Execute(null);
            studio.ImageData.Draft!.ArtistText         = "Studio Designer";
            studio.ImageData.Draft.GpsCoordinatesText  = "30.5728, 104.0668";
            studio.ImageData.CompleteEditCommand.Execute(null);
            await studio.PreviewWork;

            Assert.True(studio.ImageData.HasCurrentOverride);
            var localization = services.GetRequiredService<ILocalizationService>();
            var artistLabel  = localization.Get("ImageData_LabelArtist", "Author");
            var gpsLabel     = localization.Get("ImageData_LabelGps", "GPS");
            Assert.Equal("Studio Designer",
                Assert.Single(studio.ImageData.Fields, f => f.Label == artistLabel).Value);
            Assert.Equal("30.5728° N, 104.0668° E",
                Assert.Single(studio.ImageData.Fields, f => f.Label == gpsLabel).Value);

            studio.ImageData.ResetCurrentCommand.Execute(null);
            await studio.PreviewWork;
            Assert.False(studio.ImageData.HasCurrentOverride);
        });

    [Fact]
    public Task Studio_workspace_sidebars_match_gallery_splitters_and_reset_on_double_click() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService("zh-CN", preferencePath: null);
            localization.Initialize();
            using var studio = StudioMinimumLoopTests.CreateWorkspace();
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));

            var view   = new StudioView { DataContext = studio };
            var window = new Window { Content = view, Width = 1280, Height = 780, ShowInTaskbar = false };
            try
            {
                window.Show();
                await DrainAsync(window, view);

                var grid = view.FindControl<Grid>("StudioWorkspaceGrid")!;
                Assert.Equal(5, grid.ColumnDefinitions.Count);
                Assert.Equal(280d, grid.ColumnDefinitions[0].ActualWidth, 1d);
                Assert.Equal(200d, grid.ColumnDefinitions[0].MinWidth, 1d);
                Assert.Equal(400d, grid.ColumnDefinitions[0].MaxWidth, 1d);
                Assert.True(grid.ColumnDefinitions[2].ActualWidth >= 320d);
                Assert.Equal(320d, grid.ColumnDefinitions[2].MinWidth, 1d);
                Assert.Equal(300d, grid.ColumnDefinitions[4].ActualWidth, 1d);
                Assert.Equal(260d, grid.ColumnDefinitions[4].MinWidth, 1d);
                Assert.Equal(420d, grid.ColumnDefinitions[4].MaxWidth, 1d);

                var outlinePane   = view.FindControl<StudioOutlinePaneView>("StudioOutlinePane")!;
                var inspectorPane = view.FindControl<Border>("StudioInspectorPane")!;
                var leftSplitter  = view.FindControl<GridSplitter>("StudioLeftSplitter")!;
                var rightSplitter = view.FindControl<GridSplitter>("StudioRightSplitter")!;
                var startPage     = view.FindControl<Border>("StudioStartPage")!;
                var drawer        = view.FindControl<Border>("StudioTemplateDrawer")!;

                // 两侧边框交由 GridSplitter 呈现，不再叠加静态 1px 边线。
                var outlineBorder = Assert.IsType<Border>(outlinePane.Content);
                Assert.Equal(new Thickness(0), outlineBorder.BorderThickness);
                Assert.Equal(new Thickness(0), inspectorPane.BorderThickness);

                // 开始页与模板抽屉跨满 5 列且层级高于分隔条。
                Assert.Equal(5, Grid.GetColumnSpan(startPage));
                Assert.Equal(5, Grid.GetColumnSpan(drawer));
                Assert.True(startPage.ZIndex > leftSplitter.ZIndex);
                Assert.True(drawer.ZIndex > leftSplitter.ZIndex);

                var outlineOrigin   = outlinePane.TranslatePoint(default, grid)!.Value;
                var inspectorOrigin = inspectorPane.TranslatePoint(default, grid)!.Value;
                foreach (var splitter in new[] { leftSplitter, rightSplitter })
                {
                    Assert.Contains("workspace-splitter", splitter.Classes);
                    Assert.Equal(5d, splitter.MinWidth, 0.5d);
                    Assert.Equal(new Thickness(2, 0), splitter.Padding);
                    var innerLine = splitter.GetVisualDescendants().OfType<Border>()
                        .Last(border => border.GetVisualParent() is Border);
                    var lineOrigin = innerLine.TranslatePoint(default, grid)!.Value;
                    Assert.Equal(1d, innerLine.Bounds.Width, 0.5d);
                    Assert.Equal(0d, lineOrigin.Y, 0.5d);
                    Assert.Equal(grid.Bounds.Height, lineOrigin.Y + innerLine.Bounds.Height, 0.5d);
                    if (ReferenceEquals(splitter, leftSplitter))
                    {
                        Assert.Equal(outlineOrigin.X + outlinePane.Bounds.Width, lineOrigin.X, 0.5d);
                    }
                    else
                    {
                        Assert.Equal(inspectorOrigin.X, lineOrigin.X + innerLine.Bounds.Width, 0.5d);
                    }
                }

                // 调整两侧宽度后双击分隔条应分别复位到默认宽度 280px / 300px。
                grid.ColumnDefinitions[0].Width = new GridLength(220d, GridUnitType.Pixel);
                grid.ColumnDefinitions[4].Width = new GridLength(390d, GridUnitType.Pixel);
                await DrainAsync(window, view);
                Assert.Equal(220d, grid.ColumnDefinitions[0].ActualWidth, 1d);
                Assert.Equal(390d, grid.ColumnDefinitions[4].ActualWidth, 1d);

                var leftDouble = new PointerPressedEventArgs(
                    leftSplitter, new Pointer(0, PointerType.Mouse, true), leftSplitter, default, 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                    KeyModifiers.None, 2);
                leftSplitter.RaiseEvent(leftDouble);
                Assert.True(leftDouble.Handled);

                var rightDouble = new PointerPressedEventArgs(
                    rightSplitter, new Pointer(0, PointerType.Mouse, true), rightSplitter, default, 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                    KeyModifiers.None, 2);
                rightSplitter.RaiseEvent(rightDouble);
                Assert.True(rightDouble.Handled);

                await DrainAsync(window, view);
                Assert.Equal(280d, grid.ColumnDefinitions[0].ActualWidth, 1d);
                Assert.Equal(300d, grid.ColumnDefinitions[4].ActualWidth, 1d);
            }
            finally
            {
                view.DataContext = null;
                window.Close();
            }
        });

    [Fact]
    public Task Studio_preview_toolbar_uses_surface_backdrop_so_centre_mode_track_matches_other_segment_tracks() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService("zh-CN", preferencePath: null);
            localization.Initialize();
            var themeService = ThemeService.CreateInMemory();
            themeService.Initialize();
            using var studio = StudioMinimumLoopTests.CreateWorkspace();
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));

            var view   = new StudioView { DataContext = studio };
            var window = new Window { Content = view, Width = 1280, Height = 780, ShowInTaskbar = false };
            try
            {
                window.Show();
                await DrainAsync(window, view);
                studio.SelectCanvasCommand.Execute(null);
                await DrainAsync(window, view);

                var previewToolbar = view.FindStudioControl<Border>("StudioPreviewToolbar")!;
                var centreMode     = view.FindStudioControl<Border>("StudioCentreMode")!;
                var inspectorTrack = view.FindStudioControl<Border>("StudioCanvasBackgroundMode")!;

                Assert.Contains("segment-track", centreMode.Classes);
                Assert.Contains("segment-track", inspectorTrack.Classes);

                foreach (var builtIn in BuiltInThemes.All)
                {
                    themeService.SetActiveTheme(builtIn.Id);
                    foreach (var mode in new[] { ApplicationTheme.Light, ApplicationTheme.Dark })
                    {
                        themeService.SetTheme(mode);
                        await DrainAsync(window, view);

                        var expected        = ThemeService.BuildPalette(builtIn, mode);
                        var toolbarColor    = Assert.IsAssignableFrom<ISolidColorBrush>(previewToolbar.Background).Color;
                        var centreTrackColor = Assert.IsAssignableFrom<ISolidColorBrush>(centreMode.Background).Color;
                        var otherTrackColor = Assert.IsAssignableFrom<ISolidColorBrush>(inspectorTrack.Background).Color;

                        Assert.Equal(ToAvaloniaColor(expected.BackgroundSurface), toolbarColor);
                        Assert.Equal(ToAvaloniaColor(expected.BackgroundMuted), centreTrackColor);
                        Assert.Equal(otherTrackColor, centreTrackColor);

                        var deltaL = Math.Abs(
                            PerceptualColor.FromSrgb(centreTrackColor.R, centreTrackColor.G, centreTrackColor.B).L -
                            PerceptualColor.FromSrgb(toolbarColor.R, toolbarColor.G, toolbarColor.B).L);
                        Assert.True(deltaL >= 0.04d,
                            $"{builtIn.Id} ({mode}) StudioCentreMode vs StudioPreviewToolbar deltaL={deltaL:F3} < 0.04");

                        if (builtIn.Id == BuiltInThemes.ClassicThemeId)
                        {
                            Capture(view, mode == ApplicationTheme.Light
                                ? "studio-centre-mode-light"
                                : "studio-centre-mode-dark");
                        }
                    }
                }
            }
            finally
            {
                view.DataContext = null;
                window.Close();
                themeService.ResetToDefault();
            }
        });

    private static Color ToAvaloniaColor(ArgbColor color) =>
        Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);

    private static void AssertChevronCenter(Control host, PathIcon chevron)
    {
        var viewbox = chevron.GetVisualDescendants().OfType<Viewbox>().Single();
        Assert.Equal(16.0, viewbox.Bounds.Width, 0.5);
        Assert.Equal(16.0, viewbox.Bounds.Height, 0.5);
        var origin = viewbox.TranslatePoint(default, host)!.Value;
        var fromRight = host.Bounds.Width - (origin.X + viewbox.Bounds.Width / 2.0);
        Assert.Equal(15.0, fromRight, 0.5);
    }

    private static double ChevronCenterX(PathIcon chevron, Visual relativeTo)
    {
        var viewbox = chevron.GetVisualDescendants().OfType<Viewbox>().Single();
        return viewbox.TranslatePoint(default, relativeTo)!.Value.X + viewbox.Bounds.Width / 2.0;
    }

    internal static async Task DrainAsync(Window window, Control view)
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
        }, DispatcherPriority.Background);
        Arrange(window, view);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
        }, DispatcherPriority.Background);
        Arrange(window, view);
    }

    internal static void Arrange(Window window, Control content)
    {
        window.Measure(new Size(1280, 780));
        window.Arrange(new Rect(0, 0, 1280, 780));
        window.UpdateLayout();
        content.Measure(new Size(1280, 780));
        content.Arrange(new Rect(0, 0, 1280, 780));
        content.UpdateLayout();
    }

    internal static void Capture(Visual view, string name)
    {
        var directory = Environment.GetEnvironmentVariable("PARERGON_STUDIO_REVIEW_DIRECTORY");
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        using var bitmap = new RenderTargetBitmap(new PixelSize(1280, 780));
        bitmap.Render(view);
        bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
