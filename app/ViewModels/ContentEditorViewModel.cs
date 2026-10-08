using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Watermark.App.Models.Images;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Models.WatermarkEditing;
using Watermark.App.Services.Localization;
using Watermark.App.Services.Templates;
using Watermark.App.Services.WatermarkEditing;

namespace Watermark.App.ViewModels;

/// <summary>
/// Capability-driven Content Inspector. The top level exposes stable Content
/// Slots and keeps every slot editor inline on the Content page.
/// </summary>
public sealed class ContentEditorViewModel : ViewModelBase, IDisposable {
    private readonly Action<PropertyEditCommand> _submit;
    private InfoBar? _defaultSeparatorInfoBar;
    private string? _defaultSeparatorInfoBarId;
    private bool _isVisible;
    private SeparatorOptionViewModel? _selectedDefaultSeparator;
    private string _customDefaultSeparator = " · ";
    private string? _defaultSeparatorError;

    public ContentEditorViewModel(Action<PropertyEditCommand> submit) {
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
    }

    public ObservableCollection<ContentItemEditorViewModel> Items { get; } = [];

    public IReadOnlyList<SeparatorOptionViewModel> DefaultSeparatorOptions { get; private set; } = [];

    public SeparatorOptionViewModel? SelectedDefaultSeparator {
        get => _selectedDefaultSeparator;
        set {
            if (!SetProperty(ref _selectedDefaultSeparator, value)
                || value is null
                || _defaultSeparatorInfoBarId is null) {
                OnPropertyChanged(nameof(IsCustomDefaultSeparatorVisible));
                return;
            }

            OnPropertyChanged(nameof(IsCustomDefaultSeparatorVisible));
            if (value.IsCustom) {
                SubmitDefaultSeparator(new SeparatorOverride(
                    SeparatorOverrideMode.Explicit,
                    CustomDefaultSeparator));
            }
            else {
                SubmitDefaultSeparator(value.Override);
            }
        }
    }

    public string CustomDefaultSeparator {
        get => _customDefaultSeparator;
        set {
            if (SetProperty(ref _customDefaultSeparator, value)
                && IsCustomDefaultSeparatorVisible) {
                SubmitDefaultSeparator(new SeparatorOverride(
                    SeparatorOverrideMode.Explicit,
                    value));
            }
        }
    }

    public bool IsCustomDefaultSeparatorVisible =>
        SelectedDefaultSeparator?.IsCustom == true;

    public bool IsVisible {
        get => _isVisible;
        private set {
            SetProperty(ref _isVisible, value);
        }
    }

    public string? DefaultSeparatorError {
        get => _defaultSeparatorError;
        private set {
            if (SetProperty(ref _defaultSeparatorError, value)) {
                OnPropertyChanged(nameof(HasDefaultSeparatorError));
            }
        }
    }

    public bool HasDefaultSeparatorError =>
        !string.IsNullOrWhiteSpace(DefaultSeparatorError);

    public void Configure(
        WatermarkTemplate? template,
        EffectiveTemplate? effectiveTemplate,
        RuntimeTemplateOverrides runtimeOverrides,
        ResolvedCapabilitySet capabilities) {
        ArgumentNullException.ThrowIfNull(runtimeOverrides);
        ArgumentNullException.ThrowIfNull(capabilities);

        DisposeItems();
        _defaultSeparatorInfoBar = null;
        _defaultSeparatorInfoBarId = null;
        DefaultSeparatorError = null;
        DefaultSeparatorOptions = [];
        _selectedDefaultSeparator = null;
        OnPropertyChanged(nameof(SelectedDefaultSeparator));
        OnPropertyChanged(nameof(DefaultSeparatorOptions));
        IsVisible = false;

        if (template is null || effectiveTemplate is null) {
            return;
        }

        var sourceCapabilities = capabilities
            .Where(capability => capability.PropertyKey is ContentSourceKey
                && capability.Mode != CapabilityMode.Hidden
                && capability.Target is {
                    Kind: CapabilityTargetKind.InfoBarItem,
                    ItemKind: CapabilityItemKind.Text,
                })
            .ToArray();
        foreach (var sourceCapability in sourceCapabilities) {
            var target = sourceCapability.Target!;
            var effectiveContent = FindContent(effectiveTemplate, target);
            var defaultContent = target.DefaultContent;
            var infoBar = template.InfoBars.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, target.InfoBarId, StringComparison.Ordinal));
            if (effectiveContent is null
                || defaultContent is null
                || infoBar is null) {
                continue;
            }

