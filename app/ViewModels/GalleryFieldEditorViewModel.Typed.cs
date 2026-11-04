using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.ViewModels;

public sealed partial class GalleryFieldEditorViewModel {
    private JsonElement _typedSource;
    private bool _useTypedValue;
    private bool _isSelected;
    private bool _simpleStyleInherit;
    public long InputRevision { get; private set; }
    public StudioPropertyEditorViewModel TypedEditor { get; private set; } = null!;
    public bool UsesTypedEditor => !IsTextContent && !IsFontSize && !IsGraphicSource && !IsBoolean && !IsNumber && !IsString;
    public bool ShowTypedEditor => UsesTypedEditor || ShowComplexTextEditor;
    public bool HasMissingDeclaration => UsesTypedEditor && _original is GalleryMissingValue;
    public bool ShowSpecifyValueToggle => HasMissingDeclaration && !IsFontFamily;
    public bool CanEditTypedValue => !HasMissingDeclaration || UseTypedValue;
    public bool IsFontFamily => Field.Rule.Property == "text.font.familyId";
    public bool ShowGeneralTypedEditor => UsesTypedEditor && !IsFontFamily;
    public bool IsSimpleStyle => IsString && StudioPropertySchema.IsStyle(Field.Rule.Property);
    public bool ShowSimpleStyleInheritToggle => IsSimpleStyle && !IsFontFamily;
    public bool SimpleStyleInherit {
        get => _simpleStyleInherit;
        set { if (IsEditable && SetProperty(ref _simpleStyleInherit, value)) Changed(); }
    }
    public bool ShowPlainString => IsString && !IsFontFamily;
    public IReadOnlyList<GalleryFieldOption> FontFamilyOptions { get; private set; } = [];
    public GalleryFieldOption? SelectedFontFamily {
        get {
            string? current;
            try { current = ReadBufferedValue() as string; }
            catch (Exception exception) when (exception is InvalidOperationException or JsonException or ArgumentException) { current = null; }
            return FontFamilyOptions.FirstOrDefault(option => option.Value == (current ?? EffectiveStyleSummary));
        }
        set { if (value is not null) SetToolbarValue(value.Value); }
    }
    public bool IsSelected {
        get => _isSelected;
        set { if (IsEditable) SetProperty(ref _isSelected, value); }
    }
    public bool UseTypedValue {
        get => _useTypedValue;
        set {
            if (!IsEditable || !SetProperty(ref _useTypedValue, value)) return;
            OnPropertyChanged(nameof(CanEditTypedValue));
            Changed();
        }
    }

    private void InitializeTypedEditor(TemplateDefinition? definition, FontRegistry? fonts) {
        var families = fonts?.Resources.Where(resource => resource.IsAvailable && resource.Id.StartsWith("font.", StringComparison.Ordinal))
            .Select(resource => resource.Id[5..resource.Id.LastIndexOf('.')]).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray() ?? [];
        FontFamilyOptions = families.Select(family => new GalleryFieldOption(family, family)).ToArray();
        var type = StudioPropertySchema.ValueType(Field.Rule.Property);
        if (_original is GalleryInheritValue) _typedSource = JsonSerializer.SerializeToElement(new { mode = "inherit" });
        else if (_original is not GalleryMissingValue) {
            var value = _original.GetType().GetProperty("Value")!.GetValue(_original);
            _typedSource = JsonSerializer.SerializeToElement(value, type, TemplateDocumentSerializer.Options);
        }
        _useTypedValue = _original is not GalleryMissingValue;
        var segment = Field.Rule.Property.Split('.').Last();
        var name = char.ToUpperInvariant(segment[0]) + segment[1..];
        TypedEditor = new StudioPropertyEditorViewModel(name, Label, typeof(JsonElement), _typedSource,
            new StudioPropertyContext(definition, families), Changed, capabilityProperty: Field.Rule.Property) { IsExpanded = IsTextContent };
    }

    private object? BuildTypedPayload() {
        var value = (JsonElement)TypedEditor.BuildBufferedValue()!;
        return value.Deserialize(StudioPropertySchema.ValueType(Field.Rule.Property), TemplateDocumentSerializer.Options);
    }

