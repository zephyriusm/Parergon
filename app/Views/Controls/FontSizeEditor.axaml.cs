using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Views.Controls;

/// <summary>
/// The font size box shared by Studio and Gallery: the value at the left, its unit, and a list of common
/// sizes. The value can be typed directly or chosen from the list, and Enter or leaving the box submits
/// it in the unit's accepted form, a whole number for du.
/// </summary>
public partial class FontSizeEditor : PresetDropdownEditorBase
{
    /// <summary>The unit shown and typed. The binding behind Text supplies and receives values in this unit.</summary>
    public static readonly StyledProperty<FontSizeUnit> UnitProperty =
        AvaloniaProperty.Register<FontSizeEditor, FontSizeUnit>(
            nameof(Unit), FontSizeUnit.Du);

    public FontSizeEditor()
    {
        InitializeComponent();
        AttachPresetControls(FontSizeShell, FontSizeInput, FontSizePresetButton, FontSizePresetList);
        ApplyUnit();
        SizeChanged += (_, e) => UpdateCompactGeometry(e.NewSize.Width);
        RestoreDraft();
    }

    public FontSizeUnit Unit
    {
        get => GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        UpdateCompactGeometry(finalSize.Width);
        return base.ArrangeOverride(finalSize);
    }

    protected override bool TryNormalizeInput(string rawText, out string normalized) =>
        FontSizeDisplay.TryNormalize(Unit, rawText, out normalized);

    protected override string? ResolveCurrentPresetValue() =>
        FontSizeDisplay.TryNormalize(Unit, Text ?? "", out var normalized) ? normalized : Text?.Trim();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == UnitProperty && IsAttached)
        {
            CancelEdit();
            HidePopup();
            ApplyUnit();
        }
    }

    private void UpdateCompactGeometry(double width)
    {
        var compact = width is > 0 and < 84;
        FontSizeGrid.ColumnDefinitions[3].Width = new GridLength(compact ? 16 : 28);
        FontSizePresetButton.Width              = compact ? 16 : 28;
        FontSizePresetButton.MinWidth           = compact ? 16 : 28;
        FontSizeChevronIcon.Width               = compact ? 12 : 16;
        FontSizeChevronIcon.Height              = compact ? 12 : 16;
        FontSizeInput.Padding                   = new Thickness(compact ? 4 : 8, 0, 0, 0);
        FontSizeUnitLabel.Margin                = new Thickness(compact ? 1 : 2, 0, compact ? 3 : 6, 0);
    }

    private void ApplyUnit()
    {
        SetPresetItems(FontSizeDisplay.Presets(Unit));
        FontSizeUnitLabel.Text = FontSizeDisplay.Label(Unit);
        AutomationProperties.SetHelpText(this, FontSizeDisplay.Label(Unit));
        UpdateOpenPopupContainers();
    }
}
