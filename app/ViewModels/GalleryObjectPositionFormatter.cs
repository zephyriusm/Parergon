using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels;

/// <summary>Describes declared layout slots, independently of metadata visibility and text wrapping.</summary>
internal sealed class GalleryObjectPositionFormatter(TemplateDefinition definition, ILocalizationService localization) {
    private sealed record PathStep(ContainerNode Parent, ChildSlot Slot, int Index);

    public static string Format(TemplateDefinition? definition, CapabilityTarget target, ILocalizationService localization) {
        if (target is TemplateCapabilityTarget) return localization.Get("Gallery_ObjectTemplate", "Template");
        if (definition is null) return localization.Get("Gallery_PositionUnplaced", "Unplaced content");
        return new GalleryObjectPositionFormatter(definition, localization).Describe(target);
    }

    /// <summary>The frame edge or overlay an object sits in, used to group inspector cards.</summary>
    public static string FormatRegion(TemplateDefinition? definition, CapabilityTarget target, ILocalizationService localization) {
        if (target is TemplateCapabilityTarget) return localization.Get("Gallery_ObjectTemplate", "Template");
        if (definition is null) return localization.Get("Gallery_PositionUnplaced", "Unplaced content");
        var formatter = new GalleryObjectPositionFormatter(definition, localization);
        var placements = formatter.Placements(target);
        return placements.Length == 0 ? formatter.Text("Gallery_PositionUnplaced", "Unplaced content")
            : string.Join(" / ", placements.Select(formatter.PlacementName).Distinct());
    }

    private InfoBarPlacement[] Placements(CapabilityTarget target) {
        var placementId = target switch {
            NodeCapabilityTarget node => node.PlacementId,
            InfoBarCapabilityTarget bar => bar.PlacementId,
            PlacementCapabilityTarget placement => placement.PlacementId,
            _ => null,
        };
        var infoBar = target switch {
            NodeCapabilityTarget node => definition.InfoBars.FirstOrDefault(bar => FindPath(bar.Root, node.NodeId) is not null),
            InfoBarCapabilityTarget bar => definition.InfoBars.FirstOrDefault(item => item.InfoBarId == bar.InfoBarId),
            PlacementCapabilityTarget => definition.InfoBars.FirstOrDefault(bar => definition.Placements.Any(
                placement => placement.PlacementId == placementId && placement.InfoBarId == bar.InfoBarId)),
            _ => null,
        };
        return infoBar is null ? [] : definition.Placements.Where(placement => placement.InfoBarId == infoBar.InfoBarId
            && (placementId is null || placement.PlacementId == placementId)).ToArray();
    }

    private string Describe(CapabilityTarget target) {
        var placementId = target switch {
            NodeCapabilityTarget node => node.PlacementId,
            InfoBarCapabilityTarget bar => bar.PlacementId,
            PlacementCapabilityTarget placement => placement.PlacementId,
            _ => null,
        };
        var infoBar = target switch {
            NodeCapabilityTarget node => definition.InfoBars.FirstOrDefault(bar => FindPath(bar.Root, node.NodeId) is not null),
            InfoBarCapabilityTarget bar => definition.InfoBars.FirstOrDefault(item => item.InfoBarId == bar.InfoBarId),
            PlacementCapabilityTarget => definition.InfoBars.FirstOrDefault(bar => definition.Placements.Any(
                placement => placement.PlacementId == placementId && placement.InfoBarId == bar.InfoBarId)),
            _ => null,
        };
        if (infoBar is null) return Text("Gallery_PositionUnplaced", "Unplaced content");
        IReadOnlyList<string> relative = target is NodeCapabilityTarget nodeTarget
            ? NodePath(infoBar.Root, nodeTarget.NodeId) : [];
        var placements = definition.Placements.Where(placement => placement.InfoBarId == infoBar.InfoBarId
            && (placementId is null || placement.PlacementId == placementId)).ToArray();
        if (placements.Length == 0) return Text("Gallery_PositionUnplaced", "Unplaced content");
        return string.Join(" / ", placements.Select(placement => string.Join(" · ",
            new[] { PlacementName(placement) }.Concat(relative))));
    }

    private IReadOnlyList<string> NodePath(DesignNode root, string nodeId) {
        var path = FindPath(root, nodeId);
        if (path is null) return [];
        var parts = new List<string>();
        if (root.NodeId != nodeId && !string.IsNullOrWhiteSpace(root.DisplayName)) parts.Add(root.DisplayName);
        int? precedingRow = null;
        for (var index = 0; index < path.Count; index++) {
            var step = path[index];
            // A named ancestor is a user-authored region. The target's own name
            // already appears in its card heading, so keep its structural slot.
            if (step.Slot.Node is ContainerNode named && named.NodeId != nodeId && !string.IsNullOrWhiteSpace(named.DisplayName)) {
                parts.Add(named.DisplayName);
                precedingRow = null;
                continue;
            }
            if (step.Parent.Layout is StackLayout { Direction: StackDirection.Vertical }) {
                precedingRow = step.Index + 1;
                parts.Add(Number("Gallery_PositionRow", "Row {0}", precedingRow));
            } else if (step.Parent.Layout is StackLayout horizontal) {
                var isRow = index > 0 && path[index - 1].Parent.Layout is StackLayout { Direction: StackDirection.Vertical };
                if (isRow && precedingRow is { } row) {
                    parts[^1] = Number("Gallery_PositionRowItem", "Row {0}, item {1}", row, step.Index + 1);
                } else {
                    parts.Add(isRow ? Number("Gallery_PositionItem", "Item {0}", step.Index + 1) : HorizontalSlot(step, horizontal));
                }
                precedingRow = null;
            } else if (step.Parent.Layout is GridLayout) {
                parts.Add(step.Slot.Layout.Row is { } row && step.Slot.Layout.Column is { } column
                    ? Number("Gallery_PositionCell", "Row {0}, column {1}", row + 1, column + 1)
                    : Number("Gallery_PositionItem", "Item {0}", step.Index + 1));
                precedingRow = null;
            }
        }
        return parts;
    }

