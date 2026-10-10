using System.Collections.ObjectModel;
using Parergon.App.Models.Fonts;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;

namespace Parergon.App.ViewModels;

/// <summary>
/// Capability-driven Typography Inspector. Each editor is backed by one real
/// Text item or Combination Text leaf. The shared Content toolbar edits only
/// the selected targets through one shared style toolbar.
/// </summary>
public sealed class TypographyEditorViewModel : ViewModelBase, IDisposable {
    private readonly FontRegistry _fontRegistry;
    private readonly Action<PropertyEditCommand> _submit;
    private readonly Action<IReadOnlyList<PropertyEditCommand>> _submitBatch;
    private readonly ILocalizationService _localizationService;
    private bool _isVisible;
    private bool _isExpanded = true;
    private WatermarkPropertyTarget? _selectedTarget;

    public TypographyEditorViewModel(
        FontRegistry fontRegistry,
        Action<PropertyEditCommand> submit,
        ILocalizationService? localizationService = null,
        Action<IReadOnlyList<PropertyEditCommand>>? submitBatch = null) {
        _fontRegistry = fontRegistry ?? throw new ArgumentNullException(nameof(fontRegistry));
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _submitBatch = submitBatch ?? (commands => {
            foreach (var command in commands) {
                _submit(command);
            }
        });
        _localizationService = localizationService ?? LocalizationService.English;
    }

    public ObservableCollection<TypographyTargetEditorViewModel> Targets { get; } = [];

    /// <summary>
    /// The collection is retained as a small compatibility surface for older
    /// callers, but the Inspector contains one shared editor for the selection.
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

        if (selectedTarget is null && effectiveTemplate is not null) {
            var first = EnumerateTargets(effectiveTemplate.Definition)
                .FirstOrDefault(target => HasVisibleStyleCapability(capabilities, target));
            selectedTarget = first is null ? null : new WatermarkPropertyTarget(
                first.InfoBarId, first.ItemId, first.CombinationItemId, first.LeafId);
        }

