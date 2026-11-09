using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class StudioCardTests {
    private static readonly TemplateDocumentSerializer Serializer = new();
    private readonly StudioStructureEditor _editor = new(Serializer);
    private readonly LocalizationService _zh = Localization();

    [Fact]
    public void Split_and_combine_round_trip_a_card_container_with_its_gallery_rules() {
        var (definition, capabilities) = Classic();
        Assert.Equal(["Logo", "型号", "参数"], Names(definition, capabilities));
        var model = Preview(definition, capabilities)[1];
        Assert.Equal(["相机型号", "镜头型号"], model.Rows);

        var split = _editor.SplitCard(definition, capabilities, "camera-model", dissolve: false);
        Assert.False(Container(split.Definition, "identity-group").AsCard);
        Assert.Equal("identity-group", split.SelectedNodeId);
        Assert.DoesNotContain(split.Capabilities.Rules, rule => Targets(rule, "identity-group"));
        // The rows' own rules stay, so each row is a card again.
        Assert.Equal(["Logo", "相机型号", "镜头型号", "参数"], Names(split.Definition, split.Capabilities));

        var combined = _editor.CombineAsCard(split.Definition, split.Capabilities, ["identity-group"]);
        Assert.True(Container(combined.Definition, "identity-group").AsCard);
        Assert.Equal(StudioStructureEditor.CardProperties.Order(StringComparer.Ordinal),
            combined.Capabilities.Rules.Where(rule => Targets(rule, "identity-group")).Select(rule => rule.Property).Order(StringComparer.Ordinal));
        Assert.Equal(capabilities.Rules.Length, combined.Capabilities.Rules.Length);
        Assert.Equal(["Logo", "型号", "参数"], Names(combined.Definition, combined.Capabilities));
    }

    [Fact]
    public void Dissolving_puts_rows_back_and_combining_siblings_wraps_them_in_a_card_laid_out_like_their_parent() {
        var (definition, capabilities) = Classic();
        var dissolved = _editor.SplitCard(definition, capabilities, "metadata-group", dissolve: true);
        var root = (ContainerNode)dissolved.Definition.InfoBars[0].Root;
        Assert.Equal(["camera-brand", "identity-group", "exposure", "iso-date"], root.Children.Select(slot => slot.Node.NodeId));
        Assert.DoesNotContain(dissolved.Capabilities.Rules, rule => Targets(rule, "metadata-group"));
        Assert.Equal("exposure", dissolved.SelectedNodeId);
        Assert.Equal(4, Names(dissolved.Definition, dissolved.Capabilities).Count);

        var wrapped = _editor.CombineAsCard(dissolved.Definition, dissolved.Capabilities, ["iso-date", "exposure"]);
        root = (ContainerNode)wrapped.Definition.InfoBars[0].Root;
        var card = Assert.IsType<ContainerNode>(root.Children[2].Node);
        Assert.Equal(wrapped.SelectedNodeId, card.NodeId);
        Assert.True(card.AsCard);
        Assert.Equal(["exposure", "iso-date"], card.Children.Select(slot => slot.Node.NodeId));
        var parentStack = (StackLayout)root.Layout;
        var stack = Assert.IsType<StackLayout>(card.Layout);
        Assert.Equal((parentStack.Direction, parentStack.Gap, parentStack.CrossAlign), (stack.Direction, stack.Gap, stack.CrossAlign));
        Assert.Equal(["Logo", "型号", "参数"], Names(wrapped.Definition, wrapped.Capabilities));
    }

    [Fact]
    public void Combining_moves_a_shared_style_up_and_dissolving_carries_the_card_style_down() {
        var (definition, capabilities) = Classic();
        var split = _editor.SplitCard(definition, capabilities, "identity-group", dissolve: false);
        var color = new StyleValue<ForegroundSpec> { Value = new SolidForeground { Color = "#FF112233" } };
        var colored = Update(split.Definition, "identity-group", node => {
            var group = (ContainerNode)node;
            return group with { Children = [.. group.Children.Select(slot => slot with { Node = slot.Node with { TextStyle = new TextStyle { Foreground = color } } })] };
        });
        var combined = _editor.CombineAsCard(colored, split.Capabilities, ["identity-group"]);
        var card = Container(combined.Definition, "identity-group");
        Assert.Equal(color, card.TextStyle?.Foreground);
        Assert.All(card.Children, slot => Assert.Null(slot.Node.TextStyle));

        // The brand group's size and color reach its logos only through the group; dissolved, the logos keep them.
        var brand = _editor.CombineAsCard(definition, capabilities, ["camera-brand"]);
        var groupStyle = Container(brand.Definition, "camera-brand").TextStyle!;
        var dissolved = _editor.SplitCard(brand.Definition, brand.Capabilities, "camera-logo", dissolve: true);
        var root = (ContainerNode)dissolved.Definition.InfoBars[0].Root;
        Assert.Equal(["camera-logo", "camera-logo-secondary"], root.Children.Take(2).Select(slot => slot.Node.NodeId));
        Assert.All(root.Children.Take(2), slot => {
            Assert.Equal(groupStyle.FontSize, slot.Node.TextStyle?.FontSize);
            Assert.Equal(groupStyle.Foreground, slot.Node.TextStyle?.Foreground);
        });
    }

    [Fact]
    public void Roots_nested_cards_and_mixed_parents_are_refused() {
        var (definition, capabilities) = Classic();
        Assert.Throws<InvalidOperationException>(() => _editor.CombineAsCard(definition, capabilities, ["classic-root"]));
        Assert.Throws<InvalidOperationException>(() => _editor.CombineAsCard(definition, capabilities, ["camera-model"]));
        Assert.Throws<InvalidOperationException>(() => _editor.CombineAsCard(definition, capabilities, ["identity-group"]));
        Assert.Throws<InvalidOperationException>(() => _editor.CombineAsCard(definition, capabilities, ["camera-brand", "metadata-group"]));
        Assert.Throws<InvalidOperationException>(() => _editor.CombineAsCard(definition, capabilities, ["camera-logo", "camera-model"]));
        Assert.Throws<InvalidOperationException>(() => _editor.SplitCard(definition, capabilities, "camera-logo", dissolve: false));
    }

    [Fact]
    public void Workspace_names_the_card_and_splits_and_combines_from_the_selected_object() {
        using var workspace = Workspace();
        workspace.OpenDraft(StudioDraft.FromLibrary(ClassicDocument()));
        Select(workspace, "camera-model");
        Assert.True(workspace.IsInCard);
        Assert.False(workspace.CanOfferCombine);
        Assert.Contains("「型号」", workspace.CardMembershipText);
        Assert.Equal(["Logo", "型号", "参数"], workspace.CardPreview.Select(item => item.Name));
        Assert.Equal("型号", workspace.CardPreview.Single(item => item.IsSelected).Name);

        workspace.SplitCardCommand.Execute(null);
        Assert.Equal("identity-group", workspace.SelectedNode!.NodeId);
        Assert.False(workspace.IsInCard);
        Assert.True(workspace.CanOfferCombine);
        Assert.Equal(["Logo", "相机型号", "镜头型号", "参数"], workspace.CardPreview.Select(item => item.Name));
        // The siblings are offered, the selected one checked; the card beside it cannot join.
        Assert.Equal(["camera-brand", "identity-group", "metadata-group"], workspace.CardSiblings.Select(option => option.NodeId));
        Assert.Equal(["identity-group"], workspace.CardSiblings.Where(option => option.IsChecked).Select(option => option.NodeId));
        Assert.Equal(["Logo", "型号", "参数"], workspace.CardSiblings.Select(option => option.Name));
        Assert.Equal([true, true, false], workspace.CardSiblings.Select(option => option.CanJoin));

        workspace.CombineAsCardCommand.Execute(null);
        Assert.True(workspace.IsInCard);
        Assert.True(workspace.NodeEditor!.IsCard);
        Assert.Contains("卡片", workspace.SelectedNode!.DisplayName);
        workspace.NodeEditor.DisplayName = "器材";
        Assert.True(workspace.TryApplyInputs(), workspace.ErrorMessage);
        Assert.Equal(["Logo", "器材", "参数"], workspace.CardPreview.Select(item => item.Name));

        // Choosing a card in the preview selects its object.
        workspace.SelectCardCommand.Execute(workspace.CardPreview[2]);
        Assert.Equal("metadata-group", workspace.SelectedNode!.NodeId);
        workspace.UndoCommand.Execute(null);
        Assert.Equal(["Logo", "型号", "参数"], workspace.CardPreview.Select(item => item.Name));
    }

    [Fact]
    public Task The_outline_names_objects_like_gallery_and_combines_a_multi_selection() => AvaloniaTestRuntime.RunAsync(() => {
        _zh.Initialize();
        using var workspace = Workspace();
        workspace.OpenDraft(StudioDraft.FromLibrary(ClassicDocument()));
        var view = new StudioView { DataContext = workspace };
        var window = new Window { Content = view, Width = 1280, Height = 900, ShowInTaskbar = false };
        try {
            window.Show();
            window.UpdateLayout();
            var root = Assert.Single(workspace.RootNodes);
            Assert.Equal(["Logo", "型号", "参数"], root.Children.Select(node => node.Name));
            Assert.DoesNotContain(root.Children, node => node.DisplayName.Contains('{'));
            Assert.True(root.Children.Single(node => node.NodeId == "identity-group").IsCard);
            var tree = view.FindControl<TreeView>("StudioStructureTree")!;
            var menu = Assert.IsType<ContextMenu>(tree.ContextMenu);
            menu.Open(tree);
            window.UpdateLayout();
            var commands = menu.Items.OfType<MenuItem>().Select(item => item.Command).ToArray();
            Assert.Contains(workspace.CombineSelectionCommand, commands);
            Assert.Contains(workspace.SplitCardCommand, commands);
            Assert.Contains(workspace.DuplicateHereCommand, commands);
            Assert.Contains(workspace.RemoveNodeCommand, commands);
            menu.Close();
            Assert.Null(view.FindControl<Control>("StudioGalleryCards"));
            Capture(view, "studio-outline");

            Select(workspace, "identity-group");
            workspace.SplitCardCommand.Execute(null);
            window.UpdateLayout();
            root = Assert.Single(workspace.RootNodes);
            tree.SelectedItems!.Clear();
            tree.SelectedItems.Add(root.Children.Single(node => node.NodeId == "camera-brand"));
            tree.SelectedItems.Add(root.Children.Single(node => node.NodeId == "identity-group"));
            Assert.Equal(2, workspace.OutlineSelection.Count);
            Assert.True(workspace.CombineSelectionCommand.CanExecute(null));
            workspace.CombineSelectionCommand.Execute(null);
            var card = Assert.IsType<ContainerNode>(Assert.Single(workspace.RootNodes).Children[0].Node);
            Assert.True(card.AsCard);
            Assert.Equal(["camera-brand", "identity-group"], card.Children.Select(slot => slot.Node.NodeId));
        } finally {
            window.Close();
        }
        return Task.CompletedTask;
    });

    private IReadOnlyList<StudioCardPreviewItem> Preview(TemplateDefinition definition, TemplateCapabilities capabilities) =>
        StudioWorkspaceViewModel.BuildCardPreview(definition, capabilities, definition.InfoBars[0].InfoBarId, null, _zh);

    private List<string> Names(TemplateDefinition definition, TemplateCapabilities capabilities) =>
        [.. Preview(definition, capabilities).Select(item => item.Name)];

    private static bool Targets(CapabilityRule rule, string nodeId) => rule.Target is NodeCapabilityTarget target && target.NodeId == nodeId;

    private static void Select(StudioWorkspaceViewModel workspace, string nodeId) {
        static IEnumerable<StudioNodeViewModel> All(IEnumerable<StudioNodeViewModel> nodes) => nodes.SelectMany(node => All(node.Children).Prepend(node));
        workspace.SelectedNode = All(workspace.RootNodes).Single(node => node.NodeId == nodeId);
    }

    private static ContainerNode Container(TemplateDefinition definition, string nodeId) {
        static DesignNode? Find(DesignNode node, string id) => node.NodeId == id ? node
            : node is ContainerNode container ? container.Children.Select(slot => Find(slot.Node, id)).FirstOrDefault(found => found is not null) : null;
        return Assert.IsType<ContainerNode>(definition.InfoBars.Select(bar => Find(bar.Root, nodeId)).First(node => node is not null));
    }

    private static TemplateDefinition Update(TemplateDefinition definition, string nodeId, Func<DesignNode, DesignNode> change) {
        static DesignNode Walk(DesignNode node, string id, Func<DesignNode, DesignNode> change) => node.NodeId == id ? change(node)
            : node is ContainerNode container ? container with { Children = [.. container.Children.Select(slot => slot with { Node = Walk(slot.Node, id, change) })] } : node;
        return definition with { InfoBars = [.. definition.InfoBars.Select(bar => bar with { Root = Walk(bar.Root, nodeId, change) })] };
    }

    private static (TemplateDefinition Definition, TemplateCapabilities Capabilities) Classic() {
        var snapshot = ClassicDocument().CurrentRevision.Snapshot;
        return (snapshot.Definition, snapshot.Capabilities);
    }

    private static TemplateLibraryDocument ClassicDocument() {
        var directory = Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera");
        var snapshot = Serializer.CreateSnapshot(
            Serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(directory, "template.json"))),
            Serializer.DeserializeCapabilities(File.ReadAllText(Path.Combine(directory, "capabilities.json"))));
        var document = StudioTestFixtures.Document();
        return document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
    }

    private static LocalizationService Localization() => new("zh-CN", preferencePath: null);

    private StudioWorkspaceViewModel Workspace() {
        var repository = new ControlledStudioRepository(ClassicDocument());
        return new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
            new StudioDraftFactory(Serializer, new ApplicationConfigurationService(null, null)),
            new StudioStructureEditor(Serializer), Serializer, _zh);
    }

    private static void Capture(Visual view, string name) {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Parergon.slnx"))) root = root.Parent;
        var directory = Path.Combine(root?.FullName ?? Directory.GetCurrentDirectory(), "build", "gallery-simplified-review");
        Directory.CreateDirectory(directory);
        using var bitmap = new RenderTargetBitmap(new PixelSize(1280, 900));
        bitmap.Render(view);
        bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