            _defaultSeparatorInfoBar ??= infoBar;
            _defaultSeparatorInfoBarId ??= infoBar.Id;
            var infoBarOverride = FindInfoBarOverride(runtimeOverrides, infoBar.Id);
            var slotOverride = FindSlotOverride(infoBarOverride, target);
            var contentMode = ContentSeparatorPolicyResolver.ResolveContentMode(
                slotOverride?.ContentMode,
                slotOverride?.ContentOverride,
                defaultContent);
            var separatorPolicy = ContentSeparatorPolicyResolver.ResolveSlotPolicyForInspector(
                infoBar,
                defaultContent,
                infoBarOverride,
                slotOverride?.SeparatorOverride);
            var defaultSeparator = ContentSeparatorPolicyResolver.ResolveDefaultSeparator(
                infoBar,
                infoBarOverride);
            var enabledCapability = capabilities.FirstOrDefault(capability =>
                capability.PropertyKey is ContentEnabledKey
                && capability.Mode != CapabilityMode.Hidden
                && capability.Target is not null
                && MatchesTarget(capability.Target, target));
            var identity = ToIdentity(target);
            var label = GetSlotLabel(target);
            Items.Add(new ContentItemEditorViewModel(
                label,
                identity,
                sourceCapability,
                enabledCapability,
                defaultContent,
                effectiveContent.Content,
                effectiveContent.IsActive,
                contentMode,
                separatorPolicy,
                slotOverride?.SeparatorOverride is not null,
                defaultSeparator,
                _submit));
        }

        if (_defaultSeparatorInfoBar is not null) {
            ConfigureDefaultSeparator(_defaultSeparatorInfoBar, runtimeOverrides);
        }

        IsVisible = Items.Count > 0;
    }

    public void SetError(WatermarkPropertyTarget target, string error) {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Items.FirstOrDefault(item => item.Target == target)?.SetError(error);
    }

    public void SetDefaultSeparatorError(string error) {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        DefaultSeparatorError = error;
    }

    public void Dispose() {
        DisposeItems();
        IsVisible = false;
    }

    private void ConfigureDefaultSeparator(
        InfoBar infoBar,
        RuntimeTemplateOverrides runtimeOverrides) {
        var infoBarOverride = FindInfoBarOverride(runtimeOverrides, infoBar.Id);
        var effectiveDefault = ContentSeparatorPolicyResolver.ResolveDefaultSeparator(
            infoBar,
            infoBarOverride);
        var explicitOverride = infoBarOverride?.DefaultSeparatorOverride;
        if (explicitOverride?.Mode == SeparatorOverrideMode.Explicit) {
            _customDefaultSeparator = explicitOverride.Value!;
        }

        DefaultSeparatorOptions = CreateSeparatorOptions(
            effectiveDefault,
            includeInherit: true,
            customValue: _customDefaultSeparator);
        DefaultSeparatorOptions[0].DisplayName =
            $"Default({FormatSeparator(ContentSeparatorPolicyResolver.GetTemplateDefaultSeparator(infoBar))})";
        _selectedDefaultSeparator = SelectSeparatorOption(
            DefaultSeparatorOptions,
            explicitOverride is null
                ? new SeparatorOverride(SeparatorOverrideMode.Inherit)
                : explicitOverride);
        OnPropertyChanged(nameof(DefaultSeparatorOptions));
        OnPropertyChanged(nameof(SelectedDefaultSeparator));
        OnPropertyChanged(nameof(IsCustomDefaultSeparatorVisible));
    }

    private void SubmitDefaultSeparator(SeparatorOverride separatorOverride) {
        if (_defaultSeparatorInfoBarId is null) {
            return;
        }

        var effectiveSeparator = separatorOverride.Mode switch {
            SeparatorOverrideMode.Explicit => separatorOverride.Value!,
            SeparatorOverrideMode.None => string.Empty,
            _ => ContentSeparatorPolicyResolver.GetTemplateDefaultSeparator(
                _defaultSeparatorInfoBar!),
        };
        foreach (var item in Items.Where(item =>
                     string.Equals(
                         item.Target.InfoBarId,
                         _defaultSeparatorInfoBarId,
                         StringComparison.Ordinal))) {
            item.UpdateDefaultSeparator(effectiveSeparator);
        }

        _submit(new PropertyEditCommand(
            new ContentDefaultSeparatorKey(),
            new ContentDefaultSeparatorValue(separatorOverride),
            new WatermarkPropertyTarget(_defaultSeparatorInfoBarId)));
    }

    private void DisposeItems() {
        foreach (var item in Items) {
            item.Dispose();
        }

        Items.Clear();
    }

    private static string GetSlotLabel(WatermarkCapabilityTarget target) {
        return target.ItemId switch {
            "lens-model" => "Primary",
            "camera-model" => "Secondary",
            "shooting-params" => "Details",
            "shoot-time" => "Caption",
            _ => "Content",
        };
    }

    private static EffectiveContentTarget? FindContent(
        EffectiveTemplate effectiveTemplate,
        WatermarkCapabilityTarget target) {
        var infoBar = effectiveTemplate.InfoBars.FirstOrDefault(infoBar =>
            string.Equals(infoBar.Id, target.InfoBarId, StringComparison.Ordinal));
        if (infoBar is null) {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(target.ItemId)) {
            var item = infoBar.Items
                .OfType<EffectiveTextInfoBarItem>()
                .FirstOrDefault(item => string.Equals(
                    item.Id,
                    target.ItemId,
                    StringComparison.Ordinal));
            return item is null
                ? null
                : new EffectiveContentTarget(item.Content, item.IsActive);
        }

        var combination = infoBar.Items
            .OfType<EffectiveCombinationInfoBarItem>()
            .FirstOrDefault(item => string.Equals(
                item.Id,
                target.CombinationItemId,
                StringComparison.Ordinal));
        var leaf = combination?.Items
            .FirstOrDefault(item => string.Equals(
                item.Id,
                target.LeafId,
                StringComparison.Ordinal));
        return leaf is null
            ? null
            : new EffectiveContentTarget(leaf.Content, true);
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
                : new ContentRuntimeOverride(
                    item.ContentOverride,
                    item.ContentMode,
                    item.SeparatorOverride);
        }

        var leaf = infoBarOverride.Leaves.SingleOrDefault(candidate =>
            string.Equals(candidate.CombinationItemId, target.CombinationItemId, StringComparison.Ordinal)
            && string.Equals(candidate.LeafId, target.LeafId, StringComparison.Ordinal));
        return leaf is null
            ? null
            : new ContentRuntimeOverride(
                leaf.ContentOverride,
                leaf.ContentMode,
                leaf.SeparatorOverride);
    }

    private static WatermarkPropertyTarget ToIdentity(WatermarkCapabilityTarget target) {
        return new WatermarkPropertyTarget(
            target.InfoBarId,
            target.ItemId,
            target.CombinationItemId,
            target.LeafId);
    }

    private static bool MatchesTarget(
        WatermarkCapabilityTarget left,
        WatermarkCapabilityTarget right) {
        return string.Equals(left.InfoBarId, right.InfoBarId, StringComparison.Ordinal)
            && string.Equals(left.ItemId, right.ItemId, StringComparison.Ordinal)
            && string.Equals(left.CombinationItemId, right.CombinationItemId, StringComparison.Ordinal)
            && string.Equals(left.LeafId, right.LeafId, StringComparison.Ordinal);
    }

    private static IReadOnlyList<SeparatorOptionViewModel> CreateSeparatorOptions(
        string effectiveDefault,
        bool includeInherit,
        string customValue) {
        var options = new List<SeparatorOptionViewModel>();
        if (includeInherit) {
            options.Add(new SeparatorOptionViewModel(
                "Default",
                new SeparatorOverride(SeparatorOverrideMode.Inherit)));
        }

        options.AddRange([
            new SeparatorOptionViewModel("·", new SeparatorOverride(SeparatorOverrideMode.Explicit, " · ")),
            new SeparatorOptionViewModel("•", new SeparatorOverride(SeparatorOverrideMode.Explicit, " • ")),
            new SeparatorOptionViewModel("/", new SeparatorOverride(SeparatorOverrideMode.Explicit, " / ")),
            new SeparatorOptionViewModel("|", new SeparatorOverride(SeparatorOverrideMode.Explicit, " | ")),
            new SeparatorOptionViewModel("-", new SeparatorOverride(SeparatorOverrideMode.Explicit, " - ")),
            new SeparatorOptionViewModel("—", new SeparatorOverride(SeparatorOverrideMode.Explicit, " — ")),
            new SeparatorOptionViewModel("+", new SeparatorOverride(SeparatorOverrideMode.Explicit, " + ")),
            new SeparatorOptionViewModel(",", new SeparatorOverride(SeparatorOverrideMode.Explicit, ", ")),
            new SeparatorOptionViewModel("Space", new SeparatorOverride(SeparatorOverrideMode.Explicit, " ")),
            new SeparatorOptionViewModel("None", new SeparatorOverride(SeparatorOverrideMode.None)),
            new SeparatorOptionViewModel(
                "Custom...",
                new SeparatorOverride(SeparatorOverrideMode.Explicit, customValue),
                isCustom: true),
        ]);
        return options;
    }

    internal static IReadOnlyList<SeparatorOptionViewModel> CreateSlotSeparatorOptions(
        string defaultSeparator,
        string customValue) {
        var options = CreateSeparatorOptions(defaultSeparator, includeInherit: true, customValue);
        options[0].DisplayName = $"Default ({FormatSeparator(defaultSeparator)})";
        return options;
    }

    internal static SeparatorOptionViewModel SelectSeparatorOption(
        IReadOnlyList<SeparatorOptionViewModel> options,
        SeparatorOverride policy) {
        if (policy.Mode == SeparatorOverrideMode.Inherit) {
            return options.First(option => option.Override.Mode == SeparatorOverrideMode.Inherit);
        }

        var match = options.FirstOrDefault(option =>
            option.Override.Mode == policy.Mode
            && string.Equals(option.Override.Value, policy.Value, StringComparison.Ordinal)
            && !option.IsCustom);
        if (match is not null) {
            return match;
        }

        return options.First(option => option.IsCustom);
    }

    internal static string FormatSeparator(string value) {
        return value switch {
            " " => "Space",
            "" => "None",
            _ => value.Trim(),
        };
    }

    private sealed record EffectiveContentTarget(TextContent Content, bool IsActive);

    private sealed record ContentRuntimeOverride(
        TextContent? ContentOverride,
        ContentMode? ContentMode,
        SeparatorOverride? SeparatorOverride);
}

