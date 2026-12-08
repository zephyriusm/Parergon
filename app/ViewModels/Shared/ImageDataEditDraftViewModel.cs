using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Shared;

/// <summary>
/// 照片信息（EXIF）编辑草稿：支持单张编辑与独立批量修改（留空不变 / 输入覆写 / 显式清除），
/// 与已确认元数据隔离并在焦距与等效焦距间提供仅展示不写入的实时参考换算。
/// </summary>
public sealed class ImageDataEditDraftViewModel : ViewModelBase
{
    public const string FieldArtist         = "Artist";
    public const string FieldGpsCoordinates = "GpsCoordinates";
    public const string FieldCameraMake     = "CameraMake";
    public const string FieldCameraModel    = "CameraModel";
    public const string FieldLensMake       = "LensMake";
    public const string FieldLensModel      = "LensModel";
    public const string FieldFocalLength    = "FocalLength";
    public const string FieldFocalLength35  = "FocalLength35mm";
    public const string FieldAperture       = "Aperture";
    public const string FieldShutter        = "Shutter";
    public const string FieldIso            = "Iso";
    public const string FieldCaptured       = "Captured";

    private const double DefaultCropFactor = 1.5d;

    private readonly ImageMetadata?       _source;
    private readonly ILocalizationService _localizationService;
    private readonly string[]             _initialValues;
    private readonly string[]             _originalValues;
    private readonly double               _focalCropFactor;

    private string _artistText;
    private string _gpsCoordinatesText;
    private string _cameraMakeText;
    private string _cameraModelText;
    private string _lensMakeText;
    private string _lensModelText;
    private string _focalLengthText;
    private string _focalLength35mmText;
    private string _apertureText;
    private string _shutterText;
    private string _isoText;
    private string _capturedText;
    private bool   _isLensMakeExpanded;

    private bool _isArtistCleared;
    private bool _isGpsCoordinatesCleared;
    private bool _isCameraMakeCleared;
    private bool _isCameraModelCleared;
    private bool _isLensMakeCleared;
    private bool _isLensModelCleared;
    private bool _isFocalLengthCleared;
    private bool _isFocalLength35mmCleared;
    private bool _isApertureCleared;
    private bool _isShutterCleared;
    private bool _isIsoCleared;
    private bool _isCapturedCleared;

    private string? _gpsCoordinatesError;
    private string? _focalLengthError;
    private string? _focalLength35mmError;
    private string? _apertureError;
    private string? _shutterError;
    private string? _isoError;
    private string? _capturedError;

    public ImageDataEditDraftViewModel(ImageMetadata source, ILocalizationService? localizationService = null)
        : this(source ?? throw new ArgumentNullException(nameof(source)), localizationService, isBatchMode: false, originalSource: null)
    {
    }

    public ImageDataEditDraftViewModel(
        ImageMetadata? source,
        ILocalizationService? localizationService,
        bool isBatchMode,
        ImageMetadata? originalSource = null)
    {
        if (!isBatchMode && source is null)
        {
            throw new ArgumentNullException(nameof(source));
        }

        _source              = source;
        _localizationService = localizationService ?? LocalizationService.English;
        IsBatchMode          = isBatchMode;
        _focalCropFactor     = ResolveCropFactor(source, isBatchMode);

        if (isBatchMode)
        {
            _artistText          = string.Empty;
            _gpsCoordinatesText  = string.Empty;
            _cameraMakeText      = string.Empty;
            _cameraModelText     = string.Empty;
            _lensMakeText        = string.Empty;
            _lensModelText       = string.Empty;
            _focalLengthText     = string.Empty;
            _focalLength35mmText = string.Empty;
            _apertureText        = string.Empty;
            _shutterText         = string.Empty;
            _isoText             = string.Empty;
            _capturedText        = string.Empty;
            _initialValues =
            [
                string.Empty, string.Empty, string.Empty, string.Empty,
                string.Empty, string.Empty, string.Empty, string.Empty,
                string.Empty, string.Empty, string.Empty, string.Empty,
            ];
            _originalValues = [.. _initialValues];
        }
        else
        {
            var initial = FormatMetadataFields(source!);
            _initialValues  = initial;
            _originalValues = originalSource is not null ? FormatMetadataFields(originalSource) : [.. initial];

            _artistText          = initial[0];
            _gpsCoordinatesText  = initial[1];
            _cameraMakeText      = initial[2];
            _cameraModelText     = initial[3];
            _lensMakeText        = initial[4];
            _lensModelText       = initial[5];
            _focalLengthText     = initial[6];
            _focalLength35mmText = initial[7];
            _apertureText        = initial[8];
            _shutterText         = initial[9];
            _isoText             = initial[10];
            _capturedText        = initial[11];
        }

        _isLensMakeExpanded     = !isBatchMode && !string.IsNullOrWhiteSpace(_lensMakeText);
        ToggleClearFieldCommand = new RelayCommand<string?>(ToggleClearField, _ => IsBatchMode);
        ExpandLensMakeCommand   = new RelayCommand(() => IsLensMakeExpanded = true);
    }

    public bool IsBatchMode
    {
        get;
    }

    public IRelayCommand<string?> ToggleClearFieldCommand
    {
        get;
    }

    public IRelayCommand ExpandLensMakeCommand
    {
        get;
    }

    public bool IsLensMakeExpanded
    {
        get => _isLensMakeExpanded;
        set
        {
            if (SetProperty(ref _isLensMakeExpanded, value))
            {
                OnPropertyChanged(nameof(ShowAddLensMakeButton));
            }
        }
    }

    public bool ShowAddLensMakeButton => !IsLensMakeExpanded;

    public void TryAutoCollapseLensMake()
    {
        if (!IsLensMakeCleared && string.IsNullOrWhiteSpace(_lensMakeText))
        {
            IsLensMakeExpanded = false;
        }
    }

