using System.Collections.Immutable;
using System.Globalization;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Documents;

public sealed partial class TemplateDocumentValidator {
    private sealed partial class Validation {
        private static bool NestedCard(ContainerNode card) {
            var pending = new Stack<DesignNode>(card.Children.Where(slot => slot?.Node is not null).Select(slot => slot.Node));
            while (pending.TryPop(out var node)) {
                if (node is not ContainerNode container) continue;
                if (container.AsCard) return true;
                foreach (var slot in container.Children) if (slot?.Node is not null) pending.Push(slot.Node);
            }
            return false;
        }

        public void Definition(TemplateDefinition? definition, string path) {
            if (definition is null) {
                Error(path, "A complete definition is required.");
                return;
            }
            if (definition.FormatVersion != 8) {
                Error(path + ".formatVersion", "Only definition format version 8 is supported.");
            }
            if (definition.Canvas is { } canvas) {
                Nonnegative(canvas.PhotoCornerRadius, path + ".canvas.photoCornerRadius");
                EnumValue(canvas.WidthExpansionSide, path + ".canvas.widthExpansionSide");
                if (canvas.MinimumAspectRatio is { } ratio) Positive(ratio, path + ".canvas.minimumAspectRatio");
            } else {
                Error(path + ".canvas", "A canvas declaration is required.");
            }
            Background(definition.Background, path + ".background");
            Style(definition.RootTextStyle, path + ".rootTextStyle", complete: true);
            Formatting(definition.Formatting, path + ".formatting");
            if (Array(definition.TextStyles, path + ".textStyles")) {
                for (var i = 0; i < definition.TextStyles.Length; i++) {
                    var stylePath = $"{path}.textStyles[{i}]";
                    var style = definition.TextStyles[i];
                    if (style is null) {
                        Error(stylePath, "A shared text style is required.");
                        continue;
                    }
                    if (Id(style.StyleId, stylePath + ".styleId") && !_styles.Add(style.StyleId)) {
                        Error(stylePath + ".styleId", "The style ID is duplicated.");
                    }
                    Style(style, stylePath, allowShared: true);
                }
            }
            if (Array(definition.InfoBars, path + ".infoBars")) {
                var ownedNodes = new HashSet<DesignNode>(ReferenceEqualityComparer.Instance);
                for (var i = 0; i < definition.InfoBars.Length; i++) {
                    var barPath = $"{path}.infoBars[{i}]";
                    var bar = definition.InfoBars[i];
                    if (bar is null) {
                        Error(barPath, "An InfoBar definition is required.");
                        continue;
                    }
                    if (Id(bar.InfoBarId, barPath + ".infoBarId") && !_bars.TryAdd(bar.InfoBarId, bar)) {
                        Error(barPath + ".infoBarId", "The InfoBar ID is duplicated.");
                    }
                    Background(bar.Background, barPath + ".background");
                    StyleReference(bar.StyleId, barPath + ".styleId");
                    if (bar.TextStyle is not null) Style(bar.TextStyle, barPath + ".textStyle");
                    if (bar.Root is not ContainerNode) {
                        Error(barPath + ".root", "An InfoBar must own a container root.");
                    }
                    Nodes(bar.Root, bar.InfoBarId, barPath + ".root", ownedNodes);
                }
            }
            if (Array(definition.Placements, path + ".placements")) {
                for (var i = 0; i < definition.Placements.Length; i++) {
                    var placementPath = $"{path}.placements[{i}]";
                    var placement = definition.Placements[i];
                    if (placement is null) {
                        Error(placementPath, "A placement declaration is required.");
                        continue;
                    }
                    if (Id(placement.PlacementId, placementPath + ".placementId")
                        && !_placements.TryAdd(placement.PlacementId, placement)) {
                        Error(placementPath + ".placementId", "The placement ID is duplicated.");
                    }
                    if (Id(placement.InfoBarId, placementPath + ".infoBarId") && !_bars.ContainsKey(placement.InfoBarId)) {
                        Error(placementPath + ".infoBarId", "The referenced InfoBar does not exist.");
                    }
                    Insets(placement.Inset, placementPath + ".inset");
                    EnumValue(placement.EmptyBehavior, placementPath + ".emptyBehavior");
                    switch (placement) {
                        case FramePlacement frame:
                            Axis(frame.Thickness, placementPath + ".thickness", photoOnly: true, allowFill: false);
                            EnumValue(frame.Span, placementPath + ".span");
                            break;
                        case OverlayPlacement overlay:
                            Axis(overlay.Width, placementPath + ".width");
                            Axis(overlay.Height, placementPath + ".height");
                            OverlayReference(overlay.Reference, placementPath + ".reference", requireExisting: false);
                            EnumValue(overlay.Anchor, placementPath + ".anchor");
                            EnumValue(overlay.Clip, placementPath + ".clip");
                            Offset(overlay.Offset, placementPath + ".offset");
                            break;
                        default:
                            Error(placementPath, "The placement kind is unsupported.");
                            break;
                    }
                }
                // Resolve Overlay references after all placements have been indexed.
                for (var i = 0; i < definition.Placements.Length; i++) {
                    if (definition.Placements[i] is OverlayPlacement overlay) {
                        OverlayReference(overlay.Reference, $"{path}.placements[{i}].reference", requireExisting: true);
                    }
                }
            }
            Frame(definition.Frame, definition.Canvas, path);
        }

