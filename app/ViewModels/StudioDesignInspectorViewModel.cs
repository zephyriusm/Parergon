using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels;

public sealed record StudioDesignInspectorCandidate(TemplateDefinition Definition,
    TemplateCapabilities Capabilities, TemplateEntryMetadata Metadata);

public sealed record StudioInspectorGroup(string Key, string Label, IReadOnlyList<StudioPropertyEditorViewModel> Editors);

/// <summary>Scopes typed property groups to the current selection and merges only buffered changes.</summary>
public sealed class StudioDesignInspectorViewModel : ViewModelBase {
    public const string InputPrefix = "studio.design.";
    private readonly string? _nodeId;
    private readonly string? _placementId;
    private readonly string? _infoBarId;
    private readonly Dictionary<string, StudioPropertyEditorViewModel> _editors = new(StringComparer.Ordinal);
    private TemplateDefinition _definition;
    private StudioInspectorGroup? _selectedGroup;
    private string _searchText = "";
    private StudioPropertyEditorViewModel? _focusedEditor;

    public StudioDesignInspectorViewModel(TemplateDefinition definition, TemplateCapabilities capabilities,
        TemplateEntryMetadata metadata, string? selectedNodeId, string? selectedInfoBarId,
        Action<string, string, string> setInput, IReadOnlyDictionary<string, string>? inputs = null,
        ILocalizationService? localization = null) {
        _definition = definition;
        _nodeId = selectedNodeId;
        _placementId = selectedInfoBarId;
        var language = localization ?? LocalizationService.English;
        var context = new StudioPropertyContext(definition, localization: language);
        Add("template", language.Get("Studio_SectionTemplate", "Template"), typeof(TemplateDefinition), definition,
            property => property.Name is not (nameof(TemplateDefinition.FormatVersion) or nameof(TemplateDefinition.Overlays) or nameof(TemplateDefinition.InfoBars)));
        Add("metadata", language.Get("Studio_SectionMetadata", "Library details"), typeof(TemplateEntryMetadata), metadata,
            property => property.Name is nameof(TemplateEntryMetadata.Name) or nameof(TemplateEntryMetadata.Description)
                or nameof(TemplateEntryMetadata.Tags) or nameof(TemplateEntryMetadata.Category));
        var bar = selectedNodeId is null ? definition.FindBar(selectedInfoBarId)
            : definition.InfoBars.FirstOrDefault(bar => Nodes(bar.Root).Any(node => node.NodeId == selectedNodeId));
        _infoBarId = bar?.Id;
        // The InfoBar's surface and text defaults, and its position and size, are shown as two sections of one object.
        var placement = selectedInfoBarId is not null && bar?.Id == selectedInfoBarId ? bar : null;
        if (bar is not null) {
            Add("infoBar." + bar.Id, language.Get("Studio_SectionInfoBar", "Info bar"), typeof(InfoBar), bar, IsSurfaceProperty, fixedKind: true);
            var node = Nodes(bar.Root).FirstOrDefault(node => node.NodeId == selectedNodeId);
            if (node is not null) {
                Add("node." + node.NodeId, language.Get("Studio_SectionNode", "Selected object"), typeof(DesignNode), node,
                    property => property.Name is not (nameof(DesignNode.NodeId) or nameof(ContainerNode.Children))
                        && (node.NodeId != bar.Root.NodeId || property.Name != nameof(DesignNode.Size)), fixedKind: true);
                var slot = FindSlot(bar.Root, node.NodeId);
                if (slot is not null) Add("childLayout." + node.NodeId, language.Get("Studio_SectionSlot", "Position in parent"), typeof(ChildLayout), slot.Layout);
            }
        }
        if (placement is not null) Add("placement." + placement.Id, language.Get("Studio_SectionPlacement", "Selected placement"), typeof(InfoBar), placement,
            property => property.Name is not (nameof(InfoBar.Id) or nameof(InfoBar.Root)) && !IsSurfaceProperty(property), fixedKind: true);
        Add("capabilities", language.Get("Studio_SectionCapabilities", "Gallery editing"), typeof(TemplateCapabilities), capabilities,
            property => property.Name != nameof(TemplateCapabilities.FormatVersion));
        var nodeEditor = _editors.GetValueOrDefault("node." + _nodeId);
        var barEditor = _editors.GetValueOrDefault("infoBar." + _infoBarId);
        var templateEditor = _editors["template"];
        Group("common", "Studio_InspectorCommon", "Common",
            Properties(nodeEditor, "Enabled", "Content", "TextStyle", "Source", "AssetId", "Tint", "Opacity", "Layout")
                .Concat(nodeEditor is null ? Properties(templateEditor, "Canvas", "Background", "Frame") : []));
        Group("layout", "Studio_InspectorLayout", "Layout",
            Properties(nodeEditor, "Size", "Layout", "Padding", "Radius", "Border", "Background")
                .Concat(Section("childLayout." + _nodeId)).Concat(Section("placement." + _placementId)));
        Group("text", "Studio_InspectorText", "Text styles",
            Properties(nodeEditor, "TextStyle", "StyleId").Concat(Properties(barEditor, "TextStyle", "StyleId"))
                .Concat(Properties(templateEditor, "RootTextStyle", "TextStyles")));
        Group("template", "Studio_InspectorTemplate", "Template", templateEditor.Children);
        Group("metadata", "Studio_InspectorMetadata", "Library details", _editors["metadata"].Children);
        Group("capabilities", "Studio_InspectorCapabilities", "Gallery policy", _editors["capabilities"].Children);
        Group("all", "Studio_InspectorAll", "All properties", Sections);
        _selectedGroup = Groups.FirstOrDefault();
        ShowGroupCommand = new RelayCommand<string>(key => {
            SearchText = "";
            SelectedGroup = Groups.FirstOrDefault(group => group.Key == key) ?? SelectedGroup;
        }, key => Groups.Any(group => group.Key == key));
        ClearSearchCommand = new RelayCommand(() => SearchText = "");

        IEnumerable<StudioPropertyEditorViewModel> Section(string key) => _editors.TryGetValue(key, out var editor) ? [editor] : [];
        void Group(string key, string resourceKey, string fallback, IEnumerable<StudioPropertyEditorViewModel> editors) {
            var captured = editors.Distinct().ToArray();
            if (captured.Length != 0) Groups.Add(new(key, language.Get(resourceKey, fallback), captured));
        }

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
    public ObservableCollection<StudioInspectorGroup> Groups { get; } = [];
    public RelayCommand<string> ShowGroupCommand { get; }
    public RelayCommand ClearSearchCommand { get; }
    public StudioPropertyEditorViewModel? FocusedEditor => _focusedEditor;
    public StudioInspectorGroup? SelectedGroup {
        get => _selectedGroup;
        set {
            if (value is not null && Groups.Contains(value) && SetProperty(ref _selectedGroup, value)) RefreshVisibleSections();
        }
    }
    public string SearchText {
        get => _searchText;
        set {
            if (!SetProperty(ref _searchText, value ?? "")) return;
            if (HasSearchText) {
                var terms = SearchText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                foreach (var branch in VisibleSections) {
                    branch.IsExpanded = true;
                    foreach (var match in Descendants(branch).Where(editor => terms.Any(term => Matches(editor, term)))) {
                        foreach (var ancestor in FindPath(branch, match)!) ancestor.IsExpanded = true;
                    }
                }
            }
            RefreshVisibleSections();
        }
    }
    public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);
    public IReadOnlyList<StudioPropertyEditorViewModel> VisibleSections {
        get {
            if (!HasSearchText) return SelectedGroup?.Editors ?? [];
            var terms = SearchText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            // Keep each top-level branch intact: optional and inherit switches must
            // remain above their payload even when a nested field matches a search.
            return Sections.SelectMany(section => section.Children).Where(branch => terms.All(term =>
                branch.Breadcrumb.Contains(term, StringComparison.OrdinalIgnoreCase)
                || Descendants(branch).Any(editor => Matches(editor, term)))).ToArray();
        }
    }
    public bool HasNoVisibleSections => VisibleSections.Count == 0;
    public bool HasChanges => Sections.Any(section => section.HasChanges);
    public StudioPropertyEditorViewModel? FindSection(string key) => _editors.GetValueOrDefault(key);
    /// <summary>
    /// Moves this inspector onto a newly published design built as <paramref name="fresh"/>, keeping
    /// every editor instance (and so focus, expansion and search) when the property shapes still match.
    /// </summary>
    public bool TryRebase(StudioDesignInspectorViewModel fresh) {
        if (fresh._nodeId != _nodeId || fresh._placementId != _placementId || fresh._infoBarId != _infoBarId
            || !fresh._editors.Keys.Order(StringComparer.Ordinal).SequenceEqual(_editors.Keys.Order(StringComparer.Ordinal))
            || !fresh.Groups.Select(group => group.Key).SequenceEqual(Groups.Select(group => group.Key))
            || _editors.Any(pair => !pair.Value.SameShape(fresh._editors[pair.Key]))) return false;
        foreach (var (key, editor) in _editors) editor.TryAdopt(fresh._editors[key]);
        _definition = fresh._definition;
        _focusedEditor = null;
        OnPropertyChanged(nameof(HasChanges));
        return true;
    }

