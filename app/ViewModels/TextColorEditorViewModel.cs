using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels;

/// <summary>
/// Inspector state for one text target's opaque RGB color. The template
/// default is intentionally represented by a command, not by a sentinel
/// color value in RuntimeTemplateOverrides.
/// </summary>
public sealed class TextColorEditorViewModel : ViewModelBase, IDisposable {
    private readonly Action<PropertyEditCommand> _submit;
    private readonly ILocalizationService _localizationService;
    private WatermarkPropertyTarget? _target;
    private ArgbColor _currentColor;
    private ArgbColor _templateDefaultColor;
    private string _hexText = "#000000";
    private bool _isEditable;
    private bool _isPopupOpen;
    private bool _isAutomatic;
    private bool _isMixed;
    private bool _isTemplateDefaultMixed;
    private bool _isTemplateDefaultAutomatic;
    private string? _error;
    private bool _hasLocalValidationError;

    public TextColorEditorViewModel(
        Action<PropertyEditCommand> submit,
        ILocalizationService? localizationService = null) {
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _localizationService = localizationService ?? LocalizationService.English;
        TemplateDefaultCommand = new RelayCommand(RestoreTemplateDefault);
        ApplyHexCommand = new RelayCommand(ApplyHex);
        Presets = [];
        BuildPresets();
    }

    public ObservableCollection<TextColorPresetViewModel> Presets { get; }

    public RelayCommand TemplateDefaultCommand { get; }

    public RelayCommand ApplyHexCommand { get; }

    public ArgbColor CurrentColor {
        get => _currentColor;
        private set {
            if (SetProperty(ref _currentColor, value)) {
                OnPropertyChanged(nameof(CurrentHex));
            }
        }
    }

    public ArgbColor TemplateDefaultColor {
        get => _templateDefaultColor;
        private set {
            if (SetProperty(ref _templateDefaultColor, value)) {
                OnPropertyChanged(nameof(TemplateDefaultHex));
            }
        }
    }

    public string CurrentHex => ToRgb(CurrentColor);

    public string TemplateDefaultHex => ToRgb(TemplateDefaultColor);

    public bool IsAutomatic {
        get => _isAutomatic;
        private set {
            if (SetProperty(ref _isAutomatic, value)) {
                OnPropertyChanged(nameof(IsManual));
            }
        }
    }

    public bool IsManual => !IsAutomatic && !IsMixed;

    public bool IsMixed {
        get => _isMixed;
        private set {
            if (SetProperty(ref _isMixed, value)) {
                OnPropertyChanged(nameof(IsManual));
                OnPropertyChanged(nameof(DisplayLabel));
            }
        }
    }

    public string DisplayLabel => IsMixed
        ? _localizationService.Get("Inspector_Mixed", "Mixed")
        : IsAutomatic ? _localizationService.Get("Color_Automatic", "Auto") : CurrentHex;

    public bool IsTemplateDefaultAutomatic {
        get => _isTemplateDefaultAutomatic;
        private set {
            if (SetProperty(ref _isTemplateDefaultAutomatic, value)) {
                OnPropertyChanged(nameof(ShowDefaultSwatch));
                OnPropertyChanged(nameof(TemplateDefaultLabel));
            }
        }
    }

    public bool ShowDefaultSwatch => !IsTemplateDefaultAutomatic && !_isTemplateDefaultMixed;

    public string TemplateDefaultLabel => IsTemplateDefaultAutomatic && !_isTemplateDefaultMixed
        ? _localizationService.Get("Color_Automatic", "Auto")
        : _localizationService.Get("Inspector_TemplateDefault", "Template Default");

    public string HexText {
        get => _hexText;
        set {
            if (SetProperty(ref _hexText, value) && !string.IsNullOrWhiteSpace(value)) {
                _hasLocalValidationError = false;
                Error = null;
            }
        }
    }

    public bool IsEditable {
        get => _isEditable;
        private set => SetProperty(ref _isEditable, value);
    }