        private void Frame(DesignFrame? frame, DesignCanvas? canvas, string path) {
            if (frame is null) {
                Error(path + ".frame", "All four frame sides must be declared.");
                return;
            }
            var references = new Dictionary<string, int>(StringComparer.Ordinal);
            var edges = new[] { frame.Top, frame.Right, frame.Bottom, frame.Left };
            var names = new[] { "top", "right", "bottom", "left" };
            for (var i = 0; i < edges.Length; i++) {
                var edgePath = $"{path}.frame.{names[i]}";
                switch (edges[i]) {
                    case NoFrameEdge:
                        break;
                    case BorderFrameEdge border:
                        Length(border.Thickness, edgePath + ".thickness", photoOnly: true);
                        Color(border.Color, edgePath + ".color");
                        break;
                    case InfoBarFrameEdge infoBar:
                        if (!Id(infoBar.PlacementId, edgePath + ".placementId")) break;
                        references.TryGetValue(infoBar.PlacementId, out var count);
                        references[infoBar.PlacementId] = count + 1;
                        if (!_placements.TryGetValue(infoBar.PlacementId, out var referenced) || referenced is not FramePlacement placed) {
                            Error(edgePath + ".placementId", "A frame side must reference a structural placement.");
                        } else if ((i == 0 || i == 2) && placed.Span == PlacementSpan.Canvas) {
                            Error(edgePath + ".placementId", "Only left and right structural placements may span the canvas.");
                        }
                        break;
                    default:
                        Error(edgePath, "A supported frame side is required.");
                        break;
                }
            }
            foreach (var (id, placement) in _placements) {
                references.TryGetValue(id, out var count);
                if ((placement is FramePlacement && count != 1) || (placement is OverlayPlacement && count != 0)) {
                    Error(path + ".frame", $"Placement '{id}' must be referenced by exactly one side if structural, and no sides if Overlay.");
                }
            }
            if (canvas?.MinimumAspectRatio is not null) {
                var target = canvas.WidthExpansionSide == WidthExpansionSide.Left ? frame.Left : frame.Right;
                if (target is not InfoBarFrameEdge edge
                    || edge.PlacementId is null
                    || !_placements.TryGetValue(edge.PlacementId, out var placement)
                    || placement is not FramePlacement { Thickness: ContentAxisSize }) {
                    Error(path + ".canvas.widthExpansionSide", "Aspect-ratio expansion requires a content structural placement on the selected side.");
                }
            }
        }

