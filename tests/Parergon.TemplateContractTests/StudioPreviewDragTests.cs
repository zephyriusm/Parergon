using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>Phase 5: dragging in a real rendered preview — drop zones, combining, snapping, bars and handles.</summary>
[Collection(LocalizationTestCollection.Name)]
public sealed class StudioPreviewDragTests
{
    private static readonly TemplateDocumentSerializer Serializer = new();

    [Fact]
    public Task An_objects_outer_quarters_insert_beside_it_and_its_middle_combines() => Run(Classic(),
        async workspace =>
        {
            var settings = Region(workspace, "metadata-group");
            var y        = settings.Y + settings.Height / 2;
            var before = workspace.PlanPreviewDrop("camera-brand", settings.X + settings.Width * 0.1, y,
                siblingsOnly: false)!;
            Assert.Equal(StudioPreviewDropKind.Before, before.Kind);
            Assert.Equal("metadata-group", before.TargetNodeId);
            Assert.Equal("插在「参数」前", workspace.PreviewDropLabel(before));
            // The middle of a row combines with that row.
            var row = Region(workspace, "exposure");
            var middle = workspace.PlanPreviewDrop("camera-brand", row.X + row.Width / 2, row.Y + row.Height / 2,
                siblingsOnly: false)!;
            Assert.Equal(StudioPreviewDropKind.Combine, middle.Kind);
            Assert.Equal("exposure", middle.TargetNodeId);
            // Alt keeps the object beside its neighbours.
            Assert.Equal(StudioPreviewDropKind.After,
                workspace.PlanPreviewDrop("camera-brand", settings.X + settings.Width * 0.6, y, siblingsOnly: true)!
                    .Kind);

            // Logo before Settings: “model, logo, settings” without combining anything.
            workspace.ApplyPreviewDrop("camera-brand", before);
            Assert.Equal(["identity-group", "camera-brand", "metadata-group"], RootIds(workspace));
            Assert.Equal("camera-brand", workspace.SelectedNode!.NodeId);
            workspace.UndoCommand.Execute(null);
            Assert.Equal(["camera-brand", "identity-group", "metadata-group"], RootIds(workspace));

            workspace.ApplyPreviewDrop("camera-brand", middle);
            var card = (ContainerNode)Root(workspace).Children.Single(slot => slot.Node.NodeId == "metadata-group")
                .Node;
            var group = Assert.IsType<ContainerNode>(card.Children[0].Node);
            Assert.False(group.AsCard);
            // The group runs across its vertical card.
            Assert.Equal(StackDirection.Horizontal, Assert.IsType<StackLayout>(group.Layout).Direction);
            Assert.Equal(["camera-brand", "exposure"], group.Children.Select(slot => slot.Node.NodeId).Order());
            workspace.UndoCommand.Execute(null);
            Assert.Equal(["camera-brand", "identity-group", "metadata-group"], RootIds(workspace));
            await Task.CompletedTask;
        });

    [Fact]
    public Task Between_two_rows_of_a_vertical_card_the_object_becomes_a_row() => Run(Classic(), async workspace =>
    {
        var settings =
            (ContainerNode)Root(workspace).Children.Single(slot => slot.Node.NodeId == "metadata-group").Node;
        var first  = Region(workspace, settings.Children[0].Node.NodeId);
        var second = Region(workspace, settings.Children[1].Node.NodeId);
        var card   = Region(workspace, "metadata-group");
        var drop = workspace.PlanPreviewDrop("camera-model", card.X + card.Width / 2, (first.Bottom + second.Y) / 2,
            siblingsOnly: false)!;
        Assert.Equal(StudioPreviewDropKind.Inside, drop.Kind);
        Assert.Equal("metadata-group", drop.ParentNodeId);
        Assert.Equal(1, drop.Index);
        Assert.True(drop.IsLine);
        workspace.ApplyPreviewDrop("camera-model", drop);
        settings = (ContainerNode)Root(workspace).Children.Single(slot => slot.Node.NodeId == "metadata-group").Node;
        Assert.Equal("camera-model", settings.Children[1].Node.NodeId);
        await Task.CompletedTask;
    });