public sealed class ContentItemEditorViewModel : ViewModelBase, IDisposable {
    private static readonly TimeSpan CommitDebounce = TimeSpan.FromMilliseconds(75);

    private readonly Action<PropertyEditCommand> _submit;
    private readonly DispatcherTimer _debounceTimer;
    private readonly ResolvedCapability _sourceCapability;
    private readonly ResolvedCapability? _enabledCapability;
    private readonly TextContent _defaultContent;
    private readonly ContentMode _defaultContentMode;
    private TextContent _committedContent;
    private ContentMode _contentMode;
    private SeparatorOverride _separatorPolicy;
    private bool _hasRuntimeSeparatorOverride;
    private ContentEditorOptionViewModel? _selectedOption;
    private SeparatorOptionViewModel? _selectedSeparator;
    private string _customSeparator;
    private bool _isActive;
    private bool _isDirty;
    private string? _error;

    public ContentItemEditorViewModel(
        string label,
        WatermarkPropertyTarget target,
        ResolvedCapability sourceCapability,
        ResolvedCapability? enabledCapability,
        TextContent defaultContent,
        TextContent content,
        bool isActive,
        ContentMode contentMode,
        SeparatorOverride separatorPolicy,
        bool hasRuntimeSeparatorOverride,
        string defaultSeparator,
        Action<PropertyEditCommand> submit) {
        Label = label ?? throw new ArgumentNullException(nameof(label));
        Target = target ?? throw new ArgumentNullException(nameof(target));
        _sourceCapability = sourceCapability ?? throw new ArgumentNullException(nameof(sourceCapability));
        _enabledCapability = enabledCapability;
        _defaultContent = TextContentUtilities.Clone(defaultContent);
        _defaultContentMode = ContentSeparatorPolicyResolver.ResolveContentMode(
            null,
            null,
            _defaultContent);
        _committedContent = TextContentUtilities.Clone(content);
        _contentMode = contentMode;
        _separatorPolicy = ContentSeparatorPolicyResolver.Clone(separatorPolicy);
        _hasRuntimeSeparatorOverride = hasRuntimeSeparatorOverride;
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _customSeparator = separatorPolicy.Mode == SeparatorOverrideMode.Explicit
            ? separatorPolicy.Value!
            : " · ";
        _debounceTimer = new DispatcherTimer { Interval = CommitDebounce };
        _debounceTimer.Tick += OnDebounceTimerTick;
        ResetCommand = new RelayCommand(ResetToTemplateDefault);
        Tokens = new ObservableCollection<ContentTokenEditorViewModel>(
            content.Segments.Select(segment => new ContentTokenEditorViewModel(
                segment,
                RemoveToken,
                MoveToken,
                OnTokenChanged)));
        RefreshTokenState();
        _isActive = isActive;
        SeparatorOptions = ContentEditorViewModel.CreateSlotSeparatorOptions(
            defaultSeparator,
            _customSeparator);
        _selectedSeparator = ContentEditorViewModel.SelectSeparatorOption(
            SeparatorOptions,
            separatorPolicy);
    }

