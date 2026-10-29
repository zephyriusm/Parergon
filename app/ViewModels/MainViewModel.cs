using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.ComponentModel;
using System.Collections.ObjectModel;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Exporting;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;

namespace Parergon.App.ViewModels;

public partial class MainViewModel : ViewModelBase, IDisposable {
    private readonly ImageService _imageService;
    private readonly ImageDataFormatter _imageDataFormatter;
    private readonly ImageProbeService _imageProbeService;
    private readonly EffectiveTemplateBuilder _effectiveTemplateBuilder;
    private readonly TemplateGeometryResolver _templateGeometryResolver;
    private readonly NativeRenderRequestBuilder? _nativeRenderRequestBuilder;
    private readonly WatermarkPropertyEditService _watermarkPropertyEditService;
    private readonly ContentSectionEditService _contentSectionEditService;
    private readonly WatermarkResetService _watermarkResetService;
    private readonly PreviewResolutionEvaluator _previewResolutionEvaluator;
    private readonly PreviewLevelSelector _previewLevelSelector;
    private readonly PreviewQualitySettings _previewQualitySettings;
    private readonly PreviewRenderScheduler _previewRenderScheduler;
    private readonly PreviewPerformanceDiagnostics _previewPerformance;
    private readonly ThumbnailCache _thumbnailCache;
    private readonly ThumbnailScheduler _thumbnailScheduler;
    private readonly ThumbnailSettings _thumbnailSettings;
    private readonly LogoRegistry _logoRegistry;
    private readonly FontRegistry _fontRegistry;
    private readonly ILocalizationService _localizationService;
    private readonly IImageExportService? _imageExportService;
    private readonly UserTemplateService? _userTemplateService;
    private readonly ApplicationConfigurationService _applicationConfiguration;
    private bool _cameraModelSymbolsEnabled;
    private bool _isDisposed;
    private WatermarkTemplate? _activeTemplate;
    private EffectiveTemplate? _effectiveTemplate;
    private RuntimeTemplateOverrides _runtimeTemplateOverrides = new();
    private readonly Dictionary<string, TemplateEditSession> _templateSessionsByEntryId =
        new(StringComparer.Ordinal);
    private TemplateEditSession? _activeEditSession;
    private bool _isRestoringTemplateSession;
    private bool _isLiveContentEditingEnabled;
    private readonly Dictionary<string, ImageMetadataEditSession> _imageMetadataEdits =
        new(StringComparer.OrdinalIgnoreCase);
    private LoadedImage? _originalLoadedImage;
    private LoadedImage? _loadedImage;
    private WriteableBitmap? _previewBitmap;
    private PixelSize _fullCanvasPixelSize;
    private PreviewViewportInput? _previewViewportInput;
    private PreviewProxyLevel? _requestedPreviewLevel;
    private PreviewProxyLevel? _committedPreviewLevel;
    private long _imageVersion;
    private long _effectiveTemplateRevision;
    private long _metadataRevision;
    private CancellationTokenSource? _selectedImageLoadCancellation;
    private CancellationTokenSource? _exportCancellation;
    private HashSet<ThumbnailKey> _thumbnailInterest = [];
    private int _visibleFilmstripStart;
    private int _visibleFilmstripCount;
    private int _selectedImageCount;
    private bool _areAllImagesSelected;
    private bool _templateLoadFailed;
    private bool _isExporting;
    private bool _isCancellingExport;
    private int _exportProgressValue;
    private int _exportProgressMaximum = 1;
    private string _exportProgressText = string.Empty;
    private ExportResultPresentation? _exportResult;
    private string? _activeTemplateId;
    private string _statusResourceKey = "Status_Ready";
    private string _statusFallback = "Choose a source in a later phase; this canvas is ready for your composition.";
    private Func<object?[]> _statusArgumentsFactory = static () => [];

