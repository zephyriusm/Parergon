using Watermark.App.Models.Templates;
using Watermark.App.Services.Localization;

namespace Watermark.App.ViewModels;

/// <summary>
/// Inline editor for the optional connector between two Logo slots.
/// Empty text disables the connector; non-empty text is previewed immediately.
/// </summary>
public sealed class LogoConnectorEditorViewModel : ViewModelBase {
    private readonly Action<string> _submit;
    private readonly ILocalizationService _localizationService;
    private string _text = string.Empty;
    private string _defaultText = string.Empty;
    private string _customText = "×";
    private SeparatorOptionViewModel? _selectedSeparator;
    private string? _error;
    private bool _isVisible;
    private bool _isConfiguring;

    public LogoConnectorEditorViewModel(
        Action<string> submit,
        ILocalizationService? localizationService = null) {
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _localizationService = localizationService ?? LocalizationService.English;
        SeparatorOptions = SeparatorOptionViewModel.CreateOptions(
            _defaultText,
            _customText,
            _localizationService);
    }

    public IReadOnlyList<SeparatorOptionViewModel> SeparatorOptions { get; private set; }

    public SeparatorOptionViewModel? SelectedSeparator {
        get => _selectedSeparator;
        set {
            // ComboBox can briefly clear its selection while refreshing ItemsSource.
            if (value is null || !SeparatorOptions.Contains(value)
                || !SetProperty(ref _selectedSeparator, value)) {
                return;
            }

            OnPropertyChanged(nameof(IsCustomSeparatorVisible));
            if (!_isConfiguring && IsVisible) {
                Text = ResolveText(value);
            }
        }
    }

    public bool IsCustomSeparatorVisible => IsVisible && SelectedSeparator?.IsCustom == true;

    public string Text {
        get => _text;
        set {
            if (!SetProperty(ref _text, value ?? string.Empty) || _isConfiguring || !IsVisible) {
                return;
            }

            if (SelectedSeparator?.IsCustom == true) {
                _customText = _text;
                SelectedSeparator.SetCustomValue(_customText);
            }

            SynchronizeSelection();
            Error = null;
            _submit(_text);
        }
    }

    public bool IsVisible {
        get => _isVisible;
        private set {
            if (SetProperty(ref _isVisible, value)) {
                OnPropertyChanged(nameof(IsCustomSeparatorVisible));
            }
        }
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

    public void Configure(string text, bool isVisible, string defaultText = "") {
        _isConfiguring = true;
        try {
            IsVisible = isVisible;
            if (_defaultText != defaultText) {
                _defaultText = defaultText;
                RebuildOptions();
            }

            Text = text;
            SynchronizeSelection();
            Error = null;
        }
        finally {
            _isConfiguring = false;
        }
    }

    public void SetError(string error) {
        Error = error;
    }

    public void RefreshLocalization() {
        _isConfiguring = true;
        try {
            RebuildOptions();
        }
        finally {
            _isConfiguring = false;
        }
    }

    private string ResolveText(SeparatorOptionViewModel option) {
        return option.Override.Mode switch {
            SeparatorOverrideMode.Inherit => _defaultText,
            SeparatorOverrideMode.None => string.Empty,
            _ when option.IsCustom => _customText,
            _ => option.Override.Value ?? string.Empty,
        };
    }

    private void SynchronizeSelection() {
        if (SelectedSeparator is not null && ResolveText(SelectedSeparator) == Text) {
            return;
        }

        var option = SeparatorOptions.FirstOrDefault(candidate =>
            !candidate.IsCustom && ResolveText(candidate) == Text);
        if (option is null) {
            _customText = Text;
            option = SeparatorOptions.Single(candidate => candidate.IsCustom);
            option.SetCustomValue(_customText);
        }

        // Selection synchronization is presentation-only; it must not submit again.
        if (SetProperty(ref _selectedSeparator, option, nameof(SelectedSeparator))) {
            OnPropertyChanged(nameof(IsCustomSeparatorVisible));
        }
    }

    private void RebuildOptions() {
        var previous = SelectedSeparator;
        SeparatorOptions = SeparatorOptionViewModel.CreateOptions(
            _defaultText,
            _customText,
            _localizationService);
        OnPropertyChanged(nameof(SeparatorOptions));
        SelectedSeparator = previous?.IsCustom == true
            ? SeparatorOptions.Single(option => option.IsCustom)
            : SeparatorOptions.FirstOrDefault(option =>
                option.Override.Mode == previous?.Override.Mode
                && option.Override.Value == previous?.Override.Value);
        SynchronizeSelection();
    }
}
