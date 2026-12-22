using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Parergon.App.Models.Templates.Documents;

/// <summary>Persisted design intent. It contains no resolved photo values or rendering resources.</summary>
public sealed record TemplateDefinition
{
    public required int FormatVersion
    {
        get;
        init;
    }

    public required DesignCanvas Canvas
    {
        get;
        init;
    }

    public required BackgroundSpec Background
    {
        get;
        init;
    }

    public required TextStyle RootTextStyle
    {
        get;
        init;
    }

    public required ImmutableArray<SharedTextStyle> TextStyles
    {
        get;
        init;
    }

    public required FormattingPolicy Formatting
    {
        get;
        init;
    }

    public required DesignFrame Frame
    {
        get;
        init;
    }

    /// <summary>InfoBars drawn over the photo or canvas, in paint order. Later entries paint on top.</summary>
    public required ImmutableArray<OverlayInfoBar> Overlays
    {
        get;
        init;
    }

    /// <summary>
    /// Every InfoBar: frame sides in top, right, bottom, left order, then overlays in paint order.
    /// It is a view over <see cref="Frame"/> and <see cref="Overlays"/> and is not persisted.
    /// Assigning it replaces the listed InfoBars where they already live, matched by ID; it cannot add,
    /// remove, move or change the kind of an InfoBar, which is done through the frame side or the overlay list.
    /// </summary>
    [JsonIgnore]
    public ImmutableArray<InfoBar> InfoBars
    {
        get
        {
            var bars = ImmutableArray.CreateBuilder<InfoBar>();
            if (Frame is not null)
            {
                foreach (var edge in new[] { Frame.Top, Frame.Right, Frame.Bottom, Frame.Left })
                {
                    if (edge is InfoBarFrameEdge { Bar: { } bar })
                    {
                        bars.Add(bar);
                    }
                }
            }

            if (!Overlays.IsDefault)
            {
                bars.AddRange(Overlays.Where(overlay => overlay is not null));
            }

            return bars.ToImmutable();
        }
        init
        {
            if (value.IsDefault)
            {
                throw new ArgumentException("InfoBars cannot be a default array.", nameof(value));
            }

            foreach (var replacement in value)
            {
                ArgumentNullException.ThrowIfNull(replacement);
                if (Frame is { } frame && Replace(frame, replacement) is { } replaced)
                {
                    Frame = replaced;
                    continue;
                }

                var index = Overlays.IsDefault
                    ? -1
                    : Overlays.ToList().FindIndex(overlay => overlay?.Id == replacement.Id);
                if (index < 0 || replacement is not OverlayInfoBar overlay)
                {
                    throw new ArgumentException(
                        $"InfoBar '{replacement.Id}' is not in this definition with the same kind.", nameof(value));
                }

                Overlays = Overlays.SetItem(index, overlay);
            }

            static DesignFrame? Replace(DesignFrame frame, InfoBar replacement)
            {
                if (replacement is not FrameInfoBar bar)
                {
                    return null;
                }

                InfoBarFrameEdge owned = new() { Bar = bar };
                if (frame.Top is InfoBarFrameEdge top && top.Bar?.Id == bar.Id)
                {
                    return frame with { Top = owned };
                }

                if (frame.Right is InfoBarFrameEdge right && right.Bar?.Id == bar.Id)
                {
                    return frame with { Right = owned };
                }

                if (frame.Bottom is InfoBarFrameEdge bottom && bottom.Bar?.Id == bar.Id)
                {
                    return frame with { Bottom = owned };
                }

                if (frame.Left is InfoBarFrameEdge left && left.Bar?.Id == bar.Id)
                {
                    return frame with { Left = owned };
                }

                return null;
            }
        }
    }
}

public sealed record DesignCanvas
{
    public double PhotoCornerRadius
    {
        get;
        init;
    }

    /// <summary>照片四向均匀柔和外阴影大小（du，非负；省略或 0 表示无阴影）。</summary>
    public double? PhotoShadow
    {
        get;
        init;
    }

    [JsonIgnore]
    public double EffectivePhotoShadow => PhotoShadow ?? 0d;

    public double? MinimumAspectRatio
    {
        get;
        init;
    }

    public WidthExpansionSide WidthExpansionSide
    {
        get;
        init;
    } = WidthExpansionSide.Left;
}

public enum WidthExpansionSide
{
    Left,
    Right
}

public enum FrameSide
{
    Top,
    Right,
    Bottom,
    Left
}

public enum PlacementSpan
{
    Photo,
    Canvas
}

