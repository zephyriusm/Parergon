using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

public sealed partial class StudioWorkspaceViewModel {
    private StudioDesignInspectorViewModel? _errorInspector;
    private StudioPropertyEditorViewModel? _errorEditor;
    private string? _errorControlName;
    private string? _errorPath;
    private string? _errorDraftId;
    private bool _previewPpiError;

    public event Action<string>? ErrorFocusRequested;
    public RelayCommand LocateErrorCommand { get; }
    public RelayCommand LocatePreviewErrorCommand { get; }
    public bool CanLocateError => HasError && HasDraft && !_disposed && !IsBusy && !IsSaving && !IsModalOpen
        && _errorDraftId == _activeDraft!.DraftId
        && (_errorControlName is not null || ReferenceEquals(_errorInspector, DesignInspector)
            && (_errorEditor is not null || _errorPath is not null));
    public bool CanLocatePreviewError => HasPreviewError && _previewPpiError && CanChoosePreviewPhoto;

    public string DraftStateText {
        get {
            if (!HasDraft) return Text("Studio_StateNoDraft", "No template open");
            if (IsSaving) return Text("Studio_StateSaving", "Saving…");
            if (HasPendingInputs) return HasError ? Text("Studio_StateInvalid", "Input not valid") : Text("Studio_StatePending", "Updating preview…");
            if (IsUntouchedCopy) return Text("Studio_StateCopy", "Unsaved copy");
            if (HasUnsavedChanges) return Text("Studio_StateUnsaved", "Unsaved changes");
            return IsBuiltInDraft ? Text("Studio_StateBuiltIn", "Built-in template") : Text("Studio_StateSaved", "All changes saved");
        }
    }

    public string DraftStateHint {
        get {
            if (!HasDraft) return Text("Studio_StateNoDraftHint", "Create a template or open one from the library.");
            if (IsSaving) return HasPendingInputs
                ? Text("Studio_StateSavingPendingHint", "Saving the captured design. New input will remain pending after saving.")
                : Text("Studio_StateSavingHint", "Saving the applied design to the template library.");
            if (HasPendingInputs) return HasError
                ? Text("Studio_StateInvalidHint", "Fix the highlighted input. The preview keeps the last valid design; leaving the object drops input that cannot be used.")
                : Text("Studio_StatePendingHint", "Edits apply as you type. The preview keeps the last valid design until the new one is ready.");
            if (IsUntouchedCopy) return Text("Studio_StateCopyHint", "Save adds this copy to My templates. Closing it without saving leaves nothing behind.");
            if (IsBuiltInDraft) return Text("Studio_StateBuiltInHint", "Save creates a personal copy; the built-in template remains unchanged.");
            if (_activeDraft!.SaveTarget is null) return Text("Studio_StateNewHint", "This draft has not been saved to the library. Save creates a new user template.");
            if (HasUnsavedChanges) return Text("Studio_StateUnsavedHint", "The preview includes applied edits. Save to update the library template.");
            return Text("Studio_StateSavedHint", "The current design matches its saved version. Preview settings do not change the template.");
        }
    }

    private bool IsUntouchedCopy => HasDraft && _activeDraft!.IsCopy && _activeDraft.SaveTarget is null && !HasUnsavedChanges;

    private bool IsBuiltInDraft => HasDraft && _activeDraft!.SaveTarget is null
        && _activeDraft.Baseline?.PublishedDocument?.Source == TemplateSourceKind.BuiltIn;

    private void RefreshFeedback() {
        OnPropertyChanged(nameof(DraftStateText));
        OnPropertyChanged(nameof(DraftStateHint));
        RefreshErrorCommands();
    }

    private void RefreshErrorCommands() {
        OnPropertyChanged(nameof(CanLocateError));
        OnPropertyChanged(nameof(CanLocatePreviewError));
        LocateErrorCommand.NotifyCanExecuteChanged();
        LocatePreviewErrorCommand.NotifyCanExecuteChanged();
    }

    private void ClearErrorLocation() {
        _errorInspector?.ClearErrors();
        _errorInspector = null;
        _errorEditor = null;
        _errorControlName = null;
        _errorPath = null;
        _errorDraftId = null;
        RefreshErrorCommands();
    }

    private void CaptureErrorLocation(Exception exception, bool reveal = true) {
        if (!HasDraft) return;
        if (exception is StudioPropertyInputException property && DesignInspector is { } inspector) {
            _errorInspector = inspector;
            _errorEditor = property.Editor;
        } else if (exception is StudioInputException input) {
            _errorControlName = input.ResourceKey switch {
                "Studio_InvalidName" => "StudioTemplateNameInput",
                "Studio_InvalidNodeName" => "StudioNodeNameInput",
                "Studio_InvalidGap" => "StudioStackGapInput",
                "Studio_InvalidMetadata" => "StudioMetadataFieldInput",
                "Studio_InvalidOpacity" => "StudioLogoOpacityInput",
                "Studio_InvalidThickness" => "StudioLineThicknessInput",
                "Studio_InvalidLength" => "StudioLineLengthInput",
                "Studio_InvalidLabel" => "StudioLabelTextInput",
                "Studio_InvalidFontSize" => "StudioStyleFontSize",
                "Studio_InvalidLineHeight" => "StudioStyleLineHeight",
                "Studio_InvalidSeparator" => "StudioSeparatorTextInput",
                "Studio_InvalidPadding" => "StudioPaddingXInput",
                "Studio_InvalidBorder" => "StudioBorderWidthInput",
                "Studio_InvalidRadius" => "StudioRadiusInput",
                _ => null,
            };
        } else if (exception is JsonException { Path: { Length: > 0 } path } && DesignInspector is { } design
            && design.TryRevealPath(path, ErrorMessage, reveal)) {
            _errorInspector = design;
            _errorPath = path;
        }
        _errorDraftId = _activeDraft!.DraftId;
        RefreshErrorCommands();
        if (reveal) LocateError();
        else _errorEditor?.SetError(ErrorMessage);
    }

    private void LocateError() {
        if (!CanLocateError) return;
        SelectedInspectorTab = 0;
        if (_errorControlName is { } name) ErrorFocusRequested?.Invoke(name);
        else if (_errorEditor is { } editor) _errorInspector!.RevealEditor(editor, ErrorMessage);
        else if (_errorPath is { } path) _errorInspector!.TryRevealPath(path, ErrorMessage);
    }

    private void LocatePreviewError() {
        if (CanLocatePreviewError) ErrorFocusRequested?.Invoke("StudioPreviewPpiInput");
    }
}
