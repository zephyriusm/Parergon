using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Diagnostics;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Shared;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>Owns photos, metadata, viewport and output state, independently of template editing.</summary>
public sealed partial class GalleryPhotoSessionViewModel : ViewModelBase, IDisposable
{
    private const int MaxImportErrorDialogItems = 8;

    private readonly ImageService                    _imageService;
    private readonly ImageDataFormatter              _imageDataFormatter;
    private readonly ImageProbeService               _imageProbeService;
    private readonly PreviewResolutionEvaluator      _previewResolutionEvaluator;
    private readonly ThumbnailCache                  _thumbnailCache;
    private readonly ThumbnailScheduler              _thumbnailScheduler;
    private readonly ThumbnailSettings               _thumbnailSettings;
    private readonly ILocalizationService            _localizationService;
    private readonly ApplicationConfigurationService _applicationConfiguration;
    private readonly IDiagnosticReporter             _diagnostics;
    private readonly CancellationTokenSource         _lifetime      = new();
    private readonly HashSet<ImageItemViewModel>     _trackedImages = [];

    private readonly Dictionary<string, ImageMetadataEditSession> _imageMetadataEdits =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, (ImageFileVersion Version, ImageMetadata Metadata)> _originalMetadataByIdentity =
        new(StringComparer.OrdinalIgnoreCase);

    private bool                      _cameraModelSymbolsEnabled;
    private bool                      _isDisposed;
    private LoadedImage?              _originalLoadedImage;
    private LoadedImage?              _loadedImage;
    private WriteableBitmap?          _previewBitmap;
    private PixelSize                 _fullCanvasPixelSize;
    private PreviewViewportInput?     _previewViewportInput;
    private CancellationTokenSource?  _selectedImageLoadCancellation;
    private CancellationTokenSource?  _exportCancellation;
    private Func<Task>?               _export;
    private Func<bool>?               _canExport;
    private HashSet<ThumbnailKey>     _thumbnailInterest = [];
    private int                       _visibleFilmstripStart;
    private int                       _visibleFilmstripCount;
    private int                       _selectedImageCount;
    private bool                      _areAllImagesSelected;
    private bool                      _isExporting;
    private bool                      _isCancellingExport;
    private int                       _exportProgressValue;
    private int                       _exportProgressMaximum = 1;
    private string                    _exportProgressText    = string.Empty;
    private ExportResultPresentation? _exportResult;
    private ImportErrorPresentation?  _importErrorDialog;
    private DiagnosticEntry?          _sessionDiagnostic;
    private string?                   _lastExportFolder;
    private string                    _statusResourceKey      = "Status_Ready";
    private string                    _statusFallback         = "Choose photos and a template to begin.";
    private Func<object?[]>           _statusArgumentsFactory = static () => [];

    public GalleryPhotoSessionViewModel(ImageService imageService, ImageDataFormatter imageDataFormatter,
        ImageProbeService imageProbeService, PreviewResolutionEvaluator previewResolutionEvaluator,
        ThumbnailCache thumbnailCache, ThumbnailScheduler thumbnailScheduler, ThumbnailSettings thumbnailSettings,
        ILocalizationService localizationService, ApplicationConfigurationService applicationConfiguration,
        IDiagnosticReporter? diagnostics = null)
    {
        _diagnostics        = diagnostics ?? AppDiagnosticReporter.Shared;
        _imageService       = imageService ?? throw new ArgumentNullException(nameof(imageService));
        _imageDataFormatter = imageDataFormatter ?? throw new ArgumentNullException(nameof(imageDataFormatter));
        _imageProbeService  = imageProbeService ?? throw new ArgumentNullException(nameof(imageProbeService));
        _previewResolutionEvaluator = previewResolutionEvaluator ??
                                      throw new ArgumentNullException(nameof(previewResolutionEvaluator));
        _thumbnailCache      = thumbnailCache ?? throw new ArgumentNullException(nameof(thumbnailCache));
        _thumbnailScheduler  = thumbnailScheduler ?? throw new ArgumentNullException(nameof(thumbnailScheduler));
        _thumbnailSettings   = thumbnailSettings ?? throw new ArgumentNullException(nameof(thumbnailSettings));
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        _applicationConfiguration = applicationConfiguration ??
                                    throw new ArgumentNullException(nameof(applicationConfiguration));
        _cameraModelSymbolsEnabled = _applicationConfiguration.Configuration.Global.CameraModelSymbols;
        ImageData = new ImageDataViewModel(
            _localizationService,
            ApplyImageMetadataOverride,
            ApplyBatchImageMetadataOverride,
            ResetCurrentImageMetadataOverride,
            ResetBatchImageMetadataOverride,
            allowBatchEdit: true);
        OutputEditor = new OutputEditorViewModel(
            _localizationService,
            _applicationConfiguration,
            reportConfigurationError: message =>
            {
                SetStatus(
                    "Status_ConfigurationSaveFailed",
                    "Unable to save application settings: {0}",
                    message);
                SetSessionDiagnostic(_diagnostics.ReportError(
                    "Gallery.Configuration",
                    StatusMessage));
            });
        ChangeLanguageCommand               =  new RelayCommand<string?>(ChangeLanguage);
        OutputEditor.PropertyChanged        += OnOutputEditorPropertyChanged;
        Images.CollectionChanged            += OnImagesChanged;
        _localizationService.CultureChanged += OnCultureChanged;
        _applicationConfiguration.Changed   += OnApplicationConfigurationChanged;
        RefreshLocalizedState();
    }

