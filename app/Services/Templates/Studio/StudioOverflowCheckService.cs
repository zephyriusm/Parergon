using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates.Studio;

/// <summary>One aspect ratio and lens name, and how the template fits it.</summary>
public sealed record StudioOverflowCase(string Ratio, string LensModel, ContainerFitReport Report);

/// <summary>
/// Lays the design out (no photo is read) for the common aspect ratios with long shooting data and a set of
/// long lens names, and reports where text would not fit and what output-time fitting would do about it.
/// It only informs the author; the template and the exported images are not changed by it.
/// </summary>
public sealed class StudioOverflowCheckService(
    TemplateDefinitionEvaluator evaluator,
    ContainerNativePlanBuilder plans,
    TemplateDocumentSerializer serializer)
{
    private const int    LongEdge  = 6000;
    private const double OutputPpi = 300;

    /// <summary>Landscape and portrait camera photos, phone photos and phone stories.</summary>
    public static IReadOnlyList<(string Label, int Width, int Height)> Ratios
    {
        get;
    } =
    [
        ("3:2", LongEdge, LongEdge * 2 / 3), ("2:3", LongEdge * 2 / 3, LongEdge),
        ("3:4", LongEdge * 3 / 4, LongEdge), ("9:16", LongEdge * 9 / 16, LongEdge),
    ];

    /// <summary>Long real lens names, from a usual zoom to a phone's descriptive name.</summary>
    public static IReadOnlyList<string> LensModels
    {
        get;
    } =
    [
        "FE 24-70mm F2.8 GM II", "FE 200-600mm F5.6-6.3 G OSS", "RF100-500mm F4.5-7.1 L IS USM",
        "NIKKOR Z 180-600mm f/5.6-6.3 VR", "150-600mm F5-6.3 DG DN OS | Sports 023",
        "iPhone 15 Pro Max back triple camera 6.86mm f/1.78",
    ];

    public IReadOnlyList<StudioOverflowCase> Check(TemplateDefinition definition,
        CancellationToken cancellationToken = default)
    {
        var snapshot = serializer.CreateSnapshot(definition);
        var results  = new List<StudioOverflowCase>();
        foreach (var lens in LensModels)
        {
            var metadata = new ImageMetadataOverride
            {
                HasLens                = true,
                LensModel              = lens,
                HasCamera              = true,
                CameraMake             = "Sony",
                CameraModel            = "ILCE-7M4",
                // Long shooting values: a long focal length, a fractional aperture, a fast shutter, a high ISO.
                HasFocalLength         = true,
                FocalLengthMillimeters = 600,
                HasAperture            = true,
                Aperture               = 6.3,
                HasShutter             = true,
                ShutterSpeedSeconds    = 1m / 2000m,
                HasIso                 = true,
                Iso                    = 12800,
                HasCaptured            = true,
                DateTimeOriginal       = new DateTime(2026, 1, 5, 20, 8, 23),
            }.ApplyTo(new ImageMetadata());
            foreach (var (label, width, height) in Ratios)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var size      = new RasterImageSize(width, height);
                var output    = new ContainerOutputContext(size, size, OutputPpi);
                var evaluated = evaluator.EvaluateValidated(snapshot, metadata, output);
                results.Add(new(label, lens, plans.InspectFit(evaluated.Document, output)));
            }
        }

        return results;
    }
}
