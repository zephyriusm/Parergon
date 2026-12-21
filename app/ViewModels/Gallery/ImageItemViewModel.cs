using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Images;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>
/// One collection item. Its thumbnail is a cache lease rather than an owned
/// UI bitmap, which makes virtualized-container recycling deterministic.
/// </summary>
public sealed partial class ImageItemViewModel : DisposableViewModelBase
{
    private ThumbnailLease? _thumbnailLease;

    public ImageItemViewModel(ImageProbe probe, int thumbnailLongEdge)
    {
        ArgumentNullException.ThrowIfNull(probe);
        if (thumbnailLongEdge <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(thumbnailLongEdge));
        }

        Identity            = probe.Identity;
        Version             = probe.Version;
        SourcePath          = probe.SourcePath;
        Format              = probe.Format;
        EncodedPixelSize    = probe.EncodedPixelSize;
        NormalizedPixelSize = probe.NormalizedPixelSize;
        Orientation         = probe.Orientation;
        ThumbnailKey = new ThumbnailKey(
            Identity,
            Version,
            thumbnailLongEdge,
            ThumbnailColorConfiguration.SourceIccToSrgb);
        DisplayName   = Path.GetFileName(SourcePath);
        DirectoryPath = Path.GetDirectoryName(SourcePath) ?? string.Empty;
        Metadata      = new ImageMetadata { Orientation = Orientation };
    }

    public string DisplayName
    {
        get;
    }

    public string DirectoryPath
    {
        get;
    }

    public string PhotoId
    {
        get;
    } = Guid.NewGuid().ToString("N");

    public GalleryWatermarkInstance? WatermarkInstance
    {
        get;
        internal set;
    }

    public RasterImageSize EncodedPixelSize
    {
        get;
    }

    public ImageFileFormat Format
    {
        get;
    }

    public string Identity
    {
        get;
    }

    public RasterImageSize NormalizedPixelSize
    {
        get;
    }

    public int Orientation
    {
        get;
    }

    public string SourcePath
    {
        get;
    }

    public ThumbnailKey ThumbnailKey
    {
        get;
    }

    public ImageFileVersion Version
    {
        get;
    }

    [ObservableProperty]
    public partial ImageMetadata Metadata
    {
        get;
        set;
    }

    [ObservableProperty]
    public partial bool IsSelected
    {
        get;
        set;
    }

    /// <summary>Marks the photo shown in the preview, separately from the edit and export selection.</summary>
    [ObservableProperty]
    public partial bool IsCurrent
    {
        get;
        set;
    }

    [ObservableProperty]
    public partial WriteableBitmap? ThumbnailBitmap
    {
        get;
        set;
    }

    [ObservableProperty]
    public partial ThumbnailState ThumbnailState
    {
        get;
        set;
    } = ThumbnailState.Placeholder;

    [ObservableProperty]
    public partial PhotoCropSpec Crop
    {
        get;
        set;
    } = PhotoCropSpec.None;

    public bool HasCrop => Crop.HasCrop;

    public bool IsAutoCenteredCrop => Crop.ReviewState == CropReviewState.AutoCentered;

    public NormalizedCropRect CropNormalizedRect => Crop.Region;

    public RasterImageSize CroppedPixelSize =>
        Crop.Region.IsFullFrame
            ? NormalizedPixelSize
            : PhotoCropGeometry.ComputeCroppedPixelSize(NormalizedPixelSize, Crop.Region);

    public string EffectiveCropRatioLabel => FormatCropRatioLabel(Crop, NormalizedPixelSize);

    partial void OnCropChanged(PhotoCropSpec value)
    {
        OnPropertyChanged(nameof(HasCrop));
        OnPropertyChanged(nameof(IsAutoCenteredCrop));
        OnPropertyChanged(nameof(CropNormalizedRect));
        OnPropertyChanged(nameof(CroppedPixelSize));
        OnPropertyChanged(nameof(EffectiveCropRatioLabel));
    }

    internal static string FormatCropRatioLabel(PhotoCropSpec crop, RasterImageSize orientedSourceSize)
    {
        if (!crop.HasCrop)
        {
            return string.Empty;
        }

        var isPortrait = crop.Orientation switch
        {
            CropOrientationMode.Auto => orientedSourceSize.Height > orientedSourceSize.Width,
            CropOrientationMode.Landscape => false,
            CropOrientationMode.Portrait => true,
            _ => false,
        };

        return crop.Preset switch
        {
            CropAspectPreset.Original => "1:1" == $"{orientedSourceSize.Width}:{orientedSourceSize.Height}"
                ? "1:1"
                : (isPortrait ? "Orig ↕" : "Orig"),
            CropAspectPreset.Ratio16x9 => isPortrait ? "9:16" : "16:9",
            CropAspectPreset.Ratio4x3 => isPortrait ? "3:4" : "4:3",
            CropAspectPreset.Ratio3x2 => isPortrait ? "2:3" : "3:2",
            CropAspectPreset.Ratio5x4 => isPortrait ? "4:5" : "5:4",
            CropAspectPreset.Ratio1x1 => "1:1",
            CropAspectPreset.Ratio239x100 => isPortrait ? "1:2.39" : "2.39:1",
            _ => string.Empty,
        };
    }

    public ThumbnailRequest CreateThumbnailRequest()
    {
        return new ThumbnailRequest(ThumbnailKey, SourcePath, Format, Orientation);
    }

    public void SetThumbnail(ThumbnailLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var previousLease = _thumbnailLease;
        _thumbnailLease = lease;
        ThumbnailBitmap = lease.Bitmap;
        ThumbnailState  = ThumbnailState.Ready;
        previousLease?.Dispose();
    }

    public void SetThumbnailFailure()
    {
        if (_thumbnailLease is null)
        {
            ThumbnailState = ThumbnailState.Failed;
        }
    }

    public void SetThumbnailLoading()
    {
        if (_thumbnailLease is null)
        {
            ThumbnailState = ThumbnailState.Loading;
        }
    }

    public void ClearThumbnail()
    {
        var previousLease = Interlocked.Exchange(ref _thumbnailLease, null);
        ThumbnailBitmap = null;
        if (ThumbnailState == ThumbnailState.Ready)
        {
            ThumbnailState = ThumbnailState.Placeholder;
        }

        previousLease?.Dispose();
    }

    protected override void OnDisposing()
    {
        ClearThumbnail();
    }
}