    /// <summary>单张编辑态下将草稿原地还原为原图初始值，并按原图镜头厂商状态收起/展开。</summary>
    public void RestoreToOriginal()
    {
        if (IsBatchMode)
        {
            return;
        }

        _artistText          = _originalValues[0];
        _gpsCoordinatesText  = _originalValues[1];
        _cameraMakeText      = _originalValues[2];
        _cameraModelText     = _originalValues[3];
        _lensMakeText        = _originalValues[4];
        _lensModelText       = _originalValues[5];
        _focalLengthText     = _originalValues[6];
        _focalLength35mmText = _originalValues[7];
        _apertureText        = _originalValues[8];
        _shutterText         = _originalValues[9];
        _isoText             = _originalValues[10];
        _capturedText        = _originalValues[11];

        GpsCoordinatesError  = null;
        FocalLengthError     = null;
        FocalLength35mmError = null;
        ApertureError        = null;
        ShutterError         = null;
        IsoError             = null;
        CapturedError        = null;

        OnPropertyChanged(nameof(ArtistText));
        OnPropertyChanged(nameof(GpsCoordinatesText));
        OnPropertyChanged(nameof(CameraMakeText));
        OnPropertyChanged(nameof(CameraModelText));
        OnPropertyChanged(nameof(CameraText));
        OnPropertyChanged(nameof(LensMakeText));
        OnPropertyChanged(nameof(LensModelText));
        OnPropertyChanged(nameof(LensText));
        OnPropertyChanged(nameof(FocalLengthText));
        OnPropertyChanged(nameof(FocalLength35mmText));
        OnPropertyChanged(nameof(ApertureText));
        OnPropertyChanged(nameof(ShutterText));
        OnPropertyChanged(nameof(IsoText));
        OnPropertyChanged(nameof(CapturedText));

        IsLensMakeExpanded = !string.IsNullOrWhiteSpace(_lensMakeText);
        NotifyFocalLengthReferenceChanged();
        NotifyErrorSummariesChanged();
        NotifyDirtyStateChanged();
    }

    public string ArtistText
    {
        get => _artistText;
        set => SetFieldText(ref _artistText, value, ref _isArtistCleared, nameof(IsArtistCleared),
            nameof(ArtistPlaceholder));
    }

    public string GpsCoordinatesText
    {
        get => _gpsCoordinatesText;
        set
        {
            if (SetFieldText(ref _gpsCoordinatesText, value, ref _isGpsCoordinatesCleared,
                    nameof(IsGpsCoordinatesCleared), nameof(GpsCoordinatesPlaceholder)))
            {
                GpsCoordinatesError = null;
            }
        }
    }

    public string CameraMakeText
    {
        get => _cameraMakeText;
        set => SetFieldText(ref _cameraMakeText, value, ref _isCameraMakeCleared, nameof(IsCameraMakeCleared),
            nameof(CameraMakePlaceholder));
    }

    public string CameraModelText
    {
        get => _cameraModelText;
        set
        {
            if (SetFieldText(ref _cameraModelText, value, ref _isCameraModelCleared, nameof(IsCameraModelCleared),
                    nameof(CameraModelPlaceholder)))
            {
                OnPropertyChanged(nameof(CameraText));
            }
        }
    }

    /// <summary>向后兼容旧名称属性，直接映射到 <see cref="CameraModelText"/>。</summary>
    public string CameraText
    {
        get => CameraModelText;
        set => CameraModelText = value;
    }

    public string LensMakeText
    {
        get => _lensMakeText;
        set => SetFieldText(ref _lensMakeText, value, ref _isLensMakeCleared, nameof(IsLensMakeCleared),
            nameof(LensMakePlaceholder));
    }

    public string LensModelText
    {
        get => _lensModelText;
        set
        {
            if (SetFieldText(ref _lensModelText, value, ref _isLensModelCleared, nameof(IsLensModelCleared),
                    nameof(LensModelPlaceholder)))
            {
                OnPropertyChanged(nameof(LensText));
            }
        }
    }

    /// <summary>向后兼容旧名称属性，直接映射到 <see cref="LensModelText"/>。</summary>
    public string LensText
    {
        get => LensModelText;
        set => LensModelText = value;
    }

    public string FocalLengthText
    {
        get => _focalLengthText;
        set
        {
            if (SetFieldText(ref _focalLengthText, value, ref _isFocalLengthCleared, nameof(IsFocalLengthCleared),
                    nameof(FocalLengthPlaceholder)))
            {
                FocalLengthError = null;
                NotifyFocalLengthReferenceChanged();
            }
        }
    }

    public string FocalLength35mmText
    {
        get => _focalLength35mmText;
        set
        {
            if (SetFieldText(ref _focalLength35mmText, value, ref _isFocalLength35mmCleared,
                    nameof(IsFocalLength35mmCleared), nameof(FocalLength35mmPlaceholder)))
            {
                FocalLength35mmError = null;
                NotifyFocalLengthReferenceChanged();
            }
        }
    }

    public string ApertureText
    {
        get => _apertureText;
        set
        {
            if (SetFieldText(ref _apertureText, value, ref _isApertureCleared, nameof(IsApertureCleared),
                    nameof(AperturePlaceholder)))
            {
                ApertureError = null;
            }
        }
    }

    public string ShutterText
    {
        get => _shutterText;
        set
        {
            if (SetFieldText(ref _shutterText, value, ref _isShutterCleared, nameof(IsShutterCleared),
                    nameof(ShutterPlaceholder)))
            {
                ShutterError = null;
            }
        }
    }

    public string IsoText
    {
        get => _isoText;
        set
        {
            if (SetFieldText(ref _isoText, value, ref _isIsoCleared, nameof(IsIsoCleared),
                    nameof(IsoPlaceholder)))
            {
                IsoError = null;
            }
        }
    }

