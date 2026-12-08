using System.Collections.ObjectModel;
using System.Security;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Configuration;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Native;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Exporting;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Gallery;

public sealed class OutputEditorViewModel : ViewModelBase
{
    private readonly ILocalizationService             _localizationService;
    private readonly ApplicationConfigurationService? _configurationService;
    private readonly string                           _systemDefaultFolder;
    private readonly Action<string>?                  _reportConfigurationError;
    private          ExportConfiguration              _fallbackDefaults;
    private          string                           _destinationFolder;
    private          OutputFormatMode                 _formatMode;
    private          int                              _jpegQuality;
    private          bool                             _appendSuffix;
    private          string                           _outputSuffix;
    private          bool                             _skipExportDialog;
    private          int                              _selectedCount;
    private          int                              _selectedJpegCount;
    private          int                              _selectedPngCount;

    public OutputEditorViewModel(ILocalizationService localizationService)
        : this(localizationService, null, null, null)
    {
    }

    public OutputEditorViewModel(
        ILocalizationService localizationService,
        ApplicationConfigurationService? configurationService,
        string? systemDefaultFolder = null,
        Action<string>? reportConfigurationError = null)
    {
        _localizationService  = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        _configurationService = configurationService;
        _systemDefaultFolder = string.IsNullOrWhiteSpace(systemDefaultFolder)
            ? DefaultOutputFolderProvider.GetDefaultFolder()
            : Path.GetFullPath(systemDefaultFolder.Trim());
        _reportConfigurationError = reportConfigurationError;

        var initialDefaults = _configurationService?.Configuration.Export ?? new ExportConfiguration();
        _fallbackDefaults  = initialDefaults;
        _destinationFolder = ResolveDefaultFolder(initialDefaults);
        _formatMode        = initialDefaults.DefaultFormatMode;
        _jpegQuality       = Math.Clamp(initialDefaults.DefaultJpegQuality, 0, 100);
        _appendSuffix      = initialDefaults.AppendSuffix;
        _outputSuffix      = initialDefaults.OutputSuffix;
        _skipExportDialog  = initialDefaults.SkipExportDialog;

        FormatOptions = new ObservableCollection<OutputFormatOptionViewModel>([
            new(OutputFormatMode.Auto, _formatMode == OutputFormatMode.Auto, SelectFormat, _localizationService),
            new(OutputFormatMode.Jpeg, _formatMode == OutputFormatMode.Jpeg, SelectFormat, _localizationService),
            new(OutputFormatMode.Png, _formatMode == OutputFormatMode.Png, SelectFormat, _localizationService),
        ]);
        ResetCommand                = new RelayCommand(Reset, () => CanReset);
        ResetJpegQualityCommand     = new RelayCommand(() => JpegQuality = ActiveDefaults.DefaultJpegQuality);
        RestoreDefaultFolderCommand = new RelayCommand(RestoreDefaultFolder, () => CanRestoreDefaultFolder);
        ResetSuffixCommand          = new RelayCommand(ResetSuffix, () => CanResetSuffix);
        SaveAsDefaultCommand        = new RelayCommand(SaveAsDefault, () => CanSaveAsDefault);
    }

    public string DestinationFolder
    {
        get => _destinationFolder;
        set
        {
            var normalized = NormalizeFolder(value);
            if (!SetProperty(ref _destinationFolder, normalized))
            {
                return;
            }

            NotifyAllOutputStates();
        }
    }

    public string DefaultDestinationFolder => ResolveDefaultFolder(ActiveDefaults);

    public string DestinationDisplay => string.IsNullOrWhiteSpace(DestinationFolder)
        ? _localizationService.Get("Output_ChooseFolder", "Choose a folder")
        : DestinationFolder;

    public string FolderPickerTitle => _localizationService.Get("FolderPicker_OutputTitle", "Choose an output folder");

    public bool IsDestinationValid
    {
        get
        {
            if (string.IsNullOrWhiteSpace(DestinationFolder)
                || !Path.IsPathFullyQualified(DestinationFolder)
                || File.Exists(DestinationFolder))
            {
                return false;
            }

            var root = Path.GetPathRoot(DestinationFolder);
            return !string.IsNullOrEmpty(root) && Directory.Exists(root);
        }
    }