public enum EmptyBehavior
{
    Collapse,
    Keep
}

public enum OverflowMode
{
    Clip,
    Visible
}

public enum FontSlant
{
    Normal,
    Italic
}

public enum TextAlignment
{
    Left,
    Center,
    Right
}

public enum LengthReference
{
    ParentWidth,
    ParentHeight,
    PhotoWidth,
    PhotoHeight
}

public enum StackDirection
{
    Horizontal,
    Vertical
}

public enum MainAlignment
{
    Start,
    Center,
    End,
    SpaceBetween
}

public enum CrossAlignment
{
    Start,
    Center,
    End,
    Stretch
}

public enum OverlayClip
{
    Canvas,
    Reference
}

public enum OverlayAnchor
{
    TopLeft,
    TopCenter,
    TopRight,
    CenterLeft,
    Center,
    CenterRight,
    BottomLeft,
    BottomCenter,
    BottomRight
}

public enum ContrastReference
{
    Photo,
    PlacementBackground
}

public abstract record DesignLength;

public sealed record AbsoluteLength(double Value) : DesignLength;

public sealed record RelativeLength(double Ratio, LengthReference Reference) : DesignLength;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "mode")]
[JsonDerivedType(typeof(FixedAxisSize), "fixed")]
[JsonDerivedType(typeof(ContentAxisSize), "content")]
[JsonDerivedType(typeof(FillAxisSize), "fill")]
public abstract record AxisSize
{
    public DesignLength Min
    {
        get;
        init;
    } = new AbsoluteLength(0);

    public DesignLength? Max
    {
        get;
        init;
    }
}

public sealed record FixedAxisSize : AxisSize
{
    public required DesignLength Value
    {
        get;
        init;
    }
}

public sealed record ContentAxisSize : AxisSize;

public sealed record FillAxisSize : AxisSize
{
    public double Weight
    {
        get;
        init;
    } = 1;
}

public sealed record NodeSize
{
    public AxisSize Width
    {
        get;
        init;
    } = new ContentAxisSize();

    public AxisSize Height
    {
        get;
        init;
    } = new ContentAxisSize();
}

public sealed record Insets
{
    public double Top
    {
        get;
        init;
    }

    public double Right
    {
        get;
        init;
    }

    public double Bottom
    {
        get;
        init;
    }

    public double Left
    {
        get;
        init;
    }
}

public sealed record DesignOffset
{
    public DesignLength X
    {
        get;
        init;
    } = new AbsoluteLength(0);

    public DesignLength Y
    {
        get;
        init;
    } = new AbsoluteLength(0);
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "mode")]
[JsonDerivedType(typeof(SolidBackground), "solid")]
[JsonDerivedType(typeof(BlurredPhotoBackground), "blurredPhoto")]
public abstract record BackgroundSpec;

public sealed record SolidBackground : BackgroundSpec
{
    public required string Color
    {
        get;
        init;
    }
}

public sealed record BlurredPhotoBackground : BackgroundSpec
{
    public double Blur
    {
        get;
        init;
    } = 50;
}

public sealed record DesignFrame
{
    public required FrameEdge Top
    {
        get;
        init;
    }

    public required FrameEdge Right
    {
        get;
        init;
    }

    public required FrameEdge Bottom
    {
        get;
        init;
    }

    public required FrameEdge Left
    {
        get;
        init;
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(NoFrameEdge), "none")]
[JsonDerivedType(typeof(BorderFrameEdge), "border")]
[JsonDerivedType(typeof(InfoBarFrameEdge), "infoBar")]
public abstract record FrameEdge;

public sealed record NoFrameEdge : FrameEdge;

public sealed record BorderFrameEdge : FrameEdge
{
    public required DesignLength Thickness
    {
        get;
        init;
    }
}

/// <summary>A frame side that owns its InfoBar: where it sits and what it contains are one object.</summary>
public sealed record InfoBarFrameEdge : FrameEdge
{
    public required FrameInfoBar Bar
    {
        get;
        init;
    }
}

/// <summary>
/// One InfoBar with its text defaults and content. Its background is always transparent and comes
/// from the canvas; it is owned by exactly one frame side or by the overlay list.
/// </summary>
public abstract record InfoBar
{
    public required string Id
    {
        get;
        init;
    }

    public Insets Inset
    {
        get;
        init;
    } = new();

    public EmptyBehavior EmptyBehavior
    {
        get;
        init;
    } = EmptyBehavior.Keep;

    public string? StyleId
    {
        get;
        init;
    }