    public string Label { get; }

    public WatermarkPropertyTarget Target { get; }

    public ObservableCollection<ContentTokenEditorViewModel> Tokens { get; }

    public IReadOnlyList<SeparatorOptionViewModel> SeparatorOptions { get; private set; }

    public IReadOnlyList<ContentEditorOptionViewModel> EditorOptions {
        get {
            var options = new List<ContentEditorOptionViewModel>();
            var allowMetadataField = _sourceCapability.AllowMetadataField
                ?? _sourceCapability.AllowedContentSources?.Contains(ContentSourceKind.Metadata) == true;
            if (allowMetadataField) {
                var allowedFields = _sourceCapability.AllowedMetadataFields
                    ?? MetadataFieldNames.All;
                options.AddRange(ContentFieldCatalog.All
                    .Where(fieldDefinition => allowedFields.Contains(fieldDefinition.Source, StringComparer.Ordinal))
                    .Select(fieldDefinition => new ContentEditorOptionViewModel(
                        fieldDefinition.DisplayName,
                        ContentEditorOptionKind.Field,
                        fieldDefinition.Source,
                        category: "Fields")));
            }

            if (_sourceCapability.AllowPreset == true) {
                options.AddRange(ContentPresetCatalog.All.Select(preset =>
                    new ContentEditorOptionViewModel(
                        preset.DisplayName,
                        ContentEditorOptionKind.Preset,
                        preset.Id,
                        preset,
                        category: "Presets")));
            }

            if (_sourceCapability.AllowCustomTemplate == true) {
                var allowLiteralText = _sourceCapability.AllowLiteralText
                    ?? _sourceCapability.AllowedContentSources?.Contains(ContentSourceKind.Text) == true;
                if (allowLiteralText) {
                    options.Add(new ContentEditorOptionViewModel(
                        "Custom Text",
                        ContentEditorOptionKind.CustomText,
                        category: "Custom"));
                }

                options.Add(new ContentEditorOptionViewModel(
                    "Custom Template",
                    ContentEditorOptionKind.CustomTemplate,
                    category: "Custom"));
            }

            return options;
        }
    }

