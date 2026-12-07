using System.Text.Json;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Documents.Compact;

/// <summary>
/// The template file table: every type that can appear in a template file, declared once.
/// A property that is not listed here cannot be read or written, and a test compares the table with the model.
/// </summary>
internal static class TemplateFileShapes
{
    private static JsonNode J(string json) => JsonNode.Parse(json)!;

    private static EnumShape E<T>() where T : struct, Enum =>
        new([.. Enum.GetNames<T>().Select(name => JsonNamingPolicy.CamelCase.ConvertName(name))]);

    private static readonly NumberShape Number = new();
    private static readonly NumberShape Whole  = new(integer: true);
    private static readonly BoolShape   Flag   = new();
    private static readonly StringShape Text   = new();
    private static readonly StringShape Id     = new("an identifier");
    private static readonly StringShape Color  = new("a colour written as \"#AARRGGBB\"", "^#[0-9A-Fa-f]{8}$");
    private static readonly InsetsShape Insets = new();

    private static readonly Shape Length = new ChoiceShape(
        (PKind.Number, Number),
        (PKind.Object, new ObjectShape("a relative length")
            .Add("ratio", Number, required: true)
            .Add("reference", new EnumShape("parent.width", "parent.height", "photo.width", "photo.height"),
                required: true)));

    private static readonly UnionShape AxisSize = new UnionShape("a size", "mode")
        .Add("fixed", new ObjectShape("a fixed size").WithPrimary("value")
            .Add("value", Length, required: true).Add("min", Length, fallback: 0).Add("max", Length), shorthand: true)
        .Add("content", new ObjectShape("a content size").Add("min", Length, fallback: 0).Add("max", Length))
        .Add("fill",
            new ObjectShape("a fill size").Add("min", Length, fallback: 0).Add("max", Length)
                .Add("weight", Number, fallback: 1));

    private static readonly UnionShape Background = new UnionShape("a background", "mode")
        .Add("solid", new ObjectShape("a solid background").WithPrimary("color").Add("color", Color, required: true),
            shorthand: true)
        .Add("blurredPhoto", new ObjectShape("a blurred photo background").Add("blur", Number, fallback: 50));

    private static readonly UnionShape Foreground = new UnionShape("a text colour", "mode")
        .Add("solid", new ObjectShape("a solid colour").WithPrimary("color").Add("color", Color, required: true),
            shorthand: true)
        .Add("autoContrast",
            new ObjectShape("an automatic colour").Add("reference", E<ContrastReference>(), required: true));

    private static readonly UnionShape Tint = new UnionShape("a tint", "mode")
        .Add("none").Add("foreground")
        .Add("solid", new ObjectShape("a solid tint").WithPrimary("color").Add("color", Color, required: true),
            shorthand: true);

    private static readonly UnionShape LogoSource = new UnionShape("a logo source", "mode")
        .Add("auto", new ObjectShape("an automatic logo")
            .Add("prefer", E<LogoPreference>(), fallback: "symbol")
            .Add("fallback", E<AutoLogoFallback>(), fallback: "otherKind"))
        .Add("none")
        .Add("registered",
            new ObjectShape("a registered logo").WithPrimary("assetId").Add("assetId", Id, required: true),
            shorthand: true);

    private static readonly UnionShape OnMissing = new UnionShape("a missing-value rule", "mode")
        .Add("hideSegment").Add("hideNode")
        .Add("fallback", new ObjectShape("a fallback text").Add("text", Text, required: true));

    private static readonly UnionShape Formatter = new UnionShape("a formatter", "type")
        .Add("text")
        .Add("number",
            new ObjectShape("a number formatter").Add("format", Text, fallback: "G")
                .Add("unit", Text, fallback: "none"))
        .Add("dateTime", new ObjectShape("a date formatter").Add("format", Text, required: true))
        .Add("shutterSpeed", new ObjectShape("a shutter speed formatter").Add("precision", Whole, fallback: 2))
        .Add("gpsCoordinates");

