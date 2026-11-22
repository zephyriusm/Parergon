using System.Collections.Immutable;
using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates.Gallery;

public sealed partial class GalleryInstanceService
{
    private static GalleryFieldOverride Capture(GalleryFieldOverride edit)
    {
        var element = Element(edit.Value, edit.Property);
        return edit with { Value = Decode(edit.Property, element) };
    }

    private static JsonElement Element(GalleryOverrideValue value, string property)
    {
        if (value is GalleryInheritValue)
        {
            if (!IsStyle(property))
            {
                throw new InvalidOperationException("Only text style properties support inherit.");
            }

            return JsonSerializer.SerializeToElement(new { mode = "inherit" });
        }

        return property switch
        {
            "text.content" => Json<DesignTextContent>(value),
            "text.font.familyId" or "formatting.locale" => Json<string>(value),
            "text.font.weight" => Json<int>(value),
            "text.font.slant" => Json<FontSlant>(value),
            "text.font.fallbackFamilyIds" => Json<ImmutableArray<string>>(value),
            "text.fontSize" => Json<DesignFontSize>(value),
            "text.lineHeight" => Json<LineHeight>(value),
            "text.foreground" => Json<ForegroundSpec>(value),
            "text.align" => Json<TextAlignment>(value),
            "node.enabled" or "formatting.cameraModelSymbols" => Json<bool>(value),
            "node.size.width" or "node.size.height" or "placement.width" or "placement.height" or "placement.thickness"
                => Json<AxisSize>(value),
            "graphic.source" => Json<LogoSourceSpec>(value),
            "graphic.tint" => Json<GraphicTint>(value),
            "graphic.opacity" or "container.radius" or "stack.gap" => Json<double>(value),
            "container.padding" or "placement.inset" => Json<Insets>(value),
            "container.background" => Json<BackgroundSpec>(value),
            "container.border" => Json<ContainerBorder>(value),
            "stack.separator" => Json<SeparatorSpec>(value),
            "stack.direction" => Json<StackDirection>(value),
            "stack.crossAlign" => Json<CrossAlignment>(value),
            "placement.anchor" => Json<OverlayAnchor>(value),
            "placement.offset" => Json<DesignOffset>(value),
            "placement.reference" => Json<OverlayReference>(value),
            "placement.clip" => Json<OverlayClip>(value),
            "placement.emptyBehavior" => Json<EmptyBehavior>(value),
            "formatting.onMissing" => Json<MissingValuePolicy>(value),
            _ => throw new InvalidOperationException("The property is not in the fixed Gallery field catalog."),
        };
    }

    private static GalleryOverrideValue Decode(string property, JsonElement value)
    {
        if (IsStyle(property) && value.ValueKind == JsonValueKind.Object && value.TryGetProperty("mode", out var mode)
            && mode.GetString() == "inherit")
        {
            return new GalleryInheritValue();
        }

        return property switch
        {
            "text.content" => Read<DesignTextContent>(value),
            "text.font.familyId" or "formatting.locale" => Read<string>(value),
            "text.font.weight" => Read<int>(value),
            "text.font.slant" => Read<FontSlant>(value),
            "text.font.fallbackFamilyIds" => Read<ImmutableArray<string>>(value),
            "text.fontSize" => Read<DesignFontSize>(value),
            "text.lineHeight" => Read<LineHeight>(value),
            "text.foreground" => Read<ForegroundSpec>(value),
            "text.align" => Read<TextAlignment>(value),
            "node.enabled" or "formatting.cameraModelSymbols" => Read<bool>(value),
            "node.size.width" or "node.size.height" or "placement.width" or "placement.height" or "placement.thickness"
                => Read<AxisSize>(value),
            "graphic.source" => Read<LogoSourceSpec>(value),
            "graphic.tint" => Read<GraphicTint>(value),
            "graphic.opacity" or "container.radius" or "stack.gap" => Read<double>(value),
            "container.padding" or "placement.inset" => Read<Insets>(value),
            "container.background" => Read<BackgroundSpec>(value),
            "container.border" => Read<ContainerBorder>(value),
            "stack.separator" => Read<SeparatorSpec>(value),
            "stack.direction" => Read<StackDirection>(value),
            "stack.crossAlign" => Read<CrossAlignment>(value),
            "placement.anchor" => Read<OverlayAnchor>(value),
            "placement.offset" => Read<DesignOffset>(value),
            "placement.reference" => Read<OverlayReference>(value),
            "placement.clip" => Read<OverlayClip>(value),
            "placement.emptyBehavior" => Read<EmptyBehavior>(value),
            "formatting.onMissing" => Read<MissingValuePolicy>(value),
            _ => throw new InvalidOperationException("The property is not in the fixed Gallery field catalog."),
        };
    }

