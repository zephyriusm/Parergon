using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.ViewModels;

/// <param name="Detail">Optional secondary text, such as the value a metadata field has on the current photo.</param>
public sealed record GalleryFieldOption(string Value, string Label, string? Detail = null) {
    public bool HasDetail => !string.IsNullOrEmpty(Detail);
}

/// <summary>Buffers one exposed field's declared intent until the Gallery transaction accepts it.</summary>
public sealed partial class GalleryFieldEditorViewModel : ViewModelBase {
    private GalleryOverrideValue _original;
    private string _originalSignature;
    internal enum ScalarEditorKind { Typed, Boolean, Number, String }
    private ScalarEditorKind _scalarEditorKind;
    private readonly ILocalizationService _localization;
    private readonly LogoRegistry? _logos;
    private DesignTextContent? _textContent;
    private string _originalTextMode;
    private GalleryFieldOption _selectedMode;
    private GalleryFieldOption _selectedFontUnit;
    private string _literalText = "";
    private string _metadataField = MetadataFieldNames.CameraModel;
    private string _fontSizeText = "24";
    private string _assetId = "";
    private bool _booleanValue;
    private string _numberText = "0";
    private string _stringValue = "";

    public GalleryFieldEditorViewModel(GalleryEditableField field, GalleryOverrideValue current,
        Func<GalleryFieldEditorViewModel, Task> apply, Func<GalleryFieldEditorViewModel, Task> reset,
        ILocalizationService localization, LogoRegistry? logos = null, TemplateDefinition? definition = null,
        FontRegistry? fonts = null, IFontFallbackHintService? fontHints = null) {
        Field = field ?? throw new ArgumentNullException(nameof(field));
        _original = current ?? throw new ArgumentNullException(nameof(current));
        _scalarEditorKind = current switch {
            GalleryValue<bool> => ScalarEditorKind.Boolean,
            GalleryValue<double> => ScalarEditorKind.Number,
            GalleryValue<string> => ScalarEditorKind.String,
            _ => ScalarEditorKind.Typed,
        };
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(reset);
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _logos = logos;
        _originalSignature = Signature(current);
        _textContent = (current as GalleryValue<DesignTextContent>)?.Value;
        _originalTextMode = _textContent?.Segments is { Length: 1 } segments
            ? segments[0] switch { LiteralSegment => "literal", MetadataBinding { Formatter: null } => "metadata", _ => "original" }
            : "original";
        if (_textContent?.Segments is { Length: 1 } single) {
            if (single[0] is LiteralSegment literal) _literalText = literal.Value;
            if (single[0] is MetadataBinding metadata) _metadataField = metadata.Field;
        }
        ModeOptions = IsTextContent ? TextModes() : IsFontSize
            ? current is GalleryMissingValue
                ? [Option("template", "Gallery_FieldTemplateStyle", "Use template style"), Option("inherit", "Gallery_FieldInherit", "Inherit"), Option("explicit", "Gallery_FieldExplicit", "Specify")]
                : [Option("inherit", "Gallery_FieldInherit", "Inherit"), Option("explicit", "Gallery_FieldExplicit", "Specify")]
            : IsGraphicSource ? [Option("auto", "Gallery_FieldAutomatic", "Automatic"), Option("none", "Gallery_FieldNone", "None"),
                Option("registered", "Gallery_FieldRegistered", "Choose logo")] : [];
        var mode = IsTextContent ? _originalTextMode : IsFontSize && current is GalleryMissingValue ? "template" : IsFontSize && current is GalleryInheritValue ? "inherit"
            : IsFontSize ? "explicit" : current is GalleryValue<LogoSourceSpec> logo ? logo.Value switch {
                AutoLogoSource => "auto", NoLogoSource => "none", _ => "registered",
            } : "";
        _selectedMode = ModeOptions.FirstOrDefault(option => option.Value == mode) ?? new("", "");
        FontUnitOptions = [new("du", "du"), new("pt", "pt")];
        var fontSize = (current as GalleryValue<DesignFontSize>)?.Value;
        if (fontSize is not null) _fontSizeText = fontSize.Value.ToString("G", CultureInfo.InvariantCulture);
        _selectedFontUnit = FontUnitOptions[fontSize?.Unit == FontSizeUnit.Pt ? 1 : 0];
        if (current is GalleryValue<LogoSourceSpec> { Value: RegisteredLogoSource registered }) _assetId = registered.AssetId;
        if (current is GalleryValue<bool> boolean) _booleanValue = boolean.Value;
        if (current is GalleryValue<double> number) _numberText = number.Value.ToString("G", CultureInfo.InvariantCulture);
        if (current is GalleryValue<string> text) _stringValue = text.Value;
        AssetOptions = logos?.Resources.Where(resource => resource.IsAvailable)
            .Select(resource => new GalleryFieldOption(resource.Id, resource.DisplayName))
            .OrderBy(option => option.Label, StringComparer.Ordinal).ToArray() ?? [];
        ApplyCommand = new AsyncRelayCommand(() => apply(this), () => IsEditable && IsDirty);
        ResetCommand = new AsyncRelayCommand(() => reset(this), () => IsEditable);
        InitializeTypedEditor(definition, fonts);
    }

