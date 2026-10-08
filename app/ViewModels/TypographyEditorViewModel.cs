using System.Collections.ObjectModel;
using Watermark.App.Models.Fonts;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Models.WatermarkEditing;
using Watermark.App.Services.Fonts;
using Watermark.App.Services.Localization;

namespace Watermark.App.ViewModels;

/// <summary>
/// Capability-driven Typography Inspector. Each editor is backed by one real
/// Text item or Combination Text leaf. The shared Content toolbar edits only
/// the currently selected target.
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
                            text.Font,
                            infoBar.AutoForeground);
                        break;
                    case CombinationInfoBarItem combination:
                        foreach (var leaf in combination.Items.OfType<CombinationTextInfoBarItem>()) {
                            yield return CreateTarget(
                                infoBar.Id,
                                null,
                                combination.Id,
                                leaf.Id,
                                leaf.Content,
                                leaf.Font,
                                infoBar.AutoForeground);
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
        FontSpec font,
        bool autoForeground) {
        return new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBarItem,
            InfoBarId = infoBarId,
            ItemId = itemId,
            CombinationItemId = combinationItemId,
            LeafId = leafId,
            ItemKind = CapabilityItemKind.Text,
            DefaultContent = TextContentUtilities.Clone(content),
            DefaultFontId = font.FontId,
            DefaultItalic = font.Italic,
            DefaultBold = font.Bold,
            DefaultFontSizePt = font.FontSizePt,
            DefaultTextColor = font.Color,
            DefaultAutoForeground = autoForeground && font.Color is null,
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
    private bool _italic;
    private bool _bold;
    private FontOptionViewModel? _selectedFont;
    private FontFamilyOptionViewModel? _selectedFamily;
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

    public ObservableCollection<FontFamilyOptionViewModel> FontFamilyOptions { get; } = [];

    public FontFamilyOptionViewModel? SelectedFamily {
        get => _selectedFamily;
        set {
            if (value is null || _isConfiguring || !IsFontEditable
                || value == _selectedFamily || !FontFamilyOptions.Contains(value)) {
                return;
            }

            var faces = FontOptions.Select(option => option.Resource).ToArray();
            var bold = IsBold;
            var italic = IsItalic;
            var weight = PreferredStyleWeight;
            var face = FontStyleSelector.FindStyledFace(faces, value.Family, bold, italic, weight)
                ?? FontStyleSelector.FindStyledFace(faces, value.Family, false, italic, 400)
                ?? FontStyleSelector.FindFace(faces, value.Family, false, false, 400)
                ?? faces.FirstOrDefault(face => face.Family == value.Family);
            if (face is not null) {
                ApplyFont(FontOptions.Single(option => option.FontId == face.Id), bold, italic);
            }
        }
    }

    public FontOptionViewModel? SelectedFont {
        get => _selectedFont;
        set {
            if (value is null
                || _isConfiguring
                || !IsFontEditable
                || !value.IsAvailable
                || !FontOptions.Contains(value)) {
                return;
            }

            ApplyFont(value, FontStyleSelector.IsBold(value.Resource), FontStyleSelector.IsItalic(value.Resource));
        }
    }

    public bool IsBold {
        get => _bold || SelectedFont is { } font && FontStyleSelector.IsBold(font.Resource);
        set => SelectStyle(value, IsItalic, value ? 700 : 400, nameof(IsBold));
    }

    public bool IsItalic {
        get => _italic || SelectedFont is { } font && FontStyleSelector.IsItalic(font.Resource);
        set => SelectStyle(IsBold, value, PreferredStyleWeight, nameof(IsItalic));
    }

    public bool CanToggleBold => IsFontEditable && FindStyle(!IsBold, IsItalic, IsBold ? 400 : 700) is not null;

    public bool CanToggleItalic => IsFontEditable && FindStyle(IsBold, !IsItalic, PreferredStyleWeight) is not null;

    public bool IsSyntheticItalic => _italic && SelectedFont is { } font && !FontStyleSelector.IsItalic(font.Resource);

    public bool IsSyntheticBold => _bold && SelectedFont is { } font && !FontStyleSelector.IsBold(font.Resource);

    public string CurrentFaceName => SelectedFont?.DisplayName ?? string.Empty;

    public string BoldToolTip => !IsFontEditable
        ? _localizationService.Get("Inspector_ReadOnly", "Read-only")
        : !CanToggleBold
            ? _localizationService.Get("Typography_BoldUnavailable")
            : IsSyntheticBold || (!IsBold
                && FindStyle(true, IsItalic, 700) is { } face
                && !FontStyleSelector.IsBold(face))
                ? _localizationService.Get("Typography_SyntheticBold")
                : _localizationService.Get("Typography_Bold");

    public string ItalicToolTip => !IsFontEditable
        ? _localizationService.Get("Inspector_ReadOnly", "Read-only")
        : !CanToggleItalic
            ? _localizationService.Get("Typography_ItalicUnavailable")
            : IsSyntheticItalic || (!IsItalic
                && FindStyle(IsBold, true, PreferredStyleWeight) is { } face
                && !FontStyleSelector.IsItalic(face))
                ? _localizationService.Get("Typography_SyntheticItalic")
                : _localizationService.Get("Typography_Italic");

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
        FontFamilyOptions.Clear();
        Error = null;
        _isConfiguring = true;
        try {
            _italic = current.Italic;
            _bold = current.Bold;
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
                    FontOptions.Add(new FontOptionViewModel(resource));
                }
                foreach (var family in resources.GroupBy(resource => resource.Family, StringComparer.Ordinal)) {
                    var previewResource = family
                        .OrderBy(resource => resource.Style.Contains("italic", StringComparison.OrdinalIgnoreCase))
                        .ThenBy(resource => Math.Abs(resource.Weight - 400))
                        .First();
                    FontFamilyOptions.Add(new FontFamilyOptionViewModel(previewResource));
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
                _selectedFont = null;
                OnPropertyChanged(nameof(IsCurrentFontUnavailable));
            }

            RefreshFontState();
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
                    Target,
                    current.AutoForeground,
                    target.DefaultAutoForeground);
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
        OnPropertyChanged(nameof(BoldToolTip));
        OnPropertyChanged(nameof(ItalicToolTip));
        SizeEditor?.RefreshLocalization();
        ColorEditor?.RefreshLocalization();
    }

    public void Dispose() {
        SizeEditor?.Dispose();
        SizeEditor = null;
        ColorEditor?.Dispose();
        ColorEditor = null;
        FontOptions.Clear();
        FontFamilyOptions.Clear();
    }

    private int PreferredStyleWeight => IsBold
        && SelectedFont is { } font
        && !FontStyleSelector.IsBold(font.Resource)
        ? 700
        : SelectedFont?.Resource.Weight ?? 400;

    private FontResource? FindStyle(bool bold, bool italic, int preferredWeight) {
        return SelectedFont is { } current
            ? FontStyleSelector.FindStyledFace(
                FontOptions.Select(option => option.Resource),
                current.Resource.Family,
                bold,
                italic,
                preferredWeight)
            : null;
    }

    private void SelectStyle(bool bold, bool italic, int preferredWeight, string propertyName) {
        if (_isConfiguring || !IsFontEditable || (bold == IsBold && italic == IsItalic)) {
            return;
        }

        var face = FindStyle(bold, italic, preferredWeight);
        if (face is null) {
            OnPropertyChanged(propertyName);
            return;
        }

        ApplyFont(FontOptions.Single(option => option.FontId == face.Id), bold, italic);
    }

    private void ApplyFont(FontOptionViewModel font, bool bold, bool italic) {
        var additionalItalic = italic && !FontStyleSelector.IsItalic(font.Resource);
        var additionalBold = bold && !FontStyleSelector.IsBold(font.Resource);
        if (_selectedFont == font && _italic == additionalItalic && _bold == additionalBold) {
            return;
        }

        _selectedFont = font;
        _italic = additionalItalic;
        _bold = additionalBold;
        OnPropertyChanged(nameof(SelectedFont));
        RefreshFontState();
        _submit(new PropertyEditCommand(
            new TypographyFontKey(),
            new FontIdValue(font.FontId, additionalItalic, additionalBold),
            Target));
    }

    private void RefreshFontState() {
        _selectedFamily = FontFamilyOptions.FirstOrDefault(option => option.Family == SelectedFont?.Resource.Family);
        _isCurrentFontAvailable = SelectedFont is not null;
        OnPropertyChanged(nameof(SelectedFamily));
        OnPropertyChanged(nameof(IsCurrentFontUnavailable));
        OnPropertyChanged(nameof(CurrentFaceName));
        OnPropertyChanged(nameof(IsBold));
        OnPropertyChanged(nameof(IsItalic));
        OnPropertyChanged(nameof(IsSyntheticItalic));
        OnPropertyChanged(nameof(IsSyntheticBold));
        OnPropertyChanged(nameof(CanToggleBold));
        OnPropertyChanged(nameof(CanToggleItalic));
        OnPropertyChanged(nameof(BoldToolTip));
        OnPropertyChanged(nameof(ItalicToolTip));
    }
}

public sealed class FontOptionViewModel {
    public FontOptionViewModel(FontResource resource) {
        Resource = resource;
    }

    public FontResource Resource { get; }

    public string FontId => Resource.Id;

    public string DisplayName => Resource.DisplayName;

    public bool IsAvailable => Resource.IsAvailable;
}

public sealed class FontFamilyOptionViewModel {
    public FontFamilyOptionViewModel(FontResource previewResource) {
        PreviewResource = previewResource;
    }

    public FontResource PreviewResource { get; }

    public string Family => PreviewResource.Family;

    public string DisplayName => Family;

    // Script hairlines need more pixels while keeping the actual bundled face.
    public double PreviewFontSize => Family switch {
        "Italianno" or "Tangerine" => 26,
        "EB Garamond" => 22,
        _ => 20,
    };

    public override string ToString() => DisplayName;
}
