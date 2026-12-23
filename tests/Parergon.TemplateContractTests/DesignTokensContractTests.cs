using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Parergon.App.Models.Diagnostics;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Shared;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Controls;
using Parergon.App.Views.Gallery;
using Parergon.App.Views.Shared;
using Parergon.App.Views.Shell;
using Parergon.App.Views.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class DesignTokensContractTests
{
    [Fact]
    public Task P0_design_tokens_are_defined_with_expected_values_in_both_themes_and_legacy_inspector_padding_is_removed() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var localization = new LocalizationService();
            localization.Initialize();
            var app             = Application.Current!;
            var previousVariant = app.RequestedThemeVariant;
            try
            {
                foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                {
                    app.RequestedThemeVariant = variant;

                    AssertDouble(app, variant, "Spacing.Micro", 2d);
                    AssertDouble(app, variant, "Spacing.XS", 4d);
                    AssertDouble(app, variant, "Spacing.Compact", 6d);
                    AssertDouble(app, variant, "Spacing.S", 8d);
                    AssertDouble(app, variant, "Spacing.M", 12d);
                    AssertDouble(app, variant, "Spacing.L", 16d);
                    AssertDouble(app, variant, "Spacing.XL", 24d);
                    AssertDouble(app, variant, "Spacing.XXL", 32d);

                    AssertDouble(app, variant, "Control.Micro", 20d);
                    AssertDouble(app, variant, "Control.Small", 24d);
                    AssertDouble(app, variant, "Control.Compact", 28d);
                    AssertDouble(app, variant, "Control.Standard", 32d);
                    AssertDouble(app, variant, "Control.Primary", 32d);
                    AssertDouble(app, variant, "Control.Large", 40d);

                    AssertDouble(app, variant, "Icon.Small", 14d);
                    AssertDouble(app, variant, "Icon.Standard", 16d);
                    AssertDouble(app, variant, "Icon.Large", 20d);
                    AssertDouble(app, variant, "Icon.XLarge", 24d);

                    AssertCornerRadius(app, variant, "Radius.None", new CornerRadius(0));
                    AssertCornerRadius(app, variant, "Radius.Small", new CornerRadius(3));
                    AssertCornerRadius(app, variant, "Radius.Control", new CornerRadius(6));
                    AssertCornerRadius(app, variant, "Radius.Large", new CornerRadius(8));
                    AssertCornerRadius(app, variant, "Radius.Window", new CornerRadius(12));

                    AssertThickness(app, variant, "Padding.Panel.Compact", new Thickness(12));
                    AssertThickness(app, variant, "Padding.Panel", new Thickness(16));
                    AssertThickness(app, variant, "Padding.Panel.Page", new Thickness(24, 20));
                    AssertThickness(app, variant, "Padding.Panel.Dialog", new Thickness(24));

                    AssertThickness(app, variant, "Padding.Card.Compact", new Thickness(8));
                    AssertThickness(app, variant, "Padding.Card.Standard", new Thickness(12));
                    AssertThickness(app, variant, "Padding.Card.Spacious", new Thickness(16));

                    AssertThickness(app, variant, "Padding.Strip.Compact", new Thickness(8, 6));
                    AssertThickness(app, variant, "Padding.CardHeader.Standard", new Thickness(12, 8));
                    AssertThickness(app, variant, "Padding.CardHeader.Tall", new Thickness(12, 10));

                    AssertDouble(app, variant, "Inspector.TrackBleed", 6d);
                    AssertDouble(app, variant, "Inspector.ContentInset", 12d);
                    AssertThickness(app, variant, "Inspector.ScrollPadding", new Thickness(6, 12, 6, 12));
                    AssertDouble(app, variant, "Inspector.LabelColumn", 72d);

                    Assert.False(app.TryFindResource("Padding.Inspector", variant, out _),
                        "Legacy unused resource Padding.Inspector should be removed.");
                }
            }
            finally
            {
                app.RequestedThemeVariant = previousVariant;
            }
        });

    [Fact]
    public Task Studio_p0_controls_converge_to_28_and_32_tiers_while_preserving_derived_inner_slots() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            new LocalizationService("zh-CN", preferencePath: null).Initialize();
            using var studio = StudioMinimumLoopTests.CreateWorkspace();
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));

            var view   = new StudioView { DataContext = studio };
            var window = new Window { Content = view, Width = 1280, Height = 780, ShowInTaskbar = false };
            try
            {
                window.Show();
                await StudioInteractionViewTests.DrainAsync(window, view);

                // 预览工具栏无边框分段轨道 28px -> 内胶囊 24px（Control.Small）。
                var centreTrack   = view.FindStudioControl<Border>("StudioCentreMode")!;
                var infoBarSeg    = view.FindStudioControl<RadioButton>("StudioInfoBarViewButton")!;
                var finishedSeg   = view.FindStudioControl<RadioButton>("StudioFinishedViewButton")!;
                Assert.Equal(28d, centreTrack.Bounds.Height, 0.5);
                Assert.Equal(24d, infoBarSeg.Bounds.Height, 0.5);
                Assert.Equal(24d, finishedSeg.Bounds.Height, 0.5);

                // 有边框分裂钮 28px -> 内按钮由 Height - 2 × Border 派生为 26px。
                var guidesSplit   = view.FindStudioControl<Border>("StudioGuidesSplitGroup")!;
                var guidesToggle  = view.FindStudioControl<ToggleButton>("StudioGuidesToggleButton")!;
                var densityButton = view.FindStudioControl<Button>("StudioAnnotationDensityButton")!;
                Assert.Equal(28d, guidesSplit.Bounds.Height, 0.5);
                Assert.Equal(26d, guidesToggle.Bounds.Height, 0.5);
                Assert.Equal(26d, densityButton.Bounds.Height, 0.5);

                // 标注密度弹层内无边框分段轨道 28px -> 内胶囊 24px。
                var densityFlyout = Assert.IsType<Flyout>(densityButton.Flyout);
                densityFlyout.ShowAt(densityButton);
                await StudioInteractionViewTests.DrainAsync(window, view);
                try
                {
                    var densityContent = Assert.IsAssignableFrom<Control>(densityFlyout.Content);
                    densityContent.UpdateLayout();
                    var densityTrack = densityContent.GetVisualDescendants().OfType<Border>()
                        .Single(border => border.Name == "StudioAnnotationDensitySelector");
                    var densitySegments = densityTrack.GetVisualDescendants().OfType<RadioButton>()
                        .Where(radio => radio.Classes.Contains("studio-density-segment"))
                        .ToArray();
                    Assert.Equal(28d, densityTrack.Bounds.Height, 0.5);
                    Assert.Equal(4, densitySegments.Length);
                    Assert.All(densitySegments, seg => Assert.Equal(24d, seg.Bounds.Height, 0.5));
                }
                finally
                {
                    densityFlyout.Hide();
                }

                // 样片切换按钮与菜单项统一为 28px（Control.Compact）。
                var sampleButton = view.FindStudioControl<Button>("StudioSamplePhotoButton")!;
                Assert.Equal(28d, sampleButton.Bounds.Height, 0.5);
                var sampleFlyout = Assert.IsType<Flyout>(sampleButton.Flyout);
                sampleFlyout.ShowAt(sampleButton);
                await StudioInteractionViewTests.DrainAsync(window, view);
                try
                {
                    var sampleMenu = Assert.IsAssignableFrom<Control>(sampleFlyout.Content);
                    sampleMenu.UpdateLayout();
                    var items = sampleMenu.GetVisualDescendants().OfType<Button>()
                        .Where(button => button.Classes.Contains("studio-sample-menu-item"))
                        .ToArray();
                    Assert.Equal(3, items.Length);
                    Assert.All(items, item => Assert.Equal(28d, item.Bounds.Height, 0.5));
                }
                finally
                {
                    sampleFlyout.Hide();
                }

                // 四边联动开关（layout-toggle）升档至 32px，与同行 UnitNumberField 严格齐平且内槽维持 30px。
                studio.SelectCanvasCommand.Execute(null);
                studio.LayoutPanel!.TopEdge.SelectCommand.Execute(null);
                studio.LayoutPanel.SetBorderCommand.Execute(null);
                studio.LayoutPanel.LeftEdge.SelectCommand.Execute(null);
                studio.LayoutPanel.SetBorderCommand.Execute(null);
                await StudioInteractionViewTests.DrainAsync(window, view);

                var borderInput = view.FindStudioControl<UnitNumberField>("StudioEdgeBorderThicknessInput")!;
                var sameBorders = view.FindStudioControl<ToggleButton>("StudioSameBordersSwitch")!;
                Assert.True(sameBorders.IsEffectivelyVisible);
                Assert.Equal(32d, borderInput.Bounds.Height, 0.5);
                Assert.Equal(30d, borderInput.FindControl<TextBox>("UnitNumberInput")!.Bounds.Height, 0.5);
                Assert.Equal(32d, sameBorders.Bounds.Width, 0.5);
                Assert.Equal(32d, sameBorders.Bounds.Height, 0.5);
            }
            finally
            {
                view.DataContext = null;
                window.Close();
            }
        });

    [Fact]
    public Task Gallery_image_data_and_shared_controls_follow_p0_heights_and_derived_slot_rules() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            new LocalizationService("zh-CN", preferencePath: null).Initialize();

            // 1. 照片信息顶栏微按钮（24px）、折叠头（28px）与 28px 壳体 -> 26px 派生内槽。
            var imageDataVm = new ImageDataViewModel(
                applyOverride: _ => { },
                applyBatchOverride: _ => { },
                allowBatchEdit: true);
            imageDataVm.SetImage(
                new ImageDataPresentation(
                    "photo.jpg",
                    [new("File", "photo.jpg") { IsReadOnly = true }],
                    "photo.jpg"),
                new ImageMetadata
                {
                    CameraMake  = "SONY",
                    CameraModel = "ILCE-7M4",
                    Artist      = "Tester",
                });
            imageDataVm.UpdateBatchSelection(totalPhotoCount: 2, selectedPhotoCount: 2, hasSelectedOverrides: false);

            var imageDataView = new ImageDataPanelView { DataContext = imageDataVm };
            var infoWindow    = new Window { Width = 300, Height = 640, Content = imageDataView, ShowInTaskbar = false };
            try
            {
                infoWindow.Show();
                infoWindow.UpdateLayout();

                foreach (var buttonName in new[]
                         {
                             "ImageDataCopyButton",
                             "ImageDataResetHeaderButton",
                             "ImageDataEditButton",
                             "ImageDataBatchEditButton",
                         })
                {
                    var actionButton = imageDataView.FindControl<Button>(buttonName)!;
                    Assert.Equal(24d, actionButton.Bounds.Width, 0.5);
                    Assert.Equal(24d, actionButton.Bounds.Height, 0.5);
                }

                imageDataVm.BeginEditCommand.Execute(null);
                infoWindow.UpdateLayout();

                var generalExpander = imageDataView.FindControl<Expander>("ImageDataGeneralExpander")!;
                var generalHeader   = generalExpander.GetVisualDescendants().OfType<ToggleButton>()
                    .First(toggle => toggle.Name == "ExpanderHeader");
                Assert.Equal(28d, generalHeader.Bounds.Height, 0.5);

                var artistInput = imageDataView.FindControl<TextBox>("ImageDataArtistInput")!;
                var artistShell = artistInput.FindAncestorOfType<Border>()!;
                Assert.Equal(28d, artistShell.Bounds.Height, 0.5);
                Assert.Equal(26d, artistInput.Bounds.Height, 0.5);
            }
            finally
            {
                infoWindow.Content = null;
                infoWindow.Close();
            }

            // 2. BlockColorPicker 弹层输入槽 28px -> 内嵌输入框 26px 派生内槽。
            var picker       = new BlockColorPicker { ColorText = "#FF336699" };
            var pickerWindow = new Window { Width = 320, Height = 240, Content = picker, ShowInTaskbar = false };
            try
            {
                pickerWindow.Show();
                pickerWindow.UpdateLayout();
                picker.ColorFlyout.ShowAt(picker.FindControl<Button>("ColorPickerButton")!);
                var panel = Assert.IsType<Border>(picker.ColorFlyout.Content);
                panel.Measure(new Size(300, 400));
                panel.Arrange(new Rect(panel.DesiredSize));
                panel.UpdateLayout();

                var well = panel.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Name == "ColorInputWell");
                Assert.Equal(28d, well.Bounds.Height, 0.5);
                Assert.Equal(26d, picker.HexInput.Bounds.Height, 0.5);
                Assert.Equal(26d, picker.AlphaInput.Bounds.Height, 0.5);
            }
            finally
            {
                picker.ColorFlyout.Hide();
                pickerWindow.Content = null;
                pickerWindow.Close();
            }

            // 3. Gallery 裁剪芯片、进入裁剪按钮、完成按钮与待审核胶囊统一 28px；独立样式类 gallery-inline-number / gallery-appearance-reset 统一 28px。
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            var view    = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var inspector = view.FindControl<GalleryInspectorView>("GalleryInspector")!;
            var summaryExpander = inspector.FindControl<Expander>("GalleryCropSummaryExpander")!;
            summaryExpander.IsExpanded = true;
            fixture.Arrange();

            var summaryChips = summaryExpander.GetVisualDescendants().OfType<Button>()
                .Where(button => button.Classes.Contains("gallery-crop-preset-chip"))
                .ToArray();
            Assert.NotEmpty(summaryChips);
            Assert.All(summaryChips, chip => Assert.Equal(28d, chip.Bounds.Height, 0.5));
            Assert.Equal(28d, inspector.FindControl<Button>("GalleryEnterCropModeButton")!.Bounds.Height, 0.5);

            gallery.SetCropMode(true);
            fixture.Arrange();
            var cropPanel = view.FindControl<GalleryCropPanelView>("GalleryCropPanel")!;
            Assert.Equal(28d, cropPanel.FindControl<Button>("GalleryCropDoneButton")!.Bounds.Height, 0.5);
            var panelChips = cropPanel.GetVisualDescendants().OfType<Button>()
                .Where(button => button.Classes.Contains("gallery-crop-preset-chip"))
                .ToArray();
            Assert.NotEmpty(panelChips);
            Assert.All(panelChips, chip => Assert.Equal(28d, chip.Bounds.Height, 0.5));

            // 独立检查样式类：gallery-crop-pending-pill、gallery-inline-number、gallery-appearance-reset 与 gallery-chip-option。
            var pendingPill = new Button { Classes = { "gallery-crop-pending-pill" }, Content = "1 pending" };
            var inlineNum   = new TextBox { Classes = { "gallery-inline-number" }, Text = "12" };
            var resetBtn    = new Button { Classes = { "ghost", "gallery-appearance-reset" } };
            var chipOption  = new Button { Classes = { "ghost", "gallery-chip-option" }, Content = "ISO" };
            var probeWindow = new Window
            {
                Width   = 320,
                Height  = 240,
                Classes = { "gallery-workspace" },
                Content = new StackPanel
                {
                    Classes  = { "gallery-workspace" },
                    Spacing  = 8,
                    Children = { pendingPill, inlineNum, resetBtn, chipOption },
                },
                ShowInTaskbar = false,
            };
            try
            {
                probeWindow.Show();
                probeWindow.UpdateLayout();
                Assert.Equal(28d, pendingPill.Bounds.Height, 0.5);
                Assert.Equal(28d, inlineNum.Bounds.Height, 0.5);
                Assert.Equal(28d, resetBtn.Bounds.Width, 0.5);
                Assert.Equal(28d, resetBtn.Bounds.Height, 0.5);
                Assert.Equal(28d, chipOption.Bounds.Height, 0.5);
            }
            finally
            {
                probeWindow.Content = null;
                probeWindow.Close();
            }
        });

    [Fact]
    public Task P1_cards_strips_and_headers_converge_to_semantic_padding_tokens() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService("zh-CN", preferencePath: null);
            localization.Initialize();

            // 1. Gallery 摘要卡、批量提示条、裁剪信息卡、底栏与双行折叠对象卡头。
            using (var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800))
            {
                await fixture.PreparePhotoAsync();
                var gallery   = fixture.Workspace.Gallery;
                var view      = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
                var inspector = view.FindControl<GalleryInspectorView>("GalleryInspector")!;
                fixture.Arrange();

                Assert.Equal(new Thickness(12, 8),
                    inspector.FindControl<Border>("GalleryBatchEditHint")!.Padding);
                Assert.Equal(new Thickness(12, 8),
                    view.FindControl<Border>("GalleryExportStatusCard")!.Padding);

                // 双行对象卡头统一经由 Gallery.axaml 的 Style.Resources 继承 Padding.CardHeader.Tall (12,10)。
                var objectExpanders = inspector.GetVisualDescendants().OfType<Expander>()
                    .Where(expander => expander.Classes.Contains("gallery-object-expander"))
                    .ToArray();
                Assert.NotEmpty(objectExpanders);
                foreach (var expander in objectExpanders)
                {
                    var header = Assert.Single(expander.GetVisualDescendants().OfType<ToggleButton>(), button =>
                        button.Name == "ExpanderHeader" &&
                        ReferenceEquals(button.GetVisualAncestors().OfType<Expander>().First(), expander));
                    Assert.Equal(new Thickness(12, 10), header.Padding);
                }

                gallery.SetCropMode(true);
                fixture.Arrange();
                var cropPanel = view.FindControl<GalleryCropPanelView>("GalleryCropPanel")!;
                var cropInfoCard = Assert.Single(cropPanel.GetVisualDescendants().OfType<Border>(),
                    border => border.Classes.Contains("gallery-crop-info-card"));
                Assert.Equal(new Thickness(12), cropInfoCard.Padding);
                Assert.Equal(new Thickness(12, 8), cropPanel.FindControl<Border>("GalleryCropFooterBar")!.Padding);
            }

            // 2. 画幅详情卡片：光谱条与明细卡统一 Padding.CardHeader.Standard (12,8)，邻近画幅卡统一 Padding.Card.Standard (12)。
            var comparison   = AspectRatioAnalyzer.Analyze(new RasterImageSize(7008, 4672),
                new RasterImageSize(7008, 4672), new RasterImageSize(7681, 5429));
            var presentation = AspectRatioStatusPresentation.Create(comparison, localization)!;
            var aspectCard   = new AspectRatioDetailCardView { DataContext = presentation };
            var aspectWindow = new Window { Width = 500, Height = 420, Content = aspectCard, ShowInTaskbar = false };
            try
            {
                aspectWindow.Show();
                aspectWindow.UpdateLayout();
                var wells = aspectCard.GetVisualDescendants().OfType<Border>()
                    .Where(border => border.Classes.Contains("aspect-detail-well"))
                    .ToArray();
                Assert.Equal(2, wells.Length);
                Assert.All(wells, well => Assert.Equal(new Thickness(12, 8), well.Padding));
                Assert.Equal(new Thickness(12), aspectCard.FindControl<Border>("AspectFlyoutLowerCard")!.Padding);
                Assert.Equal(new Thickness(12), aspectCard.FindControl<Border>("AspectFlyoutUpperCard")!.Padding);
            }
            finally
            {
                aspectWindow.Content = null;
                aspectWindow.Close();
            }

            // 3. 诊断代码槽、只读备注条与 Studio 信息栏摘要条统一 Padding.Strip.Compact (8,6)。
            var reporter  = new AppDiagnosticReporter();
            var diagEntry = reporter.ReportError(
                "Studio.Preview",
                "预览失败",
                new InvalidOperationException("$.definition.canvas: invalid"),
                contextSummary: "经典相机");
            var diagCard   = new DiagnosticDetailCardView { DataContext = diagEntry };
            var diagWindow = new Window { Width = 480, Height = 360, Content = diagCard, ShowInTaskbar = false };
            try
            {
                diagWindow.Show();
                diagWindow.UpdateLayout();
                var codeWells = diagCard.GetVisualDescendants().OfType<Border>()
                    .Where(border => border.Classes.Contains("diagnostic-code-well"))
                    .ToArray();
                Assert.Equal(2, codeWells.Length);
                Assert.All(codeWells, well => Assert.Equal(new Thickness(8, 6), well.Padding));
            }
            finally
            {
                diagWindow.Content = null;
                diagWindow.Close();
            }

            var readonlyNote  = new Border { Classes = { "image-data-readonly-note" } };
            var stripWindow   = new Window { Width = 280, Height = 120, Content = readonlyNote, ShowInTaskbar = false };
            try
            {
                stripWindow.Show();
                stripWindow.UpdateLayout();
                Assert.Equal(new Thickness(8, 6), readonlyNote.Padding);
            }
            finally
            {
                stripWindow.Content = null;
                stripWindow.Close();
            }

            using var studio = StudioMinimumLoopTests.CreateWorkspace();
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
            var studioView   = new StudioView { DataContext = studio };
            var studioWindow = new Window { Width = 1280, Height = 780, Content = studioView, ShowInTaskbar = false };
            try
            {
                studioWindow.Show();
                studio.SelectedNode = studio.RootNodes[0];
                await StudioInteractionViewTests.DrainAsync(studioWindow, studioView);
                var studioSummary = studioView.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Classes.Contains("studio-summary"));
                Assert.Equal(new Thickness(8, 6), studioSummary.Padding);
            }
            finally
            {
                studioView.DataContext = null;
                studioWindow.Close();
            }
        });

    [Fact]
    public Task P2_odd_drift_cleanup_and_inspector_double_track_match_specification() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService();
            localization.Initialize();

            // 1. 状态栏白名单高度 27px 与水平内边距 12,0；Gallery 检查器与照片信息滚动容器双轨边距统一 Inspector.ScrollPadding (6,12,6,12)。
            using (var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800))
            {
                await fixture.PreparePhotoAsync();
                var view       = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
                var inspector  = view.FindControl<GalleryInspectorView>("GalleryInspector")!;
                var imageData  = view.FindControl<ImageDataPanelView>("GalleryImageDataPanel")!;
                var statusBar  = fixture.Window.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Classes.Contains("workspace-status-bar"));
                fixture.Arrange();

                Assert.Equal(27d, statusBar.Height, 6);
                Assert.Equal(new Thickness(12, 0), statusBar.Padding);
                Assert.Equal(new Thickness(6, 12, 6, 12), inspector.Margin);
                Assert.Equal(new Thickness(6, 12, 6, 12), imageData.FindControl<StackPanel>("ImageDataScrollContent")!.Margin);
                Assert.Equal(12d, imageData.FindControl<StackPanel>("ImageDataScrollContent")!.Spacing, 6);

                var photoHeader = view.GetVisualDescendants().OfType<Grid>()
                    .Single(grid => grid.Classes.Contains("photo-panel-header"));
                var photoFooter = view.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Classes.Contains("photo-panel-footer"));
                Assert.Equal(new Thickness(12, 12, 12, 8), photoHeader.Margin);
                Assert.Equal(new Thickness(12, 8), photoFooter.Padding);
            }

            // 2. 画幅详情卡片单位分段轨道：无边框 24px (Control.Small) + 20px (Control.Micro) 内段 + 3px (Radius.Small) 圆角。
            var comparison   = AspectRatioAnalyzer.Analyze(new RasterImageSize(7008, 4672),
                new RasterImageSize(7008, 4672), new RasterImageSize(7681, 5429));
            var presentation = AspectRatioStatusPresentation.Create(comparison, localization)!;
            var aspectCard   = new AspectRatioDetailCardView { DataContext = presentation };
            var aspectWindow = new Window { Width = 500, Height = 420, Content = aspectCard, ShowInTaskbar = false };
            try
            {
                aspectWindow.Show();
                aspectWindow.UpdateLayout();
                var track = aspectCard.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Classes.Contains("aspect-unit-track"));
                Assert.Equal(24d, track.Height, 6);
                Assert.Equal(new Thickness(2), track.Padding);
                Assert.Equal(new Thickness(0), track.BorderThickness);

                var segments = aspectCard.GetVisualDescendants().OfType<Button>()
                    .Where(button => button.Classes.Contains("aspect-unit-segment"))
                    .ToArray();
                Assert.Equal(3, segments.Length);
                Assert.All(segments, segment =>
                {
                    Assert.Equal(20d, segment.Height, 6);
                    Assert.Equal(new CornerRadius(3), segment.CornerRadius);
                });
            }
            finally
            {
                aspectWindow.Content = null;
                aspectWindow.Close();
            }

            // 3. 照片信息零散按钮与底栏次按钮、颜色弹层输入槽与紧凑锚点选择器内边距收口。
            var addMakeButton = new Button { Classes = { "ghost", "image-data-add-make" }, Content = "+" };
            var footerButton  = new Button { Classes = { "image-data-footer-secondary" }, Content = "取消" };
            var colorPicker   = new BlockColorPicker();
            var compactPicker = new OverlayAnchorPicker { Classes = { "compact" } };
            var host          = new StackPanel { Children = { addMakeButton, footerButton, colorPicker, compactPicker } };
            var controlWindow = new Window { Width = 360, Height = 420, Content = host, ShowInTaskbar = false };
            try
            {
                controlWindow.Show();
                controlWindow.UpdateLayout();
                Assert.Equal(24d, addMakeButton.Height, 6);
                Assert.Equal(new Thickness(12, 0), footerButton.Padding);
                Assert.Equal(new Thickness(6, 0), colorPicker.FindControl<Border>("ColorInputWell")!.Padding);
                var compactTrigger = compactPicker.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Classes.Contains("gallery-anchor-trigger"));
                Assert.Equal(new Thickness(6, 0, 0, 0), compactTrigger.Padding);
            }
            finally
            {
                controlWindow.Content = null;
                controlWindow.Close();
            }

            // 4. Studio 双轨滚动容器、大纲画布项与预览子栏分段内边距收口。
            using var studio = StudioMinimumLoopTests.CreateWorkspace();
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
            var studioView   = new StudioView { DataContext = studio };
            var studioWindow = new Window { Width = 1280, Height = 780, Content = studioView, ShowInTaskbar = false };
            try
            {
                studioWindow.Show();
                await StudioInteractionViewTests.DrainAsync(studioWindow, studioView);
                var inspectorContent = studioView.FindControl<StackPanel>("StudioInspectorContent")!;
                var quickProperties  = studioView.FindControl<StackPanel>("StudioQuickProperties")!;
                var canvasNode       = studioView.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Classes.Contains("outline-canvas"));
                var centreSegments   = studioView.GetVisualDescendants().OfType<RadioButton>()
                    .Where(radio => radio.Classes.Contains("studio-centre-mode-segment"))
                    .ToArray();

                Assert.Equal(new Thickness(6, 12, 6, 12), inspectorContent.Margin);
                Assert.Equal(12d, inspectorContent.Spacing, 6);
                Assert.Equal(12d, quickProperties.Spacing, 6);
                Assert.Equal(new Thickness(8, 6), canvasNode.Padding);
                Assert.Equal(2, centreSegments.Length);
                Assert.All(centreSegments, segment => Assert.Equal(new Thickness(8, 0), segment.Padding));
            }
            finally
            {
                studioView.DataContext = null;
                studioWindow.Close();
            }
        });

    [Fact]
    public Task P3_icons_corner_radii_and_remaining_micro_components_match_specification() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService();
            localization.Initialize();

            // 1. 独立控件与微组件：图标尺寸（14/20）、无公式依据圆角收口（6/3）与 image-data-notice-bar 收口（28 / 8,6）。
            var affixIcon      = new PathIcon { Classes = { "lucide", "image-data-affix-icon" } };
            var noticeBar      = new Border { Classes = { "image-data-notice-bar" } };
            var anchorStage    = new Border { Classes = { "gallery-anchor-stage" } };
            var statusAction   = new Button { Classes = { "status-bar-action" }, Content = "操作" };
            var diagCopyButton = new Button { Classes = { "diagnostic-flyout-copy" }, Content = "复制" };
            var diagCodeWell   = new Border { Classes = { "diagnostic-code-well" } };
            var colorPicker    = new BlockColorPicker();
            var host           = new StackPanel
            {
                Children = { affixIcon, noticeBar, anchorStage, statusAction, diagCopyButton, diagCodeWell, colorPicker }
            };
            var window = new Window { Width = 360, Height = 520, Content = host, ShowInTaskbar = false };
            try
            {
                window.Show();
                window.UpdateLayout();

                Assert.Equal(14d, affixIcon.Width, 6);
                Assert.Equal(14d, affixIcon.Height, 6);

                Assert.Equal(28d, noticeBar.MinHeight, 6);
                Assert.Equal(new Thickness(8, 6), noticeBar.Padding);

                Assert.Equal(new CornerRadius(3), anchorStage.CornerRadius);
                Assert.Equal(new CornerRadius(3), statusAction.CornerRadius);
                Assert.Equal(new CornerRadius(3), diagCopyButton.CornerRadius);
                Assert.Equal(new CornerRadius(3), diagCodeWell.CornerRadius);

                colorPicker.ColorFlyout.ShowAt(colorPicker.FindControl<Button>("ColorPickerButton")!);
                var pickerPanel = Assert.IsType<Border>(colorPicker.ColorFlyout.Content);
                pickerPanel.Measure(new Size(300, 400));
                pickerPanel.Arrange(new Rect(pickerPanel.DesiredSize));
                pickerPanel.UpdateLayout();

                var inputWell = pickerPanel.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Name == "ColorInputWell");
                Assert.Equal(new CornerRadius(6), inputWell.CornerRadius);
                var alphaBadge = pickerPanel.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Name == "ColorPreviewAlphaBadge");
                Assert.Equal(new CornerRadius(3), alphaBadge.CornerRadius);
                Assert.Equal(new Thickness(6, 2), alphaBadge.Padding);
                var lightGlyph = pickerPanel.GetVisualDescendants().OfType<PathIcon>()
                    .Single(icon => icon.Name == "ColorAutoPreviewLightGlyph");
                var darkGlyph  = pickerPanel.GetVisualDescendants().OfType<PathIcon>()
                    .Single(icon => icon.Name == "ColorAutoPreviewDarkGlyph");
                Assert.Equal(20d, lightGlyph.Width, 6);
                Assert.Equal(20d, darkGlyph.Width, 6);
            }
            finally
            {
                colorPicker.ColorFlyout.Hide();
                window.Content = null;
                window.Close();
            }

            // 2. 诊断卡片复制图标（14px）与画幅详情卡片微图标（12px）。
            var reporter   = new AppDiagnosticReporter();
            var diagEntry  = reporter.ReportError("Studio.Preview", "预览失败", new InvalidOperationException("bad"));
            var diagCard   = new DiagnosticDetailCardView { DataContext = diagEntry };
            var diagWindow = new Window { Width = 480, Height = 360, Content = diagCard, ShowInTaskbar = false };
            try
            {
                diagWindow.Show();
                diagWindow.UpdateLayout();
                var copyButton = diagCard.FindControl<Button>("DiagnosticFlyoutCopyButton")!;
                var copyIcons  = copyButton.GetVisualDescendants().OfType<PathIcon>().ToArray();
                Assert.Equal(2, copyIcons.Length);
                Assert.All(copyIcons, icon =>
                {
                    Assert.Equal(14d, icon.Width, 6);
                    Assert.Equal(14d, icon.Height, 6);
                });
            }
            finally
            {
                diagWindow.Content = null;
                diagWindow.Close();
            }

            // 3. Studio 标尺图标（16px）与密度下拉小箭头（12px）。
            using var studio = StudioMinimumLoopTests.CreateWorkspace();
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
            var studioView   = new StudioView { DataContext = studio };
            var studioWindow = new Window { Width = 1280, Height = 780, Content = studioView, ShowInTaskbar = false };
            try
            {
                studioWindow.Show();
                await StudioInteractionViewTests.DrainAsync(studioWindow, studioView);
                var guidesIcon = studioView.FindControl<ToggleButton>("StudioGuidesToggleButton")!
                    .GetVisualDescendants().OfType<PathIcon>().Single();
                var densityChevron = studioView.FindControl<Button>("StudioAnnotationDensityButton")!
                    .GetVisualDescendants().OfType<PathIcon>().Single();
                Assert.Equal(16d, guidesIcon.Width, 6);
                Assert.Equal(12d, densityChevron.Width, 6);
            }
            finally
            {
                studioView.DataContext = null;
                studioWindow.Close();
            }
        });

    private static void AssertDouble(Application app, ThemeVariant variant, string key, double expected)
    {
        Assert.True(app.TryFindResource(key, variant, out var value), $"Missing token {key} in {variant}.");
        Assert.Equal(expected, Assert.IsType<double>(value), 6);
    }

    private static void AssertThickness(Application app, ThemeVariant variant, string key, Thickness expected)
    {
        Assert.True(app.TryFindResource(key, variant, out var value), $"Missing token {key} in {variant}.");
        Assert.Equal(expected, Assert.IsType<Thickness>(value));
    }

    private static void AssertCornerRadius(Application app, ThemeVariant variant, string key, CornerRadius expected)
    {
        Assert.True(app.TryFindResource(key, variant, out var value), $"Missing token {key} in {variant}.");
        Assert.Equal(expected, Assert.IsType<CornerRadius>(value));
    }
}
