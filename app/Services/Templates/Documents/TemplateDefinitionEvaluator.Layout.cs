using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Images;
using Parergon.App.Services.Rendering;
using DesignAutoLogoSource = Parergon.App.Models.Templates.Documents.AutoLogoSource;
using DesignRegisteredLogoSource = Parergon.App.Models.Templates.Documents.RegisteredLogoSource;
using TemplateModels = Parergon.App.Models.Templates;

namespace Parergon.App.Services.Templates.Documents;

public sealed partial class TemplateDefinitionEvaluator
{
    private sealed partial class Evaluation
    {
        private sealed record EvaluatedNode(
            LayoutNode Node,
            bool Participates,
            bool HasSemanticContent,
            double? GraphicAspectRatio = null,
            LogoKind? GraphicKind = null);

        private readonly record struct KnownSpace(double? KnownWidth, double? AvailableWidth, double? AvailableHeight);

        // The layout engine keeps its own placement/InfoBar pair; both carry the single design InfoBar ID.
        private ContainerPlacement Placement(InfoBar source, string infoBarId)
        {
            ContainerPlacement result = source switch
            {
                FrameInfoBar frame => new FrameContainerPlacement(frame.Id, infoBarId, Axis(frame.Thickness))
                {
                    Span = frame.Span == PlacementSpan.Canvas ? LayoutFrameSpan.Canvas : LayoutFrameSpan.Photo,
                },
                OverlayInfoBar overlay => new OverlayContainerPlacement(overlay.Id, infoBarId)
                {
                    Width  = Axis(overlay.Width),
                    Height = Axis(overlay.Height),
                    Anchor = Enum.Parse<TemplateModels.OverlayAnchor>(overlay.Anchor.ToString()),
                    Reference = overlay.Reference switch
                    {
                        PhotoOverlayReference => LayoutOverlayReference.Photo,
                        CanvasOverlayReference => LayoutOverlayReference.Canvas,
                        FrameSideOverlayReference reference when
                            _definition.Frame.Edge(reference.Side) is InfoBarFrameEdge edge
                            => LayoutOverlayReference.FramePlacement(edge.Bar.Id),
                        _ => throw Failure("$.definition.infoBars[" + source.Id + "].reference",
                            "Unsupported overlay reference."),
                    },
                    Clip = overlay.Clip == OverlayClip.Canvas ? LayoutOverlayClip.Canvas : LayoutOverlayClip.Reference,
                    OffsetXLength = Length(overlay.Offset.X),
                    OffsetYLength = Length(overlay.Offset.Y),
                },
                _ => throw Failure("$.definition.infoBars[" + source.Id + "]", "Unsupported InfoBar kind."),
            };
            return result with { Inset = Insets(source.Inset), EmptyBehavior = Empty(source.EmptyBehavior) };
        }

        private EvaluatedNode Node(DesignNode source, string infoBarId, ResolvedStyle parent, string path,
            double labelColumn = 0, KnownSpace space = default)
        {
            var id = Key(infoBarId, source.NodeId);
            _occurrences.Add(id, new(infoBarId, source.NodeId));
            if (!source.Enabled || source is LogoNode { Source: NoLogoSource })
            {
                return Inactive(source, id);
            }

            if (source.Visibility is MetadataPresentVisibility condition
                && ReadField(condition.Field, path + ".visibility.field") is null)
            {
                return Inactive(source, id);
            }

            var style = Cascade(parent, source.StyleId, source.TextStyle);
            if (source is ContainerNode container)
            {
                return Container(container, id, infoBarId, style, path, space);
            }

            var empty = Empty(source.EmptyBehavior);
            switch (source)
            {
                case TextNode text:
                    var labelText = ResolveLabelText(text.Label, text.Content);
                    var content   = Text(text.Content, path + ".content", labelText);
                    if (content.HideNode || string.IsNullOrWhiteSpace(content.Value) &&
                        source.EmptyBehavior == EmptyBehavior.Collapse)
                    {
                        return Inactive(source, id);
                    }

                    if (text.Label is { } label && labelText is { Length: > 0 })
                    {
                        return Labelled(label, labelText, content.Value, style, parent, source.NodeId, id, infoBarId,
                            empty, path, labelColumn);
                    }

                    _leaves.Add(id, TextPaint(content.Value, style, id, infoBarId, path));
                    return new(new LayoutLeaf(id) { EmptyBehavior = empty }, true,
                        !string.IsNullOrWhiteSpace(content.Value));
                case LogoNode logo:
                    string? assetId    = null;
                    string? cameraMake = null;
                    if (logo.Source is DesignRegisteredLogoSource registered)
                    {
                        assetId = registered.AssetId;
                    }
                    else if (logo.Source is DesignAutoLogoSource auto)
                    {
                        cameraMake = (string?)ReadField(MetadataFieldNames.CameraMake, path + ".source.camera.make");
                        assetId = _owner._logos.TryResolveAssetIdByMake(
                            cameraMake,
                            auto.Prefer,
                            allowOtherKind: auto.Fallback == AutoLogoFallback.OtherKind);
                    }

                    if (assetId is not null)
                    {
                        return Graphic(source, id, infoBarId, style,
                            ResolveGraphic(() => _owner._logos.ResolveRequired(assetId), path + ".source"),
                            logo.Tint, logo.Opacity, path);
                    }

                    if (logo.Source is DesignAutoLogoSource { Fallback: AutoLogoFallback.Text })
                    {
                        var fallbackText = CameraMakeFormatter.FormatUppercase(cameraMake);
                        if (!string.IsNullOrWhiteSpace(fallbackText))
                        {
                            _leaves.Add(id, TextPaint(fallbackText, style, id, infoBarId, path));
                            return new(new LayoutLeaf(id) { EmptyBehavior = empty }, true, true);
                        }
                    }

                    if (source.EmptyBehavior == EmptyBehavior.Collapse)
                    {
                        return Inactive(source, id);
                    }

                    return new(new LayoutLeaf(id) { EmptyBehavior = empty }, true, false);
                default:
                    throw Failure(path, "Unsupported node kind.");
            }
        }

