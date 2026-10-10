using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels;

/// <summary>
/// Inspector state for one typography font size. The editor accepts text for
/// accessibility and precise input, but every submitted value is checked
/// against the capability's point range and step.
/// </summary>
public sealed class FontSizeEditorViewModel : ViewModelBase, IDisposable {
    private readonly Action<PropertyEditCommand> _submit;
    private readonly ILocalizationService _localizationService;
    private bool _isConfiguring;
    private bool _isEditable;
    private decimal _minimum;
    private decimal _maximum;
    private decimal _step;
    private decimal _committedValue;
    private bool _isMixed;
    private IReadOnlyList<decimal>? _allowedValues;
    private string _text = string.Empty;
    private FontSizeOptionViewModel? _selectedOption;
    private WatermarkPropertyTarget? _target;
    private string? _error;
    private string? _localErrorKey;
    private object?[] _localErrorArguments = [];

    public FontSizeEditorViewModel(
        Action<PropertyEditCommand> submit,
        ILocalizationService? localizationService = null) {
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _localizationService = localizationService ?? LocalizationService.English;
        CommitCommand = new RelayCommand(Commit);
    }

    public ObservableCollection<FontSizeOptionViewModel> Options { get; } = [];

    public RelayCommand CommitCommand { get; }

    public bool IsMixed {
        get => _isMixed;
        private set => SetProperty(ref _isMixed, value);
    }

    public string MixedLabel => _localizationService.Get("Inspector_Mixed", "Mixed");

    public FontSizeOptionViewModel? SelectedOption {
        get => _selectedOption;
        set {
            if (!SetProperty(ref _selectedOption, value)
                || value is null
                || _isConfiguring
                || !IsEditable) {
                return;
            }

            Text = Format(value.Value);
            Commit();
        }
    }

    public string Text {
        get => _text;
        set {
            if (!SetProperty(ref _text, value)) {
                return;
            }

            if (!_isConfiguring) {
                _localErrorKey = null;
                _localErrorArguments = [];
                Error = null;
            }
        }
    }

    public decimal Minimum {
        get => _minimum;
        private set => SetProperty(ref _minimum, value);
    }

    public decimal Maximum {
        get => _maximum;
        private set => SetProperty(ref _maximum, value);
    }

    public decimal Step {
        get => _step;
        private set => SetProperty(ref _step, value);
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
        ResolvedCapability capability,
        decimal currentValue,
        WatermarkPropertyTarget target,
        bool isMixed = false,
        IReadOnlyList<decimal>? allowedValues = null) {
        ArgumentNullException.ThrowIfNull(capability);
        ArgumentNullException.ThrowIfNull(target);

        Minimum = capability.Minimum ?? 6m;
        Maximum = capability.Maximum ?? 72m;
        Step = capability.Step ?? 1m;
        if (Minimum >= Maximum || Step <= 0m) {
            throw new ArgumentException(
                "Typography font size capability must contain a valid point range.",
                nameof(capability));
        }

        _target = target;
        _allowedValues = allowedValues;
        IsEditable = capability.Mode == CapabilityMode.Editable
            && (capability.Editable ?? true);
        Options.Clear();
        _isConfiguring = true;
        try {
            foreach (var value in allowedValues ?? EnumerateValues().ToArray()) {
                Options.Add(new FontSizeOptionViewModel(value));
            }

            if (!isMixed && !Options.Any(option => option.Value == currentValue)) {
                Options.Add(new FontSizeOptionViewModel(currentValue));
                var sorted = Options.OrderBy(option => option.Value).ToArray();
                Options.Clear();
                foreach (var option in sorted) {
                    Options.Add(option);
                }
            }

            _committedValue = currentValue;
            IsMixed = isMixed;
            Text = isMixed ? MixedLabel : Format(currentValue);
            _selectedOption = isMixed ? null : Options.FirstOrDefault(option => option.Value == currentValue);
            OnPropertyChanged(nameof(SelectedOption));
            _localErrorKey = null;
            _localErrorArguments = [];
            Error = null;
        }
        finally {
            _isConfiguring = false;
        }
    }

    public void Commit() {
        if (_isConfiguring || !IsEditable || _target is null) {
            return;
        }

        var input = Text.Trim();
        if (IsMixed && string.Equals(input, MixedLabel, StringComparison.Ordinal)) {
            return;
        }
        if (input.EndsWith("pt", StringComparison.OrdinalIgnoreCase)) {
            input = input[..^2].TrimEnd();
        }

        if (!decimal.TryParse(
                input,
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out var value)) {
            SetLocalError("FontSize_InvalidNumber");
            return;
        }

        if (value < Minimum || value > Maximum) {
            SetLocalError("FontSize_OutOfRange", FormatNumber(Minimum), FormatNumber(Maximum));
            return;
        }

        if ((value - Minimum) % Step != 0m) {
            SetLocalError("FontSize_InvalidStep", FormatNumber(Step), FormatNumber(Minimum));
            return;
        }

        if (_allowedValues is not null && !_allowedValues.Contains(value)) {
            SetLocalError("FontSize_InvalidStep", FormatNumber(Step), FormatNumber(Minimum));
            return;
        }

        if (!IsMixed && value == _committedValue) {
            return;
        }

        _committedValue = value;
        IsMixed = false;
        _submit(new PropertyEditCommand(
            new TypographyFontSizeKey(),
            new FontSizePtValue(value),
            _target));
    }

    public void SetError(string error) {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        _localErrorKey = null;
        _localErrorArguments = [];
        Error = error;
    }

    public void RefreshLocalization() {
        if (IsMixed) {
            Text = MixedLabel;
        }
        OnPropertyChanged(nameof(MixedLabel));
        if (_localErrorKey is not null) {
            Error = _localizationService.Format(_localErrorKey, _localErrorArguments);
        } else {
            Error = null;
        }
    }

    public void Dispose() {
        Options.Clear();
    }

    private IEnumerable<decimal> EnumerateValues() {
        for (var value = Minimum; value <= Maximum; value += Step) {
            yield return value;
        }
    }

    private static string Format(decimal value) {
        return $"{value.ToString("0.##", CultureInfo.InvariantCulture)} pt";
    }

    private static string FormatNumber(decimal value) {
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private void SetLocalError(string key, params object?[] arguments) {
        _localErrorKey = key;
        _localErrorArguments = arguments;
        Error = _localizationService.Format(key, arguments);
    }
}

public sealed class FontSizeOptionViewModel {
    public FontSizeOptionViewModel(decimal value) {
        Value = value;
        DisplayName = $"{value.ToString("0.##", CultureInfo.InvariantCulture)} pt";
    }

    public decimal Value { get; }

    public string DisplayName { get; }

    public override string ToString() {
        return DisplayName;
    }
}
