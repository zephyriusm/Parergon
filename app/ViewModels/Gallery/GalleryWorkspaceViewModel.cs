using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Diagnostics;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Shared;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>Owns captured photo instances while reusing the photo collection and viewport.</summary>
public sealed partial class GalleryWorkspaceViewModel : ViewModelBase, IDisposable
{
    private readonly ITemplateLibraryRepository    _repository;
    private readonly GalleryInstanceService        _instances;
    private readonly IGalleryTemplateRenderService _renderer;
    private readonly ILocalizationService          _localization;
    private readonly IDiagnosticReporter           _diagnostics;
    private readonly LogoRegistry?                 _logos;
    private readonly LibraryThumbnailService?      _thumbnailService;
    private readonly CancellationTokenSource       _lifetime = new();
    private          bool                          _initialized;
    private          bool                          _disposed;
    private          bool                          _isBusy;
    private          bool                          _isExportDialogOpen;
    private          string                        _error = "";
    private          DiagnosticEntry?              _workspaceDiagnostic;
    private          DiagnosticEntry?              _previewDiagnostic;
    private          long                          _contextRevision;
    private          StudioLibraryEntryViewModel?  _selectedTemplate;

    private readonly Dictionary<string, (long Revision, List<GalleryFieldEditorViewModel> Fields)> _fieldEditors =
        new(StringComparer.Ordinal);

    public GalleryWorkspaceViewModel(GalleryPhotoSessionViewModel session, ITemplateLibraryRepository repository,
        GalleryInstanceService instances, IGalleryTemplateRenderService renderer,
        ILocalizationService? localization = null, LogoRegistry? logos = null,
        LibraryThumbnailService? thumbnailService = null,
        FontRegistry? fonts = null, IFontFallbackHintService? fontHints = null,
        UserTemplateThumbnailStore? thumbnails = null,
        IDiagnosticReporter? diagnostics = null)
    {
        Session                         =  session ?? throw new ArgumentNullException(nameof(session));
        _repository                     =  repository ?? throw new ArgumentNullException(nameof(repository));
        _instances                      =  instances ?? throw new ArgumentNullException(nameof(instances));
        _renderer                       =  renderer ?? throw new ArgumentNullException(nameof(renderer));
        _localization                   =  localization ?? LocalizationService.English;
        _diagnostics                    =  diagnostics ?? AppDiagnosticReporter.Shared;
        _logos                          =  logos;
        _thumbnailService               =  thumbnailService ??
                                           (thumbnails is null
                                               ? null
                                               : new LibraryThumbnailService(userThumbnails: thumbnails));
        LibraryBrowser                  =  new(LibraryEntries, _localization);
        LibraryBrowser.SelectionChanged += entry => SelectedTemplate = entry;
        RefreshLibraryCommand           =  new AsyncRelayCommand(RefreshLibraryAsync, () => !IsBusy && !_disposed);
        CreateStudioDraftCommand = new RelayCommand(CreateStudioDraft,
            () => ActiveInstance is not null && !IsBusy && !HasPendingInputs && !Session.IsExporting);
        RefreshPreviewCommand     = new RelayCommand(RefreshPreview, () => HasInstance && !_disposed);
        RequestExportCommand      = new AsyncRelayCommand(RequestExportAsync, () => CanRequestExport);
        ConfirmExportCommand      = new AsyncRelayCommand(ConfirmExportAsync, () => CanExport);
        CancelExportDialogCommand = new RelayCommand(CancelExportDialog);
        Session.ConnectExport(ExportSelectedAsync, () => CanExport);
        Session.PhotoChanged                 += OnPhotoChanged;
        Session.PhotoMetadataChanged         += OnPhotoMetadataChanged;
        Session.PreviewRequested             += RequestPreview;
        Session.PropertyChanged              += OnSessionChanged;
        Session.OutputEditor.PropertyChanged += OnOutputEditorChanged;
        Session.Images.CollectionChanged     += OnPhotosChanged;
        Session.ImageData.PropertyChanged    += OnImageDataCloseStateChanged;
        InitializeInstanceEditing(fonts, fontHints);
    }