        // Label geometry in multiples of the text's own size, so a label keeps its proportions at any size.
        private const double LabelFontScale     = 0.8;
        private const double LabelGap           = 40d / 35;
        private const double PlainLabelGap      = 0.35;
        private const double LabelPaddingX      = 14d / 35;
        private const double LabelPaddingY      = 11d / 35;
        private const double LabelStroke        = 4d / 35;
        private const double LabelRadius        = 13d / 35;
        private const double LabelMinimumWidth  = 75d / 35;
        private const double LabelMinimumHeight = 54d / 35;

        private static string? ResolveLabelText(TextLabel? label, DesignTextContent content)
        {
            if (label is null)
            {
                return null;
            }

            if (label.Text.Length > 0)
            {
                return label.Text;
            }

            if (content.Segments is not [MetadataBinding binding])
            {
                return null;
            }

            return binding.Field switch
            {
                MetadataFieldNames.ExposureAperture => "F",
                MetadataFieldNames.ExposureShutterSpeed => "S",
                MetadataFieldNames.ExposureIso => "ISO",
                MetadataFieldNames.ExposureFocalLength or MetadataFieldNames.ExposureFocalLength35mm => "FL",
                MetadataFieldNames.ExposureCompensation => "EV",
                MetadataFieldNames.CameraMake or MetadataFieldNames.CameraModel => "CAM",
                MetadataFieldNames.LensMake or MetadataFieldNames.LensModel => "LENS",
                MetadataFieldNames.CaptureDateTimeOriginal or MetadataFieldNames.CaptureOffsetTimeOriginal
                    or MetadataFieldNames.CaptureSubSecTimeOriginal => "DATE",
                MetadataFieldNames.GpsLatitude or MetadataFieldNames.GpsLongitude or MetadataFieldNames.GpsAltitude
                    or MetadataFieldNames.GpsDirection => "GPS",
                MetadataFieldNames.AuthorArtist or MetadataFieldNames.AuthorCopyright => "BY",
                _ => null,
            };
        }

        /// <summary>
        /// A labelled text is one design object drawn as a caption and a value side by side. The object's own
        /// layout ID is the pair, so selection and highlighting cover both; the parts get derived IDs.
        /// </summary>
        private EvaluatedNode Labelled(TextLabel label, string labelText, string value, ResolvedStyle style,
            ResolvedStyle container,
            string nodeId, string id,
            string infoBarId, LayoutEmptyBehavior empty, string path, double labelColumn)
        {
            var em        = style.FontSize.Value;
            var valueId   = Key(infoBarId, nodeId, 'v');
            var captionId = Key(infoBarId, nodeId, 'c');
            var boxId     = Key(infoBarId, nodeId, 'x');
            _leaves.Add(valueId, TextPaint(value, style, valueId, infoBarId, path));
            _leaves.Add(captionId,
                TextPaint(labelText, CaptionStyle(style, container), captionId, infoBarId, path + ".label"));
            var outlined = label.Box == TextLabelBox.Outline;
            var box = new LayoutContainer(boxId)
            {
                MainAlignment  = LayoutAlignment.Center,
                CrossAlignment = LayoutAlignment.Center,
                Padding = outlined
                    ? new DuInsets(em * LabelPaddingX, em * LabelPaddingY, em * LabelPaddingX, em * LabelPaddingY)
                    : DuInsets.Zero,
                Children = [new LayoutChildSlot(new LayoutLeaf(captionId))],
            };
            if (outlined)
            {
                _decorations.Add(boxId,
                    new ContainerDecoration(null, DecorationStroke(style.Foreground, boxId, infoBarId),
                        em * LabelStroke,
                        em * LabelRadius));
            }

            var pair = new LayoutContainer(id)
            {
                // The parts are clipped by the container that holds the text, as a plain text would be.
                Overflow       = LayoutOverflow.Visible,
                Gap            = em * (outlined ? LabelGap : PlainLabelGap),
                CrossAlignment = LayoutAlignment.Center,
                EmptyBehavior  = empty,
                Children =
                [
                    new LayoutChildSlot(box)
                    {
                        Width =
                            outlined
                                ? LayoutAxisSize.Content(Math.Max(em * LabelMinimumWidth, labelColumn))
                                : LayoutAxisSize.Content(),
                        Height = outlined
                            ? LayoutAxisSize.Content(em * LabelMinimumHeight)
                            : LayoutAxisSize.Content(),
                    },
                    new LayoutChildSlot(new LayoutLeaf(valueId)),
                ],
            };
            return new(pair, true, !string.IsNullOrWhiteSpace(value));
        }

