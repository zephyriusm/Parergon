using System.Collections.ObjectModel;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Services.Localization;

namespace Watermark.App.ViewModels;

/// <summary>
/// Capability-driven nine-position editor for information placed over an image.
/// The effective template remains the source of truth after each submission.
/// </summary>
public sealed class OverlayPositionEditorViewModel : ViewModelBase {
    private static readonly IReadOnlyList<OverlayAnchor> AllOverlayAnchors = [
        OverlayAnchor.TopLeft,
        OverlayAnchor.TopCenter,
        OverlayAnchor.TopRight,
        OverlayAnchor.CenterLeft,
        OverlayAnchor.Center,
        OverlayAnchor.CenterRight,
        OverlayAnchor.BottomLeft,
        OverlayAnchor.BottomCenter,
        OverlayAnchor.BottomRight,
    ];

    private readonly Action<OverlayAnchor> _submit;
    private readonly ILocalizationService _localizationService;
    private OverlayAnchor _currentValue = OverlayAnchor.BottomRight;
    private string _currentValueLabel;
    private string? _error;
    private bool _isEditable;
    private bool _isVisible;
    private bool _isConfiguring;
    private OverlayPositionOptionViewModel? _selectedOption;

    public OverlayPositionEditorViewModel(
        Action<OverlayAnchor> submit,
        ILocalizationService? localizationService = null) {
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _localizationService = localizationService ?? LocalizationService.English;
        _currentValueLabel = LocalizedDisplayNames.OverlayAnchor(_localizationService, _currentValue);
    }

    public ObservableCollection<OverlayPositionOptionViewModel> Options { get; } = [];

    public OverlayPositionOptionViewModel? SelectedOption {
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

    public OverlayAnchor CurrentValue {
        get => _currentValue;
        private set {
            if (SetProperty(ref _currentValue, value)) {
                CurrentValueLabel = LocalizedDisplayNames.OverlayAnchor(_localizationService, value);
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

        var capability = capabilities.FirstOrDefault(item => item.PropertyKey is OverlayPositionKey);
        var target = capability?.Target;
        if (effectiveTemplate is null
            || capability is null
            || capability.Mode == CapabilityMode.Hidden
            || target?.Kind != CapabilityTargetKind.InfoBarPlacement
            || string.IsNullOrWhiteSpace(target?.OverlayId)) {
            Hide();
            return;
        }

        var overlay = effectiveTemplate.Overlays.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, target.OverlayId, StringComparison.Ordinal));
        var allowedValues = capability.AllowedOverlayAnchors ?? AllOverlayAnchors;
        if (overlay is null || allowedValues.Count == 0 || !allowedValues.Contains(overlay.Anchor)) {
            Hide();
            return;
        }

        IsVisible = true;
        IsEditable = capability.Mode == CapabilityMode.Editable;
        CurrentValue = overlay.Anchor;
        Error = null;

        _isConfiguring = true;
        try {
            if (!Options.Select(option => option.Value).SequenceEqual(allowedValues)
                || Options.Any(option => option.IsEnabled != IsEditable)) {
                Options.Clear();
                foreach (var value in allowedValues) {
                    Options.Add(new OverlayPositionOptionViewModel(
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

    public void Submit(OverlayAnchor newValue) {
        if (IsEditable && Options.Any(option => option.Value == newValue && option.IsEnabled)) {
            _submit(newValue);
        }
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
        CurrentValueLabel = LocalizedDisplayNames.OverlayAnchor(_localizationService, CurrentValue);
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
}
