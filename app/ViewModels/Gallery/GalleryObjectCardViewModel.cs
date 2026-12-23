using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>Projects one stable capability target without cloning its live field editors.</summary>
public sealed partial class GalleryObjectCardViewModel : DisposableViewModelBase
{
    private readonly TemplateDefinition?                        _definition;
    private readonly FontRegistry?                              _fonts;
    private readonly IReadOnlyList<GalleryFieldEditorViewModel> _allFields;
    private readonly ILocalizationService                       _localization;
    private          bool                                       _isExpanded;

    public GalleryObjectCardViewModel(IReadOnlyList<GalleryFieldEditorViewModel> fields,
        IReadOnlyList<GalleryFieldEditorViewModel> allFields, TemplateDefinition? definition, FontRegistry? fonts,
        ILocalizationService localization, ContainerOutputContext? outputContext = null,
        Func<IReadOnlyList<GalleryFieldEditorViewModel>, Task>? resetAppearance = null,
        Func<bool>? canResetAppearance = null,
        Parergon.App.Models.Images.ImageMetadata? metadata = null, CapabilityTarget? target = null,
        IReadOnlyList<GalleryObjectCardViewModel>? rows = null)
    {
        Fields                 = fields;
        _allFields             = allFields;
        _definition            = definition;
        _fonts                 = fonts;
        _localization          = localization;
        _fontSizeOutputContext = outputContext;
        _resetAppearance       = resetAppearance;
        _canResetAppearance    = canResetAppearance;
        _metadata              = metadata;
        ResetAppearanceCommand = new AsyncRelayCommand(ResetAppearanceAsync, CanResetAppearance);
        ResetObjectCommand     = new AsyncRelayCommand(ResetObjectAsync, CanResetObject);
        Target                 = target ?? fields[0].Field.Target;
        foreach (var editor in fields.Where(editor => editor.IsTextContent))
        {
            editor.MetadataPreview = Preview;
        }

        foreach (var editor in fields.Where(editor => editor.IsGraphicSource))
        {
            editor.CameraMake = metadata?.CameraMake;
        }

        InitializeLogoPair(fields);
        InitializeCardSeparator(fields);
        InitializeComposite(rows);
        // A plain show/hide switch lives in the card heading instead of its own block; a logo pair has its own section.
        var blocks = fields.Where(editor =>
                !(editor.Field.Rule.Property == "node.enabled" && editor.IsBoolean) && !IsLogoPairField(editor))
            .GroupBy(editor => GalleryEditorBlockRegistry.KindOf(editor.Field.Rule.Property))
            .OrderBy(group => group.Key).ToArray();
        TypographyFields = blocks.FirstOrDefault(group => group.Key == GalleryEditorBlockKind.Typography)?.ToArray() ??
                           [];
        // The compact toolbar draws the common typography properties; the rest stay as editors under it.
        TypographyExtraFields = TypographyFields.Where(editor =>
            !editor.IsToolbarField && !editor.IsFontFamily && !editor.IsFontSize
            && editor.Field.Rule.Property != "text.foreground").ToArray();
        LeadingBlocks = blocks.Where(group => group.Key < GalleryEditorBlockKind.Typography).Select(CreateBlock)
            .ToArray();
        TrailingBlocks = blocks.Where(group => group.Key > GalleryEditorBlockKind.Typography).Select(CreateBlock)
            .ToArray();
        ToggleItalicCommand =
            new RelayCommand(() => SlantField?.SetToolbarValue(IsItalic ? FontSlant.Normal : FontSlant.Italic),
                () => CanToggleItalic);
        AlignLeftCommand   = new RelayCommand(() => SetAlignment("Left"), () => CanAlign("Left"));
        AlignCenterCommand = new RelayCommand(() => SetAlignment("Center"), () => CanAlign("Center"));
        AlignRightCommand  = new RelayCommand(() => SetAlignment("Right"), () => CanAlign("Right"));
        foreach (var editor in _allFields)
        {
            editor.PropertyChanged += OnFieldChanged;
        }

        RefreshStyleSummaries();
        UpdateCrossAxis();
    }

