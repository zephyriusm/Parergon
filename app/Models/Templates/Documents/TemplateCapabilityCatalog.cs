using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Parergon.App.Models.Templates.Documents;

/// <summary>
/// What Gallery may adjust on a photo, derived from the design itself. A template does not declare this:
/// every text, logo, card container, separator and overlay offers the same fixed set of fields.
/// </summary>
public static class TemplateCapabilityCatalog {
    /// <summary>Text size offered in points; the design value stays in du.</summary>
    public static readonly NumericRange FontSizePointRange = new() { Min = 5, Max = 48 };
    /// <summary>Spacing between the rows of a card, in du.</summary>
    public static readonly NumericRange CardGapRange = new() { Min = 0, Max = 40 };

    private static readonly ImmutableArray<string> TextProperties = [
        "text.content", "text.fontSize", "text.align",
        "text.font.familyId", "text.font.weight", "text.font.slant", "text.foreground",
    ];
    private static readonly ImmutableArray<string> CardProperties = [
        "text.font.familyId", "text.font.weight", "text.font.slant", "text.foreground",
        "stack.direction", "stack.crossAlign", "stack.gap",
    ];

    private static readonly ConditionalWeakTable<TemplateDefinition, TemplateCapabilities> Cache = new();

    public static TemplateCapabilities Derive(TemplateDefinition definition) {
        ArgumentNullException.ThrowIfNull(definition);
        return Cache.GetValue(definition, Build);
    }

    private static TemplateCapabilities Build(TemplateDefinition definition) {
        var rules = ImmutableArray.CreateBuilder<CapabilityRule>();
        foreach (var bar in definition.InfoBars) {
            if (bar.Root is not null) Node(bar.Root, parent: null, rules);
            if (bar is OverlayInfoBar && bar.Id is not null) {
                rules.Add(Rule(new InfoBarCapabilityTarget { InfoBarId = bar.Id }, "placement.anchor"));
            }
        }
        return new TemplateCapabilities { Rules = rules.ToImmutable() };
    }

    private static void Node(DesignNode node, ContainerNode? parent, ImmutableArray<CapabilityRule>.Builder rules) {
        if (node.NodeId is null) return;
        var target = new NodeCapabilityTarget { NodeId = node.NodeId };
        switch (node) {
            case TextNode when !IsBoxedLabel(parent):
                foreach (var property in TextProperties) rules.Add(Rule(target, property));
                break;
            case LogoNode:
                rules.Add(Rule(target, "graphic.source"));
                break;
            case ContainerNode container:
                if (container is { AsCard: true, Layout: StackLayout }) {
                    foreach (var property in CardProperties) rules.Add(Rule(target, property));
                }
                if (container.Layout is StackLayout { Separator: not null }) rules.Add(Rule(target, "stack.separator"));
                if (!container.Children.IsDefault) {
                    foreach (var slot in container.Children) {
                        if (slot?.Node is not null) Node(slot.Node, container, rules);
                    }
                }
                break;
        }
    }

    /// <summary>
    /// A text that is the only content of a bordered box is a drawn label such as F, S or ISO, not an
    /// object of its own. This shape stays recognised until labels become part of the text they describe.
    /// </summary>
    private static bool IsBoxedLabel(ContainerNode? parent) =>
        parent is { Border: not null, AsCard: false } && !parent.Children.IsDefault && parent.Children.Length == 1;

    private static CapabilityRule Rule(CapabilityTarget target, string property) => property switch {
        "text.fontSize" => new CapabilityRule {
            Target = target, Property = property, Mode = CapabilityMode.Editable,
            AllowedUnits = [FontSizeUnit.Du, FontSizeUnit.Pt], Ranges = new FontSizeRanges { Pt = FontSizePointRange },
        },
        "stack.gap" => new CapabilityRule { Target = target, Property = property, Mode = CapabilityMode.Editable, Range = CardGapRange },
        _ => new CapabilityRule { Target = target, Property = property, Mode = CapabilityMode.Editable },
    };
}
