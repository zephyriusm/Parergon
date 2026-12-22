using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>自定义模板含多条结构信息栏边时的附加厚度行。</summary>
public sealed class GalleryFrameBarSlotViewModel(
    GalleryFieldEditorViewModel editor,
    string label,
    string toolTip,
    bool allowZero)
{
    public GalleryFieldEditorViewModel Field => editor;
    public string Label => label;
    public string ToolTip => toolTip;
    public bool AllowZero => allowZero;
}

/// <summary>
/// Gallery 右侧“边框与外观”折叠卡片：提供精简的模板尺寸（边框、结构信息栏厚度）
/// 以及圆角与四向均匀阴影的单行双列临时调整；所有修改通过实例覆写生效，不改动原模板。
/// </summary>
public sealed class GalleryFrameAppearanceCardViewModel : ViewModelBase, IDisposable
{
    private readonly ILocalizationService                        _localization;
    private readonly IReadOnlyList<GalleryFieldEditorViewModel>  _fields;
    private          bool                                        _isExpanded;
    private          bool                                        _disposed;

    public GalleryFrameAppearanceCardViewModel(
        IReadOnlyList<GalleryFieldEditorViewModel> allFields,
        TemplateDefinition definition,
        ILocalizationService localization,
        Func<IReadOnlyList<GalleryFieldEditorViewModel>, Task> resetFields,
        Func<bool> canReset)
    {
        ArgumentNullException.ThrowIfNull(allFields);
        ArgumentNullException.ThrowIfNull(definition);
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        ArgumentNullException.ThrowIfNull(resetFields);
        ArgumentNullException.ThrowIfNull(canReset);

        var owned = allFields.Where(field =>
            field.Field.Target is TemplateCapabilityTarget
            && TemplateCapabilityCatalog.IsFrameAppearanceProperty(field.Field.Rule.Property)).ToArray();

        BorderField       = owned.FirstOrDefault(field => field.Field.Rule.Property == "frame.borderThickness");
        CornerRadiusField = owned.FirstOrDefault(field => field.Field.Rule.Property == "canvas.photoCornerRadius");
        ShadowField       = owned.FirstOrDefault(field => field.Field.Rule.Property == "canvas.photoShadow");

        var barSlots = new List<GalleryFrameBarSlotViewModel>();
        // 按常用阅读顺序收集结构边信息栏：底 → 左 → 顶 → 右。
        foreach (var (side, edge) in new[]
                 {
                     (FrameSide.Bottom, definition.Frame.Bottom),
                     (FrameSide.Left, definition.Frame.Left),
                     (FrameSide.Top, definition.Frame.Top),
                     (FrameSide.Right, definition.Frame.Right),
                 })
        {
            var property = TemplateCapabilityCatalog.BarThicknessProperty(side);
            var barField = owned.FirstOrDefault(field => field.Field.Rule.Property == property);
            if (barField is null || !TemplateCapabilityCatalog.TryGetEditableBarThickness(edge, out _, out var isMin))
            {
                continue;
            }

            barSlots.Add(new GalleryFrameBarSlotViewModel(
                barField,
                BarLabel(side),
                isMin
                    ? Text("Gallery_FrameBarMinHint", "Adjusts minimum thickness of the content-sized info bar")
                    : Text("Gallery_FrameBarFixedHint", "Adjusts info bar thickness"),
                allowZero: isMin));
        }

        PrimaryBarSlot = barSlots.FirstOrDefault();
        ExtraBarSlots  = barSlots.Count > 1 ? barSlots.Skip(1).ToArray() : [];

        HasAnyFrameSide = TemplateCapabilityCatalog.HasAnyFrameSide(definition);
        BorderToolTip   = HasUnequalBorders(definition)
            ? Text("Gallery_FrameBorderProportionalHint", "Scales border edges proportionally to the template")
            : Text("Gallery_FrameBorderUniformHint", "Adjusts all border edges together");
        ShadowToolTip = HasAnyFrameSide
            ? Text("Gallery_FieldShadow", "Shadow")
            : Text("Gallery_FrameShadowDisabledHint",
                "This template has no outer frame; shadow is visible only when a border exists");

        _fields = owned;
        foreach (var field in _fields)
        {
            field.PropertyChanged += OnFieldChanged;
        }

        ResetCommand = new AsyncRelayCommand(
            () =>
            {
                var modified = _fields.Where(field => field.IsOverridden || field.IsDirty).ToArray();
                return modified.Length == 0 ? Task.CompletedTask : resetFields(modified);
            },
            () => !_disposed && IsModified && canReset());
    }

    public GalleryFieldEditorViewModel? BorderField
    {
        get;
    }

    public GalleryFrameBarSlotViewModel? PrimaryBarSlot
    {
        get;
    }

    public IReadOnlyList<GalleryFrameBarSlotViewModel> ExtraBarSlots
    {
        get;
    }

    public GalleryFieldEditorViewModel? CornerRadiusField
    {
        get;
    }

    public GalleryFieldEditorViewModel? ShadowField
    {
        get;
    }

