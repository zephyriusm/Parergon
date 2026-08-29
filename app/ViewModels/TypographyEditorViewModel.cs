using System.Collections.ObjectModel;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Models.WatermarkEditing;
using Watermark.App.Services.Fonts;
using Watermark.App.Services.Localization;

namespace Watermark.App.ViewModels;

/// <summary>
/// Capability-driven Typography Inspector. Each editor is backed by one real
/// Text item or Combination Text leaf; InfoBar and Content Section aggregate
/// typography controls are deliberately not introduced.
/// </summary>
public sealed class TypographyEditorViewModel : ViewModelBase, IDisposable {
    private readonly FontRegistry _fontRegistry;
    private readonly Action<PropertyEditCommand> _submit;
    private readonly ILocalizationService _localizationService;
    private bool _isVisible;
    private bool _isExpanded = true;
    private WatermarkPropertyTarget? _selectedTarget;

    public TypographyEditorViewModel(
        FontRegistry fontRegistry,
        Action<PropertyEditCommand> submit,
        ILocalizationService? localizationService = null) {
        _fontRegistry = fontRegistry ?? throw new ArgumentNullException(nameof(fontRegistry));
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _localizationService = localizationService ?? LocalizationService.English;
    }

    public ObservableCollection<TypographyTargetEditorViewModel> Targets { get; } = [];

    /// <summary>
    /// The collection is retained as a small compatibility surface for older
    /// callers, but the Inspector now contains at most one selected target.
    /// </summary>
    public TypographyTargetEditorViewModel? CurrentTarget => Targets.FirstOrDefault();

    public WatermarkPropertyTarget? SelectedTarget {
        get => _selectedTarget;
        private set => SetProperty(ref _selectedTarget, value);
    }