    public ContentEditorOptionViewModel? SelectedOption {
        get => _selectedOption;
        set {
            if (!SetProperty(ref _selectedOption, value)
                || value is null
                || !IsEditable) {
                return;
            }

            ApplyOption(value);
            SelectedOption = null;
        }
    }

    public SeparatorOptionViewModel? SelectedSeparator {
        get => _selectedSeparator;
        set {
            if (!SetProperty(ref _selectedSeparator, value)
                || value is null
                || !IsEditable) {
                OnPropertyChanged(nameof(IsCustomSeparatorVisible));
                return;
            }

            _separatorPolicy = ContentSeparatorPolicyResolver.Clone(value.Override);
            _hasRuntimeSeparatorOverride = true;
            OnPropertyChanged(nameof(IsCustomSeparatorVisible));
            ScheduleContentCommit();
        }
    }

    public string CustomSeparator {
        get => _customSeparator;
        set {
            if (SetProperty(ref _customSeparator, value)
                && IsCustomSeparatorVisible) {
                _separatorPolicy = new SeparatorOverride(
                    SeparatorOverrideMode.Explicit,
                    value);
                ScheduleContentCommit();
            }
        }
    }

    public bool IsCustomSeparatorVisible => SelectedSeparator?.IsCustom == true;

    public void UpdateDefaultSeparator(string defaultSeparator) {
        SeparatorOptions = ContentEditorViewModel.CreateSlotSeparatorOptions(
            defaultSeparator,
            _customSeparator);
        _selectedSeparator = ContentEditorViewModel.SelectSeparatorOption(
            SeparatorOptions,
            _separatorPolicy);
        OnPropertyChanged(nameof(SeparatorOptions));
        OnPropertyChanged(nameof(SelectedSeparator));
    }