    public event Action? PhotoChanged;

    /// <summary>
    /// The selected photo's information arrived or was edited. <see cref="PhotoChanged"/> fires on selection, before the
    /// file is read, so anything shown from the photo's information (such as the brand behind an automatic logo) follows this.
    /// </summary>
    public event Action? PhotoMetadataChanged;

    public event Action<LoadedImage?>? PreviewRequested;

    public ObservableCollection<ImageItemViewModel> Images
    {
        get;
    } = [];

    public ImageDataViewModel ImageData
    {
        get;
    }

    public OutputEditorViewModel OutputEditor
    {
        get;
    }

    public IRelayCommand<string?> ChangeLanguageCommand
    {
        get;
    }

    public bool IsChineseLanguage => _localizationService.IsChinese;
    public bool IsEnglishLanguage => _localizationService.IsEnglish;

    internal void ConnectExport(Func<Task> export, Func<bool> canExport)
    {
        ArgumentNullException.ThrowIfNull(export);
        ArgumentNullException.ThrowIfNull(canExport);
        if (_export is not null)
        {
            throw new InvalidOperationException("The photo session already has an export coordinator.");
        }

        _export    = export;
        _canExport = canExport;
        RefreshExportCommands();
    }

    internal void DisconnectExport()
    {
        _export    = null;
        _canExport = null;
        RefreshExportCommands();
    }

    internal ImageMetadataOverride? CaptureMetadataOverride(ImageItemViewModel photo) =>
        _imageMetadataEdits.TryGetValue(photo.Identity, out var edits) && edits.Version == photo.Version
            ? edits.MetadataOverride
            : null;

    public bool CameraModelSymbolsEnabled
    {
        get => _cameraModelSymbolsEnabled;
        set
        {
            if (_cameraModelSymbolsEnabled == value)
            {
                return;
            }

            if (IsExporting)
            {
                OnPropertyChanged();
                return;
            }

            try
            {
                _applicationConfiguration.SetCameraModelSymbols(value);
            }
            catch (Exception exception) when (exception is IOException
                                                  or UnauthorizedAccessException or System.Security.SecurityException)
            {
                OnPropertyChanged();
                SetStatus("Status_ConfigurationSaveFailed", "Unable to save application settings: {0}",
                    exception.GetBaseException().Message);
                SetSessionDiagnostic(_diagnostics.ReportError(
                    "Gallery.Configuration",
                    StatusMessage,
                    exception: exception));
            }
        }
    }