        private void Nodes(DesignNode? root, string infoBarId, string path, HashSet<DesignNode> owned) {
            var pending = new Stack<(DesignNode? Node, bool IsRoot, string Path, int Depth)>();
            pending.Push((root, true, path, 0));
            while (pending.TryPop(out var item)) {
                var node = item.Node;
                if (item.Depth > 128) {
                    Error(item.Path, "The tree exceeds the supported document nesting depth.");
                    continue;
                }
                if (node is null) {
                    Error(item.Path, "A node is required.");
                    continue;
                }
                if (!owned.Add(node)) {
                    Error(item.Path, "A node is owned more than once or forms a cycle.");
                    continue;
                }
                if (Id(node.NodeId, item.Path + ".nodeId")
                    && !_nodes.TryAdd(node.NodeId, new(node, infoBarId, item.IsRoot, item.Path))) {
                    Error(item.Path + ".nodeId", "Node IDs must be unique across all InfoBars.");
                }
                if (node.DisplayName is { } displayName
                    && (string.IsNullOrWhiteSpace(displayName) || displayName.Any(char.IsControl))) {
                    Error(item.Path + ".displayName", "A display name must contain visible text without control characters.");
                }
                if (item.IsRoot && node.Size is not null) {
                    Error(item.Path + ".size", "The root receives its size from its placement and cannot declare size.");
                } else if (node.Size is not null) {
                    Size(node.Size, item.Path + ".size");
                }
                EnumValue(node.EmptyBehavior, item.Path + ".emptyBehavior");
                StyleReference(node.StyleId, item.Path + ".styleId");
                if (node.TextStyle is not null) Style(node.TextStyle, item.Path + ".textStyle");
                Visibility(node.Visibility, item.Path + ".visibility");
                switch (node) {
                    case ContainerNode container:
                        Insets(container.Padding, item.Path + ".padding");
                        if (container.Background is not null) Background(container.Background, item.Path + ".background");
                        if (container.Border is not null) Border(container.Border, item.Path + ".border");
                        Nonnegative(container.Radius, item.Path + ".radius");
                        EnumValue(container.Overflow, item.Path + ".overflow");
                        if (container.AsCard && NestedCard(container)) {
                            Error(item.Path + ".asCard", "A card container cannot contain another card container.");
                        }
                        Layout(container.Layout, item.Path + ".layout");
                        if (Array(container.Children, item.Path + ".children")) {
                            var cells = new HashSet<(int, int)>();
                            for (var i = container.Children.Length - 1; i >= 0; i--) {
                                var slot = container.Children[i];
                                var slotPath = $"{item.Path}.children[{i}]";
                                if (slot is null) {
                                    Error(slotPath, "A child slot is required.");
                                    continue;
                                }
                                Child(slot.Layout, container.Layout, slotPath + ".layout", cells);
                                pending.Push((slot.Node, false, slotPath + ".node", item.Depth + 1));
                            }
                        }
                        break;
                    case TextNode text:
                        Content(text.Content, item.Path + ".content");
                        break;
                    case LogoNode logo:
                        LogoSource(logo.Source, item.Path + ".source");
                        Tint(logo.Tint, item.Path + ".tint");
                        UnitInterval(logo.Opacity, item.Path + ".opacity");
                        GraphicSize(logo.Size, item.Path + ".size");
                        break;
                    case IconNode icon:
                        ResourceId(icon.AssetId, item.Path + ".assetId");
                        Tint(icon.Tint, item.Path + ".tint");
                        UnitInterval(icon.Opacity, item.Path + ".opacity");
                        GraphicSize(icon.Size, item.Path + ".size");
                        break;
                    case RuleNode rule:
                        EnumValue(rule.Direction, item.Path + ".direction");
                        Nonnegative(rule.StrokeWidth, item.Path + ".strokeWidth");
                        Foreground(rule.Foreground, item.Path + ".foreground");
                        break;
                    case SpacerNode:
                        break;
                    default:
                        Error(item.Path, "The node kind is unsupported.");
                        break;
                }
            }
        }

        private void Layout(ContainerLayoutSpec? layout, string path) {
            switch (layout) {
                case StackLayout stack:
                    EnumValue(stack.Direction, path + ".direction");
                    Nonnegative(stack.Gap, path + ".gap");
                    EnumValue(stack.MainAlign, path + ".mainAlign");
                    EnumValue(stack.CrossAlign, path + ".crossAlign");
                    if (stack.Separator is not null) Separator(stack.Separator, path + ".separator");
                    break;
                case GridLayout grid:
                    Tracks(grid.Rows, path + ".rows");
                    Tracks(grid.Columns, path + ".columns");
                    Nonnegative(grid.RowGap, path + ".rowGap");
                    Nonnegative(grid.ColumnGap, path + ".columnGap");
                    break;
                default:
                    Error(path, "A Stack or explicit Grid layout is required.");
                    break;
            }
        }

