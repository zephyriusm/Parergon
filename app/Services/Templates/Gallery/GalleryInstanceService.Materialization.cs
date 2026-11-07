using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates.Gallery;

public sealed partial class GalleryInstanceService {
    private sealed record BarGroup(InfoBarDefinition Original, InfoBarDefinition Materialized,
        string[] Placements, IReadOnlyDictionary<string, string> Nodes);

    private GalleryMaterialization Materialize(TemplateSnapshot snapshot, ImmutableArray<GalleryFieldOverride> overrides) {
        var definition = snapshot.Definition;
        foreach (var edit in overrides.Where(edit => edit.Target is TemplateCapabilityTarget)) {
            var policy = definition.Formatting;
            policy = edit.Property switch {
                "formatting.locale" => policy with { Locale = Typed<string>(edit.Value) },
                "formatting.cameraModelSymbols" => policy with { CameraModelSymbols = Typed<bool>(edit.Value) },
                "formatting.onMissing" => policy with { OnMissing = Typed<MissingValuePolicy>(edit.Value) },
                _ => throw new InvalidOperationException("Unsupported template field."),
            };
            definition = definition with { Formatting = policy };
        }
        definition = definition with { Placements = definition.Placements.Select(placement => {
            foreach (var edit in overrides.Where(edit => edit.Target is PlacementCapabilityTarget target && target.PlacementId == placement.PlacementId)) {
                placement = WritePlacement(placement, edit);
            }
            return placement;
        }).ToImmutableArray() };
        var nodeIds = ImmutableDictionary.CreateBuilder<GalleryNodeOccurrence, string>();
        var barIds = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        var usedIds = definition.InfoBars.Select(bar => bar.InfoBarId).Concat(definition.InfoBars.SelectMany(bar => Flatten(bar.Root)).Select(node => node.NodeId))
            .ToHashSet(StringComparer.Ordinal);
        var bars = new List<InfoBarDefinition>();
        var groups = new List<BarGroup>();
        foreach (var original in definition.InfoBars) {
            var appearances = definition.Placements.Where(placement => placement.InfoBarId == original.InfoBarId).ToArray();
            if (appearances.Length == 0) { bars.Add(original); continue; }
            var configurations = appearances.GroupBy(placement => Signature(placement.PlacementId), StringComparer.Ordinal)
                .OrderBy(group => group.Key.Length == 0 ? 0 : 1).ToArray();
            for (var index = 0; index < configurations.Length; index++) {
                var configuration = configurations[index];
                var placementIds = configuration.Select(placement => placement.PlacementId).ToArray();
                var clone = index != 0;
                var map = Flatten(original.Root).ToDictionary(node => node.NodeId,
                    node => clone ? Identity("node", node.NodeId, configuration.Key) : node.NodeId, StringComparer.Ordinal);
                var materialized = original with {
                    InfoBarId = clone ? Identity("bar", original.InfoBarId, configuration.Key) : original.InfoBarId,
                };
                var edits = overrides.Where(edit => Placement(edit.Target) == placementIds[0]).ToArray();
                foreach (var edit in edits.Where(edit => edit.Target is InfoBarCapabilityTarget)) {
                    materialized = materialized with { TextStyle = WriteStyle(materialized.TextStyle, edit.Property, edit.Value) };
                }
                materialized = materialized with { Root = Rewrite(original.Root, map, edits) };
                bars.Add(materialized);
                groups.Add(new(original, materialized, placementIds, map));
                foreach (var placementId in placementIds) {
                    barIds.Add(placementId, materialized.InfoBarId);
                    foreach (var (oldId, newId) in map) nodeIds.Add(new(placementId, oldId), newId);
                }
            }
        }
        definition = definition with {
            InfoBars = bars.ToImmutableArray(),
            Placements = definition.Placements.Select(placement => placement with { InfoBarId = barIds[placement.PlacementId] }).ToImmutableArray(),
        };
        var rules = new List<CapabilityRule>();
        foreach (var rule in snapshot.Capabilities.Rules) {
            if (rule.Target is NodeCapabilityTarget node) {
                var owner = snapshot.Definition.InfoBars.Single(bar => Flatten(bar.Root).Any(item => item.NodeId == node.NodeId));
                var matches = groups.Where(group => group.Original.InfoBarId == owner.InfoBarId
                    && (node.PlacementId is null || group.Placements.Contains(node.PlacementId, StringComparer.Ordinal))).ToArray();
                if (matches.Length == 0) rules.Add(rule);
                foreach (var match in matches) rules.Add(rule with { Target = node with { NodeId = match.Nodes[node.NodeId] } });
            } else if (rule.Target is InfoBarCapabilityTarget bar) {
                var matches = groups.Where(group => group.Original.InfoBarId == bar.InfoBarId
                    && (bar.PlacementId is null || group.Placements.Contains(bar.PlacementId, StringComparer.Ordinal))).ToArray();
                if (matches.Length == 0) rules.Add(rule);
                foreach (var match in matches) rules.Add(rule with { Target = bar with { InfoBarId = match.Materialized.InfoBarId } });
            } else rules.Add(rule);
        }
        return new(_serializer.CreateSnapshot(definition, snapshot.Capabilities with { Rules = rules.ToImmutableArray() }),
            nodeIds.ToImmutable(), barIds.ToImmutable());

        string Signature(string placementId) => string.Join("\n", overrides.Where(edit => Placement(edit.Target) == placementId)
            .Select(edit => (Key: edit.Target switch {
                NodeCapabilityTarget node => "node:" + node.NodeId + ":" + edit.Property,
                InfoBarCapabilityTarget bar => "bar:" + bar.InfoBarId + ":" + edit.Property,
                _ => throw new InvalidOperationException("Only occurrence fields can enter an InfoBar configuration."),
            }, Value: Convert.ToHexString(TemplateCanonicalJson.Encode(Element(edit.Value, edit.Property)))))
            .OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => item.Key.Length + ":" + item.Key + item.Value));

