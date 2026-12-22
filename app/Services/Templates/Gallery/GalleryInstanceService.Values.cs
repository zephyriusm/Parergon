using System.Collections.Immutable;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;

namespace Parergon.App.Services.Templates.Gallery;

public sealed partial class GalleryInstanceService
{
    /// <summary>
    /// Exact set of capability properties handled by GalleryInstanceService (guarded against TemplateCapabilityCatalog).
    /// </summary>
    internal static readonly ImmutableArray<string> SupportedProperties =
    [
        "canvas.photoCornerRadius", "canvas.photoShadow",
        "frame.borderThickness",
        "frame.topBarThickness", "frame.rightBarThickness", "frame.bottomBarThickness", "frame.leftBarThickness",
        "text.content", "text.fontSize", "text.align",
        "text.font.familyId", "text.font.weight", "text.font.slant", "text.foreground",
        "graphic.source",
        "stack.direction", "stack.crossAlign", "stack.gap", "stack.separator",
        "placement.anchor",
    ];

    private static GalleryFieldOverride Capture(GalleryFieldOverride edit)
    {
        var validated = ValidateTypedValue(edit.Property, edit.Value);
        return ReferenceEquals(validated, edit.Value) ? edit : edit with { Value = validated };
    }

    private static GalleryOverrideValue ValidateTypedValue(string property, GalleryOverrideValue value)
    {
        if (value is GalleryInheritValue)
        {
            if (!IsStyle(property))
            {
                throw new InvalidOperationException("Only text style properties support inherit.");
            }

            return value;
        }

        return property switch
        {
            "canvas.photoCornerRadius" or "canvas.photoShadow" or "frame.borderThickness"
                or "frame.topBarThickness" or "frame.rightBarThickness"
                or "frame.bottomBarThickness" or "frame.leftBarThickness" => RequireFiniteDouble(value),
            "text.content" => ValidateTextContent(value),
            "text.font.familyId" => RequireNonNull<string>(value),
            "text.font.weight" => RequireValue<int>(value),
            "text.font.slant" => RequireValue<FontSlant>(value),
            "text.fontSize" => RequireNonNull<DesignFontSize>(value),
            "text.foreground" => RequireNonNull<ForegroundSpec>(value),
            "text.align" => RequireValue<TextAlignment>(value),
            "graphic.source" => RequireNonNull<LogoSourceSpec>(value),
            "stack.gap" => RequireValue<double>(value),
            "stack.separator" => RequireNonNull<SeparatorSpec>(value),
            "stack.direction" => RequireValue<StackDirection>(value),
            "stack.crossAlign" => RequireValue<CrossAlignment>(value),
            "placement.anchor" => RequireValue<OverlayAnchor>(value),
            _ => throw new InvalidOperationException("The property is not in the fixed Gallery field catalog."),
        };
    }

    private static GalleryValue<DesignTextContent> ValidateTextContent(GalleryOverrideValue value)
    {
        var typed = RequireNonNull<DesignTextContent>(value);
        if (typed.Value.Segments.IsDefault)
        {
            throw new InvalidOperationException("A complete DesignTextContent with initialized Segments is required.");
        }

        return typed;
    }

    private static GalleryValue<T> RequireNonNull<T>(GalleryOverrideValue value) where T : class
    {
        if (value is not GalleryValue<T> typed)
        {
            throw new InvalidOperationException($"This field requires a complete {typeof(T).Name} value.");
        }

        if (typed.Value is null)
        {
            throw new InvalidOperationException("A complete non-null typed field value is required.");
        }

        return typed;
    }

    private static GalleryValue<double> RequireFiniteDouble(GalleryOverrideValue value)
    {
        var typed = RequireValue<double>(value);
        if (!double.IsFinite(typed.Value))
        {
            throw new InvalidOperationException("A finite numeric field value is required.");
        }

        return typed;
    }

    private static GalleryValue<T> RequireValue<T>(GalleryOverrideValue value) where T : struct
    {
        if (value is not GalleryValue<T> typed)
        {
            throw new InvalidOperationException($"This field requires a complete {typeof(T).Name} value.");
        }

        return typed;
    }

    private static bool SameValue(string property, GalleryOverrideValue left, GalleryOverrideValue right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left.GetType() != right.GetType())
        {
            return false;
        }

        if (left is GalleryInheritValue or GalleryMissingValue)
        {
            return true;
        }

        // DesignTextContent 内含 ImmutableArray<DesignTextSegment>，record 默认 Equals 仅比数组引用，须逐元素比对。
        if (property == "text.content"
            && left is GalleryValue<DesignTextContent> leftText
            && right is GalleryValue<DesignTextContent> rightText)
        {
            return string.Equals(leftText.Value.Separator, rightText.Value.Separator, StringComparison.Ordinal)
                   && leftText.Value.Segments.SequenceEqual(rightText.Value.Segments);
        }

