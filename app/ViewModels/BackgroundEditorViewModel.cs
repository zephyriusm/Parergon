using System.Collections.ObjectModel;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Models.WatermarkEditing;
using Watermark.App.Services.Localization;

namespace Watermark.App.ViewModels;

/// <summary>
/// Capability-driven Background editor. The visibility of Blur is derived
/// from the effective mode here, keeping rendering rules out of AXAML.
/// </summary>
public sealed class BackgroundEditorViewModel : ViewModelBase, IDisposable {
    private static readonly IReadOnlyList<BackgroundMode> AllModes = [
        BackgroundMode.White,
        BackgroundMode.Blurry,
        BackgroundMode.Black,
    ];

    private readonly Action<PropertyEditCommand> _submit;
    private readonly ILocalizationService _localizationService;
    private PercentagePropertyEditorViewModel? _blurEditor;
    private PercentagePropertyEditorViewModel? _shadowEditor;
    private bool _isVisible;
    private bool _isBlurVisible;
    private bool _isShadowVisible;
    private string? _error;

    public BackgroundEditorViewModel(
        Action<PropertyEditCommand> submit,
        ILocalizationService? localizationService = null) {
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _localizationService = localizationService ?? LocalizationService.English;
    }

    public ObservableCollection<BackgroundModeOptionViewModel> ModeOptions { get; } = [];

    public bool HasModeOptions => ModeOptions.Count > 0;

    public PercentagePropertyEditorViewModel? BlurEditor {
        get => _blurEditor;
        private set => SetProperty(ref _blurEditor, value);
    }

    public PercentagePropertyEditorViewModel? ShadowEditor {
        get => _shadowEditor;
        private set => SetProperty(ref _shadowEditor, value);
    }

    public bool IsVisible {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    public bool IsBlurVisible {
        get => _isBlurVisible;
        private set => SetProperty(ref _isBlurVisible, value);
    }

    public bool IsShadowVisible {
        get => _isShadowVisible;
        private set => SetProperty(ref _isShadowVisible, value);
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

        DisposeEditors();
        ModeOptions.Clear();
        OnPropertyChanged(nameof(HasModeOptions));
        IsVisible = false;
        IsBlurVisible = false;
        IsShadowVisible = false;
        Error = null;
        if (effectiveTemplate is null) {
            return;
        }

        var backgroundCapabilities = capabilities
            .Where(capability => capability.PropertyKey is
                BackgroundModeKey or BackgroundBlurKey or BackgroundShadowKey)
            .Where(static capability => capability.Mode != CapabilityMode.Hidden
                && capability.Target?.Kind == CapabilityTargetKind.Background)
            .ToArray();
        if (backgroundCapabilities.Length == 0) {
            return;
        }

        var modeCapability = backgroundCapabilities.FirstOrDefault(
            static capability => capability.PropertyKey is BackgroundModeKey);
        if (modeCapability is not null) {
            var modes = modeCapability.AllowedBackgroundModes ?? AllModes;
            foreach (var mode in modes) {
                ModeOptions.Add(new BackgroundModeOptionViewModel(
                    mode,
                    mode == effectiveTemplate.Background.Mode,
                    modeCapability.Mode == CapabilityMode.Editable,
                    SubmitMode,
                    _localizationService));
            }
            OnPropertyChanged(nameof(HasModeOptions));
        }

        var blurCapability = backgroundCapabilities.FirstOrDefault(
            static capability => capability.PropertyKey is BackgroundBlurKey);
        if (blurCapability is not null) {
            BlurEditor = CreateIntensityEditor(
                blurCapability,
                effectiveTemplate.Background.Blur.Percent);
        }

        var shadowCapability = backgroundCapabilities.FirstOrDefault(
            static capability => capability.PropertyKey is BackgroundShadowKey);
        if (shadowCapability is not null) {
            ShadowEditor = CreateIntensityEditor(
                shadowCapability,
                effectiveTemplate.Background.Shadow.Percent);
        }

        IsBlurVisible = effectiveTemplate.Background.Mode == BackgroundMode.Blurry
            && BlurEditor is not null;
        IsShadowVisible = ShadowEditor is not null;
        IsVisible = ModeOptions.Count > 0 || BlurEditor is not null || ShadowEditor is not null;
    }

    public void SetError(WatermarkPropertyKey propertyKey, string error) {
        ArgumentNullException.ThrowIfNull(propertyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        if (propertyKey is BackgroundBlurKey) {
            BlurEditor?.SetError(error);
        }
        else if (propertyKey is BackgroundShadowKey) {
            ShadowEditor?.SetError(error);
        }
        else {
            Error = error;
        }
    }

    public void RefreshLocalization() {
        Error = null;
        foreach (var option in ModeOptions) {
            option.RefreshLocalization();
        }

        BlurEditor?.RefreshLocalization();
        ShadowEditor?.RefreshLocalization();
    }

    public void Dispose() {
        DisposeEditors();
        ModeOptions.Clear();
        OnPropertyChanged(nameof(HasModeOptions));
        IsVisible = false;
    }

    private PercentagePropertyEditorViewModel CreateIntensityEditor(
        ResolvedCapability capability,
        decimal currentPercent) {
        var editor = new PercentagePropertyEditorViewModel(_submit, _localizationService);
        editor.Configure(capability, currentPercent);
        return editor;
    }

    private void SubmitMode(BackgroundMode mode) {
        var option = ModeOptions.FirstOrDefault(item => item.Value == mode);
        if (option is null || !option.IsEnabled) {
            return;
        }

        // Mode changes reconfigure this editor immediately. Flush both
        // continuous editors first so a pending intensity remains a session
        // override instead of being discarded by that reconfiguration.
        var blurEditor = _blurEditor;
        var shadowEditor = _shadowEditor;
        blurEditor?.CommitNow();
        shadowEditor?.CommitNow();

        _submit(new PropertyEditCommand(
            new BackgroundModeKey(),
            new BackgroundModeValue(mode)));
    }

    private void DisposeEditors() {
        BlurEditor?.Dispose();
        ShadowEditor?.Dispose();
        BlurEditor = null;
        ShadowEditor = null;
    }
}