    private static readonly UnionShape Segment = new UnionShape("a piece of text", "type")
        .Add("literal", new ObjectShape("fixed text").WithPrimary("value").Add("value", Text, required: true),
            shorthand: true)
        .Add("field", new ObjectShape("a photo field")
                .Add("field", Id, required: true).Add("formatter", Formatter)
                .Add("prefix", Text, fallback: "").Add("suffix", Text, fallback: "").Add("onMissing", OnMissing),
            full: "metadata");

    private static readonly UnionShape Separator = new UnionShape("a separator", "kind")
        .Add("glyph", new ObjectShape("a character separator").WithPrimary("text").Add("text", Text, required: true),
            shorthand: true)
        .Add("line", new ObjectShape("a line separator")
            .Add("width", Number, required: true).Add("length", Length, required: true)
            .Add("color", Foreground, required: true, full: "foreground"))
        .Add("cross", new ObjectShape("a cross separator")
            .Add("scale", Number, fallback: 0.32)
            .Add("color", Foreground, required: true, full: "foreground"))
        .Add("dot", new ObjectShape("a dot separator")
            .Add("scale", Number, fallback: 0.12)
            .Add("color", Foreground, required: true, full: "foreground"));

    private static readonly UnionShape Visibility = new UnionShape("a visibility rule", "when")
        .Add("always", fullIsString: true)
        .Add("hasField", new ObjectShape("a field-present rule").Add("field", Id, required: true),
            full: "metadataPresent");

    private static readonly ObjectShape Font = new ObjectShape("a font")
        .Add("font", new InheritOrShape(Id), full: "familyId")
        .Add("weight", new InheritOrShape(new WeightShape()))
        .Add("slant", new InheritOrShape(E<FontSlant>()))
        .Add("fallbackFonts", new InheritOrShape(new ArrayShape(Id)), full: "fallbackFamilyIds");

    private static ObjectShape Style(string name) => new ObjectShape(name)
        .Add("font", Font, inline: true)
        .Add("fontSize", new InheritOrShape(Number))
        .Add("lineHeight",
            new InheritOrShape(new ChoiceShape((PKind.String, new EnumShape("natural")), (PKind.Number, Number))))
        .Add("color", new InheritOrShape(Foreground), full: "foreground")
        .Add("align", new InheritOrShape(E<TextAlignment>()), full: "alignment");

    private static readonly ObjectShape TextStyle = Style("a text style");

    private static readonly ObjectShape Size = new ObjectShape("a node size")
        .Add("width", AxisSize, fallback: J("""{"mode":"content","min":0}"""))
        .Add("height", AxisSize, fallback: J("""{"mode":"content","min":0}"""));

    private static readonly ObjectShape Label = new ObjectShape("a label").WithPrimary("text")
        .Add("text", Text, fallback: "").Add("box", E<TextLabelBox>(), fallback: "none");

    private static readonly ObjectShape Border = new ObjectShape("a container border")
        .Add("width", Number, required: true).Add("color", Foreground, required: true, full: "foreground");

    private static readonly ObjectShape Content = new ObjectShape("text content")
        .Add("content", new ArrayShape(Segment), required: true, full: "segments")
        .Add("separator", Text, fallback: "");

    private static readonly UnionShape Layout = new UnionShape("a container layout", "type", tag: "layout")
        .Add("horizontal", Stack("a row"), full: "stack", constants: new JsonObject { ["direction"]  = "horizontal" })
        .Add("vertical", Stack("a column"), full: "stack", constants: new JsonObject { ["direction"] = "vertical" })
        .Add("grid", new ObjectShape("a grid")
            .Add("rows", new ArrayShape(AxisSize), required: true)
            .Add("columns", new ArrayShape(AxisSize), required: true)
            .Add("rowGap", Number, fallback: 0).Add("columnGap", Number, fallback: 0));

    private static ObjectShape Stack(string name) => new ObjectShape(name)
        .Add("gap", Number, fallback: 0)
        .Add("mainAlign", E<MainAlignment>(), fallback: "start")
        .Add("crossAlign", E<CrossAlignment>(), fallback: "center")
        .Add("separator", Separator);