    public bool RevealEditor(StudioPropertyEditorViewModel editor, string message) {
        var path = Sections.Select(section => FindPath(section, editor)).FirstOrDefault(path => path is not null);
        if (path is null) return false;
        ClearErrors();
        SearchText = "";
        if (SelectedGroup is null || !SelectedGroup.Editors.Any(root => FindPath(root, editor) is not null)) {
            SelectedGroup = Groups.FirstOrDefault(group => group.Editors.Any(root => FindPath(root, editor) is not null));
        }
        foreach (var ancestor in path) ancestor.IsExpanded = true;
        editor.SetError(message);
        _focusedEditor = editor;
        // Repeated navigation to the same error is an explicit focus request.
        OnPropertyChanged(nameof(FocusedEditor));
        return true;
    }

    public void ClearErrors() {
        foreach (var editor in AllEditors().Where(editor => editor.HasError)) editor.SetError("");
        _focusedEditor = null;
        OnPropertyChanged(nameof(FocusedEditor));
    }

    /// <param name="reveal">False marks the editor without changing group, search, expansion or focus.</param>
    public bool TryRevealPath(string path, string message = "", bool reveal = true) {
        var names = Regex.Matches(path, @"[A-Za-z_][A-Za-z_0-9]*|\d+").Select(match => match.Value).ToList();
        var definitionIndex = names.FindIndex(name => name.Equals("definition", StringComparison.OrdinalIgnoreCase));
        if (definitionIndex >= 0) names = names.Skip(definitionIndex + 1).ToList();
        StudioPropertyEditorViewModel? editor;
        if (names.Count == 0) return false;
        if (names[0].Equals("capabilities", StringComparison.OrdinalIgnoreCase)) {
            editor = _editors["capabilities"];
            names.RemoveAt(0);
        } else if (names[0].Equals("metadata", StringComparison.OrdinalIgnoreCase)) {
            editor = _editors["metadata"];
            names.RemoveAt(0);
        } else if (BarAt(names) is { } bar) {
            // Surface and text defaults live in the InfoBar section; position and size in the placement section.
            editor = names.Count != 0 && names[0] is var first && (first.Equals("background", StringComparison.OrdinalIgnoreCase)
                || first.Equals("styleId", StringComparison.OrdinalIgnoreCase) || first.Equals("textStyle", StringComparison.OrdinalIgnoreCase))
                ? _editors.GetValueOrDefault("infoBar." + bar.Id)
                : _editors.GetValueOrDefault("placement." + bar.Id) ?? _editors.GetValueOrDefault("infoBar." + bar.Id);
            if (names.FirstOrDefault()?.Equals("root", StringComparison.OrdinalIgnoreCase) == true) {
                DesignNode node = bar.Root;
                names.RemoveAt(0);
                var slot = false;
                while (names.Count >= 3 && names[0].Equals("children", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(names[1], out var childIndex)) {
                    if (node is not ContainerNode container || childIndex >= container.Children.Length) return false;
                    node = container.Children[childIndex].Node;
                    if (names[2].Equals("layout", StringComparison.OrdinalIgnoreCase)) {
                        editor = _editors.GetValueOrDefault("childLayout." + node.NodeId);
                        names.RemoveRange(0, 3);
                        slot = true;
                        break;
                    }
                    if (!names[2].Equals("node", StringComparison.OrdinalIgnoreCase)) return false;
                    names.RemoveRange(0, 3);
                }
                if (!slot) editor = _editors.GetValueOrDefault("node." + node.NodeId);
            }
        } else {
            editor = names[0].Equals("name", StringComparison.OrdinalIgnoreCase) || names[0].Equals("description", StringComparison.OrdinalIgnoreCase)
                ? _editors["metadata"] : _editors["template"];
        }
        foreach (var name in names) {
            if (editor is null) return false;
            // StyleValue<T> is a declaration wrapper in the editor tree, while
            // its explicit JSON payload is written directly at the same path.
            while (editor.IsStyle && editor.Children.FirstOrDefault() is { } payload) editor = payload;
            var child = int.TryParse(name, out var index) ? editor.Children.ElementAtOrDefault(index)
                : editor.Children.FirstOrDefault(child => child.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (child is null) {
                if (name.Equals("mode", StringComparison.OrdinalIgnoreCase) || name.Equals("type", StringComparison.OrdinalIgnoreCase)) break;
                return false;
            }
            editor = child;
        }
        if (editor is null) return false;
        if (reveal) return RevealEditor(editor, message);
        editor.SetError(message);
        return true;
    }

    private void RefreshVisibleSections() {
        OnPropertyChanged(nameof(VisibleSections));
        OnPropertyChanged(nameof(HasSearchText));
        OnPropertyChanged(nameof(HasNoVisibleSections));
    }

    private IEnumerable<StudioPropertyEditorViewModel> AllEditors() => Sections.SelectMany(Descendants);
    private static bool Matches(StudioPropertyEditorViewModel editor, string term) =>
        editor.Name.Contains(term, StringComparison.OrdinalIgnoreCase) || editor.Label.Contains(term, StringComparison.OrdinalIgnoreCase);
    private static IEnumerable<StudioPropertyEditorViewModel> Descendants(StudioPropertyEditorViewModel editor) {
        yield return editor;
        foreach (var child in editor.Children) foreach (var descendant in Descendants(child)) yield return descendant;
    }
    private static IReadOnlyList<StudioPropertyEditorViewModel>? FindPath(StudioPropertyEditorViewModel root, StudioPropertyEditorViewModel target) {
        if (ReferenceEquals(root, target)) return [root];
        foreach (var child in root.Children) {
            if (FindPath(child, target) is { } path) return new[] { root }.Concat(path).ToArray();
        }
        return null;
    }
    private static IEnumerable<StudioPropertyEditorViewModel> Properties(StudioPropertyEditorViewModel? editor, params string[] names) =>
        names.Select(name => editor?.Find(name)).OfType<StudioPropertyEditorViewModel>();

    private static bool IsSurfaceProperty(System.Reflection.PropertyInfo property) =>
        property.Name is nameof(InfoBar.Background) or nameof(InfoBar.StyleId) or nameof(InfoBar.TextStyle);

    /// <summary>Consumes a leading frame.&lt;side&gt;.bar or overlays[n] path and returns the InfoBar it names.</summary>
    private InfoBar? BarAt(List<string> names) {
        if (names.Count >= 3 && names[0].Equals("frame", StringComparison.OrdinalIgnoreCase)
            && names[2].Equals("bar", StringComparison.OrdinalIgnoreCase)
            && Enum.TryParse<FrameSide>(names[1], ignoreCase: true, out var side)
            && _definition.Frame.Edge(side) is InfoBarFrameEdge edge) {
            names.RemoveRange(0, 3);
            return edge.Bar;
        }
        if (names.Count >= 2 && names[0].Equals("overlays", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(names[1], out var index) && index < _definition.Overlays.Length) {
            names.RemoveRange(0, 2);
            return _definition.Overlays[index];
        }
        return null;
    }

    public StudioDesignInspectorCandidate BuildCandidate(TemplateDefinition definition,
        TemplateCapabilities capabilities, TemplateEntryMetadata metadata) {
        definition = (TemplateDefinition)_editors["template"].BuildValue(definition)!;
        metadata = (TemplateEntryMetadata)_editors["metadata"].BuildValue(metadata)!;
        capabilities = (TemplateCapabilities)_editors["capabilities"].BuildValue(capabilities)!;
        if (_infoBarId is not null && _editors.TryGetValue("infoBar." + _infoBarId, out var barEditor) && barEditor.HasChanges) {
            definition = definition.ReplaceBar(_infoBarId, bar => (InfoBar)barEditor.BuildValue(bar)!);
        }
        if (_placementId is not null && _editors.TryGetValue("placement." + _placementId, out var placementEditor) && placementEditor.HasChanges) {
            definition = definition.ReplaceBar(_placementId, bar => (InfoBar)placementEditor.BuildValue(bar)!);
        }
        if (_nodeId is not null && _editors.TryGetValue("node." + _nodeId, out var nodeEditor) && nodeEditor.HasChanges) {
            definition = definition.MapBars(bar => bar with {
                Root = ReplaceNode(bar.Root, _nodeId, node => (DesignNode)nodeEditor.BuildValue(node)!),
            });
        }
        if (_nodeId is not null && _editors.TryGetValue("childLayout." + _nodeId, out var slotEditor) && slotEditor.HasChanges) {
            definition = definition.MapBars(bar => bar with {
                Root = ReplaceSlot(bar.Root, _nodeId, slot => slot with { Layout = (ChildLayout)slotEditor.BuildValue(slot.Layout)! }),
            });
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
