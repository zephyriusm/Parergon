using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

/// <summary>
/// The inspector for the selected object: a design tab grouped like a Gallery card (content, text style,
/// arrangement, then box · size · position and the raw “Advanced” properties) and a “Gallery” tab that
/// lists what the object exposes to Gallery, with each item's permission and range.
/// </summary>
public sealed partial class StudioWorkspaceViewModel {
    private readonly Services.Fonts.FontRegistry? _fonts;
    private StudioTextStyleEditorViewModel? _textStyleEditor;
    private IReadOnlyList<StudioPropertyOption>? _familyOptions;
    private int _selectedInspectorTab;
    private IReadOnlyList<StudioPropertyEditorViewModel> _contentEditors = [];
    private IReadOnlyList<StudioPropertyEditorViewModel> _boxEditors = [];
    private IReadOnlyList<StudioExposureRowViewModel> _exposures = [];
    private IReadOnlyList<StudioPropertyOption> _exposureChoices = [];
    private StudioPropertyOption? _exposureToAdd;
    private RelayCommand? _addExposureCommand;

    /// <summary>Font, weight, italic, size, colour, alignment and line height of the selected text or container.</summary>
    public StudioTextStyleEditorViewModel? TextStyleEditor => _textStyleEditor;
    public bool HasTextStyle => _textStyleEditor is not null;
    /// <summary>The selected object as the inspector heads it: “Model · Card”.</summary>
    public string InspectorTitle => SelectedNode is { } node ? node.Name + " · " + node.KindLabel
        : IsCanvasSelected ? Text("Studio_CanvasNode", "Canvas & frame") : "";
    public bool HasInspectorTitle => InspectorTitle.Length != 0;
    /// <summary>0 = design, 1 = Gallery.</summary>
    public int SelectedInspectorTab { get => _selectedInspectorTab; set => SetProperty(ref _selectedInspectorTab, value); }
    /// <summary>What a logo or graphic shows; text content has its own fields.</summary>
    public IReadOnlyList<StudioPropertyEditorViewModel> ContentEditors => _contentEditors;
    public bool HasContentEditors => _contentEditors.Count != 0;
    public bool HasContentGroup => HasContentEditors || NodeEditor?.IsText == true;
    /// <summary>Size, padding, background, border, corner radius, visibility and the slot in the parent.</summary>
    public IReadOnlyList<StudioPropertyEditorViewModel> BoxEditors => _boxEditors;
    public bool HasBoxEditors => _boxEditors.Count != 0;

