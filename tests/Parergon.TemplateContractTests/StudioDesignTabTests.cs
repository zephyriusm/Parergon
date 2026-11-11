using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>Phase 4: the design tab's plain fields and the Gallery tab's exposures.</summary>
[Collection(LocalizationTestCollection.Name)]
public sealed class StudioDesignTabTests {
    private static readonly TemplateDocumentSerializer Serializer = new();

    [Fact]
    public async Task Text_style_fields_write_only_what_changed_and_empty_inherits() {
        using var workspace = Open();
        Select(workspace, "camera-model");
        var style = workspace.TextStyleEditor!;
        var before = Node(workspace, "camera-model").TextStyle;

        style.FontSize = "30";
        style.Color = "#ff0000";
        style.Weight = style.WeightOptions.Single(option => option.Value == "700");
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var text = Node(workspace, "camera-model").TextStyle!;
        Assert.Equal(30, text.FontSize!.Value!.Value);
        Assert.Equal("#FFFF0000", Assert.IsType<SolidForeground>(text.Foreground!.Value).Color);
        Assert.Equal(700, text.Font!.Weight!.Value);
        Assert.Equal(before?.Font?.FamilyId, text.Font.FamilyId);
        Assert.Same(style, workspace.TextStyleEditor);

        style.FontSize = "";
        await workspace.LiveApplyWork;
        Assert.Null(Node(workspace, "camera-model").TextStyle!.FontSize);

        style.Color = "red";
        await workspace.LiveApplyWork;
        Assert.True(workspace.HasError);
        Assert.Equal("#FFFF0000", Assert.IsType<SolidForeground>(Node(workspace, "camera-model").TextStyle!.Foreground!.Value).Color);
    }

    [Fact]
    public async Task Arrangement_sets_both_alignments_of_a_stack() {
        using var workspace = Open();
        Select(workspace, "metadata-group");
        var editor = workspace.NodeEditor!;
        editor.MainAlign = editor.MainAlignOptions.Single(option => option.Value == nameof(MainAlignment.End));
        editor.CrossAlign = editor.CrossAlignOptions.Single(option => option.Value == nameof(CrossAlignment.Start));
        await workspace.LiveApplyWork;
        var stack = Assert.IsType<StackLayout>(((ContainerNode)Node(workspace, "metadata-group")).Layout);
        Assert.Equal(MainAlignment.End, stack.MainAlign);
        Assert.Equal(CrossAlignment.Start, stack.CrossAlign);
    }

    [Fact]
    public async Task Text_content_is_edited_as_ordered_chips_of_fields_and_typed_text() {
        using var workspace = Open();
        Select(workspace, "exposure");
        var editor = workspace.ContentEditor!;
        Assert.True(editor.IsTextContent && editor.IsEditable);
        Assert.Equal(["焦距", "光圈", "快门速度"], editor.TextChips.Select(chip => chip.Label));

        // Add a field, add typed text, move it to the front, and change the separator.
        editor.ToggleChipField(Parergon.App.Models.Images.MetadataFieldNames.ExposureIso);
        var typed = editor.AddLiteralChip("@")!;
        editor.MoveChip(typed, 0);
        editor.TextSeparator = " · ";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var content = ((TextNode)Node(workspace, "exposure")).Content;
        Assert.Equal(" · ", content.Separator);
        Assert.Equal("@", Assert.IsType<LiteralSegment>(content.Segments[0]).Value);
        Assert.Equal(["exposure.focalLength", "exposure.aperture", "exposure.shutterSpeed", "exposure.iso"],
            content.Segments.Skip(1).Cast<MetadataBinding>().Select(binding => binding.Field));
        // A field the template already formats keeps that formatting; a new one gets its usual wording.
        Assert.Equal("f/", ((MetadataBinding)content.Segments[2]).Prefix);
        Assert.Equal("ISO ", ((MetadataBinding)content.Segments[4]).Prefix);
        // The chips stay the same objects after publishing, so a chip being typed in keeps focus.
        Assert.Same(editor, workspace.ContentEditor);
        Assert.Same(typed, editor.TextChips[0]);

        // Leaving the field ends the typing run, so the next change is its own undo step.
        workspace.SealLiveEdit();
        typed.Text = "at";
        await workspace.LiveApplyWork;
        Assert.Equal("at", ((LiteralSegment)((TextNode)Node(workspace, "exposure")).Content.Segments[0]).Value);

        // Undo reloads the chips from the design.
        workspace.UndoCommand.Execute(null);
        Assert.Equal("@", workspace.ContentEditor!.TextChips[0].Text);

        // Content cannot be emptied.
        foreach (var chip in workspace.ContentEditor.TextChips.ToArray()) workspace.ContentEditor.RemoveChip(chip);
        await workspace.LiveApplyWork;
        Assert.True(workspace.HasError);
        Assert.Equal(5, ((TextNode)Node(workspace, "exposure")).Content.Segments.Length);

        // Other kinds of object have no content editor.
        Select(workspace, "camera-logo");
        Assert.Null(workspace.ContentEditor);
    }

