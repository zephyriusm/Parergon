using System.Collections.Immutable;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Documents.Compact;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>The text of a template file: short to write, strict to read, and always written the same way.</summary>
public sealed class TemplateFileFormatTests
{
    private readonly TemplateDocumentSerializer _serializer = new();

    internal static readonly string Base = """
                                           {
                                             "formatVersion": 10,
                                             "background": "#FFFFFFFF",
                                             "textStyle": { "font": "montserrat", "weight": 400, "slant": "normal", "fallbackFonts": [], "fontSize": 16, "lineHeight": "natural", "color": "#FF111111" },
                                             "frame": {
                                               "bottom": {
                                                 "kind": "infoBar", "id": "bar", "thickness": "content",
                                                 "root": { "kind": "container", "id": "root", "layout": "horizontal", "children": [
                                                   { "kind": "text", "id": "model", "content": [{ "kind": "field", "field": "camera.model" }] }
                                                 ] }
                                               }
                                             }
                                           }
                                           """.ReplaceLineEndings("\n");

    public static TheoryData<string> Bundled() =>
    [
        .. Directory.GetDirectories(Path.Combine(AppContext.BaseDirectory, "templates"))
            .Select(path => Path.GetFileName(path)!)
    ];

    [Theory]
    [MemberData(nameof(Bundled))]
    public void A_bundled_template_is_already_in_the_one_canonical_form(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "templates", name, "template.json");
        var text = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
        var file = _serializer.DeserializeTemplateFile(text, path);
        Assert.Equal(text, _serializer.SerializeTemplateFile(file));
        // The header names the template for the library and is not part of the design's hash.
        Assert.StartsWith("builtin.", file.Header!.Id, StringComparison.Ordinal);
        Assert.Equal(_serializer.ComputeContentHash(file.Definition),
            _serializer.ComputeContentHash(
                _serializer.DeserializeDefinition(_serializer.SerializeDefinition(file.Definition))));
        Assert.DoesNotContain("\"node\":", text, StringComparison.Ordinal);
    }

    [Theory]
    // A bare value stands for the object whose other properties are default.
    [InlineData("\"background\": \"#FFFFFFFF\",\n  \"textStyle\"",
        "\"background\": { \"kind\": \"solid\", \"color\": \"#FFFFFFFF\" },\n  \"textStyle\"")]
    [InlineData("\"thickness\": \"content\"", "\"thickness\": { \"kind\": \"content\", \"min\": 0 }")]
    [InlineData("\"thickness\": \"content\"", "\"thickness\": 80", false)]
    [InlineData("\"thickness\": 80", "\"thickness\": { \"kind\": \"fixed\", \"value\": 80 }", true,
        "\"thickness\": \"content\"")]
    [InlineData("\"id\": \"bar\"", "\"id\": \"bar\", \"inset\": 0, \"emptyBehavior\": \"keep\", \"span\": \"photo\"")]
    [InlineData("\"id\": \"bar\"", "\"id\": \"bar\", \"inset\": { \"x\": 0, \"y\": 0 }")]
    [InlineData("\"id\": \"bar\", \"inset\": 12",
        "\"id\": \"bar\", \"inset\": { \"top\": 12, \"right\": 12, \"bottom\": 12, \"left\": 12 }", true,
        "\"id\": \"bar\"")]
    [InlineData("\"id\": \"bar\", \"inset\": { \"x\": 24, \"y\": 16 }",
        "\"id\": \"bar\", \"inset\": { \"top\": 16, \"right\": 24, \"bottom\": 16, \"left\": 24 }", true,
        "\"id\": \"bar\"")]
    [InlineData("\"id\": \"model\"",
        "\"id\": \"model\", \"enabled\": true, \"visibleWhen\": \"always\", \"separator\": \"\", \"size\": { \"width\": \"content\", \"height\": \"content\" }")]
    [InlineData("\"id\": \"model\"", "\"id\": \"model\", \"label\": \"F\"", false)]
    [InlineData("\"id\": \"model\", \"label\": \"F\"",
        "\"id\": \"model\", \"label\": { \"text\": \"F\", \"box\": \"none\" }", true, "\"id\": \"model\"")]
    [InlineData("\"id\": \"model\", \"label\": { \"box\": \"outline\" }",
        "\"id\": \"model\", \"label\": { \"text\": \"\", \"box\": \"outline\" }", true, "\"id\": \"model\"")]
    [InlineData("\"layout\": \"horizontal\"",
        "\"layout\": \"horizontal\", \"gap\": 0, \"mainAlign\": \"start\", \"crossAlign\": \"center\", \"padding\": 0, \"radius\": 0, \"overflow\": \"clip\", \"asCard\": false")]
    [InlineData("\"layout\": \"horizontal\", \"border\": { \"width\": 2, \"color\": \"#FF112233\" }",
        "\"layout\": \"horizontal\", \"border\": { \"width\": 2, \"color\": { \"kind\": \"solid\", \"color\": \"#FF112233\" } }",
        true, "\"layout\": \"horizontal\"")]
    [InlineData("\"layout\": \"horizontal\"",
        "\"layout\": \"horizontal\", \"border\": { \"width\": 2, \"color\": { \"kind\": \"autoContrast\", \"reference\": \"placementBackground\" } }",
        false)]
    [InlineData("\"layout\": \"horizontal\", \"separator\": \"|\"",
        "\"layout\": \"horizontal\", \"separator\": { \"kind\": \"glyph\", \"text\": \"|\" }", true,
        "\"layout\": \"horizontal\"")]
    [InlineData("\"layout\": \"horizontal\", \"separator\": { \"kind\": \"cross\", \"color\": \"#FFA6A6A6\" }",
        "\"layout\": \"horizontal\", \"separator\": { \"kind\": \"cross\", \"scale\": 0.32, \"color\": { \"kind\": \"solid\", \"color\": \"#FFA6A6A6\" } }",
        true, "\"layout\": \"horizontal\"")]
    [InlineData("\"layout\": \"horizontal\", \"separator\": { \"kind\": \"dot\", \"color\": \"#FFA6A6A6\" }",
        "\"layout\": \"horizontal\", \"separator\": { \"kind\": \"dot\", \"scale\": 0.12, \"color\": { \"kind\": \"solid\", \"color\": \"#FFA6A6A6\" } }",
        true, "\"layout\": \"horizontal\"")]
    [InlineData("[{ \"kind\": \"field\", \"field\": \"camera.model\" }]",
        "[{ \"kind\": \"field\", \"field\": \"camera.model\", \"prefix\": \"\", \"suffix\": \"\" }]")]
    [InlineData("[{ \"kind\": \"field\", \"field\": \"camera.model\" }]",
        "[\"A\", { \"kind\": \"field\", \"field\": \"camera.model\" }]", false)]
    [InlineData("[\"A\"]", "[{ \"kind\": \"literal\", \"value\": \"A\" }]", true,
        "[{ \"kind\": \"field\", \"field\": \"camera.model\" }]")]
    [InlineData("\"formatVersion\": 10,",
        "\"$schema\": \"./template.schema.json\", \"formatVersion\": 10, \"canvas\": { \"photoCornerRadius\": 0 }, \"overlays\": [], \"textStyles\": [],")]
    [InlineData(
        "\"id\": \"root\", \"layout\": \"horizontal\", \"children\": [ { \"kind\": \"logo\", \"id\": \"l\", \"source\": \"auto\" },",
        "\"id\": \"root\", \"layout\": \"horizontal\", \"children\": [ { \"kind\": \"logo\", \"id\": \"l\", \"source\": { \"kind\": \"auto\", \"prefer\": \"symbol\", \"fallback\": \"otherKind\" } },",
        true, "\"id\": \"root\", \"layout\": \"horizontal\", \"children\": [")]
    public void A_short_form_and_its_long_form_are_the_same_template(string shortForm, string longForm,
        bool same = true, string? replaces = null)
    {
        Assert.Contains(replaces ?? shortForm, Base, StringComparison.Ordinal);
        var first  = Base.Replace(replaces ?? shortForm, shortForm, StringComparison.Ordinal);
        var second = Base.Replace(replaces ?? shortForm, longForm, StringComparison.Ordinal);
        var left   = _serializer.DeserializeDefinition(first);
        var right  = _serializer.DeserializeDefinition(second);
        Assert.Equal(same, _serializer.ComputeContentHash(left) == _serializer.ComputeContentHash(right));
        // Whichever way it was written, it is saved in the same shortest text.
        if (same)
        {
            Assert.Equal(_serializer.SerializeDefinition(left), _serializer.SerializeDefinition(right));
        }
    }

    [Theory]
    [InlineData("\"layout\": \"horizontal\"", "\"layout\": \"horizontal\", \"gapp\": 4", "\"gapp\" is not a property",
        "Did you mean \"gap\"")]
    [InlineData("\"layout\": \"horizontal\"", "\"layout\": \"diagonal\"", "\"diagonal\" is not a kind",
        "\"horizontal\"")]
    [InlineData("\"layout\": \"horizontal\"", "\"layout\": \"horizontal\", \"rows\": []", "\"rows\" is not a property",
        "")]
    [InlineData("\"id\": \"bar\"", "\"id\": \"bar\", \"id\": \"again\"", "\"id\" is written twice", "")]
    [InlineData("\"id\": \"bar\"", "\"id\": \"bar\", \"inset\": { \"x\": 4, \"top\": 2 }",
        "cannot be combined with x / y", "")]
    [InlineData("\"id\": \"bar\"", "\"id\": \"bar\", \"inset\": \"4 8\"", "Expected a number", "")]
    [InlineData("\"id\": \"bar\"", "\"id\": \"bar\", \"emptyBehavior\": \"Keep\"", "\"Keep\" is not allowed here",
        "Did you mean \"keep\"")]
    [InlineData("\"id\": \"bar\"", "\"id\": \"bar\", \"styleId\": null", "null is not allowed", "")]
    [InlineData("\"id\": \"bar\"", "\"id\": \"bar\", \"background\": \"#FFFFFFFF\"", "\"background\" is not a property",
        "")]
    [InlineData("\"bottom\": {",
        "\"top\": { \"kind\": \"border\", \"thickness\": 20, \"color\": \"#FFFFFFFF\" },\n      \"bottom\": {",
        "\"color\" is not a property", "")]
    [InlineData("\"background\": \"#FFFFFFFF\",\n  \"textStyle\"", "\"background\": \"white\",\n  \"textStyle\"",
        "Expected a colour", "\"blurredPhoto\"")]
    [InlineData("\"kind\": \"text\", ", "", "\"kind\" is required", "\"container\"")]
    [InlineData("\"kind\": \"text\"", "\"kind\": \"icon\"", "\"icon\" is not a kind", "")]
    [InlineData("\"thickness\": \"content\"", "\"thickness\": \"80\"", "Expected", "\"content\"")]
    [InlineData("\"formatVersion\": 10", "\"formatVersion\": 9", "only understands 10", "")]
    [InlineData("\"field\": \"camera.model\" }", "\"field\": \"camera.model\", \"formatter\": \"date\" }", "Expected",
        "\"text\"")]
    public void A_mistake_is_reported_with_its_line_and_what_was_expected(string valid, string broken, string problem,
        string hint)
    {
        var text = Base.Replace(valid, broken, StringComparison.Ordinal);
        Assert.NotEqual(Base, text);
        var error = Assert.Throws<TemplateFormatException>(() =>
            _serializer.DeserializeDefinition(text, "sample.json"));
        Assert.Contains(problem, error.Problem, StringComparison.Ordinal);
        Assert.Contains(hint, error.Problem, StringComparison.Ordinal);
        Assert.StartsWith("sample.json(" + error.Line + "," + error.Column + "): $", error.Message,
            StringComparison.Ordinal);
        // The reported position is on the line that was changed.
        var changed = Base.Split('\n').Zip(text.Split('\n')).TakeWhile(pair => pair.First == pair.Second).Count() + 1;
        Assert.Equal(changed, error.Line);
    }

    [Fact]
    public void The_library_header_is_all_or_nothing_and_strict()
    {
        Assert.Null(_serializer.DeserializeTemplateFile(Base).Header);
        var named = Base.Replace("\"formatVersion\": 10,",
            "\"formatVersion\": 10, \"id\": \"builtin.sample\", \"name\": \"Sample\", \"previewSample\": \"default\", \"category\": \"horizontal\",",
            StringComparison.Ordinal);
        var header = _serializer.DeserializeTemplateFile(named).Header!;
        Assert.Equal(("builtin.sample", "Sample", "", "default", TemplateCategory.Horizontal),
            (header.Id, header.Name, header.Description, header.PreviewSample, header.Category!.Value));
        Assert.Empty(header.Tags);
        var partial = Base.Replace("\"formatVersion\": 10,", "\"formatVersion\": 10, \"name\": \"Sample\",",
            StringComparison.Ordinal);
        Assert.Contains("\"id\" is required",
            Assert.Throws<TemplateFormatException>(() => _serializer.DeserializeTemplateFile(partial)).Problem,
            StringComparison.Ordinal);
        var revision = named.Replace("\"category\"", "\"contentRevision\": 3, \"category\"", StringComparison.Ordinal);
        Assert.Contains("\"contentRevision\" is not a property",
            Assert.Throws<TemplateFormatException>(() => _serializer.DeserializeTemplateFile(revision)).Problem,
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_complete_example_in_the_model_contract_is_a_readable_template()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "docs", "model-contract.md")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var document = File.ReadAllText(Path.Combine(directory.FullName, "docs", "model-contract.md"));
        var section  = document[document.IndexOf("## 9.", StringComparison.Ordinal)..];
        var start    = section.IndexOf("```json", StringComparison.Ordinal) + "```json".Length;
        var example = section[start..section.IndexOf("```", start, StringComparison.Ordinal)].ReplaceLineEndings("\n")
            .Trim() + "\n";
        var file = _serializer.DeserializeTemplateFile(example, "model-contract.md");
        Assert.Equal("builtin.sample", file.Header!.Id);
        // The example is written the way the application writes it.
        Assert.Equal(example, _serializer.SerializeTemplateFile(file));
    }

    [Fact]
    public void Text_that_is_not_json_names_the_line()
    {
        var error = Assert.Throws<TemplateFormatException>(() =>
            _serializer.DeserializeDefinition("{\n  \"formatVersion\": 10,\n  // note\n}", "sample.json"));
        Assert.Equal(3, error.Line);
        Assert.Contains("not valid JSON", error.Problem, StringComparison.Ordinal);
        Assert.Throws<TemplateFormatException>(() => _serializer.DeserializeDefinition("[]"));
        Assert.Throws<TemplateFormatException>(() => _serializer.DeserializeDefinition(Base + "{}"));
    }

    [Fact]
    public void A_string_is_never_split_into_several_values()
    {
        // Text content is a list of plain strings and field objects, never a pattern to parse.
        var text = Base.Replace("[{ \"kind\": \"field\", \"field\": \"camera.model\" }]",
            "[\"{camera.model} | field\"]", StringComparison.Ordinal);
        var node = (TextNode)((ContainerNode)_serializer.DeserializeDefinition(text).InfoBars[0].Root).Children[0].Node;
        Assert.Equal("{camera.model} | field",
            Assert.IsType<LiteralSegment>(Assert.Single(node.Content.Segments)).Value);
    }

    [Fact]
    public void Random_templates_survive_writing_and_reading_and_are_written_identically_again()
    {
        var random = new Random(20261111);
        for (var round = 0; round < 300; round++)
        {
            var definition = Generate(random);
            var expected   = _serializer.ComputeContentHash(definition);
            var text       = _serializer.SerializeDefinition(definition);
            var restored   = _serializer.DeserializeDefinition(text, "random-" + round);
            Assert.Equal(expected, _serializer.ComputeContentHash(restored));
            Assert.Equal(text, _serializer.SerializeDefinition(restored));
        }
    }

    internal static TemplateDefinition Generate(Random random)
    {
        var counter = 0;
        string NextId() => "n" + counter++;
        T Pick<T>(params T[] values) => values[random.Next(values.Length)];
        bool Chance(int percent = 50) => random.Next(100) < percent;
        double Du() => Pick(0d, 1, 4, 12.5, 24, 80);
        string Colour() => Pick("#FFFFFFFF", "#FF111111", "#80445566", "#00000000");

        DesignLength Length() => Chance(75)
            ? new AbsoluteLength(Du())
            : new RelativeLength(Pick(0.1, 0.5, 1), Pick(Enum.GetValues<LengthReference>()));

        AxisSize Axis() => random.Next(4) switch
        {
            0 => new FixedAxisSize { Value = Length(), Max    = Chance(20) ? new AbsoluteLength(400) : null },
            1 => new FillAxisSize { Weight = Pick(1d, 2), Max = Chance(20) ? new AbsoluteLength(300) : null },
            2 => new ContentAxisSize
            {
                Min = new AbsoluteLength(Du()), Max = Chance() ? new AbsoluteLength(500) : null
            },
            _ => new ContentAxisSize(),
        };

        Insets Inset() => random.Next(4) switch
        {
            0 => new Insets(),
            1 => new Insets { Top = 8, Right   = 8, Bottom   = 8, Left   = 8 },
            2 => new Insets { Top = 4, Bottom  = 4, Left     = 16, Right = 16 },
            _ => new Insets { Top = Du(), Left = Du(), Right = Du() },
        };

        ForegroundSpec Fore() => Chance(70)
            ? new SolidForeground { Color            = Colour() }
            : new AutoContrastForeground { Reference = Pick(Enum.GetValues<ContrastReference>()) };

        BackgroundSpec Back() => Chance(70)
            ? new SolidBackground { Color       = Colour() }
            : new BlurredPhotoBackground { Blur = Pick(50d, 20) };

        TextStyle? Style() => Chance(60)
            ? null
            : new TextStyle
            {
                FontSize =
                    Chance() ? StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = Pick(12d, 16.5, 40) }) :
                    Chance(20) ? StyleValue<DesignFontSize>.Inherited() : null,
                Foreground = Chance() ? StyleValue<ForegroundSpec>.Explicit(Fore()) : null,
                LineHeight =
                    Chance(20)
                        ? StyleValue<LineHeight>.Explicit(new LineHeight { Multiplier = Chance() ? 1.2 : null })
                        : null,
                Alignment = Chance(20)
                    ? StyleValue<TextAlignment>.Explicit(Pick(Enum.GetValues<TextAlignment>()))
                    : null,
                Font = Chance(30)
                    ? new FontRequest
                    {
                        // A font request with nothing in it means the same as none and is not written, so one property is always set.
                        Weight   = StyleValue<int>.Explicit(Pick(400, 700)),
                        Slant    = Chance() ? StyleValue<FontSlant>.Explicit(FontSlant.Italic) : null,
                        FamilyId = Chance(30) ? StyleValue<string>.Explicit("eb-garamond") : null,
                        FallbackFamilyIds = Chance(30)
                            ? StyleValue<ImmutableArray<string>>.Explicit(["source-han-sans-sc"])
                            : null,
                    }
                    : null,
            };

        MissingValuePolicy? Missing() => random.Next(4) switch
        {
            0 => new HideNodePolicy(),
            1 => new FallbackTextPolicy { Text = "-" },
            2 => new HideSegmentPolicy(),
            _ => null,
        };

        DesignTextSegment Segment()
        {
            if (Chance(35))
            {
                return new LiteralSegment
                {
                    Value = Pick("A", "field", "literal", " · ", "#FFFFFFFF", "{camera.model}")
                };
            }

            var (field, formatter) = random.Next(5) switch
            {
                0 => (MetadataFieldNames.CameraModel, Chance() ? new TextFormatter() : (MetadataFormatter?)null),
                1 => (MetadataFieldNames.ExposureIso, new NumberFormatter { Format = Pick("G", "0.#") }),
                2 => (MetadataFieldNames.CaptureDateTimeOriginal, new DateTimeFormatter { Format = "yyyy-MM-dd" }),
                3 => (MetadataFieldNames.ExposureShutterSpeed, new ShutterSpeedFormatter { Precision = Pick(2, 3) }),
                _ => (MetadataFieldNames.LensModel, (MetadataFormatter?)null),
            };
            return new MetadataBinding
            {
                Field     = field,
                Formatter = formatter,
                Prefix    = Pick("", "f/"),
                Suffix    = Pick("", "s"),
                OnMissing = Missing()
            };
        }

        SeparatorSpec? Separator() => random.Next(5) switch
        {
            0 => new GlyphSeparator { Text  = Pick("|", "·", "line", "glyph") },
            1 => new LineSeparator { Width  = 1, Length                   = Length(), Foreground = Fore() },
            2 => new CrossSeparator { Scale = Pick(0.32, 0.4), Foreground = Fore() },
            3 => new DotSeparator { Scale   = Pick(0.12, 0.2), Foreground = Fore() },
            _ => null,
        };

        NodeSize Box(double width, double height) => new()
        {
            Width  = new FixedAxisSize { Value = new AbsoluteLength(width) },
            Height = new FixedAxisSize { Value = new AbsoluteLength(height) },
        };

        DesignNode Leaf()
        {
            DesignNode node = random.Next(3) switch
            {
                0 => new LogoNode
                {
                    NodeId = NextId(),
                    Size   = Box(64, 40),
                    Source = random.Next(3) switch
                    {
                        0 => new AutoLogoSource
                        {
                            Prefer = Pick(LogoPreference.Symbol, LogoPreference.Wordmark),
                            Fallback = Pick(AutoLogoFallback.OtherKind, AutoLogoFallback.Text,
                                AutoLogoFallback.Hide),
                        },
                        1 => new NoLogoSource(),
                        _ => new RegisteredLogoSource { AssetId = Pick("brand.nikon.symbol", "auto", "none") }
                    },
                    Tint = random.Next(3) switch
                    {
                        0 => new NoGraphicTint(), 1 => new ForegroundGraphicTint(),
                        _ => new SolidGraphicTint { Color = Colour() }
                    },
                    Opacity = Pick(1d, 0.5),
                },
                _ => new TextNode
                {
                    NodeId = NextId(),
                    Content =
                        new DesignTextContent
                        {
                            Segments  = [.. Enumerable.Range(0, random.Next(1, 4)).Select(_ => Segment())],
                            Separator = Pick("", "  ", " | ")
                        },
                    Label = Chance(30)
                        ? new TextLabel { Text = Pick("", "F", "ISO"), Box = Pick(Enum.GetValues<TextLabelBox>()) }
                        : null,
                    Size = Chance(30) ? new NodeSize { Width = Axis(), Height = Axis() } : null,
                },
            };
            return node with
            {
                DisplayName = Chance(20) ? "Name " + counter : null,
                Enabled = Chance(90),
                Visibility =
                Chance(25) ? new MetadataPresentVisibility(MetadataFieldNames.CameraModel) : new AlwaysVisible(),
                EmptyBehavior = Pick(Enum.GetValues<EmptyBehavior>()),
                TextStyle = Style(),
                StyleId = Chance(20) ? "shared" : null,
            };
        }

        DesignNode Container(int depth, bool root)
        {
            var count = random.Next(0, 4);
            var grid  = !root && Chance(25);
            var children = Enumerable.Range(0, count).Select(index => new ChildSlot
            {
                Node = depth < 2 && Chance(30) ? Container(depth + 1, false) : Leaf(),
                Layout = grid
                    ? new ChildLayout
                    {
                        Row             = 0,
                        Column          = index,
                        HorizontalAlign = Chance() ? CrossAlignment.End : null,
                        VerticalAlign   = Chance() ? CrossAlignment.Center : null
                    }
                    : new ChildLayout { AlignSelf = Chance(25) ? Pick(Enum.GetValues<CrossAlignment>()) : null },
            });
            return new ContainerNode
            {
                NodeId      = NextId(),
                DisplayName = Chance(20) ? "Group" : null,
                TextStyle   = Style(),
                Layout = grid
                    ? new GridLayout
                    {
                        Rows      = [Axis()],
                        Columns   = [.. Enumerable.Range(0, Math.Max(1, count)).Select(_ => Axis())],
                        RowGap    = Du(),
                        ColumnGap = Du()
                    }
                    : new StackLayout
                    {
                        Direction  = Pick(Enum.GetValues<StackDirection>()),
                        Gap        = Du(),
                        MainAlign  = Pick(Enum.GetValues<MainAlignment>()),
                        CrossAlign = Pick(Enum.GetValues<CrossAlignment>()),
                        Separator  = Separator(),
                    },
                AsCard     = depth == 2 && !grid && Chance(40),
                Padding    = Inset(),
                Background = Chance(25) ? new SolidBackground { Color = Colour() } : null,
                Border     = Chance(25) ? new ContainerBorder { Width = 1.5, Foreground = Fore() } : null,
                Radius     = Pick(0d, 6),
                Overflow   = Pick(Enum.GetValues<OverflowMode>()),
                Children   = [.. children],
            };
        }

        FrameEdge Edge(string id) => random.Next(3) switch
        {
            0 => new NoFrameEdge(),
            1 => new BorderFrameEdge
            {
                Thickness = Chance()
                    ? new AbsoluteLength(Du())
                    : new RelativeLength(0.05, LengthReference.PhotoWidth),
            },
            _ => new InfoBarFrameEdge
            {
                Bar = new FrameInfoBar
                {
                    Id = id,
                    Thickness =
                        Chance()
                            ? new FixedAxisSize { Value = new AbsoluteLength(Du()) }
                            : new ContentAxisSize { Min = new AbsoluteLength(Du()) },
                    Span          = PlacementSpan.Photo,
                    Inset         = Inset(),
                    EmptyBehavior = Pick(Enum.GetValues<EmptyBehavior>()),
                    TextStyle     = Style(),
                    StyleId       = Chance(20) ? "shared" : null,
                    Root          = Container(0, true),
                }
            },
        };

        var frame = new DesignFrame
        {
            Top = Edge("top"), Right = Edge("right"), Bottom = Edge("bottom"), Left = Edge("left")
        };
        var sides = new[]
            {
                (FrameSide.Top, frame.Top), (FrameSide.Right, frame.Right), (FrameSide.Bottom, frame.Bottom),
                (FrameSide.Left, frame.Left)
            }
            .Where(item => item.Item2 is InfoBarFrameEdge).Select(item => item.Item1).ToArray();
        var overlays = Enumerable.Range(0, random.Next(0, 3)).Select(index => new OverlayInfoBar
        {
            Id     = "overlay" + index,
            Root   = Container(0, true),
            Inset  = Inset(),
            Width  = Axis(),
            Height = Axis(),
            Clip   = Pick(Enum.GetValues<OverlayClip>()),
            Anchor = Pick(Enum.GetValues<OverlayAnchor>()),
            Offset = Chance() ? new DesignOffset() : new DesignOffset { X = Length(), Y = Length() },
            Reference = sides.Length != 0 && Chance(40) ? new FrameSideOverlayReference { Side = Pick(sides) }
                : Chance() ? new PhotoOverlayReference() : new CanvasOverlayReference(),
        });
        return new TemplateDefinition
        {
            FormatVersion = TemplateDocumentSerializer.DefinitionFormatVersion,
            Canvas =
                new DesignCanvas
                {
                    PhotoCornerRadius = Pick(0d, 8), WidthExpansionSide = Pick(Enum.GetValues<WidthExpansionSide>())
                },
            Background = Back(),
            RootTextStyle = new TextStyle
            {
                Font = new FontRequest
                {
                    FamilyId          = StyleValue<string>.Explicit("montserrat"),
                    Weight            = StyleValue<int>.Explicit(400),
                    Slant             = StyleValue<FontSlant>.Explicit(FontSlant.Normal),
                    FallbackFamilyIds = StyleValue<ImmutableArray<string>>.Explicit([]),
                },
                FontSize   = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = 16 }),
                LineHeight = StyleValue<LineHeight>.Explicit(new LineHeight()),
                Foreground = StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = "#FF111111" }),
            },
            TextStyles =
            [
                new SharedTextStyle
                {
                    StyleId  = "shared",
                    FontSize = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = 20 })
                }
            ],
            Formatting = new FormattingPolicy
            {
                Locale             = Pick("invariant", "zh-CN"),
                CameraModelSymbols = Chance(),
                OnMissing          = Chance() ? new HideSegmentPolicy() : new FallbackTextPolicy { Text = "?" },
            },
            Frame    = frame,
            Overlays = [.. overlays],
        };
    }
}
