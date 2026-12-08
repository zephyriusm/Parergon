using System.Collections.ObjectModel;
using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>One piece of a text card's content: a photo field, or a short custom text the user types.</summary>
public sealed class GalleryTextChip : ViewModelBase
{
    private readonly Action  _changed;
    private          string  _text;
    private          string? _detail;

    internal GalleryTextChip(DesignTextSegment segment, string label, string? detail, Func<bool> editable,
        Action changed)
    {
        Segment  = segment;
        Label    = label;
        _detail  = detail;
        _text    = (segment as LiteralSegment)?.Value ?? "";
        Editable = editable;
        _changed = changed;
    }

    /// <summary>The template binding this chip came from, so its formatting (prefix, unit, format) survives editing.</summary>
    internal DesignTextSegment Segment
    {
        get;
    }

    internal Func<bool> Editable
    {
        get;
    }

    public bool    IsLiteral => Segment is LiteralSegment;
    public string? Field => Segment is MetadataBinding binding ? GalleryTextFieldCatalog.SelectionField(binding) : null;

    public string Label
    {
        get;
    }

    /// <summary>The field's value on the previewed photo, shown as the chip's tooltip.</summary>
    public string? Detail
    {
        get => _detail;
        internal set => SetProperty(ref _detail, value);
    }

    /// <summary>The typed text of a custom-text chip.</summary>
    public string Text
    {
        get => _text;
        set
        {
            if (!IsLiteral || !Editable() || !SetProperty(ref _text, value ?? ""))
            {
                return;
            }

            _changed();
        }
    }

    internal DesignTextSegment ToSegment() => IsLiteral ? new LiteralSegment { Value = Text } : Segment;
}

/// <summary>A field in the "add field" list; checked while the content already shows it.</summary>
public sealed class GalleryTextFieldOption(string field, string label, string? detail) : ViewModelBase
{
    private bool _isChecked;

    public string Field
    {
        get;
    } = field;

    public string Label
    {
        get;
    } = label;

    public string? Detail
    {
        get;
        internal set;
    } = detail;

    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    public bool IsChecked
    {
        get => _isChecked;
        internal set => SetProperty(ref _isChecked, value);
    }
}

/// <summary>A fixed separator choice for joining a text card's fields.</summary>
public sealed class GalleryTextSeparatorOption(string glyph, string label, string value) : ViewModelBase
{
    private bool _isSelected;

    public string Glyph
    {
        get;
    } = glyph;

    public string Label
    {
        get;
    } = label;

    internal string Value
    {
        get;
    } = value;

    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Glyph choices match whatever padding the template used; any blank separator counts as space.</summary>
    internal bool Matches(string separator) => Value.Trim().Length == 0
        ? separator.Length != 0 && separator.Trim().Length == 0
        : separator.Trim() == Value.Trim();
}

/// <summary>
/// Text content as a row of chips. Each chip is one segment of the template's content, in
/// order, joined by the content separator; the user adds, removes and reorders fields
/// instead of choosing between fixed modes.
/// </summary>
public sealed partial class GalleryFieldEditorViewModel
{
    private readonly ObservableCollection<GalleryTextChip>      _chips         = [];
    private          string                                     _textSeparator = "";
    private          IReadOnlyList<GalleryTextFieldOption>?     _chipFieldOptions;
    private          IReadOnlyList<GalleryTextSeparatorOption>? _textSeparatorOptions;

    public ObservableCollection<GalleryTextChip> TextChips    => _chips;
    public bool                                  HasTextChips => _chips.Count != 0;

    /// <summary>The separator only shows between two fields.</summary>
    public bool IsTextSeparatorActive => IsEditable && _chips.Count >= 2;

    /// <summary>A separator only means something between two fields, so a single field hides the row.</summary>
    public bool ShowTextSeparator => _chips.Count >= 2;

    public IReadOnlyList<GalleryTextFieldOption> ChipFieldOptions =>
        !IsTextContent ? [] : _chipFieldOptions ??= BuildChipFieldOptions();

