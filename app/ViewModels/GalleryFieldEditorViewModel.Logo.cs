using Parergon.App.Models.Logos;

namespace Parergon.App.ViewModels;

/// <summary>Which file a logo thumbnail draws, and whether it is a single-color design that follows the theme text color.</summary>
/// <param name="DarkPath">
/// The white design of a color logo, drawn in the theme text color on dark backgrounds where
/// the color artwork's black lettering would disappear.
/// </param>
public sealed record GalleryLogoThumbnailSource(string Path, LogoFormat Format, bool IsMonochrome, string? DarkPath = null, LogoFormat DarkFormat = LogoFormat.Svg);

/// <summary>One tile of the logo picker: automatic, none, or a registered logo.</summary>
/// <param name="mode">"auto", "none" or "registered", matching <see cref="GalleryFieldEditorViewModel.ModeOptions"/>.</param>
/// <param name="detail">For the automatic tile, the brand this photo resolves to.</param>
/// <param name="caption">The short tile caption; brands with several logos name the design ("Symbol", "G Master").</param>
public sealed class GalleryLogoOption(string mode, string assetId, string label, string? detail, GalleryLogoThumbnailSource? thumbnail, string? caption = null)
    : ViewModelBase {
    private bool _isSelected;

    public string Mode { get; } = mode;
    public string AssetId { get; } = assetId;
    public string Label { get; } = label;
    public string? Detail { get; } = detail;
    public GalleryLogoThumbnailSource? Thumbnail { get; } = thumbnail;
    public string TileCaption { get; } = caption ?? label;
    public bool HasThumbnail => Thumbnail is not null;
    public bool IsNone => Mode == "none";
    public bool IsAutomatic => Mode == "auto";
    public bool HasDetail => !string.IsNullOrEmpty(Detail);
    /// <summary>Full name for tooltips and accessibility: "Automatic · Sony".</summary>
    public string Description => HasDetail ? Label + " · " + Detail : Label;

    /// <summary>True for the tile matching the field's current value; drives the tile's selected style.</summary>
    public bool IsSelected {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }
}

/// <summary>
/// The logo field as one thumbnail picker. Choosing a tile sets mode and asset together,
/// so a registered logo never passes through an incomplete "choose logo" state.
/// </summary>
public sealed partial class GalleryFieldEditorViewModel {
    private string? _cameraMake;
    private IReadOnlyList<GalleryLogoOption>? _logoOptions;

    /// <summary>The photo's camera make, which decides what "automatic" shows.</summary>
    internal string? CameraMake {
        get => _cameraMake;
        set {
            if (_cameraMake == value) return;
            _cameraMake = value;
            _logoOptions = null;
            OnPropertyChanged(nameof(LogoOptions));
            OnPropertyChanged(nameof(SelectedLogo));
        }
    }

    public bool IsLogoPicker => IsGraphicSource && _logos is not null;

    public IReadOnlyList<GalleryLogoOption> LogoOptions => _logoOptions ??= BuildLogoOptions();

    public GalleryLogoOption? SelectedLogo {
        get => LogoOptions.FirstOrDefault(option => option.Mode == SelectedMode.Value
            && (option.Mode != "registered" || option.AssetId == AssetId));
        set {
            if (!IsEditable || value is null || ReferenceEquals(value, SelectedLogo)) return;
            if (value.Mode == "registered" && _assetId != value.AssetId) {
                _assetId = value.AssetId;
                OnPropertyChanged(nameof(AssetId));
                OnPropertyChanged(nameof(SelectedAsset));
            }
            if (SelectedMode.Value != value.Mode && ModeOptions.FirstOrDefault(option => option.Value == value.Mode) is { } mode) {
                SelectedMode = mode;
            } else {
                Changed();
            }
            OnPropertyChanged(nameof(SelectedLogo));
        }
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e) {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(SelectedLogo) && _logoOptions is { } options) {
            var selected = SelectedLogo;
            foreach (var option in options) option.IsSelected = ReferenceEquals(option, selected);
        }
        if (e.PropertyName == nameof(SelectedSeparator)) SyncSeparatorSelection();
    }

    private IReadOnlyList<GalleryLogoOption> BuildLogoOptions() {
        if (!IsGraphicSource || _logos is null) return [];
        var available = _logos.Resources.Where(resource => resource.IsAvailable).ToArray();
        var automaticId = _logos.TryResolveAssetIdByMake(CameraMake) ?? _logos.TryGetFallbackAssetId();
        var automatic = available.FirstOrDefault(resource => resource.Id == automaticId);
        var options = new List<GalleryLogoOption> {
            new("auto", "", Text("Gallery_FieldAutomatic", "Automatic"), automatic?.BrandName, automatic is null ? null : Thumbnail(automatic)),
            new("none", "", Text("Gallery_FieldNone", "None"), null, null),
        };
        options.AddRange(AssetOptions.Select(option => available.First(resource => resource.Id == option.Value))
            .Select(resource => new GalleryLogoOption("registered", resource.Id, resource.DisplayName, null, Thumbnail(resource),
                resource.HasMultipleBrandLogos ? resource.Name : null)));
        var selected = options.FirstOrDefault(option => option.Mode == SelectedMode.Value && (option.Mode != "registered" || option.AssetId == AssetId));
        if (selected is not null) selected.IsSelected = true;
        return options;
    }

    /// <summary>Color designs keep their colors; otherwise the black (or white) design is drawn in the theme text color.</summary>
    internal static GalleryLogoThumbnailSource? Thumbnail(LogoResource resource) {
        // A color logo that also ships a white design (Fujifilm, OPPO) draws it in the theme text color on dark backgrounds.
        var dark = resource.WhiteVariant is { IsAvailable: true } whiteVariant ? whiteVariant : null;
        if (resource.ColorVariant is { IsAvailable: true } color) return new(color.AbsolutePath, color.Format, false, dark?.AbsolutePath, dark?.Format ?? LogoFormat.Svg);
        if (resource.BlackVariant is { IsAvailable: true } black) return new(black.AbsolutePath, black.Format, true);
        if (resource.WhiteVariant is { IsAvailable: true } white) return new(white.AbsolutePath, white.Format, true);
        return resource.IsAvailable ? new(resource.AbsolutePath, resource.Format, true) : null;
    }
}