    private static readonly ObjectShape SlotLayout = new ObjectShape("a child position")
        .Add("row", Whole).Add("column", Whole)
        .Add("alignSelf", E<CrossAlignment>()).Add("horizontalAlign", E<CrossAlignment>())
        .Add("verticalAlign", E<CrossAlignment>());

    private static readonly Shape NodeRef = new LazyShape(() => Node!);

    private static readonly ObjectShape Slot = new ObjectShape("a child")
        .Add("node", NodeRef, required: true, inline: true)
        .Add("layout", SlotLayout, fallback: new JsonObject(), inline: true);

    private static ObjectShape NodeBody(string name) => new ObjectShape(name)
        .Add("id", Id, required: true, full: "nodeId")
        .Add("name", Text, full: "displayName")
        .Add("enabled", Flag, fallback: true)
        .Add("visibleWhen", Visibility, fallback: "always", full: "visibility")
        .Add("emptyBehavior", E<EmptyBehavior>(), fallback: "collapse")
        .Add("size", Size, fallback: J("""{"width":{"mode":"content","min":0},"height":{"mode":"content","min":0}}"""),
            fill: false)
        .Add("styleId", Id)
        .Add("textStyle", TextStyle);

    private static readonly UnionShape Node = new UnionShape("an object", "kind")
        .Add("container", NodeBody("a container")
            .Add("layout", Layout, required: true, inline: true)
            .Add("asCard", Flag, fallback: false)
            .Add("padding", Insets, fallback: InsetsShape.Full(0, 0, 0, 0))
            .Add("background", Background)
            .Add("border", Border)
            .Add("radius", Number, fallback: 0)
            .Add("overflow", E<OverflowMode>(), fallback: "clip")
            .Add("children", new ArrayShape(Slot), fallback: new JsonArray()))
        .Add("text", NodeBody("a text")
            .Add("content", Content, required: true, inline: true)
            .Add("label", Label))
        .Add("logo", NodeBody("a logo")
            .Add("source", LogoSource, required: true)
            .Add("tint", Tint, fallback: J("""{"mode":"none"}"""))
            .Add("opacity", Number, fallback: 1));

    private static ObjectShape Bar(string name) => new ObjectShape(name)
        .Add("id", Id, required: true)
        .Add("inset", Insets, fallback: InsetsShape.Full(0, 0, 0, 0))
        .Add("emptyBehavior", E<EmptyBehavior>(), fallback: "keep")
        .Add("styleId", Id)
        .Add("textStyle", TextStyle);

    private static readonly ObjectShape FrameBar = Bar("an info bar")
        .Add("thickness", AxisSize, required: true)
        .Add("span", E<PlacementSpan>(), fallback: "photo")
        .Add("root", Node, required: true);

    private static readonly UnionShape OverlayReference = new UnionShape("an overlay reference", "kind")
        .Add("photo").Add("canvas")
        .Add("frame", new ObjectShape("a frame side reference").Add("side", E<FrameSide>(), required: true));

    private static readonly ObjectShape Overlay = Bar("an overlay")
        .Add("width", AxisSize, fallback: J("""{"mode":"content","min":0}"""))
        .Add("height", AxisSize, fallback: J("""{"mode":"content","min":0}"""))
        .Add("reference", OverlayReference, required: true)
        .Add("clip", E<OverlayClip>(), fallback: "canvas")
        .Add("anchor", E<OverlayAnchor>(), fallback: "topLeft")
        .Add("offset", new ObjectShape("an offset").Add("x", Length, fallback: 0).Add("y", Length, fallback: 0),
            fallback: J("""{"x":0,"y":0}"""))
        .Add("root", Node, required: true);

    private static readonly UnionShape Edge = new UnionShape("a frame side", "type")
        .Add("none")
        .Add("border", new ObjectShape("a border").Add("thickness", Length, required: true))
        .Add("infoBar", new ObjectShape("an info bar side").Add("bar", FrameBar, required: true, inline: true));