        string Identity(string kind, string original, string signature) {
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(kind + "\n" + original.Length + ":" + original + signature)));
            var id = "gallery.materialized." + hash;
            var suffix = 0;
            while (!usedIds.Add(id)) id = "gallery.materialized." + hash + "." + (++suffix).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return id;
        }
    }

    private static string? Placement(CapabilityTarget target) => target switch {
        NodeCapabilityTarget node => node.PlacementId,
        InfoBarCapabilityTarget bar => bar.PlacementId,
        _ => null,
    };

    private static DesignNode Rewrite(DesignNode original, IReadOnlyDictionary<string, string> ids, IReadOnlyList<GalleryFieldOverride> edits) {
        var node = original;
        foreach (var edit in edits.Where(edit => edit.Target is NodeCapabilityTarget target && target.NodeId == original.NodeId)) node = WriteNode(node, edit);
        node = node with { NodeId = ids[original.NodeId] };
        return node is ContainerNode container ? container with {
            Children = container.Children.Select(slot => slot with { Node = Rewrite(slot.Node, ids, edits) }).ToImmutableArray(),
        } : node;
    }

    private static InfoBarPlacement WritePlacement(InfoBarPlacement placement, GalleryFieldOverride edit) => edit.Property switch {
        "placement.thickness" => ((FramePlacement)placement) with { Thickness = Typed<AxisSize>(edit.Value) },
        "placement.width" => ((OverlayPlacement)placement) with { Width = Typed<AxisSize>(edit.Value) },
        "placement.height" => ((OverlayPlacement)placement) with { Height = Typed<AxisSize>(edit.Value) },
        "placement.anchor" => ((OverlayPlacement)placement) with { Anchor = Typed<OverlayAnchor>(edit.Value) },
        "placement.offset" => ((OverlayPlacement)placement) with { Offset = Typed<DesignOffset>(edit.Value) },
        "placement.reference" => ((OverlayPlacement)placement) with { Reference = Typed<OverlayReference>(edit.Value) },
        "placement.clip" => ((OverlayPlacement)placement) with { Clip = Typed<OverlayClip>(edit.Value) },
        "placement.inset" => placement with { Inset = Typed<Insets>(edit.Value) },
        "placement.emptyBehavior" => placement with { EmptyBehavior = Typed<EmptyBehavior>(edit.Value) },
        _ => throw new InvalidOperationException("Unsupported placement field."),
    };

    private static DesignNode WriteNode(DesignNode node, GalleryFieldOverride edit) {
        if (IsStyle(edit.Property)) return node with { TextStyle = WriteStyle(node.TextStyle, edit.Property, edit.Value) };
        return edit.Property switch {
            "text.content" => ((TextNode)node) with { Content = Typed<DesignTextContent>(edit.Value) },
            "node.enabled" => node with { Enabled = Typed<bool>(edit.Value) },
            "node.size.width" => node with { Size = (node.Size ?? new()) with { Width = Typed<AxisSize>(edit.Value) } },
            "node.size.height" => node with { Size = (node.Size ?? new()) with { Height = Typed<AxisSize>(edit.Value) } },
            "graphic.source" => ((LogoNode)node) with { Source = Typed<LogoSourceSpec>(edit.Value) },
            "graphic.assetId" => ((IconNode)node) with { AssetId = Typed<string>(edit.Value) },
            "graphic.tint" when node is LogoNode logo => logo with { Tint = Typed<GraphicTint>(edit.Value) },
            "graphic.tint" => ((IconNode)node) with { Tint = Typed<GraphicTint>(edit.Value) },
            "graphic.opacity" when node is LogoNode logo => logo with { Opacity = Typed<double>(edit.Value) },
            "graphic.opacity" => ((IconNode)node) with { Opacity = Typed<double>(edit.Value) },
            "container.padding" => ((ContainerNode)node) with { Padding = Typed<Insets>(edit.Value) },
            "container.background" => ((ContainerNode)node) with { Background = Typed<BackgroundSpec>(edit.Value) },
            "container.border" => ((ContainerNode)node) with { Border = Typed<ContainerBorder>(edit.Value) },
            "container.radius" => ((ContainerNode)node) with { Radius = Typed<double>(edit.Value) },
            "stack.gap" => ((ContainerNode)node) with { Layout = ((StackLayout)((ContainerNode)node).Layout) with { Gap = Typed<double>(edit.Value) } },
            "stack.separator" => ((ContainerNode)node) with { Layout = ((StackLayout)((ContainerNode)node).Layout) with { Separator = Typed<SeparatorSpec>(edit.Value) } },
            "stack.direction" => ((ContainerNode)node) with { Layout = ((StackLayout)((ContainerNode)node).Layout) with { Direction = Typed<StackDirection>(edit.Value) } },
            "stack.crossAlign" => ((ContainerNode)node) with { Layout = ((StackLayout)((ContainerNode)node).Layout) with { CrossAlign = Typed<CrossAlignment>(edit.Value) } },
            _ => throw new InvalidOperationException("Unsupported node field."),
        };
    }
}