        private void Tracks(ImmutableArray<AxisSize> tracks, string path) {
            if (!Array(tracks, path)) return;
            if (tracks.Length == 0) Error(path, "A Grid axis must declare at least one track.");
            for (var i = 0; i < tracks.Length; i++) Axis(tracks[i], $"{path}[{i}]");
        }

        private void Child(ChildLayout? child, ContainerLayoutSpec? parent, string path, HashSet<(int, int)> cells) {
            if (child is null) {
                Error(path, "A child layout cannot be null.");
                return;
            }
            if (child.AlignSelf is { } alignSelf) EnumValue(alignSelf, path + ".alignSelf");
            if (child.HorizontalAlign is { } horizontal) EnumValue(horizontal, path + ".horizontalAlign");
            if (child.VerticalAlign is { } vertical) EnumValue(vertical, path + ".verticalAlign");
            if (parent is StackLayout) {
                if (child.Row is not null || child.Column is not null || child.HorizontalAlign is not null || child.VerticalAlign is not null) {
                    Error(path, "Stack children cannot carry Grid cell parameters.");
                }
            } else if (parent is GridLayout grid) {
                if (child.AlignSelf is not null) Error(path + ".alignSelf", "Grid children use horizontalAlign and verticalAlign.");
                if (child.Row is not { } row || row < 0 || grid.Rows.IsDefault || row >= grid.Rows.Length) {
                    Error(path + ".row", "A Grid child must specify an existing row.");
                }
                if (child.Column is not { } column || column < 0 || grid.Columns.IsDefault || column >= grid.Columns.Length) {
                    Error(path + ".column", "A Grid child must specify an existing column.");
                }
                if (child.Row is { } r && child.Column is { } c && !cells.Add((r, c))) {
                    Error(path, "A Grid cell cannot contain more than one child.");
                }
            }
        }

        private void Axis(AxisSize? axis, string path, bool photoOnly = false, bool allowFill = true) {
            if (axis is null) {
                Error(path, "An axis size is required.");
                return;
            }
            Length(axis.Min, path + ".min", photoOnly: photoOnly);
            if (axis.Max is not null) Length(axis.Max, path + ".max", photoOnly: photoOnly);
            if (Compare(axis.Min, axis.Max) is > 0) Error(path, "The minimum exceeds the maximum.");
            switch (axis) {
                case FixedAxisSize fixedAxis:
                    Length(fixedAxis.Value, path + ".value", photoOnly: photoOnly);
                    if (Compare(fixedAxis.Value, axis.Min) is < 0 || Compare(fixedAxis.Value, axis.Max) is > 0) {
                        Error(path + ".value", "A fixed value must lie within its declared bounds.");
                    }
                    break;
                case ContentAxisSize:
                    break;
                case FillAxisSize fill:
                    Positive(fill.Weight, path + ".weight");
                    if (!allowFill) Error(path, "A structural thickness does not support fill.");
                    break;
                default:
                    Error(path, "The axis size mode is unsupported.");
                    break;
            }
        }

        private static int? Compare(DesignLength? left, DesignLength? right) => (left, right) switch {
            (AbsoluteLength a, AbsoluteLength b) => a.Value.CompareTo(b.Value),
            (RelativeLength a, RelativeLength b) when a.Reference == b.Reference => a.Ratio.CompareTo(b.Ratio),
            _ => null,
        };

        private void Length(DesignLength? length, string path, bool signed = false, bool photoOnly = false) {
            switch (length) {
                case AbsoluteLength absolute:
                    if (!double.IsFinite(absolute.Value) || (!signed && absolute.Value < 0)) {
                        Error(path, signed ? "A finite offset is required." : "A finite nonnegative length is required.");
                    }
                    break;
                case RelativeLength relative:
                    if (!double.IsFinite(relative.Ratio) || (!signed && relative.Ratio < 0)) {
                        Error(path + ".ratio", signed ? "A finite offset ratio is required." : "A finite nonnegative ratio is required.");
                    }
                    EnumValue(relative.Reference, path + ".reference");
                    if (photoOnly && relative.Reference is LengthReference.ParentWidth or LengthReference.ParentHeight) {
                        Error(path + ".reference", "Structural thicknesses may reference only photo dimensions.");
                    }
                    break;
                default:
                    Error(path, "A du length or explicit relative length is required.");
                    break;
            }
        }

