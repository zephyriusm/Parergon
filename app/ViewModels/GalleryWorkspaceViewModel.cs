using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;

namespace Parergon.App.ViewModels;

/// <summary>Owns captured v8 photo instances while reusing the photo collection and viewport.</summary>
public sealed partial class GalleryWorkspaceViewModel : ViewModelBase, IDisposable {
    private readonly ITemplateLibraryRepository _repository;
    private readonly GalleryInstanceService _instances;
    private readonly IGalleryTemplateRenderService _renderer;
    private readonly ILocalizationService _localization;
    private readonly LogoRegistry? _logos;
    private readonly TemplatePreviewRegistry? _previews;
    private readonly CancellationTokenSource _lifetime = new();
    private bool _initialized;
    private bool _disposed;
    private bool _isBusy;
    private string _error = "";
    private string _outputPpiText = "";
    private long _contextRevision;
    private StudioLibraryEntryViewModel? _selectedTemplate;
    private readonly Dictionary<string, (long Revision, List<GalleryFieldEditorViewModel> Fields)> _fieldEditors = new(StringComparer.Ordinal);
    private List<(ImageItemViewModel Photo, GalleryWatermarkInstance? Previous, GalleryWatermarkInstance Applied)>? _lastApply;

    public GalleryWorkspaceViewModel(GalleryPhotoSessionViewModel session, ITemplateLibraryRepository repository,
        GalleryInstanceService instances, IGalleryTemplateRenderService renderer,
        ILocalizationService? localization = null, LogoRegistry? logos = null, TemplatePreviewRegistry? previews = null,
        FontRegistry? fonts = null, IFontFallbackHintService? fontHints = null) {
        Session = session ?? throw new ArgumentNullException(nameof(session));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _instances = instances ?? throw new ArgumentNullException(nameof(instances));
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        _localization = localization ?? LocalizationService.English;
        _logos = logos;
        _previews = previews;
        LibraryBrowser = new(LibraryEntries, _localization);
        LibraryBrowser.SelectionChanged += entry => SelectedTemplate = entry;
        RefreshLibraryCommand = new AsyncRelayCommand(RefreshLibraryAsync, () => !IsBusy && !_disposed);
        ApplyTemplateCommand = new AsyncRelayCommand(ApplyTemplateAsync, () => CanApplyTemplate);
        UndoApplyCommand = new RelayCommand(UndoApply, () => !IsBusy && !Session.IsExporting && _lastApply is not null);
        CreateStudioDraftCommand = new RelayCommand(CreateStudioDraft, () => ActiveInstance is not null && !IsBusy && !HasPendingInputs && !Session.IsExporting);
        DiscardInputsCommand = new RelayCommand(DiscardPendingInputs, () => HasPendingInputs && !IsBusy);
        RefreshPreviewCommand = new RelayCommand(RefreshPreview, () => (HasInstance || IsCandidatePreview) && !_disposed);
        Session.ConnectExport(ExportSelectedAsync, () => CanExport);
        Session.PhotoChanged += OnPhotoChanged;
        Session.PreviewRequested += RequestPreview;
        Session.PropertyChanged += OnSessionChanged;
        Session.Images.CollectionChanged += OnPhotosChanged;
        Session.ImageData.PropertyChanged += OnImageDataCloseStateChanged;
        InitializeInstanceEditing(fonts, fontHints);
    }