    [Fact]
    public Task Dropping_in_free_space_snaps_the_containers_alignment() => Run(StudioTestFixtures.Document(),
        async workspace =>
        {
            workspace.SelectedNode = Assert.Single(workspace.RootNodes);
            workspace.AddTextCommand.Execute(null);
            await workspace.PreviewWork;
            var root  = Assert.Single(workspace.RootNodes);
            var bar   = Assert.Single(workspace.PreviewRegions(root.NodeId));
            var first = root.Children[0].NodeId;
            var drop  = workspace.PlanPreviewDrop(first, bar.Right - 2, bar.Y + bar.Height / 2, siblingsOnly: false)!;
            Assert.Equal(StudioPreviewDropKind.Align, drop.Kind);
            Assert.Equal(MainAlignment.End, drop.Align);
            workspace.ApplyPreviewDrop(first, drop);
            var layout = Assert.IsType<StackLayout>(Root(workspace).Layout);
            Assert.Equal(MainAlignment.End, layout.MainAlign);
            Assert.Equal(first, Root(workspace).Children[^1].Node.NodeId);
        });

    [Fact]
    public Task A_frame_bar_dragged_to_another_edge_moves_there_and_offers_to_turn() => Run(Classic(),
        async workspace =>
        {
            var definition = workspace.ActiveDraft!.WorkingDefinition;
            var placement  = Assert.IsType<InfoBarFrameEdge>(definition.Frame.Bottom).Bar.Id;
            var canvas     = workspace.PreviewPlan!.Layout.Canvas;
            var drop       = workspace.PlanPlacementDrop(placement, 0, 0, canvas.X + 1, canvas.Y + canvas.Height / 2)!;
            Assert.Equal(FrameSide.Left, drop.Side);
            Assert.Equal("移到左侧", workspace.PlacementDropLabel(drop));
            workspace.ApplyPlacementDrop(drop);
            definition = workspace.ActiveDraft.WorkingDefinition;
            Assert.Equal(placement, Assert.IsType<InfoBarFrameEdge>(definition.Frame.Left).Bar.Id);
            Assert.IsNotType<InfoBarFrameEdge>(definition.Frame.Bottom);
            Assert.True(workspace.HasDirectionSuggestion);
            await Task.CompletedTask;
        });

    [Fact]
    public Task An_overlay_snaps_to_the_nearest_anchor_and_arrows_nudge_its_offset() => Run(
        StudioTestFixtures.Document(), async workspace =>
        {
            workspace.AddOverlayPlacementCommand.Execute(null);
            await workspace.PreviewWork;
            var overlay = workspace.ActiveDraft!.WorkingDefinition.Overlays.Single();
            var bounds  = workspace.PreviewPlan!.Layout.Placements.Single(item => item.Id == overlay.Id).Bounds;
            var photo   = workspace.PreviewPlan.Layout.Photo;
            var drop = workspace.PlanPlacementDrop(overlay.Id, photo.Right - bounds.Right - 5,
                photo.Bottom - bounds.Bottom - 7, 0, 0)!;
            Assert.Equal(OverlayAnchor.BottomRight, drop.Anchor);
            Assert.Equal(-5, drop.OffsetX);
            Assert.Equal(-7, drop.OffsetY);
            workspace.ApplyPlacementDrop(drop);
            await workspace.PreviewWork;
            overlay = workspace.ActiveDraft.WorkingDefinition.Overlays.Single();
            Assert.Equal(OverlayAnchor.BottomRight, overlay.Anchor);

            workspace.SelectedPlacement = workspace.PlacementOptions.Single(option => option.InfoBarId == overlay.Id);
            Assert.True(workspace.NudgeOverlay(1, 0));
            overlay = workspace.ActiveDraft.WorkingDefinition.Overlays.Single();
            Assert.Equal(-4, ((AbsoluteLength)overlay.Offset.X).Value);
            Assert.Equal(OverlayAnchor.BottomRight, overlay.Anchor);
        });

    [Fact]
    public Task Spacing_handles_change_the_gap_and_padding_of_the_selected_stack() => Run(Classic(), async workspace =>
    {
        workspace.SelectedNode =
            Assert.Single(workspace.RootNodes).Children.Single(node => node.NodeId == "metadata-group");
        var handles = workspace.PreviewHandles();
        Assert.Single(handles, handle => handle.Kind == StudioHandleKind.Gap);
        Assert.Equal(4, handles.Count(handle => handle.Kind != StudioHandleKind.Gap));
        var card = (ContainerNode)workspace.SelectedNode.Node;
        var gap  = ((StackLayout)card.Layout).Gap;

        var value = workspace.HandleValue(StudioHandleKind.Gap, 0, 5.4)!.Value;
        Assert.Equal(Math.Round(gap + 5.4), value);
        workspace.ApplyHandle(StudioHandleKind.Gap, value);
        Assert.Equal(value, ((StackLayout)((ContainerNode)workspace.SelectedNode!.Node).Layout).Gap);

        var left = workspace.HandleValue(StudioHandleKind.PaddingLeft, 3, 0)!.Value;
        workspace.ApplyHandle(StudioHandleKind.PaddingLeft, left);
        Assert.Equal(left, ((ContainerNode)workspace.SelectedNode!.Node).Padding.Left);
        Assert.Equal(0, workspace.HandleValue(StudioHandleKind.PaddingRight, 1000, 0));
        await Task.CompletedTask;
    });

