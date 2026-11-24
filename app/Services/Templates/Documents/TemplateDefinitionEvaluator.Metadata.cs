using System.Globalization;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Images;

namespace Parergon.App.Services.Templates.Documents;

public sealed partial class TemplateDefinitionEvaluator
{
    private sealed partial class Evaluation
    {
        private sealed record EvaluatedText(string Value, bool HideNode);

        private EvaluatedText Text(DesignTextContent content, string path, string? labelText = null)
        {
            var        segments   = new List<string>();
            var        hideNode   = false;
            Exception? firstError = null;
            for (var index = 0; index < content.Segments.Length; index++)
            {
                var segment = content.Segments[index];
                if (segment is LiteralSegment literal)
                {
                    if (literal.Value.Length != 0)
                    {
                        segments.Add(literal.Value);
                    }

                    continue;
                }

                var binding     = (MetadataBinding)segment;
                var prefix      = StripRedundantLabelPrefix(binding, labelText, content.Segments.Length == 1);
                var segmentPath = path + ".segments[" + index.ToString(CultureInfo.InvariantCulture) + "]";
                try
                {
                    var raw = binding.Formatter is GpsCoordinatesFormatter &&
                              binding.Field == MetadataFieldNames.GpsLatitude
                        ? ReadGpsCoordinates(segmentPath + ".field")
                        : ReadField(binding.Field, segmentPath + ".field");
                    string? value;
                    if (raw is null)
                    {
                        var missing = binding.OnMissing ?? _definition.Formatting.OnMissing;
                        value    =  missing is FallbackTextPolicy fallback ? fallback.Text : null;
                        hideNode |= missing is HideNodePolicy;
                    }
                    else
                    {
                        value = Format(raw, binding, segmentPath + ".formatter");
                    }

                    if (!string.IsNullOrEmpty(value))
                    {
                        segments.Add(prefix + value + binding.Suffix);
                    }
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
                                                      or OverflowException)
                {
                    // Inspect all participating segments: an early hideNode cannot suppress a later error.
                    firstError ??= exception;
                }
            }

            if (firstError is not null)
            {
                throw firstError;
            }

            return new(string.Join(content.Separator, segments), hideNode);
        }

        private static string StripRedundantLabelPrefix(MetadataBinding binding, string? labelText, bool singleSegment)
        {
            if (!singleSegment || string.IsNullOrEmpty(labelText))
            {
                return binding.Prefix;
            }

            // 仅对带标签的单个字段节点剥离与左侧铭牌重复的前缀，不影响普通文本节点的 prefix/suffix。
            var trimmed = binding.Prefix.Trim();
            if (labelText == "F" && binding.Field == MetadataFieldNames.ExposureAperture
                                 && trimmed.Equals("f/", StringComparison.OrdinalIgnoreCase))
            {
                return "";
            }

            if (labelText == "ISO" && binding.Field == MetadataFieldNames.ExposureIso
                                   && trimmed.Equals("ISO", StringComparison.OrdinalIgnoreCase))
            {
                return "";
            }

            return binding.Prefix;
        }

        private string Format(object raw, MetadataBinding binding, string path)
        {
            try
            {
                return binding.Formatter switch
                {
                    TextFormatter => TextValue(raw, binding.Field, path),
                    NumberFormatter number => Number(raw, number.Format) + Unit(number.Unit),
                    DateTimeFormatter date => ((DateTime)raw).ToString(date.Format, _culture),
                    ShutterSpeedFormatter shutter => Shutter(Convert.ToDecimal(raw, CultureInfo.InvariantCulture),
                        shutter.Precision, path),
                    GpsCoordinatesFormatter when raw is string coordinates => coordinates,
                    null when raw is string => TextValue(raw, binding.Field, path),
                    null when raw is DateTime date => date.ToString("yyyy-MM-dd HH:mm", _culture),
                    null => Number(raw, "G"),
                    _ => throw Failure(path, "The typed formatter cannot be applied to this field."),
                };
            }
            catch (Exception exception) when (exception is FormatException or InvalidCastException or OverflowException)
            {
                throw Failure(path, "The metadata value could not be formatted: " + exception.Message, exception);
            }
        }

        private string? ReadGpsCoordinates(string path)
        {
            var latitude  = ReadField(MetadataFieldNames.GpsLatitude, path);
            var longitude = ReadField(MetadataFieldNames.GpsLongitude, path);
            if (latitude is not double lat || longitude is not double lon)
            {
                return null;
            }

            return GpsCoordinatesFormatting.Format(lat, lon);
        }