    public event Action<StudioDraft, string?, ImageMetadataOverride?, double?>? StudioDraftRequested;
    public GalleryPhotoSessionViewModel Session { get; }
    public ObservableCollection<StudioLibraryEntryViewModel> LibraryEntries { get; } = [];
    public TemplateLibraryBrowserViewModel LibraryBrowser { get; }
    public ObservableCollection<GalleryFieldEditorViewModel> Fields { get; } = [];
    public GalleryWatermarkInstance? ActiveInstance => Session.SelectedImage?.WatermarkInstance;
    public string ActiveTemplateName => ActiveInstance?.Metadata.Name ?? Text("Gallery_NoTemplate", "Choose a template");
    public bool HasInstance => ActiveInstance is not null;
    public bool IsBusy => _isBusy;
    public string Error => _error;
    public bool HasError => Error.Length != 0;
    public bool HasPendingInputs => Fields.Any(editor => editor.IsDirty);
    public bool CanApplyDraft => !_disposed && !IsBusy && !_isFlushingEdits && !Session.IsExporting
        && Session.Images.Any(photo => photo.IsSelected) && !HasPendingInputs;
    public bool CanApplyTemplate => CanApplyDraft && SelectedTemplate is not null;
    public bool CanExport => !_disposed && !IsBusy && !_isFlushingEdits && !Session.IsExporting && Session.OutputEditor.IsConfigured
        && Session.Images.Any(photo => photo.IsSelected) && Session.Images.Where(photo => photo.IsSelected).All(photo => photo.WatermarkInstance is not null);
    public AsyncRelayCommand RefreshLibraryCommand { get; }
    public AsyncRelayCommand ApplyTemplateCommand { get; }
    public RelayCommand UndoApplyCommand { get; }
    public RelayCommand CreateStudioDraftCommand { get; }
    public RelayCommand DiscardInputsCommand { get; }
    public RelayCommand RefreshPreviewCommand { get; }
    public System.Windows.Input.ICommand ExportActionCommand => Session.IsExporting ? Session.CancelExportCommand : Session.ExportSelectedCommand;

    public StudioLibraryEntryViewModel? SelectedTemplate {
        get => _selectedTemplate;
        set {
            if (!SetProperty(ref _selectedTemplate, value)) return;
            LibraryBrowser.SelectedEntry = value;
            OnTemplateSelectionChanged(value);
            RefreshCommands();
        }
    }

    public string OutputPpiText {
        get => _outputPpiText;
        set {
            if (!SetProperty(ref _outputPpiText, value)) return;
            _contextRevision = checked(_contextRevision + 1);
            var outputContext = CaptureInspectorOutputContext();
            foreach (var card in ObjectCards) card.SetOutputContext(outputContext);
            InvalidatePreview(clearCandidate: false);
            RequestPreview(_currentSource);
            foreach (var photo in Session.Images) QueueEffectThumbnail(photo);
        }
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default) {
        if (_initialized || _disposed) return;
        _initialized = true;
        await RefreshLibraryAsync(cancellationToken);
    }

    private async Task RefreshLibraryAsync(CancellationToken cancellationToken) {
        if (_disposed) return;
        SetBusy(true);
        try {
            var selectedId = SelectedTemplate?.TemplateId;
            var results = await _repository.LoadAllAsync(cancellationToken);
            if (_disposed) return;
            _suppressTemplateActivation = true;
            try {
                LibraryEntries.Clear();
                foreach (var result in results.Where(result => result.Document is not null)) LibraryEntries.Add(new StudioLibraryEntryViewModel(result.Document!, _previews, _localization));
                SelectedTemplate = LibraryBrowser.VisibleEntries.FirstOrDefault(entry => entry.TemplateId == selectedId) ?? LibraryBrowser.VisibleEntries.FirstOrDefault();
            } finally { _suppressTemplateActivation = false; }
            InitializePhotosFromSelection();
            // Refreshing library metadata is not a new choice of artwork.
            // Keep configured photos on their captured snapshots until an
            // explicit selection or subsequent photo navigation adopts one.
            RefreshFields();
            RequestPreview(_currentSource);
            SetError(string.Join(Environment.NewLine, results.Where(result => result.Error is not null).Select(result => result.Error!.Message)));
        } catch (Exception exception) { if (!_disposed) SetError(exception.Message); }
        finally { SetBusy(false); }
    }

    private double? CapturePpi() {
        // Gallery has no PPI control: pt values use a consistent rendering
        // context rather than rewriting the template's declared units.
        if (string.IsNullOrWhiteSpace(OutputPpiText)) return 300;
        if (!double.TryParse(OutputPpiText, NumberStyles.Float, CultureInfo.InvariantCulture, out var ppi) || !double.IsFinite(ppi) || ppi <= 0) {
            throw new InvalidOperationException(Text("Studio_InvalidPreviewPpi", "Enter a positive finite PPI, or leave it empty."));
        }
        return ppi;
    }

