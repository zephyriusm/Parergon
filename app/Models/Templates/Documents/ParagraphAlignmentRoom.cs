namespace Parergon.App.Models.Templates.Documents;

/// <summary>
/// Whether paragraph alignment can show. It moves each line inside the text's box and never the box, so it
/// shows only where the box can be wider than a line: a text with a width of its own (fixed, fill, or a
/// minimum), one stretched across a vertical stack or a grid cell, one that is the whole info bar, or one
/// whose own content has several lines. Everywhere else the box is as wide as its single line.
/// </summary>
public static class ParagraphAlignmentRoom
{
    /// <summary>The object itself when it is a text; any text inside it when it is a container.</summary>
    public static bool Has(InfoBar bar, string nodeId) => Find(bar.Root, null, null, nodeId) is { } found
                                                          && Any(found.Node, found.Parent, found.Slot);

    /// <summary>Any text in the info bar.</summary>
    public static bool Has(InfoBar bar) => Any(bar.Root, null, null);

    /// <summary>The same for an object looked up in every info bar; the whole template without one.</summary>
    public static bool Has(TemplateDefinition definition, string? nodeId) => nodeId is null
        ? definition.InfoBars.Any(Has)
        : definition.InfoBars.Any(bar => Has(bar, nodeId));

    private static bool Any(DesignNode node, ContainerNode? parent, ChildLayout? slot) => node switch
    {
        TextNode text => Text(text, parent, slot),
        ContainerNode container => container.Children.Any(child => Any(child.Node, container, child.Layout)),
        _ => false,
    };

    private static bool Text(TextNode text, ContainerNode? parent, ChildLayout? slot)
    {
        // The root of an info bar is handed the whole bar.
        if (parent is null)
        {
            return true;
        }

        if (text.Size?.Width is not (null or ContentAxisSize { Min: AbsoluteLength { Value: 0 } }))
        {
            return true;
        }

        var stretched = parent.Layout switch
        {
            StackLayout { Direction: StackDirection.Vertical } stack => (slot?.AlignSelf ?? stack.CrossAlign) ==
                                                                        CrossAlignment.Stretch,
            GridLayout => slot?.HorizontalAlign == CrossAlignment.Stretch,
            _ => false,
        };
        return stretched || text.Content.Segments.Any(segment => segment switch
        {
            LiteralSegment literal => Breaks(literal.Value),
            MetadataBinding binding => Breaks(binding.Prefix) || Breaks(binding.Suffix),
            _ => false,
        }) || Breaks(text.Content.Separator);
    }

    private static bool Breaks(string? value) => value is not null && value.AsSpan().IndexOfAny('\n', '\r') >= 0;

    private static (DesignNode Node, ContainerNode? Parent, ChildLayout? Slot)? Find(DesignNode node,
        ContainerNode? parent, ChildLayout? slot, string nodeId)
    {
        if (string.Equals(node.NodeId, nodeId, StringComparison.Ordinal))
        {
            return (node, parent, slot);
        }

        if (node is ContainerNode container)
        {
            foreach (var child in container.Children)
            {
                if (Find(child.Node, container, child.Layout, nodeId) is { } found)
                {
                    return found;
                }
            }
        }

        return null;
    }
}