    [Fact]
    public async Task A_logo_panel_sets_its_source_box_tint_and_opacity() {
        using var workspace = Open();
        Select(workspace, "camera-logo");
        var panel = workspace.ObjectPanel!;
        Assert.True(panel.IsLogo && panel.HasBox && !panel.HasSizeUnderMore);
        Assert.False(workspace.HasTextStyle);
        Assert.Equal("Logo · Logo", workspace.InspectorTitle);
        Assert.Equal(("auto", "80", "52", "100"), (panel.Source!.Value, panel.Width, panel.Height, panel.Opacity));

        panel.Source = panel.SourceOptions.Single(option => option.Value == "none");
        panel.Width = "64";
        panel.Tint = panel.TintOptions.Single(option => option.Value == "solid");
        panel.TintColor = "#336699";
        panel.Opacity = "50";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var logo = (LogoNode)Node(workspace, "camera-logo");
        Assert.IsType<NoLogoSource>(logo.Source);
        Assert.Equal(64, ((AbsoluteLength)((FixedAxisSize)logo.Size!.Width).Value).Value);
        Assert.Equal(52, ((AbsoluteLength)((FixedAxisSize)logo.Size.Height).Value).Value);
        Assert.Equal("#FF336699", Assert.IsType<SolidGraphicTint>(logo.Tint).Color);
        Assert.Equal(0.5, logo.Opacity);
        // The same panel follows the published object, so the control being typed in keeps focus.
        Assert.Same(panel, workspace.ObjectPanel);

        panel.Opacity = "140";
        await workspace.LiveApplyWork;
        Assert.True(workspace.HasError);
        Assert.Equal(0.5, ((LogoNode)Node(workspace, "camera-logo")).Opacity);
    }

    [Fact]
    public async Task A_line_panel_keeps_length_and_thickness_along_its_direction() {
        using var workspace = Open();
        Select(workspace, "camera-model");
        workspace.AddRuleCommand.Execute(null);
        var id = workspace.SelectedNode!.NodeId;
        var panel = workspace.ObjectPanel!;
        Assert.True(panel.IsRule && panel.IsHorizontalRule);
        Assert.Equal(("48", "1"), (panel.Length, panel.Thickness));

        panel.SetVerticalRuleCommand.Execute(null);
        panel.Length = "56";
        panel.Thickness = "2";
        panel.LineColor = "#CCCCCC";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var rule = (RuleNode)Node(workspace, id);
        Assert.Equal(RuleDirection.Vertical, rule.Direction);
        Assert.Equal(2, rule.StrokeWidth);
        Assert.Equal(2, ((AbsoluteLength)((FixedAxisSize)rule.Size!.Width).Value).Value);
        Assert.Equal(56, ((AbsoluteLength)((FixedAxisSize)rule.Size.Height).Value).Value);
        Assert.Equal("#FFCCCCCC", Assert.IsType<SolidForeground>(rule.Foreground).Color);

        workspace.ObjectPanel!.Thickness = "0";
        await workspace.LiveApplyWork;
        Assert.True(workspace.HasError);
        Assert.Equal(2, ((RuleNode)Node(workspace, id)).StrokeWidth);
    }

    [Fact]
    public async Task A_text_panel_adds_and_removes_its_label() {
        using var workspace = Open();
        Select(workspace, "camera-model");
        var panel = workspace.ObjectPanel!;
        Assert.True(panel.IsText && !panel.HasLabel);

        panel.Label = panel.LabelOptions.Single(option => option.Value == "outline");
        await workspace.LiveApplyWork;
        // A label needs its text before it can be published.
        Assert.True(workspace.HasError);
        Assert.Null(((TextNode)Node(workspace, "camera-model")).Label);

        workspace.ObjectPanel!.LabelText = "ISO";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var label = ((TextNode)Node(workspace, "camera-model")).Label!;
        Assert.Equal(("ISO", TextLabelBox.Outline), (label.Text, label.Box));

        workspace.ObjectPanel!.Label = workspace.ObjectPanel.LabelOptions.Single(option => option.Value == "none");
        await workspace.LiveApplyWork;
        Assert.Null(((TextNode)Node(workspace, "camera-model")).Label);
    }

