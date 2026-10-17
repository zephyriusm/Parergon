using System.Collections.ObjectModel;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Capabilities;

namespace Parergon.App.ViewModels;

/// <summary>
/// Capability-driven Logo editor. It consumes resolved template targets and
/// the existing LogoRegistry; it does not inspect metadata or the filesystem.
/// </summary>
public sealed class LogoEditorViewModel : ViewModelBase, IDisposable {
    private readonly LogoRegistry _logoRegistry;
    private readonly Action<LogoSlot, LogoSource> _submit;
    private readonly ILocalizationService _localizationService;
    private bool _isVisible;
    private LogoSlotEditorViewModel? _logo1;
    private LogoSlotEditorViewModel? _logo2;

    public LogoEditorViewModel(
        LogoRegistry logoRegistry,
        Action<LogoSlot, LogoSource> submit,
        ILocalizationService? localizationService = null,
        Action<string>? submitConnectorText = null,
        Action<PropertyEditCommand>? submitSize = null) {
        _logoRegistry = logoRegistry ?? throw new ArgumentNullException(nameof(logoRegistry));
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _localizationService = localizationService ?? LocalizationService.English;
        SizeEditor = new PercentagePropertyEditorViewModel(submitSize ?? (_ => { }), _localizationService);
        Connector = new LogoConnectorEditorViewModel(
            submitConnectorText ?? (_ => { }),
            _localizationService);
    }

    public ObservableCollection<LogoSlotEditorViewModel> Slots { get; } = [];

    public LogoSlotEditorViewModel? Logo1 {
        get => _logo1;
        private set {
            if (SetProperty(ref _logo1, value)) {
                OnPropertyChanged(nameof(HasLogo1));
            }
        }
    }

    public bool HasLogo1 => Logo1 is not null;

    public LogoSlotEditorViewModel? Logo2 {
        get => _logo2;
        private set {
            if (SetProperty(ref _logo2, value)) {
                OnPropertyChanged(nameof(HasLogo2));
            }
        }
    }

    public bool HasLogo2 => Logo2 is not null;

    public LogoConnectorEditorViewModel Connector { get; }

    public PercentagePropertyEditorViewModel SizeEditor { get; }

    public bool IsVisible {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    public void Configure(
        EffectiveTemplate? effectiveTemplate,
        ResolvedCapabilitySet capabilities) {
        ArgumentNullException.ThrowIfNull(capabilities);

        Slots.Clear();
        Logo1 = null;
        Logo2 = null;
        if (effectiveTemplate is null) {
            SizeEditor.Configure(LogoSizeCapability.Create(mode: CapabilityMode.Hidden), LogoSizeSettings.DefaultPercent);
            Connector.Configure(string.Empty, false);
            IsVisible = false;
            return;
        }

        var slots = capabilities
            .Where(capability => capability.PropertyKey is LogoSourceKey
                && capability.Mode != CapabilityMode.Hidden
                && capability.Target is {
                    Kind: CapabilityTargetKind.InfoBarItem,
                    ItemKind: CapabilityItemKind.Logo,
                })
            .Select(capability => (Capability: capability, Key: (LogoSourceKey)capability.PropertyKey))
            .OrderBy(entry => entry.Key.Slot)
            .ToArray();

        foreach (var entry in slots) {
            var target = entry.Capability.Target!;
            var logo = effectiveTemplate.InfoBars
                .Where(infoBar => string.Equals(
                    infoBar.Id,
                    target.InfoBarId,
                    StringComparison.Ordinal))
                .SelectMany(static infoBar => infoBar.Items)
                .OfType<EffectiveLogoInfoBarItem>()
                .FirstOrDefault(item => string.Equals(
                    item.Id,
                    target.ItemId,
                    StringComparison.Ordinal));
            if (logo is null) {
                continue;
            }

            var slot = target.LogoSlot ?? entry.Key.LogoSlot;
            var editor = new LogoSlotEditorViewModel(slot, _submit, _localizationService);
            editor.Configure(
                GetConfiguredSource(logo),
                entry.Capability.AllowAuto,
                entry.Capability.AllowNone,
                entry.Capability.Mode == CapabilityMode.Editable,
                _logoRegistry.Resources);
            Slots.Add(editor);
            if (slot == LogoSlot.Logo1) {
                Logo1 = editor;
            }
            else if (slot == LogoSlot.Logo2) {
                Logo2 = editor;
            }
        }

        var connector = effectiveTemplate.InfoBars
            .SelectMany(static infoBar => infoBar.Items)
            .OfType<EffectiveConnectorInfoBarItem>()
            .SingleOrDefault(static item => item.Id == "logo-connector");
        var defaultConnector = effectiveTemplate.Definition.InfoBars
            .SelectMany(static infoBar => infoBar.Items)
            .OfType<ConnectorInfoBarItem>()
            .SingleOrDefault(static item => item.Id == "logo-connector");
        Connector.Configure(
            connector?.IsActive == true ? connector.Symbol : string.Empty,
            connector is not null && Logo1 is not null && Logo2 is not null,
            defaultConnector?.Active == true ? defaultConnector.Symbol : string.Empty);
        IsVisible = Slots.Count > 0;
        var sizeCapability = IsVisible ? LogoSizeCapability.Resolve(effectiveTemplate.Definition) : null;
        var sizeInfoBar = effectiveTemplate.InfoBars.FirstOrDefault(bar => bar.Id == sizeCapability?.Target?.InfoBarId);
        SizeEditor.Configure(sizeCapability ?? LogoSizeCapability.Create(mode: CapabilityMode.Hidden),
            sizeInfoBar?.LogoScalePercent ?? LogoSizeSettings.DefaultPercent,
            sizeInfoBar is null ? null : new WatermarkPropertyTarget(InfoBarId: sizeInfoBar.Id));
    }

    public void SetError(LogoSlot slot, string error) {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Slots.FirstOrDefault(item => item.Slot == slot)?.SetError(error);
    }

    public void RefreshLocalization() {
        SizeEditor.RefreshLocalization();
        Connector.RefreshLocalization();
        foreach (var slot in Slots) {
            slot.RefreshLocalization();
        }
    }

    public void Dispose() => SizeEditor.Dispose();

    private static LogoSource GetConfiguredSource(EffectiveLogoInfoBarItem logo) {
        if (logo.ConfiguredSource is not null) {
            return logo.ConfiguredSource;
        }

        if (!string.IsNullOrWhiteSpace(logo.RuntimeAssetId)) {
            return LogoSource.Registered(logo.RuntimeAssetId);
        }

        return LogoSource.FromTemplate(logo.IsActive, logo.AssetId);
    }
}
