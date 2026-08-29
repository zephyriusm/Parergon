using System.Collections.ObjectModel;
using Watermark.App.Models.Exporting;
using Watermark.App.Services.Localization;

namespace Watermark.App.ViewModels;

public sealed class OutputEditorViewModel : ViewModelBase {
    private readonly ILocalizationService _localizationService;
    private string _destinationFolder = string.Empty;
    private OutputFormatMode _formatMode = OutputFormatMode.Auto;
    private int _jpegQuality = 95;
    private int _selectedCount;
    private int _selectedJpegCount;
    private int _selectedPngCount;

    public OutputEditorViewModel(ILocalizationService localizationService) {
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        FormatOptions = new ObservableCollection<OutputFormatOptionViewModel>([
            new(OutputFormatMode.Auto, true, SelectFormat, _localizationService),
            new(OutputFormatMode.Jpeg, false, SelectFormat, _localizationService),
            new(OutputFormatMode.Png, false, SelectFormat, _localizationService),
        ]);
    }

    public string DestinationFolder {
        get => _destinationFolder;
        set {
            var normalized = string.IsNullOrWhiteSpace(value)
                ? string.Empty
                : Path.GetFullPath(value.Trim());
            if (!SetProperty(ref _destinationFolder, normalized)) {
                return;
            }

            NotifyComputedProperties();
        }
    }

    public string DestinationDisplay => string.IsNullOrWhiteSpace(DestinationFolder)
        ? _localizationService.Get("Output_ChooseFolder", "Choose a folder")
        : DestinationFolder;

    public string ExportSummary {
        get {
            if (!IsConfigured) {
                return _localizationService.Get("Status_ChooseOutputFolder", "Choose an output folder");
            }
            if (_selectedCount == 0) {
                return _localizationService.Get("Status_NoImagesSelected", "No images selected");
            }

            return string.Format(
                _localizationService.Culture,
                _localizationService.Get("Status_ExportReady", "{0} selected · {1}"),
                _selectedCount,
                FormatBatchSummary);
        }
    }

    public string FileNameExample {
        get {
            var extension = FormatMode switch {
                OutputFormatMode.Jpeg => ".jpg",
                OutputFormatMode.Png => ".png",
                OutputFormatMode.Auto when _selectedJpegCount > 0 && _selectedPngCount > 0 => ".{jpg|png}",
                OutputFormatMode.Auto when _selectedPngCount > 0 => ".png",
                _ => ".jpg",
            };
            return $"IMG_0001_watermarked{extension}";
        }
    }

    public OutputFormatMode FormatMode => _formatMode;

    public ObservableCollection<OutputFormatOptionViewModel> FormatOptions { get; }

    public string FormatDescription => FormatMode switch {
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

    public bool IsConfigured => !string.IsNullOrWhiteSpace(DestinationFolder)
        && Directory.Exists(DestinationFolder);

    public bool IsJpegQualityVisible => FormatMode == OutputFormatMode.Jpeg
        || (FormatMode == OutputFormatMode.Auto && _selectedJpegCount > 0);

    public int JpegQuality {
        get => _jpegQuality;
        set {
            var normalized = Math.Clamp(value, 0, 100);
            if (!SetProperty(ref _jpegQuality, normalized)) {
                return;
            }

            OnPropertyChanged(nameof(JpegQualityDisplay));
        }
    }

    public string JpegQualityDescription => _localizationService.Get(
        "Output_JpegQualityDescription",
        "Applies only to JPEG files. PNG remains lossless.");

    public string JpegQualityDisplay => $"{JpegQuality}%";

    public void RefreshLocalization() {
        foreach (var option in FormatOptions) {
            option.RefreshLocalization();
        }
        NotifyComputedProperties();
        OnPropertyChanged(nameof(FormatDescription));
        OnPropertyChanged(nameof(JpegQualityDescription));
    }

    public void UpdateSelection(int selectedCount, int selectedJpegCount, int selectedPngCount) {
        if (_selectedCount == selectedCount
            && _selectedJpegCount == selectedJpegCount
            && _selectedPngCount == selectedPngCount) {
            return;
        }

        _selectedCount = selectedCount;
        _selectedJpegCount = selectedJpegCount;
        _selectedPngCount = selectedPngCount;
        NotifyComputedProperties();
    }

    private string FormatBatchSummary {
        get {
            if (FormatMode == OutputFormatMode.Jpeg) {
                return "JPEG";
            }
            if (FormatMode == OutputFormatMode.Png) {
                return "PNG";
            }
            if (_selectedJpegCount > 0 && _selectedPngCount > 0) {
                return string.Format(
                    _localizationService.Culture,
                    _localizationService.Get("Output_AutoMixedSummary", "Auto · {0} JPEG / {1} PNG"),
                    _selectedJpegCount,
                    _selectedPngCount);
            }
            if (_selectedJpegCount > 0) {
                return string.Format(
                    _localizationService.Culture,
                    _localizationService.Get("Output_AutoJpegSummary", "Auto · {0} JPEG"),
                    _selectedJpegCount);
            }
            if (_selectedPngCount > 0) {
                return string.Format(
                    _localizationService.Culture,
                    _localizationService.Get("Output_AutoPngSummary", "Auto · {0} PNG"),
                    _selectedPngCount);
            }

            return _localizationService.Get("Output_FormatAuto", "Auto");
        }
    }

    private void NotifyComputedProperties() {
        OnPropertyChanged(nameof(DestinationDisplay));
        OnPropertyChanged(nameof(ExportSummary));
        OnPropertyChanged(nameof(FileNameExample));
        OnPropertyChanged(nameof(HeaderSummary));
        OnPropertyChanged(nameof(IsConfigured));
        OnPropertyChanged(nameof(IsJpegQualityVisible));
    }

    private void SelectFormat(OutputFormatMode formatMode) {
        if (_formatMode == formatMode) {
            return;
        }

        _formatMode = formatMode;
        foreach (var option in FormatOptions) {
            option.SetSelected(option.Value == formatMode);
        }
        OnPropertyChanged(nameof(FormatMode));
        OnPropertyChanged(nameof(FormatDescription));
        NotifyComputedProperties();
    }
}