    public CapabilityTarget Target
    {
        get;
    }

    public IReadOnlyList<GalleryFieldEditorViewModel> Fields
    {
        get;
    }

    /// <summary>Blocks shown above the typography toolbar, in registry order.</summary>
    public IReadOnlyList<GalleryFieldsBlockViewModel> LeadingBlocks
    {
        get;
    }

    /// <summary>Blocks shown below the typography toolbar, in registry order.</summary>
    public IReadOnlyList<GalleryFieldsBlockViewModel> TrailingBlocks
    {
        get;
    }

    public IReadOnlyList<GalleryFieldEditorViewModel> TypographyFields
    {
        get;
    }

    public IReadOnlyList<GalleryFieldEditorViewModel> TypographyExtraFields
    {
        get;
    }

    public IEnumerable<GalleryFieldsBlockViewModel> Blocks         => LeadingBlocks.Concat(TrailingBlocks);
    public bool                                     HasMixedValues => CardFields.Any(editor => editor.IsMixed);

    public string MixedValuesText => _localization.Get("Gallery_MixedValues", "Multiple values") + ": "
        + string.Join(_localization.Get("Gallery_ListSeparator", ", "),
            CardFields.Where(editor => editor.IsMixed).Select(editor => editor.Label).Distinct());

    /// <summary>An alignment that cannot show is not a reason to draw the block.</summary>
    public bool HasTypographyBlock => TypographyFields.Any(editor => editor.Field.Rule.Property != "text.align") ||
                                      HasAlignmentControls;

    public bool ShowTypographyReset => TypographyFields.Any(editor => editor.ShowReset);
    public bool HasTypographyExtraFields => TypographyExtraFields.Count != 0;
    public bool HasToolbarErrors => ToolbarFields.Any(editor => editor.HasValidationError);
    public bool HasLeadingBlocks => LeadingBlocks.Count != 0;
    public bool HasTrailingBlocks => TrailingBlocks.Count != 0;
    public bool HasTextContent => Fields.Any(editor => editor.IsTextContent) || _rows.Any(row => row.HasTextContent);

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public string AlignmentGroup
    {
        get;
    } = "GalleryAlign-" + Guid.NewGuid().ToString("N");

    public GalleryFieldEditorViewModel? WeightField =>
        Fields.FirstOrDefault(editor => editor.Field.Rule.Property == "text.font.weight");

    public GalleryFieldEditorViewModel? SlantField =>
        Fields.FirstOrDefault(editor => editor.Field.Rule.Property == "text.font.slant");

    public GalleryFieldEditorViewModel? AlignmentField =>
        Fields.FirstOrDefault(editor => editor.Field.Rule.Property == "text.align");

    public GalleryFieldEditorViewModel? FontSizeField   => Fields.FirstOrDefault(editor => editor.IsFontSize);
    public GalleryFieldEditorViewModel? FontFamilyField => Fields.FirstOrDefault(editor => editor.IsFontFamily);

    public GalleryFieldEditorViewModel? ForegroundField =>
        Fields.FirstOrDefault(editor => editor.Field.Rule.Property == "text.foreground");

    public IReadOnlyList<GalleryFieldEditorViewModel> ToolbarFields => Fields.Where(editor =>
        editor.IsToolbarField || editor.IsFontSize || editor.IsFontFamily ||
        editor.Field.Rule.Property == "text.foreground").ToArray();

    public bool HasColorControl      => ForegroundField is not null;
    public bool HasFontFamilyControl => FontFamilyField is not null;

    public bool HasTypographyControls =>
        HasFontFamilyControl || HasFontSizeControl || HasTextToolbar || HasColorControl;

