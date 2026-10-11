using Parergon.App.Models.Fonts;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;

namespace Parergon.App.Services.Rendering;

public sealed partial class InfoBarPlanBuilder {
    /// <summary>
    /// Measures selected values individually, then anchors their compact vertical
    /// stack inside the photograph. Each native item still contains one line.
    /// </summary>
    public (ResolvedTemplateGeometry Geometry, InfoBarPlanBuildResult Content) CreateParameterOverlayPlans(
        EffectiveTemplate template,
        ResolvedTemplateGeometry geometry,
        ImageMetadata metadata,
        VisualScale visualScale) {
        var warnings = new List<FontRegistryWarning>(_fontRegistry.Warnings);
        var plans = new List<ResolvedInfoBarRenderPlan>();
        var placements = geometry.InfoBarPlacements.ToDictionary(placement => placement.PlacementId);
        var overlays = geometry.Overlays.ToDictionary(overlay => overlay.Id);
        foreach (var overlay in template.Overlays.Where(overlay =>
                     overlay.ContentLayout == OverlayContentLayout.ParameterLines)) {
            var placementId = $"overlay.{overlay.Id}";
            var placement = placements[placementId];
            var lines = MeasureParameterLines(template.MetadataDefaults, placement.InfoBar, metadata,
                visualScale, warnings);
            var gap = ResolveRoundedVisualMeasurement(placement.InfoBar.RowGapLogical, visualScale, 1d,
                "Parameter row gap");
            var available = ResolveParameterOverlayArea(overlay, geometry.ImageBounds, visualScale);
            var maximumWidth = Math.Min(available.Width,
                geometry.ImageBounds.Width * decimal.ToDouble(overlay.Width / 100m));
            var maximumHeight = Math.Min(available.Height,
                geometry.ImageBounds.Height * decimal.ToDouble(overlay.Height / 100m));
            var width = Math.Max(1, (int)Math.Ceiling(Math.Min(maximumWidth,
                lines.Count == 0 ? 1d : lines.Max(line => line.Width))));
            var naturalHeight = lines.Sum(line => line.Height) + gap * Math.Max(0, lines.Count - 1);
            var height = Math.Max(1, (int)Math.Ceiling(Math.Min(maximumHeight, naturalHeight)));
            var offsetX = checked((int)Math.Round(overlay.OffsetX * geometry.ImageBounds.Width / 100m,
                MidpointRounding.AwayFromZero));
            var offsetY = checked((int)Math.Round(overlay.OffsetY * geometry.ImageBounds.Height / 100m,
                MidpointRounding.AwayFromZero));
            var anchored = TemplateGeometryResolver.ResolveOverlayBounds(available, overlay.Anchor,
                width, height, offsetX, offsetY);
            var bounds = new PixelRect(
                Math.Clamp(anchored.X, available.X, available.X + available.Width - width),
                Math.Clamp(anchored.Y, available.Y, available.Y + available.Height - height), width, height);
            var clip = new ContentPixelRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            var items = new List<ResolvedInfoBarItem>();
            var y = (double)bounds.Y;
            foreach (var line in lines) {
                if (y >= bounds.Y + bounds.Height) {
                    break;
                }
                var x = overlay.Anchor switch {
                    OverlayAnchor.TopLeft or OverlayAnchor.CenterLeft or OverlayAnchor.BottomLeft => bounds.X,
                    OverlayAnchor.TopCenter or OverlayAnchor.Center or OverlayAnchor.BottomCenter =>
                        bounds.X + (bounds.Width - line.Width) / 2d,
                    _ => bounds.X + bounds.Width - line.Width,
                };
                items.Add(new ResolvedTextInfoBarItem(line.Id,
                    new ContentPixelRect(x + line.PenOffset, y + line.PenTopOffset,
                        line.Measurement.AdvanceWidthPx, line.Measurement.LineHeightPx),
                    clip, line.Text, line.FontPath, line.Color, line.FontSizePx, line.FontFaceIndex,
                    line.SyntheticItalic, line.SyntheticBold, line.AutoForeground, line.FontFallbacks));
                y += line.Height + gap;
            }
            overlays[overlay.Id] = overlays[overlay.Id] with { Bounds = bounds };
            placements[placementId] = placement with {
                Bounds = bounds, DefaultThicknessPx = height, ActualThicknessPx = height,
            };
            plans.Add(new ResolvedInfoBarRenderPlan(placementId, placement.InfoBar.BackgroundColor,
                items.AsReadOnly()));
        }
        return (geometry with {
            Overlays = Array.AsReadOnly(geometry.Overlays.Select(overlay => overlays[overlay.Id]).ToArray()),
            InfoBarPlacements = Array.AsReadOnly(geometry.InfoBarPlacements
                .Select(placement => placements[placement.PlacementId]).ToArray()),
        }, new InfoBarPlanBuildResult(plans.AsReadOnly(), warnings.Distinct().ToArray()));
    }

