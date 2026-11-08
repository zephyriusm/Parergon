using System.Collections.ObjectModel;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels;

public sealed class StudioNodeViewModel {
    private readonly ILocalizationService _localization;

    internal StudioNodeViewModel(DesignNode node, string infoBarId, string? parentNodeId, int index,
        ILocalizationService localization) {
        _localization = localization;
        Node = node;
        InfoBarId = infoBarId;
        ParentNodeId = parentNodeId;
        Index = index;
        if (node is ContainerNode container) {
            for (var i = 0; i < container.Children.Length; i++) {
                Children.Add(new StudioNodeViewModel(container.Children[i].Node, infoBarId, node.NodeId, i, localization));
            }
        }
    }

    public DesignNode Node { get; }
    public string NodeId => Node.NodeId;
    public string InfoBarId { get; }
    public string? ParentNodeId { get; }
    public int Index { get; }
    public bool IsRoot => ParentNodeId is null;
    public string DisplayName {
        get {
            var kind = Node is ContainerNode { AsCard: true } ? "Card" : Node.GetType().Name.Replace("Node", "", StringComparison.Ordinal);
            var label = _localization.Get("Studio_Node" + kind, kind);
            if (!string.IsNullOrWhiteSpace(Node.DisplayName)) {
                return IsRoot ? _localization.Get("Studio_InfoBar", "Info bar") + " · " + Node.DisplayName
                    : Node.DisplayName + " · " + label;
            }
            if (IsRoot) return _localization.Get("Studio_InfoBar", "Info bar") + " · " + label;
            if (Node is TextNode text) {
                var summary = string.Join(text.Content.Separator, text.Content.Segments.Select(segment =>
                    segment is LiteralSegment literal ? literal.Value : segment is MetadataBinding metadata ? "{" + metadata.Field + "}" : ""));
                if (summary.Length > 28) summary = summary[..28] + "…";
                if (summary.Length != 0) label += " · " + summary;
            }
            return label;
        }
    }
    public ObservableCollection<StudioNodeViewModel> Children { get; } = [];
}
