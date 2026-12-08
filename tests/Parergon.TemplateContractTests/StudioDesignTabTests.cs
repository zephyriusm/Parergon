using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>Phase 4: the design tab's plain fields and the Gallery tab's exposures.</summary>
[Collection(LocalizationTestCollection.Name)]
public sealed class StudioDesignTabTests
{
    private static readonly TemplateDocumentSerializer Serializer = new();

    private static readonly string[] TextFieldExamples =
    [
        "SONY", "ILCE-7M4", "SIGMA", "24-70mm F2.8 DG DN | Art 019", "70mm", "105mm", "f/14", "1/250s", "ISO 100",
        "2025-05-04 17:13:13", "30.5728° N, 104.0668° E", "Chang He",
    ];

    [Fact]
    public async Task Studio_text_fields_show_fixed_menu_examples_without_writing_them_into_the_draft()
    {
        using var workspace = Open();
        Select(workspace, "exposure");
        var editor     = workspace.ContentEditor!;
        var draft      = workspace.ActiveDraft!;
        var definition = Serializer.SerializeDefinition(draft.WorkingDefinition);
        Assert.True(editor.ShowsFieldExamples);
        Assert.Equal(TextFieldExamples, editor.ChipFieldOptions.Select(option => option.Detail));
        Assert.Equal("我的摄影作品", editor.CustomTextExample);
        Assert.All(editor.TextChips, chip => Assert.Null(chip.Detail));

        await workspace.SetPreviewPhotoAsync("different-camera.jpg", TestContext.Current.CancellationToken,
            new ImageMetadataOverride
            {
                HasCamera   = true,
                CameraMake  = "NIKON",
                CameraModel = "Z8",
                HasIso      = true,
                Iso         = 6400
            });
        await workspace.SetPreviewPhotoAsync("another-camera.jpg", TestContext.Current.CancellationToken,
            new ImageMetadataOverride { HasCamera = true, CameraMake = "Canon", CameraModel = "EOS R5" });
        Assert.Same(editor, workspace.ContentEditor);
        Assert.Equal(TextFieldExamples, editor.ChipFieldOptions.Select(option => option.Detail));
        Select(workspace, "camera-model");
        editor = workspace.ContentEditor!;
        Assert.True(editor.ShowsFieldExamples);
        Assert.Equal(TextFieldExamples, editor.ChipFieldOptions.Select(option => option.Detail));
        Assert.Equal(definition, Serializer.SerializeDefinition(draft.WorkingDefinition));
        Assert.Empty(draft.InputBuffers);
        Assert.False(draft.HasUnsavedChanges);
        Assert.False(editor.IsDirty);
        Assert.Equal(0, editor.InputRevision);

        editor.AddLiteralChip("Authored caption");
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Same(editor, workspace.ContentEditor);
        Assert.True(editor.ShowsFieldExamples);
        Assert.Equal(TextFieldExamples, editor.ChipFieldOptions.Select(option => option.Detail));
        var content = ((TextNode)Node(workspace, "camera-model")).Content;
        Assert.Equal(MetadataFieldNames.CameraModel, Assert.IsType<MetadataBinding>(content.Segments[0]).Field);
        Assert.Equal("Authored caption", Assert.IsType<LiteralSegment>(content.Segments[1]).Value);
        Assert.Equal(2, content.Segments.Length);

        workspace.CloseDraftCommand.Execute(null);
        Assert.True(workspace.IsDraftChangeConfirmationOpen);
        workspace.ConfirmDiscardCommand.Execute(null);
        Assert.False(workspace.HasDraft);
        workspace.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
        workspace.SelectedNode = All(workspace.RootNodes).First(node => node.Node is TextNode);
        Assert.True(workspace.ContentEditor!.ShowsFieldExamples);
        Assert.Equal(TextFieldExamples, workspace.ContentEditor.ChipFieldOptions.Select(option => option.Detail));
        Assert.False(workspace.ContentEditor.IsDirty);
        Assert.False(workspace.HasUnsavedChanges);
    }