    public GalleryEditableField Field { get; }
    public bool IsTextContent => Field.Rule.Property == "text.content";
    public bool IsFontSize => Field.Rule.Property == "text.fontSize";
    public bool IsGraphicSource => Field.Rule.Property == "graphic.source";
    public bool IsBoolean => _scalarEditorKind == ScalarEditorKind.Boolean;
    public bool IsNumber => _scalarEditorKind == ScalarEditorKind.Number;
    public bool IsString => _scalarEditorKind == ScalarEditorKind.String;
    public bool IsSupported => StudioPropertySchema.Properties.ContainsKey(Field.Rule.Property);
    public bool IsEditable => IsSupported && Field.Rule.Mode == CapabilityMode.Editable;
    public bool IsLiteralText => IsTextContent && SelectedMode.Value == "literal";
    public bool IsMetadataText => IsTextContent && SelectedMode.Value == "metadata";
    public bool IsComplexText => IsTextContent && SelectedMode.Value == "original";
    public bool ShowComplexTextEditor => IsComplexText;
    public bool IsExplicitFontSize => IsFontSize && SelectedMode.Value == "explicit";
    public bool IsRegisteredGraphic => IsGraphicSource && SelectedMode.Value == "registered";
    public IReadOnlyList<GalleryFieldOption> ModeOptions { get; private set; }
    public bool HasModeOptions => ModeOptions.Count != 0;
    public IReadOnlyList<GalleryFieldOption> FontUnitOptions { get; }
    public IReadOnlyList<GalleryFieldOption> AssetOptions { get; }
    public IReadOnlyList<string> MetadataFields => MetadataFieldNames.All;
    public IReadOnlyList<GalleryFieldOption> MetadataOptions => MetadataFields.Select(name => new GalleryFieldOption(name,
        Text("Gallery_Metadata_" + name.Replace('.', '_'), System.Text.RegularExpressions.Regex.Replace(name.Replace('.', ' '), "([a-z])([A-Z])", "$1 $2")))).ToArray();
    public GalleryFieldOption? SelectedMetadata {
        get => MetadataOptions.FirstOrDefault(option => option.Value == MetadataField);
        set { if (value is not null) MetadataField = value.Value; }
    }
    public AsyncRelayCommand ApplyCommand { get; }
    public AsyncRelayCommand ResetCommand { get; }

    /// <summary>Set by a card that gives the field a role-specific name, such as "Logo 2" in a logo pair.</summary>
    internal string? LabelOverride {
        get => _labelOverride;
        set { if (SetProperty(ref _labelOverride, value)) OnPropertyChanged(nameof(Label)); }
    }
    private string? _labelOverride;