        /// <summary>
        /// The caption takes the text's family, weight and colour at a smaller, upright size. Its fallback fonts
        /// come from the surrounding container, because a text may narrow its own fallbacks to suit its value.
        /// </summary>
        private static ResolvedStyle CaptionStyle(ResolvedStyle style, ResolvedStyle container) => style with
        {
            FontSize = new DesignFontSize { Value = style.FontSize.Value * LabelFontScale },
            Slant = FontSlant.Normal,
            FallbackFamilyIds = container.FallbackFamilyIds,
        };

        /// <summary>
        /// Framed labels stacked in one column share the width of the widest, so the values beside them line up.
        /// Returns zero when the container is not a column or holds fewer than two framed labels.
        /// </summary>
        private double LabelColumn(ContainerNode source, string infoBarId, ResolvedStyle style, string path)
        {
            if (source.Layout is not StackLayout { Direction: StackDirection.Vertical })
            {
                return 0;
            }

            var widest = 0d;
            var count  = 0;
            for (var index = 0; index < source.Children.Length; index++)
            {
                if (source.Children[index].Node is not TextNode
                    {
                        Enabled: true, Label: { Box: TextLabelBox.Outline } label
                    } text || ResolveLabelText(label, text.Content) is not { Length: > 0 } labelText)
                {
                    continue;
                }

                var own         = Cascade(style, text.StyleId, text.TextStyle);
                var captionPath = path + ".children[" + index + "].node.label";
                var paint = TextPaint(labelText, CaptionStyle(own, style), Key(infoBarId, text.NodeId, 'c'), infoBarId,
                    captionPath, recordAutomatic: false);
                widest = Math.Max(widest,
                    TextWidthDu(paint, labelText, captionPath) + 2 * own.FontSize.Value * LabelPaddingX);
                count++;
            }

            return count >= 2 ? widest : 0;
        }

        /// <summary>The natural width the layout engine gives one line of this text.</summary>
        private double TextWidthDu(ContainerTextPaint paint, string text, string path)
        {
            var pixels = _output.ResolveFontSizeDu(paint.FontSize, path + ".fontSize") * _output.PixelsPerDu;
            var font   = paint.ResolvedFont!;
            try
            {
                var measured = _owner._measurement.Measure(font.AbsolutePath, text, pixels, font.FreeTypeFaceIndex,
                    paint.SyntheticItalic, paint.SyntheticBold, paint.FontFallbacks);
                return (measured.AdvanceWidthPx + Math.Max(0, -measured.InkBounds.LeftPx)
                                                + Math.Max(0, measured.InkBounds.RightPx - measured.AdvanceWidthPx)) /
                       _output.PixelsPerDu;
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                throw Failure(path, "The label cannot be measured: " + exception.Message, exception);
            }
        }

        private static EvaluatedNode Inactive(DesignNode source, string id) => new(source is ContainerNode
            ? new LayoutContainer(id) { Visible = false }
            : new LayoutLeaf(id) { Visible      = false }, false, false);