    public string ForegroundColor
    {
        get
        {
            try
            {
                if (ForegroundField?.ReadBufferedValue() is ForegroundSpec buffered)
                {
                    return buffered is SolidForeground solid ? solid.Color : "";
                }

                return (EffectiveObject("text.foreground") as SolidForeground)?.Color ?? "";
            }
            catch (Exception exception) when (exception is InvalidOperationException or JsonException)
            {
                return ForegroundField?.TypedEditor.Find("Color")?.TextValue ?? "";
            }
        }
        set => ForegroundField?.SetForegroundColor(value);
    }

    public IBrush ForegroundBrush
    {
        get
        {
            return Color.TryParse(ForegroundColor, out var color) ? new SolidColorBrush(color) : Brushes.Transparent;
        }
    }

    public bool HasTextToolbar       => WeightField is not null || SlantField is not null || HasAlignmentControls;
    public bool HasFontStyleControls => WeightField is not null || SlantField is not null;
    public bool HasWeightControl     => WeightField is not null;
    public bool HasSlantControl      => SlantField is not null;

    /// <summary>
    /// Alignment moves the lines inside the text's box, so it is offered only where the box can be wider than
    /// a line (see <see cref="ParagraphAlignmentRoom"/>).
    /// </summary>
    public bool HasAlignmentControls => AlignmentField is not null
                                        && (_definition is null || ParagraphAlignmentRoom.Has(_definition,
                                            (Target as NodeCapabilityTarget)?.NodeId));

    public  bool   IsBold        => WeightTier >= FontWeightTier.Semibold;
    public  bool   IsItalic      => Effective("text.font.slant", FontSlant.Normal) == FontSlant.Italic;
    public  bool   IsAlignLeft   => AlignmentName == "Left";
    public  bool   IsAlignCenter => AlignmentName == "Center";
    public  bool   IsAlignRight  => AlignmentName == "Right";
    private string AlignmentName => EffectiveObject("text.align")?.ToString() ?? "Left";

    /// <summary>
    /// The weights the font in use can show and the template allows: each tier the font has a face for, and
    /// a synthesized bold when it has no heavy face.
    /// </summary>
    public IReadOnlyList<GalleryFieldOption> WeightOptions
    {
        get
        {
            var options = _fonts is null ? [] : FontWeightTiers.Options(FamilyFaces);
            if (options.Count == 0)
            {
                options = [.. FontWeightTiers.All.Select(tier => new FontWeightOption(tier, false))];
            }

            var shown = WeightTier;
            GalleryFieldOption[] next =
            [
                .. options.Where(option =>
                        option.Tier == shown ||
                        WeightField?.AllowsToolbarValue(FontWeightTiers.Weight(option.Tier)) == true)
                    .Select(option => new GalleryFieldOption(FontWeightTiers.Name(option.Tier), WeightLabel(option)))
            ];
            // The same list is handed out while its content is unchanged, so the control keeps its items.
            return _weightOptions is { } current && current.SequenceEqual(next) ? current : _weightOptions = next;
        }
    }

    private GalleryFieldOption[]? _weightOptions;

    /// <summary>The weight drawn. A weight the font lacks shows as the one that stands in for it.</summary>
    public GalleryFieldOption? SelectedWeight
    {
        get
        {
            var name    = FontWeightTiers.Name(WeightTier);
            var options = WeightOptions;
            return options.FirstOrDefault(option => option.Value == name) ?? options.FirstOrDefault();
        }
        set
        {
            if (value is null || !FontWeightTiers.TryParse(value.Value, out var tier) || tier == WeightTier)
            {
                return;
            }

            WeightField?.SetToolbarValue(FontWeightTiers.Weight(tier));
        }
    }

    public bool CanEditWeight => WeightField?.IsEditable == true;

    /// <summary>Italic is always available: a font without an italic face is slanted.</summary>
    public bool CanToggleItalic =>
        SlantField?.AllowsToolbarValue(IsItalic ? FontSlant.Normal : FontSlant.Italic) == true;

    public string WeightHint => ChosenFace?.SyntheticBold == true
        ? Text("Studio_WeightSyntheticHint",
            "This font has no bold face. Bold is drawn by thickening the regular face.")
        : Text("Studio_FieldWeight", "Weight");