    public bool IsConfigured => IsDestinationValid;

    public bool IsUsingDefaultFolder => !string.IsNullOrWhiteSpace(DefaultDestinationFolder)
                                        && string.Equals(DestinationFolder, DefaultDestinationFolder, FolderComparison);

    public bool CanRestoreDefaultFolder =>
        !IsUsingDefaultFolder && !string.IsNullOrWhiteSpace(DefaultDestinationFolder);

    public string DestinationFolderHint
    {
        get
        {
            if (!IsDestinationValid)
            {
                return _localizationService.Get("Status_ChooseOutputFolder", "Choose a valid output folder");
            }

            var exists = Directory.Exists(DestinationFolder);
            if (IsUsingDefaultFolder)
            {
                return exists
                    ? _localizationService.Get("Output_DefaultFolderReady", "Default folder")
                    : _localizationService.Get("Output_DefaultFolderAutoCreate", "Default folder · Created on export");
            }

            return exists
                ? _localizationService.Get("Output_TemporaryFolderReady", "Temporary folder (this session)")
                : _localizationService.Get("Output_TemporaryFolderAutoCreate", "Temporary folder · Created on export");
        }
    }

    public bool AppendSuffix
    {
        get => _appendSuffix;
        set
        {
            if (!SetProperty(ref _appendSuffix, value))
            {
                return;
            }

            NotifyAllOutputStates();
        }
    }

    public string OutputSuffix
    {
        get => _outputSuffix;
        set
        {
            var normalized = value ?? string.Empty;
            if (!SetProperty(ref _outputSuffix, normalized))
            {
                return;
            }

            NotifyAllOutputStates();
        }
    }

    public string EffectiveFileNameSuffix => AppendSuffix ? OutputSuffix : string.Empty;

    public string SuffixError
    {
        get
        {
            if (!AppendSuffix)
            {
                return string.Empty;
            }

            return OutputPathPlanner.ValidateFileNameSuffix(OutputSuffix) switch
            {
                FileNameSuffixValidationError.TooLong => string.Format(
                    _localizationService.Culture,
                    _localizationService.Get("Output_SuffixTooLong", "Suffix must be at most {0} characters."),
                    OutputPathPlanner.MaxFileNameSuffixLength),
                FileNameSuffixValidationError.InvalidCharacters => _localizationService.Get(
                    "Output_SuffixInvalidChars",
                    "Cannot contain / \\ : * ? \" < > | or control characters."),
                _ => string.Empty,
            };
        }
    }

    public bool HasSuffixError => SuffixError.Length > 0;

    public bool CanResetSuffix => AppendSuffix
                                  && !string.Equals(OutputSuffix, OutputPathPlanner.DefaultFileNameSuffix,
                                      StringComparison.Ordinal);

    public bool SkipExportDialog
    {
        get => _skipExportDialog;
        set
        {
            if (!SetProperty(ref _skipExportDialog, value))
            {
                return;
            }

            if (_configurationService is null)
            {
                _fallbackDefaults = _fallbackDefaults with { SkipExportDialog = value };
                return;
            }

            try
            {
                _configurationService.SetSkipExportDialog(value);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                                  or SecurityException)
            {
                _skipExportDialog = _configurationService.Configuration.Export.SkipExportDialog;
                OnPropertyChanged();
                _reportConfigurationError?.Invoke(exception.GetBaseException().Message);
            }
        }
    }

    public bool MatchesSavedDefaults
    {
        get
        {
            var defaults = ActiveDefaults;
            return string.Equals(DestinationFolder, ResolveDefaultFolder(defaults), FolderComparison)
                   && FormatMode == defaults.DefaultFormatMode
                   && JpegQuality == Math.Clamp(defaults.DefaultJpegQuality, 0, 100)
                   && AppendSuffix == defaults.AppendSuffix
                   && string.Equals(OutputSuffix, defaults.OutputSuffix, StringComparison.Ordinal);
        }
    }

