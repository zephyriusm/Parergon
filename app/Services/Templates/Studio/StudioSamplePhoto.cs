using System.Collections.Immutable;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Studio;

/// <summary>
/// The photo Studio previews a template on until the author picks one. Its shooting data is a fixed
/// preset that fills the fields most templates use; any field it leaves out shows as <see cref="MissingText"/>.
/// </summary>
public sealed class StudioSamplePhoto
{
    public const string MissingText = "NULL";

    public string Path
    {
        get;
        init;
    } = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "template-previews", "sample.png");

    public ImageMetadataOverride Metadata
    {
        get;
        init;
    } = new()
    {
        HasLens                = true,
        LensModel              = "24-70mm F2.8 DG DN | Art 019",
        HasCamera              = true,
        CameraMake             = "Sony",
        CameraModel            = "ILCE-7M4",
        HasFocalLength         = true,
        FocalLengthMillimeters = 70,
        HasAperture            = true,
        Aperture               = 2.8,
        HasShutter             = true,
        ShutterSpeedSeconds    = 0.1m,
        HasIso                 = true,
        Iso                    = 50,
        HasCaptured            = true,
        DateTimeOriginal       = new DateTime(2026, 1, 5, 20, 8, 23),
    };

    public bool IsAvailable => File.Exists(Path);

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