    public bool IsPopupOpen {
        get => _isPopupOpen;
        set => SetProperty(ref _isPopupOpen, value);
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
        ArgbColor currentColor,
        ArgbColor? templateDefaultColor,
        ResolvedCapability capability,
        WatermarkPropertyTarget target,
        bool isAutomatic = false,
        bool isTemplateDefaultAutomatic = false,
        bool isMixed = false,
        bool isTemplateDefaultMixed = false) {
        ArgumentNullException.ThrowIfNull(capability);
        ArgumentNullException.ThrowIfNull(target);

        _target = target;
        CurrentColor = currentColor;
        TemplateDefaultColor = templateDefaultColor ?? new ArgbColor(255, 0, 0, 0);
        IsAutomatic = isAutomatic;
        IsMixed = isMixed;
        _isTemplateDefaultMixed = isTemplateDefaultMixed;
        IsTemplateDefaultAutomatic = isTemplateDefaultAutomatic;
        OnPropertyChanged(nameof(ShowDefaultSwatch));
        OnPropertyChanged(nameof(TemplateDefaultLabel));
        OnPropertyChanged(nameof(DisplayLabel));
        HexText = isAutomatic || isMixed ? string.Empty : CurrentHex;
        IsEditable = capability.Mode == CapabilityMode.Editable
            && (capability.Editable ?? true);
        IsPopupOpen = false;
        _hasLocalValidationError = false;
        Error = null;
    }

    public void SetError(string error) {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        _hasLocalValidationError = false;
        Error = error;
    }

    public void RefreshLocalization() {
        OnPropertyChanged(nameof(DisplayLabel));
        OnPropertyChanged(nameof(TemplateDefaultLabel));
        BuildPresets();
        if (_hasLocalValidationError) {
            Error = _localizationService.Get(
                "Color_InvalidRgb",
                "Use an opaque RGB color in #RRGGBB format.");
        } else {
            Error = null;
        }
    }

    public void Dispose() {
        IsPopupOpen = false;
    }

    private void SelectPreset(ArgbColor color) {
        if (!IsEditable || _target is null) {
            return;
        }

        IsPopupOpen = false;
        _submit(new PropertyEditCommand(
            new TextColorKey(),
            new ColorValue(color),
            _target));
    }

    private void RestoreTemplateDefault() {
        if (!IsEditable || _target is null) {
            return;
        }

        IsPopupOpen = false;
        _submit(new PropertyEditCommand(
            new TextColorKey(),
            new ColorDefaultValue(),
            _target));
    }

    private void ApplyHex() {
        if (!IsEditable || _target is null) {
            return;
        }

        if (!TryParseRgb(HexText, out var color)) {
            _hasLocalValidationError = true;
            Error = _localizationService.Get(
                "Color_InvalidRgb",
                "Use an opaque RGB color in #RRGGBB format.");
            return;
        }

        IsPopupOpen = false;
        _submit(new PropertyEditCommand(
            new TextColorKey(),
            new ColorValue(color),
            _target));
    }

    private static bool TryParseRgb(string value, out ArgbColor color) {
        color = default;
        if (value is null || value.Length != 7 || value[0] != '#'
            || !byte.TryParse(value.AsSpan(1, 2), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var red)
            || !byte.TryParse(value.AsSpan(3, 2), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var green)
            || !byte.TryParse(value.AsSpan(5, 2), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var blue)) {
            return false;
        }

        color = new ArgbColor(255, red, green, blue);
        return true;
    }

    private static string ToRgb(ArgbColor color) {
        return $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}";
    }

    private void BuildPresets() {
        Presets.Clear();
        Presets.Add(new TextColorPresetViewModel(
            _localizationService.Get("Color_White", "White"),
            new ArgbColor(255, 255, 255, 255),
            SelectPreset));
        Presets.Add(new TextColorPresetViewModel(
            _localizationService.Get("Color_Black", "Black"),
            new ArgbColor(255, 0, 0, 0),
            SelectPreset));
        Presets.Add(new TextColorPresetViewModel(
            _localizationService.Get("Color_LightGray", "Light Gray"),
            new ArgbColor(255, 224, 224, 224),
            SelectPreset));
        Presets.Add(new TextColorPresetViewModel(
            _localizationService.Get("Color_Gray", "Gray"),
            new ArgbColor(255, 158, 158, 158),
            SelectPreset));
        Presets.Add(new TextColorPresetViewModel(
            _localizationService.Get("Color_DarkGray", "Dark Gray"),
            new ArgbColor(255, 66, 66, 66),
            SelectPreset));
    }
}

public sealed class TextColorPresetViewModel {
    private readonly Action<ArgbColor> _select;

    public TextColorPresetViewModel(
        string displayName,
        ArgbColor color,
        Action<ArgbColor> select) {
        DisplayName = displayName ?? throw new ArgumentNullException(nameof(displayName));
        Color = color;
        _select = select ?? throw new ArgumentNullException(nameof(select));
        SelectCommand = new RelayCommand(() => _select(Color));
    }

    public string DisplayName { get; }

    public ArgbColor Color { get; }

    public string Hex => $"#{Color.Red:X2}{Color.Green:X2}{Color.Blue:X2}";

    public RelayCommand SelectCommand { get; }
}