    public string CapturedText
    {
        get => _capturedText;
        set
        {
            if (SetFieldText(ref _capturedText, value, ref _isCapturedCleared, nameof(IsCapturedCleared),
                    nameof(CapturedPlaceholder)))
            {
                CapturedError = null;
            }
        }
    }

    public bool IsArtistCleared         => _isArtistCleared;
    public bool IsGpsCoordinatesCleared => _isGpsCoordinatesCleared;
    public bool IsCameraMakeCleared     => _isCameraMakeCleared;
    public bool IsCameraModelCleared    => _isCameraModelCleared;
    public bool IsLensMakeCleared       => _isLensMakeCleared;
    public bool IsLensModelCleared      => _isLensModelCleared;
    public bool IsFocalLengthCleared    => _isFocalLengthCleared;
    public bool IsFocalLength35mmCleared => _isFocalLength35mmCleared;
    public bool IsApertureCleared       => _isApertureCleared;
    public bool IsShutterCleared        => _isShutterCleared;
    public bool IsIsoCleared            => _isIsoCleared;
    public bool IsCapturedCleared       => _isCapturedCleared;

    public bool HasFocalLengthReference =>
        !_isFocalLengthCleared
        && string.IsNullOrWhiteSpace(_focalLengthText)
        && TryPositiveDouble(_focalLength35mmText, out var focal35)
        && focal35 is > 0;

    public bool HasFocalLength35mmReference =>
        !_isFocalLength35mmCleared
        && string.IsNullOrWhiteSpace(_focalLength35mmText)
        && TryPositiveDouble(_focalLengthText, out var focal)
        && focal is > 0;

    public string ArtistPlaceholder =>
        _isArtistCleared
            ? ClearedPlaceholder()
            : IsBatchMode
                ? string.Empty
                : _localizationService.Get("ImageData_ArtistPlaceholder", "Author / photographer");

    public string GpsCoordinatesPlaceholder =>
        _isGpsCoordinatesCleared
            ? ClearedPlaceholder()
            : _localizationService.Get("ImageData_GpsPlaceholder", "30.5728, 104.0668");

    public string CameraMakePlaceholder =>
        _isCameraMakeCleared
            ? ClearedPlaceholder()
            : IsBatchMode
                ? string.Empty
                : _localizationService.Get("ImageData_CameraMakeShortPlaceholder", "Make");

    public string CameraModelPlaceholder =>
        _isCameraModelCleared
            ? ClearedPlaceholder()
            : IsBatchMode
                ? string.Empty
                : _localizationService.Get("ImageData_CameraModelShortPlaceholder", "Camera model");

    public string LensMakePlaceholder =>
        _isLensMakeCleared
            ? ClearedPlaceholder()
            : _localizationService.Get("ImageData_LensMakePlaceholder", "e.g. SIGMA");

    public string LensModelPlaceholder =>
        _isLensModelCleared
            ? ClearedPlaceholder()
            : IsBatchMode
                ? string.Empty
                : _localizationService.Get("ImageData_LensPlaceholder", "Lens model");

    public string FocalLengthPlaceholder
    {
        get
        {
            if (_isFocalLengthCleared)
            {
                return ClearedPlaceholder();
            }

            if (TryPositiveDouble(_focalLength35mmText, out var focal35) && focal35 is > 0
                                                                         && string.IsNullOrWhiteSpace(_focalLengthText))
            {
                return FormatFocalReference(focal35.Value / _focalCropFactor);
            }

            return string.Empty;
        }
    }

    public string FocalLength35mmPlaceholder
    {
        get
        {
            if (_isFocalLength35mmCleared)
            {
                return ClearedPlaceholder();
            }

            if (TryPositiveDouble(_focalLengthText, out var focal) && focal is > 0
                                                                   && string.IsNullOrWhiteSpace(_focalLength35mmText))
            {
                return FormatFocalReference(focal.Value * _focalCropFactor);
            }

            return string.Empty;
        }
    }

    public string FocalReferenceNote => string.Format(
        _localizationService.Culture,
        _localizationService.Get("ImageData_FocalReferenceNote", "{0}× ref only"),
        _focalCropFactor.ToString("0.##", CultureInfo.InvariantCulture));

    public string AperturePlaceholder =>
        _isApertureCleared ? ClearedPlaceholder() : string.Empty;

    public string ShutterPlaceholder =>
        _isShutterCleared ? ClearedPlaceholder() : string.Empty;

    public string IsoPlaceholder =>
        _isIsoCleared ? ClearedPlaceholder() : string.Empty;

    public string CapturedPlaceholder =>
        _isCapturedCleared
            ? ClearedPlaceholder()
            : _localizationService.Get("ImageData_CapturedPlaceholder", "yyyy-MM-dd HH:mm:ss");

    public string? GpsCoordinatesError
    {
        get => _gpsCoordinatesError;
        private set
        {
            if (SetProperty(ref _gpsCoordinatesError, value))
            {
                OnPropertyChanged(nameof(HasGpsCoordinatesError));
                OnPropertyChanged(nameof(GeneralErrorSummary));
                OnPropertyChanged(nameof(HasGeneralErrorSummary));
            }
        }
    }

    public string? FocalLengthError
    {
        get => _focalLengthError;
        private set
        {
            if (SetProperty(ref _focalLengthError, value))
            {
                OnPropertyChanged(nameof(HasFocalLengthError));
                OnPropertyChanged(nameof(FocalRowErrorSummary));
                OnPropertyChanged(nameof(HasFocalRowErrorSummary));
            }
        }
    }

    public string? FocalLength35mmError
    {
        get => _focalLength35mmError;
        private set
        {
            if (SetProperty(ref _focalLength35mmError, value))
            {
                OnPropertyChanged(nameof(HasFocalLength35mmError));
                OnPropertyChanged(nameof(FocalRowErrorSummary));
                OnPropertyChanged(nameof(HasFocalRowErrorSummary));
            }
        }
    }

