using System.Collections.Immutable;

namespace Parergon.App.Models.Templates.Documents;

/// <summary>Navigation over the four frame sides and the overlay list, which together own every InfoBar.</summary>
public static class TemplateDefinitionExtensions
{
    public static readonly ImmutableArray<FrameSide> Sides = [FrameSide.Top, FrameSide.Right, FrameSide.Bottom, FrameSide.Left];

    public static FrameEdge Edge(this DesignFrame frame, FrameSide side) => side switch
    {
        FrameSide.Top => frame.Top,
        FrameSide.Right => frame.Right,
        FrameSide.Bottom => frame.Bottom,
        FrameSide.Left => frame.Left,
        _ => throw new ArgumentOutOfRangeException(nameof(side)),
    };

    public static DesignFrame WithEdge(this DesignFrame frame, FrameSide side, FrameEdge edge) => side switch
    {
        FrameSide.Top => frame with { Top = edge },
        FrameSide.Right => frame with { Right = edge },
        FrameSide.Bottom => frame with { Bottom = edge },
        FrameSide.Left => frame with { Left = edge },
        _ => throw new ArgumentOutOfRangeException(nameof(side)),
    };

    /// <summary>Frame InfoBars in top, right, bottom, left order.</summary>
    public static IEnumerable<(FrameSide Side, FrameInfoBar Bar)> FrameBars(this TemplateDefinition definition)
    {
        if (definition.Frame is null)
        {
            yield break;
        }

        foreach (var side in Sides)
        {
            if (definition.Frame.Edge(side) is InfoBarFrameEdge { Bar: { } bar })
            {
                yield return (side, bar);
            }
        }
    }

    public static InfoBar? FindBar(this TemplateDefinition definition, string? id) =>
        id is null ? null : definition.InfoBars.FirstOrDefault(bar => string.Equals(bar.Id, id, StringComparison.Ordinal));

    public static FrameSide? SideOf(this TemplateDefinition definition, string? id)
    {
        foreach (var (side, bar) in definition.FrameBars())
        {
            if (string.Equals(bar.Id, id, StringComparison.Ordinal))
            {
                return side;
            }
        }
        return null;
    }

    /// <summary>Rewrites every InfoBar in place, keeping its kind and owner.</summary>
    public static TemplateDefinition MapBars(this TemplateDefinition definition, Func<InfoBar, InfoBar> map)
    {
        var frame = definition.Frame;
        foreach (var (side, bar) in definition.FrameBars())
        {
            var mapped = (FrameInfoBar)map(bar);
            if (!ReferenceEquals(mapped, bar))
            {
                frame = frame.WithEdge(side, new InfoBarFrameEdge { Bar = mapped });
            }
        }
        var overlays = definition.Overlays.IsDefault
            ? definition.Overlays
            : definition.Overlays.Select(overlay => (OverlayInfoBar)map(overlay)).ToImmutableArray();
        return definition with
        {
            Frame = frame,
            Overlays = overlays
        };
    }

    /// <summary>
    /// Moves the InfoBar on one side to another side. An InfoBar already there swaps places with it; a border or
    /// empty target is replaced and the source side becomes empty. Overlays positioned against either bar follow
    /// it, and a canvas span is dropped where the new side does not allow it.
    /// </summary>
    public static TemplateDefinition MoveFrameBar(this TemplateDefinition definition, FrameSide from, FrameSide to)
    {
        if (from == to || definition.Frame.Edge(from) is not InfoBarFrameEdge moving)
        {
            return definition;
        }

        var displaced = definition.Frame.Edge(to) as InfoBarFrameEdge;
        var frame = definition.Frame
            .WithEdge(to, new InfoBarFrameEdge { Bar = FitSide(moving.Bar, to) })
            .WithEdge(from, displaced is null ? new NoFrameEdge() : new InfoBarFrameEdge { Bar = FitSide(displaced.Bar, from) });
        var overlays = definition.Overlays.Select(overlay => overlay.Reference switch
        {
            FrameSideOverlayReference reference when reference.Side == from => overlay with { Reference = new FrameSideOverlayReference { Side = to } },
            FrameSideOverlayReference reference when reference.Side == to && displaced is not null
                => overlay with
                {
                    Reference = new FrameSideOverlayReference { Side = from }
                },
            // The bar that held the target side is gone, so its overlays fall back to the photo.
            FrameSideOverlayReference reference when reference.Side == to => overlay with { Reference = new PhotoOverlayReference() },
            _ => overlay,
        }).ToImmutableArray();
        return definition with
        {
            Frame = frame,
            Overlays = overlays
        };

        static FrameInfoBar FitSide(FrameInfoBar bar, FrameSide side) =>
            side is FrameSide.Top or FrameSide.Bottom && bar.Span == PlacementSpan.Canvas ? bar with
            {
                Span = PlacementSpan.Photo
            } : bar;
    }

    public static TemplateDefinition ReplaceBar(this TemplateDefinition definition, string id, Func<InfoBar, InfoBar> map) =>
        definition.MapBars(bar => string.Equals(bar.Id, id, StringComparison.Ordinal) ? map(bar) : bar);
}