        private EvaluatedNode Graphic(DesignNode source, string id, string infoBarId, ResolvedStyle style,
            ResolvedLogo resource, GraphicTint tint, double opacity, string path)
        {
            var                       activeResource   = resource;
            TemplateModels.ArgbColor? color            = null;
            var                       preserveColor    = false;
            var                       switchOnDarkByBg = false;

            switch (tint)
            {
                case NoGraphicTint:
                    if (!resource.IsMonochromeOnly)
                    {
                        ApplyPreserveColorAndOnDark(resource, id, infoBarId, style,
                            ref activeResource, out preserveColor, out switchOnDarkByBg);
                    }
                    else
                    {
                        // 纯单色 Logo 默认跟随文字前景色（含 autoContrast），避免在深/浅背景上消失。
                        color = Foreground(style.Foreground, id, infoBarId);
                    }

                    break;
                case ForegroundGraphicTint:
                    if (resource.MonoVariant is { IsAvailable: true, IntrinsicSize: not null } monoForFg)
                    {
                        activeResource = resource with
                        {
                            AbsolutePath = monoForFg.AbsolutePath,
                            Format = monoForFg.Format,
                            IntrinsicSize = monoForFg.IntrinsicSize,
                        };
                        color = Foreground(style.Foreground, id, infoBarId);
                    }
                    else
                    {
                        // 无 mono 变体的彩色 Logo 按品牌原色保护策略保持原色，并在声明了 onDark 变体时于深底自动切换。
                        ApplyPreserveColorAndOnDark(resource, id, infoBarId, style,
                            ref activeResource, out preserveColor, out switchOnDarkByBg);
                    }

                    break;
                case SolidGraphicTint solid:
                    if (resource.MonoVariant is { IsAvailable: true, IntrinsicSize: not null } monoForSolid)
                    {
                        activeResource = resource with
                        {
                            AbsolutePath = monoForSolid.AbsolutePath,
                            Format = monoForSolid.Format,
                            IntrinsicSize = monoForSolid.IntrinsicSize,
                        };
                    }

                    color = Color(solid.Color);
                    break;
                default:
                    throw Failure(path + ".tint", "Unsupported graphic tint.");
            }

            var ratio = (double)activeResource.IntrinsicSize.WidthPx / (double)activeResource.IntrinsicSize.HeightPx;
            if (!double.IsFinite(ratio) || ratio <= 0)
            {
                throw Failure(path, "The registered graphic has an invalid intrinsic ratio.");
            }

            _leaves.Add(id,
                new ContainerGraphicPaint(activeResource.AssetId, DuSize.Zero)
                {
                    ResolvedResource         = activeResource,
                    TintColor                = color,
                    PreserveColor            = preserveColor,
                    SwitchOnDarkByBackground = switchOnDarkByBg,
                    Opacity                  = opacity,
                });
            return new(new LayoutLeaf(id) { IntrinsicAspectRatio = ratio, EmptyBehavior = Empty(source.EmptyBehavior) },
                true, true, ratio, activeResource.Kind);
        }

        private void ApplyPreserveColorAndOnDark(
            ResolvedLogo resource,
            string id,
            string infoBarId,
            ResolvedStyle style,
            ref ResolvedLogo activeResource,
            out bool preserveColor,
            out bool switchOnDarkByBg)
        {
            preserveColor    = true;
            switchOnDarkByBg = false;
            if (resource.OnDarkVariant is not { IsAvailable: true, IntrinsicSize: not null } onDark)
            {
                return;
            }

            if (style.Foreground is AutoContrastForeground)
            {
                _                = Foreground(style.Foreground, id, infoBarId);
                switchOnDarkByBg = true;
            }
            else if (style.Foreground is SolidForeground solidFg
                     && PerceptualColor.ComputeApcaLuminance(Color(solidFg.Color)) > 0.5)
            {
                activeResource = resource with
                {
                    AbsolutePath = onDark.AbsolutePath,
                    Format = onDark.Format,
                    IntrinsicSize = onDark.IntrinsicSize,
                };
            }
        }

        private static ResolvedLogo ResolveGraphic(Func<ResolvedLogo> resolve, string path)
        {
            try
            {
                return resolve();
            }
            catch (Exception exception) when
                (exception is ArgumentException or InvalidOperationException or IOException)
            {
                throw Failure(path, "The requested graphic resource cannot be resolved: " + exception.Message,
                    exception);
            }
        }

