using Microsoft.Extensions.DependencyInjection;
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

/// <summary>Phase 3: the outline's commands and drag rules, and click-to-select in the preview.</summary>
[Collection(LocalizationTestCollection.Name)]
public sealed class StudioOutlineTests
{
    private static readonly TemplateDocumentSerializer Serializer = new();

    [Fact]
    public void Adding_inserts_right_after_the_selected_object_and_an_empty_container_or_root_takes_it_inside()
    {
        using var workspace = Open();
        Select(workspace, "camera-brand");
        workspace.AddTextCommand.Execute(null);
        Assert.Equal(1, Index(workspace, workspace.SelectedNode!.NodeId));
        Assert.IsType<TextNode>(workspace.SelectedNode.Node);

        Select(workspace, "exposure");
        workspace.AddTextCommand.Execute(null);
        Assert.Equal("metadata-group", workspace.SelectedNode!.ParentNodeId);
        Assert.Equal(1, workspace.SelectedNode.Index);

        workspace.AddContainerCommand.Execute(null);
        var container = workspace.SelectedNode!;
        workspace.AddTextCommand.Execute(null);
        Assert.Equal(container.NodeId, workspace.SelectedNode!.ParentNodeId);

        workspace.SelectedNode = Root(workspace);
        var count = Root(workspace).Children.Count;
        workspace.AddTextCommand.Execute(null);
        Assert.Equal(Root(workspace).NodeId, workspace.SelectedNode!.ParentNodeId);
        Assert.Equal(count, workspace.SelectedNode.Index);
    }

    [Fact]
    public void Duplicate_places_the_copy_after_the_original_and_delete_removes_the_whole_selection()
    {
        using var workspace = Open();
        Select(workspace, "camera-brand");
        workspace.DuplicateHereCommand.Execute(null);
        var copy = workspace.SelectedNode!;
        Assert.NotEqual("camera-brand", copy.NodeId);
        Assert.Equal(1, copy.Index);
        Assert.Equal(4, Root(workspace).Children.Count);

        var root = Root(workspace);
        workspace.SetOutlineSelection([root.Children[0], root.Children[1]]);
        Assert.True(workspace.RemoveNodeCommand.CanExecute(null));
        workspace.RemoveNodeCommand.Execute(null);
        Assert.Equal(["identity-group", "metadata-group"], Root(workspace).Children.Select(node => node.NodeId));
        workspace.UndoCommand.Execute(null);
        Assert.Equal(4, Root(workspace).Children.Count);
    }

    [Fact]
    public void Dropping_reorders_moves_into_a_container_and_refuses_impossible_targets()
    {
        using var workspace = Open();
        // Logo after Settings: the space now belongs before it (“model, space, logo, settings” style reorders).
        Assert.True(workspace.CanDropNode("camera-brand", "metadata-group", StudioDropPosition.Before));
        workspace.DropNode("camera-brand", "metadata-group", StudioDropPosition.Before);
        Assert.Equal(["identity-group", "camera-brand", "metadata-group"],
            Root(workspace).Children.Select(node => node.NodeId));
        workspace.UndoCommand.Execute(null);
        Assert.Equal(["camera-brand", "identity-group", "metadata-group"],
            Root(workspace).Children.Select(node => node.NodeId));

        workspace.DropNode("camera-brand", "metadata-group", StudioDropPosition.Inside);
        var settings = Root(workspace).Children.Single(node => node.NodeId == "metadata-group");
        Assert.Equal("camera-brand", settings.Children[^1].NodeId);
        workspace.UndoCommand.Execute(null);

        var root = Root(workspace);
        Assert.False(workspace.CanDropNode(root.NodeId, "metadata-group", StudioDropPosition.Inside));
        Assert.False(workspace.CanDropNode("camera-brand", root.NodeId, StudioDropPosition.Before));
        Assert.False(workspace.CanDropNode("metadata-group",
            root.Children.Single(node => node.NodeId == "metadata-group").Children[0].NodeId,
            StudioDropPosition.After));
        // A card cannot be put inside another card, but a plain object can become one of its rows.
        Assert.True(root.Children.Single(node => node.NodeId == "metadata-group").IsCard);
        Assert.False(workspace.CanDropNode("identity-group", "metadata-group", StudioDropPosition.Inside));
        Assert.False(workspace.CanDropNode("identity-group", "exposure", StudioDropPosition.After));
        Assert.True(workspace.CanDropNode("camera-model", "exposure", StudioDropPosition.After));
    }

