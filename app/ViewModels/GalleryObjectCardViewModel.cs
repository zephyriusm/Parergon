using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.ViewModels;

/// <summary>Projects one stable capability target without cloning its live field editors.</summary>
public sealed partial class GalleryObjectCardViewModel : ViewModelBase, IDisposable {
    private readonly TemplateDefinition? _definition;
    private readonly FontRegistry? _fonts;
    private readonly IReadOnlyList<GalleryFieldEditorViewModel> _allFields;
    private readonly ILocalizationService _localization;
    private bool _isExpanded;

    public GalleryObjectCardViewModel(IReadOnlyList<GalleryFieldEditorViewModel> fields,
        IReadOnlyList<GalleryFieldEditorViewModel> allFields, TemplateDefinition? definition, FontRegistry? fonts,
        ILocalizationService localization, ContainerOutputContext? outputContext = null,
        Func<IReadOnlyList<GalleryFieldEditorViewModel>, Task>? resetAppearance = null, Func<bool>? canResetAppearance = null,
        Parergon.App.Models.Images.ImageMetadata? metadata = null, CapabilityTarget? target = null,
        IReadOnlyList<GalleryObjectCardViewModel>? rows = null) {
        Fields = fields;
        _allFields = allFields;
        _definition = definition;
        _fonts = fonts;
        _localization = localization;
        _fontSizeOutputContext = outputContext;
        _resetAppearance = resetAppearance;
        _canResetAppearance = canResetAppearance;
        _metadata = metadata;
        ResetAppearanceCommand = new AsyncRelayCommand(ResetAppearanceAsync, CanResetAppearance);
        ResetObjectCommand = new AsyncRelayCommand(ResetObjectAsync, CanResetObject);
        Target = target ?? fields[0].Field.Target;
        foreach (var editor in fields.Where(editor => editor.IsTextContent)) editor.MetadataPreview = Preview;
        foreach (var editor in fields.Where(editor => editor.IsGraphicSource)) editor.CameraMake = metadata?.CameraMake;
        InitializeLogoPair(fields);
        InitializeComposite(rows);
        // A plain show/hide switch lives in the card heading instead of its own block; a logo pair has its own section.
        var blocks = fields.Where(editor => !(editor.Field.Rule.Property == "node.enabled" && editor.IsBoolean) && !IsLogoPairField(editor))
            .GroupBy(editor => GalleryEditorBlockRegistry.KindOf(editor.Field.Rule.Property))
            .OrderBy(group => group.Key).ToArray();
        TypographyFields = blocks.FirstOrDefault(group => group.Key == GalleryEditorBlockKind.Typography)?.ToArray() ?? [];
        // The compact toolbar draws the common typography properties; the rest stay as editors under it.
        TypographyExtraFields = TypographyFields.Where(editor => !editor.IsToolbarField && !editor.IsFontFamily && !editor.IsFontSize
            && editor.Field.Rule.Property != "text.foreground").ToArray();
        LeadingBlocks = blocks.Where(group => group.Key < GalleryEditorBlockKind.Typography).Select(CreateBlock).ToArray();
        TrailingBlocks = blocks.Where(group => group.Key > GalleryEditorBlockKind.Typography).Select(CreateBlock).ToArray();
        ToggleBoldCommand = new RelayCommand(() => { if (ToggleBoldWeight is { } weight) WeightField?.SetToolbarValue(weight); }, () => CanToggleBold);
        ToggleItalicCommand = new RelayCommand(() => SlantField?.SetToolbarValue(IsItalic ? FontSlant.Normal : FontSlant.Italic), () => CanToggleItalic);
        AlignLeftCommand = new RelayCommand(() => SetAlignment("Left"), () => CanAlign("Left"));
        AlignCenterCommand = new RelayCommand(() => SetAlignment("Center"), () => CanAlign("Center"));
        AlignRightCommand = new RelayCommand(() => SetAlignment("Right"), () => CanAlign("Right"));
        foreach (var editor in _allFields) editor.PropertyChanged += OnFieldChanged;
        RefreshStyleSummaries();
        UpdateCrossAxis();
    }

