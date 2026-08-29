using System.Collections.ObjectModel;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Models.WatermarkEditing;
using Watermark.App.Services.Localization;

namespace Watermark.App.ViewModels;

/// <summary>
/// Capability-driven container for the Spacing properties. InfoBar Size uses
/// the logical InfoBar identity, while Sidebar Size targets the complete set
/// of structural border sides.
/// </summary>
public sealed class SpacingEditorViewModel : ViewModelBase, IDisposable {
    private readonly Action<PropertyEditCommand> _submit;
    private readonly ILocalizationService _localizationService;
    private bool _isVisible;

    public SpacingEditorViewModel(
        Action<PropertyEditCommand> submit,
        ILocalizationService? localizationService = null) {
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _localizationService = localizationService ?? LocalizationService.English;
    }

    public ObservableCollection<PercentagePropertyEditorViewModel> Editors { get; } = [];

    public bool IsVisible {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    public void Configure(
        EffectiveTemplate? effectiveTemplate,
        ResolvedCapabilitySet capabilities) {
        ArgumentNullException.ThrowIfNull(capabilities);

        DisposeEditors();
        IsVisible = false;
        if (effectiveTemplate is null) {
            return;
        }

        foreach (var capability in capabilities.Where(static item =>
                     (item.PropertyKey is InfoBarSizeKey or SidebarWidthKey)
                     && item.Mode != CapabilityMode.Hidden)) {
            var target = capability.Target;
            var currentPercent = capability.PropertyKey switch {
                InfoBarSizeKey when target?.Kind == CapabilityTargetKind.InfoBarPlacement
                    && !string.IsNullOrWhiteSpace(target.InfoBarId)
                    => FindInfoBarPercent(effectiveTemplate, target.InfoBarId),
                SidebarWidthKey when target?.Kind == CapabilityTargetKind.FrameBorderGroup
                    => FindBorderPercent(effectiveTemplate),
                _ => null,
            };
            if (currentPercent is null) {
                continue;
            }

            var editor = new PercentagePropertyEditorViewModel(_submit, _localizationService);
            editor.Configure(capability, currentPercent.Value);
            Editors.Add(editor);
        }

        IsVisible = Editors.Count > 0;
    }

    public void SetError(WatermarkPropertyKey propertyKey, string error) {
        ArgumentNullException.ThrowIfNull(propertyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Editors.FirstOrDefault(editor => editor.PropertyKey == propertyKey)?.SetError(error);
    }

    public void RefreshLocalization() {
        foreach (var editor in Editors) {
            editor.RefreshLocalization();
        }
    }

    public void Dispose() {
        DisposeEditors();
        IsVisible = false;
    }

    private void DisposeEditors() {
        foreach (var editor in Editors) {
            editor.Dispose();
        }

        Editors.Clear();
    }

    private static decimal? FindInfoBarPercent(
        EffectiveTemplate effectiveTemplate,
        string infoBarId) {
        foreach (var side in Enum.GetValues<CanvasSide>()) {
            var effectiveSide = effectiveTemplate.Frame.GetSide(side);
            if (effectiveSide.Type == FrameSideType.InfoBar
                && string.Equals(effectiveSide.InfoBarId, infoBarId, StringComparison.Ordinal)) {
                return effectiveSide.Percent;
            }
        }

        return null;
    }

    private static decimal? FindBorderPercent(EffectiveTemplate effectiveTemplate) {
        foreach (var side in Enum.GetValues<CanvasSide>()) {
            var effectiveSide = effectiveTemplate.Frame.GetSide(side);
            if (effectiveSide.Type == FrameSideType.Border) {
                return effectiveSide.Percent;
            }
        }

        return null;
    }
}
