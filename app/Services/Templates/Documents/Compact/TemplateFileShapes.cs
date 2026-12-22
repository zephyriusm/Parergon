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

    private static readonly NumberShape Number           = new();
    private static readonly NumberShape Nonnegative      = new(minimum: 0);
    private static readonly NumberShape Positive         = new(exclusiveMinimum: 0);
    private static readonly NumberShape BlurStrength     = new(minimum: 0, maximum: 100);
    private static readonly NumberShape Opacity          = new(minimum: 0, maximum: 1);
    private static readonly NumberShape SeparatorScale   = new(exclusiveMinimum: 0, maximum: 1);
    private static readonly NumberShape Whole            = new(integer: true);
    private static readonly NumberShape NonnegativeWhole = new(integer: true, minimum: 0);
    private static readonly NumberShape Precision        = new(integer: true, minimum: 0, maximum: 15);
    private static readonly BoolShape   Flag             = new();
    private static readonly StringShape Text             = new();
    private static readonly StringShape Id               = new("an identifier");
    private static readonly StringShape Color            = new("a colour written as \"#AARRGGBB\"", "^#[0-9A-Fa-f]{8}$");
    private static readonly InsetsShape Insets           = new();

    private static readonly Shape Length = new ChoiceShape(
        (PKind.Number, Nonnegative),
        (PKind.Object, new ObjectShape("a relative length")
            .WithDescription("相对长度：按参照维度的比例计算（非负）。")
            .Add("ratio", Nonnegative, required: true, description: "相对比例系数（非负，例如 0.05 表示 5%）。")
            .Add("reference", new EnumShape("parent.width", "parent.height", "photo.width", "photo.height"),
                required: true, description: "比例参照维度；边框和结构信息栏厚度仅允许 photo.width / photo.height。")));

    private static readonly Shape SignedLength = new ChoiceShape(
        (PKind.Number, Number),
        (PKind.Object, new ObjectShape("a signed relative length")
            .WithDescription("带符号相对长度：允许负数，用于 Overlay 偏移。")
            .Add("ratio", Number, required: true, description: "相对比例系数（可正可负）。")
            .Add("reference", new EnumShape("parent.width", "parent.height", "photo.width", "photo.height"),
                required: true, description: "比例参照维度。")));

    private static readonly UnionShape AxisSize = new UnionShape("a size", "mode")
        .WithDescription("轴向尺寸：支持固定数值简写、\"content\"/\"fill\" 类型名简写或完整对象写法。")
        .Add("fixed", new ObjectShape("a fixed size").WithPrimary("value")
                .WithDescription("固定尺寸模式；仅指定绝对 du 数值且无上下限时可简写为数字（相对长度须用对象写法）。")
                .Add("value", Length, required: true, description: "固定目标尺寸（du 或相对长度），须落在 [min, max] 内。")
                .Add("min", Length, fallback: 0, description: "最小尺寸下限（du 或相对长度）。")
                .Add("max", Length, description: "最大尺寸上限（du 或相对长度，省略表示不限制）。"),
            shorthand: true)
        .Add("content", new ObjectShape("a content size")
            .WithDescription("按内容自适应尺寸；无上下限时可简写为 \"content\"。")
            .Add("min", Length, fallback: 0, description: "最小尺寸下限（du 或相对长度）。")
            .Add("max", Length, description: "最大尺寸上限（du 或相对长度，省略表示不限制）。"))
        .Add("fill", new ObjectShape("a fill size")
            .WithDescription("按权重占满剩余空间；全取默认值时可简写为 \"fill\"（结构边厚度不支持 fill）。")
            .Add("min", Length, fallback: 0, description: "最小尺寸下限（du 或相对长度）。")
            .Add("max", Length, description: "最大尺寸上限（du 或相对长度，省略表示不限制）。")
            .Add("weight", Positive, fallback: 1, description: "剩余空间分配权重（须大于 0）。"));

    private static readonly UnionShape Background = new UnionShape("a background", "mode")
        .WithDescription("背景设置：纯色可简写为 \"#AARRGGBB\"；模糊照片取默认模糊度 50 时可简写为 \"blurredPhoto\"（容器仅支持纯色）。")
        .Add("solid", new ObjectShape("a solid background").WithPrimary("color")
                .WithDescription("纯色背景；规范形式简写为 \"#AARRGGBB\"。")
                .Add("color", Color, required: true, description: "8 位 ARGB 十六进制颜色（\"#AARRGGBB\"）。"),
            shorthand: true)
        .Add("blurredPhoto", new ObjectShape("a blurred photo background")
            .WithDescription("模糊照片背景（仅支持顶层画布）；blur 为默认值 50 时规范形式简写为 \"blurredPhoto\"。")
            .Add("blur", BlurStrength, fallback: 50,
                description: "背景高斯模糊强度（0–100，默认 50，为 0 时不模糊；渲染时按 blur / 100 映射为强度系数）。"));

    private static readonly UnionShape Foreground = new UnionShape("a text colour", "mode")
        .WithDescription("前景颜色：纯色可简写为 \"#AARRGGBB\"，或使用 autoContrast 自动对比度取黑/白。")
        .Add("solid", new ObjectShape("a solid colour").WithPrimary("color")
                .WithDescription("固定纯色前景；规范形式简写为 \"#AARRGGBB\"。")
                .Add("color", Color, required: true, description: "8 位 ARGB 十六进制颜色（\"#AARRGGBB\"）。"),
            shorthand: true)
        .Add("autoContrast", new ObjectShape("an automatic colour")
            .WithDescription("自动对比度前景色：采样参考区域并在黑白之间选择对比度更高者。")
            .Add("reference", E<ContrastReference>(), required: true,
                description: "对比度采样参考范围：photo（整张照片）或 placementBackground（信息栏所在底图）。"));

    private static readonly UnionShape Tint = new UnionShape("a tint", "mode")
        .WithDescription("Logo 着色方式：\"none\" 保留原色、\"foreground\" 跟随文字前景色，或 \"#AARRGGBB\" 指定纯色。")
        .Add("none", new ObjectShape("a tint none").WithDescription("不着色，保留 Logo 原始色彩（可简写为 \"none\"）。"))
        .Add("foreground", new ObjectShape("a tint foreground").WithDescription("跟随当前节点最终文字前景色（可简写为 \"foreground\"）。"))
        .Add("solid", new ObjectShape("a solid tint").WithPrimary("color")
                .WithDescription("使用固定纯色着色；规范形式简写为 \"#AARRGGBB\"。")
                .Add("color", Color, required: true, description: "8 位 ARGB 十六进制着色颜色（\"#AARRGGBB\"）。"),
            shorthand: true);

    private static readonly UnionShape LogoSource = new UnionShape("a logo source", "mode")
        .WithDescription("Logo 来源：\"auto\" 自动识别品牌、\"none\" 不显示，或直接填写已注册资产 ID。")
        .Add("auto", new ObjectShape("an automatic logo")
            .WithDescription("按照片相机厂商自动匹配品牌 Logo；全取默认值时可简写为 \"auto\"。")
            .Add("prefer", E<LogoPreference>(), fallback: "symbol",
                description: "优先选择的形态：symbol（图形标）或 wordmark（文字标）。")
            .Add("fallback", E<AutoLogoFallback>(), fallback: "otherKind",
                description: "首选形态缺失时的回退策略：otherKind（改用另一种形态）、text（回退大写厂商文字）或 hide（隐藏）。"))
        .Add("none", new ObjectShape("a logo source none").WithDescription("不显示 Logo（可简写为 \"none\"）。"))
        .Add("registered", new ObjectShape("a registered logo").WithPrimary("assetId")
                .WithDescription("指定已注册 Logo 资产 ID；非保留名时可简写为资产 ID 字符串。")
                .Add("assetId", Id, required: true, description: "已注册的 Logo 资产 ID（例如 \"brand.sony.wordmark\"）。"),
            shorthand: true);

    private static readonly UnionShape OnMissing = new UnionShape("a missing-value rule", "mode")
        .WithDescription("元数据缺失策略：\"hideSegment\" 隐藏该片段、\"hideNode\" 隐藏整节点，或指定替代文本。")
        .Add("hideSegment", new ObjectShape("a missing-value rule hideSegment")
            .WithDescription("仅隐藏当前缺失字段片段（可简写为 \"hideSegment\"）。"))
        .Add("hideNode", new ObjectShape("a missing-value rule hideNode")
            .WithDescription("字段缺失时隐藏所属整个 TextNode（可简写为 \"hideNode\"）。"))
        .Add("fallback", new ObjectShape("a fallback text")
            .WithDescription("字段缺失时使用固定占位文本替代。")
            .Add("text", Text, required: true, description: "缺失时显示的替代文本（例如 \"—\"）。"));

    private static readonly UnionShape Formatter = new UnionShape("a formatter", "type")
        .WithDescription("元数据格式化器：须与字段数据类型匹配（省略时按字段默认规则格式化）。")
        .Add("text", new ObjectShape("a formatter text").WithDescription("纯文本格式化器，适用于文本类元数据字段（可简写为 \"text\"）。"))
        .Add("number", new ObjectShape("a number formatter")
            .WithDescription("数值格式化器，适用于数值类字段；全取默认值时可简写为 \"number\"。")
            .Add("format", Text, fallback: "G", description: ".NET 数字格式字符串（如 \"0.#\"、\"F1\"、\"G\"，最长 64 字符）。")
            .Add("unit", Text, fallback: "none",
                description: "附加单位，须与字段匹配：none、mm（焦距）、s（快门）、ev（曝光补偿）、m（海拔）、degree（经纬度/方向）。"))
        .Add("dateTime", new ObjectShape("a date formatter")
            .WithDescription("日期时间格式化器，仅适用于 capture.dateTimeOriginal。")
            .Add("format", Text, required: true, description: ".NET 日期时间格式字符串（如 \"yyyy.MM.dd HH:mm\"，最长 128 字符）。"))
        .Add("shutterSpeed", new ObjectShape("a shutter speed formatter")
            .WithDescription("快门速度格式化器，仅适用于 exposure.shutterSpeed；默认精度时可简写为 \"shutterSpeed\"。")
            .Add("precision", Precision, fallback: 2, description: "小数有效位数（整数 0–15）。"))
        .Add("gpsCoordinates", new ObjectShape("a formatter gpsCoordinates")
            .WithDescription("GPS 经纬度组合格式化器，仅适用于 gps.latitude（可简写为 \"gpsCoordinates\"）。"));

    private static readonly UnionShape Segment = new UnionShape("a piece of text", "type")
        .WithDescription("文本片段：纯字符串表示固定字面量，对象表示绑定照片元数据字段。")
        .Add("literal", new ObjectShape("fixed text").WithPrimary("value")
                .WithDescription("固定文本片段；非保留词时规范形式简写为字符串。")
                .Add("value", Text, required: true, description: "原样显示的静态字符串（不会做任何插值解析）。"),
            shorthand: true)
        .Add("field", new ObjectShape("a photo field")
                .WithDescription("照片元数据绑定片段。")
                .Add("field", Id, required: true, description: "MetadataField v2 字段名（例如 \"camera.model\"、\"exposure.aperture\"）。")
                .Add("formatter", Formatter, description: "可选格式化器，省略时使用字段默认格式。")
                .Add("prefix", Text, fallback: "", description: "字段有值时拼接在前面的固定前缀（如 \"f/\"、\"ISO \"）。")
                .Add("suffix", Text, fallback: "", description: "字段有值时拼接在后面的固定后缀（如 \"s\"）。")
                .Add("onMissing", OnMissing, description: "覆盖顶层 formatting.onMissing 的片段级缺失策略。"),
            full: "metadata");

    private static readonly UnionShape Separator = new UnionShape("a separator", "kind")
        .WithDescription("Stack 相邻可见子项间的自动分隔符：纯字符可简写为字符串，或选用 line / cross / dot。")
        .Add("glyph", new ObjectShape("a character separator").WithPrimary("text")
                .WithDescription("字符分隔符；非保留名时规范形式简写为非空白字符串（如 \"|\"、\"·\"）。")
                .Add("text", Text, required: true, description: "非空白分隔字符。"),
            shorthand: true)
        .Add("line", new ObjectShape("a line separator")
            .WithDescription("直线分隔符（横向 Stack 画竖线，纵向 Stack 画横线）。")
            .Add("width", Nonnegative, required: true, description: "线宽（du，非负）。")
            .Add("length", Length, required: true, description: "线长（du 或相对长度，非负）。")
            .Add("color", Foreground, required: true, full: "foreground", description: "线条颜色（纯色或 autoContrast）。"))
        .Add("cross", new ObjectShape("a cross separator")
            .WithDescription("十字交叉分隔符（×）。")
            .Add("scale", SeparatorScale, fallback: 0.32, description: "相对交叉轴高度的比例系数（0 < scale <= 1）。")
            .Add("color", Foreground, required: true, full: "foreground", description: "图形颜色（纯色或 autoContrast）。"))
        .Add("dot", new ObjectShape("a dot separator")
            .WithDescription("圆点分隔符（•）。")
            .Add("scale", SeparatorScale, fallback: 0.12, description: "相对交叉轴高度的比例系数（0 < scale <= 1）。")
            .Add("color", Foreground, required: true, full: "foreground", description: "图形颜色（纯色或 autoContrast）。"));

    private static readonly UnionShape Visibility = new UnionShape("a visibility rule", "when")
        .WithDescription("节点可见性条件：\"always\" 始终参与布局，或按元数据字段是否存在联动显隐。")
        .Add("always", new ObjectShape("a visibility rule always")
            .WithDescription("始终可见（可简写为 \"always\"）。"), fullIsString: true)
        .Add("hasField", new ObjectShape("a field-present rule")
                .WithDescription("仅当指定照片元数据字段存在原始值时才显示该节点。")
                .Add("field", Id, required: true, description: "用于判断存在性的 MetadataField v2 字段名。"),
            full: "metadataPresent");

    private static readonly ObjectShape Font = new ObjectShape("a font")
        .Add("font", new InheritOrShape(Id), full: "familyId",
            description: "主字体族 ID（见 assets/fonts/fonts.json，如 \"montserrat\"）；非根样式支持 { \"kind\": \"inherit\" }。")
        .Add("weight", new InheritOrShape(new WeightShape()),
            description: "字重档位（light / regular / semibold / bold，兼容 1–1000 整数）；非根样式支持 inherit。")
        .Add("slant", new InheritOrShape(E<FontSlant>()),
            description: "字形（normal / italic）；非根样式支持 inherit。")
        .Add("fallbackFonts", new InheritOrShape(new ArrayShape(Id)), full: "fallbackFamilyIds",
            description: "按优先级排列的缺字回退字体族 ID 列表（如 [\"source-han-sans-sc\"]）；非根样式支持 inherit。");

    private static ObjectShape Style(string name) => new ObjectShape(name)
        .WithDescription("文字样式声明（根样式须写全除 align 外的属性且不可 inherit；子级省略表示继承上级）。")
        .Add("font", Font, inline: true)
        .Add("fontSize", new InheritOrShape(Positive),
            description: "字号（du，须大于 0，以照片长边 1000 du 为基准）；非根样式支持 inherit。")
        .Add("lineHeight",
            new InheritOrShape(new ChoiceShape((PKind.String, new EnumShape("natural")), (PKind.Number, Positive))),
            description: "行高：\"natural\" 使用字体自然行高，或正数倍数（如 1.2）；非根样式支持 inherit。")
        .Add("color", new InheritOrShape(Foreground), full: "foreground",
            description: "文字前景色（\"#AARRGGBB\" 或 autoContrast）；非根样式支持 inherit。")
        .Add("align", new InheritOrShape(E<TextAlignment>()), full: "alignment",
            description: "文本水平对齐方式（left / center / right）；非根样式支持 inherit。");

    private static readonly ObjectShape TextStyle = Style("a text style");

    private static readonly ObjectShape Size = new ObjectShape("a node size")
        .WithDescription("非根节点的显式设计盒尺寸（根容器由所在 InfoBar 决定尺寸，不可声明 size）。")
        .Add("width", AxisSize, fallback: J("""{"mode":"content","min":0}"""), description: "节点宽度规则。")
        .Add("height", AxisSize, fallback: J("""{"mode":"content","min":0}"""), description: "节点高度规则。");

    private static readonly ObjectShape Label = new ObjectShape("a label").WithPrimary("text")
        .WithDescription("TextNode 附属标签：无外框时可简写为标签字符串（如 \"F\"）。")
        .Add("text", Text, fallback: "", description: "标签文字（不含控制字符；可为空字符串配合 outline 使用）。")
        .Add("box", E<TextLabelBox>(), fallback: "none", description: "标签外框样式：none（无框）或 outline（描边方框）。");

    private static readonly ObjectShape Border = new ObjectShape("a container border")
        .WithDescription("容器内部描边边框。")
        .Add("width", Nonnegative, required: true, description: "描边线宽（du，非负）。")
        .Add("color", Foreground, required: true, full: "foreground", description: "描边颜色（纯色或 autoContrast）。");

    private static readonly ObjectShape Content = new ObjectShape("text content")
        .Add("content", new ArrayShape(Segment), required: true, full: "segments",
            description: "有序文本片段数组（纯字符串或 field 对象）。")
        .Add("separator", Text, fallback: "", description: "仅在相邻存活且非空的片段之间插入的连接字符串（如 \"  \"）。");

    private static readonly UnionShape Layout = new UnionShape("a container layout", "type", tag: "layout")
        .WithDescription("容器布局模式：horizontal（横向堆叠）、vertical（纵向堆叠）或 grid（显式网格）。")
        .Add("horizontal", Stack("a row").WithDescription("横向 Stack 堆叠布局。"), full: "stack",
            constants: new JsonObject { ["direction"] = "horizontal" })
        .Add("vertical", Stack("a column").WithDescription("纵向 Stack 堆叠布局。"), full: "stack",
            constants: new JsonObject { ["direction"] = "vertical" })
        .Add("grid", new ObjectShape("a grid")
            .WithDescription("显式 Grid 网格布局（无跨轨或自动流，子项须声明 row / column）。")
            .Add("rows", new ArrayShape(AxisSize, minItems: 1), required: true, description: "行轨道尺寸列表（至少 1 项）。")
            .Add("columns", new ArrayShape(AxisSize, minItems: 1), required: true, description: "列轨道尺寸列表（至少 1 项）。")
            .Add("rowGap", Nonnegative, fallback: 0, description: "行间距（du，非负）。")
            .Add("columnGap", Nonnegative, fallback: 0, description: "列间距（du，非负）。"));

    private static ObjectShape Stack(string name) => new ObjectShape(name)
        .Add("gap", Nonnegative, fallback: 0, description: "相邻子项主轴间距（du，非负）。")
        .Add("mainAlign", E<MainAlignment>(), fallback: "start",
            description: "主轴对齐方式：start / center / end / spaceBetween。")
        .Add("crossAlign", E<CrossAlignment>(), fallback: "center",
            description: "交叉轴对齐方式：start / center / end / stretch。")
        .Add("separator", Separator, description: "相邻可见子项之间的自动分隔符（可选）。");

    private static readonly ObjectShape SlotLayout = new ObjectShape("a child position")
        .WithDescription("子项在父容器中的定位与对齐覆写。")
        .Add("row", NonnegativeWhole, description: "Grid 子项所在行索引（从 0 起，仅 Grid 容器子项可用）。")
        .Add("column", NonnegativeWhole, description: "Grid 子项所在列索引（从 0 起，仅 Grid 容器子项可用）。")
        .Add("alignSelf", E<CrossAlignment>(), description: "Stack 子项交叉轴独立对齐覆写（仅 Stack 容器子项可用）。")
        .Add("horizontalAlign", E<CrossAlignment>(), description: "Grid 子项单元格内水平对齐（仅 Grid 容器子项可用）。")
        .Add("verticalAlign", E<CrossAlignment>(), description: "Grid 子项单元格内垂直对齐（仅 Grid 容器子项可用）。");

    private static readonly Shape NodeRef = new LazyShape(() => Node!);

    private static readonly ObjectShape Slot = new ObjectShape("a child")
        .WithDescription("容器子项：节点本体与子项定位字段平铺在同一对象中。")
        .Add("node", NodeRef, required: true, inline: true)
        .Add("layout", SlotLayout, fallback: new JsonObject(), inline: true);

    private static ObjectShape NodeBody(string name) => new ObjectShape(name)
        .Add("id", Id, required: true, full: "nodeId", description: "节点唯一 ID（跨所有 InfoBar 全局唯一）。")
        .Add("name", Text, full: "displayName", description: "可选作者显示名称（用于 Studio 节点树展示，不含控制字符）。")
        .Add("enabled", Flag, fallback: true, description: "是否启用该节点；为 false 时测量前直接移除。")
        .Add("visibleWhen", Visibility, fallback: "always", full: "visibility", description: "动态可见性条件。")
        .Add("emptyBehavior", E<EmptyBehavior>(), fallback: "collapse",
            description: "内容为空时的占位策略：collapse（折叠不占空间）或 keep（保留尺寸占位）。")
        .Add("size", Size, fallback: J("""{"width":{"mode":"content","min":0},"height":{"mode":"content","min":0}}"""),
            fill: false, description: "非根节点显式盒尺寸（根容器禁止设置 size）。")
        .Add("styleId", Id, description: "引用的顶层 textStyles 共享样式 ID。")
        .Add("textStyle", TextStyle, description: "节点内联文字样式覆盖（优先级高于 styleId）。");

    private static readonly UnionShape Node = new UnionShape("an object", "kind")
        .WithDescription("设计树节点：container（布局容器）、text（文本）或 logo（品牌图形）。")
        .Add("container", NodeBody("a container")
            .WithDescription("容器节点：按 horizontal / vertical / grid 排布子项，可配置背景、描边与圆角。")
            .Add("layout", Layout, required: true, inline: true)
            .Add("asCard", Flag, fallback: false,
                description: "是否标记为 Gallery 组合卡片（仅影响编辑器分组与开放项，不可嵌套卡片）。")
            .Add("padding", Insets, fallback: InsetsShape.Full(0, 0, 0, 0),
                description: "内边距（du，非负）：单数、{ x, y } 或 { top, right, bottom, left }。")
            .Add("background", Background, description: "容器局部背景（仅支持纯色 \"#AARRGGBB\"，不支持 blurredPhoto）。")
            .Add("border", Border, description: "容器内描边边框（可选）。")
            .Add("radius", Nonnegative, fallback: 0, description: "容器背景/边框圆角半径（du，非负）。")
            .Add("overflow", E<OverflowMode>(), fallback: "clip",
                description: "内容溢出策略：clip（硬裁切，默认）或 visible（不裁切）。")
            .Add("children", new ArrayShape(Slot), fallback: new JsonArray(), description: "有序子节点列表。"))
        .Add("text", NodeBody("a text")
            .WithDescription("文本节点：由字面量与照片元数据片段拼接而成，可附带标签。")
            .Add("content", Content, required: true, inline: true)
            .Add("label", Label, description: "可选附属标签（如光圈/快门标签或外框）。"))
        .Add("logo", NodeBody("a logo")
            .WithDescription("品牌图形节点：按 contain 适配到自身设计盒。")
            .Add("source", LogoSource, required: true, description: "Logo 来源（auto / none / 已注册资产 ID）。")
            .Add("tint", Tint, fallback: J("""{"mode":"none"}"""), description: "Logo 着色方式。")
            .Add("opacity", Opacity, fallback: 1, description: "Logo 不透明度（0–1）。"));

    private static ObjectShape Bar(string name) => new ObjectShape(name)
        .Add("id", Id, required: true, description: "InfoBar 唯一 ID（模板定义内全局唯一）。")
        .Add("inset", Insets, fallback: InsetsShape.Full(0, 0, 0, 0),
            description: "InfoBar 内缩留白（du，非负）：单数、{ x, y } 或 { top, right, bottom, left }。")
        .Add("emptyBehavior", E<EmptyBehavior>(), fallback: "keep",
            description: "InfoBar 内容为空时的行为：keep（保留留白与厚度）或 collapse（折叠）。")
        .Add("styleId", Id, description: "引用的顶层 textStyles 共享样式 ID。")
        .Add("textStyle", TextStyle, description: "InfoBar 级内联文字样式覆盖。");

    private static readonly ObjectShape FrameBar = Bar("an info bar")
        .WithDescription("放置在画布四侧之一的结构信息栏。")
        .Add("thickness", AxisSize, required: true,
            description: "边栏厚度（支持 fixed / content，不支持 fill；相对长度仅可参照 photo.width / photo.height）。")
        .Add("span", E<PlacementSpan>(), fallback: "photo",
            description: "边栏跨度：photo（沿照片边）或 canvas（跨整张画布高度，仅 left / right 可用）。")
        .Add("root", Node, required: true, description: "InfoBar 的唯一根容器节点（须为 container，且不可声明 size）。");

    private static readonly UnionShape OverlayReference = new UnionShape("an overlay reference", "kind")
        .WithDescription("Overlay 定位参考盒：\"photo\"、\"canvas\" 或已有 InfoBar 的边框侧。")
        .Add("photo", new ObjectShape("an overlay reference photo").WithDescription("以照片区域为定位参考盒（可简写为 \"photo\"）。"))
        .Add("canvas", new ObjectShape("an overlay reference canvas").WithDescription("以整张画布为定位参考盒（可简写为 \"canvas\"）。"))
        .Add("frame", new ObjectShape("a frame side reference")
            .WithDescription("以指定边上的结构 InfoBar 为定位参考盒（该边须已放置 infoBar）。")
            .Add("side", E<FrameSide>(), required: true, description: "引用的边框侧：top / right / bottom / left。"));

    private static readonly ObjectShape Overlay = Bar("an overlay")
        .WithDescription("覆盖在照片、画布或边栏之上的叠加层，按数组顺序绘制且不撑大画布。")
        .Add("width", AxisSize, fallback: J("""{"mode":"content","min":0}"""), description: "叠加层宽度规则。")
        .Add("height", AxisSize, fallback: J("""{"mode":"content","min":0}"""), description: "叠加层高度规则。")
        .Add("reference", OverlayReference, required: true, description: "锚点定位的参考区域。")
        .Add("clip", E<OverlayClip>(), fallback: "canvas",
            description: "裁切边界：canvas（整张画布）或 reference（参考盒范围）。")
        .Add("anchor", E<OverlayAnchor>(), fallback: "topLeft",
            description: "九宫格锚点位置（topLeft / topCenter / topRight / centerLeft / center / centerRight / bottomLeft / bottomCenter / bottomRight）。")
        .Add("offset", new ObjectShape("an offset")
                .WithDescription("相对锚点的位移偏移（支持正负 du 或相对长度）。")
                .Add("x", SignedLength, fallback: 0, description: "水平偏移量（向右为正，允许负数）。")
                .Add("y", SignedLength, fallback: 0, description: "垂直偏移量（向下为正，允许负数）。"),
            fallback: J("""{"x":0,"y":0}"""), description: "相对锚点的偏移量。")
        .Add("root", Node, required: true, description: "Overlay 的唯一根容器节点（须为 container，且不可声明 size）。");

    private static readonly UnionShape Edge = new UnionShape("a frame side", "type")
        .WithDescription("画布单侧配置：\"none\"（无边框）、border（纯留白边框）或 infoBar（结构信息栏）。")
        .Add("none", new ObjectShape("a frame side none").WithDescription("该侧无边框与信息栏（可简写为 \"none\"）。"))
        .Add("border", new ObjectShape("a border")
            .WithDescription("纯边框留白（透出画布背景）。")
            .Add("thickness", Length, required: true,
                description: "边框厚度（du 或相对长度，相对长度仅可参照 photo.width / photo.height）。"))
        .Add("infoBar", new ObjectShape("an info bar side")
            .WithDescription("结构信息栏侧边。")
            .Add("bar", FrameBar, required: true, inline: true));

    private static readonly ObjectShape Frame = new ObjectShape("the frame")
        .WithDescription("画布四侧边框与结构信息栏声明（省略的边默认 \"none\"）。")
        .Add("top", Edge, fallback: J("""{"type":"none"}"""), description: "顶侧边框或信息栏。")
        .Add("right", Edge, fallback: J("""{"type":"none"}"""), description: "右侧边框或信息栏。")
        .Add("bottom", Edge, fallback: J("""{"type":"none"}"""), description: "底侧边框或信息栏。")
        .Add("left", Edge, fallback: J("""{"type":"none"}"""), description: "左侧边框或信息栏。");

    private static readonly ObjectShape Canvas = new ObjectShape("the canvas")
        .WithDescription("画布级几何与扩宽构图策略。")
        .Add("photoCornerRadius", Nonnegative, fallback: 0, description: "照片四角圆角半径（du，非负）。")
        .Add("photoShadow", Nonnegative, fallback: 0, fill: false,
            description: "照片四向均匀柔和外阴影大小（du，非负；0 表示无阴影）。")
        .Add("minimumAspectRatio", Positive,
            description: "最小画布宽高比（宽 / 高，须大于 0）；设置时 widthExpansionSide 对应侧须为 content 厚度 InfoBar。")
        .Add("widthExpansionSide", E<WidthExpansionSide>(), fallback: "left",
            description: "触发 minimumAspectRatio 扩宽时追加留白的一侧：left 或 right。");

    private static readonly ObjectShape Formatting = new ObjectShape("formatting")
        .WithDescription("模板级元数据格式化与缺失回退默认策略。")
        .Add("locale", Text, fallback: "invariant",
            description: "格式化区域设置：\"invariant\" 或合法 BCP-47 文化名（如 \"zh-CN\"、\"en-US\"）。")
        .Add("cameraModelSymbols", Flag, fallback: true,
            description: "是否将相机型号中的特定品牌记号（如 Alpha 符号）替换为规范符号。")
        .Add("onMissing", OnMissing, fallback: J("""{"mode":"hideSegment"}"""),
            description: "模板默认字段缺失策略（可被单个 field 片段的 onMissing 覆写）。");

    private static readonly ObjectShape Origin = new ObjectShape("a template origin")
        .Add("templateId", Id)
        .Add("templateName", Text)
        .Add("contentRevision", Whole)
        .Add("draftId", Id)
        .Add("instanceId", Id);

    /// <summary>What the library shows for a bundled template. It is not part of the design or its content hash.</summary>
    public static readonly ObjectShape Header = new ObjectShape("a template")
        .Add("id", Id, required: true, description: "模板稳定唯一标识（与 name 成对出现；内置模板须以 \"builtin.\" 开头）。")
        .Add("name", Text, required: true, description: "模板显示名称（与 id 成对出现）。")
        .Add("description", Text, fallback: "", description: "模板简介文字。")
        .Add("category", E<Parergon.App.Models.Templates.Documents.TemplateCategory>(),
            description: "可选分类覆盖；内置模板省略此字段以随结构自动派生。")
        .Add("tags", new ArrayShape(Text), fallback: new JsonArray(), description: "用于检索筛选的标签列表。")
        .Add("previewSample", Id, description: "生成预览图时使用的样片 ID（见 assets/samples/samples.json，省略使用默认样片）。");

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
        .Add("formatVersion", new ConstantShape(TemplateDocumentSerializer.DefinitionFormatVersion), required: true,
            description: "模板定义格式版本，固定为 10。")
        .Add("canvas", Canvas, fallback: J("""{"photoCornerRadius":0,"widthExpansionSide":"left"}"""),
            description: "画布圆角与最小宽高比扩宽策略。")
        .Add("background", Background, required: true, description: "画布整体背景（纯色或模糊照片）。")
        .Add("textStyle", TextStyle, required: true, full: "rootTextStyle",
            description: "模板根文字样式（须显式写全 font / weight / slant / fallbackFonts / fontSize / lineHeight / color，不可 inherit）。")
        .Add("textStyles", new ArrayShape(SharedTextStyle()), fallback: new JsonArray(),
            description: "可复用的命名共享文字样式表（供 InfoBar 或节点通过 styleId 引用）。")
        .Add("formatting", Formatting,
            fallback: J("""{"locale":"invariant","cameraModelSymbols":true,"onMissing":{"mode":"hideSegment"}}"""),
            description: "模板默认格式化区域、型号符号与缺失值策略。")
        .Add("frame", Frame,
            fallback: J(
                """{"top":{"type":"none"},"right":{"type":"none"},"bottom":{"type":"none"},"left":{"type":"none"}}"""),
            description: "照片四侧的边框与结构信息栏配置。")
        .Add("overlays", new ArrayShape(Overlay), fallback: new JsonArray(),
            description: "叠加层列表（按数组顺序从下到上绘制）。");

    private static ObjectShape SharedTextStyle()
    {
        var shape = new ObjectShape("a shared text style")
            .WithDescription("命名共享文字样式，可被 InfoBar 或节点通过 styleId 引用（扁平结构，无嵌套继承）。")
            .Add("styleId", Id, required: true, description: "共享样式唯一 ID（模板内全局唯一）。");
        foreach (var field in TextStyle.Fields)
        {
            shape.Add(field.Name, field.Shape, field.Required, field.Default, field.FullName, field.Inline,
                field.FillDefault, field.Description);
        }

        return shape;
    }
}
