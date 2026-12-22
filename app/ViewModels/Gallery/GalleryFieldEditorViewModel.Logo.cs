using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>Which file a logo thumbnail draws, and whether it is a single-color design that follows the theme text color.</summary>
/// <param name="DarkPath">
/// The white design of a color logo, drawn in the theme text color on dark backgrounds where
/// the color artwork's black lettering would disappear.
/// </param>
public sealed record GalleryLogoThumbnailSource(
    string Path,
    LogoFormat Format,
    bool IsMonochrome,
    string? DarkPath = null,
    LogoFormat DarkFormat = LogoFormat.Svg);

/// <summary>One tile of the logo picker: automatic, none, a registered logo, or a brand that opens its logos.</summary>
/// <param name="mode">
/// "auto", "none" or "registered", matching <see cref="GalleryFieldEditorViewModel.ModeOptions"/>; "brand" for a
/// first-level tile that groups a brand's several logos in <paramref name="children"/>.
/// </param>
/// <param name="detail">For the automatic tile, the brand this photo resolves to.</param>
/// <param name="caption">The short tile caption; brands with several logos name the design ("Symbol", "G Master").</param>
public sealed class GalleryLogoOption(
    string mode,
    string assetId,
    string label,
    string? detail,
    GalleryLogoThumbnailSource? thumbnail,
    string? caption = null,
    string? brandId = null,
    IReadOnlyList<GalleryLogoOption>? children = null)
    : ViewModelBase
{
    private bool _isSelected;

    public string Mode
    {
        get;
    } = mode;

    public string AssetId
    {
        get;
    } = assetId;

    public string Label
    {
        get;
    } = label;

    public string? Detail
    {
        get;
    } = detail;

    public GalleryLogoThumbnailSource? Thumbnail
    {
        get;
    } = thumbnail;

    public string TileCaption
    {
        get;
    } = caption ?? label;

    public bool HasThumbnail => Thumbnail is not null;
    public bool IsNone       => Mode == "none";
    public bool IsAutomatic  => Mode == "auto";
    public bool HasDetail    => !string.IsNullOrEmpty(Detail);

    public string? BrandId
    {
        get;
    } = brandId;

    /// <summary>A brand tile's logos, shown on the second level of the picker.</summary>
    public IReadOnlyList<GalleryLogoOption> Children
    {
        get;
    } = children ?? [];

    public bool   HasChildren => Children.Count != 0;
    public string ChildCount  => Children.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Inline suffix shown beside the label on a shared baseline (e.g. "\u2002Sony").</summary>
    public string DetailInlineText => HasDetail ? "\u2002" + Detail : string.Empty;

    /// <summary>Full name for tooltips and accessibility: "Automatic · Sony".</summary>
    public string Description => HasDetail ? Label + " · " + Detail : Label;

    /// <summary>True for the tile matching the field's current value; drives the tile's selected style.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }
}

/// <summary>
/// The logo field as one thumbnail picker. Choosing a tile sets mode and asset together,
/// so a registered logo never passes through an incomplete "choose logo" state.
/// </summary>
public sealed partial class GalleryFieldEditorViewModel
{
    private string?                           _cameraMake;
    private IReadOnlyList<GalleryLogoOption>? _logoOptions;
    private IReadOnlyList<GalleryLogoOption>? _logoTiles;
    private GalleryLogoOption?                _browsedBrand;

    /// <summary>The photo's camera make, which decides what "automatic" shows.</summary>
    internal string? CameraMake
    {
        get => _cameraMake;
        set
        {
            if (_cameraMake == value)
            {
                return;
            }

            _cameraMake   = value;
            _logoOptions  = null;
            _logoTiles    = null;
            _browsedBrand = null;
            OnPropertyChanged(nameof(LogoOptions));
            OnPropertyChanged(nameof(LogoTiles));
            OnPropertyChanged(nameof(BrowsedBrand));
            OnPropertyChanged(nameof(IsBrowsingBrand));
            OnPropertyChanged(nameof(VisibleLogoTiles));
            OnPropertyChanged(nameof(SelectedLogo));
        }
    }

