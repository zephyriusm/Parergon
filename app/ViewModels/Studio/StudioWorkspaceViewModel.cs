using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Diagnostics;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels.Shared;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Studio;

/// <summary>A Studio session owns its inputs, selection, and isolated design draft.</summary>
public sealed partial class StudioWorkspaceViewModel : DisposableViewModelBase
{
    private readonly ITemplateLibraryRepository                              _repository;
    private readonly StudioSaveService                                       _saveService;
    private readonly StudioDraftFactory                                      _factory;
    private readonly StudioStructureEditor                                   _structureEditor;
    private readonly TemplateDocumentSerializer                              _serializer;
    private readonly ILocalizationService                                    _localization;
    private readonly LibraryThumbnailService?                                _thumbnailService;
    private readonly UserTemplateThumbnailStore?                             _thumbnails;
    private readonly SamplePhotoRegistry?                                    _samples;
    private readonly Services.Configuration.ApplicationConfigurationService? _configuration;
    private readonly IDiagnosticReporter                                     _diagnostics;
    private readonly CancellationTokenSource                                 _lifetime = new();
    private          StudioDraft?                                            _activeDraft;
    private          TemplateDefinition?                                     _displayedDefinition;
    private          StudioLibraryEntryViewModel?                            _selectedLibraryEntry;
    private          StudioNodeViewModel?                                    _selectedNode;
    private          StudioNodeEditorViewModel?                              _nodeEditor;
    private          bool                                                    _initialized;
    private          bool                                                    _isBusy;
    private          bool                                                    _isSaving;
    private          string                                                  _errorMessage        = "";
    private          string                                                  _notificationMessage = "";
    private          DiagnosticEntry?                                        _errorDiagnostic;
    private          DiagnosticEntry?                                        _previewDiagnostic;
    private          bool                                                    _isNamingDialogOpen;
    private          bool                                                    _isDraftChangeConfirmationOpen;
    private          string                                                  _saveName = "";
    private          StudioSaveOperation                                     _namingOperation;
    private          Action?                                                 _pendingDraftChange;
    private          bool                                                    _isRebuildingTree;
    private          bool                                                    _isLibraryExpanded;
    private          CancellationTokenSource?                                _liveApplyCancellation;
    private          long                                                    _liveSession;

