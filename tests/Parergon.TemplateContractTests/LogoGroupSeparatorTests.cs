using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>
/// A logo group built in Studio without a separator still offers one in Gallery: the card shows the
/// separator choices with plain space selected, and a choice reaches the photo.
/// </summary>
public sealed class LogoGroupSeparatorTests
{
    private readonly TemplateDocumentSerializer _serializer = new();

    private static ContainerNode
        Group(StackDirection direction = StackDirection.Horizontal, SeparatorSpec? separator = null, int logos = 2) =>
        new()
        {
            NodeId = "brand",
            Layout = new StackLayout { Direction = direction, Gap = 12, Separator = separator },
            Children =
            [
                .. Enumerable.Range(0, logos).Select(index => new ChildSlot
                {
                    Node = new LogoNode
                    {
                        NodeId = "logo-" + index,
                        Source = index == 0 ? new AutoLogoSource() : new NoLogoSource(),
                        Size = new NodeSize
                        {
                            Height = new FixedAxisSize { Value = new AbsoluteLength(32) }
                        }
                    },
                })
            ],
        };

    private static TextNode Text(string id) => new()
    {
        NodeId = id, Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "Caption" }] },
    };

    private static LogoNode Logo(string id = "logo") => new()
    {
        NodeId = id,
        Source = new AutoLogoSource(),
        Size   = new NodeSize { Height = new FixedAxisSize { Value = new AbsoluteLength(32) } },
    };

    private static ContainerNode Card(int gap, params DesignNode[] children) => new()
    {
        NodeId   = "card",
        AsCard   = true,
        Layout   = new StackLayout { Direction = StackDirection.Horizontal, Gap = gap },
        Children = [.. children.Select(child => new ChildSlot { Node = child })],
    };

    private static TemplateDefinition With(ContainerNode group)
    {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var bar    = Assert.IsType<InfoBarFrameEdge>(source.Frame.Bottom).Bar;
        var root   = (ContainerNode)bar.Root;
        return source with
        {
            InfoBars =
            [
                bar with { Root = root with { Children = [.. root.Children, new ChildSlot { Node = group }] } }
            ]
        };
    }

    private static string[] Of(TemplateDefinition definition, string nodeId) => TemplateCapabilityCatalog
        .Derive(definition).Rules
        .Where(rule => rule.Target is NodeCapabilityTarget target && target.NodeId == nodeId)
        .Select(rule => rule.Property).ToArray();

    [Fact]
    public void A_logo_group_offers_its_separator_even_without_one()
    {
        Assert.Equal(["stack.separator"], Of(With(Group()), "brand"));
        Assert.Equal(["stack.separator"], Of(With(Group(separator: new GlyphSeparator { Text = "|" })), "brand"));
        // Neither a single logo, a vertical pair nor a stack with something else in it is a logo group.
        Assert.Empty(Of(With(Group(logos: 1)), "brand"));
        Assert.Empty(Of(With(Group(StackDirection.Vertical)), "brand"));
        var mixed = Group() with
        {
            Children = [.. Group().Children, new ChildSlot { Node = Text("label") }]
        };
        Assert.Empty(Of(With(mixed), "brand"));
        Assert.True(GalleryLogoGroup.IsGroup(Group()));
        Assert.False(GalleryLogoGroup.IsGroup(mixed));
    }

    [Fact]
    public void A_logo_card_offers_its_separator_even_without_one()
    {
        var mixed = Card(0, Text("caption"), Logo());
        Assert.Contains("stack.separator", Of(With(mixed), mixed.NodeId));
        Assert.True(TemplateCapabilityCatalog.IsLogoCard(mixed));

        var textCard = Card(12, Text("first"), Text("second"));
        Assert.DoesNotContain("stack.separator", Of(With(textCard), textCard.NodeId));
        Assert.False(TemplateCapabilityCatalog.IsLogoCard(textCard));

        var nonCard = Card(12, Text("caption"), Logo()) with { AsCard = false };
        Assert.DoesNotContain("stack.separator", Of(With(nonCard), nonCard.NodeId));

        var vertical = Card(12, Text("caption"), Logo()) with
        {
            Layout = new StackLayout { Direction = StackDirection.Vertical, Gap = 12 },
        };
        Assert.DoesNotContain("stack.separator", Of(With(vertical), vertical.NodeId));

        var oneChild = Card(12, Logo());
        Assert.DoesNotContain("stack.separator", Of(With(oneChild), oneChild.NodeId));
    }

    [Fact]
    public void A_logo_card_shows_its_separator_only_while_it_has_spacing_or_one()
    {
        var definition = With(Card(0, Text("caption"), Logo()));
        var snapshot   = _serializer.CreateSnapshot(definition);
        var document = StudioTestFixtures.Document() with
        {
            CurrentRevision = StudioTestFixtures.Document().CurrentRevision with { Snapshot = snapshot }
        };
        var service      = new GalleryInstanceService(_serializer);
        var instance     = service.Apply(document, "photo");
        var localization = new LocalizationService("en-US", preferencePath: null);
        var logos        = new LogoRegistry();
        var fields = service.GetFields(instance).Select(field => new GalleryFieldEditorViewModel(field,
            service.GetDeclaredValue(instance, field.Target, field.Rule.Property), _ => Task.CompletedTask,
            _ => Task.CompletedTask,
            localization, logos, definition)).ToArray();
        using var card = new GalleryObjectCardViewModel(fields, fields, definition, null, localization,
            target: new NodeCapabilityTarget { NodeId = "card" });

        Assert.True(card.HasCardSeparator);
        Assert.False(card.ShowCardSeparator);
        Assert.False(card.CardSeparatorField!.IsCardSeparatorVisible);

        var gap = fields.Single(field => field.Field.Rule.Property == "stack.gap"
                                         && field.Field.Target is NodeCapabilityTarget target &&
                                         target.NodeId == "card");
        gap.NumberText = "12";
        Assert.True(card.ShowCardSeparator);
        Assert.True(card.CardSeparatorField.IsCardSeparatorVisible);

        gap.NumberText = "0";
        Assert.False(card.ShowCardSeparator);

        // A separator already chosen stays reachable even when the card is closed up again.
        card.CardSeparatorField.SelectedSeparator =
            card.CardSeparatorField.SeparatorOptions.Single(option => option.Glyph == "|");
        Assert.True(card.ShowCardSeparator);
        Assert.True(card.CardSeparatorField.IsCardSeparatorVisible);

        // The real card builder puts the container's separator on the card, not on a child row.
        var built = Assert.Single(GalleryObjectCardBuilder.Build(fields, definition, (own, target, rows) =>
                new GalleryObjectCardViewModel(own, fields, definition, null, localization, target: target, rows: rows))
            .SelectMany(group => group.Cards), item => item.Target is NodeCapabilityTarget { NodeId: "card" });
        using (built)
        {
            Assert.True(built.HasCardSeparator);
            Assert.True(built.ShowCardSeparator);
        }
    }

    [Fact]
    public void A_card_separator_declared_by_the_template_stays_visible_at_zero_spacing()
    {
        var cardNode = Card(0, Text("caption"), Logo()) with
        {
            Layout = new StackLayout
            {
                Direction = StackDirection.Horizontal, Gap = 0, Separator = new GlyphSeparator { Text = "|" }
            },
        };
        var definition = With(cardNode);
        var snapshot   = _serializer.CreateSnapshot(definition);
        var document = StudioTestFixtures.Document() with
        {
            CurrentRevision = StudioTestFixtures.Document().CurrentRevision with { Snapshot = snapshot }
        };
        var service      = new GalleryInstanceService(_serializer);
        var instance     = service.Apply(document, "photo");
        var localization = new LocalizationService("en-US", preferencePath: null);
        var logos        = new LogoRegistry();
        var fields = service.GetFields(instance).Select(field => new GalleryFieldEditorViewModel(field,
            service.GetDeclaredValue(instance, field.Target, field.Rule.Property), _ => Task.CompletedTask,
            _ => Task.CompletedTask,
            localization, logos, definition)).ToArray();
        using var card = new GalleryObjectCardViewModel(fields, fields, definition, null, localization,
            target: new NodeCapabilityTarget { NodeId = "card" });

        Assert.True(card.HasCardSeparator);
        Assert.True(card.ShowCardSeparator);
        Assert.True(card.CardSeparatorField!.IsCardSeparatorVisible);
        Assert.Equal("|", card.CardSeparatorField.SelectedSeparator!.Glyph);
    }

    [Fact]
    public void No_separator_shows_as_plain_space()
    {
        var rule = new CapabilityRule
        {
            Target   = new NodeCapabilityTarget { NodeId = "brand" },
            Property = "stack.separator",
            Mode     = CapabilityMode.Editable
        };
        var editor = new GalleryFieldEditorViewModel(new GalleryEditableField(rule.Target, rule),
            new GalleryMissingValue(),
            _ => Task.CompletedTask, _ => Task.CompletedTask, new LocalizationService("en-US", preferencePath: null));
        Assert.True(editor.IsSeparatorPicker);
        Assert.Equal("␣", editor.SelectedSeparator!.Glyph);
        Assert.Equal(["␣"], editor.SeparatorOptions.Where(option => option.IsSelected).Select(option => option.Glyph));
        editor.SelectedSeparator = editor.SeparatorOptions.Single(option => option.Glyph == "|");
        Assert.Equal("|", editor.SelectedSeparator!.Glyph);
        Assert.IsType<LineSeparator>(editor.SelectedSeparator.Value);

        editor.SelectedSeparator = editor.SeparatorOptions.Single(option => option.Glyph == "×");
        Assert.Equal("×", editor.SelectedSeparator!.Glyph);
        Assert.Equal(0.32, Assert.IsType<CrossSeparator>(editor.SelectedSeparator.Value).Scale);

        editor.SelectedSeparator = editor.SeparatorOptions.Single(option => option.Glyph == "·");
        Assert.Equal("·", editor.SelectedSeparator!.Glyph);
        Assert.Equal(0.12, Assert.IsType<DotSeparator>(editor.SelectedSeparator.Value).Scale);
    }

    [Fact]
    public void Resetting_a_card_separator_leaves_its_spacing_alone()
    {
        var document = StudioTestFixtures.Document();
        var snapshot = _serializer.CreateSnapshot(With(Card(0, Text("caption"), Logo())));
        document = document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
        var service  = new GalleryInstanceService(_serializer);
        var instance = service.Apply(document, "photo");
        var target = Assert.Single(service.GetFields(instance), field => field.Rule.Property == "stack.separator"
                                                                         && field.Target is NodeCapabilityTarget
                                                                         {
                                                                             NodeId: "card"
                                                                         }).Target;

        service.Commit(instance, service.CaptureCandidate(instance,
            [new(target, "stack.separator", new GalleryValue<SeparatorSpec>(new GlyphSeparator { Text = "|" }))]));
        var withSeparator = Layout(service.Materialize(instance).Snapshot);
        Assert.Equal(0, withSeparator.Gap);
        Assert.Equal("|", Assert.IsType<GlyphSeparator>(withSeparator.Separator).Text);

        service.Commit(instance, service.CaptureCandidate(instance, [], [new(target, "stack.separator")]));
        Assert.Empty(instance.Overrides);
        var reset = Layout(service.Materialize(instance).Snapshot);
        Assert.Equal(0, reset.Gap);
        Assert.Null(reset.Separator);
    }

    [Fact]
    public void A_separator_chosen_in_Gallery_reaches_the_photo_and_resets_to_none()
    {
        var document = StudioTestFixtures.Document();
        var snapshot = _serializer.CreateSnapshot(With(Group()));
        document = document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
        var service  = new GalleryInstanceService(_serializer);
        var instance = service.Apply(document, "photo");
        var target = Assert.Single(service.GetFields(instance), field => field.Rule.Property == "stack.separator")
            .Target;
        Assert.IsType<GalleryMissingValue>(service.GetDeclaredValue(instance, target, "stack.separator"));

        service.Commit(instance, service.CaptureCandidate(instance,
            [new(target, "stack.separator", new GalleryValue<SeparatorSpec>(new GlyphSeparator { Text = "|" }))]));
        Assert.Equal("|", Assert.IsType<GlyphSeparator>(Layout(service.Materialize(instance).Snapshot).Separator).Text);

        service.Commit(instance, service.CaptureCandidate(instance, [], [new(target, "stack.separator")]));
        Assert.Empty(instance.Overrides);
        Assert.Null(Layout(service.Materialize(instance).Snapshot).Separator);
        Assert.Equal(snapshot.ContentHash, service.Materialize(instance).Snapshot.ContentHash);
    }

    private static StackLayout Layout(TemplateSnapshot snapshot) => (StackLayout)((ContainerNode)((ContainerNode)Assert
        .IsType<InfoBarFrameEdge>(
            snapshot.Definition.Frame.Bottom).Bar.Root).Children[^1].Node).Layout;
}