    public IReadOnlyList<GalleryTextSeparatorOption> TextSeparatorOptions =>
        !IsTextContent ? [] : _textSeparatorOptions ??= BuildTextSeparatorOptions();

    public string TextSeparator
    {
        get => _textSeparator;
        set
        {
            if (!IsEditable || !IsTextContent || !SetProperty(ref _textSeparator, value ?? ""))
            {
                return;
            }

            SyncTextSeparatorSelection();
            ChipsChanged();
        }
    }

    public GalleryTextSeparatorOption? SelectedTextSeparator
    {
        get => TextSeparatorOptions.FirstOrDefault(option => option.Matches(_textSeparator));
        set
        {
            if (value is not null && !ReferenceEquals(value, SelectedTextSeparator))
            {
                TextSeparator = value.Value;
            }
        }
    }

    /// <summary>Adds the field at the end, or removes it when the content already shows it.</summary>
    public void ToggleChipField(string field)
    {
        if (!IsEditable || !IsTextContent)
        {
            return;
        }

        var existing = _chips.FirstOrDefault(chip => chip.Field == field);
        if (existing is not null)
        {
            _chips.Remove(existing);
        }
        else
        {
            _chips.Add(CreateChip(DefaultBinding(field)));
        }

        ChipsChanged();
    }

    public GalleryTextChip? AddLiteralChip(string text = "")
    {
        if (!IsEditable || !IsTextContent)
        {
            return null;
        }

        var chip = CreateChip(new LiteralSegment { Value = text });
        _chips.Add(chip);
        ChipsChanged();
        return chip;
    }

    public void RemoveChip(GalleryTextChip chip)
    {
        if (!IsEditable || !_chips.Remove(chip))
        {
            return;
        }

        ChipsChanged();
    }

    public void MoveChip(GalleryTextChip chip, int index)
    {
        var from = _chips.IndexOf(chip);
        index = Math.Clamp(index, 0, _chips.Count - 1);
        if (!IsEditable || from < 0 || from == index)
        {
            return;
        }

        _chips.Move(from, index);
        ChipsChanged();
    }

    /// <summary>The content the chips describe, without validation, for previews and buffers.</summary>
    internal DesignTextContent? ChipContent => _textContent is null
        ? null
        : _textContent with { Segments = [.. _chips.Select(chip => chip.ToSegment())], Separator = _textSeparator };

    private void LoadChips(DesignTextContent? content)
    {
        _chips.Clear();
        foreach (var segment in content?.Segments ?? [])
        {
            _chips.Add(CreateChip(segment));
        }

        _textSeparator = content?.Separator ?? "";
    }

    private GalleryTextChip CreateChip(DesignTextSegment segment) => segment switch
    {
        MetadataBinding binding => new(binding, FieldLabel(GalleryTextFieldCatalog.SelectionField(binding)),
            _metadataPreview?.Invoke(GalleryTextFieldCatalog.SelectionField(binding)), () => IsEditable, ChipsChanged),
        _ => new(segment, Text("Gallery_TextChipLiteral", "Custom text"), null, () => IsEditable, ChipsChanged),
    };

    private string FieldLabel(string field) => field == GalleryTextFieldCatalog.GpsCoordinates
        ? Text("Gallery_Metadata_gps_coordinates", "GPS coordinates")
        : MetadataOptions.FirstOrDefault(option => option.Value == field)?.Label ?? field;

    private IReadOnlyList<GalleryTextFieldOption> BuildChipFieldOptions()
    {
        var options = GalleryTextFieldCatalog.SelectableFields
            .Select(field => new GalleryTextFieldOption(field, FieldLabel(field),
                ShowsFieldExamples ? StudioTextFieldExamples.Format(field) : _metadataPreview?.Invoke(field)))
            .ToArray();
        foreach (var option in options)
        {
            option.IsChecked = _chips.Any(chip => chip.Field == option.Field);
        }

        return options;
    }