    public MainViewModel(
        ImageService imageService,
        ImageDataFormatter imageDataFormatter,
        ImageProbeService imageProbeService,
        EffectiveTemplateBuilder effectiveTemplateBuilder,
        TemplateGeometryResolver templateGeometryResolver,
        WatermarkPropertyEditService watermarkPropertyEditService,
        ContentSectionEditService contentSectionEditService,
        WatermarkResetService watermarkResetService,
        PreviewResolutionEvaluator previewResolutionEvaluator,
        PreviewLevelSelector previewLevelSelector,
        PreviewQualitySettings previewQualitySettings,
        PreviewRenderScheduler previewRenderScheduler,
        ThumbnailCache thumbnailCache,
        ThumbnailScheduler thumbnailScheduler,
        ThumbnailSettings thumbnailSettings,
        LogoRegistry logoRegistry,
        FontRegistry fontRegistry,
        ILocalizationService? localizationService = null,
        IImageExportService? imageExportService = null,
        UserTemplateService? userTemplateService = null,
        TemplateLoader? templateLoader = null,
        TemplateThumbnailService? templateThumbnailService = null,
        TemplateThumbnailRequestFactory? templateThumbnailFactory = null,
        NativeRenderRequestBuilder? nativeRenderRequestBuilder = null,
        TemplateExitPreferences? templateExitPreferences = null,
        IFontFallbackHintService? fontFallbackHintService = null,
        ApplicationConfigurationService? applicationConfiguration = null,
        PreviewPerformanceDiagnostics? previewPerformance = null) {
        _imageService = imageService ?? throw new ArgumentNullException(nameof(imageService));
        _imageDataFormatter = imageDataFormatter
            ?? throw new ArgumentNullException(nameof(imageDataFormatter));
        _imageProbeService = imageProbeService ?? throw new ArgumentNullException(nameof(imageProbeService));
        _effectiveTemplateBuilder = effectiveTemplateBuilder
            ?? throw new ArgumentNullException(nameof(effectiveTemplateBuilder));
        _templateGeometryResolver = templateGeometryResolver
            ?? throw new ArgumentNullException(nameof(templateGeometryResolver));
        _nativeRenderRequestBuilder = nativeRenderRequestBuilder;
        _watermarkPropertyEditService = watermarkPropertyEditService
            ?? throw new ArgumentNullException(nameof(watermarkPropertyEditService));
        _contentSectionEditService = contentSectionEditService
            ?? throw new ArgumentNullException(nameof(contentSectionEditService));
        _watermarkResetService = watermarkResetService
            ?? throw new ArgumentNullException(nameof(watermarkResetService));
        _previewResolutionEvaluator = previewResolutionEvaluator
            ?? throw new ArgumentNullException(nameof(previewResolutionEvaluator));
        _previewLevelSelector = previewLevelSelector
            ?? throw new ArgumentNullException(nameof(previewLevelSelector));
        _previewQualitySettings = previewQualitySettings
            ?? throw new ArgumentNullException(nameof(previewQualitySettings));
        _previewRenderScheduler = previewRenderScheduler
            ?? throw new ArgumentNullException(nameof(previewRenderScheduler));
        _previewPerformance = previewPerformance ?? PreviewPerformanceDiagnostics.Disabled;
        _thumbnailCache = thumbnailCache ?? throw new ArgumentNullException(nameof(thumbnailCache));
        _thumbnailScheduler = thumbnailScheduler ?? throw new ArgumentNullException(nameof(thumbnailScheduler));
        _thumbnailSettings = thumbnailSettings ?? throw new ArgumentNullException(nameof(thumbnailSettings));
        _logoRegistry = logoRegistry ?? throw new ArgumentNullException(nameof(logoRegistry));
        _fontRegistry = fontRegistry ?? throw new ArgumentNullException(nameof(fontRegistry));
        _localizationService = localizationService ?? LocalizationService.English;
        _imageExportService = imageExportService;
        _userTemplateService = userTemplateService;
        _applicationConfiguration = applicationConfiguration ?? new ApplicationConfigurationService();
        _cameraModelSymbolsEnabled = _applicationConfiguration.Configuration.Global.CameraModelSymbols;
        PositionEditor = new InfoBarPositionEditorViewModel(SubmitPosition, _localizationService);
        OverlayPositionEditor = new OverlayPositionEditorViewModel(SubmitOverlayPosition, _localizationService);
        LogoEditor = new LogoEditorViewModel(
            _logoRegistry,
            SubmitLogoSource,
            _localizationService,
            SubmitLogoConnectorText,
            command => { ApplyPropertyEdit(command); });
        PhotoCornersEditor = new PhotoCornersEditorViewModel(command => {
            ApplyPropertyEdit(command);
        }, _localizationService);
        SpacingEditor = new SpacingEditorViewModel(command => {
            ApplyPropertyEdit(command);
        }, _localizationService);
        BackgroundEditor = new BackgroundEditorViewModel(command => {
            ApplyPropertyEdit(command);
        }, _localizationService);
        TypographyEditor = new TypographyEditorViewModel(
            _fontRegistry,
            command => {
                ApplyPropertyEdit(command);
            },
            _localizationService,
            submitBatch: commands => ApplyPropertyEdits(commands));
        ContentEditor = new ContentSectionEditorViewModel(
            ApplyContentSection,
            DiscardContentDraft,
            OnContentTargetSelected,
            ResetContentSection,
            _localizationService,
            selectionChanging: () => TypographyEditor.CurrentTarget?.SizeEditor?.Commit(),
            fontFallbackHintService: fontFallbackHintService);
        ContentEditor.PropertyChanged += OnContentEditorPropertyChanged;
        ImageData = new ImageDataViewModel(_localizationService, ApplyImageMetadataOverride);
        OutputEditor = new OutputEditorViewModel(_localizationService);
        OutputEditor.PropertyChanged += OnOutputEditorPropertyChanged;
        ResetWatermarkCommand = new RelayCommand(ResetWatermark, () => CanResetWatermark);
        RestoreSavedTemplateCommand = new RelayCommand(
            RestoreSavedTemplate,
            () => HasUnsavedTemplateChanges);
        ChangeLanguageCommand = new RelayCommand<string?>(ChangeLanguage);
        TemplateBrowser = new TemplateBrowserViewModel(
            this,
            templateLoader ?? new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator()),
            _userTemplateService,
            _localizationService,
            thumbnailService: templateThumbnailService,
            thumbnailFactory: templateThumbnailFactory,
            exitPreferences: templateExitPreferences);
        PhotoCornersEditor.PropertyChanged += OnPhotoCornersEditorPropertyChanged;
        _localizationService.CultureChanged += OnCultureChanged;
        _applicationConfiguration.Changed += OnApplicationConfigurationChanged;
        RefreshLocalizedState();
    }

    public ObservableCollection<ImageItemViewModel> Images { get; } = [];

    public TemplateBrowserViewModel TemplateBrowser { get; }

    public ImageDataViewModel ImageData { get; }

    public OutputEditorViewModel OutputEditor { get; }

    public bool CameraModelSymbolsEnabled {
        get => _cameraModelSymbolsEnabled;
        set {
            if (_cameraModelSymbolsEnabled == value) {
                return;
            }

            if (IsExporting) {
                OnPropertyChanged();
                return;
            }

            try {
                _applicationConfiguration.SetCameraModelSymbols(value);
            } catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException or System.Security.SecurityException) {
                OnPropertyChanged();
                SetStatus("Status_ConfigurationSaveFailed", "Unable to save application settings: {0}",
                    exception.GetBaseException().Message);
            }
        }
    }

    public int SelectedImageCount {
        get => _selectedImageCount;
        private set {
            if (_selectedImageCount == value) {
                return;
            }

            _selectedImageCount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedImages));
            OnPropertyChanged(nameof(SelectAllButtonLabel));
        }
    }

    public bool AreAllImagesSelected {
        get => _areAllImagesSelected;
        private set {
            if (_areAllImagesSelected == value) {
                return;
            }

            _areAllImagesSelected = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectAllButtonLabel));
        }
    }

    public bool HasSelectedImages => SelectedImageCount > 0;

    public bool CanImportFromPreview => !IsExporting && Images.Count == 0;

    public string SelectAllButtonLabel => AreAllImagesSelected
        ? _localizationService.Get("Images_DeselectAll", "Deselect All")
        : _localizationService.Get("Images_SelectAll", "Select All");

    [ObservableProperty]
    public partial string ApplicationTitle { get; set; } = "Parergon";

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = "Choose a source in a later phase; this canvas is ready for your composition.";

    [ObservableProperty]
    public partial string ActiveTemplateName { get; set; } = "Not loaded";

    public string? ActiveTemplateId {
        get => _activeTemplateId;
        private set => SetProperty(ref _activeTemplateId, value);
    }

    /// <summary>
    /// Catalog identity is distinct from the underlying preset definition ID.
    /// Multiple user entries may share the same definition without sharing edits.
    /// </summary>
    public string? ActiveTemplateEntryId => _activeEditSession?.EntryId;

    public string? ActivePresetId => _activeEditSession?.PresetId;

    public bool HasUnsavedTemplateChanges => _activeGalleryInstance is null && _activeEditSession is not null
        && (_activeEditSession.HasUnsavedChanges || ContentEditor.IsDirty || PhotoCornersEditor.IsDirty);

    public bool HasAnyUnsavedTemplateChanges => HasUnsavedTemplateChanges
        || _templateSessionsByEntryId.Values.Any(session => session.HasUnsavedChanges);

    public IReadOnlyList<string> UnsavedTemplateNames => _templateSessionsByEntryId.Values
        .Where(session => IsTemplateEntryDirty(session.EntryId))
        .Select(session => session.IsUserTemplate ? session.Name : GetTemplateDisplayName(session.BaseTemplate))
        .ToArray();

    public bool IsTemplateEntryDirty(string entryId) {
        return _activeGalleryInstance is null && string.Equals(ActiveTemplateEntryId, entryId, StringComparison.Ordinal)
            ? HasUnsavedTemplateChanges
            : _templateSessionsByEntryId.TryGetValue(entryId, out var session) && session.HasUnsavedChanges;
    }

    public RelayCommand RestoreSavedTemplateCommand { get; }

    public bool IsChineseLanguage => _localizationService.IsChinese;

    public bool IsEnglishLanguage => _localizationService.IsEnglish;

    /// <summary>
    /// Resolved editor capability surface for the active template. The View
    /// never reads capabilities.json directly.
    /// </summary>
    public ResolvedCapabilitySet ResolvedCapabilities { get; private set; } = ResolvedCapabilitySet.Empty;

    public InfoBarPositionEditorViewModel PositionEditor { get; }

    public OverlayPositionEditorViewModel OverlayPositionEditor { get; }

    public LogoEditorViewModel LogoEditor { get; }

    public PhotoCornersEditorViewModel PhotoCornersEditor { get; }

    public SpacingEditorViewModel SpacingEditor { get; }

    public BackgroundEditorViewModel BackgroundEditor { get; }

    public TypographyEditorViewModel TypographyEditor { get; }

    public ContentSectionEditorViewModel ContentEditor { get; }

    public void EnableLiveContentEditing() {
        _isLiveContentEditingEnabled = true;
        ContentEditor.EnableAutoApply();
    }

    public RelayCommand ResetWatermarkCommand { get; }

    public IRelayCommand<string?> ChangeLanguageCommand { get; }

    public bool IsExporting {
        get => _isExporting;
        private set {
            if (!SetProperty(ref _isExporting, value)) {
                return;
            }

            OnPropertyChanged(nameof(IsNotExporting));
            OnPropertyChanged(nameof(CanResetOutput));
            OnPropertyChanged(nameof(CanImportFromPreview));
            OnPropertyChanged(nameof(ExportSummary));
            OnPropertyChanged(nameof(ExportSummaryToolTip));
            OnPropertyChanged(nameof(ExportDisabledReason));
            ExportSelectedCommand.NotifyCanExecuteChanged();
            CancelExportCommand.NotifyCanExecuteChanged();
            NotifyCollectionCommands();
        }
    }

    public bool IsNotExporting => !IsExporting;

    public bool CanResetOutput => IsNotExporting && OutputEditor.CanReset;

    public bool IsCancellingExport {
        get => _isCancellingExport;
        private set {
            if (!SetProperty(ref _isCancellingExport, value)) {
                return;
            }

            CancelExportCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(ExportSummary));
            OnPropertyChanged(nameof(ExportSummaryToolTip));
        }
    }

    public int ExportProgressValue {
        get => _exportProgressValue;
        private set => SetProperty(ref _exportProgressValue, value);
    }

    public int ExportProgressMaximum {
        get => _exportProgressMaximum;
        private set => SetProperty(ref _exportProgressMaximum, Math.Max(1, value));
    }

    public string ExportProgressText {
        get => _exportProgressText;
        private set {
            if (SetProperty(ref _exportProgressText, value)) {
                OnPropertyChanged(nameof(ExportSummary));
                OnPropertyChanged(nameof(ExportSummaryToolTip));
            }
        }
    }

    public string ExportSummary => IsExporting
        ? IsCancellingExport
            ? _localizationService.Get("Status_ExportCancelling", "Cancelling export…")
            : ExportProgressText
        : _exportResult is not null ? FormatExportResult(detail: false) : OutputEditor.ExportSummary;

    public string ExportSummaryToolTip => IsExporting || _exportResult is not null
        ? $"{(IsExporting ? ExportSummary : FormatExportResult(detail: true))}{Environment.NewLine}{OutputEditor.ExportSummaryToolTip}"
        : OutputEditor.ExportSummaryToolTip;

    public string ExportDisabledReason {
        get {
            if (_imageExportService is null) {
                return _localizationService.Get("Output_ExportUnavailable", "Export is unavailable.");
            }
            if (!OutputEditor.IsConfigured) {
                return _localizationService.Get("Status_ChooseOutputFolder", "Choose an output folder");
            }
            if (!HasSelectedImages) {
                return _localizationService.Get("Status_NoImagesSelected", "No images selected");
            }
            if (Images.Any(image => image.IsSelected && (V8Gallery is null ? image.WatermarkInstance is null : image.V8WatermarkInstance is null))) {
                return _localizationService.Get("Output_NoTemplate", "Choose a watermark template first.");
            }

            return _localizationService.Get("Action_Export", "Export");
        }
    }

    public bool CanResetWatermark => _activeTemplate is not null
        && ((_activeGalleryInstance is not null
                ? _activeEditSession?.HasUnsavedChanges == true
                : WatermarkResetService.HasWatermarkOverrides(_runtimeTemplateOverrides))
            || ContentEditor.IsDirty || PhotoCornersEditor.IsDirty);

    [ObservableProperty]
    public partial bool IsWatermarkExpanded { get; set; } = true;

    [ObservableProperty]
    public partial bool IsOutputExpanded { get; set; }

    [ObservableProperty]
    public partial bool HasSourceImage { get; set; }

    [ObservableProperty]
    public partial bool IsPreviewEmpty { get; set; } = true;

    /// <summary>
    /// The single state boundary between Filmstrip and the existing Preview
    /// Interactive Pipeline. Thumbnail work never writes PreviewBitmap.
    /// </summary>
    [ObservableProperty]
    public partial ImageItemViewModel? SelectedImage { get; set; }

    /// <summary>
    /// The full Native-rendered canvas shown by PreviewViewport. It never
    /// represents the decoded source image by itself.
    /// </summary>
    public WriteableBitmap? PreviewBitmap => _previewBitmap;

    /// <summary>
    /// Original-resolution canvas geometry belonging to PreviewBitmap. Proxy
    /// quality changes its pixel density, never the user's viewport coordinates.
    /// </summary>
    public PixelSize PreviewCanvasPixelSize { get; private set; }

    public bool HasPreviewBitmap => _previewBitmap is not null;

    public void SetActiveTemplate(WatermarkTemplate template) {
        SetActiveTemplate(template, ResolvedCapabilitySet.Empty);
    }

    public void SetActiveTemplate(
        WatermarkTemplate template,
        ResolvedCapabilitySet resolvedCapabilities) {
        ArgumentNullException.ThrowIfNull(template);
        SetActiveTemplateEntry(
            template.Id, template.Id, template.Name, template, resolvedCapabilities);
    }

    /// <summary>
    /// Opens an entry once, then resumes its existing in-memory session on
    /// subsequent selections. The saved baseline is never replaced by a click.
    /// </summary>
    public void SetActiveTemplateEntry(
        string entryId,
        string presetId,
        string name,
        WatermarkTemplate template,
        ResolvedCapabilitySet resolvedCapabilities,
        RuntimeTemplateOverrides? savedOverrides = null,
        BuiltInTemplateDefaults? defaultsSnapshot = null,
        DateTimeOffset? savedAt = null) {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(presetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(resolvedCapabilities);

        if (V8Gallery is not null) {
            throw new InvalidOperationException("Apply v8 snapshots through the Gallery workspace.");
        }
        if (SelectedImage is { } photo) {
            ApplyTemplateToPhoto(photo, entryId, presetId, name, template, resolvedCapabilities,
                savedOverrides, defaultsSnapshot, savedAt);
            return;
        }
        if (_isGalleryWorkspace) return;

        using var timings = _previewPerformance.Start("template-switch", template.Id,
            _templateSessionsByEntryId.ContainsKey(entryId));
        using var timingContext = timings?.Enter("ui");
        LogoEditor.SizeEditor.CommitNow();
        PhotoCornersEditor.Commit();
        StoreActiveTemplateSession();
        timings?.Checkpoint("ui.commit_edits");
        if (!_templateSessionsByEntryId.TryGetValue(entryId, out var session)) {
            session = new TemplateEditSession(
                entryId, presetId, name, template, resolvedCapabilities, savedOverrides,
                defaultsSnapshot ?? _effectiveTemplateBuilder.DefaultsSnapshot, savedAt);
        } else if (!string.Equals(session.PresetId, presetId, StringComparison.Ordinal)
            || !string.Equals(session.BaseTemplate.Id, template.Id, StringComparison.Ordinal)) {
            throw new ArgumentException(
                "A template entry cannot be reassigned to another preset during its editing session.",
                nameof(entryId));
        }
        timings?.Checkpoint("ui.session");

        // Validate before replacing active state. A failed selection must leave
        // the previous preview and its uncommitted draft intact.
        var definition = session.BaseTemplate;
        var runtimeTemplateOverrides = session.WorkingOverrides;
        var effectiveTemplate = _effectiveTemplateBuilder.Build(
            definition, runtimeTemplateOverrides, session.DefaultsSnapshot);
        timings?.Checkpoint("ui.build_template");
        var contentState = session.ContentEditorState;
        _templateSessionsByEntryId[entryId] = session;
        _activeEditSession = session;
        _activeTemplate = definition;
        _effectiveTemplate = effectiveTemplate;
        _runtimeTemplateOverrides = runtimeTemplateOverrides;
        _templateLoadFailed = false;
        ActiveTemplateId = definition.Id;
        SetResolvedCapabilities(session.Capabilities);
        _effectiveTemplateRevision = checked(_effectiveTemplateRevision + 1);
        RefreshActiveTemplateName();
        _isRestoringTemplateSession = true;
        try {
            RefreshPositionEditor(forceContent: true, resetContentSelection: true);
            ContentEditor.RestoreSessionState(contentState);
        }
        finally {
            _isRestoringTemplateSession = false;
        }
        RefreshTemplateSessionState();
        OnPropertyChanged(nameof(ActiveTemplateEntryId));
        OnPropertyChanged(nameof(ActivePresetId));
        timings?.Checkpoint("ui.refresh_editors");
        if (_loadedImage is null) {
            SetStatus(
                "Status_TemplateLoaded",
                "Loaded template: {0}. Choose an image to render its preview.",
                () => [GetActiveTemplateDisplayName()]);
            timings?.Complete("no-image");
            return;
        }

        RefreshFullCanvasPixelSize();
        timings?.Checkpoint("ui.canvas_geometry");
        QueuePreview(templateChanged: true, timings);
    }

    public void SetTemplateLoadFailure() {
        if (V8Gallery is not null || _activeGalleryInstance is not null) {
            // Catalog loading cannot invalidate a photo's captured design.
            return;
        }
        _previewRenderScheduler.InvalidatePendingRequest();
        StoreActiveTemplateSession();
        _activeEditSession = null;
        _activeGalleryInstance = null;
        _galleryResetBaseline = null;
        _activeTemplate = null;
        _effectiveTemplate = null;
        _runtimeTemplateOverrides = new RuntimeTemplateOverrides();
        _templateLoadFailed = true;
        ActiveTemplateId = null;
        OnPropertyChanged(nameof(ActiveTemplateEntryId));
        OnPropertyChanged(nameof(ActivePresetId));
        SetResolvedCapabilities(ResolvedCapabilitySet.Empty);
        RefreshPositionEditor(forceContent: true, resetContentSelection: true);
        _fullCanvasPixelSize = default;
        _effectiveTemplateRevision = checked(_effectiveTemplateRevision + 1);
        RefreshActiveTemplateName();
        SetStatus(
            "Status_TemplateLoadFailed",
            "The default template could not be loaded. See diagnostic output for details.");
    }

    public void SetActiveUserTemplate(UserTemplateDocument document) {
        var session = GetUserTemplateService().OpenSession(document);
        SetActiveTemplateEntry(
            session.EntryId, session.PresetId, session.Name, session.BaseTemplate,
            session.Capabilities, session.SavedOverrides, session.DefaultsSnapshot, session.SavedAt);
    }

    public async Task<UserTemplateDocument> SaveActiveTemplateAsAsync(
        string name,
        CancellationToken cancellationToken = default) {
        EnsureTemplateLibraryEditing();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Trim().Length > UserTemplateSerializer.MaximumNameLength) {
            throw new ArgumentException("Template names must contain at most 80 characters.", nameof(name));
        }
        var service = GetUserTemplateService();
        var source = PrepareTemplateForSave(cancellationToken);
        var document = await service.SaveAsAsync(source, name, cancellationToken);
        var savedSession = service.OpenSession(document);
        _templateSessionsByEntryId.Add(savedSession.EntryId, savedSession);

        // Do not switch away from newer edits or another entry selected while
        // the file write was pending. The saved sibling remains in the catalog.
        if (ReferenceEquals(_activeEditSession, source)
            && !ContentEditor.IsDirty
            && !PhotoCornersEditor.IsDirty
            && RuntimeTemplateOverridesComparer.AreEqual(_runtimeTemplateOverrides, document.SavedOverrides)) {
            SetActiveUserTemplate(document);
        }
        return document;
    }

    public async Task<UserTemplateDocument> SaveActiveTemplateAsync(CancellationToken cancellationToken = default) {
        EnsureTemplateLibraryEditing();
        var service = GetUserTemplateService();
        if (_activeEditSession is not { IsUserTemplate: true }) {
            throw new InvalidOperationException("Save a preset as a new user template first.");
        }
        var session = PrepareTemplateForSave(cancellationToken);
        var document = await service.SaveAsync(session, cancellationToken);
        if (ReferenceEquals(_activeEditSession, session)) {
            StoreActiveTemplateSession();
        }
        session.AcceptPersistedOverrides(document.SavedOverrides, document.UpdatedAt);
        RefreshTemplateSessionState();
        return document;
    }

    public async Task<UserTemplateDocument> RenameUserTemplateAsync(
        UserTemplateDocument document,
        string name,
        CancellationToken cancellationToken = default) {
        EnsureTemplateLibraryEditing();
        ArgumentNullException.ThrowIfNull(document);
        if (_templateSessionsByEntryId.TryGetValue(document.Id, out var session)
            && session.SavedAt != document.UpdatedAt) {
            throw new InvalidOperationException("The template has changed. Refresh the template list before renaming it.");
        }
        var renamed = await GetUserTemplateService().RenameAsync(document, name, cancellationToken);
        // The user can continue editing while the name is written. Only the
        // persisted identity/version changes; parameter and Content drafts stay.
        session?.AcceptPersistedName(renamed.Name, renamed.UpdatedAt);
        RefreshActiveTemplateName();
        RefreshStatusMessage();
        RefreshTemplateSessionState();
        return renamed;
    }

    public async Task DeleteUserTemplateAsync(string id, CancellationToken cancellationToken = default) {
        EnsureTemplateLibraryEditing();
        await GetUserTemplateService().DeleteAsync(id, cancellationToken);
        if (_activeGalleryInstance is null && string.Equals(ActiveTemplateEntryId, id, StringComparison.Ordinal)) {
            SetTemplateLoadFailure();
            SetPreviewBitmap(null);
        }
        _templateSessionsByEntryId.Remove(id);
        RefreshTemplateSessionState();
    }

    private TemplateEditSession PrepareTemplateForSave(CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        if (_activeEditSession is null) {
            throw new InvalidOperationException("Choose a template before saving.");
        }
        LogoEditor.SizeEditor.CommitNow();
        PhotoCornersEditor.Commit();
        if (ContentEditor.IsDirty) {
            ContentEditor.ApplyCommand.Execute(null);
            if (ContentEditor.IsDirty) {
                throw new InvalidOperationException(ContentEditor.Error ?? "Correct the Content draft before saving.");
            }
        }
        StoreActiveTemplateSession();
        return _activeEditSession;
    }

    private UserTemplateService GetUserTemplateService() {
        return _userTemplateService ?? throw new InvalidOperationException("User template storage is unavailable.");
    }

    public PropertyEditResult ApplyPropertyEdit(PropertyEditCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return ApplyPropertyEditsCore([command], isBatch: false);
    }

    public PropertyEditResult ApplyPropertyEdits(IReadOnlyList<PropertyEditCommand> commands) {
        ArgumentNullException.ThrowIfNull(commands);
        if (commands.Count == 0) {
            throw new ArgumentException("At least one text style edit is required.", nameof(commands));
        }
        return ApplyPropertyEditsCore(commands, isBatch: true);
    }

    private PropertyEditResult ApplyPropertyEditsCore(IReadOnlyList<PropertyEditCommand> commands, bool isBatch) {
        var command = commands[0];

        if (_activeTemplate is null || _effectiveTemplate is null)
        {
            return PropertyEditResult.ValidationFailed(
                command.PropertyKey,
                _localizationService.Get(
                    "Validation_NoActiveTemplate",
                    "No active template is available for editing."));
        }

        if (_activeGalleryInstance is not null) {
            var unavailable = commands.FirstOrDefault(item => !IsPublishedGalleryEdit(item));
            if (unavailable is not null) {
                return PropertyEditResult.ValidationFailed(unavailable.PropertyKey,
                    $"Property '{unavailable.PropertyKey.CanonicalName}' is not published as an editable instance field.");
            }
        }

        var result = ApplyGalleryResets(commands) ?? (isBatch
            ? _watermarkPropertyEditService.ApplyBatch(
                _activeTemplate, _runtimeTemplateOverrides, ResolvedCapabilities,
                _effectiveTemplateRevision, commands, _activeEditSession?.DefaultsSnapshot)
            : _watermarkPropertyEditService.Apply(
                _activeTemplate, _runtimeTemplateOverrides, ResolvedCapabilities,
                _effectiveTemplateRevision, command, _activeEditSession?.DefaultsSnapshot));
        if (result.Status != PropertyEditStatus.Committed)
        {
            if (command.PropertyKey is InfoBarPositionKey
                && result.Status == PropertyEditStatus.ValidationFailed
                && result.Error is not null) {
                PositionEditor.SetError(result.Error);
            } else if (command.PropertyKey is OverlayPositionKey
                && result.Status == PropertyEditStatus.ValidationFailed
                && result.Error is not null) {
                OverlayPositionEditor.SetError(result.Error);
            } else if (command.PropertyKey is LogoSourceKey logoKey
                && result.Status == PropertyEditStatus.ValidationFailed
                && result.Error is not null) {
                RefreshPositionEditor();
                LogoEditor.SetError(logoKey.LogoSlot, result.Error);
            } else if (command.PropertyKey is LogoConnectorTextKey
                && result.Status == PropertyEditStatus.ValidationFailed
                && result.Error is not null) {
                LogoEditor.Connector.SetError(result.Error);
            } else if ((command.PropertyKey is InfoBarSizeKey or SidebarWidthKey)
                && result.Status == PropertyEditStatus.ValidationFailed
                && result.Error is not null) {
                RefreshPositionEditor();
                SpacingEditor.SetError(command.PropertyKey, result.Error);
            } else if (command.PropertyKey is LogoSizeKey
                && result.Status == PropertyEditStatus.ValidationFailed
                && result.Error is not null) {
                RefreshPositionEditor();
                LogoEditor.SizeEditor.SetError(result.Error);
            } else if ((command.PropertyKey is BackgroundModeKey or BackgroundBlurKey or BackgroundShadowKey)
                && result.Status == PropertyEditStatus.ValidationFailed
                && result.Error is not null) {
                RefreshPositionEditor();
                BackgroundEditor.SetError(command.PropertyKey, result.Error);
            } else if (command.PropertyKey is ContentDefaultSeparatorKey
                && result.Status == PropertyEditStatus.ValidationFailed
                && result.Error is not null) {
                RefreshPositionEditor();
                ContentEditor.SetError(result.Error);
            } else if (command.PropertyKey is ContentSourceKey or ContentEnabledKey
                && result.Status == PropertyEditStatus.ValidationFailed
                && result.Error is not null
                && command.Target is not null) {
                RefreshPositionEditor();
                ContentEditor.SetError(result.Error, command.Target);
            } else if ((command.PropertyKey is TypographyFontKey
                or TypographyFontSizeKey
                or TextColorKey)
                && result.Status == PropertyEditStatus.ValidationFailed
                && result.Error is not null
                && command.Target is not null) {
                RefreshPositionEditor();
                TypographyEditor.SetError(command.Target, result.Error);
            } else {
                RefreshPositionEditor();
            }

            return result;
        }

        // MainViewModel is the single current-state owner. These assignments
        // are deliberately synchronous and adjacent: no candidate becomes
        // visible without its matching effective template and revision.
        _runtimeTemplateOverrides = result.CandidateOverrides!;
        _effectiveTemplate = result.CandidateEffectiveTemplate!;
        _effectiveTemplateRevision = result.Revision!.Value;

        if (NeedsCanvasSizeRefresh(result.PreviewImpact))
        {
            RefreshFullCanvasPixelSize();
        }

        if (result.PreviewImpact != PreviewImpact.None)
        {
            QueuePreview(templateChanged: false);
        }

        // Content drafts remain intact while unrelated Inspector properties
        // are edited. RefreshPositionEditor() only rebuilds Content when it
        // is not dirty, while the other editor groups always refresh.
        RefreshPositionEditor();
        return result;
    }

    private ContentSectionEditResult ApplyContentSection(ContentSectionDraft draft) {
        ArgumentNullException.ThrowIfNull(draft);

        if (_activeTemplate is null || _effectiveTemplate is null) {
            return ContentSectionEditResult.ValidationFailed(
                _localizationService.Get(
                    "Validation_NoActiveTemplate",
                    "No active template is available for editing."));
        }

        var result = _contentSectionEditService.ApplyContentSection(
            _activeTemplate,
            _runtimeTemplateOverrides,
            _effectiveTemplate,
            ResolvedCapabilities,
            _effectiveTemplateRevision,
            draft,
            _activeEditSession?.DefaultsSnapshot);
        if (result.Status != ContentSectionEditStatus.Committed) {
            return result;
        }

        _runtimeTemplateOverrides = result.CandidateOverrides!;
        _effectiveTemplate = result.CandidateEffectiveTemplate!;
        _effectiveTemplateRevision = result.Revision!.Value;
        if (NeedsCanvasSizeRefresh(result.PreviewImpact)) {
            RefreshFullCanvasPixelSize();
        }

        if (result.PreviewImpact != PreviewImpact.None) {
            QueuePreview(templateChanged: false);
        }

        RefreshPositionEditor(forceContent: !_isLiveContentEditingEnabled);
        return result;
    }

    private void DiscardContentDraft() {
        RefreshPositionEditor(forceContent: true);
    }

    private void RestoreSavedTemplate() {
        if (_activeEditSession is null || _activeTemplate is null
            || (_activeGalleryInstance is null && !HasUnsavedTemplateChanges)) {
            return;
        }

        var savedOverrides = _activeEditSession.SavedOverrides;
        var effectiveTemplate = _effectiveTemplateBuilder.Build(
            _activeTemplate, savedOverrides, _activeEditSession.DefaultsSnapshot);
        StoreActiveTemplateSession();
        _activeEditSession.RestoreSavedOverrides();
        var contentState = _activeEditSession.ContentEditorState;
        _runtimeTemplateOverrides = savedOverrides;
        _effectiveTemplate = effectiveTemplate;
        _effectiveTemplateRevision = checked(_effectiveTemplateRevision + 1);
        _isRestoringTemplateSession = true;
        try {
            RefreshPositionEditor(forceContent: true, discardPhotoCornersInput: true);
            ContentEditor.RestoreSessionState(contentState);
        }
        finally {
            _isRestoringTemplateSession = false;
        }
        RefreshTemplateSessionState();
        RefreshFullCanvasPixelSize();
        QueuePreview(templateChanged: false);
    }

    private void ResetContentSection() {
        if (_activeTemplate is null || _effectiveTemplate is null) {
            return;
        }

        var result = _contentSectionEditService.ResetContentSection(
            _activeTemplate,
            _runtimeTemplateOverrides,
            _effectiveTemplateRevision,
            _activeEditSession?.DefaultsSnapshot,
            _activeGalleryInstance?.Snapshot.SavedOverrides);
        if (result.Status == ContentSectionEditStatus.ValidationFailed) {
            if (result.Error is not null) {
                ContentEditor.SetError(result.Error);
            }

            return;
        }

        if (result.Status == ContentSectionEditStatus.NoChange) {
            RefreshPositionEditor(forceContent: true);
            return;
        }

        _runtimeTemplateOverrides = result.CandidateOverrides!;
        _effectiveTemplate = result.CandidateEffectiveTemplate!;
        _effectiveTemplateRevision = result.Revision!.Value;
        if (result.PreviewImpact != PreviewImpact.None) {
            QueuePreview(templateChanged: false);
        }

        RefreshPositionEditor(forceContent: true);
    }

    private void ResetWatermark() {
        if (_activeTemplate is null || _effectiveTemplate is null) {
            return;
        }

        if (_activeGalleryInstance is not null) {
            RestoreSavedTemplate();
            return;
        }

        var result = _watermarkResetService.ResetWatermark(
            _activeTemplate,
            _runtimeTemplateOverrides,
            _effectiveTemplateRevision,
            _activeEditSession?.DefaultsSnapshot);
        if (result.Status == WatermarkResetStatus.ValidationFailed) {
            SetStatus(
                "Status_WatermarkResetFailed",
                "Unable to reset watermark: {0}",
                result.Error);
            return;
        }

        if (result.Status == WatermarkResetStatus.NoChange) {
            RefreshPositionEditor(forceContent: true, discardPhotoCornersInput: true);
            return;
        }

        _runtimeTemplateOverrides = result.CandidateOverrides!;
        _effectiveTemplate = result.CandidateEffectiveTemplate!;
        _effectiveTemplateRevision = result.Revision!.Value;
        if (NeedsCanvasSizeRefresh(result.PreviewImpact)) {
            RefreshFullCanvasPixelSize();
        }

        // Rebuild the Content draft from the committed reset state before the
        // single preview request. Configure preserves a still-valid selection.
        RefreshPositionEditor(forceContent: true, discardPhotoCornersInput: true);
        if (result.PreviewImpact != PreviewImpact.None) {
            QueuePreview(templateChanged: false);
        }
    }

    private void SubmitPosition(CanvasSide side) {
        var result = ApplyPropertyEdit(new PropertyEditCommand(
            new InfoBarPositionKey(),
            new InfoBarPositionValue(side)));
        if (result.Status == PropertyEditStatus.ValidationFailed
            && result.Error is not null) {
            PositionEditor.SetError(result.Error);
        }
    }

    private void SubmitLogoSource(LogoSlot slot, LogoSource source) {
        ApplyPropertyEdit(new PropertyEditCommand(
            new LogoSourceKey(slot),
            new LogoSourceValue(source)));
    }

    private void SubmitLogoConnectorText(string text) {
        ApplyPropertyEdit(new PropertyEditCommand(
            new LogoConnectorTextKey(),
            new LogoConnectorTextValue(text)));
    }

    private void SubmitOverlayPosition(OverlayAnchor anchor) {
        var result = ApplyPropertyEdit(new PropertyEditCommand(
            new OverlayPositionKey(),
            new OverlayPositionValue(anchor)));
        if (result.Status == PropertyEditStatus.ValidationFailed
            && result.Error is not null) {
            OverlayPositionEditor.SetError(result.Error);
        }
    }

    public async Task AddImagesAsync(IEnumerable<string> imagePaths) {
        ArgumentNullException.ThrowIfNull(imagePaths);
        if (IsExporting) {
            return;
        }

        var paths = imagePaths
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (paths.Length == 0) {
            return;
        }

        SetStatus(
            "Status_ReadingImages",
            "Reading {0} image file(s)…",
            paths.Length);
        var results = new System.Collections.Concurrent.ConcurrentDictionary<string, ImageProbe>(StringComparer.OrdinalIgnoreCase);
        var failures = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await Parallel.ForEachAsync(
            paths,
            new ParallelOptions { MaxDegreeOfParallelism = 2 },
            (path, _) => {
                try {
                    results[path] = _imageProbeService.Probe(path);
                }
                catch (Exception exception) {
                    failures.Enqueue($"{Path.GetFileName(path)}: {exception.Message}");
                }

                return ValueTask.CompletedTask;
            });

        if (IsExporting) {
            return;
        }

        ImageItemViewModel? firstAddedOrChanged = null;
        foreach (var path in paths) {
            if (!results.TryGetValue(path, out var probe)) {
                continue;
            }

            var existingIndex = FindImageIndex(probe.Identity);
            if (existingIndex >= 0) {
                var existing = Images[existingIndex];
                if (existing.Version == probe.Version) {
                    firstAddedOrChanged ??= existing;
                    continue;
                }

                var wasSelected = existing.IsSelected;
                UntrackImage(existing);
                _thumbnailScheduler.CancelImage(existing.Identity);
                _thumbnailCache.RemoveImage(existing.Identity);
                existing.Dispose();
                var refreshed = new ImageItemViewModel(probe, _thumbnailSettings.ThumbnailLongEdge) {
                    IsSelected = wasSelected,
                };
                TrackImage(refreshed);
                Images[existingIndex] = refreshed;
                firstAddedOrChanged ??= refreshed;
                continue;
            }

            var item = new ImageItemViewModel(probe, _thumbnailSettings.ThumbnailLongEdge);
            TrackImage(item);
            Images.Add(item);
            firstAddedOrChanged ??= item;
        }

        if (firstAddedOrChanged is not null) {
            if (SelectedImageCount == 0) {
                firstAddedOrChanged.IsSelected = true;
            }
            SelectedImage = firstAddedOrChanged;
        }

        UpdateFilmstripViewport(_visibleFilmstripStart, _visibleFilmstripCount);
        RefreshImageSelectionState();
        if (failures.IsEmpty) {
            SetStatus(
                "Status_ImagesAdded",
                "Added {0} image(s).",
                results.Count);
        } else {
            SetStatus(
                "Status_ImagesAddedWithFailures",
                "Added {0} image(s); {1} could not be read.",
                results.Count,
                failures.Count);
        }
    }

    public void ReportSourceImageLoadFailure(string message) {
        SetStatus(
            "Status_SourceImageLoadFailed",
            "Unable to load source image: {0}",
            message);
    }

    [RelayCommand(CanExecute = nameof(CanExportSelected))]
    private async Task ExportSelectedAsync() {
        if (V8Gallery is not null) {
            await V8Gallery.ExportSelectedAsync();
            return;
        }
        if (!CanExportSelected() || _imageExportService is null) {
            return;
        }

        LogoEditor.SizeEditor.CommitNow();
        PhotoCornersEditor.Commit();
        if (ContentEditor.IsDirty) {
            ContentEditor.ApplyCommand.Execute(null);
            if (ContentEditor.IsDirty) {
                return;
            }
        }

        var sourcePaths = Images
            .Where(static image => image.IsSelected)
            .Select(static image => image.SourcePath)
            .ToArray();
        var photoTemplates = Images.Where(static image => image.IsSelected)
            .ToDictionary(static image => Path.GetFullPath(image.SourcePath),
                image => image.WatermarkInstance!.BuildEffectiveTemplate(_effectiveTemplateBuilder),
                StringComparer.OrdinalIgnoreCase);
        var job = new ExportJob(
            Array.AsReadOnly(sourcePaths),
            photoTemplates.Values.First(),
            OutputEditor.DestinationFolder,
            OutputEditor.FormatMode,
            OutputEditor.JpegQuality,
            CaptureImageMetadataOverrides(),
            photoTemplates);
        var cancellation = new CancellationTokenSource();
        _exportCancellation = cancellation;
        ClearExportResult();
        IsCancellingExport = false;
        ExportProgressValue = 0;
        ExportProgressMaximum = sourcePaths.Length;
        ExportProgressText = string.Format(
            _localizationService.Culture,
            _localizationService.Get("Status_ExportingProgress", "Exporting {0} of {1}…"),
            0,
            sourcePaths.Length);
        IsExporting = true;

        var progress = new Progress<ExportProgress>(value => {
            if (!ReferenceEquals(_exportCancellation, cancellation)) {
                return;
            }

            ExportProgressValue = value.Completed;
            ExportProgressText = string.Format(
                _localizationService.Culture,
                _localizationService.Get("Status_ExportingProgress", "Exporting {0} of {1}…"),
                value.Completed,
                value.Total);
        });

        try {
            var result = await _imageExportService.ExportAsync(job, progress, cancellation.Token);
            if (result.Cancelled) {
                SetExportResult(
                    "Status_ExportCancelledSummary",
                    "Cancelled · {0} of {1} processed",
                    "Status_ExportCancelled",
                    "Export cancelled after {0} of {1} image(s).",
                    result.Succeeded + result.Failed,
                    result.Total);
            } else if (result.Failed == 0) {
                SetExportResult(
                    "Status_ExportCompletedSummary",
                    "Exported {0} image(s)",
                    "Status_ExportCompleted",
                    "Exported {0} image(s) to {1}.",
                    result.Succeeded,
                    job.DestinationFolder);
            } else {
                SetExportResult(
                    "Status_ExportFailuresSummary",
                    "Exported {0} · {1} failed",
                    "Status_ExportCompletedWithFailures",
                    "Exported {0} image(s); {1} failed. First error: {2}",
                    result.Succeeded,
                    result.Failed,
                    result.Failures[0].Message);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
            SetExportResult(
                "Status_ExportCancelledSummary",
                "Cancelled · {0} of {1} processed",
                "Status_ExportCancelled",
                "Export cancelled after {0} of {1} image(s).",
                ExportProgressValue,
                ExportProgressMaximum);
        }
        catch (Exception exception) {
            SetExportResult(
                "Status_ExportFailedSummary",
                "Export failed",
                "Status_ExportFailed",
                "Unable to export images: {0}",
                exception.GetBaseException().Message);
        }
        finally {
            if (ReferenceEquals(_exportCancellation, cancellation)) {
                _exportCancellation = null;
            }
            cancellation.Dispose();
            IsCancellingExport = false;
            IsExporting = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancelExport))]
    private void CancelExport() {
        if (_exportCancellation is null || IsCancellingExport) {
            return;
        }

        IsCancellingExport = true;
        _exportCancellation.Cancel();
    }

    private bool CanExportSelected() {
        if (V8Gallery is not null) return V8Gallery.CanExport;
        return _imageExportService is not null
            && !IsExporting
            && HasSelectedImages
            && Images.Where(static image => image.IsSelected).All(static image => image.WatermarkInstance is not null)
            && OutputEditor.IsConfigured;
    }

    private bool CanCancelExport() {
        return IsExporting && !IsCancellingExport;
    }

    [RelayCommand(CanExecute = nameof(CanRemoveSelectedImage))]
    private void RemoveSelectedImage() {
        if (!CanRemoveSelectedImage() || SelectedImage is null) {
            return;
        }

        var removedIndex = Images.IndexOf(SelectedImage);
        if (removedIndex < 0) {
            return;
        }

        var removed = SelectedImage;
        UntrackImage(removed);
        _thumbnailScheduler.CancelImage(removed.Identity);
        _thumbnailCache.RemoveImage(removed.Identity);
        Images.RemoveAt(removedIndex);
        removed.Dispose();
        SelectedImage = Images.Count == 0
            ? null
            : Images[Math.Min(removedIndex, Images.Count - 1)];
        UpdateFilmstripViewport(_visibleFilmstripStart, _visibleFilmstripCount);
        RefreshImageSelectionState();
    }

    [RelayCommand(CanExecute = nameof(CanChangeImageCollection))]
    private void ToggleSelectAllImages() {
        if (!CanChangeImageCollection()) {
            return;
        }

        var shouldSelect = !AreAllImagesSelected;
        foreach (var image in Images) {
            image.IsSelected = shouldSelect;
        }

        RefreshImageSelectionState();
    }

    [RelayCommand(CanExecute = nameof(CanRemoveSelectedImages))]
    private void RemoveSelectedImages() {
        if (!CanRemoveSelectedImages()) {
            return;
        }

        var selectedImages = Images.Where(static image => image.IsSelected).ToArray();
        if (selectedImages.Length == 0) {
            return;
        }

        var selectedSet = selectedImages.ToHashSet();
        var selectedImageIndex = SelectedImage is null ? -1 : Images.IndexOf(SelectedImage);
        var selectedImageWasRemoved = SelectedImage is not null && selectedSet.Contains(SelectedImage);
        var survivors = Images.Where(image => !selectedSet.Contains(image)).ToArray();
        var nextImage = selectedImageWasRemoved && survivors.Length > 0
            ? survivors[Math.Min(Math.Max(selectedImageIndex, 0), survivors.Length - 1)]
            : SelectedImage;

        if (selectedImageWasRemoved) {
            SelectedImage = null;
        }

        foreach (var image in selectedImages) {
            var imageIndex = Images.IndexOf(image);
            if (imageIndex < 0) {
                continue;
            }

            UntrackImage(image);
            _thumbnailScheduler.CancelImage(image.Identity);
            _thumbnailCache.RemoveImage(image.Identity);
            Images.RemoveAt(imageIndex);
            image.Dispose();
        }

        if (nextImage is not null && Images.Contains(nextImage)) {
            SelectedImage = nextImage;
        }

        UpdateFilmstripViewport(_visibleFilmstripStart, _visibleFilmstripCount);
        RefreshImageSelectionState();
        SetStatus(
            "Status_SelectedImagesRemoved",
            "Removed {0} selected image(s).",
            selectedImages.Length);
    }

    [RelayCommand(CanExecute = nameof(CanChangeImageCollection))]
    private void ClearImages() {
        if (!CanChangeImageCollection()) {
            return;
        }

        _visibleFilmstripStart = 0;
        _visibleFilmstripCount = 0;
        _thumbnailInterest = [];
        SelectedImage = null;
        foreach (var image in Images) {
            UntrackImage(image);
            _thumbnailScheduler.CancelImage(image.Identity);
            _thumbnailCache.RemoveImage(image.Identity);
            image.Dispose();
        }

        Images.Clear();
        _thumbnailScheduler.CancelExcept(_thumbnailInterest);
        ImageData.Clear();
        RefreshImageSelectionState();
        SetStatus("Status_ImagesCleared", "Image collection cleared.");
    }

    private bool CanChangeImageCollection() => !IsExporting && Images.Count > 0;

    private bool CanRemoveSelectedImages() => !IsExporting && HasSelectedImages;

    private bool CanRemoveSelectedImage() => !IsExporting && SelectedImage is not null;

    private void NotifyCollectionCommands() {
        ToggleSelectAllImagesCommand.NotifyCanExecuteChanged();
        RemoveSelectedImagesCommand.NotifyCanExecuteChanged();
        RemoveSelectedImageCommand.NotifyCanExecuteChanged();
        ClearImagesCommand.NotifyCanExecuteChanged();
    }

    public void UpdateFilmstripViewport(int visibleStart, int visibleCount) {
        _visibleFilmstripStart = Math.Max(0, visibleStart);
        _visibleFilmstripCount = Math.Max(0, visibleCount);
        RefreshThumbnailRequests();
    }

    /// <summary>
    /// Accepts current Viewport geometry without duplicating any transform or
    /// Fit mathematics in the View. Pan callers never invoke this method.
    /// </summary>
    public void UpdatePreviewViewport(
        PreviewViewportState state,
        Size viewportLogicalSize,
        double renderScaling) {
        ArgumentNullException.ThrowIfNull(state);

        _previewViewportInput = new PreviewViewportInput(
            state.Mode,
            state.CustomZoom,
            state.OffsetX,
            state.OffsetY,
            viewportLogicalSize,
            renderScaling);
        QueuePreview(templateChanged: false);
    }

    public void Dispose() {
        if (_isDisposed) {
            return;
        }

        _isDisposed = true;
        _applicationConfiguration.Changed -= OnApplicationConfigurationChanged;
        TemplateBrowser.Dispose();
        ContentEditor.PropertyChanged -= OnContentEditorPropertyChanged;
        PhotoCornersEditor.PropertyChanged -= OnPhotoCornersEditorPropertyChanged;
        _localizationService.CultureChanged -= OnCultureChanged;
        OutputEditor.PropertyChanged -= OnOutputEditorPropertyChanged;
        _exportCancellation?.Cancel();
        _exportCancellation?.Dispose();
        _exportCancellation = null;
        _selectedImageLoadCancellation?.Cancel();
        _selectedImageLoadCancellation?.Dispose();
        _selectedImageLoadCancellation = null;
        foreach (var image in Images) {
            UntrackImage(image);
            image.Dispose();
        }
        Images.Clear();
        _thumbnailScheduler.Dispose();
        _previewRenderScheduler.Dispose();
        SpacingEditor.Dispose();
        LogoEditor.Dispose();
        BackgroundEditor.Dispose();
        TypographyEditor.Dispose();
        ContentEditor.Dispose();
        SetLoadedImage(null);
        _originalLoadedImage = null;
        SetPreviewBitmap(null);
    }

    partial void OnSelectedImageChanged(ImageItemViewModel? value) {
        V8Gallery?.OnPhotoChanged();
        RemoveSelectedImageCommand.NotifyCanExecuteChanged();
        _selectedImageLoadCancellation?.Cancel();
        _selectedImageLoadCancellation?.Dispose();
        _selectedImageLoadCancellation = null;
        _previewRenderScheduler.InvalidatePendingRequest();
        SetLoadedImage(null);
        _originalLoadedImage = null;
        SetPreviewBitmap(null);
        _requestedPreviewLevel = null;
        _committedPreviewLevel = null;
        RefreshThumbnailRequests();
        HasSourceImage = false;
        if (V8Gallery is null) RestorePhotoSession(value);

        if (value is null) {
            ImageData.Clear();
            return;
        }

        var cancellation = new CancellationTokenSource();
        _selectedImageLoadCancellation = cancellation;
        ImageData.BeginLoading(value.DisplayName);
        SetStatus(
            "Status_LoadingImage",
            "Loading {0}…",
            value.DisplayName);
        _ = LoadSelectedImageAsync(value, cancellation.Token);
    }

    private async Task LoadSelectedImageAsync(ImageItemViewModel image, CancellationToken cancellationToken) {
        try {
            var loadedImage = await Task.Run(() => _imageService.Open(image.SourcePath), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!ReferenceEquals(SelectedImage, image)) {
                return;
            }

            _originalLoadedImage = loadedImage;
            if (_imageMetadataEdits.TryGetValue(image.Identity, out var edits)
                && edits.Version == image.Version) {
                loadedImage = loadedImage.WithMetadata(edits.MetadataOverride.ApplyTo(loadedImage.Metadata));
            }
            var imageDataPresentation = _imageDataFormatter.Format(image.DisplayName, loadedImage);
            image.Metadata = loadedImage.Metadata;
            SetLoadedImage(loadedImage);
            _imageVersion = checked(_imageVersion + 1);
            _metadataRevision = checked(_metadataRevision + 1);
            ImageData.SetImage(imageDataPresentation, loadedImage.Metadata);
            HasSourceImage = true;
            RefreshFullCanvasPixelSize();
            if (_activeTemplate is null) {
                SetStatus(
                    "Status_ImageLoadedChooseTemplate",
                    "Loaded {0}; choose a template to render its preview.",
                    image.DisplayName);
            } else {
                var activeTemplate = _activeTemplate;
                SetStatus(
                    "Status_PreparingPreview",
                    "Preparing {0} preview…",
                    () => [GetTemplateDisplayName(activeTemplate)]);
            }
            QueuePreview(templateChanged: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
        }
        catch (Exception exception) {
            if (ReferenceEquals(SelectedImage, image)) {
                ImageData.SetUnavailable(image.DisplayName);
                ReportSourceImageLoadFailure(exception.Message);
            }
        }
    }

    private void RefreshThumbnailRequests() {
        var prioritized = new Dictionary<ImageItemViewModel, ThumbnailPriority>();
        if (SelectedImage is not null && Images.Contains(SelectedImage)) {
            prioritized[SelectedImage] = ThumbnailPriority.Selected;
        }

        var visibleEnd = Math.Min(Images.Count, checked(_visibleFilmstripStart + _visibleFilmstripCount));
        for (var index = Math.Min(_visibleFilmstripStart, Images.Count); index < visibleEnd; index++) {
            prioritized.TryAdd(Images[index], ThumbnailPriority.Visible);
        }

        var nearStart = Math.Max(0, _visibleFilmstripStart - _thumbnailSettings.NearVisibleDistance);
        var nearEnd = Math.Min(Images.Count, checked(visibleEnd + _thumbnailSettings.NearVisibleDistance));
        for (var index = nearStart; index < nearEnd; index++) {
            prioritized.TryAdd(Images[index], ThumbnailPriority.NearVisible);
        }

        var nextInterest = prioritized.Keys.Select(static image => image.ThumbnailKey).ToHashSet();
        foreach (var image in Images) {
            if (!nextInterest.Contains(image.ThumbnailKey)) {
                _thumbnailCache.SetRetention(image.ThumbnailKey, ThumbnailPriority.Remaining);
                image.ClearThumbnail();
            }
        }

        _thumbnailInterest = nextInterest;
        _thumbnailScheduler.CancelExcept(_thumbnailInterest);
        foreach (var (image, priority) in prioritized.OrderBy(pair => pair.Value)) {
            _thumbnailCache.SetRetention(image.ThumbnailKey, priority);
            if (image.ThumbnailBitmap is not null) {
                continue;
            }

            image.SetThumbnailLoading();
            var key = image.ThumbnailKey;
            _thumbnailScheduler.Request(
                image.CreateThumbnailRequest(),
                priority,
                lease => {
                    if (_thumbnailInterest.Contains(key) && Images.Contains(image)) {
                        image.SetThumbnail(lease);
                    } else {
                        lease.Dispose();
                    }
                },
                _ => {
                    if (_thumbnailInterest.Contains(key) && Images.Contains(image)) {
                        image.SetThumbnailFailure();
                    }
                });
        }
    }

    private int FindImageIndex(string identity) {
        for (var index = 0; index < Images.Count; index++) {
            if (StringComparer.OrdinalIgnoreCase.Equals(Images[index].Identity, identity)) {
                return index;
            }
        }

        return -1;
    }

    private void TrackImage(ImageItemViewModel image) {
        image.PropertyChanged += OnImagePropertyChanged;
    }

    private void UntrackImage(ImageItemViewModel image) {
        image.PropertyChanged -= OnImagePropertyChanged;
        _imageMetadataEdits.Remove(image.Identity);
    }

    private void OnImagePropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(ImageItemViewModel.IsSelected)) {
            RefreshImageSelectionState();
        }
    }

    private void OnOutputEditorPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(OutputEditorViewModel.CanReset)) {
            OnPropertyChanged(nameof(CanResetOutput));
        }
        if (e.PropertyName is nameof(OutputEditorViewModel.DestinationFolder)
            or nameof(OutputEditorViewModel.FormatMode)
            or nameof(OutputEditorViewModel.JpegQuality)) {
            ClearExportResult();
        }
        OnPropertyChanged(nameof(ExportSummary));
        OnPropertyChanged(nameof(ExportSummaryToolTip));
        OnPropertyChanged(nameof(ExportDisabledReason));
        ExportSelectedCommand.NotifyCanExecuteChanged();
    }

    private void RefreshImageSelectionState() {
        ClearExportResult();
        OnPropertyChanged(nameof(CanImportFromPreview));
        OnPropertyChanged(nameof(CanManageTemplateLibrary));
        TemplateBrowser.RefreshState();
        var selectedCount = Images.Count(static image => image.IsSelected);
        SelectedImageCount = selectedCount;
        AreAllImagesSelected = Images.Count > 0 && selectedCount == Images.Count;
        OutputEditor.UpdateSelection(
            selectedCount,
            Images.Count(static image => image.IsSelected && image.Format == ImageFileFormat.Jpeg),
            Images.Count(static image => image.IsSelected && image.Format == ImageFileFormat.Png));
        OnPropertyChanged(nameof(ExportSummary));
        OnPropertyChanged(nameof(ExportSummaryToolTip));
        OnPropertyChanged(nameof(ExportDisabledReason));
        ExportSelectedCommand.NotifyCanExecuteChanged();
        NotifyCollectionCommands();
    }

    private void SetLoadedImage(LoadedImage? loadedImage) {
        if (ReferenceEquals(_loadedImage, loadedImage)) {
            return;
        }

        _loadedImage = loadedImage;
    }

    private void ApplyImageMetadataOverride(ImageMetadataOverride metadataOverride) {
        ArgumentNullException.ThrowIfNull(metadataOverride);
        if (metadataOverride.IsEmpty || SelectedImage is not { } image || _originalLoadedImage is null) {
            return;
        }

        var mergedOverride = _imageMetadataEdits.TryGetValue(image.Identity, out var edits)
            && edits.Version == image.Version
                ? edits.MetadataOverride.Merge(metadataOverride)
                : metadataOverride;
        _imageMetadataEdits[image.Identity] = new ImageMetadataEditSession(image.Version, mergedOverride);
        var loadedImage = _originalLoadedImage.WithMetadata(mergedOverride.ApplyTo(_originalLoadedImage.Metadata));
        image.Metadata = loadedImage.Metadata;
        SetLoadedImage(loadedImage);
        _metadataRevision = checked(_metadataRevision + 1);
        ImageData.SetImage(_imageDataFormatter.Format(image.DisplayName, loadedImage), loadedImage.Metadata);
        RefreshFullCanvasPixelSize();
        QueuePreview(templateChanged: false);
    }

    private IReadOnlyDictionary<string, ImageMetadataOverride> CaptureImageMetadataOverrides() {
        var snapshot = new Dictionary<string, ImageMetadataOverride>(StringComparer.OrdinalIgnoreCase);
        foreach (var image in Images.Where(static image => image.IsSelected)) {
            if (_imageMetadataEdits.TryGetValue(image.Identity, out var edits)
                && edits.Version == image.Version) {
                snapshot[Path.GetFullPath(image.SourcePath)] = edits.MetadataOverride;
            }
        }

        return new ReadOnlyDictionary<string, ImageMetadataOverride>(snapshot);
    }

    private void SetResolvedCapabilities(ResolvedCapabilitySet resolvedCapabilities) {
        if (ReferenceEquals(ResolvedCapabilities, resolvedCapabilities)) {
            return;
        }

        ResolvedCapabilities = resolvedCapabilities;
        OnPropertyChanged(nameof(ResolvedCapabilities));
    }

    private void RefreshPositionEditor(
        bool forceContent = false,
        bool resetContentSelection = false,
        bool discardPhotoCornersInput = false) {
        PositionEditor.Configure(_effectiveTemplate, ResolvedCapabilities);
        OverlayPositionEditor.Configure(_effectiveTemplate, ResolvedCapabilities);
        LogoEditor.Configure(_effectiveTemplate, ResolvedCapabilities);
        if (_activeGalleryInstance is not null) {
            if (!ResolvedCapabilities.Any(capability => capability.PropertyKey is LogoSizeKey
                && capability.Mode != CapabilityMode.Hidden)) {
                LogoEditor.SizeEditor.Configure(LogoSizeCapability.Create(mode: CapabilityMode.Hidden), LogoSizeSettings.DefaultPercent);
            }
            if (!ResolvedCapabilities.Any(capability => capability.PropertyKey is LogoConnectorTextKey
                && capability.Mode != CapabilityMode.Hidden)) {
                LogoEditor.Connector.Configure(string.Empty, false);
            }
        }
        PhotoCornersEditor.Configure(_activeGalleryInstance is null
            || ResolvedCapabilities.Any(capability => capability.PropertyKey is PhotoCornersKey
                && capability.Mode != CapabilityMode.Hidden) ? _effectiveTemplate : null, discardPhotoCornersInput);
        SpacingEditor.Configure(_effectiveTemplate, ResolvedCapabilities);
        BackgroundEditor.Configure(_effectiveTemplate, ResolvedCapabilities);
        if (forceContent || !ContentEditor.IsDirty) {
            ContentEditor.Configure(
                _activeTemplate,
                _effectiveTemplate,
                _runtimeTemplateOverrides,
                ResolvedCapabilities,
                resetContentSelection,
                _galleryResetBaseline,
                _activeGalleryInstance?.Snapshot.SavedOverrides);
        }

        RefreshSelectedContentEditors();
        OnPropertyChanged(nameof(ExportDisabledReason));
        ExportSelectedCommand.NotifyCanExecuteChanged();
        RefreshTemplateSessionState();
    }

    private void OnContentTargetSelected(WatermarkPropertyTarget? target) {
        RefreshSelectedContentEditors();
    }

    private void RefreshSelectedContentEditors() {
        TypographyEditor.ConfigureSelection(
            _effectiveTemplate,
            ResolvedCapabilities,
            ContentEditor.SelectedContentTargets);
        ContentEditor.SetTextStyleEditor(TypographyEditor.CurrentTarget);
        ContentEditor.UpdateResetAvailability(
            _activeTemplate,
            _runtimeTemplateOverrides,
            _activeGalleryInstance?.Snapshot.SavedOverrides);
    }

    private void StoreActiveTemplateSession() {
        if (_activeEditSession is null || _isRestoringTemplateSession) {
            return;
        }

        _activeEditSession.UpdateWorkingOverrides(_runtimeTemplateOverrides);
        _activeEditSession.StoreContentEditorState(ContentEditor.CaptureSessionState());
    }

    private void RefreshTemplateSessionState() {
        if (_isRestoringTemplateSession) {
            return;
        }

        StoreActiveTemplateSession();
        OnPropertyChanged(nameof(HasUnsavedTemplateChanges));
        OnPropertyChanged(nameof(HasAnyUnsavedTemplateChanges));
        OnPropertyChanged(nameof(UnsavedTemplateNames));
        RestoreSavedTemplateCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanResetWatermark));
        ResetWatermarkCommand.NotifyCanExecuteChanged();
        TemplateBrowser.RefreshState();
    }

    private void OnContentEditorPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(ContentSectionEditorViewModel.IsDirty)) {
            RefreshTemplateSessionState();
        }
    }

    private void OnPhotoCornersEditorPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(PhotoCornersEditorViewModel.IsDirty)) {
            RefreshTemplateSessionState();
        }
    }

    private void SetPreviewBitmap(WriteableBitmap? previewBitmap) {
        if (ReferenceEquals(_previewBitmap, previewBitmap)) {
            return;
        }

        Dispatcher.UIThread.VerifyAccess();
        var previousBitmap = _previewBitmap;
        _previewBitmap = previewBitmap;
        PreviewCanvasPixelSize = previewBitmap is null ? default : _fullCanvasPixelSize;
        OnPropertyChanged(nameof(PreviewCanvasPixelSize));
        OnPropertyChanged(nameof(PreviewBitmap));
        OnPropertyChanged(nameof(HasPreviewBitmap));
        IsPreviewEmpty = previewBitmap is null;
        previousBitmap?.Dispose();
    }

    private bool NeedsCanvasSizeRefresh(PreviewImpact impact) =>
        (impact & PreviewImpact.CanvasGeometry) != PreviewImpact.None
        || (impact != PreviewImpact.None && _effectiveTemplate is not null
            && TemplateGeometryResolver.RequiresContentMeasurement(_effectiveTemplate));

    private void RefreshFullCanvasPixelSize() {
        if (V8Gallery is not null) return;
        if (_effectiveTemplate is null || _loadedImage is null) {
            _fullCanvasPixelSize = default;
            return;
        }

        var orientedSource = PreviewImageGeometry.CreateOrientedVariant(_loadedImage);
        // Content can expand a structural InfoBar. Viewport zoom needs the same
        // measured canvas as Preview/Export, including edited text and fonts.
        var canvasSize = TemplateGeometryResolver.RequiresContentMeasurement(_effectiveTemplate)
            && _nativeRenderRequestBuilder is not null
            ? _nativeRenderRequestBuilder.CreatePreviewCompositionWithDiagnostics(
                _effectiveTemplate, orientedSource).Composition.Layout.CanvasSize
            : _templateGeometryResolver.ResolveCanvasSize(_effectiveTemplate, orientedSource.PixelSize);
        _fullCanvasPixelSize = new PixelSize(
            canvasSize.Width,
            canvasSize.Height);
    }

    private void QueuePreview(bool templateChanged, PreviewTimingOperation? timings = null) {
        if (V8Gallery is not null) {
            V8Gallery.RequestPreview(_loadedImage);
            return;
        }
        if (_loadedImage is null
            || _effectiveTemplate is null
            || _previewViewportInput is null
            || _fullCanvasPixelSize.Width <= 0
            || _fullCanvasPixelSize.Height <= 0) {
            return;
        }

        var viewport = _previewViewportInput.Value;
        var state = new PreviewViewportState {
            Mode = viewport.Mode,
            CustomZoom = viewport.CustomZoom,
            OffsetX = viewport.OffsetX,
            OffsetY = viewport.OffsetY,
        };
        var orientedSource = PreviewImageGeometry.CreateOrientedVariant(_loadedImage);
        var requirement = _previewResolutionEvaluator.Evaluate(
            state,
            viewport.LogicalSize,
            _fullCanvasPixelSize,
            orientedSource.PixelSize,
            viewport.RenderScaling);
        if (!requirement.IsValid) {
            return;
        }

        var previousLevel = _requestedPreviewLevel ?? _committedPreviewLevel;
        var level = _previewLevelSelector.Select(
            requirement,
            Math.Max(orientedSource.PixelSize.Width, orientedSource.PixelSize.Height),
            previousLevel);
        var delay = templateChanged
            ? _previewQualitySettings.TemplateDebounce
            : IsDowngrade(level, previousLevel, orientedSource.PixelSize)
                ? _previewQualitySettings.DowngradeDelay
                : TimeSpan.Zero;
        _requestedPreviewLevel = level;

        var request = new PreviewRenderRequest(
            Path.GetFullPath(_loadedImage.SourcePath),
            _imageVersion,
            _effectiveTemplateRevision,
            _metadataRevision,
            _loadedImage,
            _effectiveTemplate,
            level,
            NativePreviewColorConfiguration.SourceIccToSrgb) { Timings = timings };
        timings?.Checkpoint("ui.prepare_request");
        _previewRenderScheduler.Request(
            request,
            delay,
            CommitPreviewBitmap,
            ReportPreviewRenderFailure);
    }

    private bool CommitPreviewBitmap(PreviewRequestKey key, WriteableBitmap previewBitmap) {
        Dispatcher.UIThread.VerifyAccess();
        if (key.ImageVersion != _imageVersion
            || key.EffectiveTemplateRevision != _effectiveTemplateRevision
            || key.MetadataRevision != _metadataRevision
            || key.ColorConfiguration != NativePreviewColorConfiguration.SourceIccToSrgb) {
            return false;
        }

        SetPreviewBitmap(previewBitmap);
        _committedPreviewLevel = key.ProxyLevel;
        var activeTemplate = _activeTemplate!;
        var renderedWidth = previewBitmap.PixelSize.Width;
        var renderedHeight = previewBitmap.PixelSize.Height;
        SetStatus(
            "Status_PreviewRendered",
            "Rendered {0}: {1} × {2} px.",
            () => [
                GetTemplateDisplayName(activeTemplate),
                renderedWidth,
                renderedHeight,
            ]);
        return true;
    }

    private void ReportPreviewRenderFailure(PreviewRequestKey key, Exception exception) {
        Dispatcher.UIThread.VerifyAccess();
        if (key.ImageVersion != _imageVersion
            || key.EffectiveTemplateRevision != _effectiveTemplateRevision
            || key.MetadataRevision != _metadataRevision
            || key.ColorConfiguration != NativePreviewColorConfiguration.SourceIccToSrgb) {
            return;
        }

        var message = exception.GetBaseException().Message;
        var activeTemplate = _activeTemplate;
        SetStatus(
            "Status_PreviewRenderFailed",
            "Unable to render {0} preview: {1}",
            () => [
                activeTemplate is null
                    ? _localizationService.Get("Status_CurrentTemplate", "current")
                    : GetTemplateDisplayName(activeTemplate),
                message,
            ]);
    }

    private void ChangeLanguage(string? cultureName) {
        if (!string.IsNullOrWhiteSpace(cultureName)) {
            _localizationService.SetCulture(cultureName);
        }
    }

    private void OnCultureChanged(object? sender, EventArgs e) {
        RefreshLocalizedState();
    }

    private void OnApplicationConfigurationChanged(object? sender, EventArgs e) {
        if (Dispatcher.UIThread.CheckAccess()) {
            RefreshApplicationConfiguration();
        } else {
            Dispatcher.UIThread.Post(RefreshApplicationConfiguration);
        }
    }

    private void RefreshApplicationConfiguration() {
        if (_isDisposed || !SetProperty(ref _cameraModelSymbolsEnabled,
            _applicationConfiguration.Configuration.Global.CameraModelSymbols,
            nameof(CameraModelSymbolsEnabled))) {
            return;
        }

        _effectiveTemplateRevision++;
        QueuePreview(templateChanged: false);
        TemplateBrowser.RefreshThumbnails();
    }

    private void RefreshLocalizedState() {
        ApplicationTitle = _localizationService.Get("App_Title", "Parergon");
        RefreshActiveTemplateName();
        RefreshStatusMessage();
        OnPropertyChanged(nameof(SelectAllButtonLabel));
        OnPropertyChanged(nameof(IsChineseLanguage));
        OnPropertyChanged(nameof(IsEnglishLanguage));
        PositionEditor.RefreshLocalization();
        OverlayPositionEditor.RefreshLocalization();
        LogoEditor.RefreshLocalization();
        PhotoCornersEditor.RefreshLocalization();
        SpacingEditor.RefreshLocalization();
        BackgroundEditor.RefreshLocalization();
        TypographyEditor.RefreshLocalization();
        ContentEditor.RefreshLocalization();
        OutputEditor.RefreshLocalization();
        TemplateBrowser.RefreshLocalization();
        OnPropertyChanged(nameof(ExportSummary));
        OnPropertyChanged(nameof(ExportSummaryToolTip));
        OnPropertyChanged(nameof(ExportDisabledReason));
        if (IsExporting) {
            ExportProgressText = string.Format(
                _localizationService.Culture,
                _localizationService.Get("Status_ExportingProgress", "Exporting {0} of {1}…"),
                ExportProgressValue,
                ExportProgressMaximum);
        }
        if (_loadedImage is not null && SelectedImage is not null) {
            ImageData.SetPresentation(
                _imageDataFormatter.Format(SelectedImage.DisplayName, _loadedImage));
        } else {
            ImageData.RefreshLocalization();
        }
    }

    private void RefreshActiveTemplateName() {
        ActiveTemplateName = _activeTemplate is not null
            ? GetActiveTemplateDisplayName()
            : _templateLoadFailed
                ? _localizationService.Get("Template_LoadFailed", "Load failed")
                : _localizationService.Get("Template_NotLoaded", "Not loaded");
    }

    private string GetTemplateDisplayName(WatermarkTemplate template) {
        return LocalizedDisplayNames.Template(
            _localizationService,
            template.Id,
            template.Name);
    }

    private string GetActiveTemplateDisplayName() {
        return _activeEditSession is { } session
            && !string.Equals(session.EntryId, session.PresetId, StringComparison.Ordinal)
                ? session.Name
                : _activeTemplate is { } template ? GetTemplateDisplayName(template) : string.Empty;
    }

    private void SetExportResult(
        string summaryResourceKey,
        string summaryFallback,
        string detailResourceKey,
        string detailFallback,
        params object?[] arguments) {
        _exportResult = new ExportResultPresentation(
            summaryResourceKey, summaryFallback, detailResourceKey, detailFallback, arguments);
        SetStatus(detailResourceKey, detailFallback, arguments);
        OnPropertyChanged(nameof(ExportSummary));
        OnPropertyChanged(nameof(ExportSummaryToolTip));
    }

    private string FormatExportResult(bool detail) {
        if (_exportResult is not { } result) {
            return string.Empty;
        }

        var format = detail
            ? _localizationService.Get(result.DetailResourceKey, result.DetailFallback)
            : _localizationService.Get(result.SummaryResourceKey, result.SummaryFallback);
        return string.Format(_localizationService.Culture, format, result.Arguments);
    }

    private void ClearExportResult() {
        if (_exportResult is null) {
            return;
        }

        _exportResult = null;
        OnPropertyChanged(nameof(ExportSummary));
        OnPropertyChanged(nameof(ExportSummaryToolTip));
    }

    private void SetStatus(
        string resourceKey,
        string fallback,
        params object?[] arguments) {
        SetStatus(resourceKey, fallback, () => arguments);
    }

    private void SetStatus(
        string resourceKey,
        string fallback,
        Func<object?[]> argumentsFactory) {
        _statusResourceKey = resourceKey;
        _statusFallback = fallback;
        _statusArgumentsFactory = argumentsFactory;
        RefreshStatusMessage();
    }

    private void RefreshStatusMessage() {
        var format = _localizationService.Get(_statusResourceKey, _statusFallback);
        var arguments = _statusArgumentsFactory();
        StatusMessage = arguments.Length == 0
            ? format
            : string.Format(_localizationService.Culture, format, arguments);
    }

    private bool IsDowngrade(
        PreviewProxyLevel candidate,
        PreviewProxyLevel? previous,
        RasterImageSize orientedSourceSize) {
        return previous is not null
            && _previewLevelSelector.GetTargetLongEdge(candidate, Math.Max(orientedSourceSize.Width, orientedSourceSize.Height))
                < _previewLevelSelector.GetTargetLongEdge(previous.Value, Math.Max(orientedSourceSize.Width, orientedSourceSize.Height));
    }

    private readonly record struct PreviewViewportInput(
        PreviewZoomMode Mode,
        double CustomZoom,
        double OffsetX,
        double OffsetY,
        Size LogicalSize,
        double RenderScaling);

    private sealed record ExportResultPresentation(
        string SummaryResourceKey,
        string SummaryFallback,
        string DetailResourceKey,
        string DetailFallback,
        object?[] Arguments);

    private sealed record ImageMetadataEditSession(
        ImageFileVersion Version,
        ImageMetadataOverride MetadataOverride);
}