        private EvaluatedNode Container(ContainerNode source, string id, string infoBarId, ResolvedStyle style,
            string path, KnownSpace containerSpace)
        {
            var children          = new List<LayoutChildSlot>();
            var evaluatedChildren = new List<EvaluatedNode>();
            var labelColumn       = LabelColumn(source, infoBarId, style, path);
            var borderWidth       = source.Border?.Width ?? 0;
            var innerSpace        = ShrinkByPadding(containerSpace, source.Padding, borderWidth);
            for (var index = 0; index < source.Children.Length; index++)
            {
                var slot       = source.Children[index];
                var childSpace = ChildSpace(source, slot, innerSpace);
                var child = Node(slot.Node, infoBarId, style, path + ".children[" + index + "].node", labelColumn,
                    childSpace);
                evaluatedChildren.Add(child);
                var size       = slot.Node.Size ?? new NodeSize();
                var widthAxis  = Axis(size.Width);
                var heightAxis = Axis(size.Height);
                if (slot.Node is LogoNode logo && child.Participates)
                {
                    if (child.GraphicAspectRatio is { } ratio)
                    {
                        var maxWidthFactor = child.GraphicKind == LogoKind.Wordmark
                            ? LogoSizePolicy.WordmarkMaxSoftCompressedWidthFactor
                            : LogoSizePolicy.MaxSoftCompressedWidthFactor;
                        if (LogoSizePolicy.IsAutomatic(logo.Size))
                        {
                            var targetHeight = LogoSizePolicy.ResolveAutoHeight(_output.PhotoSizeDu.Width,
                                childSpace.KnownWidth, childSpace.AvailableHeight);
                            var balanced = LogoSizePolicy.ResolveOpticallyBalancedSize(targetHeight, ratio,
                                childSpace.AvailableWidth, maxWidthFactor);
                            widthAxis  = LayoutAxisSize.Fixed(balanced.Width);
                            heightAxis = LayoutAxisSize.Fixed(balanced.Height);
                        }
                        else if (LogoSizePolicy.IsSingleHeightSize(logo.Size, out var targetHeight))
                        {
                            var balanced = LogoSizePolicy.ResolveOpticallyBalancedSize(targetHeight, ratio,
                                maxWidthFactor: maxWidthFactor);
                            widthAxis  = LayoutAxisSize.Fixed(balanced.Width);
                            heightAxis = LayoutAxisSize.Fixed(balanced.Height);
                        }
                    }
                    else
                    {
                        // 命中文本兜底（fallback: text）或空占位时按自然文本内容排布，避免沿用 Logo 固定尺寸盒导致文字裁切。
                        widthAxis  = LayoutAxisSize.Content();
                        heightAxis = LayoutAxisSize.Content();
                    }
                }

                var horizontal = slot.Layout.HorizontalAlign;
                var vertical   = slot.Layout.VerticalAlign;
                if (source.Layout is StackLayout stack && slot.Layout.AlignSelf is { } self)
                {
                    if (stack.Direction == StackDirection.Horizontal)
                    {
                        vertical = self;
                    }
                    else
                    {
                        horizontal = self;
                    }
                }

                children.Add(new LayoutChildSlot(child.Node)
                {
                    Width               = widthAxis,
                    Height              = heightAxis,
                    Row                 = slot.Layout.Row ?? 0,
                    Column              = slot.Layout.Column ?? 0,
                    HorizontalAlignment = horizontal is { } h ? Align(h) : null,
                    VerticalAlignment   = vertical is { } v ? Align(v) : null,
                });
            }

            var participates = source.EmptyBehavior == EmptyBehavior.Keep ||
                               evaluatedChildren.Any(child => child.Participates);
            var semantic = evaluatedChildren.Any(child => child.HasSemanticContent);
            var result = new LayoutContainer(id)
            {
                Padding       = Insets(source.Padding),
                BorderWidth   = borderWidth,
                Overflow      = source.Overflow == OverflowMode.Clip ? LayoutOverflow.Clip : LayoutOverflow.Visible,
                EmptyBehavior = Empty(source.EmptyBehavior),
                Children      = children.AsReadOnly(),
            };
            if (source.Layout is StackLayout stackLayout)
            {
                result = result with
                {
                    Kind = LayoutContainerKind.Stack,
                    Direction =
                    stackLayout.Direction == StackDirection.Horizontal
                        ? LayoutStackDirection.Horizontal
                        : LayoutStackDirection.Vertical,
                    Gap = stackLayout.Gap,
                    MainAlignment = Align(stackLayout.MainAlign),
                    CrossAlignment = Align(stackLayout.CrossAlign),
                };
                var visible = evaluatedChildren.Where(child => child.Participates).ToArray();
                if (stackLayout.Separator is not null && visible.Zip(visible.Skip(1))
                        .Any(pair => pair.First.HasSemanticContent && pair.Second.HasSemanticContent))
                {
                    result = result with
                    {
                        Separator = Separator(stackLayout, style, id, infoBarId, path + ".layout.separator")
                    };
                }
            }
            else if (source.Layout is GridLayout grid)
            {
                result = result with
                {
                    Kind = LayoutContainerKind.Grid,
                    Rows = grid.Rows.Select(Axis).ToArray(),
                    Columns = grid.Columns.Select(Axis).ToArray(),
                    RowGap = grid.RowGap,
                    ColumnGap = grid.ColumnGap,
                };
            }

            if (participates && (source.Background is not null || source.Border is not null || source.Radius != 0))
            {
                _decorations.Add(id, new ContainerDecoration(
                    source.Background is null ? null : Surface(source.Background, path + ".background"),
                    source.Border is null ? null : DecorationStroke(source.Border.Foreground, id, infoBarId),
                    source.Border?.Width ?? 0,
                    source.Radius));
            }

            return new(result, participates, semantic);
        }