    [Fact]
    public async Task More_sets_size_the_field_it_depends_on_and_what_empty_means() {
        using var workspace = Open();
        Select(workspace, "identity-group");
        var panel = workspace.ObjectPanel!;
        Assert.True(panel.HasSizeUnderMore);
        Assert.True(workspace.HasTextStyle);
        Assert.Equal("型号 · 卡片", workspace.InspectorTitle);
        Assert.Equal((StudioObjectPanelViewModel.Fill, StudioObjectPanelViewModel.Content), (panel.WidthMode!.Value, panel.HeightMode!.Value));
        Assert.Equal("", panel.VisibleField!.Value);

        panel.WidthMode = panel.WidthOptions.Single(option => option.Value == StudioObjectPanelViewModel.Fixed);
        panel.Width = "320";
        panel.VisibleField = panel.FieldOptions.Single(option => option.Value == "camera.model");
        panel.WhenEmpty = panel.EmptyOptions.Single(option => option.Value == nameof(EmptyBehavior.Keep));
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var group = Node(workspace, "identity-group");
        Assert.Equal(320, ((AbsoluteLength)((FixedAxisSize)group.Size!.Width).Value).Value);
        Assert.IsType<ContentAxisSize>(group.Size.Height);
        Assert.Equal("camera.model", Assert.IsType<MetadataPresentVisibility>(group.Visibility).Field);
        Assert.Equal(EmptyBehavior.Keep, group.EmptyBehavior);
        // Field names are shown in the interface language.
        Assert.Equal("相机型号", panel.FieldOptions.Single(option => option.Value == "camera.model").Label);
    }

    [Fact]
    public void A_size_the_panel_cannot_express_is_shown_as_file_defined_and_left_alone() {
        var relative = new NodeSize { Width = new ContentAxisSize { Min = new RelativeLength(0.1, LengthReference.PhotoWidth) } };
        var node = new TextNode {
            NodeId = "text", Size = relative, Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "A" }] },
        };
        var panel = new StudioObjectPanelViewModel(node, [], (_, _, _) => { }, null, new LocalizationService("zh-CN", preferencePath: null));
        Assert.Equal(StudioObjectPanelViewModel.Custom, panel.WidthMode!.Value);
        Assert.Equal("在模板文件中定义", panel.WidthMode.Label);
        Assert.DoesNotContain(panel.HeightOptions, option => option.Value == StudioObjectPanelViewModel.Custom);

        panel.WhenEmpty = panel.EmptyOptions.Single(option => option.Value == nameof(EmptyBehavior.Keep));
        panel.HeightMode = panel.HeightOptions.Single(option => option.Value == StudioObjectPanelViewModel.Fill);
        var changed = panel.BuildCandidate(node);
        Assert.Equal(EmptyBehavior.Keep, changed.EmptyBehavior);
        Assert.Equal(relative.Width, changed.Size!.Width);
        Assert.IsType<FillAxisSize>(changed.Size.Height);
    }

    private static StudioWorkspaceViewModel Open() {
        var repository = new ControlledStudioRepository(Classic());
        var workspace = new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
            new StudioDraftFactory(Serializer, new ApplicationConfigurationService(null, null)), new StudioStructureEditor(Serializer),
            Serializer, new LocalizationService("zh-CN", preferencePath: null)) { LiveApplyDelay = TimeSpan.FromMilliseconds(1) };
        workspace.OpenDraft(StudioDraft.FromLibrary(Classic()));
        return workspace;
    }

    private static TemplateLibraryDocument Classic() {
        var directory = Path.Combine(AppContext.BaseDirectory, "Fixtures", "classic_structure");
        var snapshot = Serializer.CreateSnapshot(
            Serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(directory, "template.json"))));
        var document = StudioTestFixtures.Document();
        return document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
    }

    private static IEnumerable<StudioNodeViewModel> All(IEnumerable<StudioNodeViewModel> nodes) =>
        nodes.SelectMany(node => new[] { node }.Concat(All(node.Children)));

    private static void Select(StudioWorkspaceViewModel workspace, string id) =>
        workspace.SelectedNode = All(workspace.RootNodes).Single(node => node.NodeId == id);

    private static DesignNode Node(StudioWorkspaceViewModel workspace, string id) => All(workspace.RootNodes).Single(node => node.NodeId == id).Node;

    private static IEnumerable<StudioPropertyEditorViewModel> Descendants(StudioPropertyEditorViewModel editor) =>
        new[] { editor }.Concat(editor.Children.SelectMany(Descendants));
}