        private void Size(NodeSize? size, string path) {
            if (size is null) { Error(path, "A node size is required."); return; }
            Axis(size.Width, path + ".width");
            Axis(size.Height, path + ".height");
        }

        private void GraphicSize(NodeSize? size, string path) {
            if (size is null || (size.Width is ContentAxisSize && size.Height is ContentAxisSize)) {
                Error(path, "A graphic must have at least one axis determined by the design, rather than both resource pixel dimensions.");
            }
        }

        private void Insets(Insets? insets, string path) {
            if (insets is null) { Error(path, "Insets cannot be null."); return; }
            Nonnegative(insets.Top, path + ".top");
            Nonnegative(insets.Right, path + ".right");
            Nonnegative(insets.Bottom, path + ".bottom");
            Nonnegative(insets.Left, path + ".left");
        }

        private void Offset(DesignOffset? offset, string path) {
            if (offset is null) { Error(path, "An offset cannot be null."); return; }
            Length(offset.X, path + ".x", signed: true);
            Length(offset.Y, path + ".y", signed: true);
        }

        private void OverlayReference(OverlayReference? reference, string path, bool requireExisting) {
            switch (reference) {
                case PhotoOverlayReference or CanvasOverlayReference:
                    break;
                case FramePlacementOverlayReference frame:
                    if (!requireExisting) Id(frame.PlacementId, path + ".placementId");
                    else if (frame.PlacementId is null || !_placements.TryGetValue(frame.PlacementId, out var target) || target is not FramePlacement) {
                        Error(path + ".placementId", "An Overlay may reference only an existing structural placement.");
                    }
                    break;
                default:
                    if (!requireExisting) Error(path, "A photo, canvas, or structural placement reference is required.");
                    break;
            }
        }

        private void StyleReference(string? styleId, string path) {
            if (styleId is not null && Id(styleId, path) && !_styles.Contains(styleId)) {
                Error(path, "The referenced shared text style does not exist.");
            }
        }

        private void Style(TextStyle? style, string path, bool complete = false, bool allowShared = false) {
            if (style is null) { Error(path, "A text style is required."); return; }
            if (!allowShared && style.GetType() != typeof(TextStyle)) {
                Error(path, "A shared style identity belongs in textStyles, not an inline style.");
            }
            if (style.Font is { } font) {
                Declaration(font.FamilyId, path + ".font.familyId", complete, ResourceId);
                Declaration(font.Weight, path + ".font.weight", complete, (value, p) => {
                    if (value is < 1 or > 1000) Error(p, "Font weight must be an integer from 1 to 1000.");
                });
                Declaration(font.Slant, path + ".font.slant", complete, EnumValue);
                Declaration(font.FallbackFamilyIds, path + ".font.fallbackFamilyIds", complete, ResourceIds);
            } else if (complete) {
                Error(path + ".font", "The root style must explicitly declare its complete font request.");
            }
            Declaration(style.FontSize, path + ".fontSize", complete, FontSize);
            Declaration(style.LineHeight, path + ".lineHeight", complete, LineHeight);
            Declaration(style.Foreground, path + ".foreground", complete, Foreground);
            // Older v8 root styles omit alignment and retain their left-aligned geometry.
            if (style.Alignment is not null) Declaration(style.Alignment, path + ".alignment", complete, EnumValue);
        }

        private void Declaration<T>(StyleValue<T>? value, string path, bool complete, Action<T, string> validate) {
            if (value is null) {
                if (complete) Error(path, "The root style must explicitly declare every style property.");
                return;
            }
            if (value.Inherit) {
                if (complete) Error(path, "The root style cannot inherit from application preferences.");
                if (!EqualityComparer<T>.Default.Equals(value.Value!, default!)) {
                    Error(path, "An inherit declaration cannot also carry an explicit value.");
                }
            } else if (value.Value is null) {
                Error(path, "An explicit style declaration must carry a value.");
            } else {
                validate(value.Value, path);
            }
        }

        private void FontSize(DesignFontSize? size, string path) {
            if (size is null) { Error(path, "A font size is required."); return; }
            Positive(size.Value, path + ".value");
            EnumValue(size.Unit, path + ".unit");
        }