    public string ItalicHint => !CanToggleItalic
        ? Text("Gallery_FontStyleUnavailable", "The template does not allow this style.")
        : IsItalic && ChosenFace?.SyntheticItalic == true
            ? Text("Studio_ItalicSyntheticHint", "This font has no italic face. The upright face is slanted.")
            : Text("Gallery_TextItalic", "Italic");

    public RelayCommand ToggleItalicCommand
    {
        get;
    }

    public RelayCommand AlignLeftCommand
    {
        get;
    }

    public RelayCommand AlignCenterCommand
    {
        get;
    }

    public RelayCommand AlignRightCommand
    {
        get;
    }

    public string StyleSummary => string.Join(" · ",
        new[]
        {
            Effective("text.font.familyId", ""), WeightLabel(new FontWeightOption(WeightTier, false)),
            IsItalic ? Text("Gallery_TextItalic", "Italic") : "",
            !HasAlignmentControls ? "" : Text("Gallery_TextAlign" + AlignmentName, AlignmentName),
        }.Where(value => value.Length != 0));

    internal DesignTextContent? LiveTextContent => ContentField?.ChipContent
        ?? (Target is NodeCapabilityTarget target && FindNode(target.NodeId) is TextNode text ? text.Content : null);

    public string Name
    {
        get
        {
            var node = Target is NodeCapabilityTarget target ? FindNode(target.NodeId) : null;
            var group = Fields.Select(editor => editor.Field.Rule.DisplayGroup)
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            return GalleryCardNames.Of(node, group, _logoGroup is not null, IsComposite ? CompositeName : null,
                       _localization, liveContent: LiveTextContent)
                   ?? Fields.FirstOrDefault()?.TargetLabel ?? Text("Gallery_TargetElement", "Element");
        }
    }

    /// <summary>卡片标题左侧的语义图标类别，随内容实时联动。</summary>
    public GalleryCardIconKind IconKind
    {
        get
        {
            var node = Target is NodeCapabilityTarget target ? FindNode(target.NodeId) : null;
            var isAnchorCard = Target is InfoBarCapabilityTarget && AnchorField is not null;
            return GalleryCardNames.IconOf(node, _logoGroup is not null, isAnchorCard,
                IsComposite ? CompositeIcon : null, _localization, liveContent: LiveTextContent);
        }
    }

    public string Position => GalleryObjectPositionFormatter.Format(_definition, Target, _localization);

    private IEnumerable<Parergon.App.Models.Fonts.FontResource> FamilyFaces =>
        _fonts is null ? [] : FontWeightTiers.Family(_fonts.AvailableResources, Effective("text.font.familyId", ""));

    private FontFaceChoice? ChosenFace =>
        FontWeightTiers.Choose(FamilyFaces, Effective("text.font.weight", 400), IsItalic);

    private FontWeightTier WeightTier => ChosenFace?.Tier ?? FontWeightTiers.Of(Effective("text.font.weight", 400));

    private string WeightLabel(FontWeightOption option)
    {
        var name = Text("Studio_Weight" + FontWeightTiers.Weight(option.Tier), FontWeightTiers.Name(option.Tier));
        return option.Synthetic
            ? string.Format(CultureInfo.CurrentCulture, Text("Studio_WeightSynthetic", "{0} (synthesized)"), name)
            : name;
    }

    private bool CanAlign(string name) => AlignmentField is { IsEditable: true } editor
                                          && editor.TypedEditor.Options.FirstOrDefault(option => option.Value == name)
                                              is { } option
                                          && Enum.TryParse(StudioPropertySchema.ValueType("text.align"), option.Value,
                                              out var value) && value is not null && editor.AllowsToolbarValue(value);

    private void SetAlignment(string name)
    {
        if (CanAlign(name) && Enum.TryParse(StudioPropertySchema.ValueType("text.align"), name, out var value) &&
            value is not null)
        {
            AlignmentField!.SetToolbarValue(value);
        }
    }