    public string Label => _labelOverride ?? Field.Rule.Property switch {
        "text.content" => Text("Gallery_FieldText", "Text"),
        "text.fontSize" => Text("Gallery_FieldFontSize", "Font size"),
        "graphic.source" => Text("Gallery_FieldLogo", "Logo"),
        "node.enabled" => Text("Gallery_FieldEnabled", "Enabled"),
        "graphic.opacity" => Text("Gallery_FieldOpacity", "Opacity"),
        "container.radius" => Text("Gallery_FieldRadius", "Corner radius"),
        "stack.gap" => Text("Gallery_FieldSpacing", "Spacing"),
        "stack.separator" => Text("Gallery_FieldSeparator", "Separator"),
        "formatting.cameraModelSymbols" => Text("Gallery_FieldCameraSymbols", "Camera model symbols"),
        "text.font.familyId" => Text("Gallery_FieldFontFamily", "Font family"),
        "graphic.assetId" => Text("Gallery_FieldGraphic", "Graphic"),
        "formatting.locale" => Text("Gallery_FieldLocale", "Formatting language"),
        _ => StudioPropertySchema.Label(char.ToUpperInvariant(Field.Rule.Property.Split('.').Last()[0]) + Field.Rule.Property.Split('.').Last()[1..]),
    };

    public string TargetLabel => !string.IsNullOrWhiteSpace(Field.Rule.DisplayGroup) ? Field.Rule.DisplayGroup : Field.Target switch {
        TemplateCapabilityTarget => Text("Gallery_TargetWatermark", "Photo watermark"),
        InfoBarCapabilityTarget => Text("Gallery_TargetInfoBar", "Information bar"),
        PlacementCapabilityTarget => Text("Gallery_TargetPlacement", "Placement"),
        NodeCapabilityTarget node => ReadableName(node.NodeId, Text("Gallery_TargetElement", "Element")),
        _ => Text("Gallery_TargetElement", "Element"),
    };

    public string ContentSummary => _textContent is null ? "" : string.Join(_textContent.Separator,
        _textContent.Segments.Select(segment => segment is LiteralSegment literal ? literal.Value
            : segment is MetadataBinding metadata ? "{" + metadata.Field + "}" : ""));

    /// <summary>True when the photo overrides the template's value for this field.</summary>
    public bool IsOverridden {
        get => _isOverridden;
        internal set { if (SetProperty(ref _isOverridden, value)) OnPropertyChanged(nameof(ShowReset)); }
    }
    private bool _isOverridden;

    /// <summary>Reset appears only where it would change something: an override or pending input.</summary>
    public bool ShowReset => IsEditable && (IsOverridden || IsDirty);

    /// <summary>True when other selected photos declare a different value for this field.</summary>
    public bool IsMixed {
        get => _isMixed;
        internal set => SetProperty(ref _isMixed, value);
    }
    private bool _isMixed;

    public bool IsDirty {
        get {
            if (!IsEditable) return false;
            try { return Signature(CandidateValue()) != _originalSignature; }
            catch (Exception exception) when (exception is InvalidOperationException or JsonException or ArgumentException) { return true; }
        }
    }

    public GalleryFieldOption SelectedMode {
        get => _selectedMode;
        set {
            if (!IsEditable || value is null || ModeOptions.FirstOrDefault(option => option.Value == value.Value) is not { } option) return;
            if (!SetProperty(ref _selectedMode, option)) return;
            foreach (var name in new[] { nameof(IsLiteralText), nameof(IsMetadataText), nameof(IsComplexText), nameof(IsExplicitFontSize), nameof(IsRegisteredGraphic), nameof(ShowComplexTextEditor), nameof(ShowTypedEditor), nameof(SelectedLogo), nameof(ShowAssetSelector) }) OnPropertyChanged(name);
            NotifyContentSelectionChanged();
            Changed();
        }
    }