    private GalleryOverrideValue TypedCandidate() {
        if (HasMissingDeclaration && !UseTypedValue) return _original;
        var element = (JsonElement)TypedEditor.BuildBufferedValue()!;
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty("mode", out var mode) && mode.GetString() == "inherit") {
            return new GalleryInheritValue();
        }
        var type = StudioPropertySchema.ValueType(Field.Rule.Property);
        var value = element.Deserialize(type, TemplateDocumentSerializer.Options)
            ?? throw new InvalidOperationException("A complete typed field value is required.");
        return (GalleryOverrideValue)Activator.CreateInstance(typeof(GalleryValue<>).MakeGenericType(type), value)!;
    }

    private void CheckAllowed(GalleryOverrideValue value) {
        if (Field.Rule.AllowedValues.IsDefaultOrEmpty) return;
        var element = value is GalleryInheritValue ? JsonSerializer.SerializeToElement(new { mode = "inherit" })
            : JsonSerializer.SerializeToElement(value.GetType().GetProperty("Value")!.GetValue(value),
                StudioPropertySchema.ValueType(Field.Rule.Property), TemplateDocumentSerializer.Options);
        if (!Field.Rule.AllowedValues.Any(allowed => JsonElement.DeepEquals(allowed, element))) {
            throw new InvalidOperationException(Text("Gallery_FieldAllowedValues", "Choose one of the values allowed by this template."));
        }
    }

    internal sealed record InputBuffer(string Literal, string Metadata, string FontSize, string Asset, bool Boolean,
        string Number, string String, string Mode, string FontUnit, string Typed, bool UseTyped, bool Selected, bool SimpleInherit,
        ScalarEditorKind ScalarKind, PointSizeInput? PointSize = null);
    internal InputBuffer CaptureInputBuffer() => new(LiteralText, MetadataField, FontSizeText, AssetId, BooleanValue,
        NumberText, StringValue, SelectedMode.Value, SelectedFontUnit.Value, TypedEditor.SerializeState(), UseTypedValue, IsSelected, SimpleStyleInherit,
        _scalarEditorKind, _pointSizeInput);
    internal void RestoreInputBuffer(InputBuffer buffer) {
        _literalText = buffer.Literal; _metadataField = buffer.Metadata; _fontSizeText = buffer.FontSize;
        _assetId = buffer.Asset; _booleanValue = buffer.Boolean; _numberText = buffer.Number; _stringValue = buffer.String;
        _selectedMode = ModeOptions.FirstOrDefault(option => option.Value == buffer.Mode) ?? _selectedMode;
        _selectedFontUnit = FontUnitOptions.First(option => option.Value == buffer.FontUnit);
        _useTypedValue = buffer.UseTyped; _isSelected = buffer.Selected; _simpleStyleInherit = buffer.SimpleInherit;
        // A live field keeps the editor kind it started with. Carry that kind
        // across history/cache rebinding so its scalar and typed buffers never swap roles.
        _scalarEditorKind = buffer.ScalarKind;
        _pointSizeInput = buffer.PointSize;
        TypedEditor.RestoreState(buffer.Typed);
        foreach (var name in new[] { nameof(LiteralText), nameof(MetadataField), nameof(SelectedMetadata), nameof(SelectedContentOption), nameof(FontSizeText), nameof(AssetId), nameof(SelectedAsset),
            nameof(BooleanValue), nameof(NumberText), nameof(StringValue), nameof(SelectedMode), nameof(SelectedFontUnit),
            nameof(SelectedFontFamily),
            nameof(UseTypedValue), nameof(CanEditTypedValue), nameof(IsSelected), nameof(SimpleStyleInherit), nameof(IsLiteralText), nameof(IsMetadataText), nameof(IsComplexText),
            nameof(IsBoolean), nameof(IsNumber), nameof(IsString), nameof(IsSimpleStyle), nameof(ShowSimpleStyleInheritToggle), nameof(ShowSpecifyValueToggle), nameof(UsesTypedEditor), nameof(ShowGeneralTypedEditor), nameof(ShowPlainString),
            nameof(ShowComplexTextEditor), nameof(ShowTypedEditor), nameof(IsExplicitFontSize), nameof(IsRegisteredGraphic) }) OnPropertyChanged(name);
        Changed();
    }
}