    public bool CanSaveAsDefault => !MatchesSavedDefaults && IsDestinationValid && !HasSuffixError;

    public string SaveAsDefaultLabel => MatchesSavedDefaults
        ? _localizationService.Get("Output_SavedAsDefault", "Saved as default")
        : _localizationService.Get("Output_SetAsDefault", "Set as default");

    public string ExportSummary
    {
        get
        {
            if (!IsConfigured)
            {
                return _localizationService.Get("Status_ChooseOutputFolder", "Choose a valid output folder");
            }

            return string.Format(
                _localizationService.Culture,
                _localizationService.Get("Output_ExportSummary", "{0} · {1}"),
                DestinationName,
                IsJpegQualityVisible ? $"{FormatBatchSummary} · {JpegQualityDisplay}" : FormatBatchSummary);
        }
    }

    public string ExportSummaryToolTip
    {
        get
        {
            if (!IsConfigured)
            {
                return _localizationService.Get("Status_ChooseOutputFolder", "Choose a valid output folder");
            }

            var details = new List<string>
            {
                $"{_localizationService.Get("Output_Folder", "Output folder")}: {DestinationFolder}",
                $"{_localizationService.Get("Output_Format", "File format")}: {FormatBatchSummary}",
            };
            if (IsJpegQualityVisible)
            {
                details.Add($"{_localizationService.Get("Output_JpegQuality", "JPEG quality")}: {JpegQualityDisplay}");
            }

            details.Add(FileNameExampleDisplay);
            details.Add(_localizationService.Get(
                "Output_NamingDescription",
                "Uses _01, _02… when a name already exists. Existing files are never overwritten."));
            return string.Join(Environment.NewLine, details);
        }
    }

