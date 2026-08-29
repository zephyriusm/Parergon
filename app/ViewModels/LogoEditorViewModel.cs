using System.Collections.ObjectModel;
using Watermark.App.Models.Logos;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Services.Logos;
using Watermark.App.Services.Localization;

namespace Watermark.App.ViewModels;

/// <summary>
/// Capability-driven Logo editor. It consumes resolved template targets and
/// the existing LogoRegistry; it does not inspect metadata or the filesystem.
/// </summary>
public sealed class LogoEditorViewModel : ViewModelBase {
    private readonly LogoRegistry _logoRegistry;
    private readonly Action<LogoSlot, LogoSource> _submit;
    private readonly ILocalizationService _localizationService;
    private bool _isVisible;

    public LogoEditorViewModel(
        LogoRegistry logoRegistry,
        Action<LogoSlot, LogoSource> submit,
        ILocalizationService? localizationService = null) {
        _logoRegistry = logoRegistry ?? throw new ArgumentNullException(nameof(logoRegistry));
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _localizationService = localizationService ?? LocalizationService.English;
    }

    public ObservableCollection<LogoSlotEditorViewModel> Slots { get; } = [];

    public bool IsVisible {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    public void Configure(
        EffectiveTemplate? effectiveTemplate,
        ResolvedCapabilitySet capabilities) {
        ArgumentNullException.ThrowIfNull(capabilities);

        Slots.Clear();
        IsVisible = false;
        if (effectiveTemplate is null) {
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
        }

        IsVisible = Slots.Count > 0;
    }

    public void SetError(LogoSlot slot, string error) {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Slots.FirstOrDefault(item => item.Slot == slot)?.SetError(error);
    }

    public void RefreshLocalization() {
        foreach (var slot in Slots) {
            slot.RefreshLocalization();
        }
    }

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