    public int SelectedImageCount
    {
        get => _selectedImageCount;
        private set
        {
            if (_selectedImageCount == value)
            {
                return;
            }

            _selectedImageCount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedImages));
            OnPropertyChanged(nameof(SelectAllButtonLabel));
        }
    }

    public bool AreAllImagesSelected
    {
        get => _areAllImagesSelected;
        private set
        {
            if (_areAllImagesSelected == value)
            {
                return;
            }

            _areAllImagesSelected = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectAllButtonLabel));
        }
    }

    public bool HasSelectedImages => SelectedImageCount > 0;

    public string SelectionSummary => string.Format(_localizationService.Culture,
        _localizationService.Get("Gallery_SelectedCount", "{0} of {1} selected"), SelectedImageCount, Images.Count);

    public string ExportSelectedLabel => string.Format(_localizationService.Culture,
        _localizationService.Get("Gallery_ExportSelected", "Export {0}"), SelectedImageCount);

    public bool CanImportFromPreview => !_isDisposed && !IsExporting && Images.Count == 0;

    public string SelectAllButtonLabel => AreAllImagesSelected
        ? _localizationService.Get("Images_DeselectAll", "Deselect All")
        : _localizationService.Get("Images_SelectAll", "Select All");

    [ObservableProperty]
    public partial string ApplicationTitle
    {
        get;
        set;
    } = "Parergon";

    [ObservableProperty]
    public partial string StatusMessage
    {
        get;
        set;
    } = "Choose photos and a template to begin.";

    [ObservableProperty]
    public partial bool HasSourceImage
    {
        get;
        set;
    }

    [ObservableProperty]
    public partial bool IsPreviewEmpty
    {
        get;
        set;
    } = true;

    [ObservableProperty]
    public partial ImageItemViewModel? SelectedImage
    {
        get;
        set;
    }

    public WriteableBitmap? PreviewBitmap => _previewBitmap;

    public PixelSize PreviewCanvasPixelSize
    {
        get;
        private set;
    }

    public bool HasPreviewBitmap => _previewBitmap is not null;

    public bool IsExporting
    {
        get => _isExporting;
        private set
        {
            if (!SetProperty(ref _isExporting, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IsNotExporting));
            OnPropertyChanged(nameof(CanResetOutput));
            OnPropertyChanged(nameof(CanImportFromPreview));
            OnPropertyChanged(nameof(ExportSummary));
            OnPropertyChanged(nameof(ExportSummaryToolTip));
            OnPropertyChanged(nameof(HasExportStatusCard));
            OnPropertyChanged(nameof(CanOpenExportFolder));
            OnPropertyChanged(nameof(ExportDisabledReason));
            ExportSelectedCommand.NotifyCanExecuteChanged();
            CancelExportCommand.NotifyCanExecuteChanged();
            NotifyCollectionCommands();
        }
    }

    public bool IsNotExporting => !IsExporting;

    public bool CanResetOutput => IsNotExporting && OutputEditor.CanReset;

    public bool IsCancellingExport
    {
        get => _isCancellingExport;
        private set
        {
            if (!SetProperty(ref _isCancellingExport, value))
            {
                return;
            }

            CancelExportCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(ExportSummary));
            OnPropertyChanged(nameof(ExportSummaryToolTip));
        }
    }

    public int ExportProgressValue
    {
        get => _exportProgressValue;
        private set => SetProperty(ref _exportProgressValue, value);
    }

    public int ExportProgressMaximum
    {
        get => _exportProgressMaximum;
        private set => SetProperty(ref _exportProgressMaximum, Math.Max(1, value));
    }

    public string ExportProgressText
    {
        get => _exportProgressText;
        private set
        {
            if (SetProperty(ref _exportProgressText, value))
            {
                OnPropertyChanged(nameof(ExportSummary));
                OnPropertyChanged(nameof(ExportSummaryToolTip));
            }
        }
    }

    public string ExportSummary => IsExporting
        ? IsCancellingExport
            ? _localizationService.Get("Status_ExportCancelling", "Cancelling export…")
            : ExportProgressText
        : _exportResult is not null
            ? FormatExportResult(detail: false)
            : OutputEditor.ExportSummary;

    public bool HasExportResult => _exportResult is not null;

    public bool IsImportErrorDialogOpen => _importErrorDialog is not null;

    public bool IsImportErrorSevere => _importErrorDialog is { ImportedCount: 0 };

    public string ImportErrorDialogTitle => FormatImportErrorTitle();

    public string ImportErrorDialogMessage => FormatImportErrorMessage();

    public IReadOnlyList<string> ImportErrorDialogItems => FormatImportErrorItems();

    public bool HasImportErrorDialogItems => _importErrorDialog is { Entries.Count: > 0 };

    public DiagnosticEntry? SessionDiagnostic => _sessionDiagnostic;

    public bool HasExportStatusCard => IsExporting || HasExportResult;

    public string? LastExportFolder => _lastExportFolder;

    public bool CanOpenExportFolder => !IsExporting
                                       && !string.IsNullOrWhiteSpace(_lastExportFolder)
                                       && Directory.Exists(_lastExportFolder);

    public string ExportSummaryToolTip => IsExporting || _exportResult is not null
        ? $"{(IsExporting ? ExportSummary : FormatExportResult(detail: true))}{Environment.NewLine}{OutputEditor.ExportSummaryToolTip}"
        : OutputEditor.ExportSummaryToolTip;

    public string ExportDisabledReason
    {
        get
        {
            if (!HasSelectedImages)
            {
                return _localizationService.Get("Status_NoImagesSelected", "No images selected");
            }

            if (Images.Any(image => image.IsSelected && image.WatermarkInstance is null))
            {
                return _localizationService.Get("Output_NoTemplate", "Choose a watermark template first.");
            }

            if (!OutputEditor.IsConfigured)
            {
                return _localizationService.Get("Status_ChooseOutputFolder", "Choose a valid output folder");
            }

            if (OutputEditor.HasSuffixError)
            {
                return OutputEditor.SuffixError;
            }

            return _localizationService.Get("Action_Export", "Export");
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _lifetime.Cancel();
        _applicationConfiguration.Changed   -= OnApplicationConfigurationChanged;
        _localizationService.CultureChanged -= OnCultureChanged;
        OutputEditor.PropertyChanged        -= OnOutputEditorPropertyChanged;
        Images.CollectionChanged            -= OnImagesChanged;
        _exportCancellation?.Cancel();
        _exportCancellation = null;
        _isExporting        = false;
        _isCancellingExport = false;
        _selectedImageLoadCancellation?.Cancel();
        _selectedImageLoadCancellation?.Dispose();
        _selectedImageLoadCancellation = null;
        foreach (var image in Images)
        {
            UntrackImage(image);
            image.Dispose();
        }

        Images.Clear();
        SelectedImage  = null;
        HasSourceImage = false;
        ImageData.Clear();
        _imageMetadataEdits.Clear();
        _originalMetadataByIdentity.Clear();
        _thumbnailInterest = [];
        _thumbnailScheduler.CancelExcept(_thumbnailInterest);
        SetLoadedImage(null);
        _originalLoadedImage = null;
        SetPreviewBitmap(null);
        _export              = null;
        _canExport           = null;
        _importErrorDialog   = null;
        PhotoChanged         = null;
        PhotoMetadataChanged = null;
        PreviewRequested     = null;
        _lifetime.Dispose();
    }

    [RelayCommand]
    public void DismissImportErrorDialog() => SetImportErrorDialog(null);

    private void SetImportErrorDialog(ImportErrorPresentation? presentation)
    {
        if (Equals(_importErrorDialog, presentation))
        {
            return;
        }

        _importErrorDialog = presentation;
        OnPropertyChanged(nameof(IsImportErrorDialogOpen));
        OnPropertyChanged(nameof(IsImportErrorSevere));
        OnPropertyChanged(nameof(ImportErrorDialogTitle));
        OnPropertyChanged(nameof(ImportErrorDialogMessage));
        OnPropertyChanged(nameof(ImportErrorDialogItems));
        OnPropertyChanged(nameof(HasImportErrorDialogItems));
    }

    private string FormatImportErrorTitle()
    {
        if (_importErrorDialog is not { } error)
        {
            return string.Empty;
        }

        if (error.ImportedCount > 0)
        {
            return _localizationService.Get(
                "Gallery_ImportErrorTitle_Partial",
                "Some files could not be imported");
        }

        if (error.Entries.All(static entry =>
                entry.Kind is ImportErrorEntryKind.UnsupportedExtension or ImportErrorEntryKind.InvalidImageSignature))
        {
            return _localizationService.Get(
                "Gallery_ImportErrorTitle_Unsupported",
                "Unsupported image format");
        }

        return _localizationService.Get(
            "Gallery_ImportErrorTitle_Failed",
            "Unable to import photos");
    }

    private string FormatImportErrorMessage()
    {
        if (_importErrorDialog is not { } error)
        {
            return string.Empty;
        }

        var allUnsupportedExtensions = error.Entries.Count > 0
                                       && error.Entries.All(static entry =>
                                           entry.Kind == ImportErrorEntryKind.UnsupportedExtension);
        if (error.ImportedCount == 0)
        {
            if (error.DroppedFoldersOnly)
            {
                return _localizationService.Get(
                    "Gallery_ImportErrorMessage_UnsupportedFolders",
                    "No JPEG or PNG photos were found in the dropped folder(s). Parergon only supports JPEG and PNG formats.");
            }

            if (error.Entries.Count == 0)
            {
                return _localizationService.Get(
                    "Gallery_ImportErrorMessage_NoSupportedDrop",
                    "Only JPEG and PNG photos can be imported.");
            }

            if (allUnsupportedExtensions)
            {
                return _localizationService.Get(
                    "Gallery_ImportErrorMessage_UnsupportedFiles",
                    "Parergon only supports JPEG and PNG photos. The following file(s) could not be imported:");
            }

            return _localizationService.Get(
                "Gallery_ImportErrorMessage_ReadFailed",
                "Could not import the selected file(s). Parergon only supports valid JPEG and PNG photos:");
        }

        var format = allUnsupportedExtensions
            ? _localizationService.Get(
                "Gallery_ImportErrorMessage_PartialUnsupported",
                "Imported {0} photo(s), but {1} file(s) were skipped because only JPEG and PNG formats are supported:")
            : _localizationService.Get(
                "Gallery_ImportErrorMessage_PartialFailed",
                "Imported {0} photo(s), but {1} file(s) could not be imported (only valid JPEG and PNG photos are supported):");
        return string.Format(_localizationService.Culture, format, error.ImportedCount, error.Entries.Count);
    }

    private IReadOnlyList<string> FormatImportErrorItems()
    {
        if (_importErrorDialog is not { Entries.Count: > 0 } error)
        {
            return [];
        }

        var showReason = error.Entries.Any(static entry => entry.Kind != ImportErrorEntryKind.UnsupportedExtension);
        var visibleCount = Math.Min(MaxImportErrorDialogItems, error.Entries.Count);
        var items = new List<string>(visibleCount + (error.Entries.Count > MaxImportErrorDialogItems ? 1 : 0));
        for (var index = 0; index < visibleCount; index++)
        {
            var entry = error.Entries[index];
            if (!showReason)
            {
                items.Add(entry.FileName);
                continue;
            }

            var reason = entry.Kind switch
            {
                ImportErrorEntryKind.UnsupportedExtension => _localizationService.Get(
                    "Gallery_ImportErrorReason_UnsupportedFormat",
                    "Unsupported format"),
                ImportErrorEntryKind.InvalidImageSignature => _localizationService.Get(
                    "Gallery_ImportErrorReason_InvalidSignature",
                    "File content is not a valid JPEG or PNG"),
                _ => string.IsNullOrWhiteSpace(entry.Detail)
                    ? _localizationService.Get("Gallery_ImportErrorTitle_Failed", "Unable to import photos")
                    : entry.Detail,
            };
            items.Add($"{entry.FileName} — {reason}");
        }

        if (error.Entries.Count > MaxImportErrorDialogItems)
        {
            items.Add(string.Format(
                _localizationService.Culture,
                _localizationService.Get("Gallery_ImportErrorMoreFiles", "…and {0} more file(s)"),
                error.Entries.Count - MaxImportErrorDialogItems));
        }

        return items;
    }

    private enum ImportErrorEntryKind
    {
        UnsupportedExtension,
        InvalidImageSignature,
        ReadFailure,
    }

    private sealed record ImportErrorEntry(
        string FileName,
        ImportErrorEntryKind Kind,
        string? Detail = null);

    private sealed record ImportErrorPresentation(
        int ImportedCount,
        bool DroppedFoldersOnly,
        IReadOnlyList<ImportErrorEntry> Entries);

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
