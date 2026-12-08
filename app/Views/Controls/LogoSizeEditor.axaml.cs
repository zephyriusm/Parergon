using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Views.Controls;

/// <summary>
/// Logo 大小输入与预设下拉控件：支持“自动”档位、预设列表选择，以及 [16, 240] du 自定义数值输入。
/// </summary>
public partial class LogoSizeEditor : PresetDropdownEditorBase
{
    public static readonly StyledProperty<string> AutoLabelProperty =
        AvaloniaProperty.Register<LogoSizeEditor, string>(
            nameof(AutoLabel), "Auto");

    static LogoSizeEditor()
    {
        TextProperty.OverrideDefaultValue<LogoSizeEditor>(LogoSizePolicy.AutoToken);
    }

    public LogoSizeEditor()
    {
        InitializeComponent();
        AttachPresetControls(
            LogoSizeShell,
            LogoSizeInput,
            LogoSizePresetButton,
            LogoSizePresetList,
            text => LogoSizeUnitLabel.IsVisible = !IsAutomaticToken(text));
        ApplyAutoLabel();
        RestoreDraft();
    }

    public string AutoLabel
    {
        get => GetValue(AutoLabelProperty);
        set => SetValue(AutoLabelProperty, value);
    }

    protected override string GetDisplayText() => FormatDisplayText(Text);

    protected override bool TryNormalizeInput(string rawText, out string normalized) =>
        LogoSizePolicy.TryNormalize(rawText, out normalized, AutoLabel);

    protected override string? ResolveCurrentPresetValue() =>
        LogoSizePolicy.TryNormalize(Text, out var normalized, AutoLabel)
            ? (string.Equals(normalized, LogoSizePolicy.AutoToken, StringComparison.Ordinal)
                ? EffectiveAutoLabel()
                : normalized)
            : Text?.Trim();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == AutoLabelProperty && IsAttached)
        {
            ApplyAutoLabel();
        }
    }

    private string EffectiveAutoLabel() => string.IsNullOrWhiteSpace(AutoLabel) ? "Auto" : AutoLabel.Trim();

    private IReadOnlyList<string> BuildPresets() =>
    [
        EffectiveAutoLabel(),
        .. LogoSizePolicy.Presets.Select(value => value.ToString(CultureInfo.InvariantCulture)),
    ];

    private bool IsAutomaticToken(string? raw) =>
        LogoSizePolicy.TryNormalize(raw, out var normalized, AutoLabel)
        && string.Equals(normalized, LogoSizePolicy.AutoToken, StringComparison.Ordinal);

    private string FormatDisplayText(string? raw) =>
        IsAutomaticToken(raw) ? EffectiveAutoLabel() : (raw ?? "");

    private void ApplyAutoLabel()
    {
        SetPresetItems(BuildPresets());
        AutomationProperties.SetHelpText(this, "du");
        if (!HasDraft)
        {
            RestoreDraft();
        }

        UpdateOpenPopupContainers();
    }
}
