using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

public sealed partial class StudioWorkspaceViewModel {
    private StudioDesignInspectorViewModel? _designInspector;
    private TemplateDefinition? _inspectedDefinition;
    private TemplateCapabilities? _inspectedCapabilities;
    private TemplateEntryMetadata? _inspectedMetadata;
    private string? _inspectedNodeId;
    private string? _inspectedPlacementId;
    private string? _inspectedDraftId;

    public StudioDesignInspectorViewModel? DesignInspector => _designInspector;

    private void RefreshDesignInspector() {
        var definition = HasDraft ? _activeDraft!.WorkingDefinition : null;
        var capabilities = HasDraft ? _activeDraft!.WorkingCapabilities : null;
        var metadata = HasDraft ? _activeDraft!.Metadata : null;
        var nodeId = SelectedNode?.NodeId;
        var placementId = SelectedPlacement?.PlacementId;
        if (ReferenceEquals(definition, _inspectedDefinition) && ReferenceEquals(capabilities, _inspectedCapabilities)
            && ReferenceEquals(metadata, _inspectedMetadata) && nodeId == _inspectedNodeId && placementId == _inspectedPlacementId) return;
        var previous = _designInspector;
        var sameDraft = HasDraft && _inspectedDraftId == _activeDraft!.DraftId;
        _inspectedDraftId = HasDraft ? _activeDraft!.DraftId : null;
        _inspectedDefinition = definition;
        _inspectedCapabilities = capabilities;
        _inspectedMetadata = metadata;
        _inspectedNodeId = nodeId;
        _inspectedPlacementId = placementId;
        var fresh = definition is null ? null : new StudioDesignInspectorViewModel(definition, capabilities!, metadata!,
            nodeId, placementId, SetInput, _activeDraft!.InputBuffers, _localization);
        // After a publish, keep the existing editors (focus, caret, expansion) when the shape is unchanged.
        var buffered = HasDraft && _activeDraft!.InputBuffers.Keys.Any(key => key.StartsWith(StudioDesignInspectorViewModel.InputPrefix, StringComparison.Ordinal));
        if (sameDraft && !buffered && previous is not null && fresh is not null && previous.TryRebase(fresh)) {
            RefreshDesignTab();
            return;
        }
        _designInspector = fresh;
        if (sameDraft && previous is not null && _designInspector is not null) {
            _designInspector.SearchText = previous.SearchText;
            _designInspector.SelectedGroup = _designInspector.Groups.FirstOrDefault(group => group.Key == previous.SelectedGroup?.Key)
                ?? _designInspector.SelectedGroup;
        }
        OnPropertyChanged(nameof(DesignInspector));
        RefreshDesignTab();
    }

    private void ResetDesignInspector() {
        _inspectedDefinition = null;
        RefreshDesignInspector();
    }
}
