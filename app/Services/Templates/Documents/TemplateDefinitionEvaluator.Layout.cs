using Parergon.App.Models.Logos;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using TemplateModels = Parergon.App.Models.Templates;
using DesignAutoLogoSource = Parergon.App.Models.Templates.Documents.AutoLogoSource;
using DesignRegisteredLogoSource = Parergon.App.Models.Templates.Documents.RegisteredLogoSource;

namespace Parergon.App.Services.Templates.Documents;

public sealed partial class TemplateDefinitionEvaluator {
    private sealed partial class Evaluation {
        private sealed record EvaluatedNode(LayoutNode Node, bool Participates, bool HasSemanticContent);

        // The layout engine keeps its own placement/InfoBar pair; both carry the single design InfoBar ID.
        private ContainerPlacement Placement(InfoBar source, string infoBarId) {
            ContainerPlacement result = source switch {
                FrameInfoBar frame => new FrameContainerPlacement(frame.Id, infoBarId, Axis(frame.Thickness)) {
                    Span = frame.Span == PlacementSpan.Canvas ? LayoutFrameSpan.Canvas : LayoutFrameSpan.Photo,
                },
                OverlayInfoBar overlay => new OverlayContainerPlacement(overlay.Id, infoBarId) {
                    Width = Axis(overlay.Width), Height = Axis(overlay.Height),
                    Anchor = Enum.Parse<TemplateModels.OverlayAnchor>(overlay.Anchor.ToString()),
                    Reference = overlay.Reference switch {
                        PhotoOverlayReference => LayoutOverlayReference.Photo,
                        CanvasOverlayReference => LayoutOverlayReference.Canvas,
                        FrameSideOverlayReference reference when _definition.Frame.Edge(reference.Side) is InfoBarFrameEdge edge
                            => LayoutOverlayReference.FramePlacement(edge.Bar.Id),
                        _ => throw Failure("$.definition.infoBars[" + source.Id + "].reference", "Unsupported overlay reference."),
                    },
                    Clip = overlay.Clip == OverlayClip.Canvas ? LayoutOverlayClip.Canvas : LayoutOverlayClip.Reference,
                    OffsetXLength = Length(overlay.Offset.X), OffsetYLength = Length(overlay.Offset.Y),
                },
                _ => throw Failure("$.definition.infoBars[" + source.Id + "]", "Unsupported InfoBar kind."),
            };
            return result with { Inset = Insets(source.Inset), EmptyBehavior = Empty(source.EmptyBehavior) };
        }

        private EvaluatedNode Node(DesignNode source, string infoBarId, ResolvedStyle parent, string path) {
            var id = Key(infoBarId, source.NodeId);
            _occurrences.Add(id, new(infoBarId, source.NodeId));
            if (!source.Enabled || source is LogoNode { Source: NoLogoSource }) return Inactive(source, id);
            if (source.Visibility is MetadataPresentVisibility condition
                && ReadField(condition.Field, path + ".visibility.field") is null) return Inactive(source, id);
            var style = Cascade(parent, source.StyleId, source.TextStyle);
            if (source is ContainerNode container) return Container(container, id, infoBarId, style, path);
            var empty = Empty(source.EmptyBehavior);
            switch (source) {
                case TextNode text:
                    var content = Text(text.Content, path + ".content");
                    if (content.HideNode || string.IsNullOrWhiteSpace(content.Value) && source.EmptyBehavior == EmptyBehavior.Collapse) {
                        return Inactive(source, id);
                    }
                    _leaves.Add(id, TextPaint(content.Value, style, id, infoBarId, path));
                    return new(new LayoutLeaf(id) { EmptyBehavior = empty }, true, !string.IsNullOrWhiteSpace(content.Value));
                case LogoNode logo:
                    var assetId = logo.Source switch {
                        DesignRegisteredLogoSource registered => registered.AssetId,
                        DesignAutoLogoSource => _owner._logos.TryResolveAssetIdByMake(
                            (string?)ReadField(MetadataFieldNames.CameraMake, path + ".source.camera.make")) ?? _owner._logos.TryGetFallbackAssetId(),
                        _ => null,
                    };
                    if (assetId is null) throw Failure(path + ".source", "No registered Logo is available for this photo's camera make.");
                    return Graphic(source, id, infoBarId, style, ResolveGraphic(() => _owner._logos.ResolveRequired(assetId), path + ".source"),
                        logo.Tint, logo.Opacity, path);
                case IconNode icon:
                    return Graphic(source, id, infoBarId, style, ResolveGraphic(() => _owner._icons.ResolveRequired(icon.AssetId), path + ".assetId"),
                        icon.Tint, icon.Opacity, path);
                case RuleNode rule:
                    _leaves.Add(id, new ContainerRectanglePaint(DuSize.Zero, Foreground(rule.Foreground, id, infoBarId)) {
                        StrokeWidthDu = rule.StrokeWidth, HorizontalRule = rule.Direction == RuleDirection.Horizontal,
                    });
                    return new(new LayoutLeaf(id, LayoutLeafKind.Rule) { EmptyBehavior = empty }, true, false);
                case SpacerNode:
                    return new(new LayoutLeaf(id, LayoutLeafKind.Spacer) { EmptyBehavior = empty }, true, false);
                default:
                    throw Failure(path, "Unsupported node kind.");
            }
        }