    public event Action<StudioDraft, string?, ImageMetadataOverride?, double?>? StudioDraftRequested;

    public GalleryPhotoSessionViewModel Session
    {
        get;
    }

    public ObservableCollection<StudioLibraryEntryViewModel> LibraryEntries
    {
        get;
    } = [];

    public TemplateLibraryBrowserViewModel LibraryBrowser
    {
        get;
    }

    public ObservableCollection<GalleryFieldEditorViewModel> Fields
    {
        get;
    } = [];

    public GalleryWatermarkInstance? ActiveInstance => Session.SelectedImage?.WatermarkInstance;

    public string ActiveTemplateName =>
        ActiveInstance?.Metadata.Name ?? Text("Gallery_NoTemplate", "Choose a template");

    public bool HasInstance => ActiveInstance is not null;
    public bool IsBusy      => _isBusy;

    public bool IsExportDialogOpen
    {
        get => _isExportDialogOpen;
        private set
        {
            if (!SetProperty(ref _isExportDialogOpen, value))
            {
                return;
            }

            OnPropertyChanged(nameof(ActiveExportDialogEditor));
            OnPropertyChanged(nameof(ExportDialogSummary));
            RefreshCommands();
        }
    }

    public OutputEditorViewModel? ActiveExportDialogEditor => IsExportDialogOpen ? Session.OutputEditor : null;

    public bool IsImportErrorDialogOpen => Session.IsImportErrorDialogOpen;

    public string ExportDialogSummary => string.Format(_localization.Culture,
        Text("Output_DialogSelectionSummary", "{0} photo(s) selected for export"), Session.SelectedImageCount);

    public string Error            => _error;
    public bool   HasError         => Error.Length != 0;
    public DiagnosticEntry? WorkspaceDiagnostic => _workspaceDiagnostic;
    public DiagnosticEntry? PreviewDiagnostic   => _previewDiagnostic;
    public DiagnosticEntry? ActiveDiagnostic    => _workspaceDiagnostic ?? _previewDiagnostic ?? Session.SessionDiagnostic;
    public bool HasStatusBarDiagnostic          => ActiveDiagnostic is not null;
    public string StatusBarDiagnosticText       => ActiveDiagnostic?.SingleLineSummary ?? string.Empty;
    public bool IsStatusBarError                => ActiveDiagnostic is { IsErrorTone: true };
    public bool IsStatusBarWarning              => ActiveDiagnostic is { IsWarningTone: true };
    public bool   HasPendingInputs => Fields.Any(editor => editor.IsDirty);

    public bool CanApplyDraft => !_disposed && !IsBusy && !_isFlushingEdits && !Session.IsExporting
                                 && Session.Images.Any(photo => photo.IsSelected) && !HasPendingInputs;

    public bool CanRequestExport => !_disposed && !IsBusy && !_isFlushingEdits && !Session.IsExporting
                                    && Session.Images.Any(photo => photo.IsSelected) && Session.Images
                                        .Where(photo => photo.IsSelected)
                                        .All(photo => photo.WatermarkInstance is not null);

    public bool CanExport =>
        CanRequestExport && Session.OutputEditor.IsConfigured && !Session.OutputEditor.HasSuffixError;

    public AsyncRelayCommand RefreshLibraryCommand
    {
        get;
    }

    public RelayCommand CreateStudioDraftCommand
    {
        get;
    }

    public RelayCommand RefreshPreviewCommand
    {
        get;
    }

    public AsyncRelayCommand RequestExportCommand
    {
        get;
    }

    public AsyncRelayCommand ConfirmExportCommand
    {
        get;
    }

    public RelayCommand CancelExportDialogCommand
    {
        get;
    }

    public System.Windows.Input.ICommand ExportActionCommand =>
        Session.IsExporting ? Session.CancelExportCommand : RequestExportCommand;