    private void RefreshPreview() {
        _contextRevision = checked(_contextRevision + 1);
        InvalidatePreview(clearCandidate: false);
        _effectThumbnails.Clear();
        RequestPreview(_currentSource);
        foreach (var photo in Session.Images) QueueEffectThumbnail(photo);
    }

    private GalleryPhotoRenderInput Input(ImageItemViewModel photo, TemplateSnapshot snapshot, double? ppi) =>
        new(photo.PhotoId, photo.SourcePath, snapshot, Session.CaptureMetadataOverride(photo), ppi);

    private async Task ApplyTemplateAsync(CancellationToken cancellationToken) {
        if (!CanApplyTemplate) return;
        var templateId = SelectedTemplate!.TemplateId;
        await ApplyCapturedToPhotosAsync(async token => {
            var document = await _repository.LoadAsync(templateId, token);
            return photoId => _instances.Apply(document, photoId);
        }, cancellationToken);
    }

    public async Task<bool> ApplyDraftAsync(StudioDraft draft, CancellationToken cancellationToken = default) {
        if (!CanApplyDraft) return false;
        try {
            var capture = _instances.CaptureDraft(draft);
            // Keep the newly captured Studio effect in this editing context.
            // Visiting a target again must not reactivate its older library
            // instance just because the draft has a detached source identity.
            (string Template, string Snapshot)? context = SelectedTemplate is { } entry
                ? (entry.TemplateId, entry.Document.CurrentRevision.Snapshot.ContentHash) : null;
            return await ApplyCapturedToPhotosAsync(_ => Task.FromResult<Func<string, GalleryWatermarkInstance>>(
                photoId => _instances.ApplyDraft(capture, photoId)), cancellationToken, context);
        } catch (Exception exception) {
            if (!_disposed) SetError(exception.Message);
            return false;
        }
    }