    public bool IsVisible {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    public bool IsExpanded {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public void Configure(
        EffectiveTemplate? effectiveTemplate,
        ResolvedCapabilitySet capabilities,
        WatermarkPropertyTarget? selectedTarget = null) {
        ArgumentNullException.ThrowIfNull(capabilities);

        DisposeTargets();
        SelectedTarget = selectedTarget;
        IsVisible = false;
        if (effectiveTemplate is null) {
            return;
        }

        var targets = EnumerateTargets(effectiveTemplate.Definition).ToArray();
        var selected = selectedTarget is null
            ? targets.FirstOrDefault(target => HasVisibleStyleCapability(capabilities, target))
            : targets.FirstOrDefault(target => MatchesTarget(target, selectedTarget));
        if (selected is null) {
            OnPropertyChanged(nameof(CurrentTarget));
            return;
        }

        var fontCapability = FindCapability(
            capabilities,
            new TypographyFontKey(),
            selected);
        var sizeCapability = FindCapability(
            capabilities,
            new TypographyFontSizeKey(),
            selected);
        var colorCapability = FindCapability(
            capabilities,
            new TextColorKey(),
            selected);
        if (fontCapability?.Mode == CapabilityMode.Hidden) {
            fontCapability = null;
        }

        if (sizeCapability?.Mode == CapabilityMode.Hidden) {
            sizeCapability = null;
        }

        if (colorCapability?.Mode == CapabilityMode.Hidden) {
            colorCapability = null;
        }

        if (fontCapability is null && sizeCapability is null && colorCapability is null) {
            OnPropertyChanged(nameof(CurrentTarget));
            return;
        }

        var current = FindEffectiveFont(effectiveTemplate, selected);
        if (current is null) {
            OnPropertyChanged(nameof(CurrentTarget));
            return;
        }

        var identity = new WatermarkPropertyTarget(
            selected.InfoBarId,
            selected.ItemId,
            selected.CombinationItemId,
            selected.LeafId);
        SelectedTarget = identity;
        var displayName = fontCapability?.DisplayName
            ?? sizeCapability?.DisplayName
            ?? colorCapability?.DisplayName
            ?? FindContentDisplayName(capabilities, selected)
            ?? Humanize(selected.ItemId ?? selected.LeafId ?? "text");
        var editor = new TypographyTargetEditorViewModel(
            displayName,
            identity,
            _fontRegistry,
            _submit,
            _localizationService);
        editor.Configure(
            current,
            fontCapability,
            sizeCapability,
            colorCapability,
            selected);
        Targets.Add(editor);
        OnPropertyChanged(nameof(CurrentTarget));
        IsVisible = true;
    }

    public void SetError(WatermarkPropertyTarget target, string error) {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Targets.FirstOrDefault(item => item.Target == target)?.SetError(error);
    }

    public void RefreshLocalization() {
        foreach (var target in Targets) {
            target.RefreshLocalization();
        }
    }

    public void Dispose() {
        DisposeTargets();
        IsVisible = false;
    }

    private void DisposeTargets() {
        foreach (var target in Targets) {
            target.Dispose();
        }

        Targets.Clear();
        OnPropertyChanged(nameof(CurrentTarget));
    }

    private static ResolvedCapability? FindCapability(
        ResolvedCapabilitySet capabilities,
        WatermarkPropertyKey propertyKey,
        WatermarkCapabilityTarget target) {
        return capabilities.FirstOrDefault(capability =>
            capability.PropertyKey == propertyKey
            && capability.Target is not null
            && MatchesTarget(capability.Target, target));
    }

    private static string? FindContentDisplayName(
        ResolvedCapabilitySet capabilities,
        WatermarkCapabilityTarget target) {
        return capabilities
            .FirstOrDefault(capability =>
                capability.PropertyKey is ContentSourceKey
                && capability.Target is not null
                && MatchesTarget(capability.Target, target))
            ?.DisplayName;
    }

    private static FontSpec? FindEffectiveFont(
        EffectiveTemplate effectiveTemplate,
        WatermarkCapabilityTarget target) {
        var infoBar = effectiveTemplate.InfoBars.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, target.InfoBarId, StringComparison.Ordinal));
        if (infoBar is null) {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(target.ItemId)) {
            return infoBar.Items
                .OfType<EffectiveTextInfoBarItem>()
                .FirstOrDefault(item => string.Equals(
                    item.Id,
                    target.ItemId,
                    StringComparison.Ordinal))
                ?.Font;
        }

        return infoBar.Items
            .OfType<EffectiveCombinationInfoBarItem>()
            .FirstOrDefault(item => string.Equals(
                item.Id,
                target.CombinationItemId,
                StringComparison.Ordinal))
            ?.Items
            .FirstOrDefault(item => string.Equals(
                item.Id,
                target.LeafId,
                StringComparison.Ordinal))
            ?.Font;
    }

    private static IEnumerable<WatermarkCapabilityTarget> EnumerateTargets(
        WatermarkTemplate template) {
        foreach (var infoBar in template.InfoBars) {
            foreach (var item in infoBar.Items) {
                switch (item) {
                    case TextInfoBarItem text:
                        yield return CreateTarget(
                            infoBar.Id,
                            text.Id,
                            null,
                            null,
                            text.Content,
                            text.Font);
                        break;
                    case CombinationInfoBarItem combination:
                        foreach (var leaf in combination.Items.OfType<CombinationTextInfoBarItem>()) {
                            yield return CreateTarget(
                                infoBar.Id,
                                null,
                                combination.Id,
                                leaf.Id,
                                leaf.Content,
                                leaf.Font);
                        }

                        break;
                }
            }
        }
    }