    private IReadOnlyList<GalleryTextSeparatorOption> BuildTextSeparatorOptions()
    {
        GalleryTextSeparatorOption[] options =
        [
            new("|", Text("Gallery_SeparatorBar", "Vertical bar"), " | "),
            new("×", Text("Gallery_SeparatorCross", "Times"), " × "),
            new("␣", Text("Gallery_SeparatorSpace", "Space"), "  "),
            new("·", Text("Gallery_SeparatorDot", "Middle dot"), " · "),
            new("/", Text("Gallery_SeparatorSlash", "Slash"), " / "),
        ];
        foreach (var option in options)
        {
            option.IsSelected = option.Matches(_textSeparator);
        }

        return options;
    }

    private void SyncTextSeparatorSelection()
    {
        foreach (var option in _textSeparatorOptions ?? [])
        {
            option.IsSelected = option.Matches(_textSeparator);
        }

        OnPropertyChanged(nameof(SelectedTextSeparator));
    }

    /// <summary>Refreshes chip and list previews after the previewed photo changes.</summary>
    private void RefreshChipPreviews()
    {
        foreach (var chip in _chips)
        {
            if (chip.Field is { } field)
            {
                chip.Detail = _metadataPreview?.Invoke(field);
            }
        }

        _chipFieldOptions = null;
        OnPropertyChanged(nameof(ChipFieldOptions));
    }

    private void ChipsChanged()
    {
        foreach (var option in _chipFieldOptions ?? [])
        {
            option.IsChecked = _chips.Any(chip => chip.Field == option.Field);
        }

        foreach (var name in new[]
                 {
                     nameof(HasTextChips), nameof(IsTextSeparatorActive), nameof(ShowTextSeparator),
                     nameof(ContentSummary), nameof(LiteralText), nameof(MetadataField), nameof(SelectedMetadata),
                     nameof(IsLiteralText), nameof(IsMetadataText), nameof(IsComplexText)
                 })
        {
            OnPropertyChanged(name);
        }

        Changed();
    }

    /// <summary>
    /// A field added by the user keeps the template's own formatting when the template already
    /// shows it; otherwise it gets the usual unit or symbol ("f/2.8", "70mm", "ISO 100").
    /// </summary>
    private MetadataBinding DefaultBinding(string field)
    {
        if (field == GalleryTextFieldCatalog.GpsCoordinates)
        {
            return _textContent?.Segments.OfType<MetadataBinding>()
                       .FirstOrDefault(binding => GalleryTextFieldCatalog.SelectionField(binding) == field)
                   ?? new MetadataBinding
                   {
                       Field = MetadataFieldNames.GpsLatitude, Formatter = new GpsCoordinatesFormatter()
                   };
        }

        var binding =
            _textContent?.Segments.OfType<MetadataBinding>().FirstOrDefault(binding => binding.Field == field) ??
            CatalogBinding(field);
        return field == MetadataFieldNames.CaptureDateTimeOriginal
            ? binding with { Formatter = CatalogBinding(field).Formatter }
            : binding;
    }

    private static MetadataBinding CatalogBinding(string field)
    {
        return field switch
        {
            MetadataFieldNames.ExposureFocalLength or MetadataFieldNames.ExposureFocalLength35mm
                => new MetadataBinding
                {
                    Field = field, Formatter = new NumberFormatter { Format = "0.#", Unit = "mm" }
                },
            MetadataFieldNames.ExposureAperture => new MetadataBinding
            {
                Field = field, Formatter = new NumberFormatter { Format = "0.#" }, Prefix = "f/"
            },
            MetadataFieldNames.ExposureShutterSpeed => new MetadataBinding
            {
                Field = field, Formatter = new ShutterSpeedFormatter { Precision = 2 }, Suffix = "s"
            },
            MetadataFieldNames.ExposureIso => new MetadataBinding
            {
                Field = field, Formatter = new NumberFormatter { Format = "0" }, Prefix = "ISO "
            },
            MetadataFieldNames.ExposureCompensation => new MetadataBinding
            {
                Field = field, Formatter = new NumberFormatter { Format = "+0.#;-0.#;0", Unit = "ev" }
            },
            MetadataFieldNames.CaptureDateTimeOriginal => new MetadataBinding
            {
                Field     = field,
                Formatter = new DateTimeFormatter { Format = GalleryTextFieldCatalog.CaptureDateTimeFormat }
            },
            MetadataFieldNames.GpsAltitude => new MetadataBinding
            {
                Field = field, Formatter = new NumberFormatter { Format = "0", Unit = "m" }
            },
            _ => new MetadataBinding { Field = field },
        };
    }

