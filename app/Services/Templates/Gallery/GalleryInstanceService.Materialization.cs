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
        foreach (var edit in overrides.Where(edit => edit.Target is TemplateCapabilityTarget))
        {
            definition = WriteTemplate(definition, snapshot.Definition, edit);
        }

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

    private static TemplateDefinition WriteTemplate(TemplateDefinition definition, TemplateDefinition original,
        GalleryFieldOverride edit)
    {
        var value = Typed<double>(edit.Value);
        return edit.Property switch
        {
            "canvas.photoCornerRadius" => definition with
            {
                Canvas = definition.Canvas with { PhotoCornerRadius = value }
            },
            "canvas.photoShadow" => definition with
            {
                Canvas = definition.Canvas with { PhotoShadow = value == 0d ? null : value }
            },
            "frame.borderThickness" => definition with
            {
                Frame = ScaleBorders(definition.Frame, original, value)
            },
            "frame.topBarThickness" => definition with
            {
                Frame = definition.Frame with { Top = WriteBarThickness(definition.Frame.Top, value) }
            },
            "frame.rightBarThickness" => definition with
            {
                Frame = definition.Frame with { Right = WriteBarThickness(definition.Frame.Right, value) }
            },
            "frame.bottomBarThickness" => definition with
            {
                Frame = definition.Frame with { Bottom = WriteBarThickness(definition.Frame.Bottom, value) }
            },
            "frame.leftBarThickness" => definition with
            {
                Frame = definition.Frame with { Left = WriteBarThickness(definition.Frame.Left, value) }
            },
            _ => throw new InvalidOperationException("Unsupported template field."),
        };
    }

    private static DesignFrame ScaleBorders(DesignFrame frame, TemplateDefinition original, double target)
    {
        var primary = TemplateCapabilityCatalog.GetPrimaryBorderThickness(original);
        var edges   = new[] { original.Frame.Top, original.Frame.Right, original.Frame.Bottom, original.Frame.Left }
            .OfType<BorderFrameEdge>()
            .Where(edge => edge.Thickness is AbsoluteLength)
            .Select(edge => ((AbsoluteLength)edge.Thickness).Value)
            .ToArray();
        var uniform = primary <= 0d || edges.All(value => Math.Abs(value - primary) <= 1e-9);

        FrameEdge Scale(FrameEdge current, FrameEdge baseline)
        {
            if (current is not BorderFrameEdge currentBorder
                || baseline is not BorderFrameEdge { Thickness: AbsoluteLength baselineLength })
            {
                return current;
            }

            double scaled;
            if (uniform || target == 0d)
            {
                scaled = target;
            }
            else if (Math.Abs(baselineLength.Value - primary) <= 1e-9)
            {
                scaled = target;
            }
            else
            {
                scaled = Math.Round(baselineLength.Value * (target / primary), MidpointRounding.AwayFromZero);
            }

            return currentBorder with { Thickness = new AbsoluteLength(scaled) };
        }

        return frame with
        {
            Top    = Scale(frame.Top, original.Frame.Top),
            Right  = Scale(frame.Right, original.Frame.Right),
            Bottom = Scale(frame.Bottom, original.Frame.Bottom),
            Left   = Scale(frame.Left, original.Frame.Left),
        };
    }

    private static FrameEdge WriteBarThickness(FrameEdge edge, double thickness)
    {
        if (edge is not InfoBarFrameEdge barEdge)
        {
            throw new InvalidOperationException("The frame side does not host an InfoBar.");
        }

        AxisSize updated = barEdge.Bar.Thickness switch
        {
            FixedAxisSize { Value: AbsoluteLength } fixedSize => fixedSize with
            {
                Value = new AbsoluteLength(thickness)
            },
            ContentAxisSize { Min: AbsoluteLength } contentSize => contentSize with
            {
                Min = new AbsoluteLength(thickness)
            },
            _ => throw new InvalidOperationException("The InfoBar thickness cannot be adjusted in Gallery."),
        };
        return barEdge with { Bar = barEdge.Bar with { Thickness = updated } };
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
