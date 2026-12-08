using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>One segment of a small fixed choice, such as "Rows" or "Center".</summary>
public sealed class GalleryChoiceOption(string value, string label) : ViewModelBase
{
    private bool   _isSelected;
    private string _label = label;

    internal string Value
    {
        get;
    } = value;

    public string Label
    {
        get => _label;
        internal set => SetProperty(ref _label, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }
}

/// <summary>
/// Arrangement properties with a few fixed values are drawn as segments. Cross alignment
/// names its choices after the axis it moves along, which depends on the stack direction.
/// </summary>
public sealed partial class GalleryFieldEditorViewModel
{
    private IReadOnlyList<GalleryChoiceOption>? _choiceOptions;
    private bool                                _crossAxisHorizontal = true;

    public bool IsChoicePicker => Field.Rule.Property is "stack.direction" or "stack.crossAlign";

    /// <summary>Choices with their label beside them on one row: segments, or a short number.</summary>
    public bool IsInlineField => IsChoicePicker || Field.Rule.Property == "stack.gap";

    public bool IsInlineNumber => IsNumber && IsInlineField;
    public bool IsBlockNumber  => IsNumber && !IsInlineField;

    public IReadOnlyList<GalleryChoiceOption> ChoiceOptions => _choiceOptions ??= BuildChoiceOptions();

    /// <summary>For a vertical stack the cross axis runs left to right; for a horizontal one, top to bottom.</summary>
    internal bool CrossAxisHorizontal
    {
        get => _crossAxisHorizontal;
        set
        {
            if (_crossAxisHorizontal == value)
            {
                return;
            }

            _crossAxisHorizontal = value;
            if (_choiceOptions is null || Field.Rule.Property != "stack.crossAlign")
            {
                return;
            }

            foreach (var option in _choiceOptions)
            {
                option.Label = CrossLabel(option.Value);
            }
        }
    }

    public void SelectChoice(GalleryChoiceOption option)
    {
        if (!IsEditable || !IsChoicePicker)
        {
            return;
        }

        var type = StudioPropertySchema.ValueType(Field.Rule.Property);
        if (!Enum.TryParse(type, option.Value, out var value) || value is null)
        {
            return;
        }

        SetToolbarValue(value);
        SyncChoiceSelection();
    }

    private IReadOnlyList<GalleryChoiceOption> BuildChoiceOptions()
    {
        GalleryChoiceOption[] options = Field.Rule.Property switch
        {
            "stack.direction" =>
            [
                new(nameof(StackDirection.Vertical), Text("Gallery_DirectionVertical", "Rows")),
                new(nameof(StackDirection.Horizontal), Text("Gallery_DirectionHorizontal", "One line"))
            ],
            "stack.crossAlign" =>
            [
                .. new[] { nameof(CrossAlignment.Start), nameof(CrossAlignment.Center), nameof(CrossAlignment.End) }
                    .Select(value => new GalleryChoiceOption(value, CrossLabel(value)))
            ],
            _ => [],
        };
        var allowed = options.Where(option =>
            Enum.TryParse(StudioPropertySchema.ValueType(Field.Rule.Property), option.Value, out var value)
            && value is not null && (!IsEditable || AllowsToolbarValue(value))).ToArray();
        _choiceOptions = allowed;
        SyncChoiceSelection();
        return allowed;
    }

    private string CrossLabel(string value) => (value, _crossAxisHorizontal) switch
    {
        ("Start", true) => Text("Gallery_AlignLeft", "Left"),
        ("Center", true) => Text("Gallery_AlignCenter", "Center"),
        ("End", true) => Text("Gallery_AlignRight", "Right"),
        ("Start", false) => Text("Gallery_AlignTop", "Top"),
        ("Center", false) => Text("Gallery_AlignMiddle", "Middle"),
        _ => Text("Gallery_AlignBottom", "Bottom"),
    };

    /// <summary>The value the field currently holds, typed or committed, as its enum name.</summary>
    internal string? ChoiceValue
    {
        get
        {
            try
            {
                return ReadBufferedValue()?.ToString();
            }
            catch (Exception exception) when (exception is InvalidOperationException or JsonException
                                                  or ArgumentException)
            {
                return null;
            }
        }
    }

    internal void SyncChoiceSelection()
    {
        if (_choiceOptions is not { } options)
        {
            return;
        }

        var current = ChoiceValue;
        foreach (var option in options)
        {
            option.IsSelected = string.Equals(option.Value, current, StringComparison.OrdinalIgnoreCase);
        }
    }
}
