using System.Collections.ObjectModel;
using Watermark.App.Models.Logos;
using Watermark.App.Services.Localization;

namespace Watermark.App.ViewModels;

/// <summary>
/// Presentation state for one stable Logo slot. Selection submits the typed
/// source through MainViewModel's common PropertyEditCommand pipeline.
/// </summary>
public sealed class LogoSlotEditorViewModel : ViewModelBase {
    private readonly Action<LogoSlot, LogoSource> _submit;
    private readonly ILocalizationService _localizationService;
    private IReadOnlyList<LogoResource> _resources = [];
    private LogoSource? _currentSource;
    private bool _allowAuto;
    private bool _allowNone;
    private LogoPickerOptionViewModel? _selectedOption;
    private string? _error;
    private bool _isConfiguring;
    private bool _isEditable;

    public LogoSlotEditorViewModel(
        LogoSlot slot,
        Action<LogoSlot, LogoSource> submit,
        ILocalizationService? localizationService = null) {
        if (!slot.IsSupported) {
            throw new ArgumentOutOfRangeException(nameof(slot), slot.Value, "Unsupported Logo slot.");
        }

        Slot = slot;
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _localizationService = localizationService ?? LocalizationService.English;
    }

    public LogoSlot Slot { get; }

    public string Label => _localizationService.Format("LogoSlot_Format", Slot.Value);

    public ObservableCollection<LogoPickerOptionViewModel> Options { get; } = [];

    public LogoPickerOptionViewModel? SelectedOption {
        get => _selectedOption;
        set {
            if (!SetProperty(ref _selectedOption, value)
                || _isConfiguring
                || !_isEditable
                || value is null
                || !value.IsAvailable) {
                return;
            }

            _currentSource = value.Source;
            _submit(Slot, value.Source);
        }
    }

    public bool IsEditable {
        get => _isEditable;
        private set => SetProperty(ref _isEditable, value);
    }

    public string? Error {
        get => _error;
        private set {
            if (SetProperty(ref _error, value)) {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    public void Configure(
        LogoSource currentSource,
        bool allowAuto,
        bool allowNone,
        bool isEditable,
        IEnumerable<LogoResource> resources) {
        ArgumentNullException.ThrowIfNull(currentSource);
        ArgumentNullException.ThrowIfNull(resources);

        _currentSource = currentSource;
        _allowAuto = allowAuto;
        _allowNone = allowNone;
        _resources = resources.ToArray();

        _isConfiguring = true;
        try {
            IsEditable = isEditable;
            Error = null;
            Options.Clear();

            if (allowAuto) {
                Options.Add(new LogoPickerOptionViewModel(
                    LogoSource.Auto,
                    _localizationService.Get("LogoSource_Auto", "Auto")));
            }

            if (allowNone) {
                Options.Add(new LogoPickerOptionViewModel(
                    LogoSource.None,
                    _localizationService.Get("LogoSource_None", "None")));
            }

            var registeredResources = _resources
                // Keep the legacy blank asset loadable, but do not offer it in the picker.
                .Where(static resource => resource.IsAvailable && resource.Id != "brand.empty")
                .OrderBy(static resource => resource.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static resource => resource.Id, StringComparer.Ordinal)
                .ToArray();
            foreach (var resource in registeredResources) {
                Options.Add(new LogoPickerOptionViewModel(
                    LogoSource.Registered(resource.Id),
                    resource.DisplayName));
            }

            EnsureCurrentRegisteredOption(currentSource, _resources);
            SelectedOption = Options.FirstOrDefault(option => option.Source == currentSource)
                ?? Options.FirstOrDefault();
        }
        finally {
            _isConfiguring = false;
        }
    }

    public void SetError(string error) {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Error = error;
    }

    public void RefreshLocalization() {
        OnPropertyChanged(nameof(Label));
        if (_currentSource is null) {
            return;
        }

        Configure(_currentSource, _allowAuto, _allowNone, IsEditable, _resources);
    }

    private void EnsureCurrentRegisteredOption(
        LogoSource currentSource,
        IEnumerable<LogoResource> resources) {
        if (Options.Any(option => option.Source == currentSource)) {
            return;
        }

        if (currentSource is AutoLogoSource) {
            Options.Insert(0, new LogoPickerOptionViewModel(
                currentSource,
                _localizationService.Get("LogoSource_AutoUnavailable", "Auto (Unavailable)"),
                false));
            return;
        }

        if (currentSource is NoneLogoSource) {
            Options.Insert(0, new LogoPickerOptionViewModel(
                currentSource,
                _localizationService.Get("LogoSource_NoneUnavailable", "None (Unavailable)"),
                false));
            return;
        }

        if (currentSource is not RegisteredLogoSource registered) {
            return;
        }

        var resource = resources.FirstOrDefault(item => string.Equals(
            item.Id,
            registered.AssetId,
            StringComparison.Ordinal));
        var displayName = resource is null
            ? _localizationService.Format("Common_UnavailableFormat", registered.AssetId)
            : _localizationService.Format("Common_UnavailableFormat", resource.DisplayName);
        Options.Add(new LogoPickerOptionViewModel(currentSource, displayName, false));
    }
}