    public TextStyle? TextStyle
    {
        get;
        init;
    }

    public required DesignNode Root
    {
        get;
        init;
    }
}

public sealed record FrameInfoBar : InfoBar
{
    public required AxisSize Thickness
    {
        get;
        init;
    }

    public PlacementSpan Span
    {
        get;
        init;
    } = PlacementSpan.Photo;
}

public sealed record OverlayInfoBar : InfoBar
{
    public AxisSize Width
    {
        get;
        init;
    } = new ContentAxisSize();

    public AxisSize Height
    {
        get;
        init;
    } = new ContentAxisSize();

    public required OverlayReference Reference
    {
        get;
        init;
    }

    public OverlayClip Clip
    {
        get;
        init;
    } = OverlayClip.Canvas;

    public OverlayAnchor Anchor
    {
        get;
        init;
    } = OverlayAnchor.TopLeft;

    public DesignOffset Offset
    {
        get;
        init;
    } = new();
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(PhotoOverlayReference), "photo")]
[JsonDerivedType(typeof(CanvasOverlayReference), "canvas")]
[JsonDerivedType(typeof(FrameSideOverlayReference), "frame")]
public abstract record OverlayReference;

public sealed record PhotoOverlayReference : OverlayReference;

public sealed record CanvasOverlayReference : OverlayReference;

/// <summary>Positions an overlay against the InfoBar on one frame side; each side holds at most one.</summary>
public sealed record FrameSideOverlayReference : OverlayReference
{
    public required FrameSide Side
    {
        get;
        init;
    }
}

public sealed record StyleValue<T>
{
    public bool Inherit
    {
        get;
        init;
    }

    public T? Value
    {
        get;
        init;
    }

    public static StyleValue<T> Explicit(T value) => new() { Value = value };
    public static StyleValue<T> Inherited() => new() { Inherit     = true };
}

public record TextStyle
{
    public FontRequest? Font
    {
        get;
        init;
    }

    public StyleValue<DesignFontSize>? FontSize
    {
        get;
        init;
    }

    public StyleValue<LineHeight>? LineHeight
    {
        get;
        init;
    }

    public StyleValue<ForegroundSpec>? Foreground
    {
        get;
        init;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StyleValue<TextAlignment>? Alignment
    {
        get;
        init;
    }
}

public sealed record SharedTextStyle : TextStyle
{
    public required string StyleId
    {
        get;
        init;
    }
}

public sealed record FontRequest
{
    public StyleValue<string>? FamilyId
    {
        get;
        init;
    }

    public StyleValue<int>? Weight
    {
        get;
        init;
    }

    public StyleValue<FontSlant>? Slant
    {
        get;
        init;
    }

    public StyleValue<ImmutableArray<string>>? FallbackFamilyIds
    {
        get;
        init;
    }
}

/// <summary>
/// Text size in du, where the photo's long edge is 1000 du. Points are a read-out Gallery computes
/// for the photo at hand and are never stored. Persisted as a bare number.
/// </summary>
public sealed record DesignFontSize
{
    public required double Value
    {
        get;
        init;
    }
}

public sealed record LineHeight
{
    public double? Multiplier
    {
        get;
        init;
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "mode")]
[JsonDerivedType(typeof(SolidForeground), "solid")]
[JsonDerivedType(typeof(AutoContrastForeground), "autoContrast")]
public abstract record ForegroundSpec;

public sealed record SolidForeground : ForegroundSpec
{
    public required string Color
    {
        get;
        init;
    }
}

public sealed record AutoContrastForeground : ForegroundSpec
{
    public required ContrastReference Reference
    {
        get;
        init;
    }
}

public sealed record FormattingPolicy
{
    public required string Locale
    {
        get;
        init;
    }

    public required bool CameraModelSymbols
    {
        get;
        init;
    }