        ConfigureSelection(effectiveTemplate, capabilities, selectedTarget is null ? [] : [selectedTarget]);
    }

    public void ConfigureSelection(
        EffectiveTemplate? effectiveTemplate,
        ResolvedCapabilitySet capabilities,
        IReadOnlyList<WatermarkPropertyTarget> selectedTargets) {
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(selectedTargets);

        DisposeTargets();
        SelectedTarget = selectedTargets.Count == 1 ? selectedTargets[0] : null;
        IsVisible = false;
        if (effectiveTemplate is null || selectedTargets.Count == 0) {
            return;
        }

        var targets = EnumerateTargets(effectiveTemplate.Definition).ToArray();
        var selections = new List<TypographyTargetConfiguration>();
        foreach (var identity in selectedTargets.Distinct()) {
            var selected = targets.FirstOrDefault(target => MatchesTarget(target, identity));
            var current = selected is null ? null : FindEffectiveFont(effectiveTemplate, selected);
            if (selected is null || current is null) {
                continue;
            }

            var fontCapability = VisibleCapability(capabilities, new TypographyFontKey(), selected);
            var sizeCapability = VisibleCapability(capabilities, new TypographyFontSizeKey(), selected);
            var colorCapability = VisibleCapability(capabilities, new TextColorKey(), selected);
            var displayName = fontCapability?.DisplayName
                ?? sizeCapability?.DisplayName
                ?? colorCapability?.DisplayName
                ?? FindContentDisplayName(capabilities, selected)
                ?? Humanize(selected.ItemId ?? selected.LeafId ?? "text");
            selections.Add(new TypographyTargetConfiguration(
                displayName, identity, current, fontCapability, sizeCapability, colorCapability, selected));
        }

        if (selections.Count == 0 || !selections.Any(selection =>
                selection.FontCapability is not null
                || selection.SizeCapability is not null
                || selection.ColorCapability is not null)) {
            return;
        }

        var firstSelection = selections[0];
        var editor = new TypographyTargetEditorViewModel(
            firstSelection.DisplayName,
            firstSelection.Identity,
            _fontRegistry,
            _submit,
            _localizationService,
            _submitBatch);
        if (selections.Count == 1) {
            SelectedTarget = firstSelection.Identity;
            editor.Configure(firstSelection.Current, firstSelection.FontCapability,
                firstSelection.SizeCapability, firstSelection.ColorCapability, firstSelection.Target);
        }
        else {
            editor.ConfigureMultiple(selections);
        }
        Targets.Add(editor);
        OnPropertyChanged(nameof(CurrentTarget));
        IsVisible = true;
    }

    public void SetError(WatermarkPropertyTarget target, string error) {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Targets.FirstOrDefault(item => item.ContainsTarget(target))?.SetError(error);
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

    private static ResolvedCapability? VisibleCapability(
        ResolvedCapabilitySet capabilities,
        WatermarkPropertyKey propertyKey,
        WatermarkCapabilityTarget target) {
        var capability = FindCapability(capabilities, propertyKey, target);
        return capability?.Mode == CapabilityMode.Hidden ? null : capability;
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
                            infoBar.DefaultFontId,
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
                                infoBar.DefaultFontId,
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
        string? defaultFontId,
        bool autoForeground) {
        return new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBarItem,
            InfoBarId = infoBarId,
            ItemId = itemId,
            CombinationItemId = combinationItemId,
            LeafId = leafId,
            ItemKind = CapabilityItemKind.Text,
            DefaultContent = TextContentUtilities.Clone(content),
            DefaultFontId = TemplateFontIdResolver.Resolve(font.FontId, defaultFontId),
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

internal sealed record TypographyTargetConfiguration(
    string DisplayName,
    WatermarkPropertyTarget Identity,
    FontSpec Current,
    ResolvedCapability? FontCapability,
    ResolvedCapability? SizeCapability,
    ResolvedCapability? ColorCapability,
    WatermarkCapabilityTarget Target);

public sealed class TypographyTargetEditorViewModel : ViewModelBase, IDisposable {
    private readonly FontRegistry _fontRegistry;
    private readonly Action<PropertyEditCommand> _submit;
    private readonly Action<IReadOnlyList<PropertyEditCommand>> _submitBatch;
    private readonly ILocalizationService _localizationService;
    private readonly List<TypographyTargetEditorViewModel> _aggregateTargets = [];
    private readonly List<PropertyEditCommand> _pendingEdits = [];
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
    private bool _isFontMixed;
    private bool _isBoldMixed;
    private bool _isItalicMixed;
    private FontOptionViewModel? _selectedFont;
    private FontFamilyOptionViewModel? _selectedFamily;
    private string? _error;

    public TypographyTargetEditorViewModel(
        string displayName,
        WatermarkPropertyTarget target,
        FontRegistry fontRegistry,
        Action<PropertyEditCommand> submit,
        ILocalizationService? localizationService = null,
        Action<IReadOnlyList<PropertyEditCommand>>? submitBatch = null) {
        _sourceDisplayName = displayName;
        _localizationService = localizationService ?? LocalizationService.English;
        _displayName = LocalizedDisplayNames.Capability(_localizationService, displayName);
        Target = target ?? throw new ArgumentNullException(nameof(target));
        _fontRegistry = fontRegistry ?? throw new ArgumentNullException(nameof(fontRegistry));
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _submitBatch = submitBatch ?? (commands => {
            foreach (var command in commands) {
                _submit(command);
            }
        });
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

            if (_aggregateTargets.Count > 0) {
                ApplyToTargets(editor => editor.SelectedFamily = editor.FontFamilyOptions
                    .First(option => option.Family == value.Family));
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

            if (_aggregateTargets.Count > 0) {
                ApplyToTargets(editor => editor.SelectedFont = editor.FontOptions
                    .First(option => option.FontId == value.FontId));
                return;
            }

            ApplyFont(value, FontStyleSelector.IsBold(value.Resource), FontStyleSelector.IsItalic(value.Resource));
        }
    }

    public bool IsBold {
        get => _bold || SelectedFont is { } font && FontStyleSelector.IsBold(font.Resource);
        set {
            if (_aggregateTargets.Count > 0) {
                if (!_isConfiguring && CanApplyBold(value)) {
                    ApplyToTargets(editor => editor.IsBold = value);
                }
            }
            else {
                SelectStyle(value, IsItalic, value ? 700 : 400, nameof(IsBold));
            }
        }
    }

    public bool IsItalic {
        get => _italic || SelectedFont is { } font && FontStyleSelector.IsItalic(font.Resource);
        set {
            if (_aggregateTargets.Count > 0) {
                if (!_isConfiguring && CanApplyItalic(value)) {
                    ApplyToTargets(editor => editor.IsItalic = value);
                }
            }
            else {
                SelectStyle(IsBold, value, PreferredStyleWeight, nameof(IsItalic));
            }
        }
    }

    public bool IsFontMixed => _isFontMixed;

    public bool IsBoldMixed => _isBoldMixed;

    public bool IsItalicMixed => _isItalicMixed;

    public string? FontPlaceholder => IsFontMixed
        ? _localizationService.Get("Inspector_Mixed", "Mixed") : null;

    public bool? BoldState {
        get => IsBoldMixed ? null : IsBold;
        set {
            if (value is { } bold) {
                IsBold = bold;
            }
        }
    }

    public bool? ItalicState {
        get => IsItalicMixed ? null : IsItalic;
        set {
            if (value is { } italic) {
                IsItalic = italic;
            }
        }
    }

    public bool CanToggleBold => _aggregateTargets.Count > 0
        ? CanApplyBold(IsBoldMixed || !IsBold)
        : IsFontEditable && FindStyle(!IsBold, IsItalic, IsBold ? 400 : 700) is not null;

    public bool CanToggleItalic => _aggregateTargets.Count > 0
        ? CanApplyItalic(IsItalicMixed || !IsItalic)
        : IsFontEditable && FindStyle(IsBold, !IsItalic, PreferredStyleWeight) is not null;

    public bool IsSyntheticItalic => _italic && SelectedFont is { } font && !FontStyleSelector.IsItalic(font.Resource);

    public bool IsSyntheticBold => _bold && SelectedFont is { } font && !FontStyleSelector.IsBold(font.Resource);

    public string CurrentFaceName => _aggregateTargets.Count > 0
        && _aggregateTargets.Select(editor => editor.CurrentFaceName).Distinct().Count() > 1
            ? _localizationService.Get("Inspector_Mixed", "Mixed")
            : SelectedFont?.DisplayName ?? string.Empty;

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

    public bool CanSelectFontFamily => IsFontEditable && FontFamilyOptions.Count > 0;

    public bool IsCurrentFontUnavailable => IsFontVisible && (_aggregateTargets.Count > 0
        ? _aggregateTargets.Any(editor => editor.IsCurrentFontUnavailable)
        : !_isCurrentFontAvailable);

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

        DisposeAggregateTargets();
        _isFontMixed = false;
        _isBoldMixed = false;
        _isItalicMixed = false;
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
                var editor = new FontSizeEditorViewModel(SubmitProperty, _localizationService);
                editor.Configure(
                    sizeCapability,
                    current.FontSizePt,
                    Target);
                SizeEditor = editor;
                OnPropertyChanged(nameof(SizeEditor));
            }

            if (colorCapability is not null) {
                var editor = new TextColorEditorViewModel(SubmitProperty, _localizationService);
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

    internal void ConfigureMultiple(IReadOnlyList<TypographyTargetConfiguration> selections) {
        var first = selections[0];
        Configure(first.Current,
            SharedCapability(selections.Select(selection => selection.FontCapability)),
            SharedCapability(selections.Select(selection => selection.SizeCapability)),
            SharedCapability(selections.Select(selection => selection.ColorCapability)),
            first.Target);

        foreach (var selection in selections) {
            var editor = new TypographyTargetEditorViewModel(
                selection.DisplayName, selection.Identity, _fontRegistry, _pendingEdits.Add, _localizationService);
            editor.Configure(selection.Current, selection.FontCapability, selection.SizeCapability,
                selection.ColorCapability, selection.Target);
            _aggregateTargets.Add(editor);
        }

        var commonFamilies = _aggregateTargets
            .Select(editor => editor.FontFamilyOptions.Select(option => option.Family))
            .Aggregate((left, right) => left.Intersect(right, StringComparer.Ordinal));
        var families = commonFamilies.ToHashSet(StringComparer.Ordinal);
        FontFamilyOptions.Clear();
        foreach (var option in _aggregateTargets[0].FontFamilyOptions.Where(option => families.Contains(option.Family))) {
            FontFamilyOptions.Add(option);
        }

        var commonFontIds = _aggregateTargets
            .Select(editor => editor.FontOptions.Select(option => option.FontId))
            .Aggregate((left, right) => left.Intersect(right, StringComparer.Ordinal))
            .ToHashSet(StringComparer.Ordinal);
        var options = FontOptions.Where(option => commonFontIds.Contains(option.FontId)).ToArray();
        FontOptions.Clear();
        foreach (var option in options) {
            FontOptions.Add(option);
        }

        IsFontEditable = _aggregateTargets.All(editor => editor.IsFontEditable);
        if (SizeEditor is not null) {
            var sizeCapability = SharedCapability(selections.Select(selection => selection.SizeCapability))!;
            var validValues = _aggregateTargets[0].SizeEditor?.Options
                .Select(option => option.Value)
                .Where(value => _aggregateTargets.All(editor => editor.SizeEditor is { } size
                    && value >= size.Minimum && value <= size.Maximum
                    && (value - size.Minimum) % size.Step == 0m))
                .ToArray() ?? [];
            if (validValues.Length == 0) {
                sizeCapability = sizeCapability with { Mode = CapabilityMode.Fixed };
            }

            SizeEditor.Configure(sizeCapability, first.Current.FontSizePt, Target,
                selections.Select(selection => selection.Current.FontSizePt).Distinct().Count() > 1,
                validValues);
        }

        if (ColorEditor is not null) {
            var colorCapability = SharedCapability(selections.Select(selection => selection.ColorCapability))!;
            var colors = selections.Select(selection => (
                selection.Current.AutoForeground,
                Color: selection.Current.AutoForeground ? null : selection.Current.Color));
            var defaults = selections.Select(selection => (
                selection.Target.DefaultAutoForeground,
                Color: selection.Target.DefaultAutoForeground ? null : selection.Target.DefaultTextColor));
            var isMixed = colors.Distinct().Count() > 1;
            ColorEditor.Configure(first.Current.Color ?? new ArgbColor(255, 0, 0, 0),
                first.Target.DefaultTextColor, colorCapability, Target,
                !isMixed && first.Current.AutoForeground, first.Target.DefaultAutoForeground,
                isMixed, defaults.Distinct().Count() > 1);
        }

        RefreshAggregateFontState();
    }

    internal bool ContainsTarget(WatermarkPropertyTarget target) => Target == target
        || _aggregateTargets.Any(editor => editor.Target == target);

    private static ResolvedCapability? SharedCapability(IEnumerable<ResolvedCapability?> capabilities) {
        var selected = capabilities.ToArray();
        var first = selected.FirstOrDefault(capability => capability is not null);
        return first is null ? null : first with {
            Mode = selected.All(capability => capability is { Mode: CapabilityMode.Editable }
                && (capability.Editable ?? true)) ? CapabilityMode.Editable : CapabilityMode.Fixed,
        };
    }

    private void SubmitProperty(PropertyEditCommand command) {
        if (_aggregateTargets.Count == 0) {
            _submit(command);
            return;
        }

        var commands = _aggregateTargets.Select(editor => new PropertyEditCommand(
            command.PropertyKey, command.Value, editor.Target)).ToArray();
        _submitBatch(commands);
    }

    private void ApplyToTargets(Action<TypographyTargetEditorViewModel> apply) {
        _pendingEdits.Clear();
        foreach (var editor in _aggregateTargets) {
            apply(editor);
        }

        var commands = _pendingEdits.ToArray();
        _pendingEdits.Clear();
        RefreshAggregateFontState();
        if (commands.Length > 0) {
            _submitBatch(commands);
        }
    }

    private void RefreshAggregateFontState() {
        var first = _aggregateTargets[0];
        _isFontMixed = _aggregateTargets.Select(editor => editor.SelectedFamily?.Family).Distinct().Count() > 1;
        _isBoldMixed = _aggregateTargets.Select(editor => editor.IsBold).Distinct().Count() > 1;
        _isItalicMixed = _aggregateTargets.Select(editor => editor.IsItalic).Distinct().Count() > 1;
        _bold = first.IsBold;
        _italic = first.IsItalic;
        _selectedFont = first.SelectedFont;
        _selectedFamily = IsFontMixed ? null : FontFamilyOptions.FirstOrDefault(option =>
            option.Family == first.SelectedFamily?.Family);
        NotifyFontState();
    }

    private void DisposeAggregateTargets() {
        foreach (var editor in _aggregateTargets) {
            editor.Dispose();
        }
        _aggregateTargets.Clear();
        _pendingEdits.Clear();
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
        OnPropertyChanged(nameof(FontPlaceholder));
        foreach (var editor in _aggregateTargets) {
            editor.RefreshLocalization();
        }
        SizeEditor?.RefreshLocalization();
        ColorEditor?.RefreshLocalization();
    }

    public void Dispose() {
        DisposeAggregateTargets();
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

    private bool CanApplyBold(bool bold) {
        return IsFontEditable && (_aggregateTargets.Count > 0
            ? _aggregateTargets.All(editor => editor.CanApplyBold(bold))
            : bold == IsBold || FindStyle(bold, IsItalic, bold ? 700 : 400) is not null);
    }

    private bool CanApplyItalic(bool italic) {
        return IsFontEditable && (_aggregateTargets.Count > 0
            ? _aggregateTargets.All(editor => editor.CanApplyItalic(italic))
            : italic == IsItalic || FindStyle(IsBold, italic, PreferredStyleWeight) is not null);
    }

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
        NotifyFontState();
    }

    private void NotifyFontState() {
        OnPropertyChanged(nameof(SelectedFont));
        OnPropertyChanged(nameof(SelectedFamily));
        OnPropertyChanged(nameof(IsCurrentFontUnavailable));
        OnPropertyChanged(nameof(CurrentFaceName));
        OnPropertyChanged(nameof(IsBold));
        OnPropertyChanged(nameof(IsItalic));
        OnPropertyChanged(nameof(IsFontMixed));
        OnPropertyChanged(nameof(IsBoldMixed));
        OnPropertyChanged(nameof(IsItalicMixed));
        OnPropertyChanged(nameof(FontPlaceholder));
        OnPropertyChanged(nameof(BoldState));
        OnPropertyChanged(nameof(ItalicState));
        OnPropertyChanged(nameof(IsSyntheticItalic));
        OnPropertyChanged(nameof(IsSyntheticBold));
        OnPropertyChanged(nameof(CanToggleBold));
        OnPropertyChanged(nameof(CanToggleItalic));
        OnPropertyChanged(nameof(CanSelectFontFamily));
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
