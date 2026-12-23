using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryFieldEditorViewModel
{
    private JsonElement _typedSource;
    private bool        _useTypedValue;
    private bool        _simpleStyleInherit;

    public long InputRevision
    {
        get;
        private set;
    }

    public StudioPropertyEditorViewModel TypedEditor
    {
        get;
        private set;
    } = null!;

    public bool UsesTypedEditor => !IsTextContent && !IsFontSize && !IsGraphicSource && !IsSeparatorPicker &&
                                   !IsBoolean && !IsNumber && !IsString;

    public bool ShowTypedEditor              => UsesTypedEditor;
    public bool HasMissingDeclaration        => UsesTypedEditor && _original is GalleryMissingValue;
    public bool ShowSpecifyValueToggle       => HasMissingDeclaration && !IsFontFamily;
    public bool CanEditTypedValue            => !HasMissingDeclaration || UseTypedValue;
    public bool IsFontFamily                 => Field.Rule.Property == "text.font.familyId";
    public bool ShowGeneralTypedEditor       => UsesTypedEditor && !IsFontFamily && !IsChoicePicker && !IsAnchorPicker;
    public bool IsSimpleStyle                => IsString && StudioPropertySchema.IsStyle(Field.Rule.Property);
    public bool ShowSimpleStyleInheritToggle => IsSimpleStyle && !IsFontFamily;

    public bool SimpleStyleInherit
    {
        get => _simpleStyleInherit;
        set
        {
            if (IsEditable && SetProperty(ref _simpleStyleInherit, value))
            {
                Changed();
            }
        }
    }

    public bool ShowPlainString => IsString && !IsFontFamily;

    public IReadOnlyList<GalleryFieldOption> FontFamilyOptions
    {
        get;
        private set;
    } = [];

    public GalleryFieldOption? SelectedFontFamily
    {
        get
        {
            string? current;
            try
            {
                current = ReadBufferedValue() as string;
            }
            catch (Exception exception) when (exception is InvalidOperationException or JsonException
                                                  or ArgumentException)
            {
                current = null;
            }

            return FontFamilyOptions.FirstOrDefault(option => option.Value == (current ?? EffectiveStyleSummary));
        }
        set
        {
            if (value is not null)
            {
                SetToolbarValue(value.Value);
            }
        }
    }

    public bool UseTypedValue
    {
        get => _useTypedValue;
        set
        {
            if (!IsEditable || !SetProperty(ref _useTypedValue, value))
            {
                return;
            }

            OnPropertyChanged(nameof(CanEditTypedValue));
            Changed();
        }
    }

    /// <summary>One option per registered family: the family id is the value, its family name the label.</summary>
    internal static GalleryFieldOption[] FontFamilyOptionsFor(IEnumerable<Models.Fonts.FontResource> faces) =>
        faces.Where(face => face.Id.StartsWith("font.", StringComparison.Ordinal))
            .GroupBy(face => face.Id[5..face.Id.LastIndexOf('.')], StringComparer.Ordinal)
            .Select(group => new GalleryFieldOption(group.Key, group.First().Family))
            .OrderBy(option => option.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private void InitializeTypedEditor(TemplateDefinition? definition, FontRegistry? fonts)
    {
        FontFamilyOptions = FontFamilyOptionsFor(fonts?.Resources.Where(resource => resource.IsAvailable) ?? []);
        var type = StudioPropertySchema.ValueType(Field.Rule.Property);
        if (_original is GalleryInheritValue)
        {
            _typedSource = JsonSerializer.SerializeToElement(new { mode = "inherit" });
        }
        else if (_original is not GalleryMissingValue)
        {
            var value = _original.GetType().GetProperty("Value")!.GetValue(_original);
            _typedSource = JsonSerializer.SerializeToElement(value, type, TemplateDocumentSerializer.Options);
        }

        _useTypedValue = _original is not GalleryMissingValue;
        var segment = Field.Rule.Property.Split('.').Last();
        var name    = char.ToUpperInvariant(segment[0]) + segment[1..];
        TypedEditor = new StudioPropertyEditorViewModel(name, Label, typeof(JsonElement), _typedSource,
            new StudioPropertyContext(definition,
                FontFamilyOptions.Select(option => option.Value).Order(StringComparer.Ordinal).ToArray()), Changed,
            capabilityProperty: Field.Rule.Property) { IsExpanded = IsTextContent };
    }

    private object? BuildTypedPayload()
    {
        var value = (JsonElement)TypedEditor.BuildBufferedValue()!;
        return value.Deserialize(StudioPropertySchema.ValueType(Field.Rule.Property),
            TemplateDocumentSerializer.Options);
    }

    private GalleryOverrideValue TypedCandidate()
    {
        if (HasMissingDeclaration && !UseTypedValue)
        {
            return _original;
        }

        var element = (JsonElement)TypedEditor.BuildBufferedValue()!;
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty("mode", out var mode) &&
            mode.GetString() == "inherit")
        {
            return new GalleryInheritValue();
        }

        var type = StudioPropertySchema.ValueType(Field.Rule.Property);
        var value = element.Deserialize(type, TemplateDocumentSerializer.Options)
                    ?? throw new InvalidOperationException("A complete typed field value is required.");
        return (GalleryOverrideValue)Activator.CreateInstance(typeof(GalleryValue<>).MakeGenericType(type), value)!;
    }

    private void CheckAllowed(GalleryOverrideValue value)
    {
        if (Field.Rule.AllowedValues.IsDefaultOrEmpty)
        {
            return;
        }

        var element = value is GalleryInheritValue
            ? JsonSerializer.SerializeToElement(new { mode = "inherit" })
            : JsonSerializer.SerializeToElement(value.GetType().GetProperty("Value")!.GetValue(value),
                StudioPropertySchema.ValueType(Field.Rule.Property), TemplateDocumentSerializer.Options);
        if (!Field.Rule.AllowedValues.Any(allowed => JsonElement.DeepEquals(allowed, element)))
        {
            throw new InvalidOperationException(Text("Gallery_FieldAllowedValues",
                "Choose one of the values allowed by this template."));
        }
    }

    internal sealed record InputBuffer(
        string Literal,
        string Metadata,
        string FontSize,
        string Asset,
        bool Boolean,
        string Number,
        string String,
        string Mode,
        string Typed,
        bool UseTyped,
        bool SimpleInherit,
        ScalarEditorKind ScalarKind,
        PointSizeInput? PointSize = null,
        string? Separator = null,
        string? Chips = null);

    internal InputBuffer CaptureInputBuffer() => new(LiteralText, MetadataField, FontSizeText, AssetId, BooleanValue,
        NumberText, StringValue, SelectedMode.Value, TypedEditor.SerializeState(), UseTypedValue, SimpleStyleInherit,
        _scalarEditorKind, _pointSizeInput, SeparatorState(), ChipState());

    internal void RestoreInputBuffer(InputBuffer buffer)
    {
        _fontSizeText       = buffer.FontSize;
        _assetId            = buffer.Asset;
        _booleanValue       = buffer.Boolean;
        _numberText         = buffer.Number;
        _stringValue        = buffer.String;
        _selectedMode       = ModeOptions.FirstOrDefault(option => option.Value == buffer.Mode) ?? _selectedMode;
        _useTypedValue      = buffer.UseTyped;
        _simpleStyleInherit = buffer.SimpleInherit;
        // A live field keeps the editor kind it started with. Carry that kind
        // across history/cache rebinding so its scalar and typed buffers never swap roles.
        _scalarEditorKind   = buffer.ScalarKind;
        _pointSizeInput     = buffer.PointSize;
        RestoreSeparatorState(buffer.Separator);
        RestoreChipState(buffer.Chips);
        TypedEditor.RestoreState(buffer.Typed);
        foreach (var name in new[]
                 {
                     nameof(LiteralText), nameof(MetadataField), nameof(SelectedMetadata), nameof(FontSizeText),
                     nameof(AssetId), nameof(SelectedAsset), nameof(BooleanValue), nameof(NumberText),
                     nameof(StringValue), nameof(SelectedMode), nameof(SelectedFontFamily), nameof(UseTypedValue),
                     nameof(CanEditTypedValue), nameof(SimpleStyleInherit), nameof(IsLiteralText),
                     nameof(IsMetadataText), nameof(IsComplexText), nameof(TextSeparator),
                     nameof(SelectedTextSeparator), nameof(IsBoolean), nameof(IsNumber), nameof(IsInlineNumber),
                     nameof(IsBlockNumber), nameof(IsString), nameof(IsSimpleStyle),
                     nameof(ShowSimpleStyleInheritToggle), nameof(ShowSpecifyValueToggle), nameof(UsesTypedEditor),
                     nameof(ShowGeneralTypedEditor), nameof(ShowPlainString), nameof(ShowTypedEditor),
                     nameof(IsExplicitFontSize), nameof(IsRegisteredGraphic), nameof(ShowAssetSelector),
                     nameof(SelectedLogo), nameof(SelectedSeparator), nameof(SelectedAnchor),
                     nameof(SelectedAnchorLabel)
                 })
        {
            OnPropertyChanged(name);
        }

        Changed();
    }
}
