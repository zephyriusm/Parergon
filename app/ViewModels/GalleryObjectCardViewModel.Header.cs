using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

/// <summary>
/// The card heading (name, one-line summary, modified mark, object reset, visibility)
/// and the compact color value. All of it derives from whichever fields the template
/// exposes, so custom templates get the same heading without extra wiring.
/// </summary>
public sealed partial class GalleryObjectCardViewModel {
    private readonly ImageMetadata? _metadata;

    public AsyncRelayCommand ResetObjectCommand { get; }

    /// <summary>The frame edge or overlay the object sits in; cards are grouped by it.</summary>
    public string Region => GalleryObjectPositionFormatter.FormatRegion(_definition, Target, _localization);

    /// <summary>True when any field differs from the template, either committed or still being typed.</summary>
    public bool IsModified => Fields.Any(editor => editor.ShowReset);

    public GalleryFieldEditorViewModel? ContentField => Fields.FirstOrDefault(editor => editor.IsTextContent);
    public GalleryFieldEditorViewModel? GraphicField => Fields.FirstOrDefault(editor => editor.IsGraphicSource);
    public GalleryFieldEditorViewModel? VisibilityField => Fields.FirstOrDefault(editor => editor.Field.Rule.Property == "node.enabled" && editor.IsBoolean);
    public bool HasVisibilityToggle => VisibilityField is not null;
    public bool IsObjectVisible {
        get => VisibilityField?.BooleanValue ?? true;
        set { if (VisibilityField is { IsEditable: true } editor) editor.BooleanValue = value; }
    }
    public bool IsObjectHidden => HasVisibilityToggle && !IsObjectVisible;

    /// <summary>What the object shows on this photo and how: "ILCE-7M4 · Montserrat · 9.6 pt", "Automatic · SONY".</summary>
    public string Summary {
        get {
            var parts = new List<string?> { ContentPreview, GraphicPreview };
            if (HasTypographyBlock) {
                parts.Add(FontFamilyField?.SelectedFontFamily?.Label);
                if (FontSizeText is { Length: > 0 } size) parts.Add(size + " pt");
            }
            var summary = string.Join(" · ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
            return summary.Length != 0 ? summary : Position;
        }
    }

    private string? ContentPreview {
        get {
            if (ContentField is { } content) {
                if (content.IsMetadataText) return Preview(content.MetadataField) ?? content.SelectedContentOption?.Label;
                if (content.IsLiteralText) return Shorten(content.LiteralText);
            }
            return Target is NodeCapabilityTarget target && FindNode(target.NodeId) is TextNode text
                ? Shorten(GalleryMetadataPreview.Format(_metadata, text.Content, _localization.Culture)) : null;
        }
    }

    private string? GraphicPreview {
        get {
            if (GraphicField is not { } graphic) return null;
            if (graphic.IsRegisteredGraphic) return graphic.SelectedAsset?.Label ?? graphic.SelectedMode.Label;
            if (graphic.SelectedMode.Value != "auto") return graphic.SelectedMode.Label;
            var brand = graphic.SelectedLogo?.Detail ?? Preview(MetadataFieldNames.CameraMake);
            return brand is null ? graphic.SelectedMode.Label : graphic.SelectedMode.Label + " · " + brand;
        }
    }

    private string? Preview(string field) => GalleryMetadataPreview.Format(_metadata, field, _localization.Culture);

    private static string? Shorten(string? text) {
        var value = text?.ReplaceLineEndings(" ").Trim();
        return string.IsNullOrEmpty(value) ? null : value.Length > 32 ? value[..32] + "…" : value;
    }

    /// <summary>The text color without its "#", as RRGGBB (or AARRGGBB when translucent).</summary>
    public string ForegroundHex => Color.TryParse(ForegroundColor, out var color)
        ? color.A == 255 ? $"{color.R:X2}{color.G:X2}{color.B:X2}" : $"{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}" : "";

    /// <summary>Accepts RGB, RRGGBB or AARRGGBB with or without "#"; returns false and changes nothing otherwise.</summary>
    public bool TrySetForegroundHex(string? text) {
        var value = text?.Trim().TrimStart('#') ?? "";
        if (value.Length == 3) value = string.Concat(value.Select(digit => new string(digit, 2)));
        if (value.Length == 6) value = "FF" + value;
        if (value.Length != 8 || !uint.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _)) return false;
        if (ForegroundField is not { IsEditable: true }) return false;
        ForegroundColor = "#" + value.ToUpperInvariant();
        return true;
    }

    private IReadOnlyList<GalleryFieldEditorViewModel> ObjectResetFields => Fields.Where(editor => editor.IsEditable && editor.ShowReset).ToArray();

    private bool CanResetObject() => _resetAppearance is not null && ObjectResetFields.Count != 0 && (_canResetAppearance?.Invoke() ?? true);

    private Task ResetObjectAsync() => !CanResetObject() ? Task.CompletedTask : _resetAppearance!(ObjectResetFields);

    private void NotifyHeader() {
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(ForegroundHex));
        OnPropertyChanged(nameof(IsObjectVisible));
        OnPropertyChanged(nameof(IsObjectHidden));
    }
}