        private LayoutSeparator Separator(StackLayout stack, ResolvedStyle style, string id, string infoBarId,
            string path)
        {
            if (stack.Separator is LineSeparator line)
            {
                _separatorColors.Add(id, Foreground(line.Foreground, id, infoBarId));
                _separatorKinds.Add(id, LayoutSeparatorKind.Line);
                var lineLength = line.Length is RelativeLength
                {
                    Reference: LengthReference.ParentHeight or LengthReference.ParentWidth
                } relative
                    ? relative with
                    {
                        Reference = stack.Direction == StackDirection.Horizontal
                            ? LengthReference.ParentHeight
                            : LengthReference.ParentWidth
                    }
                    : line.Length;
                return new LayoutSeparator(line.Width)
                {
                    Kind = LayoutSeparatorKind.Line, CrossLength = Length(lineLength)
                };
            }

            if (stack.Separator is CrossSeparator cross)
            {
                _separatorColors.Add(id, Foreground(cross.Foreground, id, infoBarId));
                _separatorKinds.Add(id, LayoutSeparatorKind.Cross);
                return new LayoutSeparator(0) { Kind = LayoutSeparatorKind.Cross, ShortSideRatio = cross.Scale };
            }

            if (stack.Separator is DotSeparator dot)
            {
                _separatorColors.Add(id, Foreground(dot.Foreground, id, infoBarId));
                _separatorKinds.Add(id, LayoutSeparatorKind.Dot);
                return new LayoutSeparator(0) { Kind = LayoutSeparatorKind.Dot, ShortSideRatio = dot.Scale };
            }

            var glyph = (GlyphSeparator)stack.Separator!;
            var paint = TextPaint(glyph.Text, style, id, infoBarId, path);
            _glyphSeparators.Add(id, paint);
            _separatorKinds.Add(id, LayoutSeparatorKind.Glyph);
            var pixels = _output.ResolveFontSizeDu(paint.FontSize, path + ".fontSize") * _output.PixelsPerDu;
            var font   = paint.ResolvedFont!;
            try
            {
                var measured = _owner._measurement.Measure(font.AbsolutePath, glyph.Text, pixels,
                    font.FreeTypeFaceIndex,
                    paint.SyntheticItalic, paint.SyntheticBold, paint.FontFallbacks);
                var width = (measured.AdvanceWidthPx + Math.Max(0, -measured.InkBounds.LeftPx)
                                                     + Math.Max(0,
                                                         measured.InkBounds.RightPx - measured.AdvanceWidthPx)) /
                            _output.PixelsPerDu;
                var topPadding = measured.InkBounds.HasInk
                    ? Math.Max(0, -measured.InkBounds.TopPx - measured.AscenderPx)
                    : 0;
                var naturalHeight = topPadding + Math.Max(measured.LineHeightPx,
                    measured.InkBounds.HasInk ? measured.AscenderPx + measured.InkBounds.BottomPx : 0);
                var height = (style.LineHeightMultiplier is { } multiplier ? pixels * multiplier : naturalHeight) /
                             _output.PixelsPerDu;
                return stack.Direction == StackDirection.Horizontal
                    ? new LayoutSeparator(width, height)
                    : new LayoutSeparator(height, width);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                throw Failure(path, "The separator glyph cannot be measured: " + exception.Message, exception);
            }
        }

        private static LayoutAxisSize Axis(AxisSize source) => new()
        {
            Mode = source switch
            {
                FixedAxisSize => LayoutAxisSizeMode.Fixed,
                FillAxisSize => LayoutAxisSizeMode.Fill,
                _ => LayoutAxisSizeMode.Content
            },
            Length        = source is FixedAxisSize fixedSize ? Length(fixedSize.Value) : null,
            MinimumLength = Length(source.Min),
            MaximumLength = source.Max is null ? null : Length(source.Max),
            Weight        = source is FillAxisSize fill ? fill.Weight : 1,
        };

        private static LayoutLength Length(DesignLength source) => source switch
        {
            AbsoluteLength absolute => new LayoutLength(absolute.Value),
            RelativeLength relative => new LayoutLength(relative.Ratio,
                Enum.Parse<LayoutLengthReference>(relative.Reference.ToString())),
            _ => throw Failure("length", "Unsupported design length."),
        };

        private static DuInsets Insets(Insets value) => new(value.Left, value.Top, value.Right, value.Bottom);
        private static LayoutAlignment Align(MainAlignment value) => Enum.Parse<LayoutAlignment>(value.ToString());
        private static LayoutAlignment Align(CrossAlignment value) => Enum.Parse<LayoutAlignment>(value.ToString());

        private static LayoutEmptyBehavior Empty(EmptyBehavior value) => value == EmptyBehavior.Keep
            ? LayoutEmptyBehavior.Keep
            : LayoutEmptyBehavior.Collapse;

        private KnownSpace InitialSpace(InfoBar bar) => bar switch
        {
            FrameInfoBar frame => FrameInitialSpace(frame),
            OverlayInfoBar overlay => OverlayInitialSpace(overlay),
            _ => default,
        };

