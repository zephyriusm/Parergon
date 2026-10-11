using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Localization;
using Parergon.App.Services.WatermarkEditing;

namespace Parergon.App.ViewModels;

/// <summary>
/// Content Inspector. The section owns one draft spanning all InfoBars;
/// the desktop UI commits valid edits after a short typing debounce.
/// </summary>
public sealed class ContentSectionEditorViewModel : ViewModelBase, IDisposable {
    private static readonly TimeSpan CommitDebounce = TimeSpan.FromMilliseconds(75);

    private readonly Func<ContentSectionDraft, ContentSectionEditResult> _apply;
    private readonly Action _discardDraft;
    private readonly Action? _resetSection;
    private readonly Action<WatermarkPropertyTarget?>? _selectionChanged;
    private readonly Action? _selectionChanging;
    private readonly ILocalizationService _localizationService;
    private readonly IFontFallbackHintService? _fontFallbackHintService;
    private readonly DispatcherTimer _autoApplyTimer;
    private bool _isAutoApplyEnabled;
    private bool _isVisible;
    private bool _isExpanded = true;
    private bool _isDirty;
    private bool _canReset;
    private bool _isTextStyleEditorOpen;
    private bool _isApplyToPopupOpen;
    private string? _error;
    private WatermarkPropertyTarget? _selectedContentTarget;
    private IReadOnlyList<WatermarkPropertyTarget> _selectedContentTargets = [];
    private IReadOnlyList<SeparatorOptionViewModel> _separatorOptions = [];
    private SeparatorOptionViewModel? _selectedSeparator;
    private SeparatorOptionViewModel? _mixedSeparatorOption;
    private string _customSeparator = " · ";
    private bool _isSeparatorMixed;
    private bool _isApplyingSeparator;

    public ContentSectionEditorViewModel(
        Func<ContentSectionDraft, ContentSectionEditResult> apply,
        Action discardDraft,
        Action<WatermarkPropertyTarget?>? selectionChanged = null,
        Action? resetSection = null,
        ILocalizationService? localizationService = null,
        Action? selectionChanging = null,
        IFontFallbackHintService? fontFallbackHintService = null) {
        _apply = apply ?? throw new ArgumentNullException(nameof(apply));
        _discardDraft = discardDraft ?? throw new ArgumentNullException(nameof(discardDraft));
        _resetSection = resetSection;
        _selectionChanged = selectionChanged;
        _selectionChanging = selectionChanging;
        _localizationService = localizationService ?? LocalizationService.English;
        _fontFallbackHintService = fontFallbackHintService;
        _autoApplyTimer = new DispatcherTimer { Interval = CommitDebounce };
        _autoApplyTimer.Tick += OnAutoApplyTimerTick;
        ApplyCommand = new RelayCommand(ApplyDraft, () => CanApply);
        DiscardDraftCommand = new RelayCommand(DiscardDraft, () => CanDiscard);
        ResetCommand = new RelayCommand(ResetContentSection, () => CanReset);
    }

    public ObservableCollection<ContentInfoBarEditorViewModel> InfoBars { get; } = [];

    public RelayCommand ApplyCommand { get; }

    public RelayCommand DiscardDraftCommand { get; }

    public RelayCommand ResetCommand { get; }

    public RelayCommand CancelCommand => DiscardDraftCommand;

    public WatermarkPropertyTarget? SelectedContentTarget {
        get => _selectedContentTarget;
        private set => SetProperty(ref _selectedContentTarget, value);
    }

    public ContentSlotEditorViewModel? SelectedSlot => InfoBars
        .SelectMany(static infoBar => infoBar.Slots)
        .FirstOrDefault(slot => slot.Target == SelectedContentTarget);

    public bool HasSelectedSlot => SelectedSlot is not null;

    public IReadOnlyList<ContentSlotEditorViewModel> ApplyToOptions => InfoBars
        .SelectMany(static infoBar => infoBar.Slots)
        .ToArray();

    public IReadOnlyList<WatermarkPropertyTarget> SelectedContentTargets => _selectedContentTargets;

    public string SelectionSummary => _localizationService.Format(
        "Content_SelectedCountFormat", SelectedContentTargets.Count);

    public bool IsApplyToPopupOpen {
        get => _isApplyToPopupOpen;
        set => SetProperty(ref _isApplyToPopupOpen, value);
    }

    public IReadOnlyList<ContentSlotEditorViewModel> SelectedSlots => ApplyToOptions
        .Where(slot => _selectedContentTargets.Contains(slot.Target))
        .ToArray();

    public IReadOnlyList<SeparatorOptionViewModel> SeparatorOptions => _separatorOptions;

    public bool IsSeparatorMixed => _isSeparatorMixed;

    public bool IsSeparatorEditorVisible => SelectedSlots is { Count: > 0 } slots
        && slots.All(static slot => slot.IsSeparatorEditorVisible);

    public bool IsSeparatorEditable => IsSeparatorEditorVisible
        && SelectedSlots.All(static slot => slot.IsEditable);

    public bool IsCustomSeparatorVisible => IsSeparatorEditorVisible
        && !IsSeparatorMixed && SelectedSeparator?.IsCustom == true;

    public SeparatorOptionViewModel? SelectedSeparator {
        get => _selectedSeparator;
        set {
            // Rebuilding ComboBox items emits null and stale selections. Mixed is display-only.
            if (!IsSeparatorEditable || value is null || !SeparatorOptions.Contains(value)
                || ReferenceEquals(value, _mixedSeparatorOption)
                || ReferenceEquals(value, _selectedSeparator)) {
                return;
            }

            ApplySeparator(value.IsCustom
                ? new SeparatorOverride(SeparatorOverrideMode.Explicit, CustomSeparator)
                : value.Override, value.IsCustom);
        }
    }

    public string CustomSeparator {
        get => _customSeparator;
        set {
            if (string.Equals(_customSeparator, value, StringComparison.Ordinal)) {
                return;
            }

            SetProperty(ref _customSeparator, value);
            if (IsCustomSeparatorVisible && IsSeparatorEditable) {
                ApplySeparator(new SeparatorOverride(SeparatorOverrideMode.Explicit, value), isCustom: true);
            }
        }
    }