    private static JsonElement Json<T>(GalleryOverrideValue value) =>
        JsonSerializer.SerializeToElement(Typed<T>(value), TemplateDocumentSerializer.Options);

    private static GalleryValue<T> Read<T>(JsonElement value)
    {
        var typed = value.Deserialize<T>(TemplateDocumentSerializer.Options);
        return typed is null
            ? throw new InvalidOperationException("A complete non-null typed field value is required.")
            : new(typed);
    }

    private static T Typed<T>(GalleryOverrideValue value) => value is GalleryValue<T> typed
        ? typed.Value
        : throw new InvalidOperationException($"This field requires a complete {typeof(T).Name} value.");

    private static bool IsStyle(string property) => property is "text.font.familyId" or "text.font.weight"
        or "text.font.slant" or "text.font.fallbackFamilyIds" or "text.fontSize" or "text.lineHeight"
        or "text.foreground" or "text.align";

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
            "text.font.fallbackFamilyIds" => source with
            {
                Font = font with { FallbackFamilyIds = Styled<ImmutableArray<string>>(value) }
            },
            "text.fontSize" => source with { FontSize = Styled<DesignFontSize>(value) },
            "text.lineHeight" => source with { LineHeight = Styled<LineHeight>(value) },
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
        "text.font.fallbackFamilyIds" => FromStyle(style?.Font?.FallbackFamilyIds),
        "text.fontSize" => FromStyle(style?.FontSize),
        "text.lineHeight" => FromStyle(style?.LineHeight),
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
                "formatting.locale" => new GalleryValue<string>(definition.Formatting.Locale),
                "formatting.cameraModelSymbols" => new GalleryValue<bool>(definition.Formatting.CameraModelSymbols),
                "formatting.onMissing" => new GalleryValue<MissingValuePolicy>(definition.Formatting.OnMissing),
                _ => throw new InvalidOperationException("Unsupported template field."),
            };
        }

        if (target is InfoBarCapabilityTarget barTarget)
        {
            var bar = definition.FindBar(barTarget.InfoBarId) ??
                      throw new InvalidOperationException("The target InfoBar does not exist.");
            if (IsStyle(property))
            {
                return Style(bar.TextStyle, property);
            }

            return property switch
            {
                "placement.thickness" => new GalleryValue<AxisSize>(((FrameInfoBar)bar).Thickness),
                "placement.width" => new GalleryValue<AxisSize>(((OverlayInfoBar)bar).Width),
                "placement.height" => new GalleryValue<AxisSize>(((OverlayInfoBar)bar).Height),
                "placement.anchor" => new GalleryValue<OverlayAnchor>(((OverlayInfoBar)bar).Anchor),
                "placement.offset" => new GalleryValue<DesignOffset>(((OverlayInfoBar)bar).Offset),
                "placement.reference" => new GalleryValue<OverlayReference>(((OverlayInfoBar)bar).Reference),
                "placement.clip" => new GalleryValue<OverlayClip>(((OverlayInfoBar)bar).Clip),
                "placement.inset" => new GalleryValue<Insets>(bar.Inset),
                "placement.emptyBehavior" => new GalleryValue<EmptyBehavior>(bar.EmptyBehavior),
                _ => throw new InvalidOperationException("Unsupported InfoBar field."),
            };
        }

        var nodeTarget = (NodeCapabilityTarget)target;
        var node = definition.InfoBars.SelectMany(bar => Flatten(bar.Root))
            .Single(node => node.NodeId == nodeTarget.NodeId);
        if (IsStyle(property))
        {
            return Style(node.TextStyle, property);
        }

        return property switch
        {
            "text.content" => new GalleryValue<DesignTextContent>(((TextNode)node).Content),
            "node.enabled" => new GalleryValue<bool>(node.Enabled),
            "node.size.width" => new GalleryValue<AxisSize>((node.Size ?? new()).Width),
            "node.size.height" => new GalleryValue<AxisSize>((node.Size ?? new()).Height),
            "graphic.source" => new GalleryValue<LogoSourceSpec>(((LogoNode)node).Source),
            "graphic.tint" => new GalleryValue<GraphicTint>(((LogoNode)node).Tint),
            "graphic.opacity" => new GalleryValue<double>(((LogoNode)node).Opacity),
            "container.padding" => new GalleryValue<Insets>(((ContainerNode)node).Padding),
            "container.background" => ((ContainerNode)node).Background is { } background
                ? new GalleryValue<BackgroundSpec>(background)
                : new GalleryMissingValue(),
            "container.border" => ((ContainerNode)node).Border is { } border
                ? new GalleryValue<ContainerBorder>(border)
                : new GalleryMissingValue(),
            "container.radius" => new GalleryValue<double>(((ContainerNode)node).Radius),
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
}