    public GalleryFieldOption SelectedFontUnit {
        get => _selectedFontUnit;
        set {
            if (!IsEditable || value is null || FontUnitOptions.FirstOrDefault(option => option.Value == value.Value) is not { } option) return;
            if (SetProperty(ref _selectedFontUnit, option)) Changed();
        }
    }

    public string LiteralText {
        get => _literalText;
        set { if (IsEditable && SetProperty(ref _literalText, value ?? "")) Changed(); }
    }

    public string MetadataField {
        get => _metadataField;
        set { if (IsEditable && SetProperty(ref _metadataField, value ?? "")) { OnPropertyChanged(nameof(SelectedMetadata)); NotifyContentSelectionChanged(); Changed(); } }
    }

    public string FontSizeText {
        get => _fontSizeText;
        set { if (IsEditable && SetProperty(ref _fontSizeText, value ?? "")) Changed(); }
    }

    public string AssetId {
        get => _assetId;
        set {
            if (!IsEditable || !SetProperty(ref _assetId, value ?? "")) return;
            OnPropertyChanged(nameof(SelectedAsset));
            OnPropertyChanged(nameof(SelectedLogo));
            Changed();
        }
    }

    public GalleryFieldOption? SelectedAsset {
        get => AssetOptions.FirstOrDefault(option => option.Value == AssetId);
        set { if (value is not null) AssetId = value.Value; }
    }

    public bool BooleanValue {
        get => _booleanValue;
        set { if (IsEditable && SetProperty(ref _booleanValue, value)) Changed(); }
    }

    public string NumberText {
        get => _numberText;
        set { if (IsEditable && SetProperty(ref _numberText, value ?? "")) Changed(); }
    }

    public string StringValue {
        get => _stringValue;
        set { if (IsEditable && SetProperty(ref _stringValue, value ?? "")) { OnPropertyChanged(nameof(SelectedFontFamily)); Changed(); } }
    }

    public GalleryFieldOverride Capture() {
        if (!IsEditable) throw new InvalidOperationException(Text("Gallery_FieldReadonly", "This field cannot be edited."));
        var value = CandidateValue();
        if (value is GalleryMissingValue) throw new InvalidOperationException(Text("Gallery_FieldTemplateStyle", "Use template style"));
        if (value is GalleryValue<DesignFontSize> font) {
            if (Field.Rule.AllowedUnits.Length != 0 && !Field.Rule.AllowedUnits.Contains(font.Value.Unit)) {
                throw new InvalidOperationException(Text("Gallery_InvalidFontUnit", "Choose an allowed font size unit."));
            }
            CheckRange(font.Value.Value, font.Value.Unit == FontSizeUnit.Du ? Field.Rule.Ranges?.Du : Field.Rule.Ranges?.Pt);
        }
        if (value is GalleryValue<double> number) CheckRange(number.Value, Field.Rule.Range);
        if (value is GalleryValue<int> integer) CheckRange(integer.Value, Field.Rule.Range);
        CheckAllowed(value);
        if (value is GalleryValue<LogoSourceSpec> { Value: RegisteredLogoSource registered }
            && _logos is not null && !AssetOptions.Any(option => option.Value == registered.AssetId)) {
            throw new InvalidOperationException(Text("Gallery_InvalidLogo", "Choose an available logo."));
        }
        return new GalleryFieldOverride(Field.Target, Field.Rule.Property, value);
    }

