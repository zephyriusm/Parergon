using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels.Studio;

public sealed partial class StudioWorkspaceViewModel
{
    private string? _errorControlName;
    private string? _errorDraftId;

    public event Action<string>? ErrorFocusRequested;

    public RelayCommand LocateErrorCommand
    {
        get;
    }

    public bool CanLocateError => HasError && HasDraft && !IsDisposed && !IsBusy && !IsSaving && !IsModalOpen
                                  && _errorDraftId == _activeDraft!.DraftId
                                  && _errorControlName is not null;

    /// <summary>当前处于输入校验错误态的目标控件名称（用于检查器原位红框高亮）。</summary>
    public string? ErrorControlName => CanLocateError ? _errorControlName : null;

    public string DraftStateText
    {
        get
        {
            if (!HasDraft)
            {
                return Text("Studio_StateNoDraft", "No template open");
            }

            if (IsSaving)
            {
                return Text("Studio_StateSaving", "Saving…");
            }

            if (HasPendingInputs)
            {
                return HasError
                    ? Text("Studio_StateInvalid", "Input not valid")
                    : Text("Studio_StatePending", "Updating preview…");
            }

            if (IsUntouchedCopy)
            {
                return Text("Studio_StateCopy", "Unsaved copy");
            }

            if (HasUnsavedChanges)
            {
                return Text("Studio_StateUnsaved", "Unsaved changes");
            }

            return IsBuiltInDraft
                ? Text("Studio_StateBuiltIn", "Built-in template")
                : Text("Studio_StateSaved", "All changes saved");
        }
    }

    public string DraftStateHint
    {
        get
        {
            if (!HasDraft)
            {
                return Text("Studio_StateNoDraftHint", "Create a template or open one from the library.");
            }

            if (IsSaving)
            {
                return HasPendingInputs
                    ? Text("Studio_StateSavingPendingHint",
                        "Saving the captured design. New input will remain pending after saving.")
                    : Text("Studio_StateSavingHint", "Saving the applied design to the template library.");
            }

            if (HasPendingInputs)
            {
                return HasError
                    ? Text("Studio_StateInvalidHint",
                        "Fix the highlighted input. The preview keeps the last valid design; leaving the object drops input that cannot be used.")
                    : Text("Studio_StatePendingHint",
                        "Edits apply as you type. The preview keeps the last valid design until the new one is ready.");
            }

            if (IsUntouchedCopy)
            {
                return Text("Studio_StateCopyHint",
                    "Save adds this copy to My templates. Closing it without saving leaves nothing behind.");
            }

            if (IsBuiltInDraft)
            {
                return Text("Studio_StateBuiltInHint",
                    "Save creates a personal copy; the built-in template remains unchanged.");
            }

            if (_activeDraft!.SaveTarget is null)
            {
                return Text("Studio_StateNewHint",
                    "This draft has not been saved to the library. Save creates a new user template.");
            }

            if (HasUnsavedChanges)
            {
                return Text("Studio_StateUnsavedHint",
                    "The preview includes applied edits. Save to update the library template.");
            }

            return Text("Studio_StateSavedHint",
                "The current design matches its saved version. Preview settings do not change the template.");
        }
    }

    private bool IsUntouchedCopy =>
        HasDraft && _activeDraft!.IsCopy && _activeDraft.SaveTarget is null && !HasUnsavedChanges;

    private bool IsBuiltInDraft => HasDraft && _activeDraft!.SaveTarget is null
                                            && _activeDraft.Baseline?.PublishedDocument?.Source ==
                                            TemplateSourceKind.BuiltIn;

    private void RefreshFeedback()
    {
        OnPropertyChanged(nameof(DraftStateText));
        OnPropertyChanged(nameof(DraftStateHint));
        RefreshErrorCommands();
    }

    private void RefreshErrorCommands()
    {
        OnPropertyChanged(nameof(CanLocateError));
        OnPropertyChanged(nameof(ErrorControlName));
        LocateErrorCommand.NotifyCanExecuteChanged();
    }

    private void ClearErrorLocation()
    {
        _errorControlName = null;
        _errorDraftId     = null;
        RefreshErrorCommands();
    }

    private string? ResolveErrorControlName(StudioInputException input) => input.ResourceKey switch
    {
        "Studio_InvalidName" => "StudioTemplateNameInput",
        "Studio_InvalidNodeName" => "StudioNodeNameInput",
        "Studio_InvalidGap" => "StudioStackGapInput",
        "Studio_InvalidMetadata" => "StudioMetadataFieldInput",
        "Studio_InvalidOpacity" => "StudioLogoOpacityInput",
        "Studio_InvalidLogoSize" => "StudioLogoSizeInput",
        "Studio_InvalidThickness" => "StudioSeparatorThicknessInput",
        "Studio_InvalidSeparatorLength" => "StudioSeparatorLineLengthInput",
        "Studio_InvalidSeparatorScale" => "StudioSeparatorScaleInput",
        "Studio_InvalidLabel" => "StudioLabelTextInput",
        "Studio_InvalidFontSize" => "StudioStyleFontSize",
        "Studio_InvalidLineHeight" => "StudioStyleLineHeight",
        "Studio_InvalidSeparator" => "StudioSeparatorTextInput",
        "Studio_InvalidPadding" => "StudioPaddingXInput",
        "Studio_InvalidBorder" => "StudioBorderWidthInput",
        "Studio_InvalidRadius" => "StudioRadiusInput",
        "Studio_InvalidFrameThickness" => "StudioEdgeBorderThicknessInput",
        "Studio_InvalidBarSize" => LayoutPanel?.IsBarFixed == true
            ? "StudioEdgeBarThicknessInput"
            : "StudioEdgeBarMinInput",
        "Studio_InvalidBarMax" => "StudioEdgeBarMaxInput",
        "Studio_InvalidInset" => "StudioEdgeInsetXInput",
        "Studio_InvalidPhotoRadius" => "StudioPhotoRadiusInput",
        "Studio_InvalidPhotoShadow" => "StudioPhotoShadowInput",
        "Studio_InvalidBackgroundBlur" => "StudioCanvasBlurValueInput",
        "Studio_InvalidAspectRatio" => "StudioWidenRatioInput",
        "Studio_WidenNeedsContent" => "StudioEdgeBarThicknessInput",
        "Studio_InvalidOffset" => "StudioOverlayOffsetXInput",
        "Studio_InvalidOverlaySize" => "StudioOverlayWidthInput",
        "Studio_InvalidOverlayInset" => "StudioOverlayInsetXInput",
        _ => null,
    };

    private void CaptureErrorLocation(Exception exception, bool reveal = true)
    {
        if (!HasDraft)
        {
            return;
        }

        if (exception is StudioInputException input)
        {
            _errorControlName = ResolveErrorControlName(input);
        }

        _errorDraftId = _activeDraft!.DraftId;
        RefreshErrorCommands();
        if (reveal)
        {
            LocateError();
        }
    }

    private void LocateError()
    {
        if (!CanLocateError)
        {
            return;
        }

        SelectedInspectorTab = 0;
        if (_errorControlName is { } name)
        {
            ErrorFocusRequested?.Invoke(name);
        }
    }
}