    public bool IsLogoPicker => IsGraphicSource && _logos is not null;

    /// <summary>Every choice as one flat list: automatic, none, then each registered logo.</summary>
    public IReadOnlyList<GalleryLogoOption> LogoOptions => _logoOptions ??= BuildLogoOptions();

    /// <summary>
    /// The picker's first level: automatic, none, then one tile per brand. A brand with one logo
    /// is that logo; a brand with several is a tile that opens them.
    /// </summary>
    public IReadOnlyList<GalleryLogoOption> LogoTiles => _logoTiles ??= BuildLogoTiles();

    /// <summary>The brand whose logos the picker shows on its second level, or null on the first level.</summary>
    public GalleryLogoOption? BrowsedBrand
    {
        get => _browsedBrand;
        set
        {
            if (value is { HasChildren: false } || !SetProperty(ref _browsedBrand, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IsBrowsingBrand));
            OnPropertyChanged(nameof(VisibleLogoTiles));
        }
    }

    public bool                             IsBrowsingBrand  => BrowsedBrand is not null;
    public IReadOnlyList<GalleryLogoOption> VisibleLogoTiles => BrowsedBrand?.Children ?? LogoTiles;

    public GalleryLogoOption? SelectedLogo
    {
        get => LogoOptions.FirstOrDefault(option => option.Mode == SelectedMode.Value
                                                    && (option.Mode != "registered" || string.Equals(option.AssetId, AssetId, StringComparison.OrdinalIgnoreCase)));
        set
        {
            if (!IsEditable || value is null || ReferenceEquals(value, SelectedLogo))
            {
                return;
            }

            if (value.Mode == "registered" && _assetId != value.AssetId)
            {
                _assetId = value.AssetId;
                OnPropertyChanged(nameof(AssetId));
                OnPropertyChanged(nameof(SelectedAsset));
            }

            if (SelectedMode.Value != value.Mode && ModeOptions.FirstOrDefault(option => option.Value == value.Mode) is
                    { } mode)
            {
                SelectedMode = mode;
            }
            else
            {
                Changed();
            }

            OnPropertyChanged(nameof(SelectedLogo));
        }
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(SelectedLogo) && _logoOptions is { } options)
        {
            var selected = SelectedLogo;
            foreach (var option in options)
            {
                option.IsSelected = ReferenceEquals(option, selected);
            }

            if (_logoTiles is { } tiles)
            {
                SyncBrandTiles(tiles);
            }
        }