    private GalleryOverrideValue CandidateValue() {
        if (IsSimpleStyle && SimpleStyleInherit) return new GalleryInheritValue();
        if (IsSeparatorPicker) return SeparatorCandidate();
        if (UsesTypedEditor) return TypedCandidate();
        if (IsTextContent) return new GalleryValue<DesignTextContent>(TextCandidate());
        if (IsFontSize) {
            if (SelectedMode.Value == "template") return _original;
            if (SelectedMode.Value == "inherit") return new GalleryInheritValue();
            var size = ParseNumber(FontSizeText);
            if (size <= 0) throw new InvalidOperationException(Text("Gallery_InvalidFontSize", "Enter a positive finite font size."));
            return new GalleryValue<DesignFontSize>(new DesignFontSize {
                Value = size, Unit = SelectedFontUnit.Value == "pt" ? FontSizeUnit.Pt : FontSizeUnit.Du,
            });
        }
        if (IsGraphicSource) return new GalleryValue<LogoSourceSpec>(SelectedMode.Value switch {
            "auto" => new AutoLogoSource(),
            "none" => new NoLogoSource(),
            _ => RegisteredSource(),
        });
        if (IsBoolean) return new GalleryValue<bool>(BooleanValue);
        if (IsNumber) return new GalleryValue<double>(ParseNumber(NumberText));
        if (IsString) return new GalleryValue<string>(StringValue);
        throw new InvalidOperationException(Text("Gallery_FieldUnsupported", "This field has no editor yet."));
    }

    private DesignTextContent TextCandidate() {
        var original = _textContent ?? throw new InvalidOperationException(Text("Gallery_FieldUnsupported", "This field has no editor yet."));
        if (SelectedMode.Value == "original") return !_hasAcceptedCommit && !TypedEditor.HasChanges ? original : (DesignTextContent)BuildTypedPayload()!;
        if (SelectedMode.Value == "literal") return original with { Segments = [new LiteralSegment { Value = LiteralText }] };
        if (!MetadataFieldNames.IsSupported(MetadataField)) {
            throw new InvalidOperationException(Text("Gallery_InvalidMetadata", "Choose a supported metadata field."));
        }
        var binding = _originalTextMode == "metadata" ? (MetadataBinding)original.Segments[0] : null;
        return original with { Segments = [binding is null ? new MetadataBinding { Field = MetadataField } : binding with { Field = MetadataField }] };
    }

    private RegisteredLogoSource RegisteredSource() {
        if (string.IsNullOrWhiteSpace(AssetId) || AssetId.Any(char.IsControl)) {
            throw new InvalidOperationException(Text("Gallery_InvalidLogo", "Choose an available logo."));
        }
        return new RegisteredLogoSource { AssetId = AssetId };
    }

    private double ParseNumber(string input) {
        if (!double.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number)) {
            throw new InvalidOperationException(Text("Gallery_InvalidNumber", "Enter a finite number."));
        }
        return number;
    }

    private void CheckRange(double value, NumericRange? range) {
        if ((range?.Min is { } minimum && value < minimum) || (range?.Max is { } maximum && value > maximum)) {
            throw new InvalidOperationException(Text("Gallery_FieldOutOfRange", "The value is outside this template's allowed range."));
        }
    }

    private IReadOnlyList<GalleryFieldOption> TextModes() {
        var modes = new List<GalleryFieldOption> {
            Option("literal", "Gallery_FieldLiteral", "Custom text"), Option("metadata", "Gallery_FieldMetadata", "Photo metadata"),
        };
        if (_originalTextMode == "original") modes.Insert(0, Option("original", "Gallery_FieldStructuredContent", "Structured text"));
        return modes;
    }

    private GalleryFieldOption Option(string value, string key, string fallback) => new(value, Text(key, fallback));
    private string Text(string key, string fallback) => _localization.Get(key, fallback);
    private static string Signature(GalleryOverrideValue value) => value.GetType().FullName + ":" + JsonSerializer.Serialize(value, value.GetType(), TemplateDocumentSerializer.Options);
    private static string ReadableName(string identity, string fallback) => Guid.TryParse(identity, out _) ? fallback : identity.Replace('-', ' ').Replace('_', ' ');

    private void Changed() {
        SetValidationError("");
        InputRevision = checked(InputRevision + 1);
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(ShowReset));
        ApplyCommand.NotifyCanExecuteChanged();
    }
}