        private void LineHeight(LineHeight? height, string path) {
            if (height is null) { Error(path, "A line height is required."); return; }
            if (height.Multiplier is { } multiplier) Positive(multiplier, path);
        }

        private void Background(BackgroundSpec? background, string path) {
            switch (background) {
                case SolidBackground solid: Color(solid.Color, path + ".color"); break;
                case BlurredPhotoBackground blurred:
                    if (!double.IsFinite(blurred.Blur) || blurred.Blur < 0 || blurred.Blur > 100) {
                        Error(path + ".blur", "Blur must be finite and between 0 and 100.");
                    }
                    break;
                default: Error(path, "A supported background declaration is required."); break;
            }
        }

        private void Foreground(ForegroundSpec? foreground, string path) {
            switch (foreground) {
                case SolidForeground solid: Color(solid.Color, path + ".color"); break;
                case AutoContrastForeground contrast: EnumValue(contrast.Reference, path + ".reference"); break;
                default: Error(path, "A supported foreground intention is required."); break;
            }
        }

        private void Border(ContainerBorder? border, string path) {
            if (border is null) { Error(path, "An internal border is required."); return; }
            Nonnegative(border.Width, path + ".width");
            Color(border.Color, path + ".color");
        }

        private void Tint(GraphicTint? tint, string path) {
            switch (tint) {
                case NoGraphicTint or ForegroundGraphicTint: break;
                case SolidGraphicTint solid: Color(solid.Color, path + ".color"); break;
                default: Error(path, "A supported graphic tint is required."); break;
            }
        }

        private void LogoSource(LogoSourceSpec? source, string path) {
            switch (source) {
                case AutoLogoSource or NoLogoSource: break;
                case RegisteredLogoSource registered: ResourceId(registered.AssetId, path + ".assetId"); break;
                default: Error(path, "A supported atomic Logo source is required."); break;
            }
        }

        private void Separator(SeparatorSpec? separator, string path) {
            switch (separator) {
                case LineSeparator line:
                    Nonnegative(line.Width, path + ".width");
                    Length(line.Length, path + ".length");
                    Foreground(line.Foreground, path + ".foreground");
                    break;
                case GlyphSeparator glyph:
                    Text(glyph.Text, path + ".text");
                    if (string.IsNullOrWhiteSpace(glyph.Text)) Error(path + ".text", "A glyph separator needs nonblank text.");
                    break;
                default: Error(path, "A line or glyph separator is required."); break;
            }
        }

        private void Visibility(VisibilityCondition? visibility, string path) {
            switch (visibility) {
                case AlwaysVisible: break;
                case MetadataPresentVisibility present: MetadataField(present.Field, path + ".field"); break;
                default: Error(path, "Only always and metadataPresent visibility are supported."); break;
            }
        }

        private void Formatting(FormattingPolicy? formatting, string path) {
            if (formatting is null) { Error(path, "An explicit formatting policy is required."); return; }
            Locale(formatting.Locale, path + ".locale");
            Missing(formatting.OnMissing, path + ".onMissing");
        }

        private void Missing(MissingValuePolicy? policy, string path) {
            switch (policy) {
                case HideSegmentPolicy or HideNodePolicy: break;
                case FallbackTextPolicy fallback: Text(fallback.Text, path + ".text"); break;
                default: Error(path, "A supported missing-value policy is required."); break;
            }
        }

        private void Content(DesignTextContent? content, string path) {
            if (content is null) { Error(path, "Typed text content is required."); return; }
            Text(content.Separator, path + ".separator");
            if (!Array(content.Segments, path + ".segments")) return;
            for (var i = 0; i < content.Segments.Length; i++) {
                var segmentPath = $"{path}.segments[{i}]";
                switch (content.Segments[i]) {
                    case LiteralSegment literal:
                        Text(literal.Value, segmentPath + ".value");
                        break;
                    case MetadataBinding binding:
                        MetadataField(binding.Field, segmentPath + ".field");
                        Text(binding.Prefix, segmentPath + ".prefix");
                        Text(binding.Suffix, segmentPath + ".suffix");
                        if (binding.OnMissing is not null) Missing(binding.OnMissing, segmentPath + ".onMissing");
                        if (binding.Formatter is not null) Formatter(binding.Formatter, binding.Field, segmentPath + ".formatter");
                        break;
                    default: Error(segmentPath, "Only Literal and MetadataBinding segments are supported."); break;
                }
            }
        }