    public string? ApertureError
    {
        get => _apertureError;
        private set
        {
            if (SetProperty(ref _apertureError, value))
            {
                OnPropertyChanged(nameof(HasApertureError));
                OnPropertyChanged(nameof(ExposureRowErrorSummary));
                OnPropertyChanged(nameof(HasExposureRowErrorSummary));
            }
        }
    }

    public string? ShutterError
    {
        get => _shutterError;
        private set
        {
            if (SetProperty(ref _shutterError, value))
            {
                OnPropertyChanged(nameof(HasShutterError));
                OnPropertyChanged(nameof(ExposureRowErrorSummary));
                OnPropertyChanged(nameof(HasExposureRowErrorSummary));
            }
        }
    }

    public string? IsoError
    {
        get => _isoError;
        private set
        {
            if (SetProperty(ref _isoError, value))
            {
                OnPropertyChanged(nameof(HasIsoError));
                OnPropertyChanged(nameof(ExposureRowErrorSummary));
                OnPropertyChanged(nameof(HasExposureRowErrorSummary));
            }
        }
    }

    public string? CapturedError
    {
        get => _capturedError;
        private set
        {
            if (SetProperty(ref _capturedError, value))
            {
                OnPropertyChanged(nameof(HasCapturedError));
                OnPropertyChanged(nameof(GeneralErrorSummary));
                OnPropertyChanged(nameof(HasGeneralErrorSummary));
            }
        }
    }

    public bool HasGpsCoordinatesError  => GpsCoordinatesError is not null;
    public bool HasFocalLengthError     => FocalLengthError is not null;
    public bool HasFocalLength35mmError => FocalLength35mmError is not null;
    public bool HasApertureError        => ApertureError is not null;
    public bool HasShutterError         => ShutterError is not null;
    public bool HasIsoError             => IsoError is not null;
    public bool HasCapturedError        => CapturedError is not null;

    public bool HasAnyFocalReference => HasFocalLengthReference || HasFocalLength35mmReference;

    public string? GeneralErrorSummary  => JoinErrors(CapturedError, GpsCoordinatesError);
    public bool    HasGeneralErrorSummary => GeneralErrorSummary is not null;
    public string? FocalRowErrorSummary   => JoinErrors(FocalLengthError, FocalLength35mmError);
    public bool    HasFocalRowErrorSummary => FocalRowErrorSummary is not null;
    public string? ExposureRowErrorSummary => JoinErrors(ApertureError, ShutterError, IsoError);
    public bool    HasExposureRowErrorSummary => ExposureRowErrorSummary is not null;

    public bool IsArtistDirty         => IsFieldDirty(0, _artistText);
    public bool IsGpsCoordinatesDirty => IsFieldDirty(1, _gpsCoordinatesText);
    public bool IsCameraMakeDirty     => IsFieldDirty(2, _cameraMakeText);
    public bool IsCameraModelDirty    => IsFieldDirty(3, _cameraModelText);
    public bool IsLensMakeDirty       => IsFieldDirty(4, _lensMakeText);
    public bool IsLensModelDirty      => IsFieldDirty(5, _lensModelText);
    public bool IsFocalLengthDirty    => IsFieldDirty(6, _focalLengthText);
    public bool IsFocalLength35mmDirty => IsFieldDirty(7, _focalLength35mmText);
    public bool IsApertureDirty       => IsFieldDirty(8, _apertureText);
    public bool IsShutterDirty        => IsFieldDirty(9, _shutterText);
    public bool IsIsoDirty            => IsFieldDirty(10, _isoText);
    public bool IsCapturedDirty       => IsFieldDirty(11, _capturedText);

    public bool IsCameraDirty    => IsCameraMakeDirty || IsCameraModelDirty;
    public bool IsLensDirty      => IsLensMakeDirty || IsLensModelDirty;
    public bool HasGeneralDirty  => IsArtistDirty || IsCapturedDirty || IsGpsCoordinatesDirty;
    public bool HasGearDirty     => IsCameraDirty || IsLensDirty;
    public bool HasShootingDirty => IsFocalLengthDirty || IsFocalLength35mmDirty || IsApertureDirty || IsShutterDirty || IsIsoDirty;

    public int DirtyFieldCount
    {
        get
        {
            if (IsBatchMode)
            {
                return 0;
            }

            var count = 0;
            if (IsArtistDirty)
            {
                count++;
            }

            if (IsGpsCoordinatesDirty)
            {
                count++;
            }

            if (IsCameraMakeDirty)
            {
                count++;
            }

            if (IsCameraModelDirty)
            {
                count++;
            }

            if (IsLensMakeDirty)
            {
                count++;
            }

            if (IsLensModelDirty)
            {
                count++;
            }

            if (IsFocalLengthDirty)
            {
                count++;
            }

            if (IsFocalLength35mmDirty)
            {
                count++;
            }

            if (IsApertureDirty)
            {
                count++;
            }

            if (IsShutterDirty)
            {
                count++;
            }

            if (IsIsoDirty)
            {
                count++;
            }

            if (IsCapturedDirty)
            {
                count++;
            }

            return count;
        }
    }

    public bool HasAnyDirty => DirtyFieldCount > 0;

    public int PendingBatchChangeCount =>
        IsBatchMode ? GeneralBatchChangeCount + GearBatchChangeCount + ShootingBatchChangeCount : 0;

    public bool HasPendingBatchChanges => PendingBatchChangeCount > 0;

    public int GeneralBatchChangeCount => IsBatchMode
        ? CountGroupChanges(
            (_isArtistCleared, _artistText),
            (_isCapturedCleared, _capturedText),
            (_isGpsCoordinatesCleared, _gpsCoordinatesText))
        : 0;

    public bool HasGeneralBatchChanges => GeneralBatchChangeCount > 0;

    public bool HasGeneralCleared =>
        IsBatchMode && (_isArtistCleared || _isCapturedCleared || _isGpsCoordinatesCleared);

    public bool HasGeneralErrors => HasGpsCoordinatesError || HasCapturedError;

