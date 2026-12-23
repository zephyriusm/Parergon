using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>A container marked "as card" gathers the objects inside it into one Gallery card.</summary>
public static class GalleryCompositeCard
{
    /// <summary>The card container holding (or being) the node, if any.</summary>
    public static ContainerNode? CardOf(TemplateDefinition? definition, string nodeId)
    {
        if (definition is null)
        {
            return null;
        }

        foreach (var bar in definition.InfoBars)
        {
            if (Path(bar.Root, nodeId) is { } path)
            {
                return path.OfType<ContainerNode>().FirstOrDefault(container => container.AsCard);
            }
        }

        return null;
    }

    /// <summary>The card a field's object belongs to: its card container, or the object itself.</summary>
    public static CapabilityTarget CardTarget(TemplateDefinition? definition, CapabilityTarget target) =>
        target is NodeCapabilityTarget node && CardOf(definition, node.NodeId) is { } card
            ? node with { NodeId = card.NodeId }
            : target;

    private static List<DesignNode>? Path(DesignNode node, string nodeId)
    {
        if (node.NodeId == nodeId)
        {
            return [node];
        }

        if (node is not ContainerNode container)
        {
            return null;
        }

        foreach (var child in container.Children)
        {
            if (Path(child.Node, nodeId) is { } path)
            {
                path.Insert(0, node);
                return path;
            }
        }

        return null;
    }
}

/// <summary>
/// A composite card: each row is the card of one object inside the container. Merged, the
/// rows show only their content and share the container's text style and arrangement; split,
/// each row opens as its own card for adjustments that apply to that row alone.
/// </summary>
public sealed partial class GalleryObjectCardViewModel
{
    private IReadOnlyList<GalleryObjectCardViewModel> _rows = [];
    private bool                                      _isSplit;

    public IReadOnlyList<GalleryObjectCardViewModel> Rows        => _rows;
    public bool                                      IsComposite => _rows.Count != 0;

    /// <summary>The composite card this card is a row of.</summary>
    public GalleryObjectCardViewModel? Parent
    {
        get;
        private set;
    }

    public bool IsRow => Parent is not null;

    public bool IsSplit
    {
        get => _isSplit;
        set
        {
            if (!IsComposite || !SetProperty(ref _isSplit, value))
            {
                return;
            }

            if (!value)
            {
                foreach (var row in _rows)
                {
                    row.IsExpanded = false;
                }
            }

            UpdateRowLabels();
            foreach (var name in new[] { nameof(MergedRows), nameof(SplitRows), nameof(SplitLabel), nameof(RowsTitle) })
            {
                OnPropertyChanged(name);
            }
        }
    }

    public RelayCommand ToggleSplitCommand
    {
        get;
        private set;
    } = null!;

    /// <summary>Only the current mode's list is realized, so a row's editors are never drawn twice.</summary>
    public IReadOnlyList<GalleryObjectCardViewModel> MergedRows => IsComposite && !IsSplit ? _rows : [];

    public IReadOnlyList<GalleryObjectCardViewModel> SplitRows => IsComposite && IsSplit ? _rows : [];

    public string SplitLabel =>
        IsSplit ? Text("Gallery_CardMerge", "Adjust together") : Text("Gallery_CardSplit", "Adjust each");

    public string RowsTitle => IsSplit ? Text("Gallery_CardRows", "Items") : Text("Gallery_ObjectContent", "Content");

    /// <summary>The shared text style is titled only on a composite card, where each row has its own too.</summary>
    public bool ShowSharedTypographyTitle => IsComposite && HasTypographyBlock;

    /// <summary>What a merged row shows: its text, or its logo.</summary>
    public GalleryFieldEditorViewModel? RowEditor => ContentField ?? PrimaryLogoField ?? GraphicField;

    /// <summary>This card's own fields and those of its rows.</summary>
    public IReadOnlyList<GalleryFieldEditorViewModel> CardFields =>
        _rows.Count == 0 ? Fields : [.. Fields, .. _rows.SelectMany(row => row.CardFields)];

    private void InitializeComposite(IReadOnlyList<GalleryObjectCardViewModel>? rows)
    {
        ToggleSplitCommand = new RelayCommand(() => IsSplit = !IsSplit, () => IsComposite);
        if (rows is not { Count: > 0 })
        {
            return;
        }

        _rows = rows;
        foreach (var row in rows)
        {
            row.Parent          =  this;
            row.PropertyChanged += OnRowChanged;
        }

        UpdateRowLabels();
    }

