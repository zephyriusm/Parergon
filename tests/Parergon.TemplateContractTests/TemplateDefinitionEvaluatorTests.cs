using System.Collections.Immutable;
using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Icons;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Xunit;
using Shared = Parergon.App.Models.Templates;

namespace Parergon.TemplateContractTests;

public sealed class TemplateDefinitionEvaluatorTests {
    private readonly TemplateDocumentSerializer _serializer = new();
    private static TemplateDefinition Source => StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
    private static TemplateCapabilities Policy => new() { FormatVersion = 2, Rules = [] };
    private static ContainerOutputContext Output => new(new RasterImageSize(3000, 2000), new RasterImageSize(1500, 1000));

    [Fact]
    public void Shared_infoBar_placements_receive_distinct_stable_appearance_ids_without_mutating_the_snapshot() {
        var definition = Source;
        definition = definition with { Placements = definition.Placements.Add(new OverlayPlacement {
            PlacementId = "overlay/appearance", InfoBarId = definition.InfoBars[0].InfoBarId,
            Width = Fixed(300), Height = Fixed(100), Reference = new PhotoOverlayReference(),
        }) };
        var snapshot = _serializer.CreateSnapshot(definition, Policy);
        var original = _serializer.SerializeSnapshot(snapshot);
        var first = Evaluator().Evaluate(snapshot, new ImageMetadata { CameraModel = "Camera" }, Output);
        var second = Evaluator().Evaluate(snapshot, new ImageMetadata { CameraModel = "Camera" }, Output);

        Assert.Equal(2, first.Document.Layout.InfoBars.Count);
        Assert.Equal(2, first.Document.Leaves.Count);
        Assert.Equal(first.Document.Leaves.Keys, second.Document.Leaves.Keys);
        Assert.Equal(2, first.Occurrences.Values.Where(value => value.NodeId == "camera-model").Select(value => value.PlacementId).Distinct().Count());
        Assert.Equal(original, _serializer.SerializeSnapshot(snapshot));
        Assert.Single(snapshot.Definition.InfoBars);
    }

