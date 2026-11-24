using System.Collections.Immutable;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates.Gallery;

public sealed partial class GalleryInstanceService
{
    private GalleryMaterialization Materialize(TemplateSnapshot snapshot,
        ImmutableArray<GalleryFieldOverride> overrides)
    {
        var definition = snapshot.Definition;
        foreach (var edit in overrides.Where(edit => edit.Target is TemplateCapabilityTarget))
        {
            var policy = definition.Formatting;
            policy = edit.Property switch
            {
                "formatting.locale" => policy with { Locale = Typed<string>(edit.Value) },
                "formatting.cameraModelSymbols" => policy with { CameraModelSymbols = Typed<bool>(edit.Value) },
                "formatting.onMissing" => policy with { OnMissing = Typed<MissingValuePolicy>(edit.Value) },
                _ => throw new InvalidOperationException("Unsupported template field."),
            };
            definition = definition with { Formatting = policy };
        }

        // Each InfoBar is owned by one frame side or overlay entry, so no per-appearance copies are needed.
        definition = definition.MapBars(bar =>
        {
            foreach (var edit in overrides.Where(edit =>
                         edit.Target is InfoBarCapabilityTarget target && target.InfoBarId == bar.Id))
            {
                bar = IsStyle(edit.Property)
                    ? bar with { TextStyle = WriteStyle(bar.TextStyle, edit.Property, edit.Value) }
                    : WriteBar(bar, edit);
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
        "placement.thickness" => ((FrameInfoBar)bar) with { Thickness = Typed<AxisSize>(edit.Value) },
        "placement.width" => ((OverlayInfoBar)bar) with { Width = Typed<AxisSize>(edit.Value) },
        "placement.height" => ((OverlayInfoBar)bar) with { Height = Typed<AxisSize>(edit.Value) },
        "placement.anchor" => ((OverlayInfoBar)bar) with { Anchor = Typed<OverlayAnchor>(edit.Value) },
        "placement.offset" => ((OverlayInfoBar)bar) with { Offset = Typed<DesignOffset>(edit.Value) },
        "placement.reference" => ((OverlayInfoBar)bar) with { Reference = Typed<OverlayReference>(edit.Value) },
        "placement.clip" => ((OverlayInfoBar)bar) with { Clip = Typed<OverlayClip>(edit.Value) },
        "placement.inset" => bar with { Inset = Typed<Insets>(edit.Value) },
        "placement.emptyBehavior" => bar with { EmptyBehavior = Typed<EmptyBehavior>(edit.Value) },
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
            "node.enabled" => node with { Enabled = Typed<bool>(edit.Value) },
            "node.size.width" => node with { Size = (node.Size ?? new()) with { Width = Typed<AxisSize>(edit.Value) } },
            "node.size.height" => node with
            {
                Size = (node.Size ?? new()) with { Height = Typed<AxisSize>(edit.Value) }
            },
            "graphic.source" => ((LogoNode)node) with { Source = Typed<LogoSourceSpec>(edit.Value) },
            "graphic.tint" => ((LogoNode)node) with { Tint = Typed<GraphicTint>(edit.Value) },
            "graphic.opacity" => ((LogoNode)node) with { Opacity = Typed<double>(edit.Value) },
            "container.padding" => ((ContainerNode)node) with { Padding = Typed<Insets>(edit.Value) },
            "container.background" => ((ContainerNode)node) with { Background = Typed<BackgroundSpec>(edit.Value) },
            "container.border" => ((ContainerNode)node) with { Border = Typed<ContainerBorder>(edit.Value) },
            "container.radius" => ((ContainerNode)node) with { Radius = Typed<double>(edit.Value) },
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