    private async Task<bool> ApplyCapturedToPhotosAsync(
        Func<CancellationToken, Task<Func<string, GalleryWatermarkInstance>>> captureSource, CancellationToken cancellationToken,
        (string Template, string Snapshot)? templateContext = null) {
        CancelAutoEdits();
        var targets = Session.Images.Where(photo => photo.IsSelected).Select(photo => (Photo: photo, Previous: photo.WatermarkInstance,
            Revision: photo.WatermarkInstance?.EditRevision, Metadata: Session.CaptureMetadataOverride(photo))).ToArray();
        var contextRevision = _contextRevision;
        SetError("");
        SetBusy(true);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        try {
            var ppi = CapturePpi();
            var createInstance = await captureSource(cancellation.Token);
            var candidates = new List<(ImageItemViewModel Photo, GalleryWatermarkInstance? Previous, GalleryWatermarkInstance Applied)>();
            foreach (var (photo, previous, revision, metadata) in targets) {
                var candidate = createInstance(photo.PhotoId);
                await _renderer.ValidateAsync(new(photo.PhotoId, photo.SourcePath, candidate.Snapshot, metadata, ppi), cancellation.Token);
                candidates.Add((photo, previous, candidate));
            }
            cancellation.Token.ThrowIfCancellationRequested();
            if (_disposed || contextRevision != _contextRevision || targets.Any(item => !Session.Images.Contains(item.Photo)
                || !ReferenceEquals(item.Photo.WatermarkInstance, item.Previous) || item.Photo.WatermarkInstance?.EditRevision != item.Revision
                || !Equals(Session.CaptureMetadataOverride(item.Photo), item.Metadata))) {
                throw new InvalidOperationException(Text("Gallery_StaleOperation", "The captured photos or output context changed. Try again."));
            }
            var before = candidates.Select(candidate => CapturePhotoState(candidate.Photo)).ToArray();
            foreach (var candidate in candidates) {
                RememberCurrentTemplate(candidate.Photo);
                candidate.Photo.WatermarkInstance = candidate.Applied;
                RememberCurrentTemplate(candidate.Photo);
                if (templateContext is { } selected) _photoTemplates[(candidate.Photo.PhotoId, selected.Template, selected.Snapshot)] = candidate.Applied;
            }
            foreach (var candidate in candidates) QueueEffectThumbnail(candidate.Photo);
            _lastApply = candidates;
            RecordHistory(before, candidates.Select(candidate => CapturePhotoState(candidate.Photo)).ToArray());
            SetError("");
            RefreshFields();
            InvalidatePreview();
            RequestPreview(_currentSource);
            return true;
        } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
            return false;
        } catch (Exception exception) {
            if (!_disposed) SetError(exception.Message);
            return false;
        }
        finally { SetBusy(false); }
    }

    private void UndoApply() {
        if (_lastApply is null || IsBusy || Session.IsExporting) return;
        if (_lastApply.Any(item => !Session.Images.Contains(item.Photo) || !ReferenceEquals(item.Photo.WatermarkInstance, item.Applied))) {
            SetError(Text("Gallery_StaleOperation", "The captured photos changed. Try again."));
            return;
        }
        foreach (var item in _lastApply) { item.Photo.WatermarkInstance = item.Previous; QueueEffectThumbnail(item.Photo); }
        _lastApply = null;
        RefreshFields();
        InvalidatePreview();
        RequestPreview(_currentSource);
    }

    public async Task ExportSelectedAsync() {
        if (!CanExport) return;
        SelectedInspectorTabIndex = 2;
        try {
            var selected = Session.Images.Where(photo => photo.IsSelected).ToArray();
            if (!await FlushPendingEditsAsync(selected)) return;
            if (_disposed || selected.Any(photo => !Session.Images.Contains(photo) || !photo.IsSelected)) return;
            var ppi = CapturePpi();
            var inputs = selected.Select(photo => Input(photo,
                _instances.Materialize(photo.WatermarkInstance!).Snapshot, ppi)).ToArray();
            await Session.RunExportAsync(inputs, _renderer);
        } catch (Exception exception) { SetError(exception.Message); }
    }

    private void CreateStudioDraft() {
        if (ActiveInstance is null || HasPendingInputs) return;
        try {
            var ppi = CapturePpi();
            var draft = _instances.CreateDraft(ActiveInstance);
            if (StudioDraftRequested is null) { draft.Close(); return; }
            var photo = Session.SelectedImage!;
            StudioDraftRequested.Invoke(draft, photo.SourcePath, Session.CaptureMetadataOverride(photo), ppi);
        } catch (Exception exception) { SetError(exception.Message); }
    }

    internal void OnPhotoChanged() {
        CancelAutoEdits();
        _currentSource = null;
        InvalidatePreview();
        ActivateSelectedTemplate(refresh: false);
        RefreshFields();
        ScheduleAutoEdits();
    }

    private void RefreshFields() {
        foreach (var field in Fields) field.PropertyChanged -= OnFieldChanged;
        Fields.Clear();
        if (ActiveInstance is { } instance) {
            if (!_fieldEditors.TryGetValue(instance.InstanceId, out var cached) || cached.Revision != instance.EditRevision) {
                cached = (instance.EditRevision, _instances.GetFields(instance).Select(field => new GalleryFieldEditorViewModel(field,
                    _instances.GetDeclaredValue(instance, field.Target, field.Rule.Property), ApplyFieldAsync, ResetFieldAsync, _localization, _logos, instance.Snapshot.Definition, _fieldFonts, _fieldFontHints)).ToList());
                _fieldEditors[instance.InstanceId] = cached;
            }
            foreach (var editor in cached.Fields) {
                editor.PropertyChanged += OnFieldChanged;
                Fields.Add(editor);
            }
        }
        RefreshInspectorGroups();
        RefreshInstanceEditingState();
        RefreshMixedValues();
        foreach (var name in new[] { nameof(ActiveInstance), nameof(ActiveTemplateName), nameof(HasInstance), nameof(HasPendingInputs), nameof(HasClosePendingInputs) }) OnPropertyChanged(name);
        RefreshCommands();
    }

    private void ForgetFields(string instanceId) => _fieldEditors.Remove(instanceId);

    private void OnFieldChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(GalleryFieldEditorViewModel.IsSelected)) RefreshInstanceEditingState();
        if (e.PropertyName == nameof(GalleryFieldEditorViewModel.IsDirty)) {
            if (!_suppressAutoEdits && sender is GalleryFieldEditorViewModel field) {
                field.SetValidationError("");
                ScheduleAutoEdits();
            }
            OnPropertyChanged(nameof(HasPendingInputs));
            OnPropertyChanged(nameof(HasClosePendingInputs));
            RefreshCommands();
        }
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(GalleryPhotoSessionViewModel.SelectedImage)) OnPropertyChanged(nameof(CurrentPhotoPosition));
        if (e.PropertyName == nameof(GalleryPhotoSessionViewModel.IsExporting)) {
            if (Session.IsExporting) SelectedInspectorTabIndex = 2;
            OnPropertyChanged(nameof(ExportActionCommand));
        }
        if (e.PropertyName is nameof(GalleryPhotoSessionViewModel.SelectedImageCount) or nameof(GalleryPhotoSessionViewModel.IsExporting)) RefreshCommands();
        if (e.PropertyName is nameof(GalleryPhotoSessionViewModel.SelectionSummary) or nameof(GalleryPhotoSessionViewModel.SelectedImage)) OnBatchSelectionChanged();
    }

    private void OnPhotosChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) {
        if (e.NewItems is not null) {
            foreach (ImageItemViewModel photo in e.NewItems) InitializePhotoFromSelection(photo);
        }
        PrunePhotoState();
        OnPropertyChanged(nameof(CurrentPhotoPosition));
        OnPropertyChanged(nameof(HasClosePendingInputs));
        RefreshCommands();
    }

    private void RefreshCommands() {
        foreach (var card in ObjectCards) card.RefreshAppearanceResetCommand();
        OnPropertyChanged(nameof(CanApplyTemplate));
        OnPropertyChanged(nameof(CanApplyDraft));
        OnPropertyChanged(nameof(CanExport));
        ApplyTemplateCommand.NotifyCanExecuteChanged();
        UndoApplyCommand.NotifyCanExecuteChanged();
        CreateStudioDraftCommand.NotifyCanExecuteChanged();
        DiscardInputsCommand.NotifyCanExecuteChanged();
        RefreshPreviewCommand.NotifyCanExecuteChanged();
        RefreshHistoryCommands();
        Session.RefreshExportCommands();
        RefreshInstanceEditingState();
    }

    private void SetBusy(bool value) {
        if (value) CancelAutoEdits();
        SetProperty(ref _isBusy, value, nameof(IsBusy));
        RefreshCommands();
        RefreshLibraryCommand.NotifyCanExecuteChanged();
        if (!value) ScheduleAutoEdits();
    }
    private void SetError(string value) { SetProperty(ref _error, value, nameof(Error)); OnPropertyChanged(nameof(HasError)); }
    private string Text(string key, string fallback) => _localization.Get(key, fallback);

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        CancelAutoEdits();
        _lifetime.Cancel();
        InvalidatePreview();
        _lifetime.Dispose();
        DisposeInspectorCards();
        DisposeGalleryLibrary();
        LibraryBrowser.Dispose();
        Session.DisconnectExport();
        Session.PhotoChanged -= OnPhotoChanged;
        Session.PreviewRequested -= RequestPreview;
        Session.PropertyChanged -= OnSessionChanged;
        Session.Images.CollectionChanged -= OnPhotosChanged;
        Session.ImageData.PropertyChanged -= OnImageDataCloseStateChanged;
        foreach (var field in Fields) field.PropertyChanged -= OnFieldChanged;
    }
}
