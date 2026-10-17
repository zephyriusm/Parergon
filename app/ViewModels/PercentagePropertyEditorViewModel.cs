using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels;

/// <summary>
/// Interaction state for one capability-driven percentage slider. Avalonia's
/// double value is converted to the domain decimal only at command creation;
/// no percentage interpretation leaks into the reducer or renderer.
/// </summary>
public sealed class PercentagePropertyEditorViewModel : ViewModelBase, IDisposable {
    public static readonly TimeSpan CommitDebounce = TimeSpan.FromMilliseconds(75);

    private readonly Action<PropertyEditCommand> _submit;
    private readonly ILocalizationService _localizationService;
    private readonly DispatcherTimer _debounceTimer;
    private WatermarkPropertyKey _propertyKey = new InfoBarSizeKey();
    private string _label = string.Empty;
    private double _value;
    private double _minimum;
    private double _maximum;
    private double _step;
    private string _displayValue = string.Empty;
    private string? _error;
    private bool _isEditable;
    private bool _isConfiguring;
    private decimal _committedPercent;
    private WatermarkPropertyTarget? _target;

    public PercentagePropertyEditorViewModel(
        Action<PropertyEditCommand> submit,
        ILocalizationService? localizationService = null) {
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _localizationService = localizationService ?? LocalizationService.English;
        _debounceTimer = new DispatcherTimer {
            Interval = CommitDebounce,
        };
        _debounceTimer.Tick += OnDebounceTimerTick;
        ResetCommand = new RelayCommand(ResetToDefault, () => IsEditable
            && PropertyKey is InfoBarSizeKey or SidebarWidthKey or BackgroundBlurKey or BackgroundShadowKey or LogoSizeKey);
    }

    public RelayCommand ResetCommand { get; }

    public WatermarkPropertyKey PropertyKey {
        get => _propertyKey;
        private set => SetProperty(ref _propertyKey, value);
    }

    public string Label {
        get => _label;
        private set => SetProperty(ref _label, value);
    }

    public double Value {
        get => _value;
        set {
            if (!SetProperty(ref _value, value)) {
                return;
            }

            var percent = ToDecimal(value);
            DisplayValue = FormatValue(percent);
            if (!_isConfiguring && IsEditable) {
                _debounceTimer.Stop();
                _debounceTimer.Start();
            }
        }
    }

    public double Minimum {
        get => _minimum;
        private set => SetProperty(ref _minimum, value);
    }

    public double Maximum {
        get => _maximum;
        private set => SetProperty(ref _maximum, value);
    }

    public double Step {
        get => _step;
        private set => SetProperty(ref _step, value);
    }

    public string DisplayValue {
        get => _displayValue;
        private set => SetProperty(ref _displayValue, value);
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
        decimal currentPercent,
        WatermarkPropertyTarget? target = null) {
        ArgumentNullException.ThrowIfNull(capability);

        var minimum = capability.Minimum
            ?? throw new ArgumentException("Percentage capability minimum is required.", nameof(capability));
        var maximum = capability.Maximum
            ?? throw new ArgumentException("Percentage capability maximum is required.", nameof(capability));
        var step = capability.Step
            ?? throw new ArgumentException("Percentage capability step is required.", nameof(capability));

        _debounceTimer.Stop();
        _isConfiguring = true;
        try {
            PropertyKey = capability.PropertyKey;
            _target = target;
            Label = GetLabel(capability.PropertyKey);
            Minimum = (double)minimum;
            Maximum = (double)maximum;
            Step = (double)step;
            IsEditable = capability.Mode == CapabilityMode.Editable;
            _committedPercent = currentPercent;
            Value = (double)currentPercent;
            DisplayValue = FormatValue(currentPercent);
            Error = null;
        }
        finally {
            _isConfiguring = false;
        }
        ResetCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Commits the current thumb value immediately. Pointer release and focus
    /// loss use this path to bypass a pending trailing debounce.
    /// </summary>
    public void CommitNow() {
        _debounceTimer.Stop();
        if (_isConfiguring || !IsEditable) {
            return;
        }

        var currentPercent = ToDecimal(Value);
        if (currentPercent == _committedPercent) {
            return;
        }

        _committedPercent = currentPercent;
        _submit(new PropertyEditCommand(
            PropertyKey,
            CreatePropertyValue(currentPercent),
            _target));
    }

    private void ResetToDefault() {
        if (!ResetCommand.CanExecute(null)) {
            return;
        }
        _debounceTimer.Stop();
        // Discard uncommitted pointer input before the synchronous edit result
        // reconfigures this editor. A later release cannot submit that draft.
        _isConfiguring = true;
        try {
            Value = (double)_committedPercent;
        }
        finally {
            _isConfiguring = false;
        }
        _submit(new PropertyEditCommand(PropertyKey, new SliderDefaultValue(), _target));
    }

    public void SetError(string error) {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Error = error;
    }

    public void RefreshLocalization() {
        Label = GetLabel(PropertyKey);
        Error = null;
    }

    public void Dispose() {
        _debounceTimer.Stop();
        _debounceTimer.Tick -= OnDebounceTimerTick;
    }

    private void OnDebounceTimerTick(object? sender, EventArgs e) {
        CommitNow();
    }

    private string GetLabel(WatermarkPropertyKey propertyKey) {
        return propertyKey switch {
            InfoBarSizeKey => _localizationService.Get("Property_InfoBarSize", "InfoBar Size"),
            SidebarWidthKey => _localizationService.Get("Property_SidebarSize", "Sidebar Size"),
            LogoSizeKey => _localizationService.Get("Property_LogoSize", "Logo Size"),
            BackgroundBlurKey => _localizationService.Get("Property_Blur", "Blur"),
            BackgroundShadowKey => _localizationService.Get("Property_Shadow", "Shadow"),
            TypographyFontSizeKey => _localizationService.Get("Property_Size", "Size"),
            _ => propertyKey.CanonicalName,
        };
    }

    private static decimal ToDecimal(double value) {
        if (!double.IsFinite(value)) {
            return 0m;
        }

        return decimal.Parse(
            value.ToString("R", CultureInfo.InvariantCulture),
            NumberStyles.Float,
            CultureInfo.InvariantCulture);
    }

    private WatermarkPropertyValue CreatePropertyValue(decimal percent) {
        return IsIntensityProperty(PropertyKey)
            ? new NormalizedIntensityValue(NormalizedIntensity.FromPercent(percent))
            : PropertyKey is TypographyFontSizeKey
                ? new FontSizePtValue(percent)
            : new PercentageValue(percent);
    }

    private static bool IsIntensityProperty(WatermarkPropertyKey propertyKey) {
        return propertyKey is BackgroundBlurKey or BackgroundShadowKey;
    }

    private string FormatValue(decimal percent) {
        var value = percent.ToString("0.##", CultureInfo.InvariantCulture);
        return PropertyKey is TypographyFontSizeKey
            ? $"{value} pt"
            : PropertyKey is BackgroundShadowKey ? value : $"{value}%";
    }
}