    public StudioLibraryEntryViewModel? SelectedTemplate
    {
        get => _selectedTemplate;
        set
        {
            if (!SetProperty(ref _selectedTemplate, value))
            {
                return;
            }

            LibraryBrowser.SelectedEntry = value;
            OnTemplateSelectionChanged(value);
            RefreshCommands();
        }
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized || _disposed)
        {
            return;
        }

        _initialized = true;
        await RefreshLibraryAsync(cancellationToken);
    }

    private async Task RefreshLibraryAsync(CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return;
        }

        SetBusy(true);
        try
        {
            var selectedId = SelectedTemplate?.TemplateId;
            var results    = await _repository.LoadAllAsync(cancellationToken);
            if (_disposed)
            {
                return;
            }

            _suppressTemplateActivation = true;
            try
            {
                LibraryEntries.Clear();
                foreach (var result in results.Where(result => result.Document is not null))
                {
                    LibraryEntries.Add(new StudioLibraryEntryViewModel(result.Document!, _thumbnailService,
                        _localization));
                }

                SelectedTemplate =
                    LibraryBrowser.VisibleEntries.FirstOrDefault(entry => entry.TemplateId == selectedId) ??
                    LibraryBrowser.VisibleEntries.FirstOrDefault();
            }
            finally
            {
                _suppressTemplateActivation = false;
            }

            InitializePhotosFromSelection();
            // Refreshing library metadata is not a new choice of artwork.
            // Keep configured photos on their captured snapshots until an
            // explicit selection or subsequent photo navigation adopts one.
            RefreshFields();
            RequestPreview(_currentSource);
            var failedResults = results.Where(result => result.Error is not null).ToArray();
            if (failedResults.Length == 0)
            {
                SetError("");
            }
            else
            {
                var messages = failedResults.Select(result => result.Error!.Message).ToArray();
                SetExecutionError(
                    "Gallery.Library",
                    string.Join(Environment.NewLine, messages),
                    exception: failedResults[0].Error,
                    details: messages);
            }
        }
        catch (Exception exception)
        {
            if (!_disposed)
            {
                SetExecutionError("Gallery.Library", exception.Message, exception);
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    // Gallery has no PPI control: pt values use a consistent rendering
    // context rather than rewriting the template's declared units.
    private const double GalleryOutputPpi = 300;

    private static double? CapturePpi() => GalleryOutputPpi;

    /// <summary>The previewed photo with its edited shooting data, so Studio can preview a template on it.</summary>
    internal (string Path, ImageMetadataOverride? Metadata, double? Ppi)? CurrentPhotoContext() =>
        Session.SelectedImage is { } photo
            ? (photo.SourcePath, Session.CaptureMetadataOverride(photo), CapturePpi())
            : null;

    private void RefreshPreview()
    {
        _contextRevision = checked(_contextRevision + 1);
        InvalidatePreview();
        RequestPreview(_currentSource);
    }

    private GalleryPhotoRenderInput Input(ImageItemViewModel photo, TemplateSnapshot snapshot, double? ppi) =>
        new(photo.PhotoId, photo.SourcePath, snapshot, Session.CaptureMetadataOverride(photo), ppi);

    public async Task<bool> ApplyDraftAsync(StudioDraft draft, CancellationToken cancellationToken = default)
    {
        if (!CanApplyDraft)
        {
            return false;
        }

        try
        {
            var capture = _instances.CaptureDraft(draft);
            // Keep the newly captured Studio effect in this editing context.
            // Visiting a target again must not reactivate its older library
            // instance just because the draft has a detached source identity.
            (string Template, string Snapshot)? context = SelectedTemplate is { } entry
                ? (entry.TemplateId, entry.Document.CurrentRevision.Snapshot.ContentHash)
                : null;
            return await ApplyCapturedToPhotosAsync(
                _ => Task.FromResult<Func<string, GalleryWatermarkInstance>>(photoId =>
                    _instances.ApplyDraft(capture, photoId)), cancellationToken, context);
        }
        catch (Exception exception)
        {
            if (!_disposed)
            {
                SetExecutionError("Gallery.ApplyDraft", exception.Message, exception);
            }

            return false;
        }
    }

    /// <summary>同步已保存的正式模板条目并将其应用到当前勾选的照片。</summary>
    public async Task<bool> ApplyPublishedTemplateAsync(TemplateLibraryDocument document,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!CanApplyDraft)
        {
            return false;
        }

        try
        {
            var entry = new StudioLibraryEntryViewModel(document, _thumbnailService, _localization);
            _suppressTemplateActivation = true;
            try
            {
                var existing = LibraryEntries.FirstOrDefault(item => item.TemplateId == document.TemplateId);
                if (existing is not null)
                {
                    LibraryEntries.Remove(existing);
                }

                var index = 0;
                while (index < LibraryEntries.Count &&
                       StringComparer.Ordinal.Compare(LibraryEntries[index].Name, document.Name) <= 0)
                {
                    index++;
                }

                LibraryEntries.Insert(index, entry);
                SelectedTemplate = LibraryBrowser.VisibleEntries.Contains(entry)
                    ? entry
                    : LibraryEntries.FirstOrDefault(item => item.TemplateId == document.TemplateId);
            }
            finally
            {
                _suppressTemplateActivation = false;
            }

            var context = (document.TemplateId, document.CurrentRevision.Snapshot.ContentHash);
            return await ApplyCapturedToPhotosAsync(
                _ => Task.FromResult<Func<string, GalleryWatermarkInstance>>(photoId =>
                    _instances.Apply(document, photoId)), cancellationToken, context);
        }
        catch (Exception exception)
        {
            if (!_disposed)
            {
                SetExecutionError("Gallery.ApplyDraft", exception.Message, exception);
            }

            return false;
        }
    }

    private async Task<bool> ApplyCapturedToPhotosAsync(
        Func<CancellationToken, Task<Func<string, GalleryWatermarkInstance>>> captureSource,
        CancellationToken cancellationToken,
        (string Template, string Snapshot)? templateContext = null)
    {
        CancelAutoEdits();
        var targets = Session.Images.Where(photo => photo.IsSelected).Select(photo => (Photo: photo,
                Previous: photo.WatermarkInstance,
                Revision: photo.WatermarkInstance?.EditRevision, Metadata: Session.CaptureMetadataOverride(photo)))
            .ToArray();
        var contextRevision = _contextRevision;
        SetError("");
        SetBusy(true);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        try
        {
            var ppi            = CapturePpi();
            var createInstance = await captureSource(cancellation.Token);
            var candidates =
                new List<(ImageItemViewModel Photo, GalleryWatermarkInstance? Previous, GalleryWatermarkInstance Applied
                    )>();
            foreach (var (photo, previous, revision, metadata) in targets)
            {
                var candidate = createInstance(photo.PhotoId);
                await _renderer.ValidateAsync(new(photo.PhotoId, photo.SourcePath, candidate.Snapshot, metadata, ppi),
                    cancellation.Token);
                candidates.Add((photo, previous, candidate));
            }

            cancellation.Token.ThrowIfCancellationRequested();
            if (_disposed || contextRevision != _contextRevision || targets.Any(item =>
                    !Session.Images.Contains(item.Photo)
                    || !ReferenceEquals(item.Photo.WatermarkInstance, item.Previous) ||
                    item.Photo.WatermarkInstance?.EditRevision != item.Revision
                    || !Equals(Session.CaptureMetadataOverride(item.Photo), item.Metadata)))
            {
                throw new InvalidOperationException(Text("Gallery_StaleOperation",
                    "The captured photos or output context changed. Try again."));
            }

            var before = candidates.Select(candidate => CapturePhotoState(candidate.Photo)).ToArray();
            foreach (var candidate in candidates)
            {
                RememberCurrentTemplate(candidate.Photo);
                candidate.Photo.WatermarkInstance = candidate.Applied;
                RememberCurrentTemplate(candidate.Photo);
                if (templateContext is { } selected)
                {
                    _photoTemplates[(candidate.Photo.PhotoId, selected.Template, selected.Snapshot)] =
                        candidate.Applied;
                }
            }

            RecordHistory(before, candidates.Select(candidate => CapturePhotoState(candidate.Photo)).ToArray());
            SetError("");
            RefreshFields();
            InvalidatePreview();
            RequestPreview(_currentSource);
            return true;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception)
        {
            if (!_disposed)
            {
                SetExecutionError("Gallery.ApplyDraft", exception.Message, exception);
            }

            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task RequestExportAsync()
    {
        if (!CanRequestExport)
        {
            return;
        }

        if (Session.OutputEditor.SkipExportDialog && Session.OutputEditor.IsConfigured &&
            !Session.OutputEditor.HasSuffixError)
        {
            await ExportSelectedAsync();
            return;
        }

        OnPropertyChanged(nameof(ExportDialogSummary));
        IsExportDialogOpen = true;
    }

    private async Task ConfirmExportAsync()
    {
        if (!CanExport)
        {
            return;
        }

        IsExportDialogOpen = false;
        await ExportSelectedAsync();
    }

    private void CancelExportDialog() => IsExportDialogOpen = false;

    public async Task ExportSelectedAsync()
    {
        if (!CanExport)
        {
            return;
        }

        IsExportDialogOpen        = false;
        SelectedInspectorTabIndex = 2;
        try
        {
            var selected = Session.Images.Where(photo => photo.IsSelected).ToArray();
            if (!await FlushPendingEditsAsync(selected))
            {
                return;
            }

            if (_disposed || selected.Any(photo => !Session.Images.Contains(photo) || !photo.IsSelected))
            {
                return;
            }

            var ppi = CapturePpi();
            var inputs = selected.Select(photo => Input(photo,
                _instances.Materialize(photo.WatermarkInstance!).Snapshot, ppi)).ToArray();
            await Session.RunExportAsync(inputs, _renderer);
        }
        catch (Exception exception)
        {
            SetExecutionError("Gallery.Operation", exception.Message, exception);
        }
    }

    private void CreateStudioDraft()
    {
        if (ActiveInstance is null || HasPendingInputs)
        {
            return;
        }

        try
        {
            var ppi   = CapturePpi();
            var draft = _instances.CreateDraft(ActiveInstance);
            if (StudioDraftRequested is null)
            {
                draft.Close();
                return;
            }

            var photo = Session.SelectedImage!;
            StudioDraftRequested.Invoke(draft, photo.SourcePath, Session.CaptureMetadataOverride(photo), ppi);
        }
        catch (Exception exception)
        {
            SetExecutionError("Gallery.Operation", exception.Message, exception);
        }
    }

    internal void OnPhotoChanged()
    {
        CancelAutoEdits();
        _currentSource = null;
        InvalidatePreview();
        ActivateSelectedTemplate(refresh: false);
        RefreshFields();
        ReportInputErrors(Fields);
        ScheduleAutoEdits();
    }

    /// <summary>
    /// The cards read the photo's information when they are built: the brand an automatic logo shows and the
    /// text previews in their summaries. It arrives after the photo is chosen, so the cards are built again.
    /// </summary>
    private void OnPhotoMetadataChanged()
    {
        if (_disposed)
        {
            return;
        }

        RefreshObjectCards();
    }

    private void RefreshFields()
    {
        foreach (var field in Fields)
        {
            field.PropertyChanged -= OnFieldChanged;
        }

        Fields.Clear();
        if (ActiveInstance is { } instance)
        {
            if (!_fieldEditors.TryGetValue(instance.InstanceId, out var cached) ||
                cached.Revision != instance.EditRevision)
            {
                cached = (instance.EditRevision, _instances.GetFields(instance).Select(field =>
                    new GalleryFieldEditorViewModel(field,
                        _instances.GetDeclaredValue(instance, field.Target, field.Rule.Property), ApplyFieldAsync,
                        ResetFieldAsync, _localization, _logos, instance.Snapshot.Definition, _fieldFonts,
                        _fieldFontHints)).ToList());
                _fieldEditors[instance.InstanceId] = cached;
            }

            foreach (var editor in cached.Fields)
            {
                editor.PropertyChanged += OnFieldChanged;
                Fields.Add(editor);
            }
        }

        RefreshObjectCards();
        RefreshInstanceEditingState();
        RefreshMixedValues();
        RefreshOverrideFlags();
        foreach (var name in new[]
                 {
                     nameof(ActiveInstance), nameof(ActiveTemplateName), nameof(HasInstance),
                     nameof(HasPendingInputs), nameof(HasClosePendingInputs)
                 })
        {
            OnPropertyChanged(name);
        }

        RefreshCommands();
    }

    private void ForgetFields(string instanceId) => _fieldEditors.Remove(instanceId);

    private void OnFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GalleryFieldEditorViewModel.IsDirty))
        {
            if (!_suppressAutoEdits && sender is GalleryFieldEditorViewModel field)
            {
                field.SetValidationError("");
                ReportInputErrors(Fields);
                ScheduleAutoEdits();
            }

            OnPropertyChanged(nameof(HasPendingInputs));
            OnPropertyChanged(nameof(HasClosePendingInputs));
            RefreshCommands();
        }
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GalleryPhotoSessionViewModel.SelectedImage))
        {
            OnPropertyChanged(nameof(HasCurrentPhoto));
            OnPropertyChanged(nameof(CurrentPhotoDimensions));
            OnPropertyChanged(nameof(CurrentPhotoPosition));
        }

        if (e.PropertyName == nameof(GalleryPhotoSessionViewModel.IsExporting))
        {
            if (Session.IsExporting)
            {
                SelectedInspectorTabIndex = 2;
            }

            OnPropertyChanged(nameof(ExportActionCommand));
        }

        if (e.PropertyName is nameof(GalleryPhotoSessionViewModel.SelectedImageCount)
            or nameof(GalleryPhotoSessionViewModel.IsExporting))
        {
            OnPropertyChanged(nameof(ExportDialogSummary));
            RefreshCommands();
        }

        if (e.PropertyName is nameof(GalleryPhotoSessionViewModel.SelectionSummary)
            or nameof(GalleryPhotoSessionViewModel.SelectedImage))
        {
            OnBatchSelectionChanged();
        }

        if (e.PropertyName == nameof(GalleryPhotoSessionViewModel.SessionDiagnostic))
        {
            NotifyStatusBarDiagnosticChanged();
        }

        if (e.PropertyName == nameof(GalleryPhotoSessionViewModel.IsImportErrorDialogOpen))
        {
            OnPropertyChanged(nameof(IsImportErrorDialogOpen));
        }
    }

    private void OnOutputEditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(OutputEditorViewModel.IsConfigured)
            or nameof(OutputEditorViewModel.HasSuffixError))
        {
            RefreshCommands();
        }
    }

    private void OnPhotosChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
        {
            foreach (ImageItemViewModel photo in e.NewItems)
            {
                InitializePhotoFromSelection(photo);
            }
        }

        PrunePhotoState();
        OnPropertyChanged(nameof(HasCurrentPhoto));
        OnPropertyChanged(nameof(CurrentPhotoDimensions));
        OnPropertyChanged(nameof(CurrentPhotoPosition));
        OnPropertyChanged(nameof(HasClosePendingInputs));
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        foreach (var card in ObjectCards)
        {
            card.RefreshAppearanceResetCommand();
        }

        OnPropertyChanged(nameof(CanApplyDraft));
        OnPropertyChanged(nameof(CanRequestExport));
        OnPropertyChanged(nameof(CanExport));
        CreateStudioDraftCommand.NotifyCanExecuteChanged();
        RefreshPreviewCommand.NotifyCanExecuteChanged();
        RequestExportCommand.NotifyCanExecuteChanged();
        ConfirmExportCommand.NotifyCanExecuteChanged();
        RefreshHistoryCommands();
        Session.RefreshExportCommands();
        RefreshInstanceEditingState();
    }

    private void SetBusy(bool value)
    {
        if (value)
        {
            CancelAutoEdits();
        }

        SetProperty(ref _isBusy, value, nameof(IsBusy));
        RefreshCommands();
        RefreshLibraryCommand.NotifyCanExecuteChanged();
        if (!value)
        {
            ScheduleAutoEdits();
        }
    }

    private void SetError(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            ApplyWorkspaceDiagnostic(null, "");
            return;
        }

        var entry = _diagnostics.ReportWarning("Gallery.Operation", value, contextSummary: BuildDiagnosticContext());
        ApplyWorkspaceDiagnostic(entry, value);
    }

    private void SetValidationError(
        string source,
        string message,
        IReadOnlyList<string>? details = null,
        Exception? exception = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            ApplyWorkspaceDiagnostic(null, "");
            return;
        }

        var entry = _diagnostics.ReportInputValidation(source, message, details: details, exception: exception);
        ApplyWorkspaceDiagnostic(entry, message);
    }

    private void SetWarningError(string source, string message, Exception? exception = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            ApplyWorkspaceDiagnostic(null, "");
            return;
        }

        var entry = _diagnostics.ReportWarning(source, message, contextSummary: BuildDiagnosticContext(), exception: exception);
        ApplyWorkspaceDiagnostic(entry, message);
    }

    private void SetExecutionError(
        string source,
        string message,
        Exception? exception = null,
        IReadOnlyList<string>? details = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            ApplyWorkspaceDiagnostic(null, "");
            return;
        }

        var entry = _diagnostics.ReportError(
            source,
            message,
            exception: exception,
            contextSummary: BuildDiagnosticContext(),
            details: details);
        ApplyWorkspaceDiagnostic(entry, message);
    }

    private void ApplyWorkspaceDiagnostic(DiagnosticEntry? diagnostic, string message)
    {
        _workspaceDiagnostic = diagnostic;
        SetProperty(ref _error, message, nameof(Error));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(WorkspaceDiagnostic));
        NotifyStatusBarDiagnosticChanged();
    }

    private void NotifyStatusBarDiagnosticChanged()
    {
        OnPropertyChanged(nameof(ActiveDiagnostic));
        OnPropertyChanged(nameof(HasStatusBarDiagnostic));
        OnPropertyChanged(nameof(StatusBarDiagnosticText));
        OnPropertyChanged(nameof(IsStatusBarError));
        OnPropertyChanged(nameof(IsStatusBarWarning));
    }

    private string? BuildDiagnosticContext()
    {
        var parts = new List<string>(3);
        if (ActiveInstance is { } instance)
        {
            parts.Add($"{instance.Metadata.Name} ({instance.InstanceId})");
        }
        else if (!string.IsNullOrWhiteSpace(ActiveTemplateName))
        {
            parts.Add(ActiveTemplateName);
        }

        if (Session.SelectedImage is { } photo)
        {
            parts.Add(photo.DisplayName);
        }

        if (HasCurrentPhoto && !string.IsNullOrWhiteSpace(CurrentPhotoDimensions))
        {
            parts.Add(CurrentPhotoDimensions);
        }

        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private string Text(string key, string fallback) => _localization.Get(key, fallback);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelAutoEdits();
        _lifetime.Cancel();
        InvalidatePreview();
        _lifetime.Dispose();
        DisposeInspectorCards();
        DisposeGalleryLibrary();
        LibraryBrowser.Dispose();
        Session.DisconnectExport();
        Session.PhotoChanged                 -= OnPhotoChanged;
        Session.PhotoMetadataChanged         -= OnPhotoMetadataChanged;
        Session.PreviewRequested             -= RequestPreview;
        Session.PropertyChanged              -= OnSessionChanged;
        Session.OutputEditor.PropertyChanged -= OnOutputEditorChanged;
        Session.Images.CollectionChanged     -= OnPhotosChanged;
        Session.ImageData.PropertyChanged    -= OnImageDataCloseStateChanged;
        foreach (var field in Fields)
        {
            field.PropertyChanged -= OnFieldChanged;
        }
    }
}
