using System.Collections.Immutable;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates.Studio;

/// <summary>Captures application defaults only when creating a design from scratch.</summary>
public sealed class StudioDraftFactory {
    private readonly TemplateDocumentSerializer _serializer;
    private readonly ApplicationConfigurationService _configuration;

    public StudioDraftFactory(TemplateDocumentSerializer serializer, ApplicationConfigurationService configuration) {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    }

    public StudioDraft Create(string name) {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var configuration = _configuration.Configuration;
        var defaults = configuration.TemplateDefaults;
        var placementId = Guid.NewGuid().ToString("N");
        var infoBarId = Guid.NewGuid().ToString("N");
        // A percentage of the photo long edge converts to ten du per percent.
        FrameEdge edge = defaults.BorderPercent == 0 ? new NoFrameEdge() : new BorderFrameEdge {
            Thickness = new AbsoluteLength((double)defaults.BorderPercent * 10),
            Color = defaults.BorderColor.ToString(),
        };
        var definition = new TemplateDefinition {
            FormatVersion = TemplateDocumentSerializer.DefinitionFormatVersion,
            Canvas = new DesignCanvas(),
            Background = defaults.Background.Mode switch {
                BackgroundMode.Black => new SolidBackground { Color = "#FF000000" },
                BackgroundMode.Blurry => new BlurredPhotoBackground { Blur = defaults.Background.Blur },
                _ => new SolidBackground { Color = "#FFFFFFFF" },
            },
            RootTextStyle = new TextStyle {
                Font = new FontRequest {
                    FamilyId = StyleValue<string>.Explicit("montserrat"),
                    Weight = StyleValue<int>.Explicit(400),
                    Slant = StyleValue<FontSlant>.Explicit(FontSlant.Normal),
                    FallbackFamilyIds = StyleValue<ImmutableArray<string>>.Explicit([]),
                },
                FontSize = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = 24, Unit = FontSizeUnit.Du }),
                LineHeight = StyleValue<LineHeight>.Explicit(new LineHeight()),
                Foreground = StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = "#FF111111" }),
            },
            TextStyles = [],
            Formatting = new FormattingPolicy {
                Locale = "invariant", CameraModelSymbols = configuration.Global.CameraModelSymbols,
                // The legacy fallback preference has no fallback text. Do not invent artwork text.
                OnMissing = new HideSegmentPolicy(),
            },
            Frame = new DesignFrame {
                Top = edge, Right = edge, Left = edge,
                Bottom = new InfoBarFrameEdge { PlacementId = placementId },
            },
            Placements = [new FramePlacement {
                PlacementId = placementId, InfoBarId = infoBarId,
                Thickness = new ContentAxisSize { Min = new AbsoluteLength(64), Max = new AbsoluteLength(160) },
                Inset = new Insets { Top = 12, Right = 20, Bottom = 12, Left = 20 },
            }],
            InfoBars = [new InfoBarDefinition {
                InfoBarId = infoBarId, Background = new SolidBackground { Color = "#FFFFFFFF" },
                Root = new ContainerNode {
                    NodeId = Guid.NewGuid().ToString("N"),
                    Layout = new StackLayout { Direction = StackDirection.Horizontal, MainAlign = MainAlignment.Center },
                    Children = [new ChildSlot { Node = new TextNode {
                        NodeId = Guid.NewGuid().ToString("N"),
                        Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "Text" }] },
                    }}],
                },
            }],
        };
        var capabilities = new TemplateCapabilities {
            FormatVersion = TemplateDocumentSerializer.CapabilityFormatVersion, Rules = [],
        };
        return StudioDraft.Create(_serializer.CreateSnapshot(definition, capabilities),
            new TemplateEntryMetadata { Name = name.Trim(), ThumbnailId = "v8.minimal" }, serializer: _serializer);
    }
}
