using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Studio;

/// <summary>
/// The photo Studio previews a template on until the author picks one. Its shooting data aligns with
/// the shared sample registry; any field it leaves out shows as <see cref="MissingText"/>.
/// </summary>
public sealed class StudioSamplePhoto
{
    public const string MissingText = "NULL";

    public StudioSamplePhoto()
    {
    }

    [ActivatorUtilitiesConstructor]
    public StudioSamplePhoto(SamplePhotoRegistry samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (samples.DefaultSample is { } sample)
        {
            Path     = sample.FilePath;
            Metadata = CreateMetadataOverride(sample.Registration.Metadata);
        }
    }

    public string Path
    {
        get;
        init;
    } = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "samples", "default.png");

    public ImageMetadataOverride Metadata
    {
        get;
        init;
    } = CreateMetadataOverride(CreateFallbackSampleMetadata());

    public bool IsAvailable => File.Exists(Path);

    internal static (string Path, ImageMetadataOverride Metadata)? ResolvePreviewInput(
        SamplePhotoRegistry? samples, StudioSamplePhoto? fallbackSample, string? sampleId)
    {
        if (samples?.ResolveSample(sampleId) is { } registered)
        {
            return (registered.FilePath, CreateMetadataOverride(registered.Registration.Metadata));
        }

        if (fallbackSample is { IsAvailable: true })
        {
            return (fallbackSample.Path, fallbackSample.Metadata);
        }

        return null;
    }

    internal static ImageMetadataOverride CreateMetadataOverride(ImageMetadata metadata)
    {
        var normalized = TemplatePreviewSourceLoader.CreateSampleMetadata(metadata);
        return new ImageMetadataOverride
        {
            HasLens                = normalized.LensModel is not null || normalized.LensMake is not null,
            LensMake               = normalized.LensMake,
            LensModel              = normalized.LensModel,
            HasCamera              = normalized.CameraMake is not null || normalized.CameraModel is not null,
            CameraMake             = normalized.CameraMake,
            CameraModel            = normalized.CameraModel,
            HasFocalLength         = normalized.FocalLengthMillimeters is not null,
            FocalLengthMillimeters = normalized.FocalLengthMillimeters,
            HasAperture            = normalized.Aperture is not null,
            Aperture               = normalized.Aperture,
            HasShutter             = normalized.ShutterSpeedSeconds is not null,
            ShutterSpeedSeconds    = normalized.ShutterSpeedSeconds,
            HasIso                 = normalized.Iso is not null,
            Iso                    = normalized.Iso,
            HasCaptured            = normalized.DateTimeOriginal is not null,
            DateTimeOriginal       = normalized.DateTimeOriginal,
            SampleMetadata         = normalized,
        };
    }

    private static ImageMetadata CreateFallbackSampleMetadata() => new()
    {
        CameraMake               = "SONY",
        CameraModel              = "ILCE-7M4",
        LensMake                 = "SIGMA",
        LensModel                = "24-70mm F2.8 DG DN | Art 019",
        FocalLengthMillimeters   = 70,
        FocalLength35Millimeters = 105,
        Aperture                 = 14,
        ShutterSpeedSeconds      = 0.004m,
        Iso                      = 100,
        ExposureCompensation     = 0,
        ExposureMode             = 1,
        ExposureProgram          = 1,
        MeteringMode             = 5,
        Flash                    = 16,
        WhiteBalance             = 0,
        ColorSpace               = 1,
        DateTimeOriginal         = new DateTime(2025, 5, 4, 17, 13, 13),
        OffsetTimeOriginal       = "+08:00",
        SubSecTimeOriginal       = "489",
        GpsLatitude              = 30.5728,
        GpsLongitude             = 104.0668,
        GpsAltitudeMeters        = 500,
        GpsDirectionDegrees      = 0,
        Orientation              = 1,
        SoftwareName             = "ILCE-7M4 v4.00",
        Artist                   = "Chang He",
        Copyright                = "© 2025 Chang He",
    };

    /// <summary>
    /// The definition as previewed on the sample: metadata the preset does not carry is printed as
    /// <see cref="MissingText"/> rather than hidden, so the author sees every field the template reads.
    /// Only the preview changes; the template keeps its own missing-value policy.
    /// </summary>
    public static TemplateDefinition ShowMissingFields(TemplateDefinition definition)
    {
        var placeholder = new FallbackTextPolicy { Text = MissingText };
        return (definition with { Formatting = definition.Formatting with { OnMissing = placeholder } })
            .MapBars(bar => bar with { Root = Node(bar.Root) });

        DesignNode Node(DesignNode node) => node switch
        {
            TextNode text => text with
            {
                Content = text.Content with
                {
                    Segments = text.Content.Segments.Select(segment =>
                        segment is MetadataBinding { OnMissing: not null } binding
                            ? binding with { OnMissing = placeholder }
                            : segment).ToImmutableArray(),
                }
            },
            ContainerNode container => container with
            {
                Children = container.Children.Select(slot => slot with { Node = Node(slot.Node) })
                    .ToImmutableArray(),
            },
            _ => node,
        };
    }
}