    /// <summary>What the selected object (and, for a card, its rows) lets Gallery change.</summary>
    public IReadOnlyList<StudioExposureRowViewModel> Exposures => _exposures;
    public bool HasExposures => _exposures.Count != 0;
    /// <summary>Properties of the selected object that are not yet exposed.</summary>
    public IReadOnlyList<StudioPropertyOption> ExposureChoices => _exposureChoices;
    public bool HasExposureChoices => _exposureChoices.Count != 0;
    public StudioPropertyOption? ExposureToAdd {
        get => _exposureToAdd;
        set { if (SetProperty(ref _exposureToAdd, value)) AddExposureCommand.NotifyCanExecuteChanged(); }
    }
    public RelayCommand AddExposureCommand => _addExposureCommand ??= new RelayCommand(AddExposure,
        () => CanStructureEdit && SelectedNode is not null && ExposureToAdd is not null);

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
            IconNode => Pick("AssetId", "Tint", "Opacity"),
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
        RefreshExposures();
        RefreshCanvas();
        OnPropertyChanged(nameof(InspectorTitle));
        OnPropertyChanged(nameof(HasInspectorTitle));
    }

    private void RefreshExposures() {
        var definition = HasDraft ? _activeDraft!.WorkingDefinition : null;
        var capabilities = HasDraft ? _activeDraft!.WorkingCapabilities : null;
        _exposures = [];
        _exposureChoices = [];
        if (definition is not null && capabilities is not null && SelectedNode is { } node) {
            // A card lists its own items first, then each row's.
            var members = new List<StudioNodeViewModel> { node };
            if (node.IsCard) members.AddRange(Flatten(node.Children));
            var rows = new List<StudioExposureRowViewModel>();
            foreach (var member in members) {
                for (var index = 0; index < capabilities.Rules.Length; index++) {
                    var rule = capabilities.Rules[index];
                    if (rule.Target is NodeCapabilityTarget target && target.NodeId == member.NodeId) {
                        rows.Add(new StudioExposureRowViewModel(this, index, rule, ReferenceEquals(member, node) ? "" : member.Name, _localization));
                    }
                }
            }
            _exposures = rows;
            var taken = capabilities.Rules.Where(rule => rule.Target is NodeCapabilityTarget { PlacementId: null } target && target.NodeId == node.NodeId)
                .Select(rule => rule.Property).ToHashSet(StringComparer.Ordinal);
            _exposureChoices = [.. ExposableProperties(node.Node).Where(property => !taken.Contains(property))
                .Select(property => new StudioPropertyOption(property, ExposureLabel(property)))];
        }
        _exposureToAdd = _exposureChoices.FirstOrDefault();
        foreach (var name in new[] { nameof(Exposures), nameof(HasExposures), nameof(ExposureChoices), nameof(HasExposureChoices), nameof(ExposureToAdd) }) OnPropertyChanged(name);
        _addExposureCommand?.NotifyCanExecuteChanged();
    }

    /// <summary>The properties Gallery can be given for an object of this kind.</summary>
    internal static IEnumerable<string> ExposableProperties(DesignNode node) {
        string[] text = ["text.font.familyId", "text.font.weight", "text.font.slant", "text.fontSize", "text.foreground", "text.align", "text.lineHeight"];
        return node switch {
            TextNode => ["text.content", .. text, "node.enabled"],
            ContainerNode { Layout: StackLayout } => [.. text, "stack.gap", "stack.direction", "stack.crossAlign", "stack.separator",
                "container.padding", "container.background", "container.border", "container.radius", "node.enabled"],
            ContainerNode => [.. text, "container.padding", "container.background", "container.border", "container.radius", "node.enabled"],
            LogoNode => ["graphic.source", "graphic.tint", "graphic.opacity", "node.enabled"],
            IconNode => ["graphic.assetId", "graphic.tint", "graphic.opacity", "node.enabled"],
            _ => ["node.enabled"],
        };
    }

    internal string ExposureLabel(string property) => Text("StudioCap_" + property.Replace('.', '_'), property);

    private void AddExposure() {
        if (SelectedNode is not { } node || ExposureToAdd is not { } choice) return;
        CommitCapabilities(capabilities => capabilities with { Rules = capabilities.Rules.Add(new CapabilityRule {
            Target = new NodeCapabilityTarget { NodeId = node.NodeId }, Property = choice.Value, Mode = CapabilityMode.Editable,
        }) });
    }

    internal void UpdateExposure(int index, CapabilityRule expected, Func<CapabilityRule, CapabilityRule?> change) =>
        CommitCapabilities(capabilities => {
            if (index >= capabilities.Rules.Length || capabilities.Rules[index].Property != expected.Property
                || capabilities.Rules[index].Target != expected.Target) throw new InvalidOperationException("The Gallery item changed. Try again.");
            var updated = change(capabilities.Rules[index]);
            return capabilities with { Rules = updated is null ? capabilities.Rules.RemoveAt(index) : capabilities.Rules.SetItem(index, updated) };
        });

    /// <summary>One undoable change to what Gallery may edit; an invalid result is reported and nothing changes.</summary>
    private void CommitCapabilities(Func<TemplateCapabilities, TemplateCapabilities> change) {
        SettleInputs();
        if (!CanStructureEdit) return;
        try {
            var draft = _activeDraft!;
            var capture = draft.CaptureEdit(SelectedNode?.NodeId, SelectedPlacement?.PlacementId);
            draft.CommitEdit(capture, capture.Definition, change(capture.Capabilities), capture.Metadata,
                SelectedNode?.NodeId, SelectedPlacement?.PlacementId);
            SetError("");
            _displayedDefinition = null;
            RefreshDraftState();
        } catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException) {
            ReportFailure(exception, reveal: false);
            RefreshExposures();
        }
    }
}

/// <summary>One thing Gallery may change, with its permission and (for numbers and font sizes) its allowed range.</summary>
public sealed class StudioExposureRowViewModel : ViewModelBase {
    private readonly StudioWorkspaceViewModel _workspace;
    private readonly int _index;

