using System.Globalization;
using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryFieldEditorViewModel
{
    private string _validationError = "";
    private string _effectiveStyleSummary  = "";
    private bool   _isCardSeparatorVisible = true;

    /// <summary>
    /// A card's separator is hidden while it has neither spacing nor a separator. Other fields keep it
    /// true; the card owning the separator changes it as its gap or separator value changes.
    /// </summary>
    public bool IsCardSeparatorVisible
    {
        get => _isCardSeparatorVisible;
        internal set => SetProperty(ref _isCardSeparatorVisible, value);
    }

    public string EffectiveStyleSummary
    {
        get => _effectiveStyleSummary;
        internal set
        {
            if (SetProperty(ref _effectiveStyleSummary, value))
            {
                OnPropertyChanged(nameof(SelectedFontFamily));
            }
        }
    }

    public bool ShowEffectiveStyleSummary => StudioPropertySchema.IsStyle(Field.Rule.Property);

    public string ValidationError    => _validationError;
    public bool   HasValidationError => ValidationError.Length != 0;
    public bool   IsToolbarField     => Field.Rule.Property is "text.font.weight" or "text.font.slant" or "text.align";

    public void SetValidationError(string message)
    {
        SetProperty(ref _validationError, message ?? "", nameof(ValidationError));
        OnPropertyChanged(nameof(HasValidationError));
    }

    public void AcceptCommittedValue(GalleryOverrideValue value)
    {
        _original          = value;
        _originalSignature = Signature(value);
        _textContent       = (value as GalleryValue<DesignTextContent>)?.Value;
        if (IsFontSize && value is not GalleryMissingValue && ModeOptions.Any(option => option.Value == "template"))
        {
            ModeOptions = ModeOptions.Where(option => option.Value != "template").ToArray();
            OnPropertyChanged(nameof(ModeOptions));
        }

        SetValidationError("");
        SyncChoiceSelection();
        SyncAnchorSelection();
        foreach (var property in new[]
                 {
                     nameof(HasMissingDeclaration), nameof(ShowSpecifyValueToggle), nameof(CanEditTypedValue),
                     nameof(ContentSummary), nameof(SelectedFontFamily)
                 })
        {
            OnPropertyChanged(property);
        }

        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(ShowReset));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    internal object? ReadBufferedValue()
    {
        var value = CandidateValue();
        return value is GalleryMissingValue or GalleryInheritValue
            ? null
            : value.GetType().GetProperty("Value")?.GetValue(value);
    }

    internal bool InheritsBufferedStyle         => CandidateValue() is GalleryInheritValue;
    internal bool HasMissingBufferedDeclaration => CandidateValue() is GalleryMissingValue;

    internal bool AllowsToolbarValue(object value)
    {
        if (!IsEditable)
        {
            return false;
        }

        if (IsFontFamily && value is string family && FontFamilyOptions.Count != 0
            && !FontFamilyOptions.Any(option => option.Value == family))
        {
            return false;
        }

        var element = JsonSerializer.SerializeToElement(value, value.GetType(), TemplateDocumentSerializer.Options);
        if (!Field.Rule.AllowedValues.IsDefaultOrEmpty &&
            !Field.Rule.AllowedValues.Any(allowed => JsonElement.DeepEquals(allowed, element)))
        {
            return false;
        }

        if (value is int number && (Field.Rule.Range?.Min is { } min && number < min ||
                                    Field.Rule.Range?.Max is { } max && number > max))
        {
            return false;
        }

        return true;
    }

    internal void SetToolbarValue(object value)
    {
        if (!AllowsToolbarValue(value))
        {
            return;
        }

        if (IsSimpleStyle && value is string text)
        {
            SimpleStyleInherit = false;
            StringValue        = text;
            return;
        }

        var scalar = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        var option = TypedEditor.Options.FirstOrDefault(candidate =>
            string.Equals(candidate.Value, scalar, StringComparison.OrdinalIgnoreCase));
        // Option-backed strings/enums read SelectedOption, never TextValue.
        // A value missing from the list must not silently retain the previous option.
        if (TypedEditor.HasOptions && option is null)
        {
            return;
        }

        UseTypedValue           = true;
        TypedEditor.IsInherited = false;
        if (option is not null)
        {
            TypedEditor.SelectedOption = option;
        }
        else
        {
            TypedEditor.TextValue = scalar;
        }
    }

    internal void SetForegroundColor(string color)
    {
        if (!IsEditable || Field.Rule.Property != "text.foreground")
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(color))
        {
            var alreadyExplicitAuto = UseTypedValue
                                      && !TypedEditor.IsInherited
                                      && TypedEditor.SelectedOption?.Value == nameof(AutoContrastForeground);
            if (alreadyExplicitAuto)
            {
                // 已显式为自动对比色时不重复重建，避免覆盖手写模板的 Photo 参考。
                return;
            }

            UseTypedValue           = true;
            TypedEditor.IsInherited = false;
            var automatic = TypedEditor.Options.FirstOrDefault(option => option.Value == nameof(AutoContrastForeground));
            if (automatic is not null)
            {
                TypedEditor.SelectedOption = automatic;
            }

            // Schema 默认枚举为 Photo，通过界面切换自动对比色时显式使用放置背景对比参考。
            if (TypedEditor.Find("Reference") is { } reference)
            {
                var placement = reference.Options.FirstOrDefault(option =>
                    option.Value == nameof(ContrastReference.PlacementBackground));
                if (placement is not null)
                {
                    reference.SelectedOption = placement;
                }
            }

            return;
        }

        UseTypedValue           = true;
        TypedEditor.IsInherited = false;
        var solid = TypedEditor.Options.FirstOrDefault(option => option.Value == nameof(SolidForeground));
        if (solid is not null)
        {
            TypedEditor.SelectedOption = solid;
        }

        if (TypedEditor.Find("Color") is { } editor)
        {
            editor.TextValue = color;
        }
    }

    internal void FilterFontFamilies(IEnumerable<GalleryFieldOption> options)
    {
        var next = options.ToArray();
        if (FontFamilyOptions.SequenceEqual(next))
        {
            return;
        }

        FontFamilyOptions = next;
        OnPropertyChanged(nameof(FontFamilyOptions));
        OnPropertyChanged(nameof(SelectedFontFamily));
    }
}