    private string DestinationName
    {
        get
        {
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(DestinationFolder));
            return string.IsNullOrEmpty(name) ? DestinationFolder : name;
        }
    }

    public string FileNameExample
    {
        get
        {
            var extension = FormatMode switch
            {
                OutputFormatMode.Jpeg => ".jpg",
                OutputFormatMode.Png => ".png",
                OutputFormatMode.Auto when _selectedJpegCount > 0 && _selectedPngCount > 0 => ".{jpg|png}",
                OutputFormatMode.Auto when _selectedPngCount > 0 => ".png",
                _ => ".jpg",
            };
            var suffix = HasSuffixError ? string.Empty : EffectiveFileNameSuffix;
            return $"IMG_0001{suffix}{extension}";
        }
    }

    public string FileNameExampleDisplay => HasSuffixError
        ? _localizationService.Get("Output_InvalidSuffixPreview", "Invalid suffix")
        : string.Format(
            _localizationService.Culture,
            _localizationService.Get("Output_ExampleFormat", "Example: {0}"),
            FileNameExample);

    public OutputFormatMode FormatMode => _formatMode;

    public bool CanReset => !MatchesSavedDefaults;

    public RelayCommand ResetCommand
    {
        get;
    }

    public RelayCommand ResetJpegQualityCommand
    {
        get;
    }

    public RelayCommand RestoreDefaultFolderCommand
    {
        get;
    }

    public RelayCommand ResetSuffixCommand
    {
        get;
    }

    public RelayCommand SaveAsDefaultCommand
    {
        get;
    }

    public ObservableCollection<OutputFormatOptionViewModel> FormatOptions
    {
        get;
    }

    public string FormatDescription => FormatMode switch
    {
        OutputFormatMode.Auto => _localizationService.Get(
            "Output_AutoDescription",
            "Each image is exported in its imported JPEG or PNG format."),
        OutputFormatMode.Jpeg => _localizationService.Get(
            "Output_JpegDescription",
            "All selected images are exported as JPEG."),
        OutputFormatMode.Png => _localizationService.Get(
            "Output_PngDescription",
            "All selected images are exported as PNG."),
        _ => string.Empty,
    };

    public string HeaderSummary => IsConfigured
        ? FormatBatchSummary
        : _localizationService.Get("Inspector_NotConfigured", "Not configured");

    public string FormatStatusSummary => IsJpegQualityVisible
        ? $"{FormatBatchSummary} {JpegQuality}"
        : FormatBatchSummary;

    public bool IsJpegQualityVisible => FormatMode == OutputFormatMode.Jpeg
                                        || (FormatMode == OutputFormatMode.Auto && _selectedJpegCount > 0);

    public int JpegQuality
    {
        get => _jpegQuality;
        set
        {
            var normalized = Math.Clamp(value, 0, 100);
            if (!SetProperty(ref _jpegQuality, normalized))
            {
                return;
            }

            OnPropertyChanged(nameof(JpegQualityDisplay));
            OnPropertyChanged(nameof(FormatStatusSummary));
            NotifyDefaultsAndCommands();
            OnPropertyChanged(nameof(ExportSummary));
            OnPropertyChanged(nameof(ExportSummaryToolTip));
        }
    }

    public string JpegQualityDescription => _localizationService.Get(
        "Output_JpegQualityDescription",
        "Applies only to JPEG files. PNG remains lossless.");

    public string JpegQualityDisplay => $"{JpegQuality}%";

    public void RefreshLocalization()
    {
        foreach (var option in FormatOptions)
        {
            option.RefreshLocalization();
        }

        NotifyAllOutputStates();
        OnPropertyChanged(nameof(FormatDescription));
        OnPropertyChanged(nameof(JpegQualityDescription));
    }

    public void SyncFromConfiguration()
    {
        if (_configurationService is null)
        {
            return;
        }

        var skip = _configurationService.Configuration.Export.SkipExportDialog;
        if (_skipExportDialog != skip)
        {
            _skipExportDialog = skip;
            OnPropertyChanged(nameof(SkipExportDialog));
        }

        NotifyDefaultsAndCommands();
        OnPropertyChanged(nameof(DefaultDestinationFolder));
        OnPropertyChanged(nameof(IsUsingDefaultFolder));
        OnPropertyChanged(nameof(CanRestoreDefaultFolder));
        OnPropertyChanged(nameof(DestinationFolderHint));
        RestoreDefaultFolderCommand.NotifyCanExecuteChanged();
    }

    public void UpdateSelection(int selectedCount, int selectedJpegCount, int selectedPngCount)
    {
        if (_selectedCount == selectedCount
            && _selectedJpegCount == selectedJpegCount
            && _selectedPngCount == selectedPngCount)
        {
            return;
        }

        _selectedCount     = selectedCount;
        _selectedJpegCount = selectedJpegCount;
        _selectedPngCount  = selectedPngCount;
        NotifyComputedProperties();
    }

    private ExportConfiguration ActiveDefaults => _configurationService?.Configuration.Export ?? _fallbackDefaults;

    private static StringComparison FolderComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private string ResolveDefaultFolder(ExportConfiguration export)
    {
        if (!string.IsNullOrWhiteSpace(export.DefaultOutputFolder))
        {
            return NormalizeFolder(export.DefaultOutputFolder);
        }

        return _systemDefaultFolder;
    }

    private static string NormalizeFolder(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        try
        {
            return Path.GetFullPath(value.Trim());
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                              or PathTooLongException)
        {
            return value.Trim();
        }
    }

    private string FormatBatchSummary
    {
        get
        {
            if (FormatMode == OutputFormatMode.Jpeg)
            {
                return "JPEG";
            }

            if (FormatMode == OutputFormatMode.Png)
            {
                return "PNG";
            }

            if (_selectedJpegCount > 0 && _selectedPngCount > 0)
            {
                return string.Format(
                    _localizationService.Culture,
                    _localizationService.Get("Output_AutoMixedSummary", "Auto · {0} JPEG / {1} PNG"),
                    _selectedJpegCount,
                    _selectedPngCount);
            }

            if (_selectedJpegCount > 0)
            {
                return string.Format(
                    _localizationService.Culture,
                    _localizationService.Get("Output_AutoJpegSummary", "Auto · {0} JPEG"),
                    _selectedJpegCount);
            }

            if (_selectedPngCount > 0)
            {
                return string.Format(
                    _localizationService.Culture,
                    _localizationService.Get("Output_AutoPngSummary", "Auto · {0} PNG"),
                    _selectedPngCount);
            }

            return _localizationService.Get("Output_FormatAuto", "Auto");
        }
    }

    private void NotifyAllOutputStates()
    {
        NotifyComputedProperties();
        NotifyDefaultsAndCommands();
    }

    private void NotifyComputedProperties()
    {
        OnPropertyChanged(nameof(DefaultDestinationFolder));
        OnPropertyChanged(nameof(DestinationDisplay));
        OnPropertyChanged(nameof(IsDestinationValid));
        OnPropertyChanged(nameof(IsConfigured));
        OnPropertyChanged(nameof(IsUsingDefaultFolder));
        OnPropertyChanged(nameof(CanRestoreDefaultFolder));
        OnPropertyChanged(nameof(DestinationFolderHint));
        OnPropertyChanged(nameof(EffectiveFileNameSuffix));
        OnPropertyChanged(nameof(SuffixError));
        OnPropertyChanged(nameof(HasSuffixError));
        OnPropertyChanged(nameof(CanResetSuffix));
        OnPropertyChanged(nameof(ExportSummary));
        OnPropertyChanged(nameof(ExportSummaryToolTip));
        OnPropertyChanged(nameof(FileNameExample));
        OnPropertyChanged(nameof(FileNameExampleDisplay));
        OnPropertyChanged(nameof(HeaderSummary));
        OnPropertyChanged(nameof(FormatStatusSummary));
        OnPropertyChanged(nameof(IsJpegQualityVisible));
        RestoreDefaultFolderCommand.NotifyCanExecuteChanged();
        ResetSuffixCommand.NotifyCanExecuteChanged();
    }

    private void NotifyDefaultsAndCommands()
    {
        OnPropertyChanged(nameof(MatchesSavedDefaults));
        OnPropertyChanged(nameof(CanSaveAsDefault));
        OnPropertyChanged(nameof(SaveAsDefaultLabel));
        OnPropertyChanged(nameof(CanReset));
        SaveAsDefaultCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
    }

    private void SelectFormat(OutputFormatMode formatMode)
    {
        if (_formatMode == formatMode)
        {
            return;
        }

        _formatMode = formatMode;
        foreach (var option in FormatOptions)
        {
            option.SetSelected(option.Value == formatMode);
        }

        OnPropertyChanged(nameof(FormatMode));
        OnPropertyChanged(nameof(FormatDescription));
        NotifyAllOutputStates();
    }

    private void RestoreDefaultFolder()
    {
        if (!CanRestoreDefaultFolder)
        {
            return;
        }

        DestinationFolder = DefaultDestinationFolder;
    }

    private void ResetSuffix()
    {
        OutputSuffix = OutputPathPlanner.DefaultFileNameSuffix;
    }

    private void SaveAsDefault()
    {
        if (!CanSaveAsDefault)
        {
            return;
        }

        if (_configurationService is null)
        {
            _fallbackDefaults = _fallbackDefaults with
            {
                DefaultOutputFolder = DestinationFolder,
                DefaultFormatMode = FormatMode,
                DefaultJpegQuality = JpegQuality,
                AppendSuffix = AppendSuffix,
                OutputSuffix = OutputSuffix,
            };
            NotifyAllOutputStates();
            return;
        }

        try
        {
            _configurationService.SetExportDefaults(
                DestinationFolder,
                FormatMode,
                JpegQuality,
                AppendSuffix,
                OutputSuffix);
            NotifyAllOutputStates();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            _reportConfigurationError?.Invoke(exception.GetBaseException().Message);
        }
    }

    private void Reset()
    {
        var defaults = ActiveDefaults;
        DestinationFolder = ResolveDefaultFolder(defaults);
        SelectFormat(defaults.DefaultFormatMode);
        JpegQuality  = defaults.DefaultJpegQuality;
        AppendSuffix = defaults.AppendSuffix;
        OutputSuffix = defaults.OutputSuffix;
    }
}