        private string TextValue(object raw, string field, string path) => field switch
        {
            MetadataFieldNames.CameraMake => CameraMakeFormatter.FormatUppercase((string)raw) ?? "",
            MetadataFieldNames.CameraModel when _definition.Formatting.CameraModelSymbols =>
                CameraModelFormatter.Format((string?)ReadField(MetadataFieldNames.CameraMake, path + ".camera.make"),
                    (string)raw) ?? "",
            _ => (string)raw,
        };

        private string Number(object raw, string format) => raw is IFormattable number
            ? number.ToString(format, _culture)
            : throw Failure("metadata.formatter", "A numeric formatter requires a numeric value.");

        private string Shutter(decimal seconds, int precision, string path)
        {
            if (seconds <= 0)
            {
                throw Failure(path, "A shutter-speed fraction requires a positive exposure duration.");
            }

            var format = precision == 0 ? "0" : "0." + new string('#', precision);
            if (seconds >= 1)
            {
                return decimal.Round(seconds, precision, MidpointRounding.AwayFromZero).ToString(format, _culture);
            }

            var denominator = decimal.Round(1m / seconds, precision, MidpointRounding.AwayFromZero);
            return "1/" + denominator.ToString(format, _culture);
        }

        private static string Unit(string unit) => unit switch
        {
            "none" => "",
            "mm" => "mm",
            "s" => "s",
            "ev" => " EV",
            "m" => " m",
            "degree" => "°",
            _ => throw Failure("metadata.formatter.unit", "Unsupported native display unit."),
        };

        private object? ReadField(string field, string path)
        {
            object? value = field switch
            {
                MetadataFieldNames.CameraMake => _metadata.CameraMake,
                MetadataFieldNames.CameraModel => _metadata.CameraModel,
                MetadataFieldNames.LensMake => _metadata.LensMake,
                MetadataFieldNames.LensModel => _metadata.LensModel,
                MetadataFieldNames.ExposureFocalLength => _metadata.FocalLengthMillimeters,
                MetadataFieldNames.ExposureFocalLength35mm => _metadata.FocalLength35Millimeters,
                MetadataFieldNames.ExposureAperture => _metadata.Aperture,
                MetadataFieldNames.ExposureShutterSpeed => _metadata.ShutterSpeedSeconds,
                MetadataFieldNames.ExposureIso => _metadata.Iso,
                MetadataFieldNames.ExposureCompensation => _metadata.ExposureCompensation,
                MetadataFieldNames.ExposureMode => _metadata.ExposureMode,
                MetadataFieldNames.ExposureProgram => _metadata.ExposureProgram,
                MetadataFieldNames.ExposureMeteringMode => _metadata.MeteringMode,
                MetadataFieldNames.ExposureFlash => _metadata.Flash,
                MetadataFieldNames.ColorWhiteBalance => _metadata.WhiteBalance,
                MetadataFieldNames.ColorColorSpace => _metadata.ColorSpace,
                MetadataFieldNames.CaptureDateTimeOriginal => _metadata.DateTimeOriginal,
                MetadataFieldNames.CaptureOffsetTimeOriginal => _metadata.OffsetTimeOriginal,
                MetadataFieldNames.CaptureSubSecTimeOriginal => _metadata.SubSecTimeOriginal,
                MetadataFieldNames.GpsLatitude => _metadata.GpsLatitude,
                MetadataFieldNames.GpsLongitude => _metadata.GpsLongitude,
                MetadataFieldNames.GpsAltitude => _metadata.GpsAltitudeMeters,
                MetadataFieldNames.GpsDirection => _metadata.GpsDirectionDegrees,
                MetadataFieldNames.ImageOrientation => _metadata.Orientation,
                MetadataFieldNames.SoftwareName => _metadata.SoftwareName,
                MetadataFieldNames.AuthorArtist => _metadata.Artist,
                MetadataFieldNames.AuthorCopyright => _metadata.Copyright,
                _ => throw Failure(path, "Unknown canonical metadata field '" + field + "'."),
            };
            if (value is string text && string.IsNullOrWhiteSpace(text))
            {
                value = null;
            }

            if (value is null && !string.IsNullOrWhiteSpace(_metadata.ReadError))
            {
                throw Failure(path, "The photo metadata could not be read: " + _metadata.ReadError);
            }

            if (value is double number && !double.IsFinite(number))
            {
                throw Failure(path, "The source metadata value must be finite.");
            }

            return value;
        }
    }
}
