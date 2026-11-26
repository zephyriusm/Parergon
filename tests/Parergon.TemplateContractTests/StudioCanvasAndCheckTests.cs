using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>Phase 6: the canvas node, the overflow check with output-time fitting, and the Gallery view.</summary>
[Collection(LocalizationTestCollection.Name)]
public sealed class StudioCanvasAndCheckTests
{
    private static readonly TemplateDocumentSerializer Serializer = new();

    [Fact]
    public Task The_overflow_check_finds_the_narrow_portrait_and_phone_lens_cases_and_fitting_resolves_them() =>
        Run(async (services, workspace) =>
        {
            var check = services.GetRequiredService<StudioOverflowCheckService>();
            var draft = workspace.ActiveDraft!;
            var cases = check.Check(draft.WorkingDefinition, TestContext.Current.CancellationToken);
            Assert.Equal(StudioOverflowCheckService.Ratios.Count * StudioOverflowCheckService.LensModels.Count,
                cases.Count);
            // Landscape photos have room for every name; a usual zoom fits camera portraits too.
            Assert.All(cases.Where(item => item.Ratio == "3:2"), item => Assert.True(item.Report.Fits, item.LensModel));
            Assert.True(cases.Single(item =>
                item.Ratio == "2:3" && item.LensModel.StartsWith("FE 24-70", StringComparison.Ordinal)).Report.Fits);
            var phone = cases.Single(item =>
                item.Ratio == "9:16" && item.LensModel.StartsWith("iPhone", StringComparison.Ordinal)).Report;
            Assert.False(phone.Fits);
            Assert.True(phone.OverflowDu > 0);
            Assert.InRange(phone.TextScale, ContainerNativePlanBuilderScale.Minimum, 1);
            // A long but plain name only needs shrinking.
            var nikkor = cases.Single(item =>
                item.Ratio == "9:16" && item.LensModel.StartsWith("NIKKOR", StringComparison.Ordinal)).Report;
            Assert.False(nikkor.Fits);
            Assert.False(nikkor.Truncated);
            Assert.True(nikkor.TextScale < 1);

            workspace.SelectCanvasCommand.Execute(null);
            await workspace.CheckOverflowCommand.ExecuteAsync(null);
            Assert.Equal(StudioOverflowCheckService.LensModels.Count, workspace.OverflowRows.Count);
            Assert.All(workspace.OverflowRows, row => Assert.Equal(4, row.Cells.Count));
            Assert.Contains("需要在出图时调整", workspace.OverflowSummary);
        });

    [Fact]
    public Task Bundled_classic_camera_with_SpaceBetween_keeps_right_exposure_intact_on_9_16_overflow() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(new LocalizationService("zh-CN", preferencePath: null))
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();
            var path = Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera", "template.json");
            var definition = Serializer.DeserializeTemplateFile(File.ReadAllText(path), path).Definition;
            var check      = services.GetRequiredService<StudioOverflowCheckService>();
            var cases      = check.Check(definition, TestContext.Current.CancellationToken);
            Assert.All(cases.Where(item => item.Ratio == "3:2"), item => Assert.True(item.Report.Fits, item.LensModel));

