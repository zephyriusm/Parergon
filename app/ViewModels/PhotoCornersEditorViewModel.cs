using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Models.WatermarkEditing;
using Watermark.App.Services.Localization;

namespace Watermark.App.ViewModels;

public sealed partial class PhotoCornersEditorViewModel : ViewModelBase {
    private readonly Action<PropertyEditCommand> _submit;
    private readonly ILocalizationService _localizationService;
    private WatermarkTemplate? _configuredTemplate;
    private PhotoCornersSettings _committed = new(false, PhotoCornersSettings.DefaultRadiusLogical);
    private bool _isConfiguring;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private string _text = Format(PhotoCornersSettings.DefaultRadiusLogical);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditRadius))]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private bool _isEnabled;

    [ObservableProperty]
    private bool _isVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditRadius))]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private bool _isEditable;

    [ObservableProperty]
    private string _label = string.Empty;

    public PhotoCornersEditorViewModel(
        Action<PropertyEditCommand> submit,
        ILocalizationService? localizationService = null) {
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _localizationService = localizationService ?? LocalizationService.English;
        RefreshLocalization();
    }

    public bool CanEditRadius => IsEditable && IsEnabled;

    public bool IsDirty => IsEditable
        && (Text != Format(_committed.RadiusLogical) || IsEnabled != _committed.Enabled);

    public void Configure(EffectiveTemplate? effectiveTemplate, bool discardInput = false) {
        var settings = effectiveTemplate?.PhotoCorners
            ?? new PhotoCornersSettings(false, PhotoCornersSettings.DefaultRadiusLogical);
        // Unrelated Inspector edits must not discard an unfinished text input.
        if (!discardInput && effectiveTemplate is not null
            && ReferenceEquals(_configuredTemplate, effectiveTemplate.Definition)
            && _committed == settings) {
            return;
        }

        _isConfiguring = true;
        try {
            _configuredTemplate = effectiveTemplate?.Definition;
            _committed = settings;
            IsVisible = effectiveTemplate is not null;
            IsEditable = IsVisible;
            IsEnabled = settings.Enabled;
            Text = Format(settings.RadiusLogical);
        } finally {
            _isConfiguring = false;
        }
        OnPropertyChanged(nameof(IsDirty));
    }

    [RelayCommand]
    public void Commit() {
        if (_isConfiguring || !IsEditable) {
            return;
        }

        if (Text == Format(_committed.RadiusLogical) && IsEnabled == _committed.Enabled) {
            return;
        }

        var radius = Normalize(Text, _committed.RadiusLogical);
        Text = Format(radius);
        var settings = new PhotoCornersSettings(IsEnabled, radius);
        if (settings == _committed) {
            return;
        }

        _committed = settings;
        OnPropertyChanged(nameof(IsDirty));
        _submit(new PropertyEditCommand(
            new PhotoCornersKey(),
            new PhotoCornersValue(settings.Enabled, settings.RadiusLogical)));
    }

    public void RefreshLocalization() {
        Label = _localizationService.Get("Property_PhotoCorners", "Corner Size");
    }

    partial void OnIsEnabledChanged(bool value) {
        if (!_isConfiguring) {
            Commit();
        }
    }

    private static decimal Normalize(string text, decimal previousValue) {
        var input = text.Trim();
        var negative = input.StartsWith('-');
        if (negative || input.StartsWith('+')) {
            input = input[1..];
        }
        var separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        if (separator != ".") {
            input = input.Replace(separator, ".", StringComparison.Ordinal);
        }
        var parts = input.Split('.');
        if (parts.Length > 2
            || parts.All(string.IsNullOrEmpty)
            || parts.Any(part => !part.All(char.IsAsciiDigit))) {
            return previousValue;
        }

        if (negative) {
            return PhotoCornersSettings.MinimumRadiusLogical;
        }

        // Inspect decimal digits directly to avoid overflow and rounding a long
        // fraction to a binary floating-point value before reducing its precision.
        var whole = parts[0].TrimStart('0');
        var wholeValue = 0m;
        if (whole.Length != 0 && !decimal.TryParse(whole, NumberStyles.None,
            CultureInfo.InvariantCulture, out wholeValue)) {
            return PhotoCornersSettings.MaximumRadiusLogical;
        }
        if (wholeValue >= PhotoCornersSettings.MaximumRadiusLogical) {
            return PhotoCornersSettings.MaximumRadiusLogical;
        }
        var fraction = parts.Length == 2 ? parts[1] : string.Empty;
        if (fraction.Length > 0 && fraction[0] >= '5') {
            wholeValue++;
        }
        return Math.Clamp(wholeValue,
            PhotoCornersSettings.MinimumRadiusLogical,
            PhotoCornersSettings.MaximumRadiusLogical);
    }

    private static string Format(decimal value) => value.ToString("0", CultureInfo.InvariantCulture);
}