    public bool IsEditable => _sourceCapability.Mode == CapabilityMode.Editable
        && (_sourceCapability.Editable ?? true);

    public bool HasEnabledEditor =>
        (_sourceCapability.AllowDisable ?? _enabledCapability is { Mode: CapabilityMode.Editable })
        && _enabledCapability is { Mode: CapabilityMode.Editable };

    public bool IsActive {
        get => _isActive;
        set {
            if (!SetProperty(ref _isActive, value)
                || !HasEnabledEditor) {
                return;
            }

            _submit(new PropertyEditCommand(
                new ContentEnabledKey(),
                new BoolValue(value),
                Target));
        }
    }

    public string Description => string.Join(
        " · ",
        Tokens.Select(static token => token.SummaryName));

    public bool CanReset => IsEditable
        && (_contentMode != _defaultContentMode
            || !TextContentUtilities.AreTokensEqual(_committedContent, _defaultContent)
            || (_hasRuntimeSeparatorOverride
                && _separatorPolicy.Mode != SeparatorOverrideMode.Inherit));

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
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Error = error;
    }

    public void Dispose() {
        _debounceTimer.Stop();
        _debounceTimer.Tick -= OnDebounceTimerTick;
        foreach (var token in Tokens) {
            token.Dispose();
        }
    }

    private void ApplyOption(ContentEditorOptionViewModel option) {
        switch (option.Kind) {
            case ContentEditorOptionKind.Field:
                if (option.Value is not null) {
                    AddField(option.Value);
                }

                break;
            case ContentEditorOptionKind.Preset:
                if (option.Preset is not null) {
                    ReplaceWithPreset(option.Preset);
                }

                break;
            case ContentEditorOptionKind.CustomText:
                ReplaceWithCustomText();
                break;
            case ContentEditorOptionKind.CustomTemplate:
                _contentMode = ContentMode.Custom;
                OnPropertyChanged(nameof(CanReset));
                ScheduleContentCommit();
                break;
        }
    }

    private void AddField(string source) {
        var dateFormat = string.Equals(
            source,
            MetadataFieldNames.CaptureDateTimeOriginal,
            StringComparison.Ordinal)
            ? Tokens.FirstOrDefault(static token => token.IsCaptureDate)?.DateFormat
                ?? "yyyy-MM-dd HH:mm"
            : null;
        Tokens.Add(new ContentTokenEditorViewModel(
            new MetadataField {
                Priority = 1000 - Tokens.Count,
                Source = source,
                DateFormat = dateFormat,
            },
            RemoveToken,
            MoveToken,
            OnTokenChanged));
        RefreshTokenState();
        ScheduleContentCommit();
    }

    private void ReplaceWithPreset(ContentPresetDefinition preset) {
        var dateFormat = Tokens.FirstOrDefault(static token => token.IsCaptureDate)?.DateFormat
            ?? "yyyy-MM-dd HH:mm";
        DisposeTokens();
        foreach (var source in preset.Fields) {
            Tokens.Add(new ContentTokenEditorViewModel(
                new MetadataField {
                    Priority = 1000 - Tokens.Count,
                    Source = source,
                    DateFormat = string.Equals(
                        source,
                        MetadataFieldNames.CaptureDateTimeOriginal,
                        StringComparison.Ordinal)
                        ? dateFormat
                        : null,
                },
                RemoveToken,
                MoveToken,
                OnTokenChanged));
        }

        _contentMode = ContentMode.Standard;
        RefreshTokenState();
        ScheduleContentCommit();
    }

    private void ReplaceWithCustomText() {
        DisposeTokens();
        Tokens.Add(new ContentTokenEditorViewModel(
            new LiteralText {
                Priority = 1000,
                Value = string.Empty,
            },
            RemoveToken,
            MoveToken,
            OnTokenChanged));
        _contentMode = ContentMode.Custom;
        RefreshTokenState();
        ScheduleContentCommit();
    }

    private void ResetToTemplateDefault() {
        DisposeTokens();
        foreach (var segment in _defaultContent.Segments) {
            Tokens.Add(new ContentTokenEditorViewModel(
                segment,
                RemoveToken,
                MoveToken,
                OnTokenChanged));
        }

        _contentMode = _defaultContentMode;
        _separatorPolicy = new SeparatorOverride(SeparatorOverrideMode.Inherit);
        _hasRuntimeSeparatorOverride = false;
        _selectedSeparator = ContentEditorViewModel.SelectSeparatorOption(
            SeparatorOptions,
            _separatorPolicy);
        OnPropertyChanged(nameof(SelectedSeparator));
        RefreshTokenState();
        ScheduleContentCommit();
    }

    private void RemoveToken(ContentTokenEditorViewModel token) {
        if (Tokens.Count <= 1) {
            return;
        }

        token.Dispose();
        Tokens.Remove(token);
        RefreshTokenState();
        ScheduleContentCommit();
    }

    private void MoveToken(ContentTokenEditorViewModel token, int delta) {
        var index = Tokens.IndexOf(token);
        var nextIndex = index + delta;
        if (index < 0 || nextIndex < 0 || nextIndex >= Tokens.Count) {
            return;
        }

        Tokens.Move(index, nextIndex);
        RefreshTokenState();
        ScheduleContentCommit();
    }

    private void OnTokenChanged() {
        _contentMode = _contentMode == ContentMode.Custom
            ? ContentMode.Custom
            : ContentMode.Standard;
        RefreshTokenState();
        ScheduleContentCommit();
    }

    private void RefreshTokenState() {
        foreach (var token in Tokens) {
            token.IsEditable = IsEditable;
            token.CanDelete = Tokens.Count > 1 && IsEditable;
            token.CanMoveUp = Tokens.IndexOf(token) > 0 && IsEditable;
            token.CanMoveDown = Tokens.IndexOf(token) < Tokens.Count - 1 && IsEditable;
        }

        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(CanReset));
    }

    private void ScheduleContentCommit() {
        if (!IsEditable) {
            return;
        }

        _isDirty = true;
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private void OnDebounceTimerTick(object? sender, EventArgs e) {
        _debounceTimer.Stop();
        if (!IsEditable || !_isDirty) {
            return;
        }

        var content = new TextContent {
            Segments = Tokens.Select(static token => token.BuildSegment()).ToList(),
        };
        _committedContent = TextContentUtilities.Clone(content);
        _isDirty = false;
        OnPropertyChanged(nameof(CanReset));
        _submit(new PropertyEditCommand(
            new ContentSourceKey(),
            new ContentTextValue(
                content,
                _contentMode,
                ContentSeparatorPolicyResolver.Clone(_separatorPolicy)),
            Target));
    }

    private void DisposeTokens() {
        foreach (var token in Tokens) {
            token.Dispose();
        }

        Tokens.Clear();
    }

    // Initialized in Configure so generated commands always exist for XAML.
    public RelayCommand ResetCommand { get; private set; } = null!;
}