    public int GearBatchChangeCount => IsBatchMode
        ? CountGroupChanges(
            (_isCameraMakeCleared, _cameraMakeText),
            (_isCameraModelCleared, _cameraModelText),
            (_isLensMakeCleared, _lensMakeText),
            (_isLensModelCleared, _lensModelText))
        : 0;

    public bool HasGearBatchChanges => GearBatchChangeCount > 0;

    public bool HasGearCleared =>
        IsBatchMode && (_isCameraMakeCleared || _isCameraModelCleared || _isLensMakeCleared || _isLensModelCleared);

    public int ShootingBatchChangeCount => IsBatchMode
        ? CountGroupChanges(
            (_isFocalLengthCleared, _focalLengthText),
            (_isFocalLength35mmCleared, _focalLength35mmText),
            (_isApertureCleared, _apertureText),
            (_isShutterCleared, _shutterText),
            (_isIsoCleared, _isoText))
        : 0;

    public bool HasShootingBatchChanges => ShootingBatchChangeCount > 0;

    public bool HasShootingCleared =>
        IsBatchMode && (_isFocalLengthCleared || _isFocalLength35mmCleared || _isApertureCleared
                        || _isShutterCleared || _isIsoCleared);

    public bool HasShootingErrors =>
        HasFocalLengthError || HasFocalLength35mmError || HasApertureError || HasShutterError || HasIsoError;

    public bool TryCreateOverride(out ImageMetadataOverride patch)
    {
        var gpsValid = _isGpsCoordinatesCleared
            ? (true, (double?)null, (double?)null)
            : GpsCoordinatesFormatting.TryParse(GpsCoordinatesText, out var lat, out var lon)
                ? (true, lat, lon)
                : (false, null, null);
        var focalValid   = _isFocalLengthCleared ? (true, (double?)null) : ParsePositiveDouble(FocalLengthText);
        var focal35Valid = _isFocalLength35mmCleared ? (true, (double?)null) : ParsePositiveDouble(FocalLength35mmText);
        var apertureValid = _isApertureCleared ? (true, (double?)null) : ParsePositiveDouble(ApertureText);
        var shutterValid  = _isShutterCleared ? (true, (decimal?)null) : ParseShutter(ShutterText);
        var isoValid      = _isIsoCleared ? (true, (int?)null) : ParseIso(IsoText);
        var capturedValid = _isCapturedCleared ? (true, (DateTime?)null) : ParseCaptured(CapturedText);

        GpsCoordinatesError = gpsValid.Item1
            ? null
            : _localizationService.Get("ImageData_GpsError", "Enter coordinates such as 30.5728, 104.0668.");
        FocalLengthError     = focalValid.Item1 ? null : PositiveNumberError();
        FocalLength35mmError = focal35Valid.Item1 ? null : PositiveNumberError();
        ApertureError        = apertureValid.Item1 ? null : PositiveNumberError();
        ShutterError = shutterValid.Item1
            ? null
            : _localizationService.Get("ImageData_ShutterError", "Enter positive seconds or a fraction such as 1/50.");
        IsoError = isoValid.Item1 ? null : _localizationService.Get("ImageData_IsoError", "Enter a positive whole number.");
        CapturedError = capturedValid.Item1
            ? null
            : _localizationService.Get("ImageData_CapturedError", "Use yyyy-MM-dd HH:mm:ss.");

        if (!(gpsValid.Item1 && focalValid.Item1 && focal35Valid.Item1 && apertureValid.Item1
              && shutterValid.Item1 && isoValid.Item1 && capturedValid.Item1))
        {
            patch = new ImageMetadataOverride();
            return false;
        }

        if (IsBatchMode)
        {
            var hasArtist      = _isArtistCleared || !string.IsNullOrWhiteSpace(ArtistText);
            var hasGps         = _isGpsCoordinatesCleared || !string.IsNullOrWhiteSpace(GpsCoordinatesText);
            var hasCameraMake  = _isCameraMakeCleared || !string.IsNullOrWhiteSpace(CameraMakeText);
            var hasCameraModel = _isCameraModelCleared || !string.IsNullOrWhiteSpace(CameraModelText);
            var hasLensMake    = _isLensMakeCleared || !string.IsNullOrWhiteSpace(LensMakeText);
            var hasLensModel   = _isLensModelCleared || !string.IsNullOrWhiteSpace(LensModelText);
            var hasFocal       = _isFocalLengthCleared || !string.IsNullOrWhiteSpace(FocalLengthText);
            var hasFocal35     = _isFocalLength35mmCleared || !string.IsNullOrWhiteSpace(FocalLength35mmText);
            var hasAperture    = _isApertureCleared || !string.IsNullOrWhiteSpace(ApertureText);
            var hasShutter     = _isShutterCleared || !string.IsNullOrWhiteSpace(ShutterText);
            var hasIso         = _isIsoCleared || !string.IsNullOrWhiteSpace(IsoText);
            var hasCaptured    = _isCapturedCleared || !string.IsNullOrWhiteSpace(CapturedText);

            patch = new ImageMetadataOverride
            {
                HasArtist                = hasArtist,
                Artist                   = _isArtistCleared ? null : Normalize(ArtistText),
                HasGpsCoordinates        = hasGps,
                GpsLatitude              = _isGpsCoordinatesCleared ? null : gpsValid.Item2,
                GpsLongitude             = _isGpsCoordinatesCleared ? null : gpsValid.Item3,
                HasCameraMake            = hasCameraMake,
                CameraMake               = _isCameraMakeCleared ? null : Normalize(CameraMakeText),
                HasCameraModel           = hasCameraModel,
                CameraModel              = _isCameraModelCleared ? null : Normalize(CameraModelText),
                HasLensMake              = hasLensMake,
                LensMake                 = _isLensMakeCleared ? null : Normalize(LensMakeText),
                HasLensModel             = hasLensModel,
                LensModel                = _isLensModelCleared ? null : Normalize(LensModelText),
                HasFocalLength           = hasFocal,
                FocalLengthMillimeters   = _isFocalLengthCleared ? null : focalValid.Item2,
                HasFocalLength35mm       = hasFocal35,
                FocalLength35Millimeters = _isFocalLength35mmCleared ? null : focal35Valid.Item2,
                HasAperture              = hasAperture,
                Aperture                 = _isApertureCleared ? null : apertureValid.Item2,
                HasShutter               = hasShutter,
                ShutterSpeedSeconds      = _isShutterCleared ? null : shutterValid.Item2,
                HasIso                   = hasIso,
                Iso                      = _isIsoCleared ? null : isoValid.Item2,
                HasCaptured              = hasCaptured,
                DateTimeOriginal         = _isCapturedCleared ? null : capturedValid.Item2,
            };
            return true;
        }

        patch = new ImageMetadataOverride
        {
            HasArtist                = NormalizeDirty(ArtistText) != NormalizeDirty(_initialValues[0]),
            Artist                   = Normalize(ArtistText),
            HasGpsCoordinates        = NormalizeDirty(GpsCoordinatesText) != NormalizeDirty(_initialValues[1]),
            GpsLatitude              = gpsValid.Item2,
            GpsLongitude             = gpsValid.Item3,
            HasCameraMake            = NormalizeDirty(CameraMakeText) != NormalizeDirty(_initialValues[2]),
            CameraMake               = Normalize(CameraMakeText),
            HasCameraModel           = NormalizeDirty(CameraModelText) != NormalizeDirty(_initialValues[3]),
            CameraModel              = Normalize(CameraModelText),
            HasLensMake              = NormalizeDirty(LensMakeText) != NormalizeDirty(_initialValues[4]),
            LensMake                 = Normalize(LensMakeText),
            HasLensModel             = NormalizeDirty(LensModelText) != NormalizeDirty(_initialValues[5]),
            LensModel                = Normalize(LensModelText),
            HasFocalLength           = NormalizeDirty(FocalLengthText) != NormalizeDirty(_initialValues[6]),
            FocalLengthMillimeters   = focalValid.Item2,
            HasFocalLength35mm       = NormalizeDirty(FocalLength35mmText) != NormalizeDirty(_initialValues[7]),
            FocalLength35Millimeters = focal35Valid.Item2,
            HasAperture              = NormalizeDirty(ApertureText) != NormalizeDirty(_initialValues[8]),
            Aperture                 = apertureValid.Item2,
            HasShutter               = NormalizeDirty(ShutterText) != NormalizeDirty(_initialValues[9]),
            ShutterSpeedSeconds      = shutterValid.Item2,
            HasIso                   = NormalizeDirty(IsoText) != NormalizeDirty(_initialValues[10]),
            Iso                      = isoValid.Item2,
            HasCaptured              = NormalizeDirty(CapturedText) != NormalizeDirty(_initialValues[11]),
            DateTimeOriginal         = capturedValid.Item2,
        };
        return true;
    }