    private static readonly ObjectShape Frame = new ObjectShape("the frame")
        .Add("top", Edge, fallback: J("""{"type":"none"}"""))
        .Add("right", Edge, fallback: J("""{"type":"none"}"""))
        .Add("bottom", Edge, fallback: J("""{"type":"none"}"""))
        .Add("left", Edge, fallback: J("""{"type":"none"}"""));

    private static readonly ObjectShape Canvas = new ObjectShape("the canvas")
        .Add("photoCornerRadius", Number, fallback: 0)
        .Add("minimumAspectRatio", Number)
        .Add("widthExpansionSide", E<WidthExpansionSide>(), fallback: "left");

    private static readonly ObjectShape Formatting = new ObjectShape("formatting")
        .Add("locale", Text, fallback: "invariant")
        .Add("cameraModelSymbols", Flag, fallback: true)
        .Add("onMissing", OnMissing, fallback: J("""{"mode":"hideSegment"}"""));

    private static readonly ObjectShape Origin = new ObjectShape("a template origin")
        .Add("templateId", Id)
        .Add("templateName", Text)
        .Add("contentRevision", Whole)
        .Add("draftId", Id)
        .Add("instanceId", Id);

    /// <summary>What the library shows for a bundled template. It is not part of the design or its content hash.</summary>
    public static readonly ObjectShape Header = new ObjectShape("a template")
        .Add("id", Id, required: true)
        .Add("name", Text, required: true)
        .Add("description", Text, fallback: "")
        .Add("category", E<Parergon.App.Models.Templates.Documents.TemplateCategory>())
        .Add("tags", new ArrayShape(Text), fallback: new JsonArray())
        .Add("previewSample", Id);

    /// <summary>用户模板库文件的紧凑头部元信息，与设计内容平铺在同一 JSON 对象中。</summary>
    public static readonly ObjectShape LibraryHeader = new ObjectShape("a template")
        .Add("id", Id, required: true)
        .Add("name", Text, required: true)
        .Add("description", Text, fallback: "")
        .Add("category", E<Parergon.App.Models.Templates.Documents.TemplateCategory>())
        .Add("tags", new ArrayShape(Text), fallback: new JsonArray())
        .Add("previewSample", Id)
        .Add("source", E<Parergon.App.Models.Templates.Documents.TemplateSourceKind>(), fallback: "user")
        .Add("entryVersion", Whole, fallback: 1)
        .Add("contentRevision", Whole, fallback: 1)
        .Add("createdAt", Text, required: true)
        .Add("updatedAt", Text, required: true)
        .Add("origin", Origin);

    /// <summary>The design part of a template file.</summary>
    public static readonly ObjectShape Definition = new ObjectShape("a template")
        .Add("formatVersion", new ConstantShape(TemplateDocumentSerializer.DefinitionFormatVersion), required: true)
        .Add("canvas", Canvas, fallback: J("""{"photoCornerRadius":0,"widthExpansionSide":"left"}"""))
        .Add("background", Background, required: true)
        .Add("textStyle", TextStyle, required: true, full: "rootTextStyle")
        .Add("textStyles", new ArrayShape(SharedTextStyle()), fallback: new JsonArray())
        .Add("formatting", Formatting,
            fallback: J("""{"locale":"invariant","cameraModelSymbols":true,"onMissing":{"mode":"hideSegment"}}"""))
        .Add("frame", Frame,
            fallback: J(
                """{"top":{"type":"none"},"right":{"type":"none"},"bottom":{"type":"none"},"left":{"type":"none"}}"""))
        .Add("overlays", new ArrayShape(Overlay), fallback: new JsonArray());

    private static ObjectShape SharedTextStyle()
    {
        var shape = new ObjectShape("a shared text style").Add("styleId", Id, required: true);
        foreach (var field in TextStyle.Fields)
        {
            shape.Add(field.Name, field.Shape, field.Required, field.Default, field.FullName, field.Inline,
                field.FillDefault);
        }

        return shape;
    }
}