    public bool IsVisible {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    public bool IsExpanded {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public bool IsDirty {
        get => _isDirty;
        private set {
            if (SetProperty(ref _isDirty, value)) {
                OnPropertyChanged(nameof(CanApply));
                OnPropertyChanged(nameof(CanDiscard));
                ApplyCommand.NotifyCanExecuteChanged();
                DiscardDraftCommand.NotifyCanExecuteChanged();
                OnPropertyChanged(nameof(CanReset));
                ResetCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool CanApply => IsVisible && IsDirty;

    public bool CanDiscard => IsVisible && IsDirty;

    public bool CanCancel => CanDiscard;

    public bool CanReset => IsVisible && (_canReset || IsDirty) && _resetSection is not null;

    public void EnableAutoApply() {
        if (_isAutoApplyEnabled) {
            return;
        }

        _isAutoApplyEnabled = true;
        ScheduleAutoApply();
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

    internal static string FormatSeparator(
        string value,
        ILocalizationService? localizationService = null) {
        var localizer = localizationService ?? LocalizationService.English;
        return value switch {
            " " => localizer.Get("Separator_Space", "Space"),
            "" => localizer.Get("Separator_None", "None"),
            _ => value.Trim(),
        };
    }

    public void Configure(
        WatermarkTemplate? template,
        EffectiveTemplate? effectiveTemplate,
        RuntimeTemplateOverrides runtimeOverrides,
        ResolvedCapabilitySet capabilities,
        bool resetSelection = false) {
        ArgumentNullException.ThrowIfNull(runtimeOverrides);
        ArgumentNullException.ThrowIfNull(capabilities);
        _autoApplyTimer.Stop();
        if (resetSelection || template is null || effectiveTemplate is null) {
            IsApplyToPopupOpen = false;
        }

        var previousSelection = resetSelection ? null : SelectedContentTarget;
        WatermarkPropertyTarget[] previousSelections = resetSelection ? [] : SelectedContentTargets.ToArray();
        var reopenTextStyleEditor = !resetSelection && _isTextStyleEditorOpen;
        DisposeInfoBars();
        Error = null;
        IsDirty = false;
        IsVisible = false;
        if (template is null || effectiveTemplate is null) {
            _isTextStyleEditorOpen = false;
            UpdateResetAvailability(null, runtimeOverrides);
            SetSelectedContentTarget(null);
            return;
        }

        foreach (var infoBar in template.InfoBars) {
            var targets = EnumerateTargets(infoBar).ToArray();
            if (targets.Length == 0) {
                continue;
            }

            var infoBarOverride = runtimeOverrides.InfoBars.SingleOrDefault(candidate =>
                string.Equals(candidate.InfoBarId, infoBar.Id, StringComparison.Ordinal));
            var group = new ContentInfoBarEditorViewModel(
                Humanize(infoBar.Id),
                infoBar.Id,
                infoBarOverride?.DefaultSeparatorOverride
                    ?? new SeparatorOverride(SeparatorOverrideMode.Inherit),
                ContentSeparatorPolicyResolver.ResolveDefaultSeparator(
                    infoBar,
                    infoBarOverride),
                MarkDirty,
                _localizationService);

            foreach (var target in targets) {
                var effective = FindEffectiveContent(effectiveTemplate, target.Target);
                if (effective is null || target.Target.DefaultContent is null) {
                    continue;
                }

                var sourceCapability = FindSourceCapability(capabilities, target.Target);
                var enabledCapability = FindEnabledCapability(capabilities, target.Target);
                var slotOverride = FindSlotOverride(infoBarOverride, target.Target);
                var separator = ContentSeparatorPolicyResolver.ResolveSlotPolicyForInspector(
                    infoBar,
                    target.Target.DefaultContent,
                    infoBarOverride,
                    slotOverride?.SeparatorOverride);
                var mode = ContentSeparatorPolicyResolver.ResolveContentMode(
                    slotOverride?.ContentMode,
                    slotOverride?.ContentOverride,
                    target.Target.DefaultContent);
                var slot = new ContentSlotEditorViewModel(
                    ResolveDisplayName(target, sourceCapability),
                    new WatermarkPropertyTarget(
                        target.Target.InfoBarId,
                        target.Target.ItemId,
                        target.Target.CombinationItemId,
                        target.Target.LeafId),
                    sourceCapability,
                    enabledCapability,
                    target.Target.DefaultContent,
                    effective.Content,
                    effective.IsActive,
                    target.Target.IsOptional == true,
                    mode,
                    separator,
                    ContentSeparatorPolicyResolver.ResolveDefaultSeparator(
                        infoBar,
                        infoBarOverride),
                    MarkDirty,
                    SelectContentTarget,
                    _localizationService,
                    selectionControlsActive: template.Overlays.Any(overlay =>
                        overlay.ContentLayout == OverlayContentLayout.ParameterLines
                        && string.Equals(overlay.InfoBarId, infoBar.Id, StringComparison.Ordinal)),
                    toggleApplyTo: ToggleContentTarget,
                    font: effective.Font,
                    fontFallbackHintService: _fontFallbackHintService);
                group.Slots.Add(slot);
            }

            if (group.Slots.Count > 0) {
                InfoBars.Add(group);
            }
            else {
                group.Dispose();
            }
        }

        var showGroupNames = InfoBars.Count > 1;
        foreach (var infoBar in InfoBars) {
            infoBar.IsGroupNameVisible = showGroupNames;
        }

        var slots = InfoBars
            .SelectMany(static infoBar => infoBar.Slots)
            .ToArray();
        var hasVisibleTextStyleCapability = slots.Any(slot =>
            HasVisibleTextStyleCapability(capabilities, slot.Target));
        var selectedSlot = slots.FirstOrDefault(slot => previousSelection is not null
                && slot.Target == previousSelection)
            ?? (hasVisibleTextStyleCapability
                ? slots.FirstOrDefault(slot => HasVisibleTextStyleCapability(capabilities, slot.Target))
                : slots.FirstOrDefault());
        var validSelections = slots.Where(slot => previousSelections.Contains(slot.Target))
            .Select(static slot => slot.Target)
            .ToArray();
        SetSelectedContentTargets(validSelections.Length > 0
            ? validSelections
            : selectedSlot is null ? [] : [selectedSlot.Target], selectedSlot?.Target);
        OnPropertyChanged(nameof(ApplyToOptions));
        _isTextStyleEditorOpen = reopenTextStyleEditor && selectedSlot is not null;
        IsVisible = InfoBars.Count > 0;
        UpdateResetAvailability(template, runtimeOverrides);
        ApplyCommand.NotifyCanExecuteChanged();
        DiscardDraftCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
    }

    public ContentEditorSessionState CaptureSessionState() {
        return new ContentEditorSessionState {
            Draft = IsDirty ? BuildDraft() : null,
            SelectedTarget = SelectedContentTarget is null ? null : SelectedContentTarget with { },
            SelectedTargets = SelectedContentTargets.Select(target => target with { }).ToList(),
            IsTextStyleEditorOpen = _isTextStyleEditorOpen,
            Error = Error,
            InfoBars = InfoBars.Select(static infoBar => infoBar.CaptureSessionState()).ToList(),
        };
    }

    /// <summary>
    /// Restore after Configure has rebuilt the editor from the entry's applied
    /// configuration. Draft values deliberately bypass validation and callbacks.
    /// </summary>
    public void RestoreSessionState(ContentEditorSessionState state) {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Draft is { } draft) {
            if (draft.InfoBars.Count != InfoBars.Count
                || draft.InfoBars.Any(group => !InfoBars.Any(infoBar =>
                    infoBar.InfoBarId == group.InfoBarId
                    && infoBar.Slots.Count == group.Slots.Count
                    && group.Slots.All(slot => infoBar.Slots.Any(candidate =>
                        candidate.Target == slot.Target))))) {
                throw new ArgumentException(
                    "The content draft does not match the configured template.",
                    nameof(state));
            }

            foreach (var infoBar in InfoBars) {
                infoBar.RestoreDraft(draft.InfoBars.Single(group =>
                    group.InfoBarId == infoBar.InfoBarId));
            }
        }

        foreach (var infoBar in InfoBars) {
            infoBar.RestoreSessionState(state.InfoBars.SingleOrDefault(group =>
                group.InfoBarId == infoBar.InfoBarId));
        }

        if (state.SelectedTargets is { Count: > 0 } selectedTargets) {
            var validTargets = selectedTargets.Where(target => ApplyToOptions.Any(slot => slot.Target == target)).ToArray();
            if (validTargets.Length > 0) {
                SetSelectedContentTargets(validTargets, state.SelectedTarget);
            }
        }
        else if (state.SelectedTarget is not null) {
            SetSelectedContentTarget(state.SelectedTarget);
        }

        _isTextStyleEditorOpen = state.IsTextStyleEditorOpen && SelectedContentTarget is not null;
        foreach (var slot in InfoBars.SelectMany(static infoBar => infoBar.Slots)) {
            slot.IsTextStyleEditorOpen = _isTextStyleEditorOpen && slot.IsSelected;
        }

        IsDirty = state.Draft is not null;
        Error = state.Error;
        RefreshSeparatorEditor();
        ScheduleAutoApply();
    }

    public void SetError(string error, WatermarkPropertyTarget? target = null) {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        if (target is not null) {
            foreach (var infoBar in InfoBars) {
                var slot = infoBar.Slots.FirstOrDefault(candidate => candidate.Target == target);
                if (slot is not null) {
                    slot.SetError(error);
                    break;
                }
            }
        }

        Error = error;
    }

    public void RefreshLocalization() {
        Error = null;
        OnPropertyChanged(nameof(SelectionSummary));
        foreach (var infoBar in InfoBars) {
            infoBar.RefreshLocalization();
        }

        RefreshSeparatorEditor();
    }

    public void Dispose() {
        _autoApplyTimer.Stop();
        _autoApplyTimer.Tick -= OnAutoApplyTimerTick;
        IsApplyToPopupOpen = false;
        DisposeInfoBars();
        _isTextStyleEditorOpen = false;
        SetSelectedContentTarget(null, notify: false);
        IsVisible = false;
    }

    public void SelectContentTarget(WatermarkPropertyTarget? target) {
        IsApplyToPopupOpen = false;
        if ((target != SelectedContentTarget || SelectedContentTargets.Count > 1)
            && (target is null || InfoBars.SelectMany(static infoBar => infoBar.Slots).Any(slot => slot.Target == target))) {
            _selectionChanging?.Invoke();
        }

        _isTextStyleEditorOpen = false;
        foreach (var slot in InfoBars.SelectMany(static infoBar => infoBar.Slots)) {
            slot.CloseTextStyleEditor();
        }

        SetSelectedContentTarget(target);
    }

    public void ToggleContentTarget(WatermarkPropertyTarget target) {
        ArgumentNullException.ThrowIfNull(target);
        if (!ApplyToOptions.Any(slot => slot.Target == target)) {
            return;
        }

        var targets = SelectedContentTargets.ToList();
        if (targets.Contains(target)) {
            if (targets.Count == 1) {
                // A ToggleButton has already toggled locally; keep its OneWay highlight in sync.
                ApplyToOptions.Single(slot => slot.Target == target).SetSelected(true, notifyUnchanged: true);
                return;
            }

            targets.Remove(target);
        }
        else {
            targets.Add(target);
        }

        _selectionChanging?.Invoke();
        _isTextStyleEditorOpen = false;
        foreach (var slot in ApplyToOptions) {
            slot.CloseTextStyleEditor();
        }

        SetSelectedContentTargets(targets, SelectedContentTarget);
    }

    public void UpdateResetAvailability(
        WatermarkTemplate? template,
        RuntimeTemplateOverrides currentOverrides) {
        ArgumentNullException.ThrowIfNull(currentOverrides);
        var canReset = template is not null
            && ContentSectionEditService.HasContentSectionOverrides(
                template,
                currentOverrides);
        SetProperty(ref _canReset, canReset);
        OnPropertyChanged(nameof(CanReset));

        ResetCommand.NotifyCanExecuteChanged();
    }

    public void OpenTextStyleEditor(WatermarkPropertyTarget target) {
        ArgumentNullException.ThrowIfNull(target);
        SelectContentTarget(target);
        var selectedSlot = InfoBars
            .SelectMany(static infoBar => infoBar.Slots)
            .FirstOrDefault(slot => slot.Target == target);
        if (selectedSlot?.TextStyleEditor is null) {
            return;
        }

        _isTextStyleEditorOpen = true;
        foreach (var slot in InfoBars.SelectMany(static infoBar => infoBar.Slots)) {
            slot.IsTextStyleEditorOpen = slot.Target == target;
        }
    }

    internal void SetTextStyleEditor(TypographyTargetEditorViewModel? editor) {
        if (editor is null) {
            _isTextStyleEditorOpen = false;
        }

        foreach (var slot in InfoBars.SelectMany(static infoBar => infoBar.Slots)) {
            var slotEditor = editor is not null && slot.Target == editor.Target
                ? editor
                : null;
            slot.SetTextStyleEditor(slotEditor);
            if (slotEditor is not null && _isTextStyleEditorOpen && slot.IsSelected) {
                slot.IsTextStyleEditorOpen = true;
            }
        }
    }

    internal void MarkDirty() {
        if (_isApplyingSeparator) {
            return;
        }

        Error = null;
        foreach (var infoBar in InfoBars) {
            infoBar.ClearError();
            foreach (var slot in infoBar.Slots) {
                slot.ClearError();
            }
        }

        IsDirty = true;
        RefreshSeparatorEditor();
        ScheduleAutoApply();
    }

    private void ScheduleAutoApply() {
        if (!_isAutoApplyEnabled || !IsDirty || !IsVisible) {
            return;
        }

        _autoApplyTimer.Stop();
        _autoApplyTimer.Start();
    }

    private void OnAutoApplyTimerTick(object? sender, EventArgs e) {
        _autoApplyTimer.Stop();
        ApplyDraft();
    }

    private ContentSectionDraft BuildDraft() {
        return new ContentSectionDraft {
            InfoBars = InfoBars
                .Select(static infoBar => infoBar.BuildDraft())
                .ToList(),
        };
    }

    private void ApplyDraft() {
        _autoApplyTimer.Stop();
        if (!CanApply) {
            return;
        }

        var result = _apply(BuildDraft());
        switch (result.Status) {
            case ContentSectionEditStatus.NoChange:
                IsDirty = false;
                Error = null;
                break;
            case ContentSectionEditStatus.ValidationFailed:
                SetError(result.Error!, result.ErrorTarget);
                break;
            case ContentSectionEditStatus.Committed:
                // Keep the current editors and their focus after the live commit.
                IsDirty = false;
                Error = null;
                break;
        }
    }

    private void DiscardDraft() {
        _autoApplyTimer.Stop();
        if (!CanDiscard) {
            return;
        }

        _discardDraft();
    }

    private void ResetContentSection() {
        _autoApplyTimer.Stop();
        if (!CanReset) {
            return;
        }

        _resetSection!();
    }

    private void DisposeInfoBars() {
        foreach (var infoBar in InfoBars) {
            infoBar.Dispose();
        }

        InfoBars.Clear();
        OnPropertyChanged(nameof(ApplyToOptions));
    }

    private void SetSelectedContentTarget(
        WatermarkPropertyTarget? target,
        bool notify = true) {
        if (target is not null
            && !InfoBars
                .SelectMany(static infoBar => infoBar.Slots)
                .Any(slot => slot.Target == target)) {
            return;
        }

        SetSelectedContentTargets(target is null ? [] : [target], target, notify);
    }

    private void SetSelectedContentTargets(
        IEnumerable<WatermarkPropertyTarget> targets,
        WatermarkPropertyTarget? primaryTarget,
        bool notify = true) {
        var requested = targets.ToHashSet();
        var selected = ApplyToOptions.Where(slot => requested.Contains(slot.Target))
            .Select(static slot => slot.Target)
            .ToArray();
        var primary = primaryTarget is not null && selected.Contains(primaryTarget)
            ? primaryTarget
            : selected.FirstOrDefault();
        var changed = SelectedContentTarget != primary
            || !SelectedContentTargets.SequenceEqual(selected);
        _selectedContentTargets = selected;
        SelectedContentTarget = primary;
        if (selected.Length == 0) {
            IsApplyToPopupOpen = false;
        }
        foreach (var slot in ApplyToOptions) {
            slot.SetSelected(selected.Contains(slot.Target));
        }

        OnPropertyChanged(nameof(SelectedContentTargets));
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(SelectedSlots));
        OnPropertyChanged(nameof(SelectedSlot));
        OnPropertyChanged(nameof(HasSelectedSlot));
        RefreshSeparatorEditor();

        if (changed && notify) {
            _selectionChanged?.Invoke(primary);
        }
    }

    private void RefreshSeparatorEditor() {
        var slots = SelectedSlots;
        var first = slots.FirstOrDefault();
        var defaultSeparator = first?.DefaultSeparator ?? " ";
        var sameDefaults = slots.All(slot => string.Equals(
            slot.DefaultSeparator, defaultSeparator, StringComparison.Ordinal));
        var policy = first?.SeparatorPolicy;
        _isSeparatorMixed = policy is not null && slots.Any(slot =>
            slot.SeparatorPolicy != policy
            || !string.Equals(slot.EffectiveSeparator, first!.EffectiveSeparator, StringComparison.Ordinal));
        if (!_isSeparatorMixed && first is not null) {
            _customSeparator = first.CustomSeparator;
        }

        var options = SeparatorOptionViewModel.CreateOptions(defaultSeparator, _customSeparator, _localizationService)
            .ToList();
        if (!sameDefaults) {
            options[0].DisplayName = _localizationService.Format(
                "Content_DefaultFormat", _localizationService.Get("Inspector_Mixed", "Mixed"));
        }

        _mixedSeparatorOption = _isSeparatorMixed
            ? new SeparatorOptionViewModel(
                _localizationService.Get("Inspector_Mixed", "Mixed"),
                new SeparatorOverride(SeparatorOverrideMode.Inherit))
            : null;
        if (_mixedSeparatorOption is not null) {
            options.Insert(0, _mixedSeparatorOption);
        }

        _separatorOptions = options;
        OnPropertyChanged(nameof(SeparatorOptions));
        _selectedSeparator = _mixedSeparatorOption ?? (policy is null
            ? null
            : slots.All(static slot => slot.SelectedSeparator?.IsCustom == true)
                ? options.Single(static option => option.IsCustom)
                : options.FirstOrDefault(option => !option.IsCustom && option.Override == policy)
                ?? options.Single(static option => option.IsCustom));
        OnPropertyChanged(nameof(SelectedSeparator));
        OnPropertyChanged(nameof(CustomSeparator));
        OnPropertyChanged(nameof(IsSeparatorMixed));
        OnPropertyChanged(nameof(IsSeparatorEditorVisible));
        OnPropertyChanged(nameof(IsSeparatorEditable));
        OnPropertyChanged(nameof(IsCustomSeparatorVisible));
    }

    private void ApplySeparator(SeparatorOverride policy, bool isCustom) {
        _isApplyingSeparator = true;
        try {
            foreach (var slot in SelectedSlots) {
                var option = isCustom
                    ? slot.SeparatorOptions.Single(static option => option.IsCustom)
                    : slot.SeparatorOptions.FirstOrDefault(option => !option.IsCustom && option.Override == policy);
                if (option is null) {
                    continue;
                }

                slot.SelectedSeparator = option;
                if (isCustom) {
                    slot.CustomSeparator = policy.Value!;
                }
            }
        }
        finally {
            _isApplyingSeparator = false;
        }

        MarkDirty();
    }

    private static IEnumerable<ContentTargetDefinition> EnumerateTargets(InfoBar infoBar) {
        foreach (var item in infoBar.Items) {
            switch (item) {
                case TextInfoBarItem text:
                    yield return new ContentTargetDefinition(new WatermarkCapabilityTarget {
                        Kind = CapabilityTargetKind.InfoBarItem,
                        InfoBarId = infoBar.Id,
                        ItemId = text.Id,
                        ItemKind = CapabilityItemKind.Text,
                        DefaultContent = TextContentUtilities.Clone(text.Content),
                        DefaultActive = text.Active,
                        IsOptional = text.Optional,
                    });
                    break;
                case CombinationInfoBarItem combination:
                    foreach (var leaf in combination.Items.OfType<CombinationTextInfoBarItem>()) {
                        yield return new ContentTargetDefinition(new WatermarkCapabilityTarget {
                            Kind = CapabilityTargetKind.InfoBarItem,
                            InfoBarId = infoBar.Id,
                            CombinationItemId = combination.Id,
                            LeafId = leaf.Id,
                            ItemKind = CapabilityItemKind.Text,
                            DefaultContent = TextContentUtilities.Clone(leaf.Content),
                            DefaultActive = true,
                            IsOptional = false,
                        });
                    }

                    break;
            }
        }
    }

    private static string ResolveDisplayName(
        ContentTargetDefinition target,
        ResolvedCapability? sourceCapability) {
        return !string.IsNullOrWhiteSpace(sourceCapability?.DisplayName)
            ? sourceCapability.DisplayName!
            : Humanize(target.Target.ItemId ?? target.Target.LeafId ?? "content");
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

    private static ResolvedCapability? FindSourceCapability(
        ResolvedCapabilitySet capabilities,
        WatermarkCapabilityTarget target) {
        return capabilities.FirstOrDefault(capability =>
            capability.PropertyKey is ContentSourceKey
            && capability.Target is not null
            && MatchesTarget(capability.Target, target));
    }

    private static ResolvedCapability? FindEnabledCapability(
        ResolvedCapabilitySet capabilities,
        WatermarkCapabilityTarget target) {
        return capabilities.FirstOrDefault(capability =>
            capability.PropertyKey is ContentEnabledKey
            && capability.Target is not null
            && MatchesTarget(capability.Target, target));
    }

    private static bool HasVisibleTextStyleCapability(
        ResolvedCapabilitySet capabilities,
        WatermarkPropertyTarget target) {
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

    private static EffectiveContentTarget? FindEffectiveContent(
        EffectiveTemplate effectiveTemplate,
        WatermarkCapabilityTarget target) {
        var infoBar = effectiveTemplate.InfoBars.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, target.InfoBarId, StringComparison.Ordinal));
        if (infoBar is null) {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(target.ItemId)) {
            var item = infoBar.Items
                .OfType<EffectiveTextInfoBarItem>()
                .FirstOrDefault(candidate => string.Equals(candidate.Id, target.ItemId, StringComparison.Ordinal));
            return item is null ? null : new EffectiveContentTarget(item.Content, item.IsActive, item.Font);
        }

        var combination = infoBar.Items
            .OfType<EffectiveCombinationInfoBarItem>()
            .FirstOrDefault(candidate => string.Equals(candidate.Id, target.CombinationItemId, StringComparison.Ordinal));
        var leaf = combination?.Items.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, target.LeafId, StringComparison.Ordinal));
        return leaf is null ? null : new EffectiveContentTarget(leaf.Content, true, leaf.Font);
    }

    private static InfoBarRuntimeOverride? FindInfoBarOverride(
        RuntimeTemplateOverrides runtimeOverrides,
        string infoBarId) {
        return runtimeOverrides.InfoBars.SingleOrDefault(infoBar =>
            string.Equals(infoBar.InfoBarId, infoBarId, StringComparison.Ordinal));
    }

    private static ContentRuntimeOverride? FindSlotOverride(
        InfoBarRuntimeOverride? infoBarOverride,
        WatermarkCapabilityTarget target) {
        if (infoBarOverride is null) {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(target.ItemId)) {
            var item = infoBarOverride.Items.SingleOrDefault(candidate =>
                string.Equals(candidate.ItemId, target.ItemId, StringComparison.Ordinal));
            return item is null
                ? null
                : new ContentRuntimeOverride(item.ContentOverride, item.ContentMode, item.SeparatorOverride);
        }

        var leaf = infoBarOverride.Leaves.SingleOrDefault(candidate =>
            string.Equals(candidate.CombinationItemId, target.CombinationItemId, StringComparison.Ordinal)
            && string.Equals(candidate.LeafId, target.LeafId, StringComparison.Ordinal));
        return leaf is null
            ? null
            : new ContentRuntimeOverride(leaf.ContentOverride, leaf.ContentMode, leaf.SeparatorOverride);
    }

    private sealed record ContentTargetDefinition(WatermarkCapabilityTarget Target);

    private sealed record EffectiveContentTarget(TextContent Content, bool IsActive, FontSpec Font);

    private sealed record ContentRuntimeOverride(
        TextContent? ContentOverride,
        ContentMode? ContentMode,
        SeparatorOverride? SeparatorOverride);
}

public sealed class ContentInfoBarEditorViewModel : ViewModelBase, IDisposable {
    private readonly Action _changed;
    private readonly string _templateDefaultSeparator;
    private readonly ILocalizationService _localizationService;
    private readonly string _sourceDisplayName;
    private string _displayName;
    private SeparatorOptionViewModel? _selectedDefaultSeparator;
    private SeparatorOverride _defaultSeparator;
    private string _customDefaultSeparator = " · ";
    private string? _error;

    public ContentInfoBarEditorViewModel(
        string displayName,
        string infoBarId,
        SeparatorOverride defaultSeparator,
        string effectiveDefaultSeparator,
        Action changed,
        ILocalizationService? localizationService = null) {
        _sourceDisplayName = displayName ?? throw new ArgumentNullException(nameof(displayName));
        _localizationService = localizationService ?? LocalizationService.English;
        InfoBarId = infoBarId ?? throw new ArgumentNullException(nameof(infoBarId));
        _displayName = LocalizedDisplayNames.InfoBar(
            _localizationService,
            InfoBarId,
            _sourceDisplayName);
        _templateDefaultSeparator = effectiveDefaultSeparator
            ?? throw new ArgumentNullException(nameof(effectiveDefaultSeparator));
        if (defaultSeparator.Mode == SeparatorOverrideMode.Explicit
            && !string.IsNullOrEmpty(defaultSeparator.Value)) {
            _customDefaultSeparator = defaultSeparator.Value;
        }
        _defaultSeparator = ContentSeparatorPolicyResolver.Clone(defaultSeparator);
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        DefaultSeparatorOptions = CreateSeparatorOptions(_customDefaultSeparator);
        DefaultSeparatorOptions[0].DisplayName =
            _localizationService.Format(
                "Content_TemplateDefaultFormat",
                ContentSectionEditorViewModel.FormatSeparator(
                    effectiveDefaultSeparator,
                    _localizationService));
        _selectedDefaultSeparator = SelectSeparatorOption(DefaultSeparatorOptions, _defaultSeparator);
    }

    public string DisplayName {
        get => _displayName;
        private set => SetProperty(ref _displayName, value);
    }

    public string InfoBarId { get; }

    public bool IsGroupNameVisible { get; set; }

    public ObservableCollection<ContentSlotEditorViewModel> Slots { get; } = [];

    public bool IsDefaultSeparatorEditable => Slots.Any(static slot => slot.IsEditable);

    public IReadOnlyList<SeparatorOptionViewModel> DefaultSeparatorOptions { get; private set; }

    public SeparatorOptionViewModel? SelectedDefaultSeparator {
        get => _selectedDefaultSeparator;
        set {
            if (!IsDefaultSeparatorEditable) {
                return;
            }

            if (!SetProperty(ref _selectedDefaultSeparator, value) || value is null) {
                OnPropertyChanged(nameof(IsCustomDefaultSeparatorVisible));
                return;
            }

            _defaultSeparator = ContentSeparatorPolicyResolver.Clone(
                value.IsCustom
                    ? new SeparatorOverride(
                        SeparatorOverrideMode.Explicit,
                        CustomDefaultSeparator)
                    : value.Override);
            OnPropertyChanged(nameof(IsCustomDefaultSeparatorVisible));
            UpdateSlotDefaults(ResolveEffectiveDefault());
            _changed();
        }
    }

    public string CustomDefaultSeparator {
        get => _customDefaultSeparator;
        set {
            if (!SetProperty(ref _customDefaultSeparator, value)
                || !IsCustomDefaultSeparatorVisible
                || !IsDefaultSeparatorEditable) {
                return;
            }

            _defaultSeparator = new SeparatorOverride(
                SeparatorOverrideMode.Explicit,
                value);
            UpdateSlotDefaults(ResolveEffectiveDefault());
            _changed();
        }
    }

    public bool IsCustomDefaultSeparatorVisible =>
        SelectedDefaultSeparator?.IsCustom == true;

    public string? Error {
        get => _error;
        private set {
            if (SetProperty(ref _error, value)) {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    public void SetError(string error) {
        Error = error;
    }

    internal void ClearError() {
        Error = null;
    }

    public void RefreshLocalization() {
        DisplayName = LocalizedDisplayNames.InfoBar(
            _localizationService,
            InfoBarId,
            _sourceDisplayName);
        Error = null;
        DefaultSeparatorOptions = CreateSeparatorOptions(_customDefaultSeparator);
        DefaultSeparatorOptions[0].DisplayName = _localizationService.Format(
            "Content_TemplateDefaultFormat",
            ContentSectionEditorViewModel.FormatSeparator(
                _templateDefaultSeparator,
                _localizationService));
        _selectedDefaultSeparator = SelectSeparatorOption(
            DefaultSeparatorOptions,
            _defaultSeparator);
        OnPropertyChanged(nameof(DefaultSeparatorOptions));
        OnPropertyChanged(nameof(SelectedDefaultSeparator));
        foreach (var slot in Slots) {
            slot.RefreshLocalization();
        }
    }

    public ContentInfoBarDraft BuildDraft() {
        return new ContentInfoBarDraft {
            InfoBarId = InfoBarId,
            DisplayName = DisplayName,
            DefaultSeparator = ContentSeparatorPolicyResolver.Clone(_defaultSeparator),
            Slots = Slots.Select(static slot => slot.BuildDraft()).ToList(),
        };
    }

    internal ContentInfoBarSessionState CaptureSessionState() {
        return new ContentInfoBarSessionState {
            InfoBarId = InfoBarId,
            Error = Error,
            CustomDefaultSeparator = CustomDefaultSeparator,
            IsCustomDefaultSeparatorSelected = IsCustomDefaultSeparatorVisible,
            Slots = Slots.Select(static slot => slot.CaptureSessionState()).ToList(),
        };
    }

    internal void RestoreDraft(ContentInfoBarDraft draft) {
        _defaultSeparator = ContentSeparatorPolicyResolver.Clone(draft.DefaultSeparator);
        if (_defaultSeparator.Mode == SeparatorOverrideMode.Explicit) {
            _customDefaultSeparator = _defaultSeparator.Value ?? string.Empty;
        }

        foreach (var slot in Slots) {
            slot.RestoreDraft(draft.Slots.Single(candidate => candidate.Target == slot.Target));
        }

        UpdateSlotDefaults(ResolveEffectiveDefault());
    }

    internal void RestoreSessionState(ContentInfoBarSessionState? state) {
        Error = state?.Error;
        _customDefaultSeparator = state?.CustomDefaultSeparator ?? _customDefaultSeparator;
        DefaultSeparatorOptions = CreateSeparatorOptions(_customDefaultSeparator);
        DefaultSeparatorOptions[0].DisplayName = _localizationService.Format(
            "Content_TemplateDefaultFormat",
            ContentSectionEditorViewModel.FormatSeparator(_templateDefaultSeparator, _localizationService));
        _selectedDefaultSeparator = state?.IsCustomDefaultSeparatorSelected == true
            ? DefaultSeparatorOptions.Single(static option => option.IsCustom)
            : SelectSeparatorOption(DefaultSeparatorOptions, _defaultSeparator);
        OnPropertyChanged(nameof(DefaultSeparatorOptions));
        OnPropertyChanged(nameof(SelectedDefaultSeparator));
        OnPropertyChanged(nameof(CustomDefaultSeparator));
        OnPropertyChanged(nameof(IsCustomDefaultSeparatorVisible));
        foreach (var slot in Slots) {
            slot.RestoreSessionState(state?.Slots.SingleOrDefault(candidate => candidate.Target == slot.Target));
        }
    }

    public void Dispose() {
        foreach (var slot in Slots) {
            slot.Dispose();
        }

        Slots.Clear();
    }

    public void UpdateSlotDefaults(string effectiveDefaultSeparator) {
        foreach (var slot in Slots) {
            slot.UpdateDefaultSeparator(effectiveDefaultSeparator);
        }
    }

    private string ResolveEffectiveDefault() {
        return _defaultSeparator.Mode switch {
            SeparatorOverrideMode.Explicit => _defaultSeparator.Value!,
            SeparatorOverrideMode.None => string.Empty,
            _ => _templateDefaultSeparator,
        };
    }

    private IReadOnlyList<SeparatorOptionViewModel> CreateSeparatorOptions(
        string customValue) {
        return SeparatorOptionViewModel.CreateOptions(
            _templateDefaultSeparator,
            customValue,
            _localizationService);
    }

    private static SeparatorOptionViewModel SelectSeparatorOption(
        IReadOnlyList<SeparatorOptionViewModel> options,
        SeparatorOverride policy) {
        var match = options.FirstOrDefault(option =>
            option.Override.Mode == policy.Mode
            && string.Equals(option.Override.Value, policy.Value, StringComparison.Ordinal)
            && (!option.IsCustom || policy.Mode == SeparatorOverrideMode.Explicit));
        return match ?? options[0];
    }
}

public sealed class ContentSlotEditorViewModel : ViewModelBase, IDisposable {
    private const int MaxVisibleTokenCount = 3;

    private readonly Action _changed;
    private readonly Action<WatermarkPropertyTarget> _select;
    private readonly ILocalizationService _localizationService;
    private readonly FontSpec? _font;
    private readonly IFontFallbackHintService? _fontFallbackHintService;
    private readonly string _sourceDisplayName;
    private readonly ResolvedCapability? _sourceCapability;
    private readonly ResolvedCapability? _enabledCapability;
    private readonly TextContent _defaultContent;
    private readonly ContentMode _defaultMode;
    private readonly bool _defaultActive;
    private readonly bool _selectionControlsActive;
    private string _effectiveDefaultSeparator;
    private string _displayName;
    private ContentMode _contentMode;
    private SeparatorOverride _separator;
    private SeparatorOptionViewModel? _selectedSeparator;
    private string _customSeparator;
    private bool _isActive;
    private bool _isTokenPickerOpen;
    private bool _isAdvancedEditorVisible;
    private bool _isSelected;
    private bool _isTextStyleEditorOpen;
    private TypographyTargetEditorViewModel? _textStyleEditor;
    private string? _error;

    public ContentSlotEditorViewModel(
        string displayName,
        WatermarkPropertyTarget target,
        ResolvedCapability? sourceCapability,
        ResolvedCapability? enabledCapability,
        TextContent defaultContent,
        TextContent content,
        bool isActive,
        bool isOptional,
        ContentMode contentMode,
        SeparatorOverride separator,
        string defaultSeparator,
        Action changed,
        Action<WatermarkPropertyTarget>? select = null,
        ILocalizationService? localizationService = null,
        bool selectionControlsActive = false,
        Action<WatermarkPropertyTarget>? toggleApplyTo = null,
        FontSpec? font = null,
        IFontFallbackHintService? fontFallbackHintService = null) {
        _sourceDisplayName = displayName ?? throw new ArgumentNullException(nameof(displayName));
        _localizationService = localizationService ?? LocalizationService.English;
        _font = font;
        _fontFallbackHintService = fontFallbackHintService;
        _displayName = LocalizedDisplayNames.Capability(
            _localizationService,
            _sourceDisplayName);
        Target = target ?? throw new ArgumentNullException(nameof(target));
        _sourceCapability = sourceCapability;
        _enabledCapability = enabledCapability;
        _defaultContent = TextContentUtilities.Clone(defaultContent);
        _defaultMode = ContentSeparatorPolicyResolver.ResolveContentMode(null, null, defaultContent);
        _defaultActive = isActive;
        _effectiveDefaultSeparator = defaultSeparator;
        _contentMode = contentMode;
        _separator = ContentSeparatorPolicyResolver.Clone(separator);
        _customSeparator = separator.Mode == SeparatorOverrideMode.Explicit
            ? separator.Value!
            : " · ";
        _isActive = isActive;
        IsOptional = isOptional;
        _selectionControlsActive = selectionControlsActive && CanDisable;
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        _select = select ?? (_ => { });
        ClearAllCommand = new RelayCommand(ClearAll, () => IsEditable && HasTokens);
        ResetCommand = new RelayCommand(ResetToTemplateDefault, () => CanReset);
        SelectCommand = new RelayCommand(() => _select(Target));
        ToggleApplyToCommand = new RelayCommand(() => (toggleApplyTo ?? _select)(Target));
        Tokens = new ObservableCollection<ContentDraftTokenViewModel>(
            content.Segments.Select(CreateToken));
        SeparatorOptions = CreateSeparatorOptions(defaultSeparator, _customSeparator);
        _selectedSeparator = SelectSeparatorOption(SeparatorOptions, separator);
        RebuildPickerOptions();
        RefreshTokenState();
    }

    public string DisplayName {
        get => _displayName;
        private set => SetProperty(ref _displayName, value);
    }

    public WatermarkPropertyTarget Target { get; }

    public bool IsSelected {
        get => _isSelected;
        private set => SetProperty(ref _isSelected, value);
    }

    public TypographyTargetEditorViewModel? TextStyleEditor {
        get => _textStyleEditor;
        private set => SetProperty(ref _textStyleEditor, value);
    }

    public bool IsTextStyleEditorOpen {
        get => _isTextStyleEditorOpen;
        set {
            if (value && TextStyleEditor is null) {
                return;
            }

            SetProperty(ref _isTextStyleEditorOpen, value);
        }
    }

    public bool IsOptional { get; }

    public bool IsRequired => !IsOptional;

    public ObservableCollection<ContentDraftTokenViewModel> Tokens { get; }

    public ObservableCollection<ContentPickerItemViewModel> PickerOptions { get; } = [];

    public IReadOnlyList<SeparatorOptionViewModel> SeparatorOptions { get; private set; }

    public bool IsEditable => _sourceCapability is { Mode: CapabilityMode.Editable }
        && (_sourceCapability.Editable ?? true);

    public bool CanDisable => IsOptional
        && _sourceCapability?.AllowDisable == true
        && _enabledCapability is { Mode: CapabilityMode.Editable };

    public bool HasEnabledEditor => CanDisable && !_selectionControlsActive;

    public bool IsActive {
        get => _isActive;
        set {
            if (!CanDisable && !value) {
                return;
            }

            if (SetProperty(ref _isActive, value)) {
                RefreshTokenState();
                _changed();
            }
        }
    }

    public string ActiveDisplayName => IsActive
        ? _localizationService.Get("Content_Enabled", "Enabled")
        : _localizationService.Get("Content_Disabled", "Disabled");

    public SeparatorOptionViewModel? SelectedSeparator {
        get => _selectedSeparator;
        set {
            // ComboBox briefly clears selection when ItemsSource or the selected slot changes.
            if (!IsEditable || value is null || !SeparatorOptions.Contains(value)) {
                return;
            }

            if (!SetProperty(ref _selectedSeparator, value)) {
                OnPropertyChanged(nameof(IsCustomSeparatorVisible));
                return;
            }

            _separator = ContentSeparatorPolicyResolver.Clone(value.Override);
            OnPropertyChanged(nameof(IsCustomSeparatorVisible));
            _changed();
        }
    }

    public string CustomSeparator {
        get => _customSeparator;
        set {
            if (!SetProperty(ref _customSeparator, value)
                || !IsCustomSeparatorVisible
                || !IsEditable) {
                return;
            }

            _separator = new SeparatorOverride(SeparatorOverrideMode.Explicit, value);
            _changed();
        }
    }

    public bool IsSeparatorEditorVisible => !_selectionControlsActive;

    internal SeparatorOverride SeparatorPolicy => _separator;

    internal string DefaultSeparator => _effectiveDefaultSeparator;

    internal string EffectiveSeparator => _separator.Mode switch {
        SeparatorOverrideMode.Inherit => _effectiveDefaultSeparator,
        SeparatorOverrideMode.None => string.Empty,
        _ => _separator.Value ?? string.Empty,
    };

    public bool IsCustomSeparatorVisible => IsSeparatorEditorVisible
        && SelectedSeparator?.IsCustom == true;

    public bool IsTokenPickerOpen {
        get => _isTokenPickerOpen;
        set => SetProperty(ref _isTokenPickerOpen, value);
    }

    public bool IsAdvancedEditorVisible {
        get => _isAdvancedEditorVisible;
        set {
            if (SetProperty(ref _isAdvancedEditorVisible, value)) {
                OnPropertyChanged(nameof(IsSimpleCustomTextVisible));
                OnPropertyChanged(nameof(SimpleCustomText));
                RefreshFontFallbackHintProperties();
            }
        }
    }

    public bool HasTokens => Tokens.Count > 0;

    public bool IsEmpty => !HasTokens;

    public bool HasOverflow => Tokens.Count > MaxVisibleTokenCount;

    public int HiddenTokenCount => Math.Max(0, Tokens.Count - MaxVisibleTokenCount);

    public string OverflowLabel => $"+{HiddenTokenCount}";

    public IReadOnlyList<ContentDraftTokenViewModel> VisibleTokens =>
        Tokens.Skip(Math.Max(0, Tokens.Count - MaxVisibleTokenCount)).ToArray();

    public string EmptyPlaceholder => IsActive
        ? _localizationService.Get("Content_SelectContent", "Select content...")
        : _localizationService.Get("Content_Disabled", "Disabled");

    public string SummaryText => IsEmpty
        ? EmptyPlaceholder
        : string.Join(" · ", Tokens.Select(static token => token.SummaryName));

    public bool IsSimpleCustomTextVisible => _contentMode == ContentMode.Custom
        && !IsAdvancedEditorVisible
        && Tokens.Count == 1
        && Tokens[0].IsLiteral;

    public string SimpleCustomText {
        get => IsSimpleCustomTextVisible ? Tokens[0].LiteralValue : string.Empty;
        set {
            if (!IsSimpleCustomTextVisible) {
                return;
            }

            Tokens[0].LiteralValue = value;
        }
    }

    public string? SimpleCustomTextFontFallbackHint => IsSimpleCustomTextVisible
        ? Tokens[0].FontFallbackHint
        : null;

    public bool HasSimpleCustomTextFontFallbackHint => !string.IsNullOrWhiteSpace(
        SimpleCustomTextFontFallbackHint);

    public bool IsReadOnly => !IsEditable;

    public bool CanReset => IsEditable
        && (_contentMode != _defaultMode
            || !TextContentUtilities.AreTokensEqual(
                new TextContent { Segments = Tokens.Select(static token => token.BuildSegment()).ToList() },
                _defaultContent)
            || !AreSeparatorsEqual(_separator, new SeparatorOverride(SeparatorOverrideMode.Inherit))
            || _isActive != _defaultActive);

    public RelayCommand ClearAllCommand { get; }

    public RelayCommand ResetCommand { get; }

    public RelayCommand SelectCommand { get; }

    public RelayCommand ToggleApplyToCommand { get; }

    public string? Error {
        get => _error;
        private set {
            if (SetProperty(ref _error, value)) {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    public void SetError(string error) {
        Error = error;
    }

    internal void ClearError() {
        Error = null;
    }

    public void RefreshLocalization() {
        DisplayName = LocalizedDisplayNames.Capability(
            _localizationService,
            _sourceDisplayName);
        Error = null;
        UpdateDefaultSeparator(_effectiveDefaultSeparator);
        foreach (var token in Tokens) {
            token.RefreshLocalization();
        }

        RebuildPickerOptions();
        TextStyleEditor?.RefreshLocalization();
        OnPropertyChanged(nameof(ActiveDisplayName));
        OnPropertyChanged(nameof(EmptyPlaceholder));
        OnPropertyChanged(nameof(SummaryText));
    }

    internal void SetSelected(bool selected, bool notifyUnchanged = false) {
        if (notifyUnchanged && IsSelected == selected) {
            OnPropertyChanged(nameof(IsSelected));
            return;
        }

        IsSelected = selected;
    }

    internal void SetTextStyleEditor(TypographyTargetEditorViewModel? editor) {
        if (editor is not null && editor.Target != Target) {
            editor = null;
        }

        TextStyleEditor = editor;
        if (editor is null) {
            IsTextStyleEditorOpen = false;
        }
    }

    internal void CloseTextStyleEditor() {
        IsTextStyleEditorOpen = false;
    }

    public ContentSlotDraft BuildDraft() {
        return new ContentSlotDraft {
            Target = Target,
            Content = new TextContent {
                Segments = Tokens.Select(static token => token.BuildSegment()).ToList(),
            },
            Mode = _contentMode,
            Separator = ContentSeparatorPolicyResolver.Clone(_separator),
            IsActive = _isActive,
        };
    }

    internal ContentSlotSessionState CaptureSessionState() {
        return new ContentSlotSessionState {
            Target = Target with { },
            Error = Error,
            CustomSeparator = CustomSeparator,
            IsCustomSeparatorSelected = IsCustomSeparatorVisible,
            IsAdvancedEditorVisible = IsAdvancedEditorVisible,
        };
    }

    internal void RestoreDraft(ContentSlotDraft draft) {
        DisposeTokensOnly();
        foreach (var segment in draft.Content.Segments) {
            Tokens.Add(CreateToken(segment));
        }

        _contentMode = draft.Mode;
        _separator = ContentSeparatorPolicyResolver.Clone(draft.Separator);
        if (_separator.Mode == SeparatorOverrideMode.Explicit) {
            _customSeparator = _separator.Value ?? string.Empty;
        }

        _isActive = draft.IsActive;
        OnPropertyChanged(nameof(IsActive));
        RefreshTokenState();
        RebuildPickerOptions();
    }

    internal void RestoreSessionState(ContentSlotSessionState? state) {
        Error = state?.Error;
        _customSeparator = state?.CustomSeparator ?? _customSeparator;
        IsAdvancedEditorVisible = state?.IsAdvancedEditorVisible == true;
        UpdateDefaultSeparator(_effectiveDefaultSeparator);
        if (state?.IsCustomSeparatorSelected == true) {
            _selectedSeparator = SeparatorOptions.Single(static option => option.IsCustom);
            OnPropertyChanged(nameof(SelectedSeparator));
        }

        OnPropertyChanged(nameof(CustomSeparator));
        OnPropertyChanged(nameof(IsCustomSeparatorVisible));
        RefreshTokenState();
    }

    public void UpdateDefaultSeparator(string defaultSeparator) {
        _effectiveDefaultSeparator = defaultSeparator;
        SeparatorOptions = CreateSeparatorOptions(defaultSeparator, _customSeparator);
        OnPropertyChanged(nameof(SeparatorOptions));
        _selectedSeparator = SelectSeparatorOption(SeparatorOptions, _separator);
        OnPropertyChanged(nameof(SelectedSeparator));
    }

    public void ToggleField(string source) {
        if (!IsEditable || !CanUseMetadataField(source)) {
            return;
        }

        var matching = Tokens
            .Where(token => token.IsMetadata
                && string.Equals(token.Source, source, StringComparison.Ordinal))
            .ToArray();
        foreach (var token in matching) {
            token.Dispose();
            Tokens.Remove(token);
        }

        if (matching.Length == 0) {
            Tokens.Add(CreateToken(new MetadataField {
                Priority = 1000,
                Source = source,
                DateFormat = string.Equals(
                    source,
                    MetadataFieldNames.CaptureDateTimeOriginal,
                    StringComparison.Ordinal)
                    ? Tokens.FirstOrDefault(static token => token.IsCaptureDate)?.DateFormat
                        ?? "yyyy-MM-dd HH:mm"
                    : null,
            }));
        }

        SynchronizeSelectionActiveState();
        RefreshTokenState();
        RebuildPickerOptions();
        _changed();
    }

    public void ApplyOption(ContentPickerItemViewModel option) {
        if (!IsEditable) {
            return;
        }

        switch (option.Kind) {
            case ContentPickerItemKind.Field:
                ToggleField(option.Value!);
                break;
            case ContentPickerItemKind.Preset:
                ReplaceWithPreset(option.Preset!);
                break;
            case ContentPickerItemKind.CustomText:
                ReplaceWithCustomText();
                break;
            case ContentPickerItemKind.CustomTemplate:
                _contentMode = ContentMode.Custom;
                IsAdvancedEditorVisible = true;
                RefreshTokenState();
                _changed();
                break;
        }

        IsTokenPickerOpen = false;
    }

    public void RemoveToken(ContentDraftTokenViewModel token) {
        if (!IsEditable
            || (Tokens.Count <= 1 && !_selectionControlsActive)
            || !Tokens.Remove(token)) {
            return;
        }

        token.Dispose();
        SynchronizeSelectionActiveState();
        RefreshTokenState();
        RebuildPickerOptions();
        _changed();
    }

    public void MoveToken(ContentDraftTokenViewModel token, int delta) {
        if (!IsEditable) {
            return;
        }

        var index = Tokens.IndexOf(token);
        var nextIndex = index + delta;
        if (index < 0 || nextIndex < 0 || nextIndex >= Tokens.Count) {
            return;
        }

        Tokens.Move(index, nextIndex);
        RefreshTokenState();
        RebuildPickerOptions();
        _changed();
    }

    public void Dispose() {
        foreach (var token in Tokens) {
            token.Dispose();
        }

        foreach (var option in PickerOptions) {
            option.Dispose();
        }

        Tokens.Clear();
        PickerOptions.Clear();
    }

    private void ClearAll() {
        if (!IsEditable) {
            return;
        }

        foreach (var token in Tokens) {
            token.Dispose();
        }

        Tokens.Clear();
        SynchronizeSelectionActiveState();
        RefreshTokenState();
        RebuildPickerOptions();
        _changed();
    }

    private void ResetToTemplateDefault() {
        if (!IsEditable) {
            return;
        }

        foreach (var token in Tokens) {
            token.Dispose();
        }

        Tokens.Clear();
        foreach (var segment in _defaultContent.Segments) {
            Tokens.Add(CreateToken(segment));
        }
        _contentMode = _defaultMode;
        _separator = new SeparatorOverride(SeparatorOverrideMode.Inherit);
        _selectedSeparator = SelectSeparatorOption(SeparatorOptions, _separator);
        _isActive = _defaultActive;
        SynchronizeSelectionActiveState();
        IsAdvancedEditorVisible = false;
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(SelectedSeparator));
        RefreshTokenState();
        RebuildPickerOptions();
        _changed();
    }

    private void ReplaceWithPreset(ContentPresetDefinition preset) {
        var dateFormat = Tokens.FirstOrDefault(static token => token.IsCaptureDate)?.DateFormat
            ?? "yyyy-MM-dd HH:mm";
        DisposeTokensOnly();
        foreach (var source in preset.Fields) {
            Tokens.Add(CreateToken(new MetadataField {
                Priority = 1000 - Tokens.Count,
                Source = source,
                DateFormat = string.Equals(
                    source,
                    MetadataFieldNames.CaptureDateTimeOriginal,
                    StringComparison.Ordinal)
                    ? dateFormat
                    : null,
            }));
        }

        _contentMode = ContentMode.Standard;
        IsAdvancedEditorVisible = false;
        RefreshTokenState();
        RebuildPickerOptions();
        _changed();
    }

    private void ReplaceWithCustomText() {
        DisposeTokensOnly();
        Tokens.Add(CreateToken(new LiteralText {
            Priority = 1000,
            Value = string.Empty,
        }));
        _contentMode = ContentMode.Custom;
        IsAdvancedEditorVisible = false;
        RefreshTokenState();
        RebuildPickerOptions();
        _changed();
    }

    private ContentDraftTokenViewModel CreateToken(TextSegment segment) {
        return new ContentDraftTokenViewModel(
            segment,
            RemoveToken,
            MoveToken,
            OnTokenChanged,
            _localizationService,
            _font,
            _fontFallbackHintService,
            RefreshFontFallbackHintProperties);
    }

    private void RefreshFontFallbackHintProperties() {
        OnPropertyChanged(nameof(SimpleCustomTextFontFallbackHint));
        OnPropertyChanged(nameof(HasSimpleCustomTextFontFallbackHint));
    }

    private void OnTokenChanged() {
        RefreshTokenState();
        RebuildPickerOptions();
        _changed();
    }

    private void RefreshTokenState() {
        foreach (var token in Tokens) {
            token.IsEditable = IsEditable;
            token.CanDelete = IsEditable && (Tokens.Count > 1 || _selectionControlsActive);
            token.CanMoveUp = IsEditable && Tokens.IndexOf(token) > 0;
            token.CanMoveDown = IsEditable && Tokens.IndexOf(token) < Tokens.Count - 1;
        }

        OnPropertyChanged(nameof(HasTokens));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasOverflow));
        OnPropertyChanged(nameof(HiddenTokenCount));
        OnPropertyChanged(nameof(OverflowLabel));
        OnPropertyChanged(nameof(VisibleTokens));
        OnPropertyChanged(nameof(EmptyPlaceholder));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(IsSimpleCustomTextVisible));
        OnPropertyChanged(nameof(SimpleCustomText));
        RefreshFontFallbackHintProperties();
        OnPropertyChanged(nameof(IsReadOnly));
        OnPropertyChanged(nameof(CanReset));
        OnPropertyChanged(nameof(ActiveDisplayName));
        ClearAllCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
    }

    private void SynchronizeSelectionActiveState() {
        if (_selectionControlsActive && _isActive != HasTokens) {
            _isActive = HasTokens;
            OnPropertyChanged(nameof(IsActive));
        }
    }

    private void RebuildPickerOptions() {
        foreach (var option in PickerOptions) {
            option.Dispose();
        }

        PickerOptions.Clear();
        var allowMetadata = _sourceCapability?.AllowMetadataField
            ?? _sourceCapability?.AllowedContentSources?.Contains(ContentSourceKind.Metadata) == true;
        var allowedFields = _sourceCapability?.AllowedMetadataFields ?? MetadataFieldNames.All;
        if (allowMetadata) {
            foreach (var field in ContentFieldCatalog.All.Where(field =>
                         allowedFields.Contains(field.Source, StringComparer.Ordinal))) {
                var option = new ContentPickerItemViewModel(
                    field.Source,
                    LocalizedDisplayNames.ContentField(
                        _localizationService,
                        field.Source,
                        field.DisplayName),
                    _localizationService.Get("Content_CategoryFields", "Fields"),
                    ContentPickerItemKind.Field,
                    null,
                    () => ToggleField(field.Source),
                    null);
                option.SetSelected(Tokens.Any(token => token.IsMetadata
                    && string.Equals(token.Source, field.Source, StringComparison.Ordinal)));
                PickerOptions.Add(option);
            }
        }

        if (_sourceCapability?.AllowPreset == true) {
            foreach (var preset in ContentPresetCatalog.All) {
                PickerOptions.Add(new ContentPickerItemViewModel(
                    preset.Id,
                    LocalizedDisplayNames.ContentPreset(
                        _localizationService,
                        preset.Id,
                        preset.DisplayName),
                    _localizationService.Get("Content_CategoryPresets", "Presets"),
                    ContentPickerItemKind.Preset,
                    preset,
                    null,
                    () => ApplyOption(PickerOptions.First(option =>
                        option.Kind == ContentPickerItemKind.Preset
                        && option.Key == preset.Id))));
            }
        }

        if (_sourceCapability?.AllowCustomTemplate == true) {
            var allowLiteral = _sourceCapability.AllowLiteralText
                ?? _sourceCapability.AllowedContentSources?.Contains(ContentSourceKind.Text) == true;
            if (allowLiteral) {
                PickerOptions.Add(new ContentPickerItemViewModel(
                    "custom-text",
                    _localizationService.Get("Content_CustomTextOption", "Custom Text..."),
                    _localizationService.Get("Content_CategoryCustom", "Custom"),
                    ContentPickerItemKind.CustomText,
                    null,
                    null,
                    () => ApplyOption(PickerOptions.First(option =>
                        option.Kind == ContentPickerItemKind.CustomText))));
            }

            PickerOptions.Add(new ContentPickerItemViewModel(
                "custom-template",
                _localizationService.Get("Content_CustomTemplateOption", "Custom Template..."),
                _localizationService.Get("Content_CategoryCustom", "Custom"),
                ContentPickerItemKind.CustomTemplate,
                null,
                null,
                () => ApplyOption(PickerOptions.First(option =>
                    option.Kind == ContentPickerItemKind.CustomTemplate))));
        }
    }

    private void DisposeTokensOnly() {
        foreach (var token in Tokens) {
            token.Dispose();
        }

        Tokens.Clear();
    }

    private bool CanUseMetadataField(string source) {
        var allowed = _sourceCapability?.AllowedMetadataFields ?? MetadataFieldNames.All;
        return (_sourceCapability?.AllowMetadataField
                ?? _sourceCapability?.AllowedContentSources?.Contains(ContentSourceKind.Metadata) == true)
            && allowed.Contains(source, StringComparer.Ordinal);
    }

    private IReadOnlyList<SeparatorOptionViewModel> CreateSeparatorOptions(
        string defaultSeparator,
        string customValue) {
        return SeparatorOptionViewModel.CreateOptions(
            defaultSeparator,
            customValue,
            _localizationService);
    }

    private static SeparatorOptionViewModel SelectSeparatorOption(
        IReadOnlyList<SeparatorOptionViewModel> options,
        SeparatorOverride policy) {
        return options.FirstOrDefault(option =>
                   option.Override.Mode == policy.Mode
                   && string.Equals(option.Override.Value, policy.Value, StringComparison.Ordinal)
                   && !option.IsCustom)
               ?? options.First(option => option.IsCustom);
    }

    private static bool AreSeparatorsEqual(
        SeparatorOverride left,
        SeparatorOverride right) {
        return left.Mode == right.Mode
            && string.Equals(left.Value, right.Value, StringComparison.Ordinal);
    }
}

public sealed class ContentDraftTokenViewModel : ViewModelBase, IDisposable {
    private static readonly TimeSpan FontFallbackHintDebounce = TimeSpan.FromMilliseconds(120);

    private readonly string? _valueFormat;
    private readonly Action<ContentDraftTokenViewModel> _remove;
    private readonly Action<ContentDraftTokenViewModel, int> _move;
    private readonly Action _changed;
    private readonly ILocalizationService _localizationService;
    private readonly FontSpec? _font;
    private readonly IFontFallbackHintService? _fontFallbackHintService;
    private readonly Action? _fontFallbackHintChanged;
    private CancellationTokenSource? _fontFallbackHintCancellation;
    private string? _fontFallbackHint;
    private bool _isDisposed;
    private string _literalValue = string.Empty;
    private string _dateFormat = string.Empty;
    private bool _isEditable;
    private bool _canDelete;
    private bool _canMoveUp;
    private bool _canMoveDown;

    public ContentDraftTokenViewModel(
        TextSegment segment,
        Action<ContentDraftTokenViewModel> remove,
        Action<ContentDraftTokenViewModel, int> move,
        Action changed,
        ILocalizationService? localizationService = null,
        FontSpec? font = null,
        IFontFallbackHintService? fontFallbackHintService = null,
        Action? fontFallbackHintChanged = null) {
        _remove = remove ?? throw new ArgumentNullException(nameof(remove));
        _move = move ?? throw new ArgumentNullException(nameof(move));
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        _localizationService = localizationService ?? LocalizationService.English;
        _font = font;
        _fontFallbackHintService = fontFallbackHintService;
        _fontFallbackHintChanged = fontFallbackHintChanged;
        RemoveCommand = new RelayCommand(() => _remove(this));
        MoveUpCommand = new RelayCommand(() => _move(this, -1));
        MoveDownCommand = new RelayCommand(() => _move(this, 1));
        switch (segment) {
            case MetadataField metadata:
                Source = metadata.Source;
                _dateFormat = metadata.DateFormat ?? string.Empty;
                _valueFormat = metadata.ValueFormat;
                break;
            case LiteralText literal:
                IsLiteral = true;
                _literalValue = literal.Value;
                break;
            default:
                throw new NotSupportedException(
                    $"Text token type '{segment.GetType().Name}' is not supported by the Content Inspector.");
        }

        ScheduleFontFallbackHint();
    }

    public RelayCommand RemoveCommand { get; }

    public RelayCommand MoveUpCommand { get; }

    public RelayCommand MoveDownCommand { get; }

    public bool IsLiteral { get; }

    public bool IsMetadata => !IsLiteral;

    public string? Source { get; }

    public bool IsCaptureDate => string.Equals(
        Source,
        MetadataFieldNames.CaptureDateTimeOriginal,
        StringComparison.Ordinal);

    public string DisplayName => IsLiteral
        ? _localizationService.Get("Content_CustomText", "Custom Text")
        : ContentFieldCatalog.TryGet(Source!, out var definition) && definition is not null
            ? LocalizedDisplayNames.ContentField(
                _localizationService,
                definition.Source,
                definition.DisplayName)
            : _localizationService.Get("Content_Field", "Field");

    public string SummaryName => IsLiteral
        ? string.IsNullOrEmpty(LiteralValue)
            ? _localizationService.Get("Content_CustomText", "Custom Text")
            : LiteralValue
        : ContentFieldCatalog.TryGet(Source!, out var definition) && definition is not null
            ? LocalizedDisplayNames.ContentField(
                _localizationService,
                definition.Source,
                definition.SummaryName,
                summary: true)
            : _localizationService.Get("Content_Field", "Field");

    public string LiteralValue {
        get => _literalValue;
        set {
            if (SetProperty(ref _literalValue, value)) {
                OnPropertyChanged(nameof(SummaryName));
                ScheduleFontFallbackHint();
                _changed();
            }
        }
    }

    public string? FontFallbackHint {
        get => _fontFallbackHint;
        private set {
            if (SetProperty(ref _fontFallbackHint, value)) {
                OnPropertyChanged(nameof(HasFontFallbackHint));
                _fontFallbackHintChanged?.Invoke();
            }
        }
    }

    public bool HasFontFallbackHint => !string.IsNullOrWhiteSpace(FontFallbackHint);

    public string DateFormat {
        get => _dateFormat;
        set {
            if (SetProperty(ref _dateFormat, value)) {
                _changed();
            }
        }
    }

    public bool IsEditable {
        get => _isEditable;
        set => SetProperty(ref _isEditable, value);
    }

    public bool CanDelete {
        get => _canDelete;
        set => SetProperty(ref _canDelete, value);
    }

    public bool CanMoveUp {
        get => _canMoveUp;
        set => SetProperty(ref _canMoveUp, value);
    }

    public bool CanMoveDown {
        get => _canMoveDown;
        set => SetProperty(ref _canMoveDown, value);
    }

    public TextSegment BuildSegment() {
        if (IsLiteral) {
            return new LiteralText {
                Priority = 1000,
                Value = LiteralValue,
            };
        }

        return new MetadataField {
            Priority = 1000,
            Source = Source!,
            ValueFormat = _valueFormat,
            DateFormat = IsCaptureDate && !string.IsNullOrEmpty(DateFormat)
                ? DateFormat
                : null,
        };
    }

    public void RefreshLocalization() {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(SummaryName));
        ScheduleFontFallbackHint();
    }

    public void Dispose() {
        _isDisposed = true;
        _fontFallbackHintCancellation?.Cancel();
        _fontFallbackHintCancellation = null;
    }

    private void ScheduleFontFallbackHint() {
        _fontFallbackHintCancellation?.Cancel();
        _fontFallbackHintCancellation = null;
        FontFallbackHint = null;
        if (_isDisposed || !IsLiteral || string.IsNullOrWhiteSpace(LiteralValue)
            || _font is null || _fontFallbackHintService is null) {
            return;
        }

        var cancellation = new CancellationTokenSource();
        _fontFallbackHintCancellation = cancellation;
        _ = RefreshFontFallbackHintAsync(LiteralValue, cancellation);
    }

    private async Task RefreshFontFallbackHintAsync(string text, CancellationTokenSource cancellation) {
        try {
            await Task.Delay(FontFallbackHintDebounce, cancellation.Token);
            var hint = await _fontFallbackHintService!.GetHintAsync(_font!, text, cancellation.Token);
            if (!_isDisposed && !cancellation.IsCancellationRequested
                && ReferenceEquals(_fontFallbackHintCancellation, cancellation)) {
                FontFallbackHint = hint;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
        }
        catch (Exception) {
            if (!_isDisposed && !cancellation.IsCancellationRequested
                && ReferenceEquals(_fontFallbackHintCancellation, cancellation)) {
                FontFallbackHint = _localizationService.Get(
                    "Content_FontFallbackUnavailable", "Font fallback information is temporarily unavailable.");
            }
        }
        finally {
            if (ReferenceEquals(_fontFallbackHintCancellation, cancellation)) {
                _fontFallbackHintCancellation = null;
            }

            cancellation.Dispose();
        }
    }
}

public enum ContentPickerItemKind {
    Field,
    Preset,
    CustomText,
    CustomTemplate,
}

public sealed class ContentPickerItemViewModel : ViewModelBase, IDisposable {
    private readonly Action? _toggleField;
    private readonly Action? _action;
    private bool _isSelected;

    public ContentPickerItemViewModel(
        string key,
        string displayName,
        string category,
        ContentPickerItemKind kind,
        ContentPresetDefinition? preset,
        Action? toggleField,
        Action? action) {
        Key = key;
        DisplayName = displayName;
        Category = category;
        Kind = kind;
        Preset = preset;
        _toggleField = toggleField;
        _action = action;
        ToggleFieldCommand = new RelayCommand(() => _toggleField?.Invoke());
        ActionCommand = new RelayCommand(() => _action?.Invoke());
    }

    public string Key { get; }

    public string DisplayName { get; }

    public string Category { get; }

    public ContentPickerItemKind Kind { get; }

    public ContentPresetDefinition? Preset { get; }

    public string? Value => Kind == ContentPickerItemKind.Field ? Key : null;

    public bool IsField => Kind == ContentPickerItemKind.Field;

    public bool IsAction => !IsField;

    public bool IsSelected {
        get => _isSelected;
        set {
            if (SetProperty(ref _isSelected, value) && IsField) {
                _toggleField?.Invoke();
            }
        }
    }

    public RelayCommand ToggleFieldCommand { get; }

    public RelayCommand ActionCommand { get; }

    internal void SetSelected(bool value) {
        SetProperty(ref _isSelected, value);
    }

    public void Dispose() {
    }
}