    private List<ParameterOverlayLine> MeasureParameterLines(
        MetadataDefaults defaults,
        EffectiveInfoBar infoBar,
        ImageMetadata metadata,
        VisualScale scale,
        List<FontRegistryWarning> warnings) {
        var lines = new List<ParameterOverlayLine>();
        foreach (var item in infoBar.Items.Where(item => item.IsActive)
                     .OrderBy(item => item.Row).ThenBy(item => item.Order)) {
            if (item is not EffectiveTextInfoBarItem text) {
                throw new InvalidOperationException("Parameter overlays support only Text items.");
            }
            var content = _metadataTextResolver.Resolve(text.Content, metadata, defaults);
            if (content.IsEmpty) {
                continue;
            }
            var font = _fontRegistry.ResolveForText(text.Font.FontId, content.Text);
            warnings.AddRange(font.Warnings);
            var fontFallbacks = _fontRegistry.ResolveGlyphFallbacks(font.Resource, text.Font.Bold, text.Font.Italic);
            var syntheticItalic = text.Font.Italic && !FontStyleSelector.IsItalic(font.Resource);
            var syntheticBold = text.Font.Bold && !FontStyleSelector.IsBold(font.Resource);
            var fontSize = ResolveVisualMeasurement(text.Font.FontSizePt * 96m / 72m, scale, 1d,
                "Parameter font size");
            foreach (var segment in content.Segments.Where(segment => !string.IsNullOrWhiteSpace(segment.Text))) {
                var measured = _textMeasurementService.Measure(font.Resource.AbsolutePath, segment.Text,
                    fontSize, font.Resource.FreeTypeFaceIndex, syntheticItalic, syntheticBold, fontFallbacks);
                var penOffset = measured.InkBounds.HasInk ? -Math.Min(0d, measured.InkBounds.LeftPx) : 0d;
                var width = Math.Max(measured.AdvanceWidthPx,
                    measured.InkBounds.HasInk ? measured.InkBounds.RightPx : 0d) + penOffset;
                var penTopOffset = measured.InkBounds.HasInk
                    ? Math.Max(0d, -measured.InkBounds.TopPx - measured.AscenderPx) : 0d;
                var height = Math.Max(measured.LineHeightPx, measured.InkBounds.HasInk
                    ? measured.AscenderPx + measured.InkBounds.BottomPx : 0d) + penTopOffset;
                if (!double.IsFinite(width) || width <= 0d
                    || !double.IsFinite(measured.LineHeightPx) || measured.LineHeightPx <= 0d
                    || !double.IsFinite(height) || height <= 0d) {
                    throw new InvalidOperationException("Parameter text requires finite positive measured dimensions.");
                }
                lines.Add(new ParameterOverlayLine($"{text.Id}-line-{lines.Count}", segment.Text,
                    font.Resource.AbsolutePath, text.Font.Color ?? DefaultTextColor, fontSize, measured,
                    width, height, penOffset, penTopOffset, font.Resource.FreeTypeFaceIndex, syntheticItalic, syntheticBold,
                    text.Font.AutoForeground, fontFallbacks));
            }
        }
        return lines;
    }

    private static PixelRect ResolveParameterOverlayArea(
        TemplateOverlay overlay, PixelRect image, VisualScale scale) {
        var inset = scale.ResolveLogical(overlay.InsetLogical ?? 0m);
        var insetX = (int)Math.Min(Math.Round(inset, MidpointRounding.AwayFromZero), (image.Width - 1) / 2);
        var insetY = (int)Math.Min(Math.Round(inset, MidpointRounding.AwayFromZero), (image.Height - 1) / 2);
        return new PixelRect(image.X + insetX, image.Y + insetY,
            image.Width - 2 * insetX, image.Height - 2 * insetY);
    }

    private sealed record ParameterOverlayLine(
        string Id, string Text, string FontPath, ArgbColor Color, double FontSizePx,
        TextMeasurement Measurement, double Width, double Height, double PenOffset, double PenTopOffset,
        int FontFaceIndex, bool SyntheticItalic, bool SyntheticBold, bool AutoForeground,
        NativeFontFallbacks? FontFallbacks);
}