        private KnownSpace FrameInitialSpace(FrameInfoBar frame)
        {
            var side            = FindFrameSide(frame);
            var horizontalInset = frame.Inset.Left + frame.Inset.Right;
            var verticalInset   = frame.Inset.Top + frame.Inset.Bottom;
            if (side is FrameSide.Top or FrameSide.Bottom)
            {
                var knownW = Math.Max(0, _output.PhotoSizeDu.Width - horizontalInset);
                var availH = ResolveBoundMax(frame.Thickness, null, _output.PhotoSizeDu.Height, verticalInset);
                return new(knownW, knownW, availH);
            }

            if (side is FrameSide.Left or FrameSide.Right)
            {
                var spanHeight = FrameSpanHeight(frame.Span);
                var availH     = spanHeight is { } sh ? Math.Max(0, sh - verticalInset) : (double?)null;
                var fixedW = frame.Thickness is FixedAxisSize fixedAxis
                    ? ResolveKnownLength(fixedAxis.Value, _output.PhotoSizeDu.Width, null)
                    : null;
                var knownW = fixedW is { } fw ? Math.Max(0, fw - horizontalInset) : (double?)null;
                var availW = knownW ??
                             ResolveBoundMax(frame.Thickness, _output.PhotoSizeDu.Width, null, horizontalInset);
                return new(knownW, availW, availH);
            }

            return default;
        }

        private KnownSpace OverlayInitialSpace(OverlayInfoBar overlay)
        {
            var (refW, refH) = OverlayReferenceSize(overlay.Reference);
            var horizontalInset = overlay.Inset.Left + overlay.Inset.Right;
            var verticalInset   = overlay.Inset.Top + overlay.Inset.Bottom;
            var (knownW, availW) = ResolveOverlayAxis(overlay.Width, refW, refW, refH, horizontalInset);
            var (knownH, availH) = ResolveOverlayAxis(overlay.Height, refH, refW, refH, verticalInset);
            return new(knownW, availW, knownH ?? availH);
        }

        private (double? Definite, double? UpperBound) ResolveOverlayAxis(
            AxisSize axis, double? fillReference, double? parentWidth, double? parentHeight, double inset)
        {
            var definite = axis switch
            {
                FixedAxisSize fixedSize => ResolveKnownLength(fixedSize.Value, parentWidth, parentHeight),
                FillAxisSize when fillReference is { } refSize => refSize,
                _ => (double?)null,
            };
            var max = axis.Max is not null ? ResolveKnownLength(axis.Max, parentWidth, parentHeight) : null;
            if (definite is { } value)
            {
                if (max is { } cap)
                {
                    value = Math.Min(value, cap);
                }

                var adjusted = Math.Max(0, value - inset);
                return (adjusted, adjusted);
            }

            return (null, max is { } bound ? Math.Max(0, bound - inset) : null);
        }

        private (double? Width, double? Height) OverlayReferenceSize(OverlayReference reference) => reference switch
        {
            PhotoOverlayReference => (_output.PhotoSizeDu.Width, _output.PhotoSizeDu.Height),
            FrameSideOverlayReference sideRef => FrameSideSize(sideRef.Side),
            CanvasOverlayReference => (CanvasKnownWidth(), CanvasKnownHeight()),
            _ => (null, null),
        };

        private (double? Width, double? Height) FrameSideSize(FrameSide side)
        {
            var edge = _definition.Frame.Edge(side);
            if (edge is not InfoBarFrameEdge { Bar: var bar })
            {
                return (null, null);
            }

            if (side is FrameSide.Top or FrameSide.Bottom)
            {
                return (_output.PhotoSizeDu.Width, TryResolveFrameExtent(edge));
            }

            return (TryResolveFrameExtent(edge), FrameSpanHeight(bar.Span));
        }

        private double? FrameSpanHeight(PlacementSpan span) => span == PlacementSpan.Photo
            ? _output.PhotoSizeDu.Height
            : CanvasKnownHeight();

        private double? CanvasKnownWidth() =>
            TryResolveFrameExtent(_definition.Frame.Left) is { } left
            && TryResolveFrameExtent(_definition.Frame.Right) is { } right
                ? _output.PhotoSizeDu.Width + left + right
                : null;

        private double? CanvasKnownHeight() =>
            TryResolveFrameExtent(_definition.Frame.Top) is { } top
            && TryResolveFrameExtent(_definition.Frame.Bottom) is { } bottom
                ? _output.PhotoSizeDu.Height + top + bottom
                : null;

        private double? TryResolveFrameExtent(FrameEdge edge) => edge switch
        {
            NoFrameEdge => 0,
            BorderFrameEdge border => ResolveKnownLength(border.Thickness, null, null),
            InfoBarFrameEdge { Bar.Thickness: FixedAxisSize fixedAxis } => ResolveKnownLength(fixedAxis.Value, null,
                null),
            _ => null,
        };

        private FrameSide? FindFrameSide(FrameInfoBar target)
        {
            foreach (var side in new[] { FrameSide.Top, FrameSide.Right, FrameSide.Bottom, FrameSide.Left })
            {
                if (_definition.Frame.Edge(side) is InfoBarFrameEdge edge && ReferenceEquals(edge.Bar, target))
                {
                    return side;
                }
            }

            return null;
        }