        private static bool NumericField(string? field) => field is MetadataFieldNames.ExposureFocalLength
            or MetadataFieldNames.ExposureFocalLength35mm or MetadataFieldNames.ExposureAperture
            or MetadataFieldNames.ExposureShutterSpeed or MetadataFieldNames.ExposureIso
            or MetadataFieldNames.ExposureCompensation or MetadataFieldNames.ExposureMode
            or MetadataFieldNames.ExposureProgram or MetadataFieldNames.ExposureMeteringMode
            or MetadataFieldNames.ExposureFlash or MetadataFieldNames.ColorWhiteBalance
            or MetadataFieldNames.ColorColorSpace or MetadataFieldNames.GpsLatitude
            or MetadataFieldNames.GpsLongitude or MetadataFieldNames.GpsAltitude
            or MetadataFieldNames.GpsDirection or MetadataFieldNames.ImageOrientation;

        private void Formatter(MetadataFormatter formatter, string? field, string path) {
            switch (formatter) {
                case TextFormatter:
                    if (NumericField(field) || field == MetadataFieldNames.CaptureDateTimeOriginal) {
                        Error(path, "The text formatter requires a textual metadata field.");
                    }
                    break;
                case NumberFormatter number:
                    if (!NumericField(field)) Error(path, "The number formatter requires a numeric metadata field.");
                    Text(number.Format, path + ".format");
                    if (!SafeNumberFormat(number.Format)) Error(path + ".format", "Use a numeric format of at most 64 characters and standard precision at most 99.");
                    else {
                        try { _ = 1.5.ToString(number.Format, CultureInfo.InvariantCulture); }
                        catch (FormatException) { Error(path + ".format", "The numeric format is invalid."); }
                    }
                    if (!ValidUnit(field, number.Unit)) {
                        Error(path + ".unit", "The unit is not supported for this metadata field.");
                    }
                    break;
                case DateTimeFormatter dateTime:
                    if (field != MetadataFieldNames.CaptureDateTimeOriginal) Error(path, "The dateTime formatter requires capture.dateTimeOriginal.");
                    Text(dateTime.Format, path + ".format");
                    if (string.IsNullOrEmpty(dateTime.Format) || dateTime.Format.Length > 128) Error(path + ".format", "A date-time format of at most 128 characters is required.");
                    else {
                        try { _ = new DateTime(2000, 1, 1).ToString(dateTime.Format, CultureInfo.InvariantCulture); }
                        catch (FormatException) { Error(path + ".format", "The date-time format is invalid."); }
                    }
                    break;
                case ShutterSpeedFormatter shutter:
                    if (field != MetadataFieldNames.ExposureShutterSpeed) Error(path, "The shutterSpeed formatter requires exposure.shutterSpeed.");
                    if (shutter.Precision is < 0 or > 15) Error(path + ".precision", "Shutter-speed precision must be between 0 and 15.");
                    break;
                default: Error(path, "The formatter type is unsupported."); break;
            }
        }

        private static bool SafeNumberFormat(string? format) {
            if (string.IsNullOrEmpty(format) || format.Length > 64) return false;
            if (char.IsAsciiLetter(format[0]) && format.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0
                && format.Length > 1) {
                return int.TryParse(format.AsSpan(1), out var precision) && precision <= 99;
            }
            return true;
        }

        private static bool ValidUnit(string? field, string? unit) => (field, unit) switch {
            (_, "none") => true,
            (MetadataFieldNames.ExposureFocalLength or MetadataFieldNames.ExposureFocalLength35mm, "mm") => true,
            (MetadataFieldNames.ExposureShutterSpeed, "s") => true,
            (MetadataFieldNames.ExposureCompensation, "ev") => true,
            (MetadataFieldNames.GpsAltitude, "m") => true,
            (MetadataFieldNames.GpsLatitude or MetadataFieldNames.GpsLongitude or MetadataFieldNames.GpsDirection, "degree") => true,
            _ => false,
        };
    }
}
