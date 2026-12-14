using System.Collections.Immutable;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;

namespace Parergon.App.Services.Templates.Gallery;

public sealed partial class GalleryInstanceService
{
    private GalleryMaterialization Materialize(TemplateSnapshot snapshot,
        ImmutableArray<GalleryFieldOverride> overrides)
    {
        var definition = snapshot.Definition;
        // Each InfoBar is owned by one frame side or overlay entry, so no per-appearance copies are needed.
        definition = definition.MapBars(bar =>
        {
            foreach (var edit in overrides.Where(edit =>
                         edit.Target is InfoBarCapabilityTarget target && target.InfoBarId == bar.Id))
            {
                bar = WriteBar(bar, edit);
            }

            return bar with { Root = Rewrite(bar.Root, overrides) };
        });
        return new(_serializer.CreateSnapshot(definition));
    }

    private static DesignNode Rewrite(DesignNode original, IReadOnlyList<GalleryFieldOverride> edits)
    {
        var node = original;
        foreach (var edit in edits.Where(edit =>
                     edit.Target is NodeCapabilityTarget target && target.NodeId == original.NodeId))
        {
            node = WriteNode(node, edit);
        }

        return node is ContainerNode container
            ? container with
            {
                Children = container.Children.Select(slot => slot with { Node = Rewrite(slot.Node, edits) })
                    .ToImmutableArray(),
            }
            : node;
    }

    private static InfoBar WriteBar(InfoBar bar, GalleryFieldOverride edit) => edit.Property switch
    {
        "placement.anchor" => ((OverlayInfoBar)bar) with { Anchor = Typed<OverlayAnchor>(edit.Value) },
        _ => throw new InvalidOperationException("Unsupported InfoBar field."),
    };

    private static DesignNode WriteNode(DesignNode node, GalleryFieldOverride edit)
    {
        if (IsStyle(edit.Property))
        {
            return node with { TextStyle = WriteStyle(node.TextStyle, edit.Property, edit.Value) };
        }

        return edit.Property switch
        {
            "text.content" => ((TextNode)node) with { Content = Typed<DesignTextContent>(edit.Value) },
            "graphic.source" => ((LogoNode)node) with { Source = Typed<LogoSourceSpec>(edit.Value) },
            "stack.gap" => ((ContainerNode)node) with
            {
                Layout = ((StackLayout)((ContainerNode)node).Layout) with { Gap = Typed<double>(edit.Value) }
            },
            "stack.separator" => ((ContainerNode)node) with
            {
                Layout = ((StackLayout)((ContainerNode)node).Layout) with
                {
                    Separator = Typed<SeparatorSpec>(edit.Value)
                }
            },
            "stack.direction" => FlipSeparatorReference((ContainerNode)node, Typed<StackDirection>(edit.Value)),
            "stack.crossAlign" => ((ContainerNode)node) with
            {
                Layout = ((StackLayout)((ContainerNode)node).Layout) with
                {
                    CrossAlign = Typed<CrossAlignment>(edit.Value)
                }
            },
            _ => throw new InvalidOperationException("Unsupported node field."),
        };
    }

    private static ContainerNode FlipSeparatorReference(ContainerNode container, StackDirection direction)
    {
        var stack = (StackLayout)container.Layout;
        var separator = stack.Separator is LineSeparator
            {
                Length: RelativeLength
                {
                    Reference: LengthReference.ParentHeight or LengthReference.ParentWidth
                } length
            } line
            ? line with
            {
                Length = length with
                {
                    Reference = direction == StackDirection.Horizontal
                        ? LengthReference.ParentHeight
                        : LengthReference.ParentWidth
                }
            }
            : stack.Separator;
        return container with { Layout = stack with { Direction = direction, Separator = separator } };
    }
}