    public IReadOnlyList<GalleryFieldEditorViewModel> CardFields => _fields;

    public bool HasBorderField      => BorderField is not null;
    public bool HasPrimaryBarSlot   => PrimaryBarSlot is not null;
    public int  PrimaryBarColumn    => HasBorderField ? 1 : 0;
    public bool PrimaryBarAllowZero => PrimaryBarSlot?.AllowZero ?? false;
    public bool HasExtraBarSlots    => ExtraBarSlots.Count > 0;
    public bool HasSizeRow         => HasBorderField || HasPrimaryBarSlot;
    public bool HasAnyFrameSide    { get; }
    public bool CanEditShadow      => ShadowField is { IsEditable: true } && HasAnyFrameSide;
    public bool HasAppearanceRow   => CornerRadiusField is not null || ShadowField is not null;

    public string BorderToolTip
    {
        get;
    }

    public string ShadowToolTip
    {
        get;
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public bool IsModified => _fields.Any(editor => editor.IsOverridden || editor.IsDirty);

    public bool HasMixedValues => _fields.Any(editor => editor.IsMixed);

    public string MixedValuesText => !HasMixedValues
        ? ""
        : string.Format(_localization.Culture,
            Text("Gallery_CardMixedValues", "Varies across selected photos: {0}"),
            string.Join(", ", _fields.Where(editor => editor.IsMixed).Select(editor => editor.Label).Distinct()));

    public bool HasValidationError => _fields.Any(editor => editor.HasValidationError);

    public string ValidationError =>
        _fields.FirstOrDefault(editor => editor.HasValidationError)?.ValidationError ?? "";

    public string Summary
    {
        get
        {
            var parts = new List<string>(5);
            if (BorderField is not null)
            {
                parts.Add($"{Text("Gallery_FieldBorder", "Border")} {FormatDu(BorderField.NumberText)}");
            }

            if (PrimaryBarSlot is not null)
            {
                parts.Add($"{PrimaryBarSlot.Label} {FormatDu(PrimaryBarSlot.Field.NumberText)}");
            }

            foreach (var extra in ExtraBarSlots)
            {
                parts.Add($"{extra.Label} {FormatDu(extra.Field.NumberText)}");
            }

            if (CornerRadiusField is not null)
            {
                parts.Add($"{Text("Gallery_FieldCornerRadius", "Corner radius")} {FormatDu(CornerRadiusField.NumberText)}");
            }

            if (ShadowField is not null && HasAnyFrameSide && TryParsePositive(ShadowField.NumberText))
            {
                parts.Add($"{Text("Gallery_FieldShadow", "Shadow")} {FormatDu(ShadowField.NumberText)}");
            }

            return string.Join(" · ", parts);
        }
    }

    public AsyncRelayCommand ResetCommand
    {
        get;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var field in _fields)
        {
            field.PropertyChanged -= OnFieldChanged;
        }
    }

    private void OnFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (e.PropertyName is nameof(GalleryFieldEditorViewModel.IsOverridden)
            or nameof(GalleryFieldEditorViewModel.IsDirty)
            or nameof(GalleryFieldEditorViewModel.NumberText)
            or nameof(GalleryFieldEditorViewModel.IsMixed)
            or nameof(GalleryFieldEditorViewModel.ValidationError)
            or nameof(GalleryFieldEditorViewModel.HasValidationError))
        {
            OnPropertyChanged(nameof(IsModified));
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(HasMixedValues));
            OnPropertyChanged(nameof(MixedValuesText));
            OnPropertyChanged(nameof(HasValidationError));
            OnPropertyChanged(nameof(ValidationError));
            ResetCommand.NotifyCanExecuteChanged();
        }
    }

    private string BarLabel(FrameSide side) => side switch
    {
        FrameSide.Top => Text("Gallery_FieldTopBar", "Top bar"),
        FrameSide.Right => Text("Gallery_FieldRightBar", "Right bar"),
        FrameSide.Bottom => Text("Gallery_FieldBottomBar", "Bottom bar"),
        FrameSide.Left => Text("Gallery_FieldLeftBar", "Left bar"),
        _ => Text("Gallery_FieldBottomBar", "Bottom bar"),
    };

    private string Text(string key, string fallback) => _localization.Get(key, fallback);

    private static bool HasUnequalBorders(TemplateDefinition definition)
    {
        var values = new[] { definition.Frame.Top, definition.Frame.Right, definition.Frame.Bottom, definition.Frame.Left }
            .OfType<BorderFrameEdge>()
            .Where(edge => edge.Thickness is AbsoluteLength)
            .Select(edge => ((AbsoluteLength)edge.Thickness).Value)
            .ToArray();
        return values.Length > 1 && values.Any(value => Math.Abs(value - values[0]) > 1e-9);
    }

    private static bool TryParsePositive(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
        && double.IsFinite(value) && value > 0d;

    private static string FormatDu(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value.ToString("0.#", CultureInfo.InvariantCulture)
            : text;
}
