using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Rendering;

namespace Parergon.TemplateContractTests;

/// <summary>Evaluates the bundled design into ordinary containers, without legacy solved coordinates.</summary>
internal static class BundledOverlayContainerFixture {
    public static ContainerPaintDocument Create(EffectiveTemplate template, ImageMetadata metadata,
        ContainerOutputContext output, OverlayAnchor? anchorOverride = null) {
        var overlay = template.Overlays.Single();
        var anchor = anchorOverride ?? overlay.Anchor;
        var bar = template.InfoBars.Single(bar => bar.Id == overlay.InfoBarId);
        var resolver = new MetadataTextResolver();
        var children = new List<LayoutChildSlot>();
        var leaves = new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal);
        foreach (var text in bar.Items.OfType<EffectiveTextInfoBarItem>().Where(item => item.IsActive)
                     .OrderBy(item => item.Row).ThenBy(item => item.Order)) {
            var content = resolver.Resolve(text.Content, metadata, template.MetadataDefaults);
            foreach (var segment in content.Segments.Where(segment => !string.IsNullOrWhiteSpace(segment.Text))) {
                var id = text.Id + "-line-" + children.Count;
                children.Add(new(new LayoutLeaf(id)));
                // Legacy "pt" was a relative 96/72 logical size. Preserve that
                // visual scale as du; Oxanium has no registered real italic.
                leaves.Add(id, new ContainerTextPaint(segment.Text, text.Font.FontId,
                    new((double)text.Font.FontSizePt * 96 / 72, ContainerFontSizeUnit.Du),
                    text.Font.Color ?? new ArgbColor(255, 255, 255, 255)));
            }
        }
        var column = anchor switch {
            OverlayAnchor.TopLeft or OverlayAnchor.CenterLeft or OverlayAnchor.BottomLeft => -1,
            OverlayAnchor.TopCenter or OverlayAnchor.Center or OverlayAnchor.BottomCenter => 0,
            _ => 1,
        };
        var row = anchor switch {
            OverlayAnchor.TopLeft or OverlayAnchor.TopCenter or OverlayAnchor.TopRight => -1,
            OverlayAnchor.CenterLeft or OverlayAnchor.Center or OverlayAnchor.CenterRight => 0,
            _ => 1,
        };
        var inset = (double)(overlay.InsetLogical ?? 0);
        var insetX = Math.Min(inset, Math.Max(0, (output.PhotoSizeDu.Width - 1 / output.PixelsPerDu) / 2));
        var insetY = Math.Min(inset, Math.Max(0, (output.PhotoSizeDu.Height - 1 / output.PixelsPerDu) / 2));
        return new ContainerPaintDocument {
            Layout = new ContainerLayoutDocument {
                InfoBars = [new(bar.Id, new LayoutContainer("overlay-root") {
                    Direction = LayoutStackDirection.Vertical,
                    CrossAlignment = column switch { -1 => LayoutAlignment.Start, 0 => LayoutAlignment.Center, _ => LayoutAlignment.End },
                    Gap = (double)bar.RowGapLogical, Children = children,
                })],
                Placements = [new OverlayContainerPlacement(overlay.Id, bar.Id) {
                    Anchor = anchor, EmptyBehavior = LayoutEmptyBehavior.Collapse, Clip = LayoutOverlayClip.Reference,
                    Width = LayoutAxisSize.Content(max: Math.Max(0, output.PhotoSizeDu.Width - 2 * insetX)),
                    Height = LayoutAxisSize.Content(max: Math.Max(0, output.PhotoSizeDu.Height - 2 * insetY)),
                    OffsetX = -column * insetX + (double)overlay.OffsetX * output.PhotoSizeDu.Width / 100,
                    OffsetY = -row * insetY + (double)overlay.OffsetY * output.PhotoSizeDu.Height / 100,
                }],
            },
            Leaves = leaves,
        };
    }
}