            var evaluator = services.GetRequiredService<TemplateDefinitionEvaluator>();
            var plans     = services.GetRequiredService<Parergon.App.Services.Rendering.ContainerNativePlanBuilder>();
            var metadata = new ImageMetadataOverride
            {
                HasLens                = true,
                LensModel              = "iPhone 15 Pro Max back triple camera 6.86mm f/1.78",
                HasCamera              = true,
                CameraMake             = "Apple",
                CameraModel            = "iPhone 15 Pro Max",
                HasFocalLength         = true,
                FocalLengthMillimeters = 6.86,
                HasAperture            = true,
                Aperture               = 1.8,
                HasShutter             = true,
                ShutterSpeedSeconds    = 1m / 2000m,
                HasIso                 = true,
                Iso                    = 12800,
                HasCaptured            = true,
                DateTimeOriginal       = new DateTime(2026, 1, 5, 20, 8, 23),
            }.ApplyTo(new ImageMetadata());
            var size      = new RasterImageSize(3375, 6000);
            var output    = new ContainerOutputContext(size, size, 300);
            var evaluated = evaluator.Evaluate(Serializer.CreateSnapshot(definition), metadata, output);
            var plan      = plans.Build(evaluated.Document, output);
            var texts     = plan.Composition.InfoBarPlacements.SelectMany(p => p.Items).OfType<NativeTextInfoBarItem>().ToArray();
            // 右侧拍摄参数完整保留，绝不因 9:16 镜头名超长被挤出截断。
            var exposureText = texts.Single(item => item.Text.Contains("f/1.8", StringComparison.Ordinal)).Text;
            Assert.DoesNotContain("…", exposureText, StringComparison.Ordinal);
            return Task.CompletedTask;
        });

    [Fact]
    public Task The_whole_layout_sets_the_info_bar_size_beside_the_borders() => Run(async (_, workspace) =>
    {
        workspace.SelectCanvasCommand.Execute(null);
        Assert.True(workspace.IsCanvasSelected);
        Assert.Null(workspace.SelectedNode);
        Assert.Equal("整体布局", workspace.InspectorTitle);
        var layout = workspace.LayoutPanel!;
        Assert.Equal(FrameSide.Bottom, layout.SelectedSide);
        Assert.True(layout.IsInfoBar && layout.IsBarContent);
        Assert.Equal(("92", "180", "24", "16"), (layout.BarMin, layout.BarMax, layout.InsetX, layout.InsetY));
        Assert.Equal(["边框 24", "边框 24", "信息栏 · 92–180", "边框 24"],
            new[] { layout.TopEdge, layout.RightEdge, layout.BottomEdge, layout.LeftEdge }
                .Select(edge => edge.Summary));

        layout.BarMax = "";
        layout.InsetX = "20";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var bar       = Assert.IsType<InfoBarFrameEdge>(workspace.ActiveDraft!.WorkingDefinition.Frame.Bottom).Bar;
        var thickness = Assert.IsType<ContentAxisSize>(bar.Thickness);
        Assert.Equal((92d, null), (((AbsoluteLength)thickness.Min).Value, thickness.Max));
        Assert.Equal(new Insets { Left = 20, Right = 20, Top = 16, Bottom = 16 }, bar.Inset);
        Assert.True(workspace.IsCanvasSelected);
        Assert.Same(layout, workspace.LayoutPanel);

        layout.BarMode  = layout.BarModes.Single(option => option.Value == StudioLayoutPanelViewModel.Fixed);
        layout.BarValue = "120";
        await workspace.LiveApplyWork;
        Assert.Equal(120, ((AbsoluteLength)Assert.IsType<FixedAxisSize>(Bottom(workspace).Thickness).Value).Value);

        // A maximum below the minimum is refused at the field; the design keeps its value.
        layout.BarMode = layout.BarModes.Single(option => option.Value == StudioLayoutPanelViewModel.Content);
        layout.BarMin  = "100";
        layout.BarMax  = "50";
        await workspace.LiveApplyWork;
        Assert.True(workspace.HasError);
        Assert.IsType<FixedAxisSize>(Bottom(workspace).Thickness);
        layout.BarMax = "150";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);

        // The bar's content is edited from the outline, which leaves the whole layout.
        workspace.SelectedNode = workspace.RootNodes[0];
        Assert.False(workspace.IsCanvasSelected);
        Assert.Null(workspace.LayoutPanel);
    });

    [Fact]
    public Task Borders_change_together_until_told_otherwise_and_an_edge_changes_kind() => Run(async (_, workspace) =>
    {
        workspace.SelectCanvasCommand.Execute(null);
        var layout = workspace.LayoutPanel!;
        layout.TopEdge.SelectCommand.Execute(null);
        Assert.True(layout.IsBorder && layout.SameBorders && layout.HasSeveralBorders);
        layout.BorderThickness = "30";
        layout.BorderColor     = "#000000";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var frame = workspace.ActiveDraft!.WorkingDefinition.Frame;
        foreach (var edge in new[] { frame.Top, frame.Right, frame.Left })
        {
            var border = Assert.IsType<BorderFrameEdge>(edge);
            Assert.Equal((30d, "#FF000000"), (((AbsoluteLength)border.Thickness).Value, border.Color));
        }

        layout             = workspace.LayoutPanel!;
        layout.SameBorders = false;
        layout.RightEdge.SelectCommand.Execute(null);
        layout.BorderThickness = "10";
        await workspace.LiveApplyWork;
        frame = workspace.ActiveDraft.WorkingDefinition.Frame;
        Assert.Equal(10, ((AbsoluteLength)((BorderFrameEdge)frame.Right).Thickness).Value);
        Assert.Equal(30, ((AbsoluteLength)((BorderFrameEdge)frame.Top).Thickness).Value);

        // The top edge becomes an info bar, then nothing, then a border again; the whole layout stays selected.
        workspace.LayoutPanel!.TopEdge.SelectCommand.Execute(null);
        workspace.LayoutPanel.SetInfoBarCommand.Execute(null);
        Assert.IsType<InfoBarFrameEdge>(workspace.ActiveDraft.WorkingDefinition.Frame.Top);
        Assert.True(workspace.IsCanvasSelected);
        Assert.Equal(FrameSide.Top, workspace.LayoutPanel!.SelectedSide);
        Assert.True(workspace.LayoutPanel.IsInfoBar);
        workspace.LayoutPanel.SetNoneCommand.Execute(null);
        Assert.IsType<NoFrameEdge>(workspace.ActiveDraft.WorkingDefinition.Frame.Top);
        workspace.LayoutPanel!.SetBorderCommand.Execute(null);
        var top = Assert.IsType<BorderFrameEdge>(workspace.ActiveDraft.WorkingDefinition.Frame.Top);
        Assert.Equal("#FF000000", top.Color);
        workspace.UndoCommand.Execute(null);
        Assert.IsType<NoFrameEdge>(workspace.ActiveDraft.WorkingDefinition.Frame.Top);
    });

    [Fact]
    public Task Overlays_are_added_placed_reordered_and_removed_in_the_whole_layout() => Run(async (_, workspace) =>
    {
        workspace.SelectCanvasCommand.Execute(null);
        Assert.False(workspace.LayoutPanel!.HasOverlays);
        workspace.LayoutPanel.AddOverlayCommand.Execute(null);
        workspace.LayoutPanel!.AddOverlayCommand.Execute(null);
        var definition = workspace.ActiveDraft!.WorkingDefinition;
        Assert.Equal(2, definition.Overlays.Length);
        var layout = workspace.LayoutPanel!;
        Assert.True(workspace.IsCanvasSelected && layout.HasSelectedOverlay);
        Assert.Equal(definition.Overlays[1].Id, layout.Overlays.Single(row => row.IsSelected).Id);
        Assert.Equal(["叠加信息栏 1", "叠加信息栏 2"], layout.Overlays.Select(row => row.Name));

        var row = layout.Overlays[1];
        layout.OverlayAnchor    = layout.AnchorOptions.Single(option => option.Value == nameof(OverlayAnchor.TopLeft));
        layout.OverlayReference = layout.ReferenceOptions.Single(option => option.Value == nameof(FrameSide.Bottom));
        layout.OverlayOffsetX   = "8";
        layout.OverlayWidthMode =
            layout.OverlayWidthModes.Single(option => option.Value == StudioLayoutPanelViewModel.Fixed);
        layout.OverlayWidth = "200";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var overlay = workspace.ActiveDraft.WorkingDefinition.Overlays[1];
        Assert.Equal(OverlayAnchor.TopLeft, overlay.Anchor);
        Assert.Equal(FrameSide.Bottom, Assert.IsType<FrameSideOverlayReference>(overlay.Reference).Side);
        Assert.Equal(8, ((AbsoluteLength)overlay.Offset.X).Value);
        Assert.Equal(200, ((AbsoluteLength)Assert.IsType<FixedAxisSize>(overlay.Width).Value).Value);
        // The rows stay the same objects while values are applied, so an open popup stays open.
        Assert.Same(row, workspace.LayoutPanel!.Overlays[1]);
        Assert.Contains("左上", row.Summary);
        workspace.LayoutPanel.Overlays[0].SelectCommand.Execute(null);
        Assert.True(workspace.LayoutPanel.Overlays[0].IsSelected && !row.IsSelected);
        row.SelectCommand.Execute(null);

        // Drawn first now, so the other one is on top.
        workspace.LayoutPanel!.Overlays[1].MoveUpCommand.Execute(null);
        Assert.Equal(overlay.Id, workspace.ActiveDraft.WorkingDefinition.Overlays[0].Id);
        workspace.LayoutPanel!.Overlays[0].RemoveCommand.Execute(null);
        Assert.DoesNotContain(workspace.ActiveDraft.WorkingDefinition.Overlays, item => item.Id == overlay.Id);
        Assert.Single(workspace.LayoutPanel!.Overlays);
        Assert.True(workspace.IsCanvasSelected);
    });

    [Fact]
    public Task A_side_bar_widens_narrow_pictures_without_a_maximum() => Run(async (_, workspace) =>
    {
        workspace.SelectCanvasCommand.Execute(null);
        // Only a left or right info bar that fits its content can widen.
        Assert.False(workspace.LayoutPanel!.CanWiden);
        workspace.LayoutPanel.RightEdge.SelectCommand.Execute(null);
        Assert.False(workspace.LayoutPanel.CanWiden);
        workspace.LayoutPanel.SetInfoBarCommand.Execute(null);
        var layout = workspace.LayoutPanel!;
        Assert.True(layout.CanWiden && layout.IsWidenNone);

        layout.WidenSquareCommand.Execute(null);
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var definition = workspace.ActiveDraft!.WorkingDefinition;
        Assert.Equal((1d, WidthExpansionSide.Right),
            (definition.Canvas.MinimumAspectRatio, definition.Canvas.WidthExpansionSide));
        Assert.Null(Assert.IsType<ContentAxisSize>(((InfoBarFrameEdge)definition.Frame.Right).Bar.Thickness).Max);
        Assert.True(layout.IsWidenSquare && !layout.CanEditBarMax);

        layout.WidenCustomCommand.Execute(null);
        layout.WidenRatio = "3:4";
        await workspace.LiveApplyWork;
        Assert.Equal(0.75, workspace.ActiveDraft.WorkingDefinition.Canvas.MinimumAspectRatio);
        Assert.True(layout.IsWidenCustom);
        Assert.Equal("3:4", layout.WidenRatio);

        // A fixed thickness cannot widen; the design keeps its value.
        layout.BarMode  = layout.BarModes.Single(option => option.Value == StudioLayoutPanelViewModel.Fixed);
        layout.BarValue = "100";
        await workspace.LiveApplyWork;
        Assert.True(workspace.HasError);
        Assert.IsType<ContentAxisSize>(((InfoBarFrameEdge)workspace.ActiveDraft.WorkingDefinition.Frame.Right).Bar
            .Thickness);
        layout.BarMode = layout.BarModes.Single(option => option.Value == StudioLayoutPanelViewModel.Content);
        layout.WidenNoneCommand.Execute(null);
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Null(workspace.ActiveDraft.WorkingDefinition.Canvas.MinimumAspectRatio);
        Assert.True(layout.CanEditBarMax);
    });

    [Fact]
    public Task Canvas_background_switches_between_solid_and_blurred_preserves_session_blur_and_round_trips_blur() =>
        Run(async (services, workspace) =>
        {
            workspace.SelectCanvasCommand.Execute(null);
            var layout = workspace.LayoutPanel!;
            Assert.True(layout.IsBackgroundSolid);
            Assert.False(layout.IsBackgroundBlurred);
            Assert.Equal(50d, layout.BackgroundBlur);
            Assert.Equal("50%", layout.BackgroundBlurDisplay);
            Assert.False(layout.HasChanges);

            layout.SetBackgroundBlurredCommand.Execute(null);
            await workspace.LiveApplyWork;
            Assert.False(workspace.HasError, workspace.ErrorMessage);
            Assert.True(layout.IsBackgroundBlurred);
            Assert.Equal(50d, Assert.IsType<BlurredPhotoBackground>(workspace.ActiveDraft!.WorkingDefinition.Background).Blur);

            layout.BackgroundBlur = 78d;
            Assert.Equal("78%", layout.BackgroundBlurDisplay);
            await workspace.LiveApplyWork;
            Assert.False(workspace.HasError, workspace.ErrorMessage);
            Assert.Equal(78d, Assert.IsType<BlurredPhotoBackground>(workspace.ActiveDraft.WorkingDefinition.Background).Blur);

            layout.SetBackgroundSolidCommand.Execute(null);
            await workspace.LiveApplyWork;
            Assert.IsType<SolidBackground>(workspace.ActiveDraft.WorkingDefinition.Background);

            // 同一编辑会话离开并重回整体布局再切回模糊时，保留本次已调模糊度（不归回 50）。
            workspace.SelectedNode = workspace.RootNodes[0];
            Assert.Null(workspace.LayoutPanel);
            workspace.SelectCanvasCommand.Execute(null);
            layout = workspace.LayoutPanel!;
            Assert.True(layout.IsBackgroundSolid);
            Assert.False(layout.HasChanges);
            Assert.Equal(78d, layout.BackgroundBlur);
            Assert.Equal("78%", layout.BackgroundBlurDisplay);

            layout.SetBackgroundBlurredCommand.Execute(null);
            await workspace.LiveApplyWork;
            Assert.Equal(78d, Assert.IsType<BlurredPhotoBackground>(workspace.ActiveDraft.WorkingDefinition.Background).Blur);

            layout.ResetBackgroundBlurCommand.Execute(null);
            await workspace.LiveApplyWork;
            Assert.Equal(50d, layout.BackgroundBlur);
            Assert.Equal("50%", layout.BackgroundBlurDisplay);
            Assert.Equal(50d, Assert.IsType<BlurredPhotoBackground>(workspace.ActiveDraft.WorkingDefinition.Background).Blur);

            workspace.UndoCommand.Execute(null);
            Assert.Equal(78d, Assert.IsType<BlurredPhotoBackground>(workspace.ActiveDraft.WorkingDefinition.Background).Blur);
            Assert.Equal(78d, workspace.LayoutPanel!.BackgroundBlur);

            var evaluator = services.GetRequiredService<TemplateDefinitionEvaluator>();
            var sample    = new StudioSamplePhoto().Metadata.ApplyTo(new ImageMetadata());
            var output    = new ContainerOutputContext(new RasterImageSize(3000, 2000), new RasterImageSize(1500, 1000));
            foreach (var blur in new[] { 0d, 50d, 78d, 100d })
            {
                var definition = workspace.ActiveDraft.WorkingDefinition with
                {
                    Background = new BlurredPhotoBackground { Blur = blur },
                };
                var json       = Serializer.SerializeDefinition(definition);
                var roundTrip  = Serializer.DeserializeDefinition(json);
                var background = Assert.IsType<BlurredPhotoBackground>(roundTrip.Background);
                Assert.Equal(blur, background.Blur);

                var evaluated = evaluator.Evaluate(Serializer.CreateSnapshot(roundTrip), sample, output);
                var evaluatedBackground = evaluated.Document.Background;
                Assert.NotNull(evaluatedBackground);
                Assert.Equal(NativeBackgroundMode.Image, evaluatedBackground.Mode);
                Assert.Equal(blur / 100d, evaluatedBackground.BlurIntensity, 6);
            }
        });

    [Fact]
    public Task Text_display_sets_what_a_missing_value_becomes_and_model_symbols() => Run(async (_, workspace) =>
    {
        workspace.SelectCanvasCommand.Execute(null);
        var layout = workspace.LayoutPanel!;
        Assert.True(layout.IsMissingSegment);
        layout.MissingFallbackCommand.Execute(null);
        layout.MissingText = "N/A";
        var symbols = layout.CameraModelSymbols;
        layout.CameraModelSymbols = !symbols;
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var formatting = workspace.ActiveDraft!.WorkingDefinition.Formatting;
        Assert.Equal("N/A", Assert.IsType<FallbackTextPolicy>(formatting.OnMissing).Text);
        Assert.Equal(!symbols, formatting.CameraModelSymbols);
        Assert.Equal("invariant", formatting.Locale);
        layout.MissingNodeCommand.Execute(null);
        await workspace.LiveApplyWork;
        Assert.IsType<HideNodePolicy>(workspace.ActiveDraft.WorkingDefinition.Formatting.OnMissing);
    });

    private static FrameInfoBar Bottom(StudioWorkspaceViewModel workspace) =>
        Assert.IsType<InfoBarFrameEdge>(workspace.ActiveDraft!.WorkingDefinition.Frame.Bottom).Bar;

    [Fact]
    public Task The_gallery_view_builds_the_same_cards_as_gallery_and_trials_never_change_the_template() =>
        Run(async (_, workspace) =>
        {
            Assert.True(workspace.CanShowGalleryView);
            Assert.True(workspace.IsInfoBarView);
            workspace.SelectedInspectorTabIndex = 1;
            Assert.True(workspace.IsGalleryView);
            Assert.True(workspace.ShowsGalleryPanel);
            var trial = Assert.IsType<StudioGalleryTrialViewModel>(workspace.GalleryTrial);
            var cards = trial.Groups.SelectMany(group => group.Cards).ToArray();
            Assert.Equal(3, cards.Length);
            Assert.False(trial.HasTrialEdits);
            Assert.Null(trial.TrialSnapshot);
            var before = workspace.ActiveDraft!.WorkingDefinition;

            trial.ResetAll();
            Assert.Same(before, workspace.ActiveDraft.WorkingDefinition);
            // A template edit starts the trial over.
            workspace.SelectedNode         = Assert.Single(workspace.RootNodes);
            workspace.NodeEditor!.StackGap = "30";
            await workspace.LiveApplyWork;
            Assert.NotSame(trial, workspace.GalleryTrial);
            workspace.SelectedInspectorTabIndex = 0;
            Assert.False(workspace.IsGalleryView);
            Assert.Null(workspace.GalleryTrial);
        });

    private static Task Run(Func<ServiceProvider, StudioWorkspaceViewModel, Task> test) =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var store        = Path.Combine(Path.GetTempPath(), "parergon-canvas-" + Guid.NewGuid().ToString("N"));
            var localization = new LocalizationService("zh-CN", preferencePath: null);
            using var services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(localization)
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .AddSingleton(new TemplateLibraryStoreOptions { DirectoryPath = store })
                .BuildServiceProvider();
            try
            {
                var workspace = services.GetRequiredService<StudioWorkspaceViewModel>();
                workspace.LiveApplyDelay = TimeSpan.FromMilliseconds(1);
                workspace.OpenDraft(StudioDraft.FromLibrary(Classic()));
                await test(services, workspace);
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

    private static class ContainerNativePlanBuilderScale
    {
        public const double Minimum = Parergon.App.Services.Rendering.ContainerNativePlanBuilder.MinimumTextScale;
    }
}
