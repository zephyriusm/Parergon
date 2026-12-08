using System.Collections.ObjectModel;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels.Studio;

public sealed class StudioNodeViewModel
{
    private readonly ILocalizationService _localization;

    private readonly Func<DesignNode, string>? _name;
    private readonly string?                   _rootName;

    /// <param name="name">Names an object the way Gallery does (“Logo”, “Model”); null keeps the kind-based name.</param>
    /// <param name="rootName">The info bar's name, such as “Bottom info bar”.</param>
    internal StudioNodeViewModel(DesignNode node, string infoBarId, string? parentNodeId, int index,
        ILocalizationService localization, Func<DesignNode, string>? name = null, string? rootName = null)
    {
        _localization = localization;
        _name         = name;
        _rootName     = rootName;
        Node          = node;
        InfoBarId     = infoBarId;
        ParentNodeId  = parentNodeId;
        Index         = index;
        if (node is ContainerNode container)
        {
            for (var i = 0; i < container.Children.Length; i++)
            {
                Children.Add(new StudioNodeViewModel(container.Children[i].Node, infoBarId, node.NodeId, i,
                    localization, name));
            }
        }
    }

    public DesignNode Node
    {
        get;
    }

    public string NodeId => Node.NodeId;

    public string InfoBarId
    {
        get;
    }

    public string? ParentNodeId
    {
        get;
    }

    public int Index
    {
        get;
    }

    public bool IsRoot      => ParentNodeId is null;
    public bool IsCard      => Node is ContainerNode { AsCard: true };
    public bool IsContainer => Node is ContainerNode;

    /// <summary>The outline's name: the info bar for a root, otherwise the name Gallery gives the object.</summary>
    public string Name
    {
        get
        {
            if (IsRoot)
            {
                return !string.IsNullOrWhiteSpace(Node.DisplayName)
                    ? Node.DisplayName
                    : _rootName ?? _localization.Get("Studio_InfoBar", "Info bar");
            }

            if (_name is not null)
            {
                return _name(Node);
            }

            return !string.IsNullOrWhiteSpace(Node.DisplayName) ? Node.DisplayName : KindLabel;
        }
    }

    /// <summary>What the object is: card, container, text, logo…</summary>
    public string KindLabel
    {
        get
        {
            if (IsRoot)
            {
                return _localization.Get("Studio_InfoBar", "Info bar");
            }

            var kind = IsCard ? "Card" : Node.GetType().Name.Replace("Node", "", StringComparison.Ordinal);
            return _localization.Get("Studio_Node" + kind, kind);
        }
    }

    public string DisplayName => Name + " · " + KindLabel;

    public ObservableCollection<StudioNodeViewModel> Children
    {
        get;
    } = [];
}