    public void RefreshLocalization()
    {
        if (HasGpsCoordinatesError || HasFocalLengthError || HasFocalLength35mmError
            || HasApertureError || HasShutterError || HasIsoError || HasCapturedError)
        {
            TryCreateOverride(out _);
        }

        OnPropertyChanged(nameof(ArtistPlaceholder));
        OnPropertyChanged(nameof(GpsCoordinatesPlaceholder));
        OnPropertyChanged(nameof(CameraMakePlaceholder));
        OnPropertyChanged(nameof(CameraModelPlaceholder));
        OnPropertyChanged(nameof(LensMakePlaceholder));
        OnPropertyChanged(nameof(LensModelPlaceholder));
        OnPropertyChanged(nameof(FocalLengthPlaceholder));
        OnPropertyChanged(nameof(FocalLength35mmPlaceholder));
        OnPropertyChanged(nameof(AperturePlaceholder));
        OnPropertyChanged(nameof(ShutterPlaceholder));
        OnPropertyChanged(nameof(IsoPlaceholder));
        OnPropertyChanged(nameof(CapturedPlaceholder));
        OnPropertyChanged(nameof(FocalReferenceNote));
        NotifyErrorSummariesChanged();
    }

    private void ToggleClearField(string? fieldKey)
    {
        if (!IsBatchMode || string.IsNullOrWhiteSpace(fieldKey))
        {
            return;
        }

        switch (fieldKey)
        {
            case FieldArtist:
                ToggleClearState(ref _isArtistCleared, ref _artistText, nameof(IsArtistCleared),
                    nameof(ArtistText), nameof(ArtistPlaceholder));
                break;
            case FieldGpsCoordinates:
                ToggleClearState(ref _isGpsCoordinatesCleared, ref _gpsCoordinatesText, nameof(IsGpsCoordinatesCleared),
                    nameof(GpsCoordinatesText), nameof(GpsCoordinatesPlaceholder));
                GpsCoordinatesError = null;
                break;
            case FieldCameraMake:
                ToggleClearState(ref _isCameraMakeCleared, ref _cameraMakeText, nameof(IsCameraMakeCleared),
                    nameof(CameraMakeText), nameof(CameraMakePlaceholder));
                break;
            case FieldCameraModel:
                ToggleClearState(ref _isCameraModelCleared, ref _cameraModelText, nameof(IsCameraModelCleared),
                    nameof(CameraModelText), nameof(CameraModelPlaceholder));
                OnPropertyChanged(nameof(CameraText));
                break;
            case FieldLensMake:
                ToggleClearState(ref _isLensMakeCleared, ref _lensMakeText, nameof(IsLensMakeCleared),
                    nameof(LensMakeText), nameof(LensMakePlaceholder));
                break;
            case FieldLensModel:
                ToggleClearState(ref _isLensModelCleared, ref _lensModelText, nameof(IsLensModelCleared),
                    nameof(LensModelText), nameof(LensModelPlaceholder));
                OnPropertyChanged(nameof(LensText));
                break;
            case FieldFocalLength:
                ToggleClearState(ref _isFocalLengthCleared, ref _focalLengthText, nameof(IsFocalLengthCleared),
                    nameof(FocalLengthText), nameof(FocalLengthPlaceholder));
                FocalLengthError = null;
                NotifyFocalLengthReferenceChanged();
                break;
            case FieldFocalLength35:
                ToggleClearState(ref _isFocalLength35mmCleared, ref _focalLength35mmText,
                    nameof(IsFocalLength35mmCleared), nameof(FocalLength35mmText), nameof(FocalLength35mmPlaceholder));
                FocalLength35mmError = null;
                NotifyFocalLengthReferenceChanged();
                break;
            case FieldAperture:
                ToggleClearState(ref _isApertureCleared, ref _apertureText, nameof(IsApertureCleared),
                    nameof(ApertureText), nameof(AperturePlaceholder));
                ApertureError = null;
                break;
            case FieldShutter:
                ToggleClearState(ref _isShutterCleared, ref _shutterText, nameof(IsShutterCleared),
                    nameof(ShutterText), nameof(ShutterPlaceholder));
                ShutterError = null;
                break;
            case FieldIso:
                ToggleClearState(ref _isIsoCleared, ref _isoText, nameof(IsIsoCleared),
                    nameof(IsoText), nameof(IsoPlaceholder));
                IsoError = null;
                break;
            case FieldCaptured:
                ToggleClearState(ref _isCapturedCleared, ref _capturedText, nameof(IsCapturedCleared),
                    nameof(CapturedText), nameof(CapturedPlaceholder));
                CapturedError = null;
                break;
        }
    }