        private static EvaluatedNode Inactive(DesignNode source, string id) => new(source is ContainerNode
            ? new LayoutContainer(id) { Visible = false }
            : new LayoutLeaf(id) { Visible = false }, false, false);

        private EvaluatedNode Graphic(DesignNode source, string id, string infoBarId, ResolvedStyle style,
            ResolvedLogo resource, GraphicTint tint, double opacity, string path) {
            var ratio = (double)resource.IntrinsicSize.WidthPx / (double)resource.IntrinsicSize.HeightPx;
            if (!double.IsFinite(ratio) || ratio <= 0) throw Failure(path, "The registered graphic has an invalid intrinsic ratio.");
            TemplateModels.ArgbColor? color = tint switch {
                NoGraphicTint => null,
                SolidGraphicTint solid => Color(solid.Color),
                ForegroundGraphicTint => Foreground(style.Foreground, id, infoBarId),
                _ => throw Failure(path + ".tint", "Unsupported graphic tint."),
            };
            _leaves.Add(id, new ContainerGraphicPaint(resource.AssetId, DuSize.Zero) {
                ResolvedResource = resource, TintColor = color, Opacity = opacity,
            });
            return new(new LayoutLeaf(id) { IntrinsicAspectRatio = ratio, EmptyBehavior = Empty(source.EmptyBehavior) }, true, true);
        }

        private static ResolvedLogo ResolveGraphic(Func<ResolvedLogo> resolve, string path) {
            try { return resolve(); }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or IOException) {
                throw Failure(path, "The requested graphic resource cannot be resolved: " + exception.Message, exception);
            }
        }

        private EvaluatedNode Container(ContainerNode source, string id, string infoBarId, ResolvedStyle style, string path) {
            var children = new List<LayoutChildSlot>();
            var evaluatedChildren = new List<EvaluatedNode>();
            for (var index = 0; index < source.Children.Length; index++) {
                var slot = source.Children[index];
                var child = Node(slot.Node, infoBarId, style, path + ".children[" + index + "].node");
                evaluatedChildren.Add(child);
                var size = slot.Node.Size ?? new NodeSize();
                var horizontal = slot.Layout.HorizontalAlign;
                var vertical = slot.Layout.VerticalAlign;
                if (source.Layout is StackLayout stack && slot.Layout.AlignSelf is { } self) {
                    if (stack.Direction == StackDirection.Horizontal) vertical = self; else horizontal = self;
                }
                children.Add(new LayoutChildSlot(child.Node) {
                    Width = Axis(size.Width), Height = Axis(size.Height), Row = slot.Layout.Row ?? 0, Column = slot.Layout.Column ?? 0,
                    HorizontalAlignment = horizontal is { } h ? Align(h) : null,
                    VerticalAlignment = vertical is { } v ? Align(v) : null,
                });
            }
            var participates = source.EmptyBehavior == EmptyBehavior.Keep || evaluatedChildren.Any(child => child.Participates);
            var semantic = evaluatedChildren.Any(child => child.HasSemanticContent);
            var result = new LayoutContainer(id) {
                Padding = Insets(source.Padding), Overflow = source.Overflow == OverflowMode.Clip ? LayoutOverflow.Clip : LayoutOverflow.Visible,
                EmptyBehavior = Empty(source.EmptyBehavior), Children = children.AsReadOnly(),
            };
            if (source.Layout is StackLayout stackLayout) {
                result = result with {
                    Kind = LayoutContainerKind.Stack,
                    Direction = stackLayout.Direction == StackDirection.Horizontal ? LayoutStackDirection.Horizontal : LayoutStackDirection.Vertical,
                    Gap = stackLayout.Gap, MainAlignment = Align(stackLayout.MainAlign), CrossAlignment = Align(stackLayout.CrossAlign),
                };
                var visible = evaluatedChildren.Where(child => child.Participates).ToArray();
                if (stackLayout.Separator is not null && visible.Zip(visible.Skip(1)).Any(pair => pair.First.HasSemanticContent && pair.Second.HasSemanticContent)) {
                    result = result with { Separator = Separator(stackLayout, style, id, infoBarId, path + ".layout.separator") };
                }
            } else if (source.Layout is GridLayout grid) {
                result = result with {
                    Kind = LayoutContainerKind.Grid, Rows = grid.Rows.Select(Axis).ToArray(), Columns = grid.Columns.Select(Axis).ToArray(),
                    RowGap = grid.RowGap, ColumnGap = grid.ColumnGap,
                };
            }
            if (participates && (source.Background is not null || source.Border is not null || source.Radius != 0)) {
                _decorations.Add(id, new ContainerDecoration(source.Background is null ? null : Surface(source.Background, path + ".background"),
                    source.Border is null ? null : Color(source.Border.Color), source.Border?.Width ?? 0, source.Radius));
            }
            return new(result, participates, semantic);
        }