public sealed class ContentTokenEditorViewModel : ViewModelBase, IDisposable {
    private readonly string? _valueFormat;
    private readonly Action _changed;
    private string _literalValue = string.Empty;
    private string _dateFormat = string.Empty;
    private bool _canDelete;
    private bool _canMoveUp;
    private bool _canMoveDown;
    private bool _isEditable;

    public ContentTokenEditorViewModel(
        TextSegment segment,
        Action<ContentTokenEditorViewModel> remove,
        Action<ContentTokenEditorViewModel, int> move,
        Action changed) {
        ArgumentNullException.ThrowIfNull(segment);
        ArgumentNullException.ThrowIfNull(remove);
        ArgumentNullException.ThrowIfNull(move);
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        RemoveCommand = new RelayCommand(() => remove(this));
        MoveUpCommand = new RelayCommand(() => move(this, -1));
        MoveDownCommand = new RelayCommand(() => move(this, 1));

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
        ? "Custom Text"
        : ContentFieldCatalog.TryGet(Source!, out var fieldDefinition) && fieldDefinition is not null
            ? fieldDefinition.DisplayName
            : "Field";

    public string SummaryName => IsLiteral
        ? string.IsNullOrEmpty(LiteralValue) ? "Custom Text" : LiteralValue
        : ContentFieldCatalog.TryGet(Source!, out var fieldDefinition) && fieldDefinition is not null
            ? fieldDefinition.SummaryName
            : "Field";

    public string LiteralValue {
        get => _literalValue;
        set {
            if (SetProperty(ref _literalValue, value)) {
                _changed();
                OnPropertyChanged(nameof(SummaryName));
            }
        }
    }

    public string DateFormat {
        get => _dateFormat;
        set {
            if (SetProperty(ref _dateFormat, value)) {
                _changed();
            }
        }
    }

    public bool CanDelete {
        get => _canDelete;
        set => SetProperty(ref _canDelete, value);
    }

    public bool IsEditable {
        get => _isEditable;
        set => SetProperty(ref _isEditable, value);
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

    public void Dispose() {
    }
}

public enum ContentEditorOptionKind {
    Field,
    Preset,
    CustomText,
    CustomTemplate,
}

public sealed class ContentEditorOptionViewModel {
    public ContentEditorOptionViewModel(
        string displayName,
        ContentEditorOptionKind kind,
        string? value = null,
        ContentPresetDefinition? preset = null,
        string category = "") {
        DisplayName = displayName;
        Kind = kind;
        Value = value;
        Preset = preset;
        Category = category;
    }

    public string DisplayName { get; }

    public ContentEditorOptionKind Kind { get; }

    public string? Value { get; }

    public ContentPresetDefinition? Preset { get; }

    public string Category { get; }
}

public sealed class SeparatorOptionViewModel : ViewModelBase {
    public static IReadOnlyList<SeparatorOptionViewModel> CreateOptions(
        string defaultSeparator,
        string customValue,
        ILocalizationService localizationService) {
        return [
            new(
                localizationService.Format(
                    "Content_DefaultFormat",
                    ContentSectionEditorViewModel.FormatSeparator(defaultSeparator, localizationService)),
                new SeparatorOverride(SeparatorOverrideMode.Inherit)),
            new("·", new SeparatorOverride(SeparatorOverrideMode.Explicit, " · ")),
            new("•", new SeparatorOverride(SeparatorOverrideMode.Explicit, " • ")),
            new("×", new SeparatorOverride(SeparatorOverrideMode.Explicit, " × ")),
            new("/", new SeparatorOverride(SeparatorOverrideMode.Explicit, " / ")),
            new("|", new SeparatorOverride(SeparatorOverrideMode.Explicit, " | ")),
            new("-", new SeparatorOverride(SeparatorOverrideMode.Explicit, " - ")),
            new("—", new SeparatorOverride(SeparatorOverrideMode.Explicit, " — ")),
            new("+", new SeparatorOverride(SeparatorOverrideMode.Explicit, " + ")),
            new(",", new SeparatorOverride(SeparatorOverrideMode.Explicit, ", ")),
            new(
                localizationService.Get("Separator_Space", "Space"),
                new SeparatorOverride(SeparatorOverrideMode.Explicit, " ")),
            new(
                localizationService.Get("Separator_None", "None"),
                new SeparatorOverride(SeparatorOverrideMode.None)),
            new(
                localizationService.Get("Separator_CustomOption", "Custom..."),
                new SeparatorOverride(SeparatorOverrideMode.Explicit, customValue),
                isCustom: true),
        ];
    }

    public SeparatorOptionViewModel(
        string displayName,
        SeparatorOverride @override,
        bool isCustom = false) {
        DisplayName = displayName;
        Override = @override;
        IsCustom = isCustom;
    }

    public string DisplayName { get; set; }

    public SeparatorOverride Override { get; private set; }

    public bool IsCustom { get; }

    public void SetCustomValue(string value) {
        if (!IsCustom || string.Equals(Override.Value, value, StringComparison.Ordinal)) {
            return;
        }

        Override = new SeparatorOverride(SeparatorOverrideMode.Explicit, value);
        OnPropertyChanged(nameof(ToolTip));
    }

    public string CompactDisplayName => Override.Mode switch {
        SeparatorOverrideMode.Inherit => "Default",
        SeparatorOverrideMode.None => "None",
        _ when IsCustom => "Custom",
        _ => DisplayName,
    };

    public string ToolTip => Override.Mode switch {
        SeparatorOverrideMode.Inherit => DisplayName,
        SeparatorOverrideMode.None => "None",
        _ when IsCustom => $"Custom ({ContentEditorViewModel.FormatSeparator(Override.Value ?? string.Empty)})",
        _ => DisplayName,
    };
}
