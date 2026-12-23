using System.Text.Json;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.Views.Controls;
using Parergon.App.Views.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryCompositeCardTests
{
    private readonly TemplateDocumentSerializer _serializer = new();

    [Fact]
    public void Card_marker_is_written_only_when_set_and_cannot_nest()
    {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        Assert.DoesNotContain("\"asCard\"", _serializer.SerializeSnapshot(_serializer.CreateSnapshot(source)));

        var root   = (ContainerNode)source.InfoBars[0].Root;
        var marked = WithRoot(source, root with { AsCard = true });
        var json   = _serializer.SerializeSnapshot(_serializer.CreateSnapshot(marked));
        Assert.Contains("\"asCard\": true", json);
        Assert.True(((ContainerNode)_serializer.DeserializeSnapshot(json).Definition.InfoBars[0].Root).AsCard);

        var inner = new ContainerNode
        {
            NodeId   = "inner-card",
            AsCard   = true,
            Layout   = new StackLayout { Direction = StackDirection.Vertical },
            Children = root.Children,
        };
        var nested = WithRoot(source, root with { AsCard = true, Children = [new ChildSlot { Node = inner }] });
        var error  = Assert.Throws<JsonException>(() => _serializer.CreateSnapshot(nested));
        Assert.Contains("asCard", error.Message);
        // The same inner card under an unmarked root is fine.
        _serializer.CreateSnapshot(WithRoot(source, root with { Children = [new ChildSlot { Node = inner }] }));
    }

    [Fact]
    public Task Classic_rows_share_one_card_with_shared_style_arrangement_and_a_split_view() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 900);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            gallery.SelectedInspectorTabIndex = 0;
            gallery.SelectTemplateForPreview(gallery.LibraryEntries.Single(entry =>
                entry.TemplateId == "builtin.classic-camera"));
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            // The model rows, the Logo, then the settings rows as one card each.
            Assert.Equal(["型号", "Logo", "拍摄参数"], gallery.ObjectCards.Select(card => card.Name));
            var model = gallery.ObjectCards.Single(card => card.Name == "型号");
            Assert.True(model.IsComposite);
            Assert.Equal(["镜头型号", "相机型号"], model.Rows.Select(row => row.Name));
            Assert.All(model.Rows, row => Assert.Same(model, row.Parent));
            Assert.Equal(model.Rows, model.MergedRows);
            Assert.Empty(model.SplitRows);
            // Merged, each row shows its text labelled with the row's name.
            Assert.Equal(["镜头型号", "相机型号"], model.MergedRows.Select(row => row.RowEditor!.Label));
            Assert.Equal(["text.font.familyId", "text.font.slant", "text.font.weight", "text.foreground"],
                model.TypographyFields.Select(field => field.Field.Rule.Property).Order(StringComparer.Ordinal));
            var arrangement = Assert.Single(model.TrailingBlocks);
            Assert.Equal(GalleryEditorBlockKind.Arrangement, arrangement.Kind);
            Assert.Equal("排列", arrangement.Title);
            Assert.Equal(["stack.direction", "stack.crossAlign", "stack.gap"],
                arrangement.Fields.Select(field => field.Field.Rule.Property));
            var direction = arrangement.Fields[0];
            var cross     = arrangement.Fields[1];
            Assert.Equal(["分行", "同一行"], direction.ChoiceOptions.Select(option => option.Label));
            Assert.Equal("Vertical", direction.ChoiceOptions.Single(option => option.IsSelected).Value);
            Assert.Equal(["靠左", "居中", "靠右"], cross.ChoiceOptions.Select(option => option.Label));
            Assert.Contains("/", model.Summary);

            model.IsExpanded = true;
            fixture.Arrange();
            var view = fixture.Window.GetVisualDescendants().OfType<GalleryObjectCardView>()
                .Single(item => ReferenceEquals(item.DataContext, model));
            Assert.Equal(2,
                view.GetVisualDescendants().OfType<GalleryFieldEditorView>().Count(editor =>
                    editor.DataContext is GalleryFieldEditorViewModel { IsTextContent: true }));
            fixture.Capture("cards-composite-merged");

            // Neither row declares a color of its own, so the shared color reaches both.
            model.ForegroundColor = "#FF2255AA";
            Assert.Equal(["#FF2255AA", "#FF2255AA"], model.Rows.Select(row => row.ForegroundColor));
            // 复合卡片同样支持将共享前景色切为自动对比色并广播给所有未覆盖的子行。
            model.ForegroundColor = "";
            Assert.Equal(["", ""], model.Rows.Select(row => row.ForegroundColor));
            var sharedForeground = Assert.IsType<AutoContrastForeground>(
                Assert.IsType<GalleryValue<ForegroundSpec>>(model.ForegroundField!.Capture().Value).Value);
            Assert.Equal(ContrastReference.PlacementBackground, sharedForeground.Reference);
            // One line: the cross axis now runs top to bottom.
            direction.SelectChoice(direction.ChoiceOptions.Single(option => option.Value == "Horizontal"));
            Assert.Equal(["靠上", "居中", "靠下"], cross.ChoiceOptions.Select(option => option.Label));
            await gallery.AutoEditWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            model = gallery.ObjectCards.Single(card => card.Name == "型号");
            Assert.True(model.IsModified);
            Assert.DoesNotContain(model.Rows, row => row.IsModified);
            Assert.Equal("Horizontal", model.TrailingBlocks.Single().Fields[0].ChoiceValue);

            // Split: each row is its own card, one open at a time; the mode survives a rebuild.
            model.IsSplit = true;
            Assert.Empty(model.MergedRows);
            Assert.Equal(model.Rows, model.SplitRows);
            Assert.Equal(["文字", "文字"], model.Rows.Select(row => row.ContentField!.Label));
            model.Rows[0].IsExpanded = true;
            model.Rows[1].IsExpanded = true;
            Assert.False(model.Rows[0].IsExpanded);
            model.IsExpanded = true;
            fixture.Arrange();
            view = fixture.Window.GetVisualDescendants().OfType<GalleryObjectCardView>()
                .Single(item => ReferenceEquals(item.DataContext, model));
            Assert.Equal(2,
                view.GetVisualDescendants().OfType<GalleryObjectCardView>().Count(item =>
                    item.DataContext is GalleryObjectCardViewModel { IsRow: true }));
            fixture.Capture("cards-composite-split");

            model.Rows[1].ContentField!.ToggleChipField(Parergon.App.Models.Images.MetadataFieldNames.LensMake);
            await gallery.AutoEditWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            // 新增镜头厂商后含厂商字段，标题随实时内容从「型号」自动升格为「器材」。
            model = gallery.ObjectCards.Single(card => card.Name == "器材");
            Assert.True(model.IsSplit);
            Assert.True(model.Rows[1].IsExpanded);
            Assert.True(model.Rows[1].IsModified);

            // Resetting the card resets its own fields and every row.
            await model.ResetObjectCommand.ExecuteAsync(null);
            await gallery.AutoEditWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            model = gallery.ObjectCards.Single(card => card.Name == "型号");
            Assert.False(model.IsModified);
        });

    [Fact]
    public Task A_composite_card_scales_the_size_of_every_row_together_and_keeps_their_proportions() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 900);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            gallery.SelectedInspectorTabIndex = 0;
            gallery.SelectTemplateForPreview(gallery.LibraryEntries.Single(entry =>
                entry.TemplateId == "builtin.classic-camera"));
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            GalleryObjectCardViewModel Model() => gallery.ObjectCards.Single(card => card.Name == "型号");
            string[] Sizes() => [.. Model().Rows.Select(row => row.FontSizeText)];

            // The card has no size of its own: it shows the first row's and can change every row's.
            var model = Model();
            Assert.Null(model.FontSizeField);
            Assert.True(model.SharesFontSize && model.HasFontSizeControl && model.CanEditFontSize);
            Assert.Equal(model.Rows[0].FontSizeText, model.FontSizeText);
            Assert.Contains("按比例", model.FontSizeHint);
            Assert.False(model.Rows[0].SharesFontSize);
            Assert.DoesNotContain("按比例", model.Rows[0].FontSizeHint);
            var template = Sizes();

            // Give the rows different sizes, each on its own, as the split view does.
            model.Rows[0].FontSizeText = "12";
            model.Rows[1].FontSizeText = "8";
            Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
            Assert.Equal(["12", "8"], Sizes());
            Assert.Equal("12", Model().FontSizeText);

            // The shared size takes the typed value for the first row and the same ratio for the other.
            var instance = gallery.Session.SelectedImage!.WatermarkInstance!;
            var revision = instance.EditRevision;
            Model().FontSizeText = "18";
            Assert.Equal(["18", "12"], Sizes());
            Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
            Assert.Equal(["18", "12"], Sizes());
            Assert.Equal("18", Model().FontSizeText);
            Assert.Contains("18 du", Model().Summary);
            // Both rows change in one edit, so one undo takes both back.
            Assert.Equal(revision + 1, gallery.Session.SelectedImage!.WatermarkInstance!.EditRevision);
            gallery.UndoCommand.Execute(null);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Assert.Equal(["12", "8"], Sizes());

            // A decimal is rounded to a whole du before the rows are scaled.
            Model().FontSizeText = "23.6";
            Assert.Equal(["24", "16"], Sizes());
            // At a limit the ratio stops, so the rows keep their proportions: 24 : 16 cannot pass 999 : 666,
            // nor go under 1.5 : 1, which whole du show as 2 : 1.
            Model().FontSizeText = "5000";
            Assert.Equal(["999", "666"], Sizes());
            Model().FontSizeText = "0.2";
            Assert.Equal(["2", "1"], Sizes());
            Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);

            // The control is the same editor a single text uses, in the same place.
            model            = Model();
            model.IsExpanded = true;
            fixture.Arrange();
            var view = fixture.Window.GetVisualDescendants().OfType<GalleryObjectCardView>()
                .Single(item => ReferenceEquals(item.DataContext, model));
            var size   = view.FindControl<FontSizeEditor>("GalleryCompactFontSize")!;
            var weight = view.FindControl<ComboBox>("GalleryWeightSelector")!;
            Assert.True(size.IsVisible && size.IsEnabled && weight.IsVisible);
            Assert.Equal("2", size.Text);
            Assert.Equal(FontSizeUnit.Du, size.Unit);
            Assert.Equal(weight.Bounds.Width, size.Bounds.Width, 1);
            // The shared style has the same rows as a single text without the alignment row.
            Assert.False(view.FindControl<Control>("GalleryTypographyAlignRow")!.IsVisible);
            Assert.True(view.FindControl<Control>("GalleryFontStyleTrack")!.IsVisible);
            fixture.Capture("cards-composite-size");

            // Resetting the shared size hands every row's size back to the template.
            await model.ResetFontSizeCommand.ExecuteAsync(null);
            Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Assert.Equal(template, Sizes());
            Assert.DoesNotContain(Model().Rows, row => row.FontSizeField!.ShowReset);
        });

    [Fact]
    public Task Overlay_exposure_lines_form_one_settings_card() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 900);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            gallery.SelectedInspectorTabIndex = 0;
            gallery.SelectTemplateForPreview(gallery.LibraryEntries.Single(entry =>
                entry.TemplateId == "builtin.overlay-frame"));
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            Assert.Equal(["相机型号", "拍摄参数"], gallery.ObjectCards.Select(card => card.Name));
            var group = Assert.Single(gallery.ObjectCardGroups);
            Assert.Equal("照片内", group.Title);
            Assert.True(group.HasPlacementAnchor);
            Assert.True(group.ShowHeader);
            Assert.Equal("右下", group.PlacementAnchorField!.SelectedAnchorLabel);
            var settings = gallery.ObjectCards[1];
            Assert.Equal(["焦距", "光圈", "快门速度", "ISO"], settings.Rows.Select(row => row.Name));
            // Right-aligned rows, as before the lines moved into the card container.
            var cross = settings.TrailingBlocks.Single().Fields
                .Single(field => field.Field.Rule.Property == "stack.crossAlign");
            Assert.Equal("End", cross.ChoiceOptions.Single(option => option.IsSelected).Value);
            settings.IsExpanded = true;
            fixture.Arrange();
            fixture.Capture("cards-composite-overlay");
        });

    [Fact]
    public void A_logo_container_marked_as_card_shows_arrangement_without_typography_in_gallery()
    {
        var templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "impression_frame", "template.json");
        if (!File.Exists(templatePath))
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "templates", "impression_frame", "template.json");
                if (File.Exists(candidate))
                {
                    templatePath = candidate;
                    break;
                }
            }
        }

        var def        = _serializer.DeserializeDefinition(File.ReadAllText(templatePath));
        var leftBar    = Assert.IsType<InfoBarFrameEdge>(def.Frame.Left).Bar;
        var root       = (ContainerNode)leftBar.Root;
        var logoHeader = ((ContainerNode)root.Children[0].Node) with { AsCard = true };
        var modifiedDef = def with
        {
            Frame = def.Frame with
            {
                Left = new InfoBarFrameEdge
                {
                    Bar = leftBar with
                    {
                        Root = root with
                        {
                            Children = root.Children.SetItem(0, root.Children[0] with { Node = logoHeader })
                        }
                    }
                }
            }
        };
        var doc = StudioTestFixtures.Document(builtIn: true) with
        {
            TemplateId = "builtin.impression-frame",
            CurrentRevision = new TemplateRevision
            {
                TemplateId      = "builtin.impression-frame",
                ContentRevision = 1,
                Snapshot        = _serializer.CreateSnapshot(modifiedDef),
            },
        };

        var service      = new GalleryInstanceService(_serializer);
        var instance     = service.Apply(doc, "photo");
        var localization = new LocalizationService("zh-CN", preferencePath: null);
        var logos        = new LogoRegistry();
        var fields = service.GetFields(instance).Select(field => new GalleryFieldEditorViewModel(field,
            service.GetDeclaredValue(instance, field.Target, field.Rule.Property), _ => Task.CompletedTask,
            _ => Task.CompletedTask,
            localization, logos, modifiedDef)).ToArray();
        var cards = GalleryObjectCardBuilder.Build(fields, modifiedDef, (own, target, rows) =>
                new GalleryObjectCardViewModel(own, fields, modifiedDef, null, localization, target: target,
                    rows: rows))
            .SelectMany(group => group.Cards)
            .ToArray();
        try
        {
            var logoCard = Assert.Single(cards, card =>
                card.Target is NodeCapabilityTarget { NodeId: "impression-header" });
            Assert.False(logoCard.HasTypographyBlock);
            Assert.False(logoCard.HasTypographyControls);
            Assert.Equal([GalleryEditorBlockKind.Arrangement], logoCard.TrailingBlocks.Select(block => block.Kind));
        }
        finally
        {
            foreach (var card in cards)
            {
                card.Dispose();
            }
        }
    }

    private static TemplateDefinition WithRoot(TemplateDefinition definition, ContainerNode root) => definition with
    {
        InfoBars = definition.InfoBars.SetItem(0, definition.InfoBars[0] with { Root = root }),
    };
}