    private static Task Run(TemplateLibraryDocument document, Func<StudioWorkspaceViewModel, Task> test) =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var store        = Path.Combine(Path.GetTempPath(), "parergon-drag-" + Guid.NewGuid().ToString("N"));
            var localization = new LocalizationService("zh-CN", preferencePath: null);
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

    [Fact]
    public Task The_whole_layout_marks_edge_thickness_and_bar_content_lined_up_with_the_photo() => Run(Classic(),
        async workspace =>
        {
            workspace.SelectCanvasCommand.Execute(null);
            await workspace.PreviewWork;
            var guides = workspace.LayoutGuides();
            var photo  = workspace.PreviewPlan!.Layout.Photo;
            // Top, right and left borders of 24 and the bottom bar's thickness.
            Assert.Equal(4, guides.Count(guide => guide.Kind == StudioLayoutGuideKind.Band));
            Assert.Equal(3, guides.Count(guide => guide.Kind == StudioLayoutGuideKind.Band && guide.Label == "24"));
            var content = Assert.Single(guides, guide => guide.Kind == StudioLayoutGuideKind.Content).Rect;
            Assert.Equal(photo.X + 24, content.X, 3);
            // The bar's inset at each end equals the border beside it, so both lines along its content light up.
            Assert.Equal(2, guides.Count(guide => guide.Kind == StudioLayoutGuideKind.AlignedGuide));
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PARERGON_STUDIO_REVIEW_DIRECTORY")))
            {
                var view = new Parergon.App.Views.Studio.StudioView { DataContext = workspace };
                var window = new Avalonia.Controls.Window
                {
                    Content = view, Width = 1280, Height = 780, ShowInTaskbar = false
                };
                window.Show();
                try
                {
                    await StudioInteractionViewTests.DrainAsync(window, view);
                    await StudioInteractionViewTests.DrainAsync(window, view);
                    StudioInteractionViewTests.Capture(view, "studio-layout-guides");
                }
                finally
                {
                    window.Close();
                }
            }

            workspace.LayoutPanel!.InsetX = "20";
            await workspace.LiveApplyWork;
            await workspace.PreviewWork;
            Assert.DoesNotContain(workspace.LayoutGuides(), guide => guide.Kind == StudioLayoutGuideKind.AlignedGuide);

            // Nothing is drawn while an object is selected.
            workspace.SelectedNode = workspace.RootNodes[0];
            Assert.Empty(workspace.LayoutGuides());
        });