    public CapabilityTarget Target { get; }
    public IReadOnlyList<GalleryFieldEditorViewModel> Fields { get; }
    /// <summary>Blocks shown above the typography toolbar, in registry order.</summary>
    public IReadOnlyList<GalleryFieldsBlockViewModel> LeadingBlocks { get; }
    /// <summary>Blocks shown below the typography toolbar, in registry order.</summary>
    public IReadOnlyList<GalleryFieldsBlockViewModel> TrailingBlocks { get; }
    public IReadOnlyList<GalleryFieldEditorViewModel> TypographyFields { get; }
    public IReadOnlyList<GalleryFieldEditorViewModel> TypographyExtraFields { get; }
    public IEnumerable<GalleryFieldsBlockViewModel> Blocks => LeadingBlocks.Concat(TrailingBlocks);
    public bool HasMixedValues => CardFields.Any(editor => editor.IsMixed);
    public string MixedValuesText => _localization.Get("Gallery_MixedValues", "Multiple values") + ": "
        + string.Join(_localization.Get("Gallery_ListSeparator", ", "), CardFields.Where(editor => editor.IsMixed).Select(editor => editor.Label).Distinct());
    public bool HasTypographyBlock => TypographyFields.Count != 0;
    public bool ShowTypographyReset => TypographyFields.Any(editor => editor.ShowReset);
    public bool HasTypographyExtraFields => TypographyExtraFields.Count != 0;
    public bool HasToolbarErrors => ToolbarFields.Any(editor => editor.HasValidationError);
    public bool HasLeadingBlocks => LeadingBlocks.Count != 0;
    public bool HasTrailingBlocks => TrailingBlocks.Count != 0;
    public bool HasTextContent => Fields.Any(editor => editor.IsTextContent) || _rows.Any(row => row.HasTextContent);
    public bool IsExpanded { get => _isExpanded; set => SetProperty(ref _isExpanded, value); }
    public string AlignmentGroup { get; } = "GalleryAlign-" + Guid.NewGuid().ToString("N");
    public GalleryFieldEditorViewModel? WeightField => Fields.FirstOrDefault(editor => editor.Field.Rule.Property == "text.font.weight");
    public GalleryFieldEditorViewModel? SlantField => Fields.FirstOrDefault(editor => editor.Field.Rule.Property == "text.font.slant");
    public GalleryFieldEditorViewModel? AlignmentField => Fields.FirstOrDefault(editor => editor.Field.Rule.Property == "text.align");
    public GalleryFieldEditorViewModel? FontSizeField => Fields.FirstOrDefault(editor => editor.IsFontSize);
    public GalleryFieldEditorViewModel? FontFamilyField => Fields.FirstOrDefault(editor => editor.IsFontFamily);
    public GalleryFieldEditorViewModel? ForegroundField => Fields.FirstOrDefault(editor => editor.Field.Rule.Property == "text.foreground");
    public IReadOnlyList<GalleryFieldEditorViewModel> ToolbarFields => Fields.Where(editor => editor.IsToolbarField || editor.IsFontSize || editor.IsFontFamily || editor.Field.Rule.Property == "text.foreground").ToArray();
    public bool HasFontSizeControl => FontSizeField is not null;
    public bool HasColorControl => ForegroundField is not null;
    public bool HasFontFamilyControl => FontFamilyField is not null;
    public bool HasTypographyControls => HasFontFamilyControl || HasFontSizeControl || HasTextToolbar || HasColorControl;
    public string ForegroundColor {
        get { try { return (ForegroundField?.ReadBufferedValue() as SolidForeground)?.Color ?? (EffectiveObject("text.foreground") as SolidForeground)?.Color ?? ""; } catch (Exception exception) when (exception is InvalidOperationException or JsonException) { return ForegroundField?.TypedEditor.Find("Color")?.TextValue ?? ""; } }
        set => ForegroundField?.SetForegroundColor(value);
    }
    public IBrush ForegroundBrush {
        get { return Color.TryParse(ForegroundColor, out var color) ? new SolidColorBrush(color) : Brushes.Transparent; }
    }
    public bool HasTextToolbar => WeightField is not null || SlantField is not null || AlignmentField is not null;
    public bool HasFontStyleControls => WeightField is not null || SlantField is not null;
    public bool HasWeightControl => WeightField is not null;
    public bool HasSlantControl => SlantField is not null;
    public bool HasAlignmentControls => AlignmentField is not null;
    public bool IsBold => Effective<int>("text.font.weight", 400) >= 600;
    public bool IsItalic => Effective("text.font.slant", FontSlant.Normal) == FontSlant.Italic;
    public bool IsAlignLeft => AlignmentName == "Left";
    public bool IsAlignCenter => AlignmentName == "Center";
    public bool IsAlignRight => AlignmentName == "Right";
    private string AlignmentName => EffectiveObject("text.align")?.ToString() ?? "Left";
    public bool CanToggleBold => ToggleBoldWeight is not null;
    public bool CanToggleItalic => SlantField?.AllowsToolbarValue(IsItalic ? FontSlant.Normal : FontSlant.Italic) == true && HasFace(Effective("text.font.weight", 400), !IsItalic);
    public string BoldHint => CanToggleBold ? Text("Gallery_TextBold", "Bold") : Text("Gallery_FontStyleUnavailable", "The template or font does not support this style combination.");
    public string ItalicHint => CanToggleItalic ? Text("Gallery_TextItalic", "Italic") : Text("Gallery_FontStyleUnavailable", "The template or font does not support this style combination.");
    public RelayCommand ToggleBoldCommand { get; }
    public RelayCommand ToggleItalicCommand { get; }
    public RelayCommand AlignLeftCommand { get; }
    public RelayCommand AlignCenterCommand { get; }
    public RelayCommand AlignRightCommand { get; }
    public string StyleSummary => string.Join(" · ", new[] {
        Effective("text.font.familyId", ""), IsBold ? Text("Gallery_TextBold", "Bold") : Text("Gallery_TextRegular", "Regular"),
        IsItalic ? Text("Gallery_TextItalic", "Italic") : "", AlignmentField is null ? "" : Text("Gallery_TextAlign" + AlignmentName, AlignmentName),
    }.Where(value => value.Length != 0));