    public required MissingValuePolicy OnMissing
    {
        get;
        init;
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "mode")]
[JsonDerivedType(typeof(HideSegmentPolicy), "hideSegment")]
[JsonDerivedType(typeof(HideNodePolicy), "hideNode")]
[JsonDerivedType(typeof(FallbackTextPolicy), "fallback")]
public abstract record MissingValuePolicy;

public sealed record HideSegmentPolicy : MissingValuePolicy;

public sealed record HideNodePolicy : MissingValuePolicy;

public sealed record FallbackTextPolicy : MissingValuePolicy
{
    public required string Text
    {
        get;
        init;
    }
}

public abstract record VisibilityCondition;

public sealed record AlwaysVisible : VisibilityCondition;

public sealed record MetadataPresentVisibility(string Field) : VisibilityCondition;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(ContainerNode), "container")]
[JsonDerivedType(typeof(TextNode), "text")]
[JsonDerivedType(typeof(LogoNode), "logo")]
public abstract record DesignNode
{
    public required string NodeId
    {
        get;
        init;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DisplayName
    {
        get;
        init;
    }

    public bool Enabled
    {
        get;
        init;
    } = true;

    public VisibilityCondition Visibility
    {
        get;
        init;
    } = new AlwaysVisible();

    public EmptyBehavior EmptyBehavior
    {
        get;
        init;
    } = EmptyBehavior.Collapse;

    /// <summary>Omitted means content/content for ordinary nodes; forbidden on InfoBar roots.</summary>
    public NodeSize? Size
    {
        get;
        init;
    }

    public string? StyleId
    {
        get;
        init;
    }

    public TextStyle? TextStyle
    {
        get;
        init;
    }
}

public sealed record ContainerNode : DesignNode
{
    public required ContainerLayoutSpec Layout
    {
        get;
        init;
    }

    /// <summary>Gallery edits the container and its children as one card with shared text style.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AsCard
    {
        get;
        init;
    }

    public Insets Padding
    {
        get;
        init;
    } = new();

    public BackgroundSpec? Background
    {
        get;
        init;
    }

    public ContainerBorder? Border
    {
        get;
        init;
    }

    public double Radius
    {
        get;
        init;
    }

    public OverflowMode Overflow
    {
        get;
        init;
    } = OverflowMode.Clip;

    public ImmutableArray<ChildSlot> Children
    {
        get;
        init;
    } = [];
}

public sealed record ContainerBorder
{
    public required double Width
    {
        get;
        init;
    }

    public required ForegroundSpec Foreground
    {
        get;
        init;
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(StackLayout), "stack")]
[JsonDerivedType(typeof(GridLayout), "grid")]
public abstract record ContainerLayoutSpec;

public sealed record StackLayout : ContainerLayoutSpec
{
    public required StackDirection Direction
    {
        get;
        init;
    }

    public double Gap
    {
        get;
        init;
    }

    public MainAlignment MainAlign
    {
        get;
        init;
    } = MainAlignment.Start;

    public CrossAlignment CrossAlign
    {
        get;
        init;
    } = CrossAlignment.Center;

    public SeparatorSpec? Separator
    {
        get;
        init;
    }
}

public sealed record GridLayout : ContainerLayoutSpec
{
    public required ImmutableArray<AxisSize> Rows
    {
        get;
        init;
    }

    public required ImmutableArray<AxisSize> Columns
    {
        get;
        init;
    }

    public double RowGap
    {
        get;
        init;
    }

    public double ColumnGap
    {
        get;
        init;
    }
}

public sealed record ChildSlot
{
    public required DesignNode Node
    {
        get;
        init;
    }

    public ChildLayout Layout
    {
        get;
        init;
    } = new();
}

public sealed record ChildLayout
{
    public int? Row
    {
        get;
        init;
    }

    public int? Column
    {
        get;
        init;
    }

    public CrossAlignment? AlignSelf
    {
        get;
        init;
    }

    public CrossAlignment? HorizontalAlign
    {
        get;
        init;
    }

    public CrossAlignment? VerticalAlign
    {
        get;
        init;
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(LineSeparator), "line")]
[JsonDerivedType(typeof(CrossSeparator), "cross")]
[JsonDerivedType(typeof(DotSeparator), "dot")]
[JsonDerivedType(typeof(GlyphSeparator), "glyph")]
public abstract record SeparatorSpec;

public sealed record LineSeparator : SeparatorSpec
{
    public required double Width
    {
        get;
        init;
    }

    public required DesignLength Length
    {
        get;
        init;
    }

    public required ForegroundSpec Foreground
    {
        get;
        init;
    }
}

public sealed record CrossSeparator : SeparatorSpec
{
    public double Scale
    {
        get;
        init;
    } = 0.32;

    public required ForegroundSpec Foreground
    {
        get;
        init;
    }
}

public sealed record DotSeparator : SeparatorSpec
{
    public double Scale
    {
        get;
        init;
    } = 0.12;

    public required ForegroundSpec Foreground
    {
        get;
        init;
    }
}

public sealed record GlyphSeparator : SeparatorSpec
{
    public required string Text
    {
        get;
        init;
    }
}

public sealed record TextNode : DesignNode
{
    public required DesignTextContent Content
    {
        get;
        init;
    }