    private T Effective<T>(string property, T fallback) => EffectiveObject(property) is T value ? value : fallback;

    private object? EffectiveObject(string property)
    {
        if (_definition is null)
        {
            return null;
        }

        object? result = ApplyBuffered(Select(_definition.RootTextStyle, property), null,
            _allFields.FirstOrDefault(editor =>
                editor.Field.Target is TemplateCapabilityTarget && editor.Field.Rule.Property == property));
        var nodeId = (Target as NodeCapabilityTarget)?.NodeId;
        var barId  = (Target as InfoBarCapabilityTarget)?.InfoBarId;
        var bar = _definition.InfoBars.FirstOrDefault(item =>
            item.Id == barId || nodeId is not null && FindPath(item.Root, nodeId) is not null);
        if (bar is not null)
        {
            var parent = result;
            var barField = MatchingStyleField(property,
                target => target is InfoBarCapabilityTarget info && info.InfoBarId == bar.Id);
            result = ApplyBuffered(Cascade(parent, bar.StyleId, bar.TextStyle, property), parent, barField);
            if (nodeId is not null && FindPath(bar.Root, nodeId) is { } nodes)
            {
                foreach (var node in nodes)
                {
                    parent = result;
                    var nodeField = MatchingStyleField(property,
                        target => target is NodeCapabilityTarget item && item.NodeId == node.NodeId);
                    result = ApplyBuffered(Cascade(parent, node.StyleId, node.TextStyle, property), parent, nodeField);
                }
            }
        }

        return result;
    }

    private GalleryFieldEditorViewModel? MatchingStyleField(string property, Func<CapabilityTarget, bool> matches) =>
        _allFields.FirstOrDefault(editor => editor.Field.Rule.Property == property && matches(editor.Field.Target));

    private static object? ApplyBuffered(object? declared, object? parent, GalleryFieldEditorViewModel? editor)
    {
        if (editor is null)
        {
            return declared;
        }

        try
        {
            if (editor.HasMissingBufferedDeclaration)
            {
                return declared;
            }

            return editor.InheritsBufferedStyle ? parent : editor.ReadBufferedValue();
        }
        catch (Exception exception) when (exception is InvalidOperationException or JsonException)
        {
            return declared;
        }
    }

    private object? Cascade(object? parent, string? styleId, TextStyle? inline, string property)
    {
        var declaration = Declaration(inline, property) ??
                          Declaration(_definition!.TextStyles.FirstOrDefault(style => style.StyleId == styleId),
                              property);
        return declaration is null || (bool)declaration.GetType().GetProperty("Inherit")!.GetValue(declaration)!
            ? parent
            : declaration.GetType().GetProperty("Value")!.GetValue(declaration);
    }

    private static object? Select(TextStyle? style, string property)
    {
        var declaration = Declaration(style, property);
        return declaration?.GetType().GetProperty("Value")!.GetValue(declaration);
    }

    private static object? Declaration(TextStyle? style, string property) => property switch
    {
        "text.font.familyId" => style?.Font?.FamilyId,
        "text.font.weight" => style?.Font?.Weight,
        "text.font.fallbackFamilyIds" => style?.Font?.FallbackFamilyIds,
        "text.font.slant" => style?.Font?.Slant,
        "text.fontSize" => style?.FontSize,
        "text.foreground" => style?.Foreground,
        "text.align" => style?.Alignment,
        _ => null,
    };

    private DesignNode? FindNode(string id) => _definition?.InfoBars.Select(bar => FindPath(bar.Root, id)?.Last())
        .FirstOrDefault(node => node is not null);

    private static List<DesignNode>? FindPath(DesignNode node, string id)
    {
        if (node.NodeId == id)
        {
            return [node];
        }

        if (node is ContainerNode container)
        {
            foreach (var child in container.Children)
            {
                if (FindPath(child.Node, id) is { } path)
                {
                    path.Insert(0, node);
                    return path;
                }
            }
        }

        return null;
    }