        if (e.PropertyName == nameof(SelectedSeparator))
        {
            SyncSeparatorSelection();
        }
    }

    private IReadOnlyList<GalleryLogoOption> BuildLogoOptions()
    {
        if (!IsGraphicSource || _logos is null)
        {
            return [];
        }

        var available   = _logos.Resources.Where(resource => resource.IsAvailable).ToArray();
        var automaticId = _logos.TryResolveAssetIdByMake(
            CameraMake,
            _templateAutoLogo.Prefer,
            allowOtherKind: _templateAutoLogo.Fallback == AutoLogoFallback.OtherKind);
        var automatic = automaticId is null
            ? null
            : available.FirstOrDefault(resource => string.Equals(resource.Id, automaticId, StringComparison.OrdinalIgnoreCase));
        var automaticDetail = automatic?.BrandName
            ?? (_templateAutoLogo.Fallback == AutoLogoFallback.Text
                ? Services.Images.CameraMakeFormatter.FormatUppercase(CameraMake)
                : null);
        var options = new List<GalleryLogoOption>
        {
            new("auto", "", Text("Gallery_FieldAutomatic", "Automatic"), automaticDetail,
                automatic is null ? null : Thumbnail(automatic)),
            new("none", "", Text("Gallery_FieldNone", "None"), null, null),
        };
        options.AddRange(AssetOptions.Select(option => available.First(resource => resource.Id == option.Value))
            .Select(resource => new GalleryLogoOption("registered", resource.Id, resource.DisplayName, null,
                Thumbnail(resource),
                resource.HasMultipleBrandLogos ? resource.Name : null, resource.BrandId)));
        var selected = options.FirstOrDefault(option =>
            option.Mode == SelectedMode.Value
            && (option.Mode != "registered" || string.Equals(option.AssetId, AssetId, StringComparison.OrdinalIgnoreCase)));
        if (selected is not null)
        {
            selected.IsSelected = true;
        }

        return options;
    }

    private IReadOnlyList<GalleryLogoOption> BuildLogoTiles()
    {
        var options = LogoOptions;
        if (options.Count == 0 || _logos is null)
        {
            return [];
        }

        var resources = _logos.Resources.ToArray();
        var brandNames = resources.GroupBy(resource => resource.BrandId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().BrandName, StringComparer.Ordinal);
        var order = resources.Select((resource, index) => (resource.Id, index))
            .ToDictionary(item => item.Id, item => item.index, StringComparer.Ordinal);
        var tiles = options.Take(2).ToList();
        // Brands keep the name order of the flat list; inside a brand the registry order holds,
        // so its tile shows the brand's lead design (Sony "S", not "Alpha").
        foreach (var brand in options.Skip(2)
                     .GroupBy(option => option.BrandId ?? option.AssetId, StringComparer.OrdinalIgnoreCase))
        {
            var logos      = brand.OrderBy(option => order.GetValueOrDefault(option.AssetId, int.MaxValue)).ToArray();
            var name       = brandNames.GetValueOrDefault(brand.Key) ?? logos[0].Label;
            var cover      = _logos.GetBrandCover(brand.Key, _templateAutoLogo.Prefer);
            var coverThumb = (cover is null
                ? null
                : logos.FirstOrDefault(option => string.Equals(option.AssetId, cover.Id, StringComparison.OrdinalIgnoreCase))?.Thumbnail)
                ?? logos[0].Thumbnail;
            tiles.Add(logos.Length == 1
                ? logos[0]
                : new GalleryLogoOption("brand", "", name, null, coverThumb, name, brand.Key, logos));
        }

        SyncBrandTiles(tiles);
        return tiles;
    }

    private static AutoLogoSource? ResolveTemplateAutoLogo(
        Models.Templates.Documents.TemplateDefinition? definition,
        Models.Templates.Documents.CapabilityTarget target)
    {
        if (definition is null || target is not Models.Templates.Documents.NodeCapabilityTarget nodeTarget)
        {
            return null;
        }

        static Models.Templates.Documents.DesignNode? Find(Models.Templates.Documents.DesignNode node, string nodeId)
        {
            if (node.NodeId == nodeId)
            {
                return node;
            }

            if (node is Models.Templates.Documents.ContainerNode container)
            {
                foreach (var child in container.Children)
                {
                    if (Find(child.Node, nodeId) is { } match)
                    {
                        return match;
                    }
                }
            }

            return null;
        }

        foreach (var bar in definition.InfoBars)
        {
            if (Find(bar.Root, nodeTarget.NodeId) is Models.Templates.Documents.LogoNode
                {
                    Source: AutoLogoSource auto
                })
            {
                return auto;
            }
        }

        return null;
    }

    private static void SyncBrandTiles(IEnumerable<GalleryLogoOption> tiles)
    {
        foreach (var tile in tiles.Where(tile => tile.HasChildren))
        {
            tile.IsSelected = tile.Children.Any(child => child.IsSelected);
        }
    }

    /// <summary>Color designs keep their colors; otherwise the mono design is drawn in the theme text color.</summary>
    internal static GalleryLogoThumbnailSource? Thumbnail(LogoResource resource)
    {
        var dark = resource.OnDarkVariant is { IsAvailable: true } onDarkVariant ? onDarkVariant : null;
        if (resource.ColorVariant is { IsAvailable: true } color)
        {
            return new(color.AbsolutePath, color.Format, false, dark?.AbsolutePath, dark?.Format ?? LogoFormat.Svg);
        }

        if (resource.MonoVariant is { IsAvailable: true } mono)
        {
            return new(mono.AbsolutePath, mono.Format, true);
        }

        if (dark is not null)
        {
            return new(dark.AbsolutePath, dark.Format, false);
        }

        return resource.IsAvailable ? new(resource.AbsolutePath, resource.Format, true) : null;
    }
}