    [Fact]
    public Task The_info_bar_view_shows_the_selected_bar_and_the_finished_photo_shows_everything() => Run(Classic(),
        async workspace =>
        {
            await workspace.PreviewWork;
            var canvas = workspace.PreviewPlan!.Layout.Canvas;
            // An opened draft selects its first object, so the centre starts at its info bar.
            Assert.True(workspace.IsInfoBarView);
            // The whole layout shows the finished photo, whole.
            workspace.SelectCanvasCommand.Execute(null);
            await workspace.PreviewWork;
            Assert.True(workspace.IsFinishedView && !workspace.CanEditInPreview);
            Assert.Equal(canvas, workspace.PreviewViewport);
            var displayedFinished = workspace.DisplayedPreviewViewport!.Value;
            Assert.True(displayedFinished.X <= canvas.X + 1e-6 && displayedFinished.Y <= canvas.Y + 1e-6
                        && displayedFinished.Right >= canvas.Right - 1e-6
                        && displayedFinished.Bottom >= canvas.Bottom - 1e-6);
            Assert.Same(workspace.PreviewBitmap, workspace.PreviewImage);

            // Selecting an object shows its info bar close up, rendered directly at physical viewport density without CroppedBitmap.
            workspace.SelectedNode = workspace.RootNodes[0].Children[0];
            await workspace.PreviewWork;
            Assert.True(workspace.IsInfoBarView && workspace.CanEditInPreview);
            var bar = workspace.PreviewPlan.Layout.Placements.Single(item => item.Id == workspace.FocusedInfoBarId)
                .Bounds;
            var viewport = workspace.PreviewViewport!.Value;
            Assert.True(viewport.X <= bar.X && viewport.Y < bar.Y && viewport.Right >= bar.Right &&
                        viewport.Bottom >= bar.Bottom - 0.001);
            Assert.True(viewport.Height < canvas.Height / 2);
            var rendered = Assert.IsType<Avalonia.Media.Imaging.WriteableBitmap>(workspace.PreviewImage);
            Assert.Same(workspace.PreviewBitmap, rendered);
            var displayedBar = workspace.DisplayedPreviewViewport!.Value;
            Assert.True(displayedBar.X <= viewport.X + 1e-6 && displayedBar.Y <= viewport.Y + 1e-6
                        && displayedBar.Right >= viewport.Right - 1e-6
                        && displayedBar.Bottom >= viewport.Bottom - 1e-6);
            var bitmapRatio   = (double)rendered.PixelSize.Width / rendered.PixelSize.Height;
            var viewportRatio = displayedBar.Width / displayedBar.Height;
            Assert.InRange(Math.Abs(bitmapRatio - viewportRatio), 0d, 0.01d);
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PARERGON_STUDIO_REVIEW_DIRECTORY")))
            {
                var view = new Parergon.App.Views.Studio.StudioView { DataContext = workspace };
                var window = new Avalonia.Controls.Window
                {
                    Content = view, Width = 1280, Height = 780, ShowInTaskbar = false
                };
                window.Show();
                try
                {
                    await StudioInteractionViewTests.DrainAsync(window, view);
                    StudioInteractionViewTests.Capture(view, "studio-centre-infobar");
                }
                finally
                {
                    window.Close();
                }
            }

            // The finished photo is for looking and inspecting; editing or selecting another object stays in finished view.
            workspace.ShowFinishedViewCommand.Execute(null);
            await workspace.PreviewWork;
            Assert.True(workspace.IsFinishedView && !workspace.CanEditInPreview);
            Assert.Equal(canvas, workspace.PreviewViewport);
            workspace.SelectedNode = workspace.RootNodes[0];
            await workspace.PreviewWork;
            Assert.True(workspace.IsFinishedView);
            workspace.NodeEditor!.StackGap = "20";
            await workspace.LiveApplyWork;
            await workspace.PreviewWork;
            Assert.True(workspace.IsFinishedView);

            // Explicit switch back to info bar view works, and selecting whole layout displays finished photo without clearing user's choice.
            workspace.ShowInfoBarViewCommand.Execute(null);
            await workspace.PreviewWork;
            Assert.True(workspace.IsInfoBarView);
            Assert.NotNull(workspace.SelectedNode);
            workspace.SelectCanvasCommand.Execute(null);
            await workspace.PreviewWork;
            Assert.True(workspace.IsFinishedView);
            workspace.SelectedNode = workspace.RootNodes[0];
            await workspace.PreviewWork;
            Assert.True(workspace.IsInfoBarView);
        });

