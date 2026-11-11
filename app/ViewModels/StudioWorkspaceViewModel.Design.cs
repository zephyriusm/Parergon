using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

/// <summary>
/// The inspector for the selected object, grouped like a Gallery card: content, text style,
/// arrangement, then box · size · position and the raw “Advanced” properties.
/// </summary>
public sealed partial class StudioWorkspaceViewModel {
    private readonly Services.Fonts.FontRegistry? _fonts;
    private StudioTextStyleEditorViewModel? _textStyleEditor;
    private IReadOnlyList<StudioPropertyOption>? _familyOptions;
    private int _selectedInspectorTab;
    private IReadOnlyList<StudioPropertyEditorViewModel> _contentEditors = [];
    private IReadOnlyList<StudioPropertyEditorViewModel> _boxEditors = [];

    /// <summary>Font, weight, italic, size, colour, alignment and line height of the selected text or container.</summary>
    public StudioTextStyleEditorViewModel? TextStyleEditor => _textStyleEditor;
    public bool HasTextStyle => _textStyleEditor is not null;
    /// <summary>The selected object as the inspector heads it: “Model · Card”.</summary>
    public string InspectorTitle => SelectedNode is { } node ? node.Name + " · " + node.KindLabel
        : IsCanvasSelected ? Text("Studio_CanvasNode", "Canvas & frame") : "";
    public bool HasInspectorTitle => InspectorTitle.Length != 0;
    /// <summary>The inspector has a single design page; the index is kept for callers that reset it.</summary>
    public int SelectedInspectorTab { get => _selectedInspectorTab; set => SetProperty(ref _selectedInspectorTab, value); }
    /// <summary>What a logo or graphic shows; text content has its own fields.</summary>
    public IReadOnlyList<StudioPropertyEditorViewModel> ContentEditors => _contentEditors;
    public bool HasContentEditors => _contentEditors.Count != 0;
    public bool HasContentGroup => NodeEditor?.IsText == true;
    /// <summary>Size, padding, background, border, corner radius, visibility and the slot in the parent.</summary>
    public IReadOnlyList<StudioPropertyEditorViewModel> BoxEditors => _boxEditors;
    public bool HasBoxEditors => _boxEditors.Count != 0;

    private StudioObjectPanelViewModel? _objectPanel;
    private IReadOnlyList<StudioPropertyOption>? _logoOptions;

    /// <summary>The selected object's own short panel: what an author sets for an object of its kind.</summary>
    public StudioObjectPanelViewModel? ObjectPanel => _objectPanel;

    private IReadOnlyList<StudioPropertyOption> LogoOptions => _logoOptions ??= _logos is null ? []
        : [.. _logos.Resources.Where(resource => resource.IsAvailable).Select(resource => new StudioPropertyOption(resource.Id, resource.DisplayName))];

    private void RefreshObjectPanel(StudioNodeViewModel? node) {
        var buffered = node is not null && _activeDraft?.InputBuffers.Keys.Any(key =>
            key.StartsWith(StudioObjectPanelViewModel.InputPrefix + node.NodeId + ".", StringComparison.Ordinal)) == true;
        if (node is null) _objectPanel = null;
        else if (buffered || _objectPanel?.TryRebase(node.Node) != true) {
            _objectPanel = new StudioObjectPanelViewModel(node.Node, LogoOptions, SetInput, _activeDraft?.InputBuffers, _localization);
        }
        OnPropertyChanged(nameof(ObjectPanel));
    }

    private IReadOnlyList<StudioPropertyOption> FamilyOptions => _familyOptions ??= _fonts is null ? []
        : [.. GalleryFieldEditorViewModel.FontFamilyOptionsFor(_fonts.Resources.Where(resource => resource.IsAvailable))
            .Select(option => new StudioPropertyOption(option.Value, option.Label))];

    private void RefreshTextStyleEditor(StudioNodeViewModel? node) {
        var styled = node?.Node is TextNode or ContainerNode;
        var buffered = node is not null && _activeDraft?.InputBuffers.ContainsKey(StudioTextStyleEditorViewModel.InputPrefix + node.NodeId) == true;
        if (!styled) _textStyleEditor = null;
        else if (buffered || _textStyleEditor?.TryRebase(node!.Node) != true) {
            _textStyleEditor = new StudioTextStyleEditorViewModel(node!.Node, FamilyOptions, SetInput, _activeDraft?.InputBuffers, _localization);
        }
        OnPropertyChanged(nameof(TextStyleEditor));
        OnPropertyChanged(nameof(HasTextStyle));
    }

    /// <summary>Picks the design tab's groups out of the inspector's editors, so both edit the same values.</summary>
    private void RefreshDesignTab() {
        var section = SelectedNode is { } node ? _designInspector?.FindSection("node." + node.NodeId) : null;
        var slot = SelectedNode is { } selected ? _designInspector?.FindSection("childLayout." + selected.NodeId) : null;
        IEnumerable<StudioPropertyEditorViewModel> Pick(params string[] names) => names.Select(name => section?.Find(name)).OfType<StudioPropertyEditorViewModel>();
        var content = SelectedNode?.Node switch {
            LogoNode => Pick("Source", "Tint", "Opacity"),
            _ => [],
        };
        var box = Pick("Size", "Padding", "Background", "Border", "Radius", "Visibility", "EmptyBehavior").ToList();
        if (SelectedNode?.Node is RuleNode or SpacerNode) box.InsertRange(0, section?.Children.Where(child => !box.Contains(child)
            && child.Name is not ("DisplayName" or "Enabled" or "TextStyle" or "StyleId")) ?? []);
        if (slot is not null) box.Add(slot);
        _contentEditors = [.. content];
        _boxEditors = box;
        foreach (var name in new[] { nameof(ContentEditors), nameof(HasContentEditors), nameof(HasContentGroup), nameof(BoxEditors),
            nameof(HasBoxEditors) }) OnPropertyChanged(name);
        RefreshCanvas();
        OnPropertyChanged(nameof(InspectorTitle));
        OnPropertyChanged(nameof(HasInspectorTitle));
    }
}