    private string HorizontalSlot(PathStep step, StackLayout layout) {
        var label = AutomaticHorizontalSlot(step, layout);
        var repeated = step.Parent.Children.Select((slot, index) => new PathStep(step.Parent, slot, index))
            .Where(item => item.Slot.Node is not ContainerNode named || string.IsNullOrWhiteSpace(named.DisplayName))
            .Count(item => AutomaticHorizontalSlot(item, layout) == label) > 1;
        return repeated ? label + " · " + Number("Gallery_PositionColumn", "Column {0}", step.Index + 1) : label;
    }

    private string AutomaticHorizontalSlot(PathStep step, StackLayout layout) {
        var children = step.Parent.Children;
        var node = step.Slot.Node;
        var information = node is ContainerNode && ContainsText(node);
        var beforeFill = children.Take(step.Index).Any(slot => slot.Node.Size?.Width is FillAxisSize);
        var afterFill = children.Skip(step.Index + 1).Any(slot => slot.Node.Size?.Width is FillAxisSize);
        if (node.Size?.Width is FillAxisSize && node is ContainerNode { Layout: StackLayout { Direction: StackDirection.Vertical } column }) {
            return column.CrossAlign switch {
                CrossAlignment.Start => Text("Gallery_PositionLeftInformation", "Left information"),
                CrossAlignment.End => Text("Gallery_PositionRightInformation", "Right information"),
                CrossAlignment.Center => Text("Gallery_PositionCenterInformation", "Center information"),
                _ => Number("Gallery_PositionColumn", "Column {0}", step.Index + 1),
            };
        }
        if (step.Index == 0 && (layout.MainAlign == MainAlignment.Start || afterFill)) {
            return information ? Text("Gallery_PositionLeftInformation", "Left information") : Text("Gallery_PositionLeftEnd", "Left end");
        }
        if (step.Index == children.Length - 1 && (layout.MainAlign == MainAlignment.End || beforeFill)) {
            return information ? Text("Gallery_PositionRightInformation", "Right information") : Text("Gallery_PositionRightEnd", "Right end");
        }
        if (children.Length == 1 && layout.MainAlign == MainAlignment.Center) {
            return information ? Text("Gallery_PositionCenterInformation", "Center information") : Text("Gallery_PositionCenter", "Center");
        }
        return Number(node is ContainerNode ? "Gallery_PositionColumn" : "Gallery_PositionItem",
            node is ContainerNode ? "Column {0}" : "Item {0}", step.Index + 1);
    }

    private string PlacementName(InfoBarPlacement placement) {
        var label = PlacementRegion(placement);
        if (definition.Placements.Count(item => PlacementRegion(item) == label) > 1) {
            var index = definition.Placements.IndexOf(placement);
            label += " · " + Number("Gallery_PositionPlacementNumber", "Placement {0}", index + 1);
        }
        return label;
    }

    private string PlacementRegion(InfoBarPlacement placement) {
        if (placement is not OverlayPlacement overlay) return FramePosition(placement.PlacementId);
        var region = overlay.Reference switch {
            CanvasOverlayReference => Text("Gallery_PositionCanvasOverlay", "Canvas overlay"),
            FramePlacementOverlayReference reference => Number("Gallery_PositionBarOverlay", "Overlay on {0}", FramePosition(reference.PlacementId)),
            _ => Text("Gallery_PositionOverlay", "Over photo"),
        };
        return region + " · " + Text("OverlayPosition_" + overlay.Anchor, overlay.Anchor.ToString());
    }

    private string FramePosition(string placementId) {
        var frame = definition.Frame;
        if (frame.Top is InfoBarFrameEdge top && top.PlacementId == placementId) return Text("Gallery_PositionTopBar", "Top bar");
        if (frame.Bottom is InfoBarFrameEdge bottom && bottom.PlacementId == placementId) return Text("Gallery_PositionBottomBar", "Bottom bar");
        if (frame.Left is InfoBarFrameEdge left && left.PlacementId == placementId) return Text("Gallery_PositionLeftBar", "Left bar");
        if (frame.Right is InfoBarFrameEdge right && right.PlacementId == placementId) return Text("Gallery_PositionRightBar", "Right bar");
        return Text("Gallery_PositionUnplaced", "Unplaced content");
    }

    private static List<PathStep>? FindPath(DesignNode node, string nodeId) {
        if (node.NodeId == nodeId) return [];
        if (node is not ContainerNode container) return null;
        for (var index = 0; index < container.Children.Length; index++) {
            var slot = container.Children[index];
            if (FindPath(slot.Node, nodeId) is not { } path) continue;
            path.Insert(0, new(container, slot, index));
            return path;
        }
        return null;
    }

    private static bool ContainsText(DesignNode node) => node is TextNode
        || node is ContainerNode container && container.Children.Any(slot => ContainsText(slot.Node));
    private string Text(string key, string fallback) => localization.Get(key, fallback);
    private string Number(string key, string fallback, params object?[] values) =>
        string.Format(localization.Culture, Text(key, fallback), values);
}