    /// <summary>合并模式下按行名标注文本输入，同卡片内出现重名行时自动加序号消歧；拆分模式下还原字段默认标签。</summary>
    private void UpdateRowLabels()
    {
        if (IsSplit)
        {
            foreach (var row in _rows)
            {
                if (row.ContentField is { } content)
                {
                    content.LabelOverride = null;
                }
            }

            return;
        }

        var totals = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in _rows.Where(row => row.ContentField is not null))
        {
            var name = row.Name;
            totals[name] = totals.GetValueOrDefault(name) + 1;
        }

        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in _rows)
        {
            if (row.ContentField is not { } content)
            {
                continue;
            }

            var name = row.Name;
            if (totals.GetValueOrDefault(name) > 1)
            {
                var index = seen.GetValueOrDefault(name) + 1;
                seen[name]            = index;
                content.LabelOverride = $"{name} {index}";
            }
            else
            {
                content.LabelOverride = name;
            }
        }
    }

    /// <summary>One row is open at a time, like the cards around it.</summary>
    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not GalleryObjectCardViewModel row)
        {
            return;
        }

        if (e.PropertyName is nameof(Name) or nameof(IconKind))
        {
            UpdateRowLabels();
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(IconKind));
            return;
        }

        if (e.PropertyName == nameof(Summary))
        {
            OnPropertyChanged(nameof(Summary));
            return;
        }

        if (e.PropertyName != nameof(IsExpanded) || !row.IsExpanded)
        {
            return;
        }

        foreach (var other in _rows)
        {
            if (!ReferenceEquals(other, row))
            {
                other.IsExpanded = false;
            }
        }
    }

    /// <summary>根据各子行的实时内容计算复合卡片的统一语义分类（标题与图标）。</summary>
    private GalleryCardNames.CardClassification CompositeClassification()
    {
        var entries = _rows.Select(row =>
        {
            var node = row.Target is NodeCapabilityTarget target ? FindNode(target.NodeId) : null;
            return new GalleryCardNames.CompositeEntry(
                node,
                row.LiveTextContent,
                row._logoGroup is not null,
                string.IsNullOrWhiteSpace(node?.DisplayName) ? null : node.DisplayName);
        });
        return GalleryCardNames.ClassifyComposite(entries, _localization, _definition);
    }

    /// <summary>The card's name when the template gives none, read from its rows.</summary>
    private string CompositeName() => CompositeClassification().Name
                                      ?? string.Join(" · ", _rows.Select(row => row.Name).Distinct());

    /// <summary>复合卡片的语义图标，随各子行实时内容更新。</summary>
    private GalleryCardIconKind CompositeIcon() => CompositeClassification().IconKind;

    /// <summary>Each row's value on this photo: "ILCE-7M4 / FE 24-70mm F2.8 GM II".</summary>
    private string? CompositePreview
    {
        get
        {
            var parts = _rows.Select(row => row.ContentPreview ?? row.GraphicPreview)
                .Where(part => !string.IsNullOrWhiteSpace(part)).ToArray();
            return parts.Length == 0 ? null : string.Join(" / ", parts);
        }
    }

    private void DisposeRows()
    {
        foreach (var row in _rows)
        {
            row.PropertyChanged -= OnRowChanged;
            row.Dispose();
        }
    }
}

public sealed partial class GalleryObjectCardViewModel
{
    /// <summary>Cross alignment reads "left/center/right" for rows and "top/middle/bottom" for one line.</summary>
    private void UpdateCrossAxis()
    {
        if (Fields.FirstOrDefault(editor => editor.Field.Rule.Property == "stack.crossAlign") is not { } cross)
        {
            return;
        }

        var direction = Fields.FirstOrDefault(editor => editor.Field.Rule.Property == "stack.direction")?.ChoiceValue
                        ?? (Target is NodeCapabilityTarget target && FindNode(target.NodeId) is ContainerNode
                        {
                            Layout: StackLayout stack
                        }
                            ? stack.Direction.ToString()
                            : null);
        cross.CrossAxisHorizontal = direction != nameof(StackDirection.Horizontal);
    }
}