    private DesignTextContent TextCandidate()
    {
        var content = ChipContent ??
                      throw new InvalidOperationException(Text("Gallery_FieldUnsupported",
                          "This field has no editor yet."));
        if (content.Segments.Length == 0)
        {
            throw new InvalidOperationException(Text("Gallery_TextNeedsField", "Choose at least one field."));
        }

        if (content.Segments.OfType<MetadataBinding>().Any(binding => !MetadataFieldNames.IsSupported(binding.Field)))
        {
            throw new InvalidOperationException(Text("Gallery_InvalidMetadata", "Choose a supported metadata field."));
        }

        // Untouched chips hand back the declared content itself.
        return _textContent is { } original && Json(original) == Json(content) ? original : content;

        static string Json(DesignTextContent value) =>
            JsonSerializer.Serialize(value, TemplateDocumentSerializer.Options);
    }

    // Single-value conveniences over the chips: a lone custom text or a lone field.
    public bool IsLiteralText  => IsTextContent && _chips is [{ IsLiteral: true }];
    public bool IsMetadataText => IsTextContent && _chips is [{ IsLiteral: false }];
    public bool IsComplexText  => IsTextContent && !IsLiteralText && !IsMetadataText;

    public string LiteralText
    {
        get => _chips is [{ IsLiteral: true } chip] ? chip.Text : "";
        set
        {
            if (!IsEditable || !IsTextContent)
            {
                return;
            }

            if (_chips is [{ IsLiteral: true } chip])
            {
                chip.Text = value ?? "";
                return;
            }

            _chips.Clear();
            _chips.Add(CreateChip(new LiteralSegment { Value = value ?? "" }));
            ChipsChanged();
        }
    }

    /// <summary>
    /// Replaces the content with one field. A plain binding keeps its prefix, suffix and missing
    /// policy; a formatted one takes the new field's usual formatting.
    /// </summary>
    public string MetadataField
    {
        get => _chips is [{ IsLiteral: false } chip] ? chip.Field! : "";
        set
        {
            if (!IsEditable || !IsTextContent || value is null || value == MetadataField)
            {
                return;
            }

            // Only authored wording (a plain binding that is not just the field's default) carries over.
            var binding = value == GalleryTextFieldCatalog.GpsCoordinates
                ? DefaultBinding(value)
                : _chips is [{ Segment: MetadataBinding { Formatter: null } plain }] &&
                  plain != CatalogBinding(plain.Field)
                    ? plain with { Field = value }
                    : DefaultBinding(value);
            if (value == MetadataFieldNames.CaptureDateTimeOriginal)
            {
                binding = binding with { Formatter = CatalogBinding(value).Formatter };
            }

            _chips.Clear();
            _chips.Add(CreateChip(binding));
            ChipsChanged();
        }
    }

    /// <summary>The chips as serialized content, for an owner that buffers it; empty when this is not text content.</summary>
    internal string ContentState => ChipState();

    internal void RestoreContentState(string state) => RestoreChipState(state);

    private string ChipState() => ChipContent is { } content
        ? JsonSerializer.Serialize(content, TemplateDocumentSerializer.Options)
        : "";

    private void RestoreChipState(string? state)
    {
        if (string.IsNullOrEmpty(state) || !IsTextContent)
        {
            return;
        }

        LoadChips(JsonSerializer.Deserialize<DesignTextContent>(state, TemplateDocumentSerializer.Options));
        _chipFieldOptions = null;
        SyncTextSeparatorSelection();
        foreach (var name in new[]
                 {
                     nameof(ChipFieldOptions), nameof(HasTextChips), nameof(IsTextSeparatorActive),
                     nameof(ShowTextSeparator), nameof(ContentSummary)
                 })
        {
            OnPropertyChanged(name);
        }
    }
}
