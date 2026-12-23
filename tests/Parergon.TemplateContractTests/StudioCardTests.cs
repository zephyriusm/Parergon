using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class StudioCardTests
{
    private static readonly TemplateDocumentSerializer Serializer = new();
    private readonly        StudioStructureEditor      _editor    = new(Serializer);
    private readonly        LocalizationService        _zh        = Localization();

    [Fact]
    public void Split_and_combine_round_trip_a_card_container_and_what_gallery_offers_for_it()
    {
        var definition = Classic();
        Assert.Equal(["Logo", "型号", "拍摄参数"], Names(definition));
        var model = Preview(definition)[1];
        Assert.Equal(["相机型号", "镜头型号"], model.Rows);

        var split = _editor.SplitCard(definition, "camera-model", dissolve: false);
        Assert.False(Container(split.Definition, "identity-group").AsCard);
        Assert.Equal("identity-group", split.SelectedNodeId);
        Assert.DoesNotContain(TemplateCapabilityCatalog.Derive(split.Definition).Rules,
            rule => Targets(rule, "identity-group"));
        // The rows' own rules stay, so each row is a card again.
        Assert.Equal(["Logo", "相机型号", "镜头型号", "拍摄参数"], Names(split.Definition));

        var combined = _editor.CombineAsCard(split.Definition, ["identity-group"]);
        Assert.True(Container(combined.Definition, "identity-group").AsCard);
        // Gallery offers a card its shared text style and its arrangement, without the template declaring it.
        Assert.Equal(
            new[]
            {
                "stack.crossAlign", "stack.direction", "stack.gap", "text.font.familyId", "text.font.slant",
                "text.font.weight", "text.foreground"
            },
            TemplateCapabilityCatalog.Derive(combined.Definition).Rules.Where(rule => Targets(rule, "identity-group"))
                .Select(rule => rule.Property).Order(StringComparer.Ordinal));
        Assert.Equal(TemplateCapabilityCatalog.Derive(definition).Rules.Length,
            TemplateCapabilityCatalog.Derive(combined.Definition).Rules.Length);
        Assert.Equal(["Logo", "型号", "拍摄参数"], Names(combined.Definition));
    }

    [Fact]
    public void Dissolving_puts_rows_back_and_combining_siblings_wraps_them_in_a_card_laid_out_like_their_parent()
    {
        var definition = Classic();
        var dissolved  = _editor.SplitCard(definition, "metadata-group", dissolve: true);
        var root       = (ContainerNode)dissolved.Definition.InfoBars[0].Root;
        Assert.Equal(["camera-brand", "identity-group", "exposure", "iso-date"],
            root.Children.Select(slot => slot.Node.NodeId));
        Assert.DoesNotContain(TemplateCapabilityCatalog.Derive(dissolved.Definition).Rules,
            rule => Targets(rule, "metadata-group"));
        Assert.Equal("exposure", dissolved.SelectedNodeId);
        Assert.Equal(4, Names(dissolved.Definition).Count);

        var wrapped = _editor.CombineAsCard(dissolved.Definition, ["iso-date", "exposure"]);
        root = (ContainerNode)wrapped.Definition.InfoBars[0].Root;
        var card = Assert.IsType<ContainerNode>(root.Children[2].Node);
        Assert.Equal(wrapped.SelectedNodeId, card.NodeId);
        Assert.True(card.AsCard);
        Assert.Equal(["exposure", "iso-date"], card.Children.Select(slot => slot.Node.NodeId));
        var parentStack = (StackLayout)root.Layout;
        var stack       = Assert.IsType<StackLayout>(card.Layout);
        Assert.Equal((parentStack.Direction, parentStack.Gap, parentStack.CrossAlign),
            (stack.Direction, stack.Gap, stack.CrossAlign));
        Assert.Equal(["Logo", "型号", "拍摄参数"], Names(wrapped.Definition));
    }

    [Fact]
    public void Combining_moves_a_shared_style_up_and_dissolving_carries_the_card_style_down()
    {
        var definition = Classic();
        var split      = _editor.SplitCard(definition, "identity-group", dissolve: false);
        var color      = new StyleValue<ForegroundSpec> { Value = new SolidForeground { Color = "#FF112233" } };
        var colored = Update(split.Definition, "identity-group", node =>
        {
            var group = (ContainerNode)node;
            return group with
            {
                Children =
                [
                    .. group.Children.Select(slot => slot with
                    {
                        Node = slot.Node with { TextStyle = new TextStyle { Foreground = color } }
                    })
                ]
            };
        });
        var combined = _editor.CombineAsCard(colored, ["identity-group"]);
        var card     = Container(combined.Definition, "identity-group");
        Assert.Equal(color, card.TextStyle?.Foreground);
        Assert.All(card.Children, slot => Assert.Null(slot.Node.TextStyle));

        // 显式赋予组文字样式且子节点无 StyleId 覆盖时，解散卡片会把继承的样式下推到子节点。
        var styled = Update(definition, "identity-group", node => ((ContainerNode)node) with
        {
            TextStyle = new TextStyle
            {
                FontSize = new StyleValue<DesignFontSize> { Value = new DesignFontSize { Value = 32 } },
                Foreground = color,
            },
            Children = [.. ((ContainerNode)node).Children.Select(slot => slot with { Node = slot.Node with { StyleId = null } })],
        });
        var groupStyle = Container(styled, "identity-group").TextStyle!;
        var dissolved  = _editor.SplitCard(styled, "camera-model", dissolve: true);
        var root       = (ContainerNode)dissolved.Definition.InfoBars[0].Root;
        var pushed     = root.Children.Where(slot => slot.Node.NodeId is "camera-model" or "lens-model").ToArray();
        Assert.Equal(2, pushed.Length);
        Assert.All(pushed, slot =>
        {
            Assert.Equal(groupStyle.FontSize, slot.Node.TextStyle?.FontSize);
            Assert.Equal(groupStyle.Foreground, slot.Node.TextStyle?.Foreground);
        });
    }

    [Fact]
    public void Roots_nested_cards_and_mixed_parents_are_refused()
    {
        var definition = Classic();
        Assert.Throws<InvalidOperationException>(() => _editor.CombineAsCard(definition, ["classic-root"]));
        Assert.Throws<InvalidOperationException>(() => _editor.CombineAsCard(definition, ["camera-model"]));
        Assert.Throws<InvalidOperationException>(() => _editor.CombineAsCard(definition, ["identity-group"]));
        Assert.Throws<InvalidOperationException>(() =>
            _editor.CombineAsCard(definition, ["camera-brand", "metadata-group"]));
        Assert.Throws<InvalidOperationException>(() =>
            _editor.CombineAsCard(definition, ["camera-logo", "camera-model"]));
        Assert.Throws<InvalidOperationException>(() => _editor.SplitCard(definition, "camera-logo", dissolve: false));
    }

    [Fact]
    public void Workspace_names_the_card_and_splits_and_combines_from_the_selected_object()
    {
        using var workspace = Workspace();
        workspace.OpenDraft(StudioDraft.FromLibrary(ClassicDocument()));
        Select(workspace, "camera-model");
        Assert.True(workspace.IsInCard);
        Assert.False(workspace.CanOfferCombine);
        Assert.Contains("「型号」", workspace.CardMembershipText);
        Assert.Equal(["Logo", "型号", "拍摄参数"], workspace.CardPreview.Select(item => item.Name));
        Assert.Equal("型号", workspace.CardPreview.Single(item => item.IsSelected).Name);

        workspace.SplitCardCommand.Execute(null);
        Assert.Equal("identity-group", workspace.SelectedNode!.NodeId);
        Assert.False(workspace.IsInCard);
        Assert.True(workspace.CanOfferCombine);
        Assert.Equal(["Logo", "相机型号", "镜头型号", "拍摄参数"], workspace.CardPreview.Select(item => item.Name));
        // The siblings are offered, the selected one checked; the card beside it cannot join.
        Assert.Equal(["camera-brand", "identity-group", "metadata-group"],
            workspace.CardSiblings.Select(option => option.NodeId));
        Assert.Equal(["identity-group"],
            workspace.CardSiblings.Where(option => option.IsChecked).Select(option => option.NodeId));
        Assert.Equal(["Logo", "型号", "拍摄参数"], workspace.CardSiblings.Select(option => option.Name));
        Assert.Equal([true, true, false], workspace.CardSiblings.Select(option => option.CanJoin));

        workspace.CombineAsCardCommand.Execute(null);
        Assert.True(workspace.IsInCard);
        Assert.True(workspace.NodeEditor!.IsCard);
        Assert.Contains("卡片", workspace.SelectedNode!.DisplayName);
        workspace.NodeEditor.DisplayName = "器材";
        Assert.True(workspace.TryApplyInputs(), workspace.ErrorMessage);
        Assert.Equal(["Logo", "器材", "拍摄参数"], workspace.CardPreview.Select(item => item.Name));

        // Choosing a card in the preview selects its object.
        workspace.SelectCardCommand.Execute(workspace.CardPreview[2]);
        Assert.Equal("metadata-group", workspace.SelectedNode!.NodeId);
        workspace.UndoCommand.Execute(null);
        Assert.Equal(["Logo", "型号", "拍摄参数"], workspace.CardPreview.Select(item => item.Name));
    }

    [Fact]
    public Task The_outline_names_objects_like_gallery_and_combines_a_multi_selection() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            _zh.Initialize();
            using var workspace = Workspace();
            workspace.OpenDraft(StudioDraft.FromLibrary(ClassicDocument()));
            var view   = new StudioView { DataContext = workspace };
            var window = new Window { Content         = view, Width = 1280, Height = 900, ShowInTaskbar = false };
            try
            {
                window.Show();
                window.UpdateLayout();
                var root = Assert.Single(workspace.RootNodes);
                Assert.Equal(["Logo", "型号", "拍摄参数"], root.Children.Select(node => node.Name));
                Assert.DoesNotContain(root.Children, node => node.DisplayName.Contains('{'));
                Assert.True(root.Children.Single(node => node.NodeId == "identity-group").IsCard);
                var tree = view.FindStudioControl<TreeView>("StudioStructureTree")!;
                var menu = Assert.IsType<ContextMenu>(tree.ContextMenu);
                menu.Open(tree);
                window.UpdateLayout();
                var commands = menu.Items.OfType<MenuItem>().Select(item => item.Command).ToArray();
                Assert.Contains(workspace.CombineSelectionCommand, commands);
                Assert.Contains(workspace.SplitCardCommand, commands);
                Assert.Contains(workspace.DuplicateHereCommand, commands);
                Assert.Contains(workspace.RemoveNodeCommand, commands);
                menu.Close();
                Assert.Null(view.FindStudioControl<Control>("StudioGalleryCards"));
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
            }
            finally
            {
                window.Close();
            }

            return Task.CompletedTask;
        });

    [Fact]
    public void Studio_outline_keeps_literal_hint_while_card_preview_uses_semantic_title_and_respects_display_name()
    {
        var complexPath = Path.Combine(AppContext.BaseDirectory, "templates", "complex_frame", "template.json");
        var definition  = Serializer.DeserializeDefinition(File.ReadAllText(complexPath));
        var footerRoot  = Assert.IsType<ContainerNode>(definition.InfoBars[0].Root);
        var titleNode   = Assert.IsType<TextNode>(footerRoot.Children[0].Node);
        var cameraNode  = Assert.IsType<TextNode>(footerRoot.Children[1].Node);
        var overlayRoot = Assert.IsType<ContainerNode>(definition.InfoBars[1].Root);
        var captionNode = Assert.IsType<TextNode>(overlayRoot.Children[0].Node);

        // Studio 大纲树保留字面内容提示，Gallery 卡片预览展示统一能力名。
        Assert.Equal("自定义文字（TRAVEL JOURNAL）", StudioWorkspaceViewModel.ObjectName(definition, titleNode, _zh));
        Assert.Equal("相机型号 · 焦距", StudioWorkspaceViewModel.ObjectName(definition, cameraNode, _zh));
        Assert.Equal("自定义文字（At the Heart of the …）", StudioWorkspaceViewModel.ObjectName(definition, captionNode, _zh));

        Assert.Equal(["自定义文字", "相机型号 · 焦距"],
            StudioWorkspaceViewModel.BuildCardPreview(definition, definition.InfoBars[0].Id, null, _zh)
                .Select(item => item.Name));
        Assert.Equal(["自定义文字"],
            StudioWorkspaceViewModel.BuildCardPreview(definition, definition.InfoBars[1].Id, null, _zh)
                .Select(item => item.Name));

        // 英文环境下同样保持本地化提示与卡片语义标题。
        var en = LocalizationService.English;
        Assert.Equal("Custom text (TRAVEL JOURNAL)", StudioWorkspaceViewModel.ObjectName(definition, titleNode, en));
        Assert.Equal(["Custom text", "Camera model · Focal length"],
            StudioWorkspaceViewModel.BuildCardPreview(definition, definition.InfoBars[0].Id, null, en)
                .Select(item => item.Name));

        // 作者显式指定 DisplayName 时，大纲树与卡片预览均直接采用作者名称。
        var renamed = Update(definition, titleNode.NodeId, node => node with { DisplayName = "旅行主标题" });
        var renamedTitle = Assert.IsType<ContainerNode>(renamed.InfoBars[0].Root).Children[0].Node;
        Assert.Equal("旅行主标题", StudioWorkspaceViewModel.ObjectName(renamed, renamedTitle, _zh));
        Assert.Equal(["旅行主标题", "相机型号 · 焦距"],
            StudioWorkspaceViewModel.BuildCardPreview(renamed, renamed.InfoBars[0].Id, null, _zh)
                .Select(item => item.Name));
    }

    private IReadOnlyList<StudioCardPreviewItem> Preview(TemplateDefinition definition) =>
        StudioWorkspaceViewModel.BuildCardPreview(definition, definition.InfoBars[0].Id, null, _zh);

    private List<string> Names(TemplateDefinition definition) =>
        [.. Preview(definition).Select(item => item.Name)];

    private static bool Targets(CapabilityRule rule, string nodeId) =>
        rule.Target is NodeCapabilityTarget target && target.NodeId == nodeId;

    private static void Select(StudioWorkspaceViewModel workspace, string nodeId)
    {
        static IEnumerable<StudioNodeViewModel> All(IEnumerable<StudioNodeViewModel> nodes) =>
            nodes.SelectMany(node => All(node.Children).Prepend(node));

        workspace.SelectedNode = All(workspace.RootNodes).Single(node => node.NodeId == nodeId);
    }

    private static ContainerNode Container(TemplateDefinition definition, string nodeId)
    {
        static DesignNode? Find(DesignNode node, string id) => node.NodeId == id ? node
            : node is ContainerNode container ? container.Children.Select(slot => Find(slot.Node, id))
                .FirstOrDefault(found => found is not null) : null;

        return Assert.IsType<ContainerNode>(definition.InfoBars.Select(bar => Find(bar.Root, nodeId))
            .First(node => node is not null));
    }

    private static TemplateDefinition Update(TemplateDefinition definition, string nodeId,
        Func<DesignNode, DesignNode> change)
    {
        static DesignNode Walk(DesignNode node, string id, Func<DesignNode, DesignNode> change) => node.NodeId == id
            ? change(node)
            : node is ContainerNode container
                ? container with
                {
                    Children =
                    [
                        .. container.Children.Select(slot => slot with { Node = Walk(slot.Node, id, change) })
                    ]
                }
                : node;

        return definition with
        {
            InfoBars = [.. definition.InfoBars.Select(bar => bar with { Root = Walk(bar.Root, nodeId, change) })]
        };
    }

    private static TemplateDefinition Classic() => ClassicDocument().CurrentRevision.Snapshot.Definition;

    private static TemplateLibraryDocument ClassicDocument()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Fixtures", "classic_structure");
        var snapshot = Serializer.CreateSnapshot(
            Serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(directory, "template.json"))));
        var document = StudioTestFixtures.Document();
        return document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
    }

    private static LocalizationService Localization() => new("zh-CN", preferencePath: null);

    private StudioWorkspaceViewModel Workspace()
    {
        var repository = new ControlledStudioRepository(ClassicDocument());
        return new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
            new StudioDraftFactory(Serializer, new ApplicationConfigurationService(null, null)),
            new StudioStructureEditor(Serializer), Serializer, _zh);
    }

    private static void Capture(Visual view, string name)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Parergon.slnx")))
        {
            root = root.Parent;
        }

        var directory = Path.Combine(root?.FullName ?? Directory.GetCurrentDirectory(), "build",
            "gallery-simplified-review");
        Directory.CreateDirectory(directory);
        using var bitmap = new RenderTargetBitmap(new PixelSize(1280, 900));
        bitmap.Render(view);
        bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
