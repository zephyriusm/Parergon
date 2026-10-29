using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

public sealed partial class StudioWorkspaceViewModel {
    private StudioDesignInspectorViewModel? _designInspector;
    private TemplateDefinition? _inspectedDefinition;
    private TemplateCapabilities? _inspectedCapabilities;
    private TemplateEntryMetadata? _inspectedMetadata;
    private string? _inspectedNodeId;
    private string? _inspectedPlacementId;

    public StudioDesignInspectorViewModel? DesignInspector => _designInspector;

    private void RefreshDesignInspector() {
        var definition = HasDraft ? _activeDraft!.WorkingDefinition : null;
        var capabilities = HasDraft ? _activeDraft!.WorkingCapabilities : null;
        var metadata = HasDraft ? _activeDraft!.Metadata : null;
        var nodeId = SelectedNode?.NodeId;
        var placementId = SelectedPlacement?.PlacementId;
        if (ReferenceEquals(definition, _inspectedDefinition) && ReferenceEquals(capabilities, _inspectedCapabilities)
            && ReferenceEquals(metadata, _inspectedMetadata) && nodeId == _inspectedNodeId && placementId == _inspectedPlacementId) return;
        _inspectedDefinition = definition;
        _inspectedCapabilities = capabilities;
        _inspectedMetadata = metadata;
        _inspectedNodeId = nodeId;
        _inspectedPlacementId = placementId;
        _designInspector = definition is null ? null : new StudioDesignInspectorViewModel(definition, capabilities!, metadata!,
            nodeId, placementId, SetInput, _activeDraft!.InputBuffers);
        OnPropertyChanged(nameof(DesignInspector));
    }

    private void ResetDesignInspector() {
        _inspectedDefinition = null;
        RefreshDesignInspector();
    }
}