    internal StudioExposureRowViewModel(StudioWorkspaceViewModel workspace, int index, CapabilityRule rule, string objectName,
        Services.Localization.ILocalizationService localization) {
        _workspace = workspace;
        _index = index;
        Rule = rule;
        ObjectName = objectName;
        Label = workspace.ExposureLabel(rule.Property);
        ModeOptions = [.. Enum.GetValues<CapabilityMode>().Select(mode => new StudioPropertyOption(mode.ToString(),
            localization.Get("StudioEnum_CapabilityMode_" + mode, mode.ToString())))];
        RemoveCommand = new RelayCommand(() => _workspace.UpdateExposure(_index, Rule, _ => null));
    }

    public CapabilityRule Rule { get; }
    public string Label { get; }
    /// <summary>The row of a card this item belongs to; empty for the selected object itself.</summary>
    public string ObjectName { get; }
    public bool HasObjectName => ObjectName.Length != 0;
    public IReadOnlyList<StudioPropertyOption> ModeOptions { get; }
    public RelayCommand RemoveCommand { get; }

    public StudioPropertyOption? Mode {
        get => ModeOptions.FirstOrDefault(option => option.Value == Rule.Mode.ToString());
        set {
            if (value is null || value.Value == Rule.Mode.ToString()) return;
            var mode = Enum.Parse<CapabilityMode>(value.Value);
            _workspace.UpdateExposure(_index, Rule, rule => rule with { Mode = mode });
        }
    }

    /// <summary>Numbers take one range; a font size takes one per unit.</summary>
    public bool HasRange => Rule.Property is "stack.gap" or "container.radius" or "graphic.opacity" or "text.font.weight" or "text.lineHeight";
    public bool HasFontSizeRanges => Rule.Property == "text.fontSize";

    public string Min { get => Number(Rule.Range?.Min); set => SetRange(value, null, Rule.Range?.Max, "range"); }
    public string Max { get => Number(Rule.Range?.Max); set => SetRange(Rule.Range?.Min is { } min ? Number(min) : "", value, null, "range"); }
    public string DuMin { get => Number(Rule.Ranges?.Du?.Min); set => SetUnit("du", value, true); }
    public string DuMax { get => Number(Rule.Ranges?.Du?.Max); set => SetUnit("du", value, false); }
    public string PtMin { get => Number(Rule.Ranges?.Pt?.Min); set => SetUnit("pt", value, true); }
    public string PtMax { get => Number(Rule.Ranges?.Pt?.Max); set => SetUnit("pt", value, false); }

    private static string Number(double? value) => value?.ToString("G", CultureInfo.InvariantCulture) ?? "";

    private static double? Parse(string? text) {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value : throw new InvalidOperationException("Enter a number, or leave the bound empty for no limit.");
    }

    private void SetRange(string? minText, string? maxText, double? keptMax, string _) {
        try {
            var min = Parse(minText);
            var max = maxText is null ? keptMax : Parse(maxText);
            var range = min is null && max is null ? null : new NumericRange { Min = min, Max = max };
            if (range == Rule.Range) return;
            _workspace.UpdateExposure(_index, Rule, rule => rule with { Range = range });
        } catch (InvalidOperationException exception) {
            _workspace.ReportGalleryApplyFailure(exception.Message);
        }
    }

    private void SetUnit(string unit, string? text, bool isMin) {
        try {
            var value = Parse(text);
            var current = unit == "du" ? Rule.Ranges?.Du : Rule.Ranges?.Pt;
            var next = isMin ? (current ?? new NumericRange()) with { Min = value } : (current ?? new NumericRange()) with { Max = value };
            if (next.Min is null && next.Max is null) next = null!;
            var ranges = (Rule.Ranges ?? new FontSizeRanges()) is var existing && unit == "du" ? existing with { Du = next } : (Rule.Ranges ?? new FontSizeRanges()) with { Pt = next };
            if (ranges.Du is null && ranges.Pt is null) ranges = null!;
            if (ranges == Rule.Ranges) return;
            _workspace.UpdateExposure(_index, Rule, rule => rule with { Ranges = ranges });
        } catch (InvalidOperationException exception) {
            _workspace.ReportGalleryApplyFailure(exception.Message);
        }
    }
}