        private double? ResolveBoundMax(AxisSize axis, double? parentWidth, double? parentHeight, double inset)
        {
            var limit = axis switch
            {
                FixedAxisSize fixedSize => ResolveKnownLength(fixedSize.Value, parentWidth, parentHeight),
                _ => axis.Max is not null ? ResolveKnownLength(axis.Max, parentWidth, parentHeight) : null,
            };
            return limit is { } value ? Math.Max(0, value - inset) : null;
        }

        private double? ResolveKnownLength(DesignLength? length, double? parentWidth, double? parentHeight) =>
            length switch
            {
                AbsoluteLength absolute => absolute.Value,
                RelativeLength { Reference: LengthReference.PhotoWidth, Ratio: var r } => _output.PhotoSizeDu.Width * r,
                RelativeLength { Reference: LengthReference.PhotoHeight, Ratio: var r } => _output.PhotoSizeDu.Height *
                    r,
                RelativeLength { Reference: LengthReference.ParentWidth, Ratio: var r } => parentWidth is { } pw
                    ? pw * r
                    : null,
                RelativeLength { Reference: LengthReference.ParentHeight, Ratio: var r } => parentHeight is { } ph
                    ? ph * r
                    : null,
                _ => null,
            };

        private static KnownSpace ShrinkByPadding(KnownSpace space, Insets padding, double borderWidth = 0)
        {
            var horizontal = padding.Left + padding.Right + borderWidth * 2;
            var vertical   = padding.Top + padding.Bottom + borderWidth * 2;
            return new(
                space.KnownWidth is { } kw ? Math.Max(0, kw - horizontal) : null,
                space.AvailableWidth is { } aw ? Math.Max(0, aw - horizontal) : null,
                space.AvailableHeight is { } ah ? Math.Max(0, ah - vertical) : null);
        }

        private KnownSpace ChildSpace(ContainerNode parent, ChildSlot slot, KnownSpace innerSpace)
        {
            var knownW = innerSpace.KnownWidth;
            var availW = innerSpace.AvailableWidth;
            var availH = innerSpace.AvailableHeight;

            if (parent.Layout is GridLayout grid)
            {
                var colIndex = slot.Layout.Column ?? 0;
                if (colIndex >= 0 && colIndex < grid.Columns.Length)
                {
                    var col = grid.Columns[colIndex];
                    if (col is FixedAxisSize fc)
                    {
                        var fixedColW = ResolveKnownLength(fc.Value, innerSpace.KnownWidth, innerSpace.AvailableHeight);
                        knownW = fixedColW;
                        availW = fixedColW;
                    }
                    else if (col is FillAxisSize && grid.Columns.Length == 1)
                    {
                        availW = MinNullable(innerSpace.AvailableWidth,
                            ResolveBoundMax(col, innerSpace.KnownWidth, innerSpace.AvailableHeight, 0));
                    }
                    else
                    {
                        knownW = null;
                        availW = MinNullable(innerSpace.AvailableWidth,
                            ResolveBoundMax(col, innerSpace.KnownWidth, innerSpace.AvailableHeight, 0));
                    }
                }

                var rowIndex = slot.Layout.Row ?? 0;
                if (rowIndex >= 0 && rowIndex < grid.Rows.Length)
                {
                    var row = grid.Rows[rowIndex];
                    if (row is FixedAxisSize fr)
                    {
                        availH = ResolveKnownLength(fr.Value, innerSpace.KnownWidth, innerSpace.AvailableHeight);
                    }
                    else if (row is FillAxisSize && grid.Rows.Length == 1)
                    {
                        availH = MinNullable(innerSpace.AvailableHeight,
                            ResolveBoundMax(row, innerSpace.KnownWidth, innerSpace.AvailableHeight, 0));
                    }
                    else
                    {
                        availH = ResolveBoundMax(row, innerSpace.KnownWidth, innerSpace.AvailableHeight, 0);
                    }
                }
            }

            if (slot.Node is ContainerNode childContainer && childContainer.Size is { } cs)
            {
                if (cs.Width is FixedAxisSize fw)
                {
                    var fixedWidth = ResolveKnownLength(fw.Value, knownW, availH);
                    if (fixedWidth is { } w)
                    {
                        knownW = w;
                        availW = w;
                    }
                }
                else
                {
                    availW = MinNullable(availW, ResolveBoundMax(cs.Width, knownW, availH, 0));
                }

                if (cs.Height is FixedAxisSize fh)
                {
                    var fixedHeight = ResolveKnownLength(fh.Value, knownW, availH);
                    if (fixedHeight is { } h)
                    {
                        availH = h;
                    }
                }
                else
                {
                    availH = MinNullable(availH, ResolveBoundMax(cs.Height, knownW, availH, 0));
                }
            }

            return new(knownW, availW, availH);
        }

        private static double? MinNullable(double? a, double? b) => (a, b) switch
        {
            ({ } x, { } y) => Math.Min(x, y),
            ({ } x, null) => x,
            (null, { } y) => y,
            _ => null,
        };
    }
}