    [Fact]
    public Task Example_menu_labels_are_only_shown_in_studio_while_gallery_keeps_live_photo_values() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            new LocalizationService("zh-CN", preferencePath: null).Initialize();
            using var workspace = Open();
            Select(workspace, "camera-model");
            await WithFieldMenuAsync(workspace.ContentEditor!, panel =>
            {
                var hint = panel.GetLogicalDescendants().OfType<TextBlock>()
                    .Single(text => text.Name == "GalleryFieldExamplesHint");
                Assert.True(hint.IsVisible);
                Assert.Equal("示例数据", hint.Text);
                var example = panel.GetLogicalDescendants().OfType<TextBlock>()
                    .Single(text => text.Name == "GalleryCustomTextExample");
                Assert.True(example.IsVisible);
                Assert.Equal("我的摄影作品", example.Text);
                // Expand only the review image's scroll viewport so every entry can be inspected at the real menu width.
                panel.GetLogicalDescendants().OfType<ScrollViewer>().Single().MaxHeight = double.PositiveInfinity;
                panel.Measure(Size.Infinity);
                panel.Arrange(new Rect(panel.DesiredSize));
                var repository = new DirectoryInfo(AppContext.BaseDirectory);
                while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "Parergon.slnx")))
                {
                    repository = repository.Parent;
                }

                Assert.NotNull(repository);
                var directory = Path.Combine(repository.FullName, "build", "photo-panel-review-20261117");
                Directory.CreateDirectory(directory);
                using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(panel.Bounds.Width),
                    (int)Math.Ceiling(panel.Bounds.Height)));
                bitmap.Render(panel);
                bitmap.Save(Path.Combine(directory, "studio-field-examples.png"), PngBitmapEncoderOptions.Default);
            });

            var rule = new CapabilityRule
            {
                Target = new TemplateCapabilityTarget(), Property = "text.content", Mode = CapabilityMode.Editable
            };
            var gallery = new GalleryFieldEditorViewModel(new(rule.Target, rule),
                new GalleryValue<DesignTextContent>(new()
                {
                    Segments = [new MetadataBinding { Field = MetadataFieldNames.CameraModel }],
                }), _ => Task.CompletedTask, _ => Task.CompletedTask,
                new LocalizationService("zh-CN", preferencePath: null));
            var metadata = new ImageMetadata { CameraMake = "NIKON", CameraModel = "Z8" };
            gallery.MetadataPreview = field => GalleryMetadataPreview.Format(metadata, field);
            Assert.False(gallery.ShowsFieldExamples);
            Assert.Null(gallery.CustomTextExample);
            Assert.Equal("Z8",
                gallery.ChipFieldOptions.Single(option => option.Field == MetadataFieldNames.CameraModel).Detail);
            Assert.Equal("Z8", Assert.Single(gallery.TextChips).Detail);
            await WithFieldMenuAsync(gallery, panel =>
            {
                Assert.False(panel.GetLogicalDescendants().OfType<TextBlock>()
                    .Single(text => text.Name == "GalleryFieldExamplesHint").IsVisible);
                Assert.False(panel.GetLogicalDescendants().OfType<TextBlock>()
                    .Single(text => text.Name == "GalleryCustomTextExample").IsVisible);
            });

            metadata                = new ImageMetadata { CameraMake = "Canon", CameraModel = "EOS R5" };
            gallery.MetadataPreview = field => GalleryMetadataPreview.Format(metadata, field);
            Assert.Equal("EOS R5",
                gallery.ChipFieldOptions.Single(option => option.Field == MetadataFieldNames.CameraModel).Detail);
            Assert.Equal("EOS R5", Assert.Single(gallery.TextChips).Detail);
            Assert.False(gallery.IsDirty);
            Assert.Equal(0, gallery.InputRevision);
        });

    [Fact]
    public async Task Text_style_shows_the_values_in_use_and_writes_only_what_changed()
    {
        using var workspace = Open();
        Select(workspace, "camera-model");
        var style = workspace.TextStyleEditor!;
        // The text sets nothing itself: it shows the template's font and colour and its shared style's size.
        Assert.Null(Node(workspace, "camera-model").TextStyle);
        Assert.Equal(("montserrat", 400, false, "26", "#FF111111", "Left", ""),
            (style.Family!.Value, style.WeightValue, style.IsItalic, style.FontSize, style.Color, style.Align!.Value,
                style.LineHeight));
        // The text is as wide as its line, so alignment could not show: it is not offered, and italic takes its place.
        Assert.Equal((false, 0), (style.ShowsAlignment, style.ItalicColumn));

        style.FontSize = "30";
        style.Color    = "#ff0000";
        style.Weight   = style.WeightOptions.Single(option => option.Value == "bold");
        style.AlignCenterCommand.Execute(null);
        style.LineHeight = "1.4";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var text = Node(workspace, "camera-model").TextStyle!;
        Assert.Equal(30, text.FontSize!.Value!.Value);
        Assert.Equal("#FFFF0000", Assert.IsType<SolidForeground>(text.Foreground!.Value).Color);
        Assert.Equal(700, text.Font!.Weight!.Value);
        Assert.Equal(TextAlignment.Center, text.Alignment!.Value);
        Assert.Equal(1.4, text.LineHeight!.Value!.Multiplier);
        // Values left alone are not written.
        Assert.Null(text.Font.FamilyId);
        Assert.Null(text.Font.Slant);
        Assert.Same(style, workspace.TextStyleEditor);
        Assert.True(style.Weight!.Value == "bold" && style.IsAlignCenter && !style.IsAlignLeft);
        // An alignment the text sets itself stays in view until matched back to the level above.
        Assert.Equal((true, 1), (style.ShowsAlignment, style.ItalicColumn));
        style.AlignLeftCommand.Execute(null);
        await workspace.LiveApplyWork;
        Assert.Null(Node(workspace, "camera-model").TextStyle!.Alignment);
        Assert.False(style.ShowsAlignment);

        // 改回与外层/共享样式相同的字号后自动省略显式覆写。
        style.FontSize = "26";
        await workspace.LiveApplyWork;
        Assert.Null(Node(workspace, "camera-model").TextStyle!.FontSize);
        Assert.Equal("26", style.FontSize);

        // 字号不能为空，清空后应报错并保留原有继承字号。
        style.FontSize = "";
        await workspace.LiveApplyWork;
        Assert.True(workspace.HasError);
        Assert.Null(Node(workspace, "camera-model").TextStyle!.FontSize);
        style.FontSize = "26";

        // 仅输入非空非法色值才会报错；改回空字符串则切换为自动对比色。
        style.Color = "red";
        await workspace.LiveApplyWork;
        Assert.True(workspace.HasError);
        Assert.Equal("#FFFF0000",
            Assert.IsType<SolidForeground>(Node(workspace, "camera-model").TextStyle!.Foreground!.Value).Color);

        style.Color = "";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Equal(string.Empty, style.Color);
        Assert.True(style.IsColorAutomatic);
        var autoForeground = Assert.IsType<AutoContrastForeground>(
            Node(workspace, "camera-model").TextStyle!.Foreground!.Value);
        Assert.Equal(ContrastReference.PlacementBackground, autoForeground.Reference);
    }

    [Fact]
    public async Task Text_style_and_separator_support_auto_contrast_inheritance_and_preserve_photo_reference()
    {
        var baseDoc        = Classic();
        var baseDefinition = baseDoc.CurrentRevision.Snapshot.Definition;
        // 构造带有 ContrastReference.Photo 的手写模板与几何分隔符，验证局部改值不会破坏 Photo 参考。
        var photoTextDef = baseDefinition with
        {
            RootTextStyle = baseDefinition.RootTextStyle with
            {
                Foreground = StyleValue<ForegroundSpec>.Explicit(new AutoContrastForeground
                {
                    Reference = ContrastReference.Photo
                }),
            },
        };
        var cameraBrand = (ContainerNode)AllNodes(photoTextDef.InfoBars[0].Root)
            .Single(node => node.NodeId == "camera-brand");
        var photoSeparator = new LineSeparator
        {
            Width      = 2,
            Length     = new RelativeLength(0.6, LengthReference.ParentHeight),
            Foreground = new AutoContrastForeground { Reference = ContrastReference.Photo },
        };
        photoTextDef = photoTextDef.MapBars(bar => bar with
        {
            Root = ReplaceNode(bar.Root, cameraBrand with
            {
                Layout = ((StackLayout)cameraBrand.Layout) with { Separator = photoSeparator }
            })
        });
        var photoDoc = baseDoc with
        {
            CurrentRevision = baseDoc.CurrentRevision with { Snapshot = Serializer.CreateSnapshot(photoTextDef) }
        };

        using var workspace = Open(photoDoc);

        // 1. 继承自 AutoContrastForeground 的文本仅改字号时保留 Photo 参考，设纯色后再留空自动省略覆写。
        Select(workspace, "camera-model");
        var textStyle = workspace.TextStyleEditor!;
        Assert.Equal(string.Empty, textStyle.Color);
        Assert.True(textStyle.IsColorAutomatic);
        textStyle.FontSize = "28";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Null(Node(workspace, "camera-model").TextStyle!.Foreground);
        Assert.Equal(ContrastReference.Photo,
            Assert.IsType<AutoContrastForeground>(photoTextDef.RootTextStyle.Foreground!.Value).Reference);

        textStyle.Color = "#FF224466";
        await workspace.LiveApplyWork;
        Assert.Equal("#FF224466",
            Assert.IsType<SolidForeground>(Node(workspace, "camera-model").TextStyle!.Foreground!.Value).Color);
        textStyle.Color = "";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Null(Node(workspace, "camera-model").TextStyle?.Foreground);

        // 2. 容器切换为自动对比色时清空普通后代颜色覆写，同时保护 GlyphSeparator 组合容器。
        Select(workspace, "metadata-group");
        workspace.ObjectPanel!.Separator =
            workspace.ObjectPanel.SeparatorOptions.Single(option => option.Value == StudioObjectPanelViewModel.Glyph);
        workspace.ObjectPanel.SeparatorText = "|";
        workspace.TextStyleEditor!.Color    = "#FF9A9A9A";
        await workspace.LiveApplyWork;

        Select(workspace, "lens-model");
        workspace.TextStyleEditor!.Color = "#FFAA3311";
        await workspace.LiveApplyWork;

        Select(workspace, "classic-root");
        workspace.TextStyleEditor!.Color = "#FF112233";
        await workspace.LiveApplyWork;
        workspace.TextStyleEditor.Color = "";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Null(Node(workspace, "lens-model").TextStyle?.Foreground);
        Assert.Equal("#FF9A9A9A",
            Assert.IsType<SolidForeground>(Node(workspace, "metadata-group").TextStyle!.Foreground!.Value).Color);

        // 3. 容器分隔符原有 ContrastReference.Photo 时，仅改粗细保持 Photo 参考；改纯色再留空回退 PlacementBackground。
        Select(workspace, "camera-brand");
        Assert.Equal(string.Empty, workspace.ObjectPanel!.SeparatorColor);
        workspace.ObjectPanel.SeparatorThickness = "4";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var updatedLine = Assert.IsType<LineSeparator>(
            ((StackLayout)((ContainerNode)Node(workspace, "camera-brand")).Layout).Separator);
        Assert.Equal(ContrastReference.Photo,
            Assert.IsType<AutoContrastForeground>(updatedLine.Foreground).Reference);

        workspace.ObjectPanel.SeparatorColor = "#FF334455";
        await workspace.LiveApplyWork;
        workspace.ObjectPanel.SeparatorColor = "";
        await workspace.LiveApplyWork;
        var revertedLine = Assert.IsType<LineSeparator>(
            ((StackLayout)((ContainerNode)Node(workspace, "camera-brand")).Layout).Separator);
        Assert.Equal(ContrastReference.PlacementBackground,
            Assert.IsType<AutoContrastForeground>(revertedLine.Foreground).Reference);
    }

    [Fact]
    public void The_weight_list_follows_the_font_and_a_missing_weight_or_italic_is_never_refused()
    {
        static Parergon.App.Models.Fonts.FontResource Face(string family, int weight, string style = "normal") =>
            new("font." + family + "." + weight + style, family, family, style, weight, family + ".ttf",
                family + ".ttf", true);

        var faces = new[]
        {
            Face("sans", 300), Face("sans", 400), Face("sans", 600), Face("sans", 700), Face("sans", 400, "italic"),
            Face("hand", 400), Face("demi", 400), Face("demi", 600), Face("math", 400),
        };
        var parent = new StudioTextStyleEditorViewModel.Resolved("sans", 400, FontSlant.Normal, ["math"], 16,
            new SolidForeground { Color = "#FF000000" }, TextAlignment.Left, null);
        var text = new TextNode
        {
            NodeId = "t", Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "x" }] }
        };
        string? buffered = null;
        var families = new[] { "sans", "hand", "demi" }.Select(family => new StudioPropertyOption(family, family))
            .ToArray();
        var editor = new StudioTextStyleEditorViewModel(text, parent, null, families, faces,
            (_, value, _) => buffered = value, null,
            new LocalizationService("zh-CN", preferencePath: null));

        // A font with every tier lists all four, by name.
        Assert.Equal(["light", "regular", "semibold", "bold"], editor.WeightOptions.Select(option => option.Value));
        Assert.Equal(["细", "常规", "半粗", "粗"], editor.WeightOptions.Select(option => option.Label));
        Assert.Equal("regular", editor.Weight!.Value);
        editor.Weight = editor.WeightOptions.Single(option => option.Value == "bold");
        Assert.Equal(700, editor.WeightValue);
        Assert.False(editor.IsWeightSynthetic);
        Assert.NotNull(buffered);

        // Only the weight is written: the math fallback, which is only regular, stays and is thickened when drawn.
        var font = editor.BuildCandidate(text).TextStyle!.Font!;
        Assert.Equal(700, font.Weight!.Value);
        Assert.Null(font.FallbackFamilyIds);
        Assert.Null(font.FamilyId);

        // Italic is always available, with or without an italic face for the weight.
        Assert.True(editor.ToggleItalicCommand.CanExecute(null));
        editor.ToggleItalicCommand.Execute(null);
        Assert.True(editor.IsItalic);
        Assert.Contains("倾斜得到", editor.ItalicHint);
        editor.ToggleItalicCommand.Execute(null);
        Assert.Equal("斜体", editor.ItalicHint);

        // A font with only a semibold heavy face shows the bold request as semibold and keeps the request.
        editor.Family = families[2];
        Assert.Equal(["regular", "semibold"], editor.WeightOptions.Select(option => option.Value));
        Assert.Equal("semibold", editor.Weight!.Value);
        Assert.Equal(700, editor.WeightValue);
        Assert.Equal(700, editor.BuildCandidate(text).TextStyle!.Font!.Weight!.Value);

        // A font with no heavy face offers a synthesized bold, marked as such.
        editor.Family = families[1];
        Assert.Equal(["regular", "bold"], editor.WeightOptions.Select(option => option.Value));
        Assert.Equal("粗（合成）", editor.WeightOptions[1].Label);
        Assert.Equal("bold", editor.Weight!.Value);
        Assert.True(editor.IsWeightSynthetic);
        Assert.Contains("加粗得到", editor.WeightHint);
        editor.Weight = editor.WeightOptions[0];
        Assert.Equal(400, editor.WeightValue);
        Assert.False(editor.IsWeightSynthetic);

        // Back on the first font, a light request the others could not show is still a choice.
        editor.Family = families[0];
        editor.Weight = editor.WeightOptions.Single(option => option.Value == "light");
        Assert.Equal(300, editor.WeightValue);
        editor.Family = families[2];
        Assert.Equal("regular", editor.Weight!.Value);
        Assert.Equal(300, editor.WeightValue);
    }

    [Fact]
    public async Task A_container_style_propagates_down_except_font_size_and_skips_glyph_separator_groups()
    {
        using var workspace = Open();

        // 先为 metadata-group 配置字符分隔符与独立颜色，用于验证向下统一时的保护跳过逻辑。
        Select(workspace, "metadata-group");
        workspace.ObjectPanel!.Separator =
            workspace.ObjectPanel.SeparatorOptions.Single(option => option.Value == StudioObjectPanelViewModel.Glyph);
        workspace.ObjectPanel.SeparatorText = "|";
        workspace.TextStyleEditor!.Color    = "#FF9A9A9A";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);

        // 在后代文本节点写入显式字号、颜色、字重和行高。
        Select(workspace, "lens-model");
        var lensStyle = workspace.TextStyleEditor!;
        lensStyle.FontSize   = "20";
        lensStyle.Color      = "#FF993300";
        lensStyle.Weight     = lensStyle.WeightOptions.Single(option => option.Value == "bold");
        lensStyle.LineHeight = "1.5";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);

        // 在根容器修改颜色和斜体：应清除非字符分隔符组后代节点上的对应覆盖，但不清字号、字重与行高，并跳过字符分隔符组。
        Select(workspace, "classic-root");
        var rootStyle = workspace.TextStyleEditor!;
        rootStyle.Color = "#FF0000FF";
        rootStyle.ToggleItalicCommand.Execute(null);
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);

        Select(workspace, "lens-model");
        lensStyle = workspace.TextStyleEditor!;
        Assert.Equal(("#FF0000FF", true, "20", 700, "1.5"),
            (lensStyle.Color, lensStyle.IsItalic, lensStyle.FontSize, lensStyle.WeightValue, lensStyle.LineHeight));
        var lensNodeStyle = Node(workspace, "lens-model").TextStyle!;
        Assert.Null(lensNodeStyle.Foreground);
        Assert.Null(lensNodeStyle.Font?.Slant);
        Assert.Equal(20, lensNodeStyle.FontSize!.Value!.Value);
        Assert.Equal(700, lensNodeStyle.Font!.Weight!.Value);
        Assert.Equal(1.5, lensNodeStyle.LineHeight!.Value!.Multiplier);

        // metadata-group 使用 GlyphSeparator "|"，必须跳过保护其原本配色（#FF9A9A9A）与正体样式。
        var glyphGroupStyle = Node(workspace, "metadata-group").TextStyle!;
        Assert.Equal("#FF9A9A9A", Assert.IsType<SolidForeground>(glyphGroupStyle.Foreground!.Value).Color);
        Assert.Null(glyphGroupStyle.Font);

        // 在容器调整字号同样不影响后代显式字号。
        Select(workspace, "identity-group");
        workspace.TextStyleEditor!.FontSize = "28";
        await workspace.LiveApplyWork;
        Assert.Equal(20, Node(workspace, "lens-model").TextStyle!.FontSize!.Value!.Value);

        // 子节点将字重、行高与颜色改回父容器有效值时，省略显式覆写。
        Select(workspace, "lens-model");
        lensStyle = workspace.TextStyleEditor!;
        lensStyle.Weight     = lensStyle.WeightOptions.Single(option => option.Value == "regular");
        lensStyle.LineHeight = "";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        lensNodeStyle = Node(workspace, "lens-model").TextStyle!;
        Assert.Null(lensNodeStyle.Font);
        Assert.Null(lensNodeStyle.LineHeight);
        Assert.Equal(20, lensNodeStyle.FontSize!.Value!.Value);
    }

    [Fact]
    public void A_colour_field_takes_short_long_and_translucent_values_and_shows_opaque_ones_in_six_digits()
    {
        Assert.False(Parergon.App.Views.Controls.ColorField.TryNormalize("12345", out _) ||
                     Parergon.App.Views.Controls.ColorField.TryNormalize("GGGGGG", out _)
                     || Parergon.App.Views.Controls.ColorField.TryNormalize("", out _));
        Assert.True(Parergon.App.Views.Controls.ColorField.TryNormalize("#0a0", out var shortForm));
        Assert.True(Parergon.App.Views.Controls.ColorField.TryNormalize("111111", out var opaque));
        Assert.True(Parergon.App.Views.Controls.ColorField.TryNormalize("80ff0000", out var translucent));
        Assert.Equal(("#FF00AA00", "#FF111111", "#80FF0000"), (shortForm, opaque, translucent));
        Assert.Equal(("00AA00", "111111", "80FF0000", ""), (Parergon.App.Views.Controls.ColorField.Shorten(shortForm),
            Parergon.App.Views.Controls.ColorField.Shorten(opaque), Parergon.App.Views.Controls.ColorField.Shorten(translucent),
            Parergon.App.Views.Controls.ColorField.Shorten("")));
    }

    [Fact]
    public async Task Arrangement_sets_both_alignments_of_a_stack()
    {
        using var workspace = Open();
        Select(workspace, "metadata-group");
        var editor = workspace.NodeEditor!;
        editor.MainAlign  = editor.MainAlignOptions.Single(option => option.Value == nameof(MainAlignment.End));
        editor.CrossAlign = editor.CrossAlignOptions.Single(option => option.Value == nameof(CrossAlignment.Start));
        await workspace.LiveApplyWork;
        var stack = Assert.IsType<StackLayout>(((ContainerNode)Node(workspace, "metadata-group")).Layout);
        Assert.Equal(MainAlignment.End, stack.MainAlign);
        Assert.Equal(CrossAlignment.Start, stack.CrossAlign);
    }

    [Fact]
    public async Task Arrangement_rows_set_left_right_and_up_down_whatever_the_direction()
    {
        using var workspace = Open();
        Select(workspace, "metadata-group");
        StackLayout Stack() => Assert.IsType<StackLayout>(((ContainerNode)Node(workspace, "metadata-group")).Layout);
        workspace.NodeEditor!.StackDirection = StackDirection.Horizontal;
        workspace.NodeEditor!.AlignHorizontalCommand.Execute("End");
        workspace.NodeEditor!.AlignVerticalCommand.Execute("Stretch");
        // Objects stretch only across the direction, so a row cannot be stretched sideways.
        workspace.NodeEditor!.AlignHorizontalCommand.Execute("Stretch");
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Equal((StackDirection.Horizontal, MainAlignment.End, CrossAlignment.Stretch),
            (Stack().Direction, Stack().MainAlign, Stack().CrossAlign));
        var editor = workspace.NodeEditor!;
        Assert.True(editor.IsAlignRight && editor.IsStretchHeight && editor.CanStretchHeight &&
                    !editor.CanStretchWidth);

        // Turning the stack keeps the objects on the right; a stretched height has no counterpart and becomes the top.
        editor.StackDirection = StackDirection.Vertical;
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Equal((StackDirection.Vertical, MainAlignment.Start, CrossAlignment.End),
            (Stack().Direction, Stack().MainAlign, Stack().CrossAlign));
        editor = workspace.NodeEditor!;
        Assert.True(editor.IsAlignRight && editor.IsAlignTop && editor.CanStretchWidth && !editor.CanStretchHeight);

        editor.AlignVerticalCommand.Execute("Center");
        editor.AlignHorizontalCommand.Execute("Stretch");
        await workspace.LiveApplyWork;
        Assert.Equal((MainAlignment.Center, CrossAlignment.Stretch), (Stack().MainAlign, Stack().CrossAlign));

        // 主轴设为两端分布后，切换方向时不会生成非法的交叉对齐，且方向按钮保持可切换回常规对齐。
        editor.AlignVerticalCommand.Execute("SpaceBetween");
        await workspace.LiveApplyWork;
        Assert.Equal(MainAlignment.SpaceBetween, Stack().MainAlign);
        Assert.True(editor.IsVerticalSpaceBetween && !editor.IsAlignTop && editor.CanAlignVertical);

        editor.StackDirection = StackDirection.Horizontal;
        await workspace.LiveApplyWork;
        Assert.Equal((StackDirection.Horizontal, CrossAlignment.Start), (Stack().Direction, Stack().CrossAlign));
    }

    [Fact]
    public async Task Text_content_is_edited_as_ordered_chips_of_fields_and_typed_text()
    {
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
        foreach (var chip in workspace.ContentEditor.TextChips.ToArray())
        {
            workspace.ContentEditor.RemoveChip(chip);
        }

        await workspace.LiveApplyWork;
        Assert.True(workspace.HasError);
        Assert.Equal(5, ((TextNode)Node(workspace, "exposure")).Content.Segments.Length);

        // Other kinds of object have no content editor.
        Select(workspace, "camera-logo");
        Assert.Null(workspace.ContentEditor);
    }

    [Fact]
    public async Task A_container_panel_sets_separator_and_toggles_optional_box_style()
    {
        using var workspace = Open();
        Select(workspace, "camera-brand");
        var panel = workspace.ObjectPanel!;
        Assert.True(panel.IsContainer && panel.IsStack && !panel.IsInfoBarRoot && panel.CanShowBoxStyle);
        Assert.False(panel.IsBoxStyleExpanded);
        Assert.False(workspace.HasTextStyle);
        Assert.True(panel.CanShowSeparator);
        Assert.False(panel.CanUseGlyphSeparator);
        Assert.Equal("其中的对象成为卡片的各行，共用它的排列方式。", workspace.CardSwitchHint);
        Assert.Equal((StudioObjectPanelViewModel.Line, "1"), (panel.Separator!.Value, panel.SeparatorThickness));

        // 仅点击 [+] 展开底框样式不产生脏草稿；点击 [−] 无改动时不提交修改。
        panel.AddBoxStyleCommand.Execute(null);
        Assert.True(panel.IsBoxStyleExpanded);
        Assert.False(panel.HasChanges);
        Assert.False(workspace.HasUnsavedChanges);

        panel.SetSeparatorLineCommand.Execute(null);
        panel.SeparatorThickness = "2";
        panel.SeparatorLineLength = "55";
        panel.PaddingX = "8";
        panel.PaddingY = "4";
        panel.Background = panel.BackgroundOptions.Single(option => option.Value == StudioObjectPanelViewModel.Solid);
        panel.BackgroundColor = "#202020";
        panel.BorderWidth = "1.5";
        panel.Radius = "6";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var brand = (ContainerNode)Node(workspace, "camera-brand");
        var line  = Assert.IsType<LineSeparator>(Assert.IsType<StackLayout>(brand.Layout).Separator);
        Assert.Equal(2, line.Width);
        var lineLen = Assert.IsType<RelativeLength>(line.Length);
        Assert.Equal((0.55, LengthReference.ParentHeight), (lineLen.Ratio, lineLen.Reference));
        Assert.Equal(new Insets { Left = 8, Right = 8, Top = 4, Bottom = 4 }, brand.Padding);
        Assert.Equal("#FF202020", Assert.IsType<SolidBackground>(brand.Background).Color);
        Assert.Equal(1.5, brand.Border!.Width);
        Assert.Equal(ContrastReference.PlacementBackground,
            Assert.IsType<AutoContrastForeground>(brand.Border.Foreground).Reference);
        Assert.Equal(6d, brand.Radius);

        workspace.ObjectPanel!.BorderColor = "#112233";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        brand = (ContainerNode)Node(workspace, "camera-brand");
        Assert.Equal("#FF112233", Assert.IsType<SolidForeground>(brand.Border!.Foreground).Color);

        // 点击 [−] 一次性清除全部底框样式并自动收起。
        workspace.ObjectPanel!.RemoveBoxStyleCommand.Execute(null);
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        brand = (ContainerNode)Node(workspace, "camera-brand");
        Assert.Null(brand.Background);
        Assert.Null(brand.Border);
        Assert.Equal(0d, brand.Radius);
        Assert.Equal(new Insets(), brand.Padding);
        Assert.False(workspace.ObjectPanel!.IsBoxStyleExpanded);

        // 首次加边框且 Padding 为全 0 时自动补默认呼吸内边距 (8, 4)，修改宽度或已有非零 Padding 时不覆盖。
        workspace.ObjectPanel.AddBoxStyleCommand.Execute(null);
        workspace.ObjectPanel.BorderWidth = "2";
        Assert.Equal(("8", "4"), (workspace.ObjectPanel.PaddingX, workspace.ObjectPanel.PaddingY));
        await workspace.LiveApplyWork;
        Assert.Equal(new Insets { Left = 8, Right = 8, Top = 4, Bottom = 4 },
            ((ContainerNode)Node(workspace, "camera-brand")).Padding);

        workspace.ObjectPanel.PaddingX    = "12";
        workspace.ObjectPanel.BorderWidth = "3";
        Assert.Equal(("12", "4"), (workspace.ObjectPanel.PaddingX, workspace.ObjectPanel.PaddingY));
        workspace.ObjectPanel.RemoveBoxStyleCommand.Execute(null);
        await workspace.LiveApplyWork;

        // 切换到叉号与圆点分隔符并验证百分比比例、自动对比色。
        workspace.ObjectPanel!.SetSeparatorCrossCommand.Execute(null);
        Assert.Equal("32", workspace.ObjectPanel.SeparatorScale);
        workspace.ObjectPanel.SeparatorScale = "42";
        workspace.ObjectPanel.SeparatorColor = "";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        brand = (ContainerNode)Node(workspace, "camera-brand");
        var cross = Assert.IsType<CrossSeparator>(Assert.IsType<StackLayout>(brand.Layout).Separator);
        Assert.Equal(0.42, cross.Scale);
        Assert.IsType<AutoContrastForeground>(cross.Foreground);

        workspace.ObjectPanel!.SetSeparatorDotCommand.Execute(null);
        Assert.Equal("12", workspace.ObjectPanel.SeparatorScale);
        workspace.ObjectPanel.SeparatorScale = "20";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        brand = (ContainerNode)Node(workspace, "camera-brand");
        var dot = Assert.IsType<DotSeparator>(Assert.IsType<StackLayout>(brand.Layout).Separator);
        Assert.Equal(0.2, dot.Scale);

        workspace.ObjectPanel!.SetSeparatorNoneCommand.Execute(null);
        await workspace.LiveApplyWork;
        brand = (ContainerNode)Node(workspace, "camera-brand");
        Assert.Null(((StackLayout)brand.Layout).Separator);

        // 含文字容器保留字符分隔符并在留空字符时报错。
        Select(workspace, "metadata-group");
        var textPanel = workspace.ObjectPanel!;
        Assert.True(workspace.HasTextStyle);
        Assert.True(textPanel.CanUseGlyphSeparator);
        Assert.Equal("其中的对象成为卡片的各行，共用它的字体和颜色。", workspace.CardSwitchHint);
        textPanel.SetSeparatorGlyphCommand.Execute(null);
        textPanel.SeparatorText = " ";
        await workspace.LiveApplyWork;
        Assert.True(workspace.HasError);
    }

    [Fact]
    public void The_card_switch_marks_and_unmarks_a_container_as_one_gallery_card()
    {
        using var workspace = Open();
        Select(workspace, "camera-brand");
        Assert.True(workspace.CanToggleCard);
        Assert.False(workspace.IsSelectedCard);
        workspace.IsSelectedCard = true;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.True(((ContainerNode)Node(workspace, "camera-brand")).AsCard);
        Assert.True(workspace.IsSelectedCard);

        workspace.IsSelectedCard = false;
        Assert.False(((ContainerNode)Node(workspace, "camera-brand")).AsCard);

        // An object inside a card, the root and a text cannot be a card themselves.
        Select(workspace, "camera-model");
        Assert.False(workspace.CanToggleCard);
        Select(workspace, "classic-root");
        Assert.False(workspace.CanToggleCard);
    }

    [Fact]
    public void An_info_bar_root_is_transparent_and_shows_its_size_from_the_whole_layout()
    {
        using var workspace = Open();
        Select(workspace, "classic-root");
        var panel = workspace.ObjectPanel!;
        Assert.True(panel.IsInfoBarRoot && !panel.CanShowBoxStyle);
        Assert.Equal("厚度：随内容，最小 92，最大 180 · 留白 左右 24、上下 16", workspace.InfoBarSizeSummary);

        // The size is changed in the whole layout, beside the frame.
        workspace.EditInWholeLayoutCommand.Execute(null);
        Assert.True(workspace.IsCanvasSelected);
        Assert.Equal(FrameSide.Bottom, workspace.LayoutPanel!.SelectedSide);
        Assert.True(workspace.LayoutPanel.IsInfoBar);
    }

    [Fact]
    public async Task A_logo_panel_sets_its_source_size_tint_and_opacity()
    {
        using var workspace = Open();
        Select(workspace, "camera-logo");
        var panel = workspace.ObjectPanel!;
        Assert.True(panel.IsLogo && !panel.CanShowBoxStyle);
        Assert.False(workspace.HasTextStyle);
        Assert.Equal("Logo · Logo", workspace.InspectorTitle);
        Assert.Equal(("auto", "52", "100"), (panel.Source!.Value, panel.LogoSize, panel.Opacity));

        panel.Source    = panel.SourceOptions.Single(option => option.Value == "none");
        panel.LogoSize  = "64";
        panel.Tint      = panel.TintOptions.Single(option => option.Value == "solid");
        panel.TintColor = "#336699";
        panel.Opacity   = "50";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var logo = (LogoNode)Node(workspace, "camera-logo");
        Assert.IsType<NoLogoSource>(logo.Source);
        Assert.IsType<ContentAxisSize>(logo.Size!.Width);
        Assert.Equal(64, ((AbsoluteLength)((FixedAxisSize)logo.Size.Height).Value).Value);
        Assert.Equal("#FF336699", Assert.IsType<SolidGraphicTint>(logo.Tint).Color);
        Assert.Equal(0.5, logo.Opacity);
        // The same panel follows the published object, so the control being typed in keeps focus.
        Assert.Same(panel, workspace.ObjectPanel);

        // Out-of-range Logo sizes clamp into [16, 240] instead of failing.
        panel.LogoSize = "500";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Equal("240", panel.LogoSize);
        Assert.Equal(240,
            ((AbsoluteLength)((FixedAxisSize)((LogoNode)Node(workspace, "camera-logo")).Size!.Height).Value).Value);

        panel.LogoSize = "4";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Equal("16", panel.LogoSize);
        Assert.Equal(16,
            ((AbsoluteLength)((FixedAxisSize)((LogoNode)Node(workspace, "camera-logo")).Size!.Height).Value).Value);

        // Switching to Auto clears explicit Size so the template stores automatic sizing.
        panel.LogoSize = "auto";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Equal("auto", panel.LogoSize);
        Assert.True(LogoSizePolicy.IsAutomatic(((LogoNode)Node(workspace, "camera-logo")).Size));

        // Newly added Logos start on Auto.
        workspace.AddLogoCommand.Execute(null);
        var addedId    = workspace.SelectedNode!.NodeId;
        var addedPanel = workspace.ObjectPanel!;
        Assert.Equal("auto", addedPanel.LogoSize);
        Assert.True(LogoSizePolicy.IsAutomatic(((LogoNode)Node(workspace, addedId)).Size));

        Select(workspace, "camera-logo");
        workspace.ObjectPanel!.Opacity = "140";
        await workspace.LiveApplyWork;
        Assert.True(workspace.HasError);
        Assert.Equal(0.5, ((LogoNode)Node(workspace, "camera-logo")).Opacity);
    }

    [Fact]
    public async Task A_logo_panel_roundtrips_auto_preference_and_fallback()
    {
        using var workspace = Open();
        Select(workspace, "camera-logo");
        var panel = workspace.ObjectPanel!;

        Assert.True(panel.IsAutoLogoSource);
        panel.AutoPrefer   = panel.AutoPreferOptions.Single(option => option.Value == "wordmark");
        panel.AutoFallback = panel.AutoFallbackOptions.Single(option => option.Value == "text");
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);

        var updated = Assert.IsType<AutoLogoSource>(((LogoNode)Node(workspace, "camera-logo")).Source);
        Assert.Equal(LogoPreference.Wordmark, updated.Prefer);
        Assert.Equal(AutoLogoFallback.Text, updated.Fallback);

        // 切换为 none 后隐藏自动偏好控件并写入 NoLogoSource；再切回 auto 后恢复默认配置并可继续编辑
        panel.Source = panel.SourceOptions.Single(option => option.Value == "none");
        Assert.False(panel.IsAutoLogoSource);
        await workspace.LiveApplyWork;
        Assert.IsType<NoLogoSource>(((LogoNode)Node(workspace, "camera-logo")).Source);

        panel.Source = panel.SourceOptions.Single(option => option.Value == "auto");
        Assert.True(panel.IsAutoLogoSource);
        await workspace.LiveApplyWork;
        var restored = Assert.IsType<AutoLogoSource>(((LogoNode)Node(workspace, "camera-logo")).Source);
        Assert.Equal(LogoPreference.Symbol, restored.Prefer);
        Assert.Equal(AutoLogoFallback.OtherKind, restored.Fallback);
    }

    [Fact]
    public async Task Flipping_stack_direction_keeps_line_separator_cross_axis_reference_consistent()
    {
        using var workspace = Open();
        Select(workspace, "camera-brand");
        workspace.NodeEditor!.StackDirection = StackDirection.Vertical;
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var verticalBrand = (ContainerNode)Node(workspace, "camera-brand");
        var verticalLine  = Assert.IsType<LineSeparator>(Assert.IsType<StackLayout>(verticalBrand.Layout).Separator);
        Assert.Equal(LengthReference.ParentWidth, Assert.IsType<RelativeLength>(verticalLine.Length).Reference);

        workspace.NodeEditor!.StackDirection = StackDirection.Horizontal;
        await workspace.LiveApplyWork;
        var horizontalBrand = (ContainerNode)Node(workspace, "camera-brand");
        var horizontalLine =
            Assert.IsType<LineSeparator>(Assert.IsType<StackLayout>(horizontalBrand.Layout).Separator);
        Assert.Equal(LengthReference.ParentHeight, Assert.IsType<RelativeLength>(horizontalLine.Length).Reference);
    }

    [Fact]
    public async Task A_text_panel_adds_and_removes_its_label_with_automatic_short_code_support()
    {
        using var workspace = Open();
        Select(workspace, "camera-model");
        var panel = workspace.ObjectPanel!;
        Assert.True(panel.IsText && !panel.HasLabel && panel.IsLabelNone);

        // 切到带框且留空时即进入自动短码模式（text == ""），直接生效且无校验错误。
        panel.SetLabelOutlineCommand.Execute(null);
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var autoLabel = ((TextNode)Node(workspace, "camera-model")).Label!;
        Assert.Equal(("", TextLabelBox.Outline), (autoLabel.Text, autoLabel.Box));

        workspace.ObjectPanel!.LabelText = "CAM";
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var explicitLabel = ((TextNode)Node(workspace, "camera-model")).Label!;
        Assert.Equal(("CAM", TextLabelBox.Outline), (explicitLabel.Text, explicitLabel.Box));

        workspace.ObjectPanel!.SetLabelNoneCommand.Execute(null);
        await workspace.LiveApplyWork;
        Assert.Null(((TextNode)Node(workspace, "camera-model")).Label);
    }

    [Fact]
    public void Existing_node_size_overflow_and_empty_behavior_remain_untouched_by_panel_edits()
    {
        var relative = new NodeSize
        {
            Width = new ContentAxisSize { Min = new RelativeLength(0.1, LengthReference.PhotoWidth) }
        };
        var node = new ContainerNode
        {
            NodeId        = "box",
            Layout        = new StackLayout { Direction = StackDirection.Horizontal },
            Size          = relative,
            Overflow      = OverflowMode.Visible,
            EmptyBehavior = EmptyBehavior.Keep,
            Padding       = new Insets { Left = 4, Right = 8, Top = 2, Bottom = 2 },
        };
        var panel = new StudioObjectPanelViewModel(node, [], (_, _, _) =>
        {
        }, null, new LocalizationService("zh-CN", preferencePath: null));
        Assert.True(panel.IsPaddingCustom && panel.HasActiveBoxStyle);

        panel.Background      = panel.BackgroundOptions.Single(option => option.Value == StudioObjectPanelViewModel.Solid);
        panel.BackgroundColor = "#FF222222";
        var changed = (ContainerNode)panel.BuildCandidate(node);
        Assert.Equal(relative, changed.Size);
        Assert.Equal(OverflowMode.Visible, changed.Overflow);
        Assert.Equal(EmptyBehavior.Keep, changed.EmptyBehavior);
        Assert.Equal(node.Padding, changed.Padding);
        Assert.Equal("#FF222222", Assert.IsType<SolidBackground>(changed.Background).Color);

        // 点击移除底框样式可清除包括非对称内边距在内的全部底框属性，同时仍不改动 Size/Overflow/EmptyBehavior。
        panel.RemoveBoxStyleCommand.Execute(null);
        var cleared = (ContainerNode)panel.BuildCandidate(node);
        Assert.False(panel.IsPaddingCustom);
        Assert.Equal(new Insets(), cleared.Padding);
        Assert.Null(cleared.Background);
        Assert.Equal(relative, cleared.Size);
        Assert.Equal(OverflowMode.Visible, cleared.Overflow);
        Assert.Equal(EmptyBehavior.Keep, cleared.EmptyBehavior);
    }

    [Fact]
    public void Selecting_whole_layout_while_a_node_has_pending_input_still_opens_the_layout_panel()
    {
        using var workspace = Open();
        workspace.LiveApplyDelay = TimeSpan.FromSeconds(5);

        Select(workspace, "camera-brand");
        var containerPanel = workspace.ObjectPanel!;
        containerPanel.Background =
            containerPanel.BackgroundOptions.Single(option => option.Value == StudioObjectPanelViewModel.Solid);
        containerPanel.BackgroundColor = "#202020";
        Assert.True(workspace.HasPendingInputs);

        workspace.SelectCanvasCommand.Execute(null);
        Assert.True(workspace.IsCanvasSelected);
        Assert.Null(workspace.SelectedNode);
        Assert.NotNull(workspace.LayoutPanel);
        Assert.False(workspace.HasPendingInputs);
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Equal("#FF202020",
            Assert.IsType<SolidBackground>(((ContainerNode)Node(workspace, "camera-brand")).Background).Color);

        Select(workspace, "classic-root");
        workspace.NodeEditor!.DisplayName = "Footer bar";
        Assert.True(workspace.HasPendingInputs);

        workspace.EditInWholeLayoutCommand.Execute(null);
        Assert.True(workspace.IsCanvasSelected);
        Assert.Null(workspace.SelectedNode);
        Assert.NotNull(workspace.LayoutPanel);
        Assert.Equal(FrameSide.Bottom, workspace.LayoutPanel!.SelectedSide);
        Assert.False(workspace.HasPendingInputs);
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.Equal("Footer bar", Node(workspace, "classic-root").DisplayName);
    }

    [Fact]
    public void Text_style_is_hidden_on_text_free_containers_and_appears_dynamically_with_text()
    {
        using var workspace = Open();

        // 纯 Logo 容器及空容器不显示文字样式，有文字的信息栏根才显示。
        Select(workspace, "camera-brand");
        Assert.False(workspace.HasTextStyle);
        Select(workspace, "classic-root");
        Assert.True(workspace.HasTextStyle);

        // 新建叠加信息栏默认带 1 个文字节点：初始显示文字样式；删除默认文字节点后无文字信息栏根隐藏文字样式；加回文字后恢复显示。
        workspace.SelectCanvasCommand.Execute(null);
        workspace.LayoutPanel!.AddOverlayCommand.Execute(null);
        var overlayRoot = workspace.RootNodes.Last();
        workspace.SelectedNode = overlayRoot;
        Assert.True(workspace.ObjectPanel!.IsInfoBarRoot);
        Assert.True(workspace.HasTextStyle);

        var defaultTextId = overlayRoot.Children[0].NodeId;
        Select(workspace, defaultTextId);
        workspace.RemoveNodeCommand.Execute(null);
        Select(workspace, overlayRoot.NodeId);
        Assert.False(workspace.HasTextStyle);

        workspace.AddTextCommand.Execute(null);
        var addedTextId = workspace.SelectedNode!.NodeId;
        Select(workspace, overlayRoot.NodeId);
        Assert.True(workspace.HasTextStyle);

        Select(workspace, addedTextId);
        workspace.RemoveNodeCommand.Execute(null);
        Select(workspace, overlayRoot.NodeId);
        Assert.False(workspace.HasTextStyle);
    }

    [Fact]
    public async Task Separator_section_hides_until_two_children_or_existing_separator()
    {
        using var workspace = Open();
        Select(workspace, "classic-root");
        workspace.AddContainerCommand.Execute(null);
        var containerId = workspace.SelectedNode!.NodeId;
        Assert.False(workspace.ObjectPanel!.CanShowSeparator);

        // 仅 1 个子项且无分隔符时保持隐藏。
        workspace.AddLogoCommand.Execute(null);
        var firstLogoId = workspace.SelectedNode!.NodeId;
        Select(workspace, containerId);
        Assert.False(workspace.ObjectPanel!.CanShowSeparator);

        // 选中第 1 个子项后继续添加，使第 2 个 Logo 插入同一容器内部；纯无文字容器禁止字符分隔符（仅 4 列）。
        Select(workspace, firstLogoId);
        workspace.AddLogoCommand.Execute(null);
        Select(workspace, containerId);
        Assert.True(workspace.ObjectPanel!.CanShowSeparator);
        Assert.False(workspace.ObjectPanel.CanUseGlyphSeparator);
        Assert.Equal(4, workspace.ObjectPanel.SeparatorModeColumns);

        // 已设定分隔符后即使删至仅剩 1 个子项仍保持可见；改回“无”后重新隐藏。
        workspace.ObjectPanel.SetSeparatorDotCommand.Execute(null);
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);

        Select(workspace, firstLogoId);
        workspace.RemoveNodeCommand.Execute(null);
        Select(workspace, containerId);
        Assert.True(workspace.ObjectPanel!.CanShowSeparator);

        workspace.ObjectPanel.SetSeparatorNoneCommand.Execute(null);
        await workspace.LiveApplyWork;
        Assert.False(workspace.ObjectPanel!.CanShowSeparator);
    }

    private static StudioWorkspaceViewModel Open() => Open(Classic());

    private static StudioWorkspaceViewModel Open(TemplateLibraryDocument initial)
    {
        var repository = new ControlledStudioRepository(initial);
        var workspace = new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
            new StudioDraftFactory(Serializer, new ApplicationConfigurationService(null, null)),
            new StudioStructureEditor(Serializer),
            Serializer, new LocalizationService("zh-CN", preferencePath: null))
        {
            LiveApplyDelay = TimeSpan.FromMilliseconds(1)
        };
        workspace.OpenDraft(StudioDraft.FromLibrary(initial));
        return workspace;
    }

    private static IEnumerable<DesignNode> AllNodes(DesignNode node) => node is ContainerNode container
        ? new[] { node }.Concat(container.Children.SelectMany(slot => AllNodes(slot.Node)))
        : [node];

    private static DesignNode ReplaceNode(DesignNode root, DesignNode replacement)
    {
        if (root.NodeId == replacement.NodeId)
        {
            return replacement;
        }

        if (root is not ContainerNode container)
        {
            return root;
        }

        return container with
        {
            Children = [.. container.Children.Select(slot => slot with { Node = ReplaceNode(slot.Node, replacement) })]
        };
    }

    private static async Task WithFieldMenuAsync(GalleryFieldEditorViewModel editor, Action<Border> check)
    {
        var view   = new GalleryFieldEditorView { DataContext = editor };
        var flyout = Assert.IsType<Flyout>(view.FindControl<Button>("GalleryTextChipAdd")!.Flyout);
        var panel  = Assert.IsType<Border>(flyout.Content);
        // Host the actual flyout content without opening a native popup for this binding and render test.
        flyout.Content = null;
        var window = new Window { Content = panel, DataContext = editor };
        try
        {
            window.Measure(new Size(420, 900));
            window.Arrange(new Rect(0, 0, 420, 900));
            window.UpdateLayout();
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
            }, DispatcherPriority.Background);
            check(panel);
        }
        finally
        {
            window.Content   = null;
            flyout.Content   = panel;
            view.DataContext = null;
            window.Close();
        }
    }

    private static TemplateLibraryDocument Classic()
    {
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

    private static DesignNode Node(StudioWorkspaceViewModel workspace, string id) =>
        All(workspace.RootNodes).Single(node => node.NodeId == id).Node;

    private static IEnumerable<StudioPropertyEditorViewModel> Descendants(StudioPropertyEditorViewModel editor) =>
        new[] { editor }.Concat(editor.Children.SelectMany(Descendants));
}