    /// <summary>
    /// A short fixed caption drawn before the text, such as F, S or ISO. It belongs to the text: it uses the
    /// text's font family, weight and colour, scales with its size, and disappears with it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TextLabel? Label
    {
        get;
        init;
    }
}

public enum TextLabelBox
{
    None,
    Outline
}

public sealed record TextLabel
{
    /// <summary>Empty string derives an automatic short code from the text's photo field.</summary>
    public string Text
    {
        get;
        init;
    } = "";

    /// <summary>None draws the caption alone; Outline draws it inside a rounded frame.</summary>
    public TextLabelBox Box
    {
        get;
        init;
    } = TextLabelBox.None;
}

public sealed record DesignTextContent
{
    public required ImmutableArray<DesignTextSegment> Segments
    {
        get;
        init;
    }

    public string Separator
    {
        get;
        init;
    } = "";
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(LiteralSegment), "literal")]
[JsonDerivedType(typeof(MetadataBinding), "metadata")]
public abstract record DesignTextSegment;

public sealed record LiteralSegment : DesignTextSegment
{
    public required string Value
    {
        get;
        init;
    }
}

public sealed record MetadataBinding : DesignTextSegment
{
    public required string Field
    {
        get;
        init;
    }

    public MetadataFormatter? Formatter
    {
        get;
        init;
    }

    public string Prefix
    {
        get;
        init;
    } = "";

    public string Suffix
    {
        get;
        init;
    } = "";

    public MissingValuePolicy? OnMissing
    {
        get;
        init;
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextFormatter), "text")]
[JsonDerivedType(typeof(NumberFormatter), "number")]
[JsonDerivedType(typeof(DateTimeFormatter), "dateTime")]
[JsonDerivedType(typeof(ShutterSpeedFormatter), "shutterSpeed")]
[JsonDerivedType(typeof(GpsCoordinatesFormatter), "gpsCoordinates")]
public abstract record MetadataFormatter;

public sealed record TextFormatter : MetadataFormatter;

public sealed record NumberFormatter : MetadataFormatter
{
    public string Format
    {
        get;
        init;
    } = "G";

    /// <summary>Displays the field's native unit; this does not request numeric unit conversion.</summary>
    public string Unit
    {
        get;
        init;
    } = "none";
}

public sealed record DateTimeFormatter : MetadataFormatter
{
    public required string Format
    {
        get;
        init;
    }
}

public sealed record ShutterSpeedFormatter : MetadataFormatter
{
    public int Precision
    {
        get;
        init;
    } = 2;
}

/// <summary>Formats latitude and longitude together in decimal degrees with four fractional digits.</summary>
public sealed record GpsCoordinatesFormatter : MetadataFormatter;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "mode")]
[JsonDerivedType(typeof(NoGraphicTint), "none")]
[JsonDerivedType(typeof(SolidGraphicTint), "solid")]
[JsonDerivedType(typeof(ForegroundGraphicTint), "foreground")]
public abstract record GraphicTint;

public sealed record NoGraphicTint : GraphicTint;

public sealed record SolidGraphicTint : GraphicTint
{
    public required string Color
    {
        get;
        init;
    }
}

public sealed record ForegroundGraphicTint : GraphicTint;

public enum LogoPreference
{
    Symbol,
    Wordmark,
}

public enum AutoLogoFallback
{
    OtherKind,
    Text,
    Hide,
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "mode")]
[JsonDerivedType(typeof(AutoLogoSource), "auto")]
[JsonDerivedType(typeof(NoLogoSource), "none")]
[JsonDerivedType(typeof(RegisteredLogoSource), "registered")]
public abstract record LogoSourceSpec;

public sealed record AutoLogoSource : LogoSourceSpec
{
    public LogoPreference Prefer
    {
        get;
        init;
    } = LogoPreference.Symbol;

    public AutoLogoFallback Fallback
    {
        get;
        init;
    } = AutoLogoFallback.OtherKind;
}

public sealed record NoLogoSource : LogoSourceSpec;

public sealed record RegisteredLogoSource : LogoSourceSpec
{
    public required string AssetId
    {
        get;
        init;
    }
}

public sealed record LogoNode : DesignNode
{
    public required LogoSourceSpec Source
    {
        get;
        init;
    }

    public GraphicTint Tint
    {
        get;
        init;
    } = new NoGraphicTint();

    public double Opacity
    {
        get;
        init;
    } = 1;
}