    [Fact]
    public void Cascading_resolves_each_property_and_explicit_inherit_skips_the_objects_shared_declaration() {
        var definition = Source;
        var root = Root(definition);
        var child = (TextNode)root.Children[0].Node;
        var shared = new SharedTextStyle {
            StyleId = "shared", FontSize = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = 70, Unit = FontSizeUnit.Du }),
            Foreground = StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = "#FFFF0000" }),
        };
        child = child with {
            StyleId = "shared", TextStyle = new TextStyle {
                FontSize = StyleValue<DesignFontSize>.Inherited(), Foreground = StyleValue<ForegroundSpec>.Inherited(),
                Font = new FontRequest { Weight = StyleValue<int>.Explicit(700) },
            },
        };
        root = root with {
            TextStyle = new TextStyle {
                FontSize = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = 40, Unit = FontSizeUnit.Du }),
                Foreground = StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = "#FF0000FF" }),
            },
            Children = [root.Children[0] with { Node = child }],
        };
        definition = WithRoot(definition, root) with { TextStyles = [shared] };
        var result = Evaluate(definition, new ImageMetadata { CameraModel = "Camera" });
        var paint = Assert.IsType<ContainerTextPaint>(Assert.Single(result.Document.Leaves).Value);
        Assert.Equal(40, paint.FontSize.Value);
        Assert.Equal(new Shared.ArgbColor(255, 0, 0, 255), paint.Color);
        Assert.Equal(700, paint.ResolvedFont!.Weight);
        Assert.False(FontStyleSelector.IsItalic(paint.ResolvedFont));
    }

    [Fact]
    public void InfoBar_inherit_uses_the_template_root_before_the_root_container() {
        var definition = Source;
        var shared = new SharedTextStyle {
            StyleId = "bar-shared", FontSize = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = 80, Unit = FontSizeUnit.Du }),
        };
        definition = definition with {
            TextStyles = [shared], InfoBars = [definition.InfoBars[0] with {
                StyleId = shared.StyleId, TextStyle = new TextStyle { FontSize = StyleValue<DesignFontSize>.Inherited() },
            }],
        };
        var paint = Assert.IsType<ContainerTextPaint>(Assert.Single(Evaluate(definition, new ImageMetadata { CameraModel = "Camera" }).Document.Leaves).Value);
        Assert.Equal(24, paint.FontSize.Value);
    }

    [Fact]
    public void Typed_metadata_keeps_zero_joins_only_surviving_fragments_and_applies_declared_formatting() {
        var definition = WithContent(Source, new DesignTextContent {
            Separator = " | ", Segments = [
                new MetadataBinding { Field = MetadataFieldNames.CameraModel, Prefix = "Body " },
                new MetadataBinding { Field = MetadataFieldNames.ExposureIso, Prefix = "ISO " },
                new MetadataBinding { Field = MetadataFieldNames.ExposureShutterSpeed, Formatter = new ShutterSpeedFormatter { Precision = 2 }, Suffix = "s" },
                new LiteralSegment { Value = "!" },
            ],
        });
        var result = Evaluate(definition, new ImageMetadata { Iso = 0, ShutterSpeedSeconds = 0.004m });
        Assert.Equal("ISO 0 | 1/250s | !", TextPaint(result).Text);
    }

    [Fact]
    public void Explicit_locale_controls_numbers_and_dates_instead_of_current_ui_preferences() {
        var definition = WithContent(Source, new DesignTextContent {
            Separator = " / ", Segments = [
                new MetadataBinding { Field = MetadataFieldNames.ExposureFocalLength, Formatter = new NumberFormatter { Format = "0.00", Unit = "mm" } },
                new MetadataBinding { Field = MetadataFieldNames.CaptureDateTimeOriginal, Formatter = new DateTimeFormatter { Format = "dd MMMM yyyy" } },
            ],
        });
        definition = definition with { Formatting = definition.Formatting with { Locale = "fr-FR" } };
        Assert.Equal("12,50mm / 28 octobre 2026", TextPaint(Evaluate(definition,
            new ImageMetadata { FocalLengthMillimeters = 12.5, DateTimeOriginal = new DateTime(2026, 10, 28) })).Text);
    }

    [Fact]
    public void A_later_metadata_error_has_priority_over_an_earlier_hide_node_missing_result() {
        var definition = WithContent(Source, new DesignTextContent { Segments = [
            new MetadataBinding { Field = MetadataFieldNames.CameraModel, OnMissing = new HideNodePolicy() },
            new MetadataBinding { Field = MetadataFieldNames.GpsLatitude },
        ] });
        var error = Assert.Throws<ContainerLayoutException>(() => Evaluate(definition, new ImageMetadata { GpsLatitude = double.NaN }));
        Assert.Contains("segments[1].field", error.Path);
    }

    [Fact]
    public void Visibility_uses_raw_presence_before_fallback_and_does_not_treat_zero_as_missing() {
        var definition = WithContent(Source, new DesignTextContent { Segments = [
            new MetadataBinding { Field = MetadataFieldNames.CameraModel, OnMissing = new FallbackTextPolicy { Text = "Unknown" } },
        ] });
        var root = Root(definition);
        var child = root.Children[0].Node with { Visibility = new MetadataPresentVisibility(MetadataFieldNames.ExposureCompensation) };
        definition = WithRoot(definition, root with { Children = [root.Children[0] with { Node = child }] });
        Assert.Empty(Evaluate(definition, new ImageMetadata()).Document.Leaves);
        Assert.Equal("Unknown", TextPaint(Evaluate(definition, new ImageMetadata { ExposureCompensation = 0 })).Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Disabled_or_invisible_subtrees_do_not_resolve_resources_or_content(bool invisible) {
        var definition = Source;
        definition = definition with {
            RootTextStyle = definition.RootTextStyle with { Font = definition.RootTextStyle.Font! with { FamilyId = StyleValue<string>.Explicit("absent-family") } },
        };
        var root = Root(definition) with {
            Enabled = invisible,
            Visibility = invisible ? new MetadataPresentVisibility(MetadataFieldNames.CameraMake) : new AlwaysVisible(),
        };
        definition = WithRoot(definition, root);
        Assert.Empty(Evaluate(definition, new ImageMetadata { GpsLatitude = double.NaN }).Document.Leaves);
    }

    [Fact]
    public void Unplaced_infoBars_do_not_resolve_their_declared_missing_resources() {
        var definition = Source;
        var unused = definition.InfoBars[0] with { InfoBarId = "unused", Root = Root(definition) with {
            NodeId = "unused-root", TextStyle = new TextStyle { Font = new FontRequest { FamilyId = StyleValue<string>.Explicit("absent-family") } },
            Children = [new ChildSlot { Node = new TextNode { NodeId = "unused-text", Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "Missing font" }] } } }],
        } };
        definition = definition with { InfoBars = definition.InfoBars.Add(unused) };
        Assert.Single(Evaluate(definition, new ImageMetadata { CameraModel = "Camera" }).Document.Leaves);
    }

    [Fact]
    public void Primary_fonts_require_an_exact_registered_weight_and_declared_glyph_fallbacks_keep_their_order() {
        var definition = Source;
        definition = definition with { RootTextStyle = definition.RootTextStyle with {
            Font = definition.RootTextStyle.Font! with {
                FallbackFamilyIds = StyleValue<ImmutableArray<string>>.Explicit(["source-han-sans-sc", "noto-sans-math"]),
            },
        } };
        var paint = TextPaint(Evaluate(definition, new ImageMetadata { CameraModel = "Camera" }));
        Assert.Contains("SourceHanSans", paint.FontFallbacks!.Chinese[0].FontPath);
        Assert.Contains("NotoSansMath", paint.FontFallbacks.Chinese[1].FontPath);
        Assert.All(paint.FontFallbacks.Chinese, fallback => { Assert.False(fallback.SyntheticBold); Assert.False(fallback.SyntheticItalic); });
        definition = definition with { RootTextStyle = definition.RootTextStyle with {
            Font = definition.RootTextStyle.Font! with { Weight = StyleValue<int>.Explicit(450) },
        } };
        Assert.Contains("exactly matches", Assert.Throws<ContainerLayoutException>(() => Evaluate(definition,
            new ImageMetadata { CameraModel = "Camera" })).Message);
    }

    [Fact]
    public void Logo_none_is_removed_even_when_its_empty_policy_is_keep_and_icon_resources_are_resolved_separately() {
        var definition = Source;
        var root = Root(definition);
        definition = WithRoot(definition, root with { Children = [
            new ChildSlot { Node = new LogoNode { NodeId = "no-logo", Source = new NoLogoSource(), EmptyBehavior = EmptyBehavior.Keep,
                Visibility = new MetadataPresentVisibility(MetadataFieldNames.GpsLatitude), Size = new NodeSize { Width = Fixed(64), Height = Fixed(64) } } },
            new ChildSlot { Node = new IconNode { NodeId = "icon", AssetId = "icon.camera.aperture", Size = new NodeSize { Width = Fixed(40) }, Opacity = 0.5, Tint = new SolidGraphicTint { Color = "#FF112233" } } },
        ] });
        var result = Evaluate(definition, new ImageMetadata { GpsLatitude = double.NaN });
        var graphic = Assert.IsType<ContainerGraphicPaint>(Assert.Single(result.Document.Leaves).Value);
        Assert.Equal("icon.camera.aperture", graphic.ResolvedResource!.AssetId);
        Assert.Equal(0.5, graphic.Opacity);
        Assert.Equal(new Shared.ArgbColor(255, 17, 34, 51), graphic.TintColor);
        var evaluated = result.Document.Layout.InfoBars[0].Root;
        Assert.False(evaluated.Children[0].Node.Visible);
        Assert.NotNull(Assert.IsType<LayoutLeaf>(evaluated.Children[1].Node).IntrinsicAspectRatio);
    }

    [Fact]
    public void Paint_intent_preserves_relative_bounds_grid_gaps_line_lengths_and_deferred_auto_contrast() {
        var definition = Source;
        var root = Root(definition);
        var first = (TextNode)root.Children[0].Node;
        root = root with {
            Layout = new StackLayout { Direction = StackDirection.Horizontal, Separator = new LineSeparator {
                Width = 2, Length = new RelativeLength(0.5, LengthReference.ParentHeight),
                Foreground = new AutoContrastForeground { Reference = ContrastReference.PlacementBackground },
            } },
            Children = [root.Children[0] with { Node = first with { Size = new NodeSize {
                Width = new ContentAxisSize { Min = new RelativeLength(0.1, LengthReference.PhotoWidth) },
            } } }, new ChildSlot { Node = first with { NodeId = "second-text" } }],
        };
        definition = WithRoot(definition, root) with { Frame = definition.Frame with {
            Top = new BorderFrameEdge { Thickness = new AbsoluteLength(12), Color = "#FF123456" },
        } };
        var result = Evaluate(definition, new ImageMetadata { CameraModel = "Camera" });
        var mapped = result.Document.Layout.InfoBars[0].Root;
        Assert.Equal(LayoutLengthReference.PhotoWidth, mapped.Children[0].Width.MinimumLength!.Reference);
        Assert.Equal(LayoutLengthReference.ParentHeight, mapped.Separator!.CrossLength!.Reference);
        Assert.Equal(0.5, mapped.Separator.CrossLength.Value);
        Assert.Equal(ContrastReference.PlacementBackground, result.AutomaticForegrounds[mapped.Id].Reference);
        Assert.Equal(new Shared.ArgbColor(255, 18, 52, 86), result.Document.FrameColors[Shared.CanvasSide.Top]);
    }

    [Fact]
    public void Classic_brand_group_draws_its_separator_only_once_the_second_logo_is_chosen() {
        var classic = _serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera", "template.json")));
        var metadata = new ImageMetadata { CameraMake = "SONY", CameraModel = "ILCE-7M4" };
        TemplateEvaluationResult Run(LogoSourceSpec secondary, SeparatorSpec? separator = null) {
            var definition = classic with { InfoBars = [.. classic.InfoBars.Select(bar => bar with { Root = Rewrite(bar.Root, secondary, separator) })] };
            return Evaluator().Evaluate(_serializer.CreateSnapshot(definition, Policy), metadata, Output);
        }
        static IEnumerable<string> Ids(TemplateEvaluationResult result, string nodeId) =>
            result.Occurrences.Where(pair => pair.Value.NodeId == nodeId).Select(pair => pair.Key);

        // Out of the box Logo 2 is "none": it is removed before layout, so no separator and no extra gap.
        var single = Run(new NoLogoSource());
        Assert.DoesNotContain(Ids(single, "camera-brand"), single.Document.GlyphSeparators.ContainsKey);
        Assert.Single(Ids(single, "camera-logo"));

        var pair = Run(new RegisteredLogoSource { AssetId = "brand.zeiss" });
        var group = Assert.Single(Ids(pair, "camera-brand"));
        Assert.Equal("|", pair.Document.GlyphSeparators[group].Text);
        Assert.Contains(Ids(pair, "camera-logo-secondary"), pair.Document.Leaves.ContainsKey);

        // Plain space is a zero-width line: the gap stays, nothing is drawn in it.
        var spaced = Run(new RegisteredLogoSource { AssetId = "brand.zeiss" }, new LineSeparator {
            Width = 0, Length = new AbsoluteLength(0), Foreground = new SolidForeground { Color = "#00000000" },
        });
        group = Assert.Single(Ids(spaced, "camera-brand"));
        Assert.False(spaced.Document.GlyphSeparators.ContainsKey(group));
        Assert.True(spaced.Document.SeparatorColors.ContainsKey(group));
    }

    private static DesignNode Rewrite(DesignNode node, LogoSourceSpec secondary, SeparatorSpec? separator) => node switch {
        LogoNode logo when logo.NodeId == "camera-logo-secondary" => logo with { Source = secondary },
        ContainerNode container => container with {
            Layout = container.NodeId == "camera-brand" && separator is not null && container.Layout is StackLayout stack ? stack with { Separator = separator } : container.Layout,
            Children = [.. container.Children.Select(child => child with { Node = Rewrite(child.Node, secondary, separator) })],
        },
        _ => node,
    };

    [Fact]
    public void Glyph_separators_carry_strict_font_and_measured_shape_while_schema_and_hash_remain_required() {
        var definition = Source;
        var root = Root(definition);
        definition = WithRoot(definition, root with {
            Layout = new StackLayout { Direction = StackDirection.Horizontal, Separator = new GlyphSeparator { Text = "|" } },
            Children = [root.Children[0], new ChildSlot { Node = root.Children[0].Node with { NodeId = "second-text" } }],
        });
        var snapshot = _serializer.CreateSnapshot(definition, Policy);
        var result = Evaluator().Evaluate(snapshot, new ImageMetadata { CameraModel = "Camera" }, Output);
        Assert.Single(result.Document.GlyphSeparators);
        Assert.NotNull(Assert.Single(result.Document.GlyphSeparators).Value.ResolvedFont);
        Assert.True(result.Document.Layout.InfoBars[0].Root.Separator!.NaturalMainSize > 0);
        Assert.Throws<JsonException>(() => Evaluator().Evaluate(snapshot with { ContentHash = new string('0', 64) }, new ImageMetadata(), Output));
    }

    [Fact]
    public void A_metadata_backend_error_is_only_queried_by_actual_bindings_and_does_not_erase_an_explicit_value() {
        var metadata = new ImageMetadata { ReadError = "ExifTool unavailable" };
        var error = Assert.Throws<ContainerLayoutException>(() => Evaluate(Source, metadata));
        Assert.Contains("ExifTool unavailable", error.Message);
        var literal = WithContent(Source, new DesignTextContent { Segments = [new LiteralSegment { Value = "Static design" }] });
        literal = literal with { Formatting = literal.Formatting with { CameraModelSymbols = true } };
        Assert.Equal("Static design", TextPaint(Evaluate(literal, metadata)).Text);
        Assert.Equal("Manual override", TextPaint(Evaluate(Source,
            new ImageMetadata { CameraModel = "Manual override", ReadError = "ExifTool unavailable" })).Text);
    }

    [Fact]
    public void Visibility_auto_logo_and_camera_symbol_policy_report_requested_metadata_read_errors() {
        var metadata = new ImageMetadata { ReadError = "ExifTool unavailable" };
        var definition = WithContent(Source, new DesignTextContent { Segments = [new LiteralSegment { Value = "Static" }] });
        var root = Root(definition);
        definition = WithRoot(definition, root with { Visibility = new MetadataPresentVisibility(MetadataFieldNames.CameraMake) });
        Assert.Contains("visibility.field", Assert.Throws<ContainerLayoutException>(() => Evaluate(definition, metadata)).Path);

        definition = WithRoot(Source, Root(Source) with { Children = [new ChildSlot { Node = new LogoNode {
            NodeId = "automatic-logo", Source = new AutoLogoSource(), Size = new NodeSize { Width = Fixed(64), Height = Fixed(64) },
        } }] });
        Assert.Contains("source.camera.make", Assert.Throws<ContainerLayoutException>(() => Evaluate(definition, metadata)).Path);

        definition = Source;
        definition = definition with { Formatting = definition.Formatting with { CameraModelSymbols = true } };
        var overriddenModel = new ImageMetadata { CameraModel = "Z6", ReadError = "ExifTool unavailable" };
        Assert.Contains("camera.make", Assert.Throws<ContainerLayoutException>(() => Evaluate(definition, overriddenModel)).Path);
        Assert.Equal("ℤ 6", TextPaint(Evaluate(definition, new ImageMetadata {
            CameraMake = "NIKON", CameraModel = "Z6", ReadError = "ExifTool unavailable",
        })).Text);
    }

    [Fact]
    public void Participating_pt_text_requires_explicit_ppi_and_local_blur_reports_a_context_diagnostic() {
        var definition = Source;
        definition = definition with { RootTextStyle = definition.RootTextStyle with {
            FontSize = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = 12, Unit = FontSizeUnit.Pt }),
        } };
        Assert.Contains("PPI", Assert.Throws<ContainerLayoutException>(() => Evaluate(definition, new ImageMetadata { CameraModel = "Camera" })).Message);
        var result = Evaluator().Evaluate(_serializer.CreateSnapshot(definition, Policy), new ImageMetadata { CameraModel = "Camera" },
            new ContainerOutputContext(new RasterImageSize(3000, 2000), new RasterImageSize(1500, 1000), 300));
        Assert.Equal(ContainerFontSizeUnit.Pt, TextPaint(result).FontSize.Unit);
        definition = Source;
        definition = definition with { InfoBars = [definition.InfoBars[0] with { Background = new BlurredPhotoBackground() }] };
        Assert.Contains("background", Assert.Throws<ContainerLayoutException>(() => Evaluate(definition, new ImageMetadata { CameraModel = "Camera" })).Path);
    }

    private TemplateDefinitionEvaluator Evaluator() => new(_serializer, new FontRegistry(), new LogoRegistry(), new IconRegistry(), new Measurement());
    private TemplateEvaluationResult Evaluate(TemplateDefinition definition, ImageMetadata metadata) => Evaluator().Evaluate(_serializer.CreateSnapshot(definition, Policy), metadata, Output);
    private static ContainerTextPaint TextPaint(TemplateEvaluationResult result) => Assert.IsType<ContainerTextPaint>(Assert.Single(result.Document.Leaves).Value);
    private static ContainerNode Root(TemplateDefinition definition) => (ContainerNode)definition.InfoBars[0].Root;
    private static TemplateDefinition WithRoot(TemplateDefinition definition, ContainerNode root) => definition with { InfoBars = definition.InfoBars.SetItem(0, definition.InfoBars[0] with { Root = root }) };
    private static TemplateDefinition WithContent(TemplateDefinition definition, DesignTextContent content) {
        var root = Root(definition);
        return WithRoot(definition, root with { Children = [root.Children[0] with { Node = ((TextNode)root.Children[0].Node) with { Content = content } }] });
    }
    private static FixedAxisSize Fixed(double value) => new() { Value = new AbsoluteLength(value) };
    private sealed class Measurement : ITextMeasurementService {
        public TextMeasurement Measure(string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
            bool syntheticItalic = false, bool syntheticBold = false, NativeFontFallbacks? fontFallbacks = null) =>
            new(fontSizePx * text.Length / 2, fontSizePx * 0.8, -fontSizePx * 0.2, fontSizePx, (uint)text.Length,
                new TextInkBounds(true, 0, -fontSizePx * 0.8, fontSizePx * text.Length / 2, fontSizePx * 0.2));
    }
}
