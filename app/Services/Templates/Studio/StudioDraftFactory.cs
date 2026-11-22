using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates.Studio;

/// <summary>Creates a new design from one of the starting layouts.</summary>
public sealed class StudioDraftFactory
{
    private readonly TemplateDocumentSerializer      _serializer;
    private readonly ApplicationConfigurationService _configuration;

    public StudioDraftFactory(TemplateDocumentSerializer serializer, ApplicationConfigurationService configuration)
    {
        _serializer    = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    }

    /// <summary>
    /// A new, unsaved design from a starting layout (a bar under the photo unless another is chosen). Camera model
    /// symbols follow the application setting at the moment the design is created.
    /// </summary>
    public StudioDraft Create(string name, string starter = StudioStarterLayouts.TopBottom)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var definition = Renew(StudioStarterLayouts.Load(_serializer, starter));
        definition = definition with
        {
            Formatting = definition.Formatting with
            {
                CameraModelSymbols = _configuration.Configuration.Global.CameraModelSymbols,
            }
        };
        return StudioDraft.Create(_serializer.CreateSnapshot(definition),
            new TemplateEntryMetadata { Name = name.Trim(), ThumbnailId = "v8.minimal" }, serializer: _serializer);
    }

    /// <summary>
    /// The starting layout with new identities for its info bars and objects, so every new design has its own
    /// even when two are made from the same layout. Shared text style names are kept.
    /// </summary>
    private static TemplateDefinition Renew(TemplateDefinition definition)
    {
        static string NewId() => Guid.NewGuid().ToString("N");

        static DesignNode Node(DesignNode node) => node is ContainerNode container
            ? container with
            {
                NodeId = NewId(),
                Children = [.. container.Children.Select(slot => slot with { Node = Node(slot.Node) })]
            }
            : node with { NodeId = NewId() };

        var frame = definition.Frame;
        foreach (var side in new[] { FrameSide.Top, FrameSide.Right, FrameSide.Bottom, FrameSide.Left })
        {
            if (frame.Edge(side) is InfoBarFrameEdge { Bar: { } bar })
            {
                frame = frame.WithEdge(side,
                    new InfoBarFrameEdge { Bar = bar with { Id = NewId(), Root = Node(bar.Root) } });
            }
        }

        return definition with
        {
            Frame = frame,
            Overlays =
            [
                .. definition.Overlays.Select(overlay => overlay with { Id = NewId(), Root = Node(overlay.Root) })
            ]
        };
    }
}