    private void ToggleClearState(
        ref bool isCleared,
        ref string textField,
        string clearedPropertyName,
        string textPropertyName,
        string placeholderPropertyName)
    {
        isCleared = !isCleared;
        if (isCleared && textField.Length > 0)
        {
            textField = string.Empty;
            OnPropertyChanged(textPropertyName);
        }

        OnPropertyChanged(clearedPropertyName);
        OnPropertyChanged(placeholderPropertyName);
        NotifyBatchChangesChanged();
    }

    private bool SetFieldText(
        ref string field,
        string? value,
        ref bool clearedFlag,
        string clearedPropertyName,
        string placeholderPropertyName,
        [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        var normalized = value ?? string.Empty;
        if (!SetProperty(ref field, normalized, propertyName))
        {
            return false;
        }

        if (clearedFlag && !string.IsNullOrWhiteSpace(normalized))
        {
            clearedFlag = false;
            OnPropertyChanged(clearedPropertyName);
            OnPropertyChanged(placeholderPropertyName);
        }

        NotifyBatchChangesChanged();
        if (!IsBatchMode)
        {
            NotifyDirtyStateChanged();
        }

        return true;
    }

    private void NotifyFocalLengthReferenceChanged()
    {
        OnPropertyChanged(nameof(HasFocalLengthReference));
        OnPropertyChanged(nameof(HasFocalLength35mmReference));
        OnPropertyChanged(nameof(HasAnyFocalReference));
        OnPropertyChanged(nameof(FocalLengthPlaceholder));
        OnPropertyChanged(nameof(FocalLength35mmPlaceholder));
        OnPropertyChanged(nameof(FocalReferenceNote));
    }

    private void NotifyErrorSummariesChanged()
    {
        OnPropertyChanged(nameof(GeneralErrorSummary));
        OnPropertyChanged(nameof(HasGeneralErrorSummary));
        OnPropertyChanged(nameof(FocalRowErrorSummary));
        OnPropertyChanged(nameof(HasFocalRowErrorSummary));
        OnPropertyChanged(nameof(ExposureRowErrorSummary));
        OnPropertyChanged(nameof(HasExposureRowErrorSummary));
    }

    private void NotifyDirtyStateChanged()
    {
        OnPropertyChanged(nameof(IsArtistDirty));
        OnPropertyChanged(nameof(IsGpsCoordinatesDirty));
        OnPropertyChanged(nameof(IsCameraMakeDirty));
        OnPropertyChanged(nameof(IsCameraModelDirty));
        OnPropertyChanged(nameof(IsLensMakeDirty));
        OnPropertyChanged(nameof(IsLensModelDirty));
        OnPropertyChanged(nameof(IsFocalLengthDirty));
        OnPropertyChanged(nameof(IsFocalLength35mmDirty));
        OnPropertyChanged(nameof(IsApertureDirty));
        OnPropertyChanged(nameof(IsShutterDirty));
        OnPropertyChanged(nameof(IsIsoDirty));
        OnPropertyChanged(nameof(IsCapturedDirty));
        OnPropertyChanged(nameof(IsCameraDirty));
        OnPropertyChanged(nameof(IsLensDirty));
        OnPropertyChanged(nameof(HasGeneralDirty));
        OnPropertyChanged(nameof(HasGearDirty));
        OnPropertyChanged(nameof(HasShootingDirty));
        OnPropertyChanged(nameof(DirtyFieldCount));
        OnPropertyChanged(nameof(HasAnyDirty));
    }

    private bool IsFieldDirty(int index, string currentValue) =>
        !IsBatchMode && !string.Equals(
            NormalizeDirty(currentValue),
            NormalizeDirty(_originalValues[index]),
            StringComparison.Ordinal);

    private static string NormalizeDirty(string? value) => string.IsNullOrWhiteSpace(value)
        ? string.Empty
        : value.Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static string? JoinErrors(params string?[] errors)
    {
        var list = errors.Where(static e => !string.IsNullOrWhiteSpace(e)).ToArray();
        return list.Length == 0 ? null : string.Join(" ", list);
    }

    private static string[] FormatMetadataFields(ImageMetadata meta)
    {
        var gps = meta.GpsLatitude is { } lat && double.IsFinite(lat)
                  && meta.GpsLongitude is { } lon && double.IsFinite(lon)
            ? GpsCoordinatesFormatting.Format(lat, lon)
            : string.Empty;
        return
        [
            Normalize(meta.Artist) ?? string.Empty,
            gps,
            Normalize(meta.CameraMake) ?? string.Empty,
            Normalize(meta.CameraModel) ?? string.Empty,
            Normalize(meta.LensMake) ?? string.Empty,
            Normalize(meta.LensModel) ?? string.Empty,
            FormatPositive(meta.FocalLengthMillimeters),
            FormatPositive(meta.FocalLength35Millimeters),
            FormatPositive(meta.Aperture),
            FormatShutter(meta.ShutterSpeedSeconds),
            meta.Iso is > 0 ? meta.Iso.Value.ToString(CultureInfo.InvariantCulture) : string.Empty,
            meta.DateTimeOriginal?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? string.Empty,
        ];
    }

    private void NotifyBatchChangesChanged()
    {
        if (!IsBatchMode)
        {
            return;
        }

        OnPropertyChanged(nameof(PendingBatchChangeCount));
        OnPropertyChanged(nameof(HasPendingBatchChanges));
        OnPropertyChanged(nameof(GeneralBatchChangeCount));
        OnPropertyChanged(nameof(HasGeneralBatchChanges));
        OnPropertyChanged(nameof(HasGeneralCleared));
        OnPropertyChanged(nameof(GearBatchChangeCount));
        OnPropertyChanged(nameof(HasGearBatchChanges));
        OnPropertyChanged(nameof(HasGearCleared));
        OnPropertyChanged(nameof(ShootingBatchChangeCount));
        OnPropertyChanged(nameof(HasShootingBatchChanges));
        OnPropertyChanged(nameof(HasShootingCleared));
    }

    private static int CountGroupChanges(params (bool IsCleared, string Text)[] fields)
    {
        var count = 0;
        foreach (var (isCleared, text) in fields)
        {
            if (isCleared || !string.IsNullOrWhiteSpace(text))
            {
                count++;
            }
        }

        return count;
    }

    private static double ResolveCropFactor(ImageMetadata? source, bool isBatchMode)
    {
        if (!isBatchMode
            && source is { FocalLengthMillimeters: > 0 and var raw, FocalLength35Millimeters: > 0 and var eq35 }
            && double.IsFinite(raw) && double.IsFinite(eq35))
        {
            var ratio = eq35 / raw;
            if (ratio is >= 0.5d and <= 4.0d)
            {
                return Math.Round(ratio, 2, MidpointRounding.AwayFromZero);
            }
        }

        return DefaultCropFactor;
    }

    private string FormatFocalReference(double value)
    {
        var rounded = Math.Round(value, 1, MidpointRounding.AwayFromZero);
        var valText = rounded.ToString("0.#", CultureInfo.InvariantCulture);
        return string.Format(
            _localizationService.Culture,
            _localizationService.Get("ImageData_FocalReferenceFormat", "≈ {0}"),
            valText);
    }

    private string ClearedPlaceholder() =>
        _localizationService.Get("ImageData_BatchFieldCleared", "Clear");

    private string PositiveNumberError() =>
        _localizationService.Get("ImageData_PositiveNumberError", "Enter a positive number.");

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value)
        ? null
        : value.Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static string FormatPositive(double? value) => value is > 0 && double.IsFinite(value.Value)
        ? value.Value.ToString("R", CultureInfo.InvariantCulture)
        : string.Empty;