    public StudioWorkspaceViewModel(ITemplateLibraryRepository repository, StudioSaveService saveService,
        StudioDraftFactory factory, StudioStructureEditor structureEditor, TemplateDocumentSerializer serializer,
        ILocalizationService localization, ITemplatePreviewService? previewService = null,
        StudioCompositionEditor? compositionEditor = null, LibraryThumbnailService? thumbnailService = null,
        StudioSamplePhoto? samplePhoto = null, UserTemplateThumbnailStore? thumbnails = null,
        Services.Fonts.FontRegistry? fonts = null,
        StudioOverflowCheckService? overflowCheck = null,
        Services.Templates.Gallery.GalleryInstanceService? galleryInstances = null,
        Services.Logos.LogoRegistry? logos = null, Services.Fonts.IFontFallbackHintService? fontHints = null,
        Services.Configuration.ApplicationConfigurationService? configuration = null,
        SamplePhotoRegistry? samples = null,
        Services.Images.ImageDataFormatter? imageDataFormatter = null,
        IDiagnosticReporter? diagnostics = null)
    {
        _diagnostics   = diagnostics ?? AppDiagnosticReporter.Shared;
        _configuration = configuration;
        var initialDensity = configuration?.Configuration.Global.AnnotationDensity
                             ?? Models.Configuration.AnnotationDensityLevel.Standard;
        _annotationDensity = Enum.IsDefined(initialDensity)
            ? initialDensity
            : Models.Configuration.AnnotationDensityLevel.Standard;
        _lastActiveAnnotationDensity = _annotationDensity == Models.Configuration.AnnotationDensityLevel.Off
            ? Models.Configuration.AnnotationDensityLevel.Standard
            : _annotationDensity;
        _galleryInstances = galleryInstances;
        _logos            = logos;
        _fontHints        = fontHints;
        _overflowCheck    = overflowCheck;
        _fonts            = fonts;
        _thumbnails       = thumbnails;
        _samples          = samples;
        _repository       = repository;
        _saveService      = saveService;
        _factory          = factory;
        _structureEditor  = structureEditor;
        _serializer       = serializer;
        _localization     = localization;
        _imageDataFormatter = imageDataFormatter ?? new Services.Images.ImageDataFormatter(
            new Services.Images.ImageColorProfileResolver(), localization);
        ImageData = new ImageDataViewModel(
            localization,
            ApplyStudioImageMetadataOverride,
            resetSingleOverride: ResetStudioImageMetadataOverride,
            allowBatchEdit: false);
        _thumbnailService = thumbnailService ??
                            (thumbnails is null ? null : new LibraryThumbnailService(userThumbnails: thumbnails));
        _samplePhoto = samplePhoto;
        LibraryBrowser = new(LibraryEntries, localization);
        LibraryBrowser.SelectionChanged += entry => SelectedLibraryEntry = entry;
        _compositionEditor = compositionEditor ?? new StudioCompositionEditor(serializer);
        _previewService = previewService;
        RefreshPreviewCommand = new AsyncRelayCommand(RefreshPreviewAsync, () => CanRefreshPreview);
        ResetToSamplePhotoCommand = new AsyncRelayCommand(ResetToSamplePhotoAsync, () => CanResetToSamplePhoto);
        LocateErrorCommand = new RelayCommand(LocateError, () => CanLocateError);
        NewCommand = new RelayCommand(() => BeginNew(StudioStarterLayouts.TopBottom), () => CanChangeDraft);
        OpenSelectedCommand =
            new AsyncRelayCommand(OpenSelectedAsync, () => CanChangeDraft && SelectedLibraryEntry is not null);
        RefreshLibraryCommand =
            new AsyncRelayCommand(RefreshLibraryAsync, () => !IsBusy && !IsSaving && !IsModalOpen && !IsDisposed);
        CloseDraftCommand = new RelayCommand(BeginCloseDraft, () => HasDraft && CanChangeDraft);
        DeleteCurrentTemplateCommand = new RelayCommand(BeginDeleteCurrentTemplate, () => CanDeleteCurrentTemplate);
        ApplyInputsCommand = new RelayCommand(() => TryApplyInputs(), () => CanEdit && !IsSaving && HasPendingInputs);
        DiscardInputsCommand = new RelayCommand(DiscardInputs, () => CanEdit && HasPendingInputs);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => CanSave);
        SaveAsCommand = new RelayCommand(() => BeginNaming(StudioSaveOperation.SaveAs), () => CanSave);
        SaveCopyCommand = new RelayCommand(() => BeginNaming(StudioSaveOperation.SaveCopy), () => CanSave);
        ConfirmNameCommand = new AsyncRelayCommand(ConfirmNameAsync, () => IsNamingDialogOpen && !IsSaving);
        ConfirmDiscardCommand = new RelayCommand(ConfirmDraftChange, () => IsDraftChangeConfirmationOpen && !IsSaving);
        CancelDialogCommand = new RelayCommand(CancelDialog, () => IsModalOpen && !IsSaving && !IsBusy);
        RenameLibraryEntryCommand = new RelayCommand(() => BeginLibraryOperation(false), () => CanManageSelectedEntry);
        DeleteLibraryEntryCommand = new RelayCommand(() => BeginLibraryOperation(true), () => CanManageSelectedEntry);
        ConfirmLibraryOperationCommand = new AsyncRelayCommand(ConfirmLibraryOperationAsync,
            () => IsLibraryDialogOpen && !IsBusy && !IsSaving);
        AddTextCommand      = AddCommand(StudioNewNodeKind.Text);
        AddContainerCommand = AddCommand(StudioNewNodeKind.Container);
        AddLogoCommand      = AddCommand(StudioNewNodeKind.Logo);
        RemoveNodeCommand = new RelayCommand(RemoveSelection,
            () => CanStructureEdit && OutlineSelection.Any(node => !node.IsRoot));
        MoveUpCommand   = new RelayCommand(() => MoveNode(-1), () => CanMoveNode(-1));
        MoveDownCommand = new RelayCommand(() => MoveNode(1), () => CanMoveNode(1));
        UndoCommand     = new RelayCommand(() => RestoreHistory(redo: false), () => CanUndo);
        RedoCommand     = new RelayCommand(() => RestoreHistory(redo: true), () => CanRedo);
        AddFramePlacementCommand =
            new RelayCommand(() => AddPlacement(false), () => CanStructureEdit && IsFrameSideAvailable);
        AddOverlayPlacementCommand = new RelayCommand(() => AddPlacement(true), () => CanStructureEdit);
        DuplicatePlacementCommand  = new RelayCommand(CopyPlacement, () => CanCopyPlacement);
        RemovePlacementCommand = new RelayCommand(() => RemovePlacement(false),
            () => CanStructureEdit && SelectedPlacement is not null);
        RemovePlacementWithDependentsCommand = new RelayCommand(() => RemovePlacement(true),
            () => CanStructureEdit && SelectedPlacement is not null);
        DuplicateNodeCommand = new RelayCommand(() => TransferNode(true),
            () => CanStructureEdit && SelectedNode is { IsRoot: false } && MoveDestination is not null);
        MoveToContainerCommand = new RelayCommand(() => TransferNode(false),
            () => CanStructureEdit && SelectedNode is { IsRoot: false } && MoveDestination is not null);
        ConvertToStackCommand = new RelayCommand(() => ConvertLayout(false),
            () => CanStructureEdit && SelectedNode?.Node is ContainerNode { Layout: GridLayout });
        ConvertToGridCommand = new RelayCommand(() => ConvertLayout(true),
            () => CanStructureEdit && SelectedNode?.Node is ContainerNode { Layout: StackLayout });
        InitializeCards();
        InitializeTemplates();
        _localization.CultureChanged       += OnCultureChanged;
        ValidationErrors.CollectionChanged += OnValidationErrorsChanged;
    }

    public  StudioDraft? ActiveDraft => _activeDraft;
    public  bool HasDraft => _activeDraft is { IsClosed: false };
    public  bool HasUnsavedChanges => HasDraft && _activeDraft!.HasUnsavedChanges;
    public  bool HasPendingInputs => HasDraft && _activeDraft!.InputBuffers.Count != 0;
    public  string DraftDisplayName => HasDraft ? _activeDraft!.Metadata.Name : "";
    public  string DraftDescription => HasDraft ? _activeDraft!.Metadata.Description : "";
    public  ImmutableArray<InfoBar> InfoBars => HasDraft ? [.. _activeDraft!.WorkingDefinition.InfoBars] : [];
    public  bool IsBusy => _isBusy;
    public  bool IsSaving => _isSaving;
    public  bool IsModalOpen => IsNamingDialogOpen || IsDraftChangeConfirmationOpen || IsLibraryDialogOpen;
    public  bool IsNamingDialogOpen => _isNamingDialogOpen;
    public  bool IsDraftChangeConfirmationOpen => _isDraftChangeConfirmationOpen;
    public  bool CanEdit => HasDraft && !IsBusy && !IsModalOpen && !IsDisposed;
    public  bool HasSelectedNode => SelectedNode is not null;
    private bool CanChangeDraft => !IsBusy && !IsSaving && !IsModalOpen && !IsDisposed;

    private bool CanSave => HasDraft && CanChangeDraft;

    // Pending input is published (or dropped when invalid) before a command runs, so it never blocks one.
    private bool CanStructureEdit => CanEdit && !IsSaving;
    public  bool CanUndo          => CanStructureEdit && (_activeDraft!.CanUndo || HasPendingInputs);
    public  bool CanRedo          => CanStructureEdit && _activeDraft!.CanRedo && !HasPendingInputs;

    public ObservableCollection<StudioLibraryEntryViewModel> LibraryEntries
    {
        get;
    } = [];

    public TemplateLibraryBrowserViewModel LibraryBrowser
    {
        get;
    }

    /// <summary>While editing, whether the template drawer covers the outline.</summary>
    public bool IsLibraryExpanded
    {
        get => _isLibraryExpanded;
        set
        {
            if (SetProperty(ref _isLibraryExpanded, value))
            {
                OnPropertyChanged(nameof(ShowsTemplateDrawer));
            }
        }
    }

    public ObservableCollection<StudioNodeViewModel> RootNodes
    {
        get;
    } = [];

    public ObservableCollection<string> ValidationErrors
    {
        get;
    } = [];

    public StudioNodeEditorViewModel? NodeEditor               => _nodeEditor;
    public string                     ErrorMessage             => _errorMessage;
    public string                     NotificationMessage      => _notificationMessage;
    public bool                       HasError                 => ErrorMessage.Length != 0;
    public bool                       HasNotification          => NotificationMessage.Length != 0;
    public bool                       HasValidationErrors      => ValidationErrors.Count != 0;
    public DiagnosticEntry?           ErrorDiagnostic          => _errorDiagnostic;
    public DiagnosticEntry?           PreviewDiagnostic        => _previewDiagnostic;
    public DiagnosticEntry?           ActiveDiagnostic         => _errorDiagnostic ?? _previewDiagnostic;
    public bool                       HasStatusBarDiagnostic   => ActiveDiagnostic is not null;
    public string                     StatusBarDiagnosticText  => ActiveDiagnostic?.SingleLineSummary ?? string.Empty;
    public bool                       IsStatusBarError         => ActiveDiagnostic is { IsErrorTone: true };
    public bool                       IsStatusBarWarning       => ActiveDiagnostic is { IsWarningTone: true };
    public bool                       HasStatusBarNotification => !HasStatusBarDiagnostic && HasNotification;

    public string NamingDialogTitle => _namingOperation switch
    {
        StudioSaveOperation.SaveCopy => Text("Studio_SaveCopyTitle", "Save a template copy"),
        StudioSaveOperation.Save => Text("Studio_SaveTitle", "Save template"),
        _ => Text("Studio_SaveAsTitle", "Save template as"),
    };

    public string NamingDialogHint => _namingOperation switch
    {
        StudioSaveOperation.Save => Text("Studio_SaveNameHint",
            "Give this template a name before saving it to My templates, or keep the suggested name."),
        StudioSaveOperation.SaveCopy => Text("Studio_SaveCopyNameHint",
            "Enter a name for the independent copy saved to My templates."),
        _ => Text("Studio_SaveAsNameHint", "Enter a new name to save this design as a separate template."),
    };

    private bool IsDefaultNewTemplateName(string? name) => string.IsNullOrWhiteSpace(name)
                                                           || name == Text("Studio_NewTemplateName",
                                                               "Untitled template")
                                                           || name == "Untitled template" || name == "未命名模板";

    public StudioLibraryEntryViewModel? SelectedLibraryEntry
    {
        get => _selectedLibraryEntry;
        set
        {
            if (!SetProperty(ref _selectedLibraryEntry, value))
            {
                return;
            }

            LibraryBrowser.SelectedEntry = value;
            RefreshCommands();
        }
    }

    public StudioNodeViewModel? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (_isRebuildingTree)
            {
                return;
            }

            if (ReferenceEquals(_selectedNode, value))
            {
                return;
            }

            var id = value?.NodeId;
            SettleInputs();
            // Publishing may have rebuilt the tree; select the same object in the current one.
            SetSelectedNode(id is null ? null : Flatten(RootNodes).FirstOrDefault(node => node.NodeId == id) ?? value);
        }
    }

    public string MetadataName
    {
        get => ReadInput("studio.name", HasDraft ? _activeDraft!.Metadata.Name : "");
        set
        {
            if (!HasDraft)
            {
                return;
            }

            SetInput("studio.name", value, _activeDraft!.Metadata.Name);
            OnPropertyChanged();
        }
    }

    public string MetadataDescription
    {
        get => ReadInput("studio.description", HasDraft ? _activeDraft!.Metadata.Description : "");
        set
        {
            if (!HasDraft)
            {
                return;
            }

            SetInput("studio.description", value, _activeDraft!.Metadata.Description);
            OnPropertyChanged();
        }
    }

    /// <summary>Tags separated by commas.</summary>
    public string MetadataTags
    {
        get => ReadInput("studio.tags", HasDraft ? string.Join(", ", _activeDraft!.Metadata.Tags) : "");
        set
        {
            if (!HasDraft)
            {
                return;
            }

            SetInput("studio.tags", value, string.Join(", ", _activeDraft!.Metadata.Tags));
            OnPropertyChanged();
        }
    }

    public string SaveName
    {
        get => _saveName;
        set => SetProperty(ref _saveName, value);
    }

    public RelayCommand NewCommand
    {
        get;
    }

    public AsyncRelayCommand OpenSelectedCommand
    {
        get;
    }

    public AsyncRelayCommand RefreshLibraryCommand
    {
        get;
    }

    public RelayCommand CloseDraftCommand
    {
        get;
    }

    public RelayCommand DeleteCurrentTemplateCommand
    {
        get;
    }

    public RelayCommand ApplyInputsCommand
    {
        get;
    }

    public RelayCommand DiscardInputsCommand
    {
        get;
    }

    public AsyncRelayCommand SaveCommand
    {
        get;
    }

    public RelayCommand SaveAsCommand
    {
        get;
    }

    public RelayCommand SaveCopyCommand
    {
        get;
    }

    public AsyncRelayCommand ConfirmNameCommand
    {
        get;
    }

    public RelayCommand ConfirmDiscardCommand
    {
        get;
    }

    public RelayCommand CancelDialogCommand
    {
        get;
    }

    public RelayCommand RenameLibraryEntryCommand
    {
        get;
    }

    public RelayCommand DeleteLibraryEntryCommand
    {
        get;
    }

    public AsyncRelayCommand ConfirmLibraryOperationCommand
    {
        get;
    }

    public RelayCommand AddTextCommand
    {
        get;
    }

    public RelayCommand AddContainerCommand
    {
        get;
    }

    public RelayCommand AddLogoCommand
    {
        get;
    }

    public RelayCommand RemoveNodeCommand
    {
        get;
    }

    public RelayCommand MoveUpCommand
    {
        get;
    }

    public RelayCommand MoveDownCommand
    {
        get;
    }

    public RelayCommand UndoCommand
    {
        get;
    }

    public RelayCommand RedoCommand
    {
        get;
    }

    public void OpenDraft(StudioDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.IsClosed)
        {
            throw new InvalidOperationException("A closed Studio draft cannot be opened again.");
        }

        if (ReferenceEquals(_activeDraft, draft))
        {
            RefreshDraftState();
            return;
        }

        if (_activeDraft is { IsClosed: false })
        {
            throw new InvalidOperationException("Close the current Studio draft before opening another one.");
        }

        _activeDraft      = draft;
        _isCanvasSelected = false;
        _overflowRows     = [];
        _overflowSummary  = "";
        ClearErrorLocation();
        IsLibraryExpanded    = false;
        _selectedPlacement   = null;
        _displayedDefinition = null;
        OnPropertyChanged(nameof(ActiveDraft));
        RebuildTree(null);
        RefreshDraftState();
        ShowSampleIfNoPhoto();
    }

    public void RefreshDraftState()
    {
        if (!ReferenceEquals(_displayedDefinition, HasDraft ? _activeDraft!.WorkingDefinition : null))
        {
            RebuildTree(_selectedNode?.NodeId);
        }

        RefreshDesignTab();
        foreach (var name in new[]
                 {
                     nameof(HasDraft), nameof(ShowsChoosePhotoHint), nameof(HasUnsavedChanges),
                     nameof(HasPendingInputs), nameof(DraftDisplayName), nameof(DraftDescription), nameof(InfoBars),
                     nameof(MetadataName), nameof(MetadataDescription), nameof(MetadataTags), nameof(CanEdit)
                 })
        {
            OnPropertyChanged(name);
        }

        RefreshCommands();
        RefreshGalleryTrial();
        UpdatePreviewForDraft();
        RefreshFeedback();
        CheckDirectionAfterEdit();
    }

    public void ReportCloseBlocked() =>
        SetWarningError("Studio.Lifecycle",
            Text("Studio_CloseBusy", "Wait for the Studio operation to finish before closing."));

    internal void ReportGalleryApplyFailure(string message, Exception? exception = null) =>
        SetExecutionError("Studio.ApplyToGallery", message, exception);

    private void SetSelectedNode(StudioNodeViewModel? node)
    {
        ClearErrorLocation();
        _selectedNode = node;
        if (node is not null)
        {
            _isCanvasSelected = false;
        }

        // A selection made elsewhere (a command, the preview) replaces a multi-selection that does not include it.
        if (node is null || !_outlineSelection.Any(item => item.NodeId == node.NodeId))
        {
            _outlineSelection = [];
        }

        RefreshCompositionSelection(node);
        RefreshCards(node);
        // The same object after a publish keeps its editor, so the field being typed in keeps focus.
        var buffered =
            _activeDraft?.InputBuffers.Keys.Any(key => key.StartsWith("studio.node.", StringComparison.Ordinal)) ==
            true;
        if (node is null)
        {
            _nodeEditor = null;
        }
        else if (buffered || _nodeEditor?.TryRebase(node.Node) != true)
        {
            _nodeEditor = new StudioNodeEditorViewModel(node.Node, SetInput, _activeDraft?.InputBuffers);
            _nodeEditor.LocalizeOptions(_localization);
        }

        RefreshArrangementRoom();
        RefreshTextStyleEditor(node);
        RefreshObjectPanel(node);
        RefreshContentEditor(node);
        OnPropertyChanged(nameof(SelectedNode));
        FollowSelectionInCentre();
        OnPropertyChanged(nameof(NodeEditor));
        OnPropertyChanged(nameof(HasSelectedNode));
        RefreshDesignTab();
        OnPropertyChanged(nameof(DirectionHint));
        OnPropertyChanged(nameof(HasDirectionHint));
        RefreshCommands();
    }

    private void RebuildTree(string? selectedId)
    {
        _isRebuildingTree = true;
        try
        {
            RootNodes.Clear();
            _displayedDefinition = HasDraft ? _activeDraft!.WorkingDefinition : null;
            if (_displayedDefinition is not null)
            {
                var definition = _displayedDefinition;
                foreach (var bar in definition.InfoBars)
                {
                    RootNodes.Add(new StudioNodeViewModel(bar.Root, bar.Id, null, 0, _localization,
                        node => ObjectName(definition, node, _localization), InfoBarName(definition, bar.Id)));
                }
            }

            var kept = _outlineSelection.Select(node => node.NodeId).ToHashSet(StringComparer.Ordinal);
            _outlineSelection = [.. Flatten(RootNodes).Where(node => kept.Contains(node.NodeId))];
            SetSelectedNode(Flatten(RootNodes).FirstOrDefault(node => node.NodeId == selectedId)
                            ?? (_isCanvasSelected ? null : RootNodes.FirstOrDefault()));
        }
        finally
        {
            _isRebuildingTree = false;
        }

        OnPropertyChanged(nameof(SelectedNode));
        OnPropertyChanged(nameof(SelectedPlacement));
    }

    private static IEnumerable<StudioNodeViewModel> Flatten(IEnumerable<StudioNodeViewModel> roots)
    {
        foreach (var node in roots)
        {
            yield return node;
            foreach (var child in Flatten(node.Children))
            {
                yield return child;
            }
        }
    }

    /// <summary>A new template from a starting layout; without a choice, a bar under the photo.</summary>
    private void BeginNew(string starter)
    {
        if (!CanChangeDraft)
        {
            return;
        }

        try
        {
            var draft = _factory.Create(Text("Studio_NewTemplateName", "Untitled template"), starter);
            RequestDraftChange(() => ReplaceDraft(draft));
        }
        catch (Exception exception) when (IsUserOperationFailure(exception))
        {
            ReportFailure(exception);
        }
    }

    private void BeginCloseDraft()
    {
        if (!CanChangeDraft || !HasDraft)
        {
            return;
        }

        RequestDraftChange(() => ReplaceDraft(null));
    }

    private void RequestDraftChange(Action change)
    {
        if (HasUnsavedChanges)
        {
            _pendingDraftChange            = change;
            _isDraftChangeConfirmationOpen = true;
            ModalStateChanged();
        }
        else
        {
            change();
        }
    }

    private void ConfirmDraftChange()
    {
        if (!IsDraftChangeConfirmationOpen || IsSaving)
        {
            return;
        }

        var pending = _pendingDraftChange;
        _pendingDraftChange            = null;
        _isDraftChangeConfirmationOpen = false;
        ModalStateChanged();
        try
        {
            pending?.Invoke();
        }
        catch (Exception exception)
        {
            ReportFailure(exception);
        }
    }

    private void ReplaceDraft(StudioDraft? draft)
    {
        _afterSaveCallback = null;
        _activeDraft?.Close();
        _activeDraft         = null;
        _displayedDefinition = null;
        ValidationErrors.Clear();
        SetError("");
        SetNotification("");
        if (draft is not null)
        {
            OpenDraft(draft);
        }
        else
        {
            IsGalleryView = false;
            RebuildTree(null);
            OnPropertyChanged(nameof(ActiveDraft));
            RefreshDraftState();
        }
    }

    private void CancelDialog()
    {
        if (IsSaving || IsBusy)
        {
            return;
        }

        _afterSaveCallback             = null;
        _isNamingDialogOpen            = false;
        _isDraftChangeConfirmationOpen = false;
        _pendingDraftChange            = null;
        _libraryOperationEntry         = null;
        _activeDeleteTarget            = null;
        _deleteLibraryEntry            = false;
        ClosePendingPhotoEffectDraft();
        NotifyLibraryDialogChanged();
        ModalStateChanged();
    }

    private void ModalStateChanged()
    {
        OnPropertyChanged(nameof(IsNamingDialogOpen));
        OnPropertyChanged(nameof(IsDraftChangeConfirmationOpen));
        OnPropertyChanged(nameof(IsLibraryDialogOpen));
        OnPropertyChanged(nameof(IsLibraryRename));
        OnPropertyChanged(nameof(IsLibraryDelete));
        OnPropertyChanged(nameof(IsModalOpen));
        OnPropertyChanged(nameof(CanEdit));
        RefreshCommands();
    }

    private void SetBusy(bool value)
    {
        SetProperty(ref _isBusy, value, nameof(IsBusy));
        RefreshDraftState();
    }

    private void SetSaving(bool value)
    {
        SetProperty(ref _isSaving, value, nameof(IsSaving));
        RefreshDraftState();
        // Input typed while saving waited for the save; publish it now.
        if (!value)
        {
            ScheduleLiveApply();
        }
    }

    private void SetError(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            ApplyErrorDiagnostic(null, "");
            return;
        }

        var entry = _diagnostics.ReportWarning("Studio.Operation", value, contextSummary: BuildDiagnosticContext());
        ApplyErrorDiagnostic(entry, value);
    }

    private void SetValidationError(
        string source,
        string message,
        string? controlName = null,
        Exception? exception = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            ApplyErrorDiagnostic(null, "");
            return;
        }

        var entry = _diagnostics.ReportInputValidation(source, message, controlName: controlName, exception: exception);
        ApplyErrorDiagnostic(entry, message);
    }

    private void SetWarningError(string source, string message, Exception? exception = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            ApplyErrorDiagnostic(null, "");
            return;
        }

        var entry = _diagnostics.ReportWarning(source, message, contextSummary: BuildDiagnosticContext(),
            exception: exception);
        ApplyErrorDiagnostic(entry, message);
    }

    private void SetExecutionError(
        string source,
        string message,
        Exception? exception = null,
        IReadOnlyList<string>? details = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            ApplyErrorDiagnostic(null, "");
            return;
        }

        var entry = _diagnostics.ReportError(
            source,
            message,
            exception: exception,
            contextSummary: BuildDiagnosticContext(),
            details: details);
        ApplyErrorDiagnostic(entry, message);
    }

    private void ApplyErrorDiagnostic(DiagnosticEntry? diagnostic, string message)
    {
        ClearErrorLocation();
        _errorDiagnostic = diagnostic;
        SetProperty(ref _errorMessage, message, nameof(ErrorMessage));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ErrorDiagnostic));
        NotifyStatusBarDiagnosticChanged();
        OnPropertyChanged(nameof(DraftStateText));
        OnPropertyChanged(nameof(DraftStateHint));
    }

    private void NotifyStatusBarDiagnosticChanged()
    {
        OnPropertyChanged(nameof(ActiveDiagnostic));
        OnPropertyChanged(nameof(HasStatusBarDiagnostic));
        OnPropertyChanged(nameof(StatusBarDiagnosticText));
        OnPropertyChanged(nameof(IsStatusBarError));
        OnPropertyChanged(nameof(IsStatusBarWarning));
        OnPropertyChanged(nameof(HasStatusBarNotification));
    }

    private string? BuildDiagnosticContext()
    {
        var parts = new List<string>(3);
        if (HasDraft)
        {
            var templateLabel = _activeDraft!.SaveTarget?.TemplateId is { Length: > 0 } id
                ? $"{DraftDisplayName} ({id})"
                : DraftDisplayName;
            if (!string.IsNullOrWhiteSpace(templateLabel))
            {
                parts.Add(templateLabel);
            }
        }

        if (!string.IsNullOrWhiteSpace(PreviewPhotoName))
        {
            parts.Add(PreviewPhotoName);
        }

        if (!string.IsNullOrWhiteSpace(PreviewContextSummary))
        {
            parts.Add(PreviewContextSummary);
        }

        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private void SetNotification(string value)
    {
        SetProperty(ref _notificationMessage, value, nameof(NotificationMessage));
        OnPropertyChanged(nameof(HasNotification));
        OnPropertyChanged(nameof(HasStatusBarNotification));
    }

    private void OnValidationErrorsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasValidationErrors));
    }

    private string Text(string key, string fallback) => _localization.Get(key, fallback);

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(NamingDialogTitle));
        OnPropertyChanged(nameof(NamingDialogHint));
        OnPropertyChanged(nameof(LibraryDialogTitle));
        OnPropertyChanged(nameof(LibraryDialogMessage));
        OnPropertyChanged(nameof(LibraryDialogConfirmText));
        OnPropertyChanged(nameof(DeleteCurrentTemplateToolTip));
        OnPropertyChanged(nameof(AnnotationDensityLabel));
        OnPropertyChanged(nameof(AnnotationDensityDescription));
        RefreshLayoutPanel(rebuild: true);
        RebuildTree(_selectedNode?.NodeId);
        OnPropertyChanged(nameof(PreviewContextSummary));
        RefreshStudioImageDataLocalization();
        RefreshTemplateLocalization();
        RefreshFeedback();
    }

    private void RefreshCommands()
    {
        foreach (var command in new IRelayCommand[]
                 {
                     NewCommand, OpenSelectedCommand, RefreshLibraryCommand, CloseDraftCommand,
                     DeleteCurrentTemplateCommand, ApplyInputsCommand, DiscardInputsCommand, SaveCommand,
                     SaveAsCommand, SaveCopyCommand, ConfirmNameCommand, ConfirmDiscardCommand, CancelDialogCommand,
                     AddTextCommand, AddContainerCommand, AddLogoCommand, RemoveNodeCommand, MoveUpCommand,
                     MoveDownCommand, UndoCommand, RedoCommand, RenameLibraryEntryCommand,
                     DeleteLibraryEntryCommand, ConfirmLibraryOperationCommand
                 })
        {
            command.NotifyCanExecuteChanged();
        }

        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(CanDeleteCurrentTemplate));
        OnPropertyChanged(nameof(DeleteCurrentTemplateToolTip));
        RefreshCompositionCommands();
        RefreshCardCommands();
        RefreshTemplateCommands();
        RefreshOutlineCommands();
        ApplyDirectionSuggestionCommand.NotifyCanExecuteChanged();
        RefreshPreviewCommand.NotifyCanExecuteChanged();
        ResetToSamplePhotoCommand.NotifyCanExecuteChanged();
        _togglePreviewGuidesCommand?.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanChoosePreviewPhoto));
        OnPropertyChanged(nameof(CanResetToSamplePhoto));
        RefreshErrorCommands();
    }

    protected override void OnDisposing()
    {
        CancelLiveApply();
        _galleryTrial?.Dispose();
        _pendingDraftChange = null;
        ClosePendingPhotoEffectDraft();
        ClearPreview();
        ValidationErrors.CollectionChanged -= OnValidationErrorsChanged;
        _localization.CultureChanged       -= OnCultureChanged;
        _lifetime.Cancel();
        _lifetime.Dispose();
        LibraryBrowser.Dispose();
    }
}
