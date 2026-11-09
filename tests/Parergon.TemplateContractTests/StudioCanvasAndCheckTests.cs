using Microsoft.Extensions.DependencyInjection;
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
public sealed class StudioCanvasAndCheckTests {
    private static readonly TemplateDocumentSerializer Serializer = new();

    [Fact]
    public Task The_overflow_check_finds_the_narrow_portrait_and_phone_lens_cases_and_fitting_resolves_them() => Run(async (services, workspace) => {
        var check = services.GetRequiredService<StudioOverflowCheckService>();
        var draft = workspace.ActiveDraft!;
        var cases = check.Check(draft.WorkingDefinition, draft.WorkingCapabilities, TestContext.Current.CancellationToken);
        Assert.Equal(StudioOverflowCheckService.Ratios.Count * StudioOverflowCheckService.LensModels.Count, cases.Count);
        // Landscape photos have room for every name; a usual zoom fits camera portraits too.
        Assert.All(cases.Where(item => item.Ratio == "3:2"), item => Assert.True(item.Report.Fits, item.LensModel));
        Assert.True(cases.Single(item => item.Ratio == "2:3" && item.LensModel.StartsWith("FE 24-70", StringComparison.Ordinal)).Report.Fits);
        var phone = cases.Single(item => item.Ratio == "9:16" && item.LensModel.StartsWith("iPhone", StringComparison.Ordinal)).Report;
        Assert.False(phone.Fits);
        Assert.True(phone.OverflowDu > 0);
        Assert.InRange(phone.TextScale, ContainerNativePlanBuilderScale.Minimum, 1);
        // A long but plain name only needs shrinking.
        var nikkor = cases.Single(item => item.Ratio == "9:16" && item.LensModel.StartsWith("NIKKOR", StringComparison.Ordinal)).Report;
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
    public Task The_canvas_node_shows_template_settings_and_where_bars_sit() => Run(async (_, workspace) => {
        workspace.SelectCanvasCommand.Execute(null);
        Assert.True(workspace.IsCanvasSelected);
        Assert.Null(workspace.SelectedNode);
        Assert.Equal("画布与边框", workspace.InspectorTitle);
        Assert.Equal(["Canvas", "Background", "Frame", "Formatting"], workspace.CanvasEditors.Select(editor => editor.Name));
        Assert.Equal(["Top", "Right", "Bottom", "Left", "overlay"], workspace.PlacementSlots.Select(slot => slot.Key));
        Assert.True(workspace.PlacementSlots.Single(slot => slot.Key == "Bottom").IsOccupied);
        Assert.Equal("底部信息栏", workspace.PlacementSlots.Single(slot => slot.Key == "Bottom").Occupant);

        // Editing a template setting keeps the canvas selected.
        var radius = workspace.CanvasEditors.Single(editor => editor.Name == "Canvas").Find("PhotoCornerRadius")!;
        radius.TextValue = "12";
        await workspace.LiveApplyWork;
        Assert.Equal(12, workspace.ActiveDraft!.WorkingDefinition.Canvas.PhotoCornerRadius);
        Assert.True(workspace.IsCanvasSelected);

        // An empty edge adds an info bar there.
        var top = workspace.PlacementSlots.Single(slot => slot.Key == "Top");
        Assert.False(top.IsOccupied);
        top.Command.Execute(null);
        Assert.IsType<InfoBarFrameEdge>(workspace.ActiveDraft.WorkingDefinition.Frame.Top);
        Assert.False(workspace.IsCanvasSelected);
        Assert.NotNull(workspace.SelectedNode);
    });

    [Fact]
    public Task The_gallery_view_builds_the_same_cards_as_gallery_and_trials_never_change_the_template() => Run(async (_, workspace) => {
        Assert.True(workspace.CanShowGalleryView);
        workspace.IsGalleryView = true;
        var trial = Assert.IsType<StudioGalleryTrialViewModel>(workspace.GalleryTrial);
        var cards = trial.Groups.SelectMany(group => group.Cards).ToArray();
        Assert.Equal(3, cards.Length);
        Assert.False(trial.HasTrialEdits);
        Assert.Null(trial.TrialSnapshot);
        var before = workspace.ActiveDraft!.WorkingDefinition;

        trial.ResetAll();
        Assert.Same(before, workspace.ActiveDraft.WorkingDefinition);
        // A template edit starts the trial over.
        workspace.SelectedNode = Assert.Single(workspace.RootNodes);
        workspace.NodeEditor!.StackGap = "30";
        await workspace.LiveApplyWork;
        Assert.NotSame(trial, workspace.GalleryTrial);
        workspace.IsGalleryView = false;
        Assert.Null(workspace.GalleryTrial);
    });

    private static Task Run(Func<ServiceProvider, StudioWorkspaceViewModel, Task> test) => AvaloniaTestRuntime.RunAsync(async () => {
        var store = Path.Combine(Path.GetTempPath(), "parergon-canvas-" + Guid.NewGuid().ToString("N"));
        var localization = new LocalizationService("zh-CN", preferencePath: null);
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton<ILocalizationService>(localization)
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .AddSingleton(new TemplateLibraryStoreOptions { DirectoryPath = store })
            .BuildServiceProvider();
        try {
            var workspace = services.GetRequiredService<StudioWorkspaceViewModel>();
            workspace.LiveApplyDelay = TimeSpan.FromMilliseconds(1);
            workspace.OpenDraft(StudioDraft.FromLibrary(Classic()));
            await test(services, workspace);
        } finally {
            if (Directory.Exists(store)) Directory.Delete(store, recursive: true);
        }
    });

    private static TemplateLibraryDocument Classic() {
        var directory = Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera");
        var snapshot = Serializer.CreateSnapshot(
            Serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(directory, "template.json"))),
            Serializer.DeserializeCapabilities(File.ReadAllText(Path.Combine(directory, "capabilities.json"))));
        var document = StudioTestFixtures.Document();
        return document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
    }

    private static class ContainerNativePlanBuilderScale {
        public const double Minimum = Parergon.App.Services.Rendering.ContainerNativePlanBuilder.MinimumTextScale;
    }
}