    private string Text(string key, string fallback) => _localization.Get(key, fallback);

    private GalleryFieldsBlockViewModel CreateBlock(
        IGrouping<GalleryEditorBlockKind, GalleryFieldEditorViewModel> group) =>
        new(group.Key, group.ToArray(), GalleryEditorBlockRegistry.Title(group.Key, _localization));

    private void OnFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(GalleryFieldEditorViewModel.HasValidationError))
        {
            OnPropertyChanged(nameof(HasToolbarErrors));
            return;
        }

        if (e.PropertyName is nameof(GalleryFieldEditorViewModel.ShowReset))
        {
            OnPropertyChanged(nameof(ShowTypographyReset));
            OnPropertyChanged(nameof(IsModified));
            ResetObjectCommand.NotifyCanExecuteChanged();
            return;
        }

        if (e.PropertyName is nameof(GalleryFieldEditorViewModel.BooleanValue)
            or nameof(GalleryFieldEditorViewModel.ContentSummary)
            or nameof(GalleryFieldEditorViewModel.SelectedFontFamily)
            or nameof(GalleryFieldEditorViewModel.SelectedLogo)
            or nameof(GalleryFieldEditorViewModel.SelectedSeparator)
            or nameof(GalleryFieldEditorViewModel.SelectedAnchorLabel))
        {
            RefreshCardSeparator();
            NotifyHeader();
            NotifyLogoPair();
            return;
        }

        if (e.PropertyName is nameof(GalleryFieldEditorViewModel.IsMixed))
        {
            RefreshCardSeparator();
            OnPropertyChanged(nameof(HasMixedValues));
            OnPropertyChanged(nameof(MixedValuesText));
            return;
        }

        if (e.PropertyName is not nameof(GalleryFieldEditorViewModel.IsDirty))
        {
            return;
        }

        RefreshStyleSummaries();
        UpdateCrossAxis();
        RefreshCardSeparator();
        foreach (var name in new[]
                 {
                     nameof(IsBold), nameof(IsItalic), nameof(IsAlignLeft), nameof(IsAlignCenter),
                     nameof(IsAlignRight), nameof(StyleSummary), nameof(WeightOptions), nameof(SelectedWeight),
                     nameof(WeightHint), nameof(CanToggleItalic), nameof(ItalicHint), nameof(FontSizeText),
                     nameof(ForegroundColor), nameof(ForegroundBrush)
                 })
        {
            OnPropertyChanged(name);
        }

        foreach (var command in new[] { ToggleItalicCommand, AlignLeftCommand, AlignCenterCommand, AlignRightCommand })
        {
            command.NotifyCanExecuteChanged();
        }

        NotifyHeader();
    }

    private void RefreshStyleSummaries()
    {
        foreach (var editor in Fields.Where(editor => editor.ShowEffectiveStyleSummary))
        {
            var value = EffectiveObject(editor.Field.Rule.Property);
            editor.EffectiveStyleSummary = value switch
            {
                DesignFontSize size => size.Value.ToString("G", CultureInfo.InvariantCulture) + " du",
                SolidForeground solid => solid.Color,
                AutoContrastForeground => Text("StudioType_AutoContrastForeground", "Automatic contrast"),
                null => "",
                _ => value.ToString() ?? ""
            };
        }

        // Every registered family can be chosen: a weight or slant it lacks is met by its nearest face.
        var familyField = Fields.FirstOrDefault(editor => editor.IsFontFamily);
        if (familyField is not null && _fonts is not null)
        {
            familyField.FilterFontFamilies(GalleryFieldEditorViewModel.FontFamilyOptionsFor(_fonts.AvailableResources)
                .Where(option => familyField.AllowsToolbarValue(option.Value)));
        }
    }

    protected override void OnDisposing()
    {
        foreach (var editor in _allFields)
        {
            editor.PropertyChanged -= OnFieldChanged;
        }

        DisposeRows();
    }
}
