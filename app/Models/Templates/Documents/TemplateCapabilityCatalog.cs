using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Parergon.App.Models.Templates.Documents;

/// <summary>
/// What Gallery may adjust on a photo, derived from the design itself. A template does not declare this:
/// every text, logo, card container, separator and overlay offers the same fixed set of fields.
/// </summary>
public static class TemplateCapabilityCatalog
{
    /// <summary>Spacing between the rows of a card, in du.</summary>
    public static readonly NumericRange CardGapRange = new() { Min = 0, Max = 40 };

    /// <summary>
    /// Complete fixed set of capability properties exposed by Gallery (single source of truth).
    /// </summary>
    public static readonly ImmutableArray<string> SupportedProperties =
    [
        "text.content", "text.fontSize", "text.align",
        "text.font.familyId", "text.font.weight", "text.font.slant", "text.foreground",
        "graphic.source",
        "stack.direction", "stack.crossAlign", "stack.gap", "stack.separator",
        "placement.anchor",
    ];

    private static readonly ImmutableArray<string> TextProperties =
    [
        "text.content", "text.fontSize", "text.align",
        "text.font.familyId", "text.font.weight", "text.font.slant", "text.foreground",
    ];

    private static readonly ImmutableArray<string> CardLayoutProperties =
    [
        "stack.direction", "stack.crossAlign", "stack.gap",
    ];

    private static readonly ImmutableArray<string> CardTextProperties =
    [
        "text.font.familyId", "text.font.weight", "text.font.slant", "text.foreground",
    ];

    /// <summary>Returns true when the node is a text or recursively contains at least one text descendant.</summary>
    public static bool ContainsText(DesignNode node) =>
        node is TextNode || (node is ContainerNode { Children.IsDefault: false } container &&
                             container.Children.Any(slot => slot?.Node is not null && ContainsText(slot.Node)));

    private static readonly ConditionalWeakTable<TemplateDefinition, TemplateCapabilities> Cache = new();

    public static TemplateCapabilities Derive(TemplateDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return Cache.GetValue(definition, Build);
    }

    private static TemplateCapabilities Build(TemplateDefinition definition)
    {
        var rules = ImmutableArray.CreateBuilder<CapabilityRule>();
        foreach (var bar in definition.InfoBars)
        {
            if (bar.Root is not null)
            {
                Node(bar.Root, parent: null, rules);
            }

            if (bar is OverlayInfoBar && bar.Id is not null)
            {
                rules.Add(Rule(new InfoBarCapabilityTarget { InfoBarId = bar.Id }, "placement.anchor"));
            }
        }

        return new TemplateCapabilities { Rules = rules.ToImmutable() };
    }

    private static void Node(DesignNode node, ContainerNode? parent, ImmutableArray<CapabilityRule>.Builder rules)
    {
        if (node.NodeId is null)
        {
            return;
        }

        var target = new NodeCapabilityTarget { NodeId = node.NodeId };
        switch (node)
        {
            case TextNode:
                foreach (var property in TextProperties)
                {
                    rules.Add(Rule(target, property));
                }

                break;
            case LogoNode:
                rules.Add(Rule(target, "graphic.source"));
                break;
            case ContainerNode container:
                if (container is { AsCard: true, Layout: StackLayout })
                {
                    foreach (var property in CardLayoutProperties)
                    {
                        rules.Add(Rule(target, property));
                    }

                    if (ContainsText(container))
                    {
                        foreach (var property in CardTextProperties)
                        {
                            rules.Add(Rule(target, property));
                        }
                    }
                }

                // A logo group always offers its separator, so one built without a separator can be given one.
                // A card with a logo gets the same control; Gallery hides it while the card has no spacing
                // and no separator, but keeps it reachable once either exists.
                // A structural (non-card, non-logo-group) container stays invisible to Gallery even when it sets a separator.
                if (IsLogoGroup(container) || IsLogoCard(container) ||
                    container is { AsCard: true, Layout: StackLayout { Separator: not null } })
                {
                    rules.Add(Rule(target, "stack.separator"));
                }

                if (!container.Children.IsDefault)
                {
                    foreach (var slot in container.Children)
                    {
                        if (slot?.Node is not null)
                        {
                            Node(slot.Node, container, rules);
                        }
                    }
                }

                break;
        }
    }

    /// <summary>A horizontal stack of two or more logos and nothing else, edited in Gallery as one logo card.</summary>
    public static bool IsLogoGroup(DesignNode node) => node is ContainerNode
                                                       {
                                                           Layout: StackLayout
                                                           {
                                                               Direction: StackDirection.Horizontal
                                                           }
                                                       } container
                                                       && !container.Children.IsDefault &&
                                                       container.Children.Length >= 2 &&
                                                       container.Children.All(child => child.Node is LogoNode);

    /// <summary>
    /// A horizontal card that contains a logo besides its other objects. Gallery offers its stack separator
    /// so a card built without one can still be given one; the card hides the control while it has no spacing.
    /// </summary>
    public static bool IsLogoCard(DesignNode node) => node is ContainerNode
                                                      {
                                                          AsCard: true,
                                                          Layout: StackLayout
                                                          {
                                                              Direction: StackDirection.Horizontal
                                                          }
                                                      } container
                                                      && !container.Children.IsDefault &&
                                                      container.Children.Length >= 2 &&
                                                      container.Children.Any(child => child.Node is LogoNode);

    private static CapabilityRule Rule(CapabilityTarget target, string property) => property switch
    {
        "stack.gap" => new CapabilityRule
        {
            Target = target, Property = property, Mode = CapabilityMode.Editable, Range = CardGapRange
        },
        _ => new CapabilityRule { Target = target, Property = property, Mode = CapabilityMode.Editable },
    };
}
