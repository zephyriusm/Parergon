using System.Collections.Immutable;
using System.Collections.ObjectModel;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

public sealed record StudioDesignInspectorCandidate(TemplateDefinition Definition,
    TemplateCapabilities Capabilities, TemplateEntryMetadata Metadata);

/// <summary>Scopes typed property groups to the current selection and merges only buffered changes.</summary>
public sealed class StudioDesignInspectorViewModel : ViewModelBase {
    public const string InputPrefix = "studio.design.";
    private readonly string? _nodeId;
    private readonly string? _placementId;
    private readonly string? _infoBarId;
    private readonly Dictionary<string, StudioPropertyEditorViewModel> _editors = new(StringComparer.Ordinal);

    public StudioDesignInspectorViewModel(TemplateDefinition definition, TemplateCapabilities capabilities,
        TemplateEntryMetadata metadata, string? selectedNodeId, string? selectedPlacementId,
        Action<string, string, string> setInput, IReadOnlyDictionary<string, string>? inputs = null) {
        _nodeId = selectedNodeId;
        _placementId = selectedPlacementId;
        var context = new StudioPropertyContext(definition);
        Add("template", "Template / 模板设计", typeof(TemplateDefinition), definition,
            property => property.Name is not (nameof(TemplateDefinition.FormatVersion) or nameof(TemplateDefinition.InfoBars) or nameof(TemplateDefinition.Placements)));
        Add("metadata", "Library details / 模板信息", typeof(TemplateEntryMetadata), metadata,
            property => property.Name is nameof(TemplateEntryMetadata.Name) or nameof(TemplateEntryMetadata.Description)
                or nameof(TemplateEntryMetadata.Tags) or nameof(TemplateEntryMetadata.Category));
        var placement = definition.Placements.FirstOrDefault(placement => placement.PlacementId == selectedPlacementId);
        var bar = selectedNodeId is null ? definition.InfoBars.FirstOrDefault(bar => bar.InfoBarId == placement?.InfoBarId)
            : definition.InfoBars.FirstOrDefault(bar => Nodes(bar.Root).Any(node => node.NodeId == selectedNodeId));
        _infoBarId = bar?.InfoBarId;
        if (bar is not null) {
            Add("infoBar." + bar.InfoBarId, "InfoBar / 内容栏", typeof(InfoBarDefinition), bar,
                property => property.Name is not (nameof(InfoBarDefinition.InfoBarId) or nameof(InfoBarDefinition.Root)));
            var node = Nodes(bar.Root).FirstOrDefault(node => node.NodeId == selectedNodeId);
            if (node is not null) {
                Add("node." + node.NodeId, "Selected node / 当前节点", typeof(DesignNode), node,
                    property => property.Name is not (nameof(DesignNode.NodeId) or nameof(ContainerNode.Children))
                        && (node.NodeId != bar.Root.NodeId || property.Name != nameof(DesignNode.Size)), fixedKind: true);
                var slot = FindSlot(bar.Root, node.NodeId);
                if (slot is not null) Add("childLayout." + node.NodeId, "Parent layout slot / 父布局位置", typeof(ChildLayout), slot.Layout);
            }
        }
        if (placement is not null) Add("placement." + placement.PlacementId, "Selected placement / 当前放置", typeof(InfoBarPlacement), placement,
            property => property.Name is not (nameof(InfoBarPlacement.PlacementId) or nameof(InfoBarPlacement.InfoBarId)), fixedKind: true);
        Add("capabilities", "Gallery editing policy / Gallery 编辑能力", typeof(TemplateCapabilities), capabilities,
            property => property.Name != nameof(TemplateCapabilities.FormatVersion));

        void Add(string key, string label, Type type, object value, Func<System.Reflection.PropertyInfo, bool>? include = null, bool fixedKind = false) {
            StudioPropertyEditorViewModel? editor = null;
            editor = new(key, label, type, value, context,
                () => setInput(InputPrefix + key, editor!.SerializeState(), editor.OriginalState), include: include, fixedKind: fixedKind);
            if (inputs is not null && inputs.TryGetValue(InputPrefix + key, out var buffered)) editor.RestoreState(buffered);
            _editors.Add(key, editor);
            Sections.Add(editor);
        }
    }

