using Parergon.App.Models.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>What Gallery offers follows from the kind of each object; templates declare nothing.</summary>
public sealed class TemplateCapabilityCatalogTests
{
    private static readonly string[] TextFields =
    [
        "text.align", "text.content", "text.font.familyId", "text.font.slant", "text.font.weight", "text.fontSize",
        "text.foreground",
    ];

    private static readonly string[] CardFields =
    [
        "stack.crossAlign", "stack.direction", "stack.gap", "text.font.familyId", "text.font.slant", "text.font.weight",
        "text.foreground",
    ];

    [Fact]
    public void Text_logo_card_separator_and_overlay_each_offer_their_fixed_fields()
    {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var bar    = Assert.IsType<InfoBarFrameEdge>(source.Frame.Bottom).Bar;
        var root   = (ContainerNode)bar.Root;
        var text   = (TextNode)root.Children[0].Node;
        var card = new ContainerNode
        {
            NodeId   = "card",
            AsCard   = true,
            Layout   = new StackLayout { Direction = StackDirection.Vertical },
            Children = [new ChildSlot { Node = text with { NodeId = "row" } }],
        };
        var brand = new ContainerNode
        {
            NodeId = "brand",
            Layout =
                new StackLayout
                {
                    Direction = StackDirection.Horizontal, Separator = new GlyphSeparator { Text = "|" }
                },
            Children =
            [
                new ChildSlot { Node = new LogoNode { NodeId = "logo", Source = new AutoLogoSource() } },
                new ChildSlot { Node = new LogoNode { NodeId = "logo-b", Source = new AutoLogoSource() } },
            ],
        };
        var structural = new ContainerNode
        {
            NodeId = "structural",
            Layout =
                new StackLayout
                {
                    Direction = StackDirection.Horizontal,
                    Separator = new LineSeparator
                    {
                        Width      = 1,
                        Length     = new RelativeLength(0.7, LengthReference.ParentHeight),
                        Foreground = new SolidForeground { Color = "#FFCCCCCC" },
                    },
                },
            Children =
            [
                new ChildSlot
                {
                    Node = new ContainerNode
                    {
                        NodeId = "slot-a",
                        Layout = new StackLayout { Direction = StackDirection.Horizontal },
                        Children = [],
                    }
                },
                new ChildSlot
                {
                    Node = new ContainerNode
                    {
                        NodeId = "slot-b",
                        Layout = new StackLayout { Direction = StackDirection.Horizontal },
                        Children = [],
                    }
                },
            ],
        };
        var definition = source with
        {
            InfoBars =
            [
                bar with
                {
                    Root = root with
                    {
                        Children =
                        [
                            .. root.Children,
                            new ChildSlot { Node = card },
                            new ChildSlot { Node = brand },
                            new ChildSlot { Node = structural }
                        ]
                    }
                }
            ],
            Overlays = [StudioTestFixtures.Overlay("caption")],
        };

        var rules = TemplateCapabilityCatalog.Derive(definition).Rules;
        Assert.All(rules, rule => Assert.Equal(CapabilityMode.Editable, rule.Mode));
        Assert.Equal(TextFields, Of(rules, text.NodeId));
        Assert.Equal(TextFields, Of(rules, "row"));
        Assert.Equal(CardFields, Of(rules, "card"));
        Assert.Equal(["stack.separator"], Of(rules, "brand"));

        // Pure logo container marked as card exposes only stack arrangement (plus separator if >= 2 logos), no text.* rules.
        var logoCard = new ContainerNode
        {
            NodeId = "logo-card",
            AsCard = true,
            Layout = new StackLayout { Direction = StackDirection.Horizontal },
            Children =
            [
                new ChildSlot { Node = new LogoNode { NodeId = "logo-1", Source = new AutoLogoSource() } },
                new ChildSlot { Node = new LogoNode { NodeId = "logo-2", Source = new NoLogoSource() } },
            ],
        };
        var withLogoCard = definition with
        {
            InfoBars =
            [
                bar with
                {
                    Root = root with
                    {
                        Children = [.. root.Children, new ChildSlot { Node = logoCard }]
                    }
                }
            ]
        };
        Assert.Equal(["stack.crossAlign", "stack.direction", "stack.gap", "stack.separator"],
            Of(TemplateCapabilityCatalog.Derive(withLogoCard).Rules, "logo-card"));
        Assert.Equal(["graphic.source"], Of(rules, "logo"));
        Assert.Empty(Of(rules, "structural"));
        // A plain container, including the root, offers nothing of its own.
        Assert.Empty(Of(rules, root.NodeId));
        Assert.Equal("placement.anchor",
            Assert.Single(rules, rule => rule.Target is InfoBarCapabilityTarget { InfoBarId: "caption" }).Property);
        Assert.DoesNotContain(rules,
            rule => rule.Target is InfoBarCapabilityTarget target && target.InfoBarId == bar.Id);
    }

    [Fact]
    public void Card_spacing_is_offered_within_a_fixed_range()
    {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var bar    = Assert.IsType<InfoBarFrameEdge>(source.Frame.Bottom).Bar;
        var definition = source with
        {
            InfoBars = [bar with { Root = (ContainerNode)bar.Root with { AsCard = true } }]
        };
        var rules = TemplateCapabilityCatalog.Derive(definition).Rules;

        Assert.Null(Assert.Single(rules, rule => rule.Property == "text.fontSize").Range);
        var gap = Assert.Single(rules, rule => rule.Property == "stack.gap");
        Assert.Equal(0, gap.Range!.Min);
        Assert.Equal(40, gap.Range.Max);
    }

    [Fact]
    public void The_same_design_yields_the_same_result_and_a_snapshot_exposes_it()
    {
        var snapshot = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        Assert.Same(TemplateCapabilityCatalog.Derive(snapshot.Definition),
            TemplateCapabilityCatalog.Derive(snapshot.Definition));
        Assert.Same(TemplateCapabilityCatalog.Derive(snapshot.Definition), snapshot.Capabilities);
    }

    private static string[] Of(IEnumerable<CapabilityRule> rules, string nodeId) => rules
        .Where(rule => rule.Target is NodeCapabilityTarget target && target.NodeId == nodeId)
        .Select(rule => rule.Property).Order(StringComparer.Ordinal).ToArray();
}
