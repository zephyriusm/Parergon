using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Templates.Studio;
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
                Assert.True(view.FindControl<Button>("StudioNewButton")!.IsEffectivelyVisible);
                Assert.True(view.FindControl<Button>("StudioTemplatesButton")!.IsEffectivelyVisible);
                var closeDraft = view.FindControl<Button>("StudioCloseDraftButton")!;
                Assert.True(closeDraft.IsEffectivelyVisible);
                Assert.Same(studio.CloseDraftCommand, closeDraft.Command);
                var deleteTemplate = view.FindControl<Button>("StudioDeleteTemplateButton")!;
                Assert.True(deleteTemplate.IsEffectivelyVisible);
                Assert.True(deleteTemplate.IsEffectivelyEnabled);
                Assert.Same(studio.DeleteCurrentTemplateCommand, deleteTemplate.Command);
                Assert.True(ToolTip.GetShowOnDisabled(deleteTemplate));
                var status = view.FindControl<TextBlock>("StudioDraftState")!;
                Assert.Equal(studio.DraftStateText, status.Text);
                var savedStatus = status.Text;
                var more        = view.FindControl<Button>("StudioMoreActionsButton")!;
                more.Flyout!.ShowAt(more);
                await DrainAsync(window, view);
                var menu = Assert.IsType<MenuFlyout>(more.Flyout);
                Assert.Equal(2, menu.Items.Count);
                Assert.Same(studio.SaveAsCommand, Assert.IsType<MenuItem>(menu.Items[0]).Command);
                Assert.Same(studio.SaveCopyCommand, Assert.IsType<MenuItem>(menu.Items[1]).Command);
                menu.Hide();

                studio.MetadataName = "";
                Assert.True(studio.HasPendingInputs);
                Assert.NotEqual(savedStatus, status.Text);
                Assert.False(studio.TryApplyInputs());
                await DrainAsync(window, view);
                Assert.True(studio.CanLocateError);
                Assert.True(view.FindControl<Expander>("StudioTemplateDetails")!.IsExpanded);
                var name = view.FindControl<TextBox>("StudioTemplateNameInput")!;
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
                var saveNameInput = view.FindControl<TextBox>("StudioSaveNameInput")!;
                Assert.True(saveNameInput.IsEffectivelyVisible);
                Assert.Equal("Untitled template", saveNameInput.Text);
                Capture(view, "studio-naming-dialog");
                studio.CancelDialogCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.False(studio.IsNamingDialogOpen);

                var titleButton = view.FindControl<Button>("StudioToolbarTitleButton")!;
                var titleInput  = view.FindControl<TextBox>("StudioToolbarTitleInput")!;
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

                Assert.False(view.FindControl<Expander>("StudioTemplateDetails")!.IsExpanded);
                Assert.NotSame(view.FindControl<TextBox>("StudioTemplateNameInput"),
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
            bool Shown(string name) => view.FindControl<Control>(name)!.IsEffectivelyVisible;
            try
            {
                window.Show();
                // No tabs, no box group and no full inspector.
                Assert.Null(view.FindControl<TabControl>("StudioInspectorTabs"));
                Assert.Null(view.FindControl<Expander>("StudioBoxGroup"));
                Assert.Null(view.FindControl<Expander>("StudioFullInspector"));
                // The centre switches between the info bar and the finished photo; there is no PPI input.
                Assert.True(Shown("StudioCentreMode"));
                Assert.Null(view.FindControl<TextBox>("StudioPreviewPpiInput"));

                studio.SelectedNode = studio.RootNodes[0].Children[0];
                await DrainAsync(window, view);
                Assert.True(Shown("StudioNodeNameInput") && Shown("StudioTextStyleGroup") && Shown("StudioMoreGroup"));
                Assert.False(view.FindControl<Expander>("StudioMoreGroup")!.IsExpanded);
                Assert.Contains(view.FindControl<Expander>("StudioMoreGroup")!,
                    view.FindControl<Control>("StudioLabelModeInput")!.GetLogicalAncestors());
                // Alignment moves the lines inside the text's box. This text is as wide as its line, so there is none
                // to offer and italic takes the left half; a width of its own brings the alignment back.
                Assert.False(studio.TextStyleEditor!.ShowsAlignment || Shown("StudioStyleAlign"));
                Assert.True(Shown("StudioStyleItalic"));
                Assert.Equal(view.FindControl<Control>("StudioStyleLineHeight")!.TranslatePoint(default, view)!.Value.X,
                    view.FindControl<Control>("StudioStyleItalic")!.TranslatePoint(default, view)!.Value.X, 3.0);
                studio.ObjectPanel!.WidthMode =
                    studio.ObjectPanel.WidthOptions.Single(option => option.Value == StudioObjectPanelViewModel.Fill);
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.False(studio.HasError, studio.ErrorMessage);
                Assert.True(studio.TextStyleEditor!.ShowsAlignment);
                // The colour is one field: the swatch for the picker and the value beside it, on the row of the size and the alignment.
                var colour = view.FindControl<ColorField>("StudioStyleColor")!;
                Assert.True(Shown("StudioStyleColor") && Shown("StudioStyleAlign"));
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
                Assert.Equal("2255AA", view.FindControl<ColorField>("StudioStyleColor")!.HexInput.Text);
                Assert.True(view.FindControl<Control>("StudioStyleAlign")!.Bounds.Width >= 80);
                // Font across the panel; then weight | size, line height | colour, alignment | italic in equal halves.
                Assert.Null(view.FindControl<Control>("StudioStyleBold"));
                var family = view.FindControl<ComboBox>("StudioStyleFamily")!;
                var weight = view.FindControl<ComboBox>("StudioStyleWeight")!;
                var size   = view.FindControl<FontSizeEditor>("StudioStyleFontSize")!;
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
                var lineHeight = view.FindControl<TextBox>("StudioStyleLineHeight")!;
                var alignment  = view.FindControl<Control>("StudioStyleAlign")!;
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
                Assert.Equal(Top(alignment), Top(view.FindControl<Control>("StudioStyleItalic")!), 3.0);
                Assert.Equal(weight.Bounds.Width, size.Bounds.Width, 1.0);
                Assert.Equal(lineHeight.Bounds.Width, colour.Bounds.Width, 1.0);
                Assert.Equal(lineHeight.Bounds.Width, alignment.Bounds.Width, 1.0);
                Assert.Equal(Left(family), Left(weight), 1.0);
                Assert.Equal(family.Bounds.Width, weight.Bounds.Width + 8 + size.Bounds.Width, 1.0);
                // Six hex digits still fit in the half-width colour field.
                Assert.True(colour.HexInput.Bounds.Width > 0 && colour.Bounds.Width >= 96);
                Assert.False(Shown("StudioLogoSourceInput") || Shown("StudioLogoSizeInput") ||
                             Shown("StudioLineLengthInput") || Shown("StudioBoxWidthMode"));
                view.FindControl<Expander>("StudioMoreGroup")!.IsExpanded = true;
                await DrainAsync(window, view);
                // A text has a size and what it does when empty; there is no “shown when” condition and nothing about overflow.
                Assert.True(Shown("StudioLabelModeInput") && Shown("StudioSizeWidthMode") &&
                            Shown("StudioSizeHeightMode") && Shown("StudioWhenEmptyInput"));
                Assert.Null(view.FindControl<Control>("StudioVisibleFieldInput"));
                Assert.False(Shown("StudioOverflowInput") || Shown("StudioPaddingXInput"));
                var labelModeControl      = view.FindControl<Control>("StudioLabelModeInput")!;
                var sizeWidthModeControl  = view.FindControl<Control>("StudioSizeWidthMode")!;
                var sizeHeightModeControl = view.FindControl<Control>("StudioSizeHeightMode")!;
                var whenEmptyControl      = view.FindControl<Control>("StudioWhenEmptyInput")!;
                Assert.Equal(labelModeControl.Bounds.Width, sizeWidthModeControl.Bounds.Width, 1.0);
                Assert.Equal(labelModeControl.Bounds.Width, sizeHeightModeControl.Bounds.Width, 1.0);
                Assert.Equal(labelModeControl.Bounds.Width, whenEmptyControl.Bounds.Width, 1.0);
                var moreGroup = view.FindControl<Expander>("StudioMoreGroup")!;
                var moreHeader = Assert.Single(moreGroup.GetVisualDescendants().OfType<ToggleButton>(), button =>
                    button.Name == "ExpanderHeader" &&
                    ReferenceEquals(button.GetVisualAncestors().OfType<Expander>().First(), moreGroup));
                var moreHeaderContainer = Assert.IsType<LayoutTransformControl>(moreHeader.GetVisualParent());
                Assert.True(moreHeader.Bounds.X >= 0, $"ExpanderHeader clipped on left: X={moreHeader.Bounds.X}");
                Assert.True(moreHeader.Bounds.Right <= moreHeaderContainer.Bounds.Width + 0.5,
                    $"ExpanderHeader clipped on right: Right={moreHeader.Bounds.Right}, ContainerWidth={moreHeaderContainer.Bounds.Width}");
                Assert.True(moreHeader.CornerRadius.TopLeft >= 6,
                    $"Expected rounded header corner, got {moreHeader.CornerRadius}");
                Assert.Equal(8, moreHeader.Padding.Left, 0.5);
                Assert.Equal(8, moreHeader.Padding.Right, 0.5);
                var moreHeaderText = Assert.Single(moreHeader.GetVisualDescendants().OfType<TextBlock>(), text =>
                    text.IsVisible && !string.IsNullOrEmpty(text.Text));
                Assert.Equal(Left(labelModeControl), Left(moreHeaderText), 1.0);
                Assert.Equal(Left(labelModeControl) - 8, Left(moreHeader), 1.0);
                Assert.Equal(Left(sizeHeightModeControl) + sizeHeightModeControl.Bounds.Width + 8,
                    Left(moreHeader) + moreHeader.Bounds.Width, 1.0);
                Capture(view, "studio-panel-text");
                ((IPseudoClasses)moreHeader.Classes).Set(":pointerover", true);
                await DrainAsync(window, view);
                Capture(view, "studio-panel-more-hover");
                ((IPseudoClasses)moreHeader.Classes).Set(":pointerover", false);
                await DrainAsync(window, view);

                studio.AddLogoCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.True(Shown("StudioLogoSourceInput") && Shown("StudioLogoTintInput") &&
                            Shown("StudioLogoSizeInput") && Shown("StudioLogoOpacityInput"));
                Assert.False(Shown("StudioTextStyleGroup") || Shown("StudioLabelModeInput") ||
                             Shown("StudioSizeWidthMode") || Shown("StudioBoxWidthMode") ||
                             Shown("StudioBoxHeightMode") || Shown("StudioLineLengthInput"));
                var logoSource  = view.FindControl<Control>("StudioLogoSourceInput")!;
                var logoTint    = view.FindControl<LogoTintEditor>("StudioLogoTintInput")!;
                var logoOpacity = view.FindControl<Control>("StudioLogoOpacityInput")!;
                var logoSize    = view.FindControl<Control>("StudioLogoSizeInput")!;
                foreach (var control in new Control[] { logoTint, logoOpacity, logoSize })
                {
                    Assert.Equal(logoSource.Bounds.Width, control.Bounds.Width, 1.0);
                    Assert.Equal(Left(logoSource) + logoSource.Bounds.Width, Left(control) + control.Bounds.Width, 1.0);
                }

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
                Assert.True(
                    logoTintTyped.Bounds.Width <= logoTintTyped.GetVisualAncestors()
                        .OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().First().Bounds.Width,
                    $"The logo tint hex value is {logoTintTyped.Bounds.Width} wide.");
                Capture(view, "studio-panel-logo-solid");

                studio.AddRuleCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.True(Shown("StudioLineLengthInput") && Shown("StudioLineThicknessInput") &&
                            Shown("StudioLineColorInput"));
                Assert.False(Shown("StudioLogoSourceInput") || Shown("StudioLogoSizeInput") ||
                             Shown("StudioBoxWidthMode") || Shown("StudioTextStyleGroup"));
                Capture(view, "studio-panel-line");

                studio.AddSpacerCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.True(Shown("StudioBoxWidthMode") && Shown("StudioBoxHeightMode"));
                Assert.False(Shown("StudioLogoSourceInput") || Shown("StudioLogoSizeInput") ||
                             Shown("StudioLineLengthInput"));
                Capture(view, "studio-panel-spacer");

                studio.SelectedNode = studio.RootNodes[0];
                await DrainAsync(window, view);
                Assert.True(Shown("StudioInfoBarGroup") && Shown("StudioInfoBarSizeSummary") &&
                            Shown("StudioEditInWholeLayoutButton"));
                Assert.False(Shown("StudioCardSwitch") || Shown("StudioSizeWidthMode"));
                // Left–right and up–down each have their own row of buttons; a row cannot be stretched sideways.
                Assert.True(Shown("StudioPaddingXInput") && Shown("StudioPaddingYInput") &&
                            Shown("StudioAlignHorizontal") && Shown("StudioAlignVertical"));
                Assert.True(Shown("StudioAlignStretchHeight") && !Shown("StudioAlignStretchWidth"));
                // Every alignment button names what it does when pointed at, also while it is off.
                foreach (var name in new[]
                         {
                             "StudioAlignLeft", "StudioAlignCenter", "StudioAlignRight", "StudioAlignStretchWidth",
                             "StudioAlignTop", "StudioAlignMiddle", "StudioAlignBottom", "StudioAlignStretchHeight"
                         })
                {
                    var button = view.FindControl<RadioButton>(name)!;
                    Assert.True(ToolTip.GetServiceEnabled(button) && ToolTip.GetShowOnDisabled(button), name);
                    Assert.NotNull(ToolTip.GetTip(button));
                }

                // The line colour and the corner radius appear once there is something for them to act on.
                Assert.False(Shown("StudioRadiusInput") || Shown("StudioBorderColor"));
                Capture(view, "studio-panel-infobar");
                // Turned on its side, the stretch button moves to the other group.
                studio.NodeEditor!.StackDirection = Parergon.App.Models.Templates.Documents.StackDirection.Vertical;
                await DrainAsync(window, view);
                Assert.True(Shown("StudioAlignStretchWidth") && !Shown("StudioAlignStretchHeight"));
                Capture(view, "studio-panel-infobar-vertical");
                studio.NodeEditor!.StackDirection = Parergon.App.Models.Templates.Documents.StackDirection.Horizontal;
                await DrainAsync(window, view);
                studio.ObjectPanel!.BorderWidth = "1";
                await DrainAsync(window, view);
                Assert.True(Shown("StudioRadiusInput") && Shown("StudioBorderColor"));
                studio.ObjectPanel!.BorderWidth = "";
                await DrainAsync(window, view);

                studio.AddContainerCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.True(Shown("StudioCardSwitch") && Shown("StudioSeparatorGroup") && Shown("StudioSizeWidthMode"));
                // A line between the objects has its thickness and one colour field beside the kind.
                Assert.True(Shown("StudioOverflowInput") && !Shown("StudioSeparatorColor") &&
                            !Shown("StudioSeparatorTextInput"));
                studio.ObjectPanel!.Separator =
                    studio.ObjectPanel.SeparatorOptions.Single(option =>
                        option.Value == StudioObjectPanelViewModel.Line);
                await DrainAsync(window, view);
                Assert.True(Shown("StudioSeparatorThicknessInput") && Shown("StudioSeparatorColor") &&
                            !Shown("StudioSeparatorTextInput"));
                Assert.Null(view.FindControl<Control>("StudioSeparatorColorInput"));
                // Six wide capitals fit beside the swatch without being cut off.
                studio.ObjectPanel!.SeparatorColor = "#FFCCCCCC";
                await DrainAsync(window, view);
                var lineColour = view.FindControl<ColorField>("StudioSeparatorColor")!.HexInput;
                var typed = lineColour.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>()
                    .First();
                Assert.Equal("CCCCCC", lineColour.Text);
                Assert.True(
                    typed.Bounds.Width <= typed.GetVisualAncestors()
                        .OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().First().Bounds.Width,
                    $"The colour value is {typed.Bounds.Width} wide.");
                Capture(view, "studio-panel-container-line");
                studio.ObjectPanel!.SeparatorColor = "";
                studio.ObjectPanel!.Separator =
                    studio.ObjectPanel.SeparatorOptions.Single(option =>
                        option.Value == StudioObjectPanelViewModel.None);
                await studio.LiveApplyWork;
                await DrainAsync(window, view);
                Assert.False(Shown("StudioInfoBarGroup"));
                var containerBg        = view.FindControl<Control>("StudioBackgroundInput")!;
                var containerBorder    = view.FindControl<Control>("StudioBorderWidthInput")!;
                var containerOverflow  = view.FindControl<Control>("StudioOverflowInput")!;
                var containerWhenEmpty = view.FindControl<Control>("StudioWhenEmptyInput")!;
                Assert.Equal(containerBg.Bounds.Width, containerBorder.Bounds.Width, 1.0);
                Assert.Equal(containerBg.Bounds.Width, containerOverflow.Bounds.Width, 1.0);
                Assert.Equal(containerBg.Bounds.Width, containerWhenEmpty.Bounds.Width, 1.0);
                Capture(view, "studio-panel-container");

                // The whole layout: the four edges, the selected edge's values, the canvas and the overlays.
                studio.SelectCanvasCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.True(Shown("StudioLayoutPanel") && Shown("StudioLayoutDiagram") && Shown("StudioEdgeKind") &&
                            Shown("StudioPhotoRadiusInput") && Shown("StudioTemplateDetails"));
                // No object is selected, so none of an object's own groups shows, empty or not.
                Assert.False(Shown("StudioObjectPanel") || Shown("StudioTextStyleGroup") ||
                             Shown("StudioInfoBarGroup") || Shown("StudioLabelGroup")
                             || Shown("StudioArrangementGroup") || Shown("StudioSeparatorGroup") ||
                             Shown("StudioMoreGroup"));
                Assert.Equal(studio.LayoutPanel!.IsInfoBar, Shown("StudioEdgeBarGroup"));
                Capture(view, "studio-panel-layout");
                studio.LayoutPanel!.TopEdge.SelectCommand.Execute(null);
                await DrainAsync(window, view);
                Capture(view, "studio-panel-layout-top");
                Assert.Null(view.FindControl<Expander>("StudioLayoutMore"));
                Assert.True(Shown("StudioMissingInput") && Shown("StudioModelSymbolsSwitch"));
                Assert.False(Shown("StudioWidenGroup"));
                studio.LayoutPanel!.RightEdge.SelectCommand.Execute(null);
                studio.LayoutPanel.SetInfoBarCommand.Execute(null);
                await DrainAsync(window, view);
                Assert.True(Shown("StudioWidenGroup") && Shown("StudioEdgeSpanSwitch"));
                Capture(view, "studio-panel-layout-side");

                // An overlay's details open in a popup below its row, inside the right panel, never over the picture.
                studio.LayoutPanel!.AddOverlayCommand.Execute(null);
                await DrainAsync(window, view);
                var row = view.FindControl<ItemsControl>("StudioOverlayList")!.GetVisualDescendants().OfType<Button>()
                    .First(button => button.Flyout is not null);
                row.Command!.Execute(null);
                row.Flyout!.ShowAt(row);
                await DrainAsync(window, view);
                var editor = (Control)((Flyout)row.Flyout).Content!;
                Assert.True(editor.IsEffectivelyVisible);
                var preview      = view.FindControl<Control>("StudioPreviewArea")!;
                var previewRight = preview.PointToScreen(new Point(preview.Bounds.Width, 0)).X;
                Assert.True(editor.PointToScreen(new Point(0, 0)).X >= previewRight,
                    "The popup must not cover the preview.");
                Capture(view, "studio-panel-layout-overlay");
                if (editor.GetVisualAncestors().LastOrDefault() is { } popup)
                {
                    Capture(popup, "studio-overlay-popup");
                }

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
                var button = view.FindControl<Button>("StudioNewButton")!;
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
                var deleteButton = view.FindControl<Button>("StudioDeleteTemplateButton")!;
                var closeButton  = view.FindControl<Button>("StudioCloseDraftButton")!;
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
                var confirmDelete = view.FindControl<Button>("StudioConfirmLibraryButton")!;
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