        private LayoutSeparator Separator(StackLayout stack, ResolvedStyle style, string id, string infoBarId, string path) {
            if (stack.Separator is LineSeparator line) {
                _separatorColors.Add(id, Foreground(line.Foreground, id, infoBarId));
                return new LayoutSeparator(line.Width) { CrossLength = Length(line.Length) };
            }
            var glyph = (GlyphSeparator)stack.Separator!;
            var paint = TextPaint(glyph.Text, style, id, infoBarId, path);
            _glyphSeparators.Add(id, paint);
            var pixels = _output.ResolveFontSizeDu(paint.FontSize, path + ".fontSize") * _output.PixelsPerDu;
            var font = paint.ResolvedFont!;
            try {
                var measured = _owner._measurement.Measure(font.AbsolutePath, glyph.Text, pixels, font.FreeTypeFaceIndex,
                    fontFallbacks: paint.FontFallbacks);
                var width = (measured.AdvanceWidthPx + Math.Max(0, -measured.InkBounds.LeftPx)
                    + Math.Max(0, measured.InkBounds.RightPx - measured.AdvanceWidthPx)) / _output.PixelsPerDu;
                var topPadding = measured.InkBounds.HasInk ? Math.Max(0, -measured.InkBounds.TopPx - measured.AscenderPx) : 0;
                var naturalHeight = topPadding + Math.Max(measured.LineHeightPx,
                    measured.InkBounds.HasInk ? measured.AscenderPx + measured.InkBounds.BottomPx : 0);
                var height = (style.LineHeightMultiplier is { } multiplier ? pixels * multiplier : naturalHeight) / _output.PixelsPerDu;
                return stack.Direction == StackDirection.Horizontal ? new LayoutSeparator(width, height) : new LayoutSeparator(height, width);
            } catch (Exception exception) when (exception is ArgumentException or InvalidOperationException) {
                throw Failure(path, "The separator glyph cannot be measured: " + exception.Message, exception);
            }
        }

        private static LayoutAxisSize Axis(AxisSize source) => new() {
            Mode = source switch { FixedAxisSize => LayoutAxisSizeMode.Fixed, FillAxisSize => LayoutAxisSizeMode.Fill, _ => LayoutAxisSizeMode.Content },
            Length = source is FixedAxisSize fixedSize ? Length(fixedSize.Value) : null,
            MinimumLength = Length(source.Min), MaximumLength = source.Max is null ? null : Length(source.Max),
            Weight = source is FillAxisSize fill ? fill.Weight : 1,
        };
        private static LayoutLength Length(DesignLength source) => source switch {
            AbsoluteLength absolute => new LayoutLength(absolute.Value),
            RelativeLength relative => new LayoutLength(relative.Ratio, Enum.Parse<LayoutLengthReference>(relative.Reference.ToString())),
            _ => throw Failure("length", "Unsupported design length."),
        };
        private static DuInsets Insets(Insets value) => new(value.Left, value.Top, value.Right, value.Bottom);
        private static LayoutAlignment Align(MainAlignment value) => Enum.Parse<LayoutAlignment>(value.ToString());
        private static LayoutAlignment Align(CrossAlignment value) => Enum.Parse<LayoutAlignment>(value.ToString());
        private static LayoutEmptyBehavior Empty(EmptyBehavior value) => value == EmptyBehavior.Keep ? LayoutEmptyBehavior.Keep : LayoutEmptyBehavior.Collapse;
    }
}