    public string Name {
        get {
            var node = Target is NodeCapabilityTarget target ? FindNode(target.NodeId) : null;
            var authored = node?.DisplayName;
            if (!string.IsNullOrWhiteSpace(authored)) return authored;
            var group = Fields.Select(editor => editor.Field.Rule.DisplayGroup).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            if (group is not null) return group;
            if (IsComposite) return CompositeName();
            if (node is TextNode text) {
                if (FieldsName(text.Content) is { } fields) return fields;
                var literal = string.Join(" ", text.Content.Segments.OfType<LiteralSegment>().Select(segment => segment.Value));
                if (literal.Length != 0) return literal.Length > 28 ? literal[..28] + "…" : literal;
            }
            return node switch {
                LogoNode => Text("Gallery_ObjectLogo", "Logo"), IconNode => Text("Gallery_ObjectGraphic", "Graphic"),
                ContainerNode when _logoGroup is not null => Text("Gallery_ObjectLogo", "Logo"),
                ContainerNode => Text("Gallery_ObjectContainer", "Container"), TextNode => Text("Gallery_ObjectText", "Text"),
                _ => Fields.FirstOrDefault()?.TargetLabel ?? Text("Gallery_TargetElement", "Element"),
            };
        }
    }

    public string Position => GalleryObjectPositionFormatter.Format(_definition, Target, _localization);

    private bool HasFace(int weight, bool italic) {
        if (_fonts is null) return false;
        var families = new[] { Effective("text.font.familyId", "") }
            .Concat(EffectiveObject("text.font.fallbackFamilyIds") as IEnumerable<string> ?? [])
            .Distinct(StringComparer.Ordinal);
        return families.All(family => _fonts.AvailableResources.Any(face =>
            face.Id.StartsWith("font." + family + ".", StringComparison.Ordinal)
            && face.Weight == weight && FontStyleSelector.IsItalic(face) == italic));
    }

    private int? ToggleBoldWeight {
        get {
            if (WeightField is not { IsEditable: true } editor || _fonts is null) return null;
            var prefix = "font." + Effective("text.font.familyId", "") + ".";
            var bold = !IsBold;
            return _fonts.AvailableResources.Where(face => face.Id.StartsWith(prefix, StringComparison.Ordinal)
                && FontStyleSelector.IsItalic(face) == IsItalic && (face.Weight >= 600) == bold
                && editor.AllowsToolbarValue(face.Weight) && HasFace(face.Weight, IsItalic))
                .OrderBy(face => Math.Abs(face.Weight - (bold ? 700 : 400))).Select(face => (int?)face.Weight).FirstOrDefault();
        }
    }

    private bool CanAlign(string name) => AlignmentField is { IsEditable: true } editor
        && editor.TypedEditor.Options.FirstOrDefault(option => option.Value == name) is { } option
        && Enum.TryParse(StudioPropertySchema.ValueType("text.align"), option.Value, out var value) && value is not null && editor.AllowsToolbarValue(value);

    private void SetAlignment(string name) {
        if (CanAlign(name) && Enum.TryParse(StudioPropertySchema.ValueType("text.align"), name, out var value) && value is not null) AlignmentField!.SetToolbarValue(value);
    }