    private static WatermarkCapabilityTarget CreateTarget(
        string infoBarId,
        string? itemId,
        string? combinationItemId,
        string? leafId,
        TextContent content,
        FontSpec font) {
        return new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBarItem,
            InfoBarId = infoBarId,
            ItemId = itemId,
            CombinationItemId = combinationItemId,
            LeafId = leafId,
            ItemKind = CapabilityItemKind.Text,
            DefaultContent = TextContentUtilities.Clone(content),
            DefaultFontId = font.FontId,
            DefaultFontSizePt = font.FontSizePt,
            DefaultTextColor = font.Color,
        };
    }

    private static bool HasVisibleStyleCapability(
        ResolvedCapabilitySet capabilities,
        WatermarkCapabilityTarget target) {
        return capabilities.Any(capability =>
            (capability.PropertyKey is TypographyFontKey
                or TypographyFontSizeKey
                or TextColorKey)
            && capability.Mode != CapabilityMode.Hidden
            && capability.Target is not null
            && MatchesTarget(capability.Target, target));
    }

    private static bool MatchesTarget(
        WatermarkCapabilityTarget left,
        WatermarkCapabilityTarget right) {
        return string.Equals(left.InfoBarId, right.InfoBarId, StringComparison.Ordinal)
            && string.Equals(left.ItemId, right.ItemId, StringComparison.Ordinal)
            && string.Equals(left.CombinationItemId, right.CombinationItemId, StringComparison.Ordinal)
            && string.Equals(left.LeafId, right.LeafId, StringComparison.Ordinal);
    }

    private static bool MatchesTarget(
        WatermarkCapabilityTarget left,
        WatermarkPropertyTarget right) {
        return string.Equals(left.InfoBarId, right.InfoBarId, StringComparison.Ordinal)
            && string.Equals(left.ItemId, right.ItemId, StringComparison.Ordinal)
            && string.Equals(left.CombinationItemId, right.CombinationItemId, StringComparison.Ordinal)
            && string.Equals(left.LeafId, right.LeafId, StringComparison.Ordinal);
    }

    private static string Humanize(string value) {
        var words = value
            .Replace('-', ' ')
            .Replace('_', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(
            ' ',
            words.Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
    }
}

public sealed class TypographyTargetEditorViewModel : ViewModelBase, IDisposable {
    private readonly FontRegistry _fontRegistry;
    private readonly Action<PropertyEditCommand> _submit;
    private readonly ILocalizationService _localizationService;
    private readonly string _sourceDisplayName;
    private string _displayName;
    private bool _isConfiguring;
    private bool _isFontVisible;
    private bool _isSizeVisible;
    private bool _isColorVisible;
    private bool _isFontEditable;
    private bool _isCurrentFontAvailable;
    private FontOptionViewModel? _selectedFont;
    private string? _error;

    public TypographyTargetEditorViewModel(
        string displayName,
        WatermarkPropertyTarget target,
        FontRegistry fontRegistry,
        Action<PropertyEditCommand> submit,
        ILocalizationService? localizationService = null) {
        _sourceDisplayName = displayName;
        _localizationService = localizationService ?? LocalizationService.English;
        _displayName = LocalizedDisplayNames.Capability(_localizationService, displayName);
        Target = target ?? throw new ArgumentNullException(nameof(target));
        _fontRegistry = fontRegistry ?? throw new ArgumentNullException(nameof(fontRegistry));
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
    }

    public string DisplayName {
        get => _displayName;
        private set => SetProperty(ref _displayName, value);
    }

    public WatermarkPropertyTarget Target { get; }

    public ObservableCollection<FontOptionViewModel> FontOptions { get; } = [];

    public FontOptionViewModel? SelectedFont {
        get => _selectedFont;
        set {
            if (!SetProperty(ref _selectedFont, value)
                || value is null
                || _isConfiguring
                || !IsFontEditable
                || !value.IsAvailable) {
                return;
            }

            _submit(new PropertyEditCommand(
                new TypographyFontKey(),
                new FontIdValue(value.FontId),
                Target));
        }
    }

    public FontSizeEditorViewModel? SizeEditor { get; private set; }

    public TextColorEditorViewModel? ColorEditor { get; private set; }

    public bool IsFontVisible {
        get => _isFontVisible;
        private set {
            if (SetProperty(ref _isFontVisible, value)) {
                OnPropertyChanged(nameof(IsCurrentFontUnavailable));
            }
        }
    }

    public bool IsSizeVisible {
        get => _isSizeVisible;
        private set => SetProperty(ref _isSizeVisible, value);
    }

    public bool IsColorVisible {
        get => _isColorVisible;
        private set => SetProperty(ref _isColorVisible, value);
    }

    public bool IsFontEditable {
        get => _isFontEditable;
        private set => SetProperty(ref _isFontEditable, value);
    }

    public bool IsCurrentFontUnavailable => IsFontVisible && !_isCurrentFontAvailable;

    public string CurrentFontStatus =>
        _localizationService.Get(
            "Typography_CurrentFontUnavailable",
            "Current font unavailable; preview uses the registry fallback.");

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
        FontSpec current,
        ResolvedCapability? fontCapability,
        ResolvedCapability? sizeCapability,
        ResolvedCapability? colorCapability,
        WatermarkCapabilityTarget target) {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(target);

        SizeEditor?.Dispose();
        SizeEditor = null;
        ColorEditor?.Dispose();
        ColorEditor = null;
        FontOptions.Clear();
        Error = null;
        _isConfiguring = true;
        try {
            IsFontVisible = fontCapability is not null;
            IsSizeVisible = sizeCapability is not null;
            IsFontEditable = fontCapability?.Mode == CapabilityMode.Editable
                && (fontCapability.Editable ?? true);

            if (fontCapability is not null) {
                var allowedFontIds = fontCapability.AllowedFontIds;
                var resources = _fontRegistry.AvailableResources
                    .Where(resource => allowedFontIds is null
                        || allowedFontIds.Contains(resource.Id, StringComparer.Ordinal))
                    .ToArray();
                foreach (var resource in resources) {
                    FontOptions.Add(new FontOptionViewModel(
                        resource.Id,
                        resource.DisplayName,
                        true));
                }

                _selectedFont = FontOptions.FirstOrDefault(option => string.Equals(
                    option.FontId,
                    current.FontId,
                    StringComparison.Ordinal));
                _isCurrentFontAvailable = _selectedFont is not null;
                OnPropertyChanged(nameof(SelectedFont));
                OnPropertyChanged(nameof(IsCurrentFontUnavailable));
            }
            else {
                _isCurrentFontAvailable = false;
                OnPropertyChanged(nameof(IsCurrentFontUnavailable));
            }

            IsColorVisible = colorCapability is not null;

            if (sizeCapability is not null) {
                var editor = new FontSizeEditorViewModel(_submit, _localizationService);
                editor.Configure(
                    sizeCapability,
                    current.FontSizePt,
                    Target);
                SizeEditor = editor;
                OnPropertyChanged(nameof(SizeEditor));
            }

            if (colorCapability is not null) {
                var editor = new TextColorEditorViewModel(_submit, _localizationService);
                editor.Configure(
                    current.Color ?? new ArgbColor(255, 0, 0, 0),
                    target.DefaultTextColor,
                    colorCapability,
                    Target);
                ColorEditor = editor;
                OnPropertyChanged(nameof(ColorEditor));
            }
        }
        finally {
            _isConfiguring = false;
        }
    }

    public void SetError(string error) {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Error = error;
    }

    public void RefreshLocalization() {
        DisplayName = LocalizedDisplayNames.Capability(_localizationService, _sourceDisplayName);
        Error = null;
        OnPropertyChanged(nameof(CurrentFontStatus));
        SizeEditor?.RefreshLocalization();
        ColorEditor?.RefreshLocalization();
    }

    public void Dispose() {
        SizeEditor?.Dispose();
        SizeEditor = null;
        ColorEditor?.Dispose();
        ColorEditor = null;
        FontOptions.Clear();
    }
}

public sealed class FontOptionViewModel {
    public FontOptionViewModel(string fontId, string displayName, bool isAvailable) {
        FontId = fontId;
        DisplayName = displayName;
        IsAvailable = isAvailable;
    }

    public string FontId { get; }

    public string DisplayName { get; }

    public bool IsAvailable { get; }
}