    [Fact]
    public Task Switching_from_infobar_to_whole_layout_computes_full_preview_rect_without_outer_resize() => Run(
        Classic(), async workspace =>
        {
            await workspace.PreviewWork;
            var view = new Parergon.App.Views.Studio.StudioView { DataContext = workspace };
            var window = new Avalonia.Controls.Window
            {
                Content = view, Width = 1280, Height = 780, ShowInTaskbar = false
            };
            window.Show();
            try
            {
                await StudioInteractionViewTests.DrainAsync(window, view);
                var infoBarRect = view.PreviewImageRect();
                Assert.NotNull(infoBarRect);

                workspace.SelectCanvasCommand.Execute(null);
                await workspace.PreviewWork;
                await StudioInteractionViewTests.DrainAsync(window, view);
                var canvasRect = view.PreviewImageRect();
                Assert.NotNull(canvasRect);
                Assert.True(canvasRect.Value.Height > infoBarRect.Value.Height * 2,
                    $"Expected whole layout rect height ({canvasRect.Value.Height}) to exceed info bar rect ({infoBarRect.Value.Height}).");
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Info_bar_and_finished_views_render_at_physical_viewport_density_and_reuse_authoritative_plan() => Run(
        Classic(), async workspace =>
        {
            workspace.ViewportResizeDebounce = TimeSpan.Zero;
            await workspace.PreviewWork;
            var authoritativePlan = workspace.PreviewPlan!;

            // 模拟 2.0x 高 DPI 屏幕下的 800x500 逻辑视口（1600x1000 物理像素）
            workspace.UpdatePreviewViewportMetrics(new Avalonia.Size(800, 500), 2.0d);
            await workspace.PreviewWork;
            Assert.Same(authoritativePlan, workspace.PreviewPlan);

            var infoBarBitmap = Assert.IsType<Avalonia.Media.Imaging.WriteableBitmap>(workspace.PreviewImage);
            Assert.Equal(new Avalonia.Vector(192d, 192d), infoBarBitmap.Dpi);
            // 突破旧 1280 上限：宽底栏完整贴合 1600 物理像素宽
            Assert.Equal(1600, infoBarBitmap.PixelSize.Width);

            // Finished 视图同样按真实视口物理尺寸渲染（而非写死 1280）且复用权威 Plan
            workspace.ShowFinishedViewCommand.Execute(null);
            await workspace.PreviewWork;
            Assert.Same(authoritativePlan, workspace.PreviewPlan);
            var finishedBitmap = Assert.IsType<Avalonia.Media.Imaging.WriteableBitmap>(workspace.PreviewImage);
            Assert.Equal(new Avalonia.Vector(192d, 192d), finishedBitmap.Dpi);
            Assert.True(finishedBitmap.PixelSize.Width == 1600 || finishedBitmap.PixelSize.Height == 1000);
        });

    [Theory]
    [InlineData(StudioStarterLayouts.TopBottom)]
    [InlineData(StudioStarterLayouts.LeftRight)]
    [InlineData(StudioStarterLayouts.Overlay)]
    [InlineData(StudioStarterLayouts.Frame)]
    [InlineData(StudioStarterLayouts.Composite)]
    public Task Every_starting_layout_renders_on_the_sample_photo(string starter) => Run(Starter(starter),
        async workspace =>
        {
            workspace.SelectCanvasCommand.Execute(null);
            await workspace.PreviewWork;
            Assert.False(workspace.HasPreviewError, workspace.PreviewError);
            Assert.NotNull(workspace.PreviewPlan);
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PARERGON_STUDIO_REVIEW_DIRECTORY")))
            {
                var view = new Parergon.App.Views.Studio.StudioView { DataContext = workspace };
                var window = new Avalonia.Controls.Window
                {
                    Content = view, Width = 1280, Height = 780, ShowInTaskbar = false
                };
                window.Show();
                try
                {
                    await StudioInteractionViewTests.DrainAsync(window, view);
                    StudioInteractionViewTests.Capture(view, "studio-starter-" + starter);
                }
                finally
                {
                    window.Close();
                }
            }
        });

    [Fact]
    public Task Bordered_container_padding_handles_start_inside_the_border_stroke() => Run(Classic(),
        async workspace =>
        {
            var group = workspace.RootNodes[0].Children.First(node => node.IsContainer);
            Assert.False(workspace.HasVisibleBorder(group.NodeId));
            workspace.SelectedNode = group;
            workspace.ObjectPanel!.AddBoxStyleCommand.Execute(null);
            workspace.ObjectPanel.BorderWidth = "2";
            await workspace.LiveApplyWork;
            await workspace.PreviewWork;
            Assert.True(workspace.HasVisibleBorder(group.NodeId));

            var handles = workspace.PreviewHandles();
            var leftPad = Assert.Single(handles, h => h.Kind == StudioHandleKind.PaddingLeft);
            var topPad  = Assert.Single(handles, h => h.Kind == StudioHandleKind.PaddingTop);
            Assert.Equal(8d, leftPad.Rect.Width, 6);
            Assert.Equal(4d, topPad.Rect.Height, 6);
        });

    private static TemplateLibraryDocument Starter(string key)
    {
        var snapshot = Serializer.CreateSnapshot(StudioStarterLayouts.Load(Serializer, key));
        var document = StudioTestFixtures.Document();
        return document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
    }

    private static DuRect Region(StudioWorkspaceViewModel workspace, string nodeId) =>
        Assert.Single(workspace.PreviewRegions(nodeId));

    private static ContainerNode Root(StudioWorkspaceViewModel workspace) =>
        Assert.IsType<ContainerNode>(Assert.Single(workspace.ActiveDraft!.WorkingDefinition.InfoBars).Root);

    private static string[] RootIds(StudioWorkspaceViewModel workspace) =>
        [.. Root(workspace).Children.Select(slot => slot.Node.NodeId)];

    private static TemplateLibraryDocument Classic()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Fixtures", "classic_structure");
        var snapshot = Serializer.CreateSnapshot(
            Serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(directory, "template.json"))));
        var document = StudioTestFixtures.Document();
        return document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
    }
}