    private T Effective<T>(string property, T fallback) => EffectiveObject(property) is T value ? value : fallback;
    private object? EffectiveObject(string property) {
        if (_definition is null) return null;
        var placementId = Target switch { NodeCapabilityTarget node => node.PlacementId, InfoBarCapabilityTarget info => info.PlacementId,
            PlacementCapabilityTarget placement => placement.PlacementId, _ => null };
        object? result = ApplyBuffered(Select(_definition.RootTextStyle, property), null,
            _allFields.FirstOrDefault(editor => editor.Field.Target is TemplateCapabilityTarget && editor.Field.Rule.Property == property));
        var nodeId = (Target as NodeCapabilityTarget)?.NodeId;
        var barId = (Target as InfoBarCapabilityTarget)?.InfoBarId;
        var bar = _definition.InfoBars.FirstOrDefault(item => item.InfoBarId == barId || nodeId is not null && FindPath(item.Root, nodeId) is not null);
        if (bar is not null) {
            var parent = result;
            var barField = MatchingStyleField(property, placementId, target => target is InfoBarCapabilityTarget info && info.InfoBarId == bar.InfoBarId);
            result = ApplyBuffered(Cascade(parent, bar.StyleId, bar.TextStyle, property), parent, barField);
            if (nodeId is not null && FindPath(bar.Root, nodeId) is { } nodes) foreach (var node in nodes) {
                parent = result;
                var nodeField = MatchingStyleField(property, placementId, target => target is NodeCapabilityTarget item && item.NodeId == node.NodeId);
                result = ApplyBuffered(Cascade(parent, node.StyleId, node.TextStyle, property), parent, nodeField);
            }
        }
        return result;
    }

    private GalleryFieldEditorViewModel? MatchingStyleField(string property, string? placementId, Func<CapabilityTarget, bool> matches) =>
        _allFields.Where(editor => editor.Field.Rule.Property == property && matches(editor.Field.Target))
            .Where(editor => ScopePlacement(editor.Field.Target) is null || ScopePlacement(editor.Field.Target) == placementId)
            .OrderByDescending(editor => ScopePlacement(editor.Field.Target) is not null).FirstOrDefault();
    private static string? ScopePlacement(CapabilityTarget target) => target switch {
        NodeCapabilityTarget node => node.PlacementId, InfoBarCapabilityTarget bar => bar.PlacementId, _ => null,
    };
    private static object? ApplyBuffered(object? declared, object? parent, GalleryFieldEditorViewModel? editor) {
        if (editor is null) return declared;
        try {
            if (editor.HasMissingBufferedDeclaration) return declared;
            return editor.InheritsBufferedStyle ? parent : editor.ReadBufferedValue();
        } catch (Exception exception) when (exception is InvalidOperationException or JsonException) { return declared; }
    }

    private object? Cascade(object? parent, string? styleId, TextStyle? inline, string property) {
        var declaration = Declaration(inline, property) ?? Declaration(_definition!.TextStyles.FirstOrDefault(style => style.StyleId == styleId), property);
        return declaration is null || (bool)declaration.GetType().GetProperty("Inherit")!.GetValue(declaration)!
            ? parent : declaration.GetType().GetProperty("Value")!.GetValue(declaration);
    }
    private static object? Select(TextStyle? style, string property) {
        var declaration = Declaration(style, property);
        return declaration?.GetType().GetProperty("Value")!.GetValue(declaration);
    }
    private static object? Declaration(TextStyle? style, string property) => property switch {
        "text.font.familyId" => style?.Font?.FamilyId, "text.font.weight" => style?.Font?.Weight,
        "text.font.fallbackFamilyIds" => style?.Font?.FallbackFamilyIds,
        "text.font.slant" => style?.Font?.Slant, "text.fontSize" => style?.FontSize,
        "text.foreground" => style?.Foreground, "text.align" => style?.Alignment, _ => null,
    };
    private DesignNode? FindNode(string id) => _definition?.InfoBars.Select(bar => FindPath(bar.Root, id)?.Last()).FirstOrDefault(node => node is not null);
    private static List<DesignNode>? FindPath(DesignNode node, string id) {
        if (node.NodeId == id) return [node];
        if (node is ContainerNode container) foreach (var child in container.Children) {
            if (FindPath(child.Node, id) is { } path) { path.Insert(0, node); return path; }
        }
        return null;
    }
    /// <summary>
    /// One field names the card after itself ("Lens model"); several fields of one kind take the
    /// kind's name ("Exposure"); a mix lists the first two ("ISO · Date taken").
    /// </summary>
    private string? FieldsName(DesignTextContent content) {
        var fields = content.Segments.OfType<MetadataBinding>().Select(binding => binding.Field).Distinct().ToArray();
        if (fields.Length == 0) return null;
        var options = (Fields.FirstOrDefault() ?? _allFields.FirstOrDefault())?.MetadataOptions ?? [];
        string Label(string field) => options.FirstOrDefault(option => option.Value == field)?.Label ?? field;
        if (fields.Length == 1) return Label(fields[0]);
        var kinds = fields.Select(field => field.Split('.')[0]).Distinct().ToArray();
        if (kinds.Length == 1) return Text("Gallery_FieldKind_" + kinds[0], string.Join(" · ", fields.Take(2).Select(Label)));
        return string.Join(" · ", fields.Take(2).Select(Label)) + (fields.Length > 2 ? " …" : "");
    }