    private static string FormatShutter(decimal? value)
    {
        if (value is not > 0)
        {
            return string.Empty;
        }

        if (value >= 0.0000000000000000000000000001m && value < 1m)
        {
            var reciprocal = 1m / value.Value;
            if (reciprocal == decimal.Truncate(reciprocal))
            {
                return "1/" + reciprocal.ToString(CultureInfo.InvariantCulture);
            }
        }

        return value.Value.ToString(CultureInfo.InvariantCulture);
    }

    private static (bool Valid, double? Value) ParsePositiveDouble(string text) =>
        TryPositiveDouble(text, out var result) ? (true, result) : (false, null);

    private static (bool Valid, decimal? Value) ParseShutter(string text) =>
        TryShutter(text, out var result) ? (true, result) : (false, null);

    private static (bool Valid, int? Value) ParseIso(string text) =>
        TryIso(text, out var result) ? (true, result) : (false, null);

    private static (bool Valid, DateTime? Value) ParseCaptured(string text) =>
        TryCaptured(text, out var result) ? (true, result) : (false, null);

    private static bool TryPositiveDouble(string text, out double? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || !double.IsFinite(value) || value <= 0)
        {
            return false;
        }

        result = value;
        return true;
    }

    private static bool TryShutter(string text, out decimal? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var value = text.AsSpan().Trim();
        var slash = value.IndexOf('/');
        if (slash >= 0 && value[(slash + 1)..].IndexOf('/') >= 0)
        {
            return false;
        }

        var numeratorText = slash < 0 ? value : value[..slash].Trim();
        if (!decimal.TryParse(numeratorText, NumberStyles.Float, CultureInfo.InvariantCulture, out var numerator)
            || numerator <= 0)
        {
            return false;
        }

        if (slash < 0)
        {
            result = numerator;
            return true;
        }

        if (!decimal.TryParse(value[(slash + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture,
                out var denominator)
            || denominator <= 0)
        {
            return false;
        }

        try
        {
            var seconds = numerator / denominator;
            if (seconds <= 0)
            {
                return false;
            }

            result = seconds;
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static bool TryIso(string text, out int? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value <= 0)
        {
            return false;
        }

        result = value;
        return true;
    }

    private static bool TryCaptured(string text, out DateTime? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var value))
        {
            return false;
        }

        result = value;
        return true;
    }
}