        return Equals(left, right);
    }

    private static T Typed<T>(GalleryOverrideValue value) => value is GalleryValue<T> typed
        ? typed.Value
        : throw new InvalidOperationException($"This field requires a complete {typeof(T).Name} value.");

    private static bool IsStyle(string property) => property is "text.font.familyId" or "text.font.weight"
        or "text.font.slant" or "text.fontSize" or "text.foreground" or "text.align";

    private static StyleValue<T> Styled<T>(GalleryOverrideValue value) => value is GalleryInheritValue
        ? StyleValue<T>.Inherited()
        : StyleValue<T>.Explicit(Typed<T>(value));

    private static TextStyle WriteStyle(TextStyle? source, string property, GalleryOverrideValue value)
    {
        source ??= new TextStyle();
        var font = source.Font ?? new FontRequest();
        return property switch
        {
            "text.font.familyId" => source with { Font = font with { FamilyId = Styled<string>(value) } },
            "text.font.weight" => source with { Font = font with { Weight = Styled<int>(value) } },
            "text.font.slant" => source with { Font = font with { Slant = Styled<FontSlant>(value) } },
            "text.fontSize" => source with { FontSize = Styled<DesignFontSize>(value) },
            "text.foreground" => source with { Foreground = Styled<ForegroundSpec>(value) },
            "text.align" => source with { Alignment = Styled<TextAlignment>(value) },
            _ => throw new InvalidOperationException("The field is not a text style property."),
        };
    }

    private static GalleryOverrideValue Style(TextStyle? style, string property) => property switch
    {
        "text.font.familyId" => FromStyle(style?.Font?.FamilyId),
        "text.font.weight" => FromStyle(style?.Font?.Weight),
        "text.font.slant" => FromStyle(style?.Font?.Slant),
        "text.fontSize" => FromStyle(style?.FontSize),
        "text.foreground" => FromStyle(style?.Foreground),
        "text.align" => FromStyle(style?.Alignment),
        _ => throw new InvalidOperationException("The field is not a text style property."),
    };

    private static GalleryOverrideValue FromStyle<T>(StyleValue<T>? value) => value is null ? new GalleryMissingValue()
        : value.Inherit ? new GalleryInheritValue() : new GalleryValue<T>(value.Value!);

    private static GalleryOverrideValue Declared(TemplateDefinition definition, CapabilityTarget target,
        string property)
    {
        if (target is TemplateCapabilityTarget)
        {
            return property switch
            {
                "canvas.photoCornerRadius" => new GalleryValue<double>(definition.Canvas.PhotoCornerRadius),
                "canvas.photoShadow" => new GalleryValue<double>(definition.Canvas.EffectivePhotoShadow),
                "frame.borderThickness" => new GalleryValue<double>(
                    TemplateCapabilityCatalog.GetPrimaryBorderThickness(definition)),
                "frame.topBarThickness" => DeclaredBarThickness(definition.Frame.Top),
                "frame.rightBarThickness" => DeclaredBarThickness(definition.Frame.Right),
                "frame.bottomBarThickness" => DeclaredBarThickness(definition.Frame.Bottom),
                "frame.leftBarThickness" => DeclaredBarThickness(definition.Frame.Left),
                _ => throw new InvalidOperationException("Unsupported template field."),
            };
        }

        if (target is InfoBarCapabilityTarget barTarget)
        {
            var bar = definition.FindBar(barTarget.InfoBarId) ??
                      throw new InvalidOperationException("The target InfoBar does not exist.");

            return property switch
            {
                "placement.anchor" => new GalleryValue<OverlayAnchor>(((OverlayInfoBar)bar).Anchor),
                _ => throw new InvalidOperationException("Unsupported InfoBar field."),
            };
        }

        if (target is not NodeCapabilityTarget nodeTarget)
        {
            throw new InvalidOperationException("Unsupported capability target.");
        }

        var node = definition.InfoBars.SelectMany(bar => Flatten(bar.Root))
            .Single(node => node.NodeId == nodeTarget.NodeId);
        if (IsStyle(property))
        {
            return Style(node.TextStyle, property);
        }

        return property switch
        {
            "text.content" => new GalleryValue<DesignTextContent>(((TextNode)node).Content),
            "graphic.source" => new GalleryValue<LogoSourceSpec>(((LogoNode)node).Source),
            "stack.gap" => new GalleryValue<double>(((StackLayout)((ContainerNode)node).Layout).Gap),
            "stack.direction" =>
                new GalleryValue<StackDirection>(((StackLayout)((ContainerNode)node).Layout).Direction),
            "stack.crossAlign" => new GalleryValue<CrossAlignment>(((StackLayout)((ContainerNode)node).Layout)
                .CrossAlign),
            "stack.separator" => ((StackLayout)((ContainerNode)node).Layout).Separator is { } separator
                ? new GalleryValue<SeparatorSpec>(separator)
                : new GalleryMissingValue(),
            _ => throw new InvalidOperationException("Unsupported node field."),
        };
    }

    private static GalleryOverrideValue DeclaredBarThickness(FrameEdge edge) =>
        TemplateCapabilityCatalog.TryGetEditableBarThickness(edge, out var thickness, out _)
            ? new GalleryValue<double>(thickness)
            : throw new InvalidOperationException("The frame edge does not expose an editable bar thickness.");
}
