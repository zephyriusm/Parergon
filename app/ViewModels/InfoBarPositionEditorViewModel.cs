using System.Collections.ObjectModel;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Services.Localization;

namespace Watermark.App.ViewModels;

/// <summary>
/// Small capability-driven editor model for the first real Watermark
/// property. It owns only presentation state; the effective template remains
/// the source of truth for the current position.
/// </summary>
public sealed class InfoBarPositionEditorViewModel : ViewModelBase {
    private static readonly IReadOnlyList<CanvasSide> AllCanvasSides = [
        CanvasSide.Top,
        CanvasSide.Right,
        CanvasSide.Bottom,
        CanvasSide.Left,
    ];

    private readonly Action<CanvasSide> _submit;
    private readonly ILocalizationService _localizationService;
    private CanvasSide _currentValue = CanvasSide.Bottom;
    private string _currentValueLabel = CanvasSide.Bottom.ToString();
    private string? _error;
    private bool _isEditable;
    private bool _isVisible;
    private bool _isConfiguring;
    private InfoBarPositionOptionViewModel? _selectedOption;

    public InfoBarPositionEditorViewModel(
        Action<CanvasSide> submit,
        ILocalizationService? localizationService = null) {
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _localizationService = localizationService ?? LocalizationService.English;
        _currentValueLabel = LocalizedDisplayNames.CanvasSide(_localizationService, _currentValue);
    }

    public ObservableCollection<InfoBarPositionOptionViewModel> Options { get; } = [];

    public InfoBarPositionOptionViewModel? SelectedOption {
        get => _selectedOption;
        set {
            if (!SetProperty(ref _selectedOption, value)
                || _isConfiguring
                || !IsEditable
                || value is null
                || !Options.Contains(value)
                || !value.IsEnabled
                || value.Value == CurrentValue) {
                return;
            }

            Submit(value.Value);
        }
    }

    public bool IsVisible {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    public bool IsEditable {
        get => _isEditable;
        private set => SetProperty(ref _isEditable, value);
    }

    public CanvasSide CurrentValue {
        get => _currentValue;
        private set {
            if (SetProperty(ref _currentValue, value)) {
                CurrentValueLabel = LocalizedDisplayNames.CanvasSide(_localizationService, value);
            }
        }
    }

    public string CurrentValueLabel {
        get => _currentValueLabel;
        private set => SetProperty(ref _currentValueLabel, value);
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
        EffectiveTemplate? effectiveTemplate,
        ResolvedCapabilitySet capabilities) {
        ArgumentNullException.ThrowIfNull(capabilities);

        var capability = capabilities.FirstOrDefault(
            item => item.PropertyKey is InfoBarPositionKey);
        var target = capability?.Target;
        if (effectiveTemplate is null
            || capability is null
            || capability.Mode == CapabilityMode.Hidden
            || target?.Kind != CapabilityTargetKind.InfoBarPlacement
            || string.IsNullOrWhiteSpace(target.InfoBarId)
            || target.Side is null) {
            Hide();
            return;
        }

        var currentSide = FindCurrentSide(effectiveTemplate, target.InfoBarId);
        if (currentSide is null) {
            Hide();
            return;
        }

        var allowedValues = capability.AllowedValues ?? AllCanvasSides;
        if (allowedValues.Count == 0 || !allowedValues.Contains(currentSide.Value)) {
            Hide();
            return;
        }

        IsVisible = true;
        IsEditable = capability.Mode == CapabilityMode.Editable;
        CurrentValue = currentSide.Value;
        Error = null;

        _isConfiguring = true;
        try {
            if (!Options.Select(option => option.Value).SequenceEqual(allowedValues)
                || Options.Any(option => option.IsEnabled != IsEditable)) {
                Options.Clear();
                foreach (var value in allowedValues) {
                    Options.Add(new InfoBarPositionOptionViewModel(
                        value,
                        value == CurrentValue,
                        IsEditable,
                        Submit,
                        _localizationService));
                }
            } else {
                foreach (var option in Options) {
                    option.SetSelected(option.Value == CurrentValue);
                }
            }

            SelectedOption = Options.First(option => option.Value == CurrentValue);
        }
        finally {
            _isConfiguring = false;
        }
    }

    public void Submit(CanvasSide newValue) {
        if (!IsEditable
            || !Options.Any(option => option.Value == newValue && option.IsEnabled)) {
            return;
        }

        _submit(newValue);
    }

    public void SetError(string error) {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Error = error;
        _isConfiguring = true;
        try {
            SelectedOption = Options.FirstOrDefault(option => option.Value == CurrentValue);
        }
        finally {
            _isConfiguring = false;
        }
    }

    public void ClearError() {
        Error = null;
    }

    public void RefreshLocalization() {
        CurrentValueLabel = LocalizedDisplayNames.CanvasSide(_localizationService, CurrentValue);
        Error = null;
        foreach (var option in Options) {
            option.RefreshLocalization();
        }
    }

    private void Hide() {
        IsVisible = false;
        IsEditable = false;
        _isConfiguring = true;
        try {
            Options.Clear();
            SelectedOption = null;
        }
        finally {
            _isConfiguring = false;
        }
        ClearError();
    }

    private static CanvasSide? FindCurrentSide(
        EffectiveTemplate effectiveTemplate,
        string infoBarId) {
        foreach (var side in AllCanvasSides) {
            var effectiveSide = effectiveTemplate.Frame.GetSide(side);
            if (effectiveSide.Type == FrameSideType.InfoBar
                && string.Equals(effectiveSide.InfoBarId, infoBarId, StringComparison.Ordinal)) {
                return side;
            }
        }

        return null;
    }
}