    [Fact]
    public Task Clicking_the_preview_selects_the_object_drawn_there() => AvaloniaTestRuntime.RunAsync(async () =>
    {
        var store        = Path.Combine(Path.GetTempPath(), "parergon-outline-" + Guid.NewGuid().ToString("N"));
        var localization = new LocalizationService("zh-CN", preferencePath: null);
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton<ILocalizationService>(localization)
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .AddSingleton(new TemplateLibraryStoreOptions { DirectoryPath = store })
            .BuildServiceProvider();
        try
        {
            var repository = new ControlledStudioRepository(Classic());
            using var workspace = new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
                new StudioDraftFactory(Serializer, new ApplicationConfigurationService(null, null)),
                new StudioStructureEditor(Serializer),
                Serializer, localization, services.GetRequiredService<ITemplatePreviewService>());
            workspace.OpenDraft(StudioDraft.FromLibrary(Classic()));
            var sample = new StudioSamplePhoto();
            await workspace.SetPreviewPhotoAsync(sample.Path, TestContext.Current.CancellationToken, sample.Metadata);
            Assert.False(workspace.HasPreviewError, workspace.PreviewError);
            Assert.NotNull(workspace.PreviewPlan);

            var leaf   = Root(workspace).Children.Single(node => node.NodeId == "metadata-group").Children[0];
            var region = Assert.Single(workspace.PreviewRegions(leaf.NodeId));
            Assert.Equal(leaf.NodeId,
                workspace.NodeAtPreviewPoint(region.X + region.Width / 2, region.Y + region.Height / 2));
            Assert.True(workspace.SelectNodeAtPreviewPoint(region.X + region.Width / 2, region.Y + region.Height / 2));
            Assert.Equal(leaf.NodeId, workspace.SelectedNode!.NodeId);
            // The photo itself is not an object.
            var canvas = workspace.PreviewPlan!.Layout.Canvas;
            Assert.False(workspace.SelectNodeAtPreviewPoint(canvas.X + canvas.Width / 2, canvas.Y + 1));
            Assert.Equal(leaf.NodeId, workspace.SelectedNode!.NodeId);
        }
        finally
        {
            if (Directory.Exists(store))
            {
                Directory.Delete(store, recursive: true);
            }
        }
    });

    private static StudioWorkspaceViewModel Open()
    {
        var repository = new ControlledStudioRepository(Classic());
        var workspace = new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
            new StudioDraftFactory(Serializer, new ApplicationConfigurationService(null, null)),
            new StudioStructureEditor(Serializer),
            Serializer, new LocalizationService("zh-CN", preferencePath: null));
        workspace.OpenDraft(StudioDraft.FromLibrary(Classic()));
        return workspace;
    }

    private static TemplateLibraryDocument Classic()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Fixtures", "classic_structure");
        var snapshot = Serializer.CreateSnapshot(
            Serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(directory, "template.json"))));
        var document = StudioTestFixtures.Document();
        return document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
    }

    private static StudioNodeViewModel Root(StudioWorkspaceViewModel workspace) => Assert.Single(workspace.RootNodes);

    private static IEnumerable<StudioNodeViewModel> All(IEnumerable<StudioNodeViewModel> nodes) =>
        nodes.SelectMany(node => new[] { node }.Concat(All(node.Children)));

    private static void Select(StudioWorkspaceViewModel workspace, string id) =>
        workspace.SelectedNode = All(workspace.RootNodes).Single(node => node.NodeId == id);

    private static int Index(StudioWorkspaceViewModel workspace, string id) =>
        All(workspace.RootNodes).Single(node => node.NodeId == id).Index;
}