    public ObservableCollection<StudioPropertyEditorViewModel> Sections { get; } = [];
    public bool HasChanges => Sections.Any(section => section.HasChanges);
    public StudioPropertyEditorViewModel? FindSection(string key) => _editors.GetValueOrDefault(key);

    public StudioDesignInspectorCandidate BuildCandidate(TemplateDefinition definition,
        TemplateCapabilities capabilities, TemplateEntryMetadata metadata) {
        definition = (TemplateDefinition)_editors["template"].BuildValue(definition)!;
        metadata = (TemplateEntryMetadata)_editors["metadata"].BuildValue(metadata)!;
        capabilities = (TemplateCapabilities)_editors["capabilities"].BuildValue(capabilities)!;
        if (_infoBarId is not null && _editors.TryGetValue("infoBar." + _infoBarId, out var barEditor) && barEditor.HasChanges) {
            definition = definition with { InfoBars = definition.InfoBars.Select(bar => bar.InfoBarId == _infoBarId
                ? (InfoBarDefinition)barEditor.BuildValue(bar)! : bar).ToImmutableArray() };
        }
        if (_placementId is not null && _editors.TryGetValue("placement." + _placementId, out var placementEditor) && placementEditor.HasChanges) {
            definition = definition with { Placements = definition.Placements.Select(placement => placement.PlacementId == _placementId
                ? (InfoBarPlacement)placementEditor.BuildValue(placement)! : placement).ToImmutableArray() };
        }
        if (_nodeId is not null && _editors.TryGetValue("node." + _nodeId, out var nodeEditor) && nodeEditor.HasChanges) {
            definition = definition with { InfoBars = definition.InfoBars.Select(bar => bar with {
                Root = ReplaceNode(bar.Root, _nodeId, node => (DesignNode)nodeEditor.BuildValue(node)!),
            }).ToImmutableArray() };
        }
        if (_nodeId is not null && _editors.TryGetValue("childLayout." + _nodeId, out var slotEditor) && slotEditor.HasChanges) {
            definition = definition with { InfoBars = definition.InfoBars.Select(bar => bar with {
                Root = ReplaceSlot(bar.Root, _nodeId, slot => slot with { Layout = (ChildLayout)slotEditor.BuildValue(slot.Layout)! }),
            }).ToImmutableArray() };
        }
        return new(definition, capabilities, metadata);
    }

    private static IEnumerable<DesignNode> Nodes(DesignNode node) {
        yield return node;
        if (node is ContainerNode container) foreach (var slot in container.Children) foreach (var child in Nodes(slot.Node)) yield return child;
    }

    private static ChildSlot? FindSlot(DesignNode node, string id) {
        if (node is not ContainerNode container) return null;
        foreach (var child in container.Children) {
            if (child.Node.NodeId == id) return child;
            var found = FindSlot(child.Node, id);
            if (found is not null) return found;
        }
        return null;
    }

    private static DesignNode ReplaceNode(DesignNode node, string id, Func<DesignNode, DesignNode> edit) => node.NodeId == id ? edit(node)
        : node is ContainerNode container ? container with {
            Children = container.Children.Select(slot => slot with { Node = ReplaceNode(slot.Node, id, edit) }).ToImmutableArray(),
        } : node;

    private static DesignNode ReplaceSlot(DesignNode node, string id, Func<ChildSlot, ChildSlot> edit) => node is ContainerNode container ? container with {
        Children = container.Children.Select(slot => slot.Node.NodeId == id ? edit(slot)
            : slot with { Node = ReplaceSlot(slot.Node, id, edit) }).ToImmutableArray(),
    } : node;
}
