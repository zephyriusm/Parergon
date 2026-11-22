using System.Globalization;
using Parergon.App.Models.Images;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels;

/// <summary>Editable text and validation kept separate from confirmed metadata.</summary>
public sealed class ImageDataEditDraftViewModel : ViewModelBase
{
    private readonly ImageMetadata        _source;
    private readonly ILocalizationService _localizationService;
    private readonly string[]             _initialValues;
    private          string               _lensText;
    private          string               _cameraText;
    private          string               _focalLengthText;
    private          string               _apertureText;
    private          string               _shutterText;
    private          string               _isoText;
    private          string               _capturedText;
    private          string?              _focalLengthError;
    private          string?              _apertureError;
    private          string?              _shutterError;
    private          string?              _isoError;
    private          string?              _capturedError;

    public ImageDataEditDraftViewModel(ImageMetadata source, ILocalizationService? localizationService = null)
    {
        _source              = source ?? throw new ArgumentNullException(nameof(source));
        _localizationService = localizationService ?? LocalizationService.English;
        _lensText            = Normalize(source.LensModel) ?? Normalize(source.LensMake) ?? string.Empty;
        var camera = ImageDataFormatter.FormatCameraDisplay(source);
        _cameraText      = camera == "—" ? string.Empty : camera;
        _focalLengthText = FormatPositive(source.FocalLengthMillimeters);
        _apertureText    = FormatPositive(source.Aperture);
        _shutterText     = FormatShutter(source.ShutterSpeedSeconds);
        _isoText         = source.Iso is > 0 ? source.Iso.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
        _capturedText = source.DateTimeOriginal?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ??
                        string.Empty;
        _initialValues =
            [_lensText, _cameraText, _focalLengthText, _apertureText, _shutterText, _isoText, _capturedText];
    }

    public string LensText
    {
        get => _lensText;
        set => SetProperty(ref _lensText, value ?? string.Empty);
    }

    public string CameraText
    {
        get => _cameraText;
        set => SetProperty(ref _cameraText, value ?? string.Empty);
    }

    public string FocalLengthText
    {
        get => _focalLengthText;
        set
        {
            if (SetProperty(ref _focalLengthText, value ?? string.Empty))
            {
                FocalLengthError = null;
            }
        }
    }

    public string ApertureText
    {
        get => _apertureText;
        set
        {
            if (SetProperty(ref _apertureText, value ?? string.Empty))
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
            if (SetProperty(ref _shutterText, value ?? string.Empty))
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
            if (SetProperty(ref _isoText, value ?? string.Empty))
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
            if (SetProperty(ref _capturedText, value ?? string.Empty))
            {
                CapturedError = null;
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
            }
        }
    }

    public bool HasFocalLengthError => FocalLengthError is not null;
    public bool HasApertureError    => ApertureError is not null;
    public bool HasShutterError     => ShutterError is not null;
    public bool HasIsoError         => IsoError is not null;
    public bool HasCapturedError    => CapturedError is not null;

    public bool TryCreateOverride(out ImageMetadataOverride patch)
    {
        var focalValid    = TryPositiveDouble(FocalLengthText, out var focal);
        var apertureValid = TryPositiveDouble(ApertureText, out var aperture);
        var shutterValid  = TryShutter(ShutterText, out var shutter);
        var isoValid      = TryIso(IsoText, out var iso);
        var capturedValid = TryCaptured(CapturedText, out var captured);
        FocalLengthError = focalValid ? null : PositiveNumberError();
        ApertureError    = apertureValid ? null : PositiveNumberError();
        ShutterError = shutterValid
            ? null
            : _localizationService.Get("ImageData_ShutterError", "Enter positive seconds or a fraction such as 1/50.");
        IsoError = isoValid ? null : _localizationService.Get("ImageData_IsoError", "Enter a positive whole number.");
        CapturedError = capturedValid
            ? null
            : _localizationService.Get("ImageData_CapturedError", "Use yyyy-MM-dd HH:mm:ss.");
        if (!(focalValid && apertureValid && shutterValid && isoValid && capturedValid))
        {
            patch = new ImageMetadataOverride();
            return false;
        }

        var (cameraMake, cameraModel) = ResolveCamera(CameraText);
        patch = new ImageMetadataOverride
        {
            HasLens                = LensText != _initialValues[0],
            LensMake               = null,
            LensModel              = Normalize(LensText),
            HasCamera              = CameraText != _initialValues[1],
            CameraMake             = cameraMake,
            CameraModel            = cameraModel,
            HasFocalLength         = FocalLengthText != _initialValues[2],
            FocalLengthMillimeters = focal,
            HasAperture            = ApertureText != _initialValues[3],
            Aperture               = aperture,
            HasShutter             = ShutterText != _initialValues[4],
            ShutterSpeedSeconds    = shutter,
            HasIso                 = IsoText != _initialValues[5],
            Iso                    = iso,
            HasCaptured            = CapturedText != _initialValues[6],
            DateTimeOriginal       = captured,
        };
        return true;
    }

    public void RefreshLocalization()
    {
        if (HasFocalLengthError || HasApertureError || HasShutterError || HasIsoError || HasCapturedError)
        {
            TryCreateOverride(out _);
        }
    }

    private (string? Make, string? Model) ResolveCamera(string text)
    {
        var value   = Normalize(text);
        var rawMake = Normalize(_source.CameraMake);
        if (value is null || rawMake is null)
        {
            return (null, value);
        }

        foreach (var prefix in new[] { rawMake, CameraMakeFormatter.Format(rawMake) })
        {
            if (prefix is not null && value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                   && (value.Length == prefix.Length || char.IsWhiteSpace(value[prefix.Length])))
            {
                // The model is rendered independently of Make, so keep the complete entered name.
                return (rawMake, value.Length == prefix.Length ? null : value);
            }
        }

        return (null, value);
    }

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