    private string Text(string key, string fallback) => _localization.Get(key, fallback);
    private GalleryFieldsBlockViewModel CreateBlock(IGrouping<GalleryEditorBlockKind, GalleryFieldEditorViewModel> group) =>
        new(group.Key, group.ToArray(), GalleryEditorBlockRegistry.Title(group.Key, _localization));
    private void OnFieldChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName is nameof(GalleryFieldEditorViewModel.HasValidationError)) {
            OnPropertyChanged(nameof(HasToolbarErrors));
            return;
        }
        if (e.PropertyName is nameof(GalleryFieldEditorViewModel.ShowReset)) {
            OnPropertyChanged(nameof(ShowTypographyReset));
            OnPropertyChanged(nameof(IsModified));
            ResetObjectCommand.NotifyCanExecuteChanged();
            return;
        }
        if (e.PropertyName is nameof(GalleryFieldEditorViewModel.BooleanValue) or nameof(GalleryFieldEditorViewModel.ContentSummary)
            or nameof(GalleryFieldEditorViewModel.SelectedFontFamily) or nameof(GalleryFieldEditorViewModel.SelectedLogo)
            or nameof(GalleryFieldEditorViewModel.SelectedSeparator)) {
            NotifyHeader();
            NotifyLogoPair();
            return;
        }
        if (e.PropertyName is nameof(GalleryFieldEditorViewModel.IsMixed)) {
            OnPropertyChanged(nameof(HasMixedValues));
            OnPropertyChanged(nameof(MixedValuesText));
            return;
        }
        if (e.PropertyName is not nameof(GalleryFieldEditorViewModel.IsDirty)) return;
        RefreshStyleSummaries();
        UpdateCrossAxis();
        foreach (var name in new[] { nameof(IsBold), nameof(IsItalic), nameof(IsAlignLeft), nameof(IsAlignCenter), nameof(IsAlignRight), nameof(StyleSummary), nameof(CanToggleBold), nameof(CanToggleItalic), nameof(BoldHint), nameof(ItalicHint), nameof(FontSizeText), nameof(ForegroundColor), nameof(ForegroundBrush) }) OnPropertyChanged(name);
        foreach (var command in new[] { ToggleBoldCommand, ToggleItalicCommand, AlignLeftCommand, AlignCenterCommand, AlignRightCommand }) command.NotifyCanExecuteChanged();
        NotifyHeader();
    }
    private void RefreshStyleSummaries() {
        foreach (var editor in Fields.Where(editor => editor.ShowEffectiveStyleSummary)) {
            var value = EffectiveObject(editor.Field.Rule.Property);
            editor.EffectiveStyleSummary = value switch { DesignFontSize size => size.Value.ToString("G", CultureInfo.InvariantCulture) + " " + size.Unit.ToString().ToLowerInvariant(),
                SolidForeground solid => solid.Color, null => "", _ => value.ToString() ?? "" };
        }
        var familyField = Fields.FirstOrDefault(editor => editor.IsFontFamily);
        if (familyField is not null && _fonts is not null) {
            var weight = Effective("text.font.weight", 400);
            var italic = IsItalic;
            var options = GalleryFieldEditorViewModel.FontFamilyOptionsFor(_fonts.AvailableResources
                .Where(face => face.Weight == weight && FontStyleSelector.IsItalic(face) == italic))
                .Where(option => familyField.AllowsToolbarValue(option.Value));
            familyField.FilterFontFamilies(options);
        }
    }
    public void Dispose() {
        foreach (var editor in _allFields) editor.PropertyChanged -= OnFieldChanged;
        DisposeRows();
    }
}
