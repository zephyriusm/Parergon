using System.Collections.Immutable;
using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Xunit;
using Shared = Parergon.App.Models.Templates;

namespace Parergon.TemplateContractTests;

public sealed class TemplateDefinitionEvaluatorTests
{
    private readonly TemplateDocumentSerializer _serializer = new();
    private static   TemplateDefinition Source => StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;

    private static ContainerOutputContext Output =>
        new(new RasterImageSize(3000, 2000), new RasterImageSize(1500, 1000));

    [Fact]
    public void Each_infoBar_receives_stable_appearance_ids_without_mutating_the_snapshot()
    {
        var definition = Source;
        definition = definition with
        {
            Overlays = definition.Overlays.Add(new OverlayInfoBar
            {
                Id        = "overlay/appearance",
                Width     = Fixed(300),
                Height    = Fixed(100),
                Reference = new PhotoOverlayReference(),
                Root = new ContainerNode
                {
                    NodeId = "overlay-root",
                    Layout = new StackLayout { Direction = StackDirection.Horizontal },
                    Children =
                    [
                        new ChildSlot
                        {
                            Node = new TextNode
                            {
                                NodeId = "overlay-text",
                                Content = new DesignTextContent
                                {
                                    Segments = [new LiteralSegment { Value = "Overlay" }]
                                }
                            }
                        }
                    ]
                },
            })
        };
        var snapshot = _serializer.CreateSnapshot(definition);
        var original = _serializer.SerializeSnapshot(snapshot);
        var first    = Evaluator().Evaluate(snapshot, new ImageMetadata { CameraModel = "Camera" }, Output);
        var second   = Evaluator().Evaluate(snapshot, new ImageMetadata { CameraModel = "Camera" }, Output);

        Assert.Equal(2, first.Document.Layout.InfoBars.Count);
        Assert.Equal(2, first.Document.Leaves.Count);
        Assert.Equal(first.Document.Leaves.Keys, second.Document.Leaves.Keys);
        Assert.Equal("overlay/appearance",
            first.Occurrences.Values.Single(value => value.NodeId == "overlay-text").InfoBarId);
        Assert.Equal(original, _serializer.SerializeSnapshot(snapshot));
        Assert.Equal(2, snapshot.Definition.InfoBars.Length);
    }

    [Fact]
    public void Cascading_resolves_each_property_and_explicit_inherit_skips_the_objects_shared_declaration()
    {
        var definition = Source;
        var root       = Root(definition);
        var child      = (TextNode)root.Children[0].Node;
        var shared = new SharedTextStyle
        {
            StyleId    = "shared",
            FontSize   = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value  = 70 }),
            Foreground = StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = "#FFFF0000" }),
        };
        child = child with
        {
            StyleId = "shared",
            TextStyle = new TextStyle
            {
                FontSize   = StyleValue<DesignFontSize>.Inherited(),
                Foreground = StyleValue<ForegroundSpec>.Inherited(),
                Font       = new FontRequest { Weight = StyleValue<int>.Explicit(700) },
            },
        };
        root = root with
        {
            TextStyle = new TextStyle
            {
                FontSize   = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value  = 40 }),
                Foreground = StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = "#FF0000FF" }),
            },
            Children = [root.Children[0] with { Node = child }],
        };
        definition = WithRoot(definition, root) with { TextStyles = [shared] };
        var result = Evaluate(definition, new ImageMetadata { CameraModel = "Camera" });
        var paint  = Assert.IsType<ContainerTextPaint>(Assert.Single(result.Document.Leaves).Value);
        Assert.Equal(40, paint.FontSize.Value);
        Assert.Equal(new Shared.ArgbColor(255, 0, 0, 255), paint.Color);
        Assert.Equal(700, paint.ResolvedFont!.Weight);
        Assert.False(FontStyleSelector.IsItalic(paint.ResolvedFont));
    }

    [Fact]
    public void InfoBar_inherit_uses_the_template_root_before_the_root_container()
    {
        var definition = Source;
        var shared = new SharedTextStyle
        {
            StyleId  = "bar-shared",
            FontSize = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = 80 }),
        };
        definition = definition with
        {
            TextStyles = [shared],
            InfoBars =
            [
                definition.InfoBars[0] with
                {
                    StyleId = shared.StyleId,
                    TextStyle = new TextStyle { FontSize = StyleValue<DesignFontSize>.Inherited() },
                }
            ],
        };
        var paint = Assert.IsType<ContainerTextPaint>(Assert
            .Single(Evaluate(definition, new ImageMetadata { CameraModel = "Camera" }).Document.Leaves).Value);
        Assert.Equal(24, paint.FontSize.Value);
    }

    [Fact]
    public void Typed_metadata_keeps_zero_joins_only_surviving_fragments_and_applies_declared_formatting()
    {
        var definition = WithContent(Source, new DesignTextContent
        {
            Separator = " | ",
            Segments =
            [
                new MetadataBinding { Field = MetadataFieldNames.CameraModel, Prefix = "Body " },
                new MetadataBinding { Field = MetadataFieldNames.ExposureIso, Prefix = "ISO " },
                new MetadataBinding
                {
                    Field     = MetadataFieldNames.ExposureShutterSpeed,
                    Formatter = new ShutterSpeedFormatter { Precision = 2 },
                    Suffix    = "s"
                },
                new LiteralSegment { Value = "!" },
            ],
        });
        var result = Evaluate(definition, new ImageMetadata { Iso = 0, ShutterSpeedSeconds = 0.004m });
        Assert.Equal("ISO 0 | 1/250s | !", TextPaint(result).Text);
    }

    [Fact]
    public void Explicit_locale_controls_numbers_and_dates_instead_of_current_ui_preferences()
    {
        var definition = WithContent(Source, new DesignTextContent
        {
            Separator = " / ",
            Segments =
            [
                new MetadataBinding
                {
                    Field     = MetadataFieldNames.ExposureFocalLength,
                    Formatter = new NumberFormatter { Format = "0.00", Unit = "mm" }
                },
                new MetadataBinding
                {
                    Field     = MetadataFieldNames.CaptureDateTimeOriginal,
                    Formatter = new DateTimeFormatter { Format = "dd MMMM yyyy" }
                },
            ],
        });
        definition = definition with { Formatting = definition.Formatting with { Locale = "fr-FR" } };
        Assert.Equal("12,50mm / 28 octobre 2026", TextPaint(Evaluate(definition,
            new ImageMetadata { FocalLengthMillimeters = 12.5, DateTimeOriginal = new DateTime(2026, 10, 28) })).Text);
    }

    [Fact]
    public void A_later_metadata_error_has_priority_over_an_earlier_hide_node_missing_result()
    {
        var definition = WithContent(Source, new DesignTextContent
        {
            Segments =
            [
                new MetadataBinding { Field = MetadataFieldNames.CameraModel, OnMissing = new HideNodePolicy() },
                new MetadataBinding { Field = MetadataFieldNames.GpsLatitude },
            ]
        });
        var error = Assert.Throws<ContainerLayoutException>(() =>
            Evaluate(definition, new ImageMetadata { GpsLatitude = double.NaN }));
        Assert.Contains("segments[1].field", error.Path);
    }

    [Fact]
    public void Visibility_uses_raw_presence_before_fallback_and_does_not_treat_zero_as_missing()
    {
        var definition = WithContent(Source, new DesignTextContent
        {
            Segments =
            [
                new MetadataBinding
                {
                    Field = MetadataFieldNames.CameraModel, OnMissing = new FallbackTextPolicy { Text = "Unknown" }
                },
            ]
        });
        var root = Root(definition);
        var child = root.Children[0].Node with
        {
            Visibility = new MetadataPresentVisibility(MetadataFieldNames.ExposureCompensation)
        };
        definition = WithRoot(definition, root with { Children = [root.Children[0] with { Node = child }] });
        Assert.Empty(Evaluate(definition, new ImageMetadata()).Document.Leaves);
        Assert.Equal("Unknown", TextPaint(Evaluate(definition, new ImageMetadata { ExposureCompensation = 0 })).Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Disabled_or_invisible_subtrees_do_not_resolve_resources_or_content(bool invisible)
    {
        var definition = Source;
        definition = definition with
        {
            RootTextStyle = definition.RootTextStyle with
            {
                Font = definition.RootTextStyle.Font! with
                {
                    FamilyId = StyleValue<string>.Explicit("absent-family")
                }
            },
        };
        var root = Root(definition) with
        {
            Enabled = invisible,
            Visibility =
            invisible ? new MetadataPresentVisibility(MetadataFieldNames.CameraMake) : new AlwaysVisible(),
        };
        definition = WithRoot(definition, root);
        Assert.Empty(Evaluate(definition, new ImageMetadata { GpsLatitude = double.NaN }).Document.Leaves);
    }

    [Fact]
    public void A_weight_or_slant_a_family_lacks_is_met_by_its_nearest_face_and_synthetic_styling()
    {
        var definition = Source;

        TemplateDefinition With(string family, int weight, FontSlant slant) => definition with
        {
            RootTextStyle = definition.RootTextStyle with
            {
                Font = definition.RootTextStyle.Font! with
                {
                    FamilyId = StyleValue<string>.Explicit(family),
                    Weight = StyleValue<int>.Explicit(weight),
                    Slant = StyleValue<FontSlant>.Explicit(slant),
                    FallbackFamilyIds =
                    StyleValue<ImmutableArray<string>>.Explicit(["source-han-sans-sc", "noto-sans-math"]),
                },
            }
        };

        ContainerTextPaint Paint(string family, int weight, FontSlant slant = FontSlant.Normal) =>
            TextPaint(Evaluate(With(family, weight, slant), new ImageMetadata { CameraModel = "Camera" }));

        // Declared fallbacks keep their order, and a regular request adds nothing.
        var regular = Paint("montserrat", 400);
        Assert.Equal("font.montserrat.regular", regular.ResolvedFont!.Id);
        Assert.False(regular.SyntheticBold || regular.SyntheticItalic);
        Assert.Contains("SourceHanSans", regular.FontFallbacks!.Chinese[0].FontPath);
        Assert.Contains("NotoSansMath", regular.FontFallbacks.Chinese[1].FontPath);
        Assert.All(regular.FontFallbacks.Chinese, fallback =>
        {
            Assert.False(fallback.SyntheticBold);
            Assert.False(fallback.SyntheticItalic);
        });

        // Any number is one of four tiers: 450 is regular and 800 is bold.
        Assert.Equal("font.montserrat.regular", Paint("montserrat", 450).ResolvedFont!.Id);
        Assert.Equal("font.montserrat.bold", Paint("montserrat", 800).ResolvedFont!.Id);

        // Each fallback family meets the request its own way: a real bold face, or its regular face thickened.
        var bold = Paint("montserrat", 700);
        Assert.False(bold.SyntheticBold);
        Assert.False(bold.FontFallbacks!.Chinese[0].SyntheticBold);
        Assert.True(bold.FontFallbacks.Chinese[1].SyntheticBold);

        // The other heavy face comes before a synthesized one; a family with neither thickens its regular face.
        var semibold = Paint("pingfang-sc", 700);
        Assert.Equal("font.pingfang-sc.semibold", semibold.ResolvedFont!.Id);
        Assert.False(semibold.SyntheticBold);
        var synthesized = Paint("italianno", 600);
        Assert.Equal("font.italianno.regular", synthesized.ResolvedFont!.Id);
        Assert.True(synthesized.SyntheticBold);

        // Light cannot be synthesized and falls back to regular.
        var light = Paint("pingfang-sc", 300);
        Assert.Equal("font.pingfang-sc.regular", light.ResolvedFont!.Id);
        Assert.False(light.SyntheticBold);

        // A real italic is used where there is one; otherwise the upright face is slanted.
        var italic = Paint("montserrat", 700, FontSlant.Italic);
        Assert.Equal("font.montserrat.bold-italic", italic.ResolvedFont!.Id);
        Assert.False(italic.SyntheticItalic);
        Assert.True(italic.FontFallbacks!.Chinese[0].SyntheticItalic);
        var slanted = Paint("pingfang-sc", 400, FontSlant.Italic);
        Assert.Equal("font.pingfang-sc.regular", slanted.ResolvedFont!.Id);
        Assert.True(slanted.SyntheticItalic);

        // Only a family with no usable face is an error.
        Assert.Contains("belongs to family 'absent-family'", Assert.Throws<ContainerLayoutException>(() =>
                Evaluate(With("absent-family", 400, FontSlant.Normal), new ImageMetadata { CameraModel = "Camera" }))
            .Message);
    }

    [Fact]
    public void
        Logo_none_is_removed_even_when_its_empty_policy_is_keep_and_a_registered_logo_keeps_its_tint_and_opacity()
    {
        var definition = Source;
        var root       = Root(definition);
        definition = WithRoot(definition, root with
        {
            Children =
            [
                new ChildSlot
                {
                    Node = new LogoNode
                    {
                        NodeId        = "no-logo",
                        Source        = new NoLogoSource(),
                        EmptyBehavior = EmptyBehavior.Keep,
                        Visibility    = new MetadataPresentVisibility(MetadataFieldNames.GpsLatitude),
                        Size          = new NodeSize { Width = Fixed(64), Height = Fixed(64) }
                    }
                },
                new ChildSlot
                {
                    Node = new LogoNode
                    {
                        NodeId  = "mark",
                        Source  = new RegisteredLogoSource { AssetId = "brand.zeiss.symbol" },
                        Size    = new NodeSize { Width               = Fixed(40) },
                        Opacity = 0.5,
                        Tint    = new SolidGraphicTint { Color = "#FF112233" }
                    }
                },
            ]
        });
        var result  = Evaluate(definition, new ImageMetadata { GpsLatitude = double.NaN });
        var graphic = Assert.IsType<ContainerGraphicPaint>(Assert.Single(result.Document.Leaves).Value);
        Assert.Equal("brand.zeiss.symbol", graphic.ResolvedResource!.AssetId);
        Assert.Equal(0.5, graphic.Opacity);
        Assert.Equal(new Shared.ArgbColor(255, 17, 34, 51), graphic.TintColor);
        var evaluated = result.Document.Layout.InfoBars[0].Root;
        Assert.False(evaluated.Children[0].Node.Visible);
        Assert.NotNull(Assert.IsType<LayoutLeaf>(evaluated.Children[1].Node).IntrinsicAspectRatio);
    }

    [Fact]
    public void Paint_intent_preserves_relative_bounds_grid_gaps_line_lengths_and_deferred_auto_contrast()
    {
        var definition = Source;
        var root       = Root(definition);
        var first      = (TextNode)root.Children[0].Node;
        root = root with
        {
            Layout = new StackLayout
            {
                Direction = StackDirection.Horizontal,
                Separator = new LineSeparator
                {
                    Width  = 2,
                    Length = new RelativeLength(0.5, LengthReference.ParentHeight),
                    Foreground =
                        new AutoContrastForeground { Reference = ContrastReference.PlacementBackground },
                }
            },
            Children =
            [
                root.Children[0] with
                {
                    Node = first with
                    {
                        Size = new NodeSize
                        {
                            Width = new ContentAxisSize
                            {
                                Min = new RelativeLength(0.1, LengthReference.PhotoWidth)
                            },
                        }
                    }
                },
                new ChildSlot { Node = first with { NodeId = "second-text" } }
            ],
        };
        // The InfoBar lives in the frame, so the border is added to the frame that already holds the new root.
        definition = WithRoot(definition, root);
        definition = definition with
        {
            Frame = definition.Frame with { Top = new BorderFrameEdge { Thickness = new AbsoluteLength(12) }, }
        };
        var result = Evaluate(definition, new ImageMetadata { CameraModel = "Camera" });
        var mapped = result.Document.Layout.InfoBars[0].Root;
        Assert.Equal(LayoutLengthReference.PhotoWidth, mapped.Children[0].Width.MinimumLength!.Reference);
        Assert.Equal(LayoutLengthReference.ParentHeight, mapped.Separator!.CrossLength!.Reference);
        Assert.Equal(0.5, mapped.Separator.CrossLength.Value);
        Assert.Equal(ContrastReference.PlacementBackground, result.AutomaticForegrounds[mapped.Id].Reference);
        Assert.Equal(Shared.FrameSideType.Border, result.Document.Layout.Frame.Top.Kind);
        Assert.Equal(12d, result.Document.Layout.Frame.Top.Thickness!.Value);
    }

    [Fact]
    public void Classic_brand_group_draws_its_separator_only_once_the_second_logo_is_chosen()
    {
        var classic = _serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
            "templates", "classic_camera", "template.json")));
        var metadata = new ImageMetadata
        {
            CameraMake             = "SONY",
            CameraModel            = "ILCE-7M4",
            FocalLengthMillimeters = 50,
            Aperture               = 2.8,
            ShutterSpeedSeconds    = 0.01m,
            Iso                    = 100,
        };

        TemplateEvaluationResult Run(LogoSourceSpec secondary, SeparatorSpec? separator = null)
        {
            var definition = classic with
            {
                InfoBars =
                [
                    .. classic.InfoBars.Select(bar => bar with { Root = Rewrite(bar.Root, secondary, separator) })
                ]
            };
            return Evaluator().Evaluate(_serializer.CreateSnapshot(definition), metadata, Output);
        }

        static IEnumerable<string> Ids(TemplateEvaluationResult result, string nodeId) =>
            result.Occurrences.Where(pair => pair.Value.NodeId == nodeId).Select(pair => pair.Key);

        // Out of the box Logo 2 is "none": both classic-brand and classic-capture suppress their separators.
        var single = Run(new NoLogoSource());
        Assert.DoesNotContain(Ids(single, "classic-brand"), single.Document.SeparatorColors.ContainsKey);
        Assert.Single(Ids(single, "classic-logo"));
        Assert.Contains(Ids(single, "classic-capture"),
            id => Assert.IsType<LayoutContainer>(FindLayout(single.Document.Layout.InfoBars[0].Root, id))
                .Separator is not null);

        // When both primary and secondary logos are "none", classic-capture has no orphan divider left behind.
        var noLogo = Evaluator().Evaluate(_serializer.CreateSnapshot(classic with
        {
            InfoBars =
            [
                .. classic.InfoBars.Select(bar => bar with
                {
                    Root = RewriteLogos(bar.Root, new NoLogoSource(), new NoLogoSource())
                })
            ]
        }), metadata, Output);
        Assert.DoesNotContain(Ids(noLogo, "classic-capture"), noLogo.Document.SeparatorColors.ContainsKey);

        var pair  = Run(new RegisteredLogoSource { AssetId = "brand.zeiss.symbol" });
        var group = Assert.Single(Ids(pair, "classic-brand"));
        Assert.Equal(LayoutSeparatorKind.Line, pair.Document.SeparatorKinds[group]);
        Assert.True(pair.Document.SeparatorColors.ContainsKey(group));
        Assert.Contains(Ids(pair, "classic-logo-secondary"), pair.Document.Leaves.ContainsKey);

        var crossed = Run(new RegisteredLogoSource { AssetId = "brand.zeiss.symbol" },
            new CrossSeparator { Foreground                  = new SolidForeground { Color = "#FF888888" } });
        group = Assert.Single(Ids(crossed, "classic-brand"));
        Assert.Equal(LayoutSeparatorKind.Cross, crossed.Document.SeparatorKinds[group]);
        Assert.Equal(new Shared.ArgbColor(255, 136, 136, 136), crossed.Document.SeparatorColors[group]);

        // Vertical stack automatically flips parent.height reference on LineSeparator to parent.width.
        var flipped = Evaluator().Evaluate(_serializer.CreateSnapshot(classic with
        {
            InfoBars =
            [
                .. classic.InfoBars.Select(bar => bar with { Root = FlipContainer(bar.Root, "classic-capture") })
            ]
        }), metadata, Output);
        var captureId = Assert.Single(Ids(flipped, "classic-capture"));
        var captureGroup =
            Assert.IsType<LayoutContainer>(FindLayout(flipped.Document.Layout.InfoBars[0].Root, captureId));
        Assert.Equal(LayoutLengthReference.ParentWidth, captureGroup.Separator!.CrossLength!.Reference);

        // Plain space is a zero-width line: the gap stays, nothing is drawn in it.
        var spaced = Run(new RegisteredLogoSource { AssetId = "brand.zeiss.symbol" },
            new LineSeparator
            {
                Width = 0, Length = new AbsoluteLength(0), Foreground = new SolidForeground { Color = "#00000000" },
            });
        group = Assert.Single(Ids(spaced, "classic-brand"));
        Assert.False(spaced.Document.GlyphSeparators.ContainsKey(group));
        Assert.True(spaced.Document.SeparatorColors.ContainsKey(group));
    }

    private static LayoutContainer? FindLayout(LayoutNode node, string id) => node switch
    {
        LayoutContainer c when c.Id == id => c,
        LayoutContainer c => c.Children.Select(slot => FindLayout(slot.Node, id))
            .FirstOrDefault(found => found is not null),
        _ => null,
    };

    private static DesignNode RewriteLogos(DesignNode node, LogoSourceSpec primary, LogoSourceSpec secondary) =>
        node switch
        {
            LogoNode logo when logo.NodeId == "classic-logo" => logo with { Source = primary },
            LogoNode logo when logo.NodeId == "classic-logo-secondary" => logo with { Source = secondary },
            ContainerNode container => container with
            {
                Children =
                [
                    .. container.Children.Select(child =>
                        child with { Node = RewriteLogos(child.Node, primary, secondary) })
                ],
            },
            _ => node,
        };

    private static DesignNode FlipContainer(DesignNode node, string id) =>
        node switch
        {
            ContainerNode container when container.NodeId == id && container.Layout is StackLayout stack => container
                with
                {
                    Layout = stack with { Direction = StackDirection.Vertical }
                },
            ContainerNode container => container with
            {
                Children =
                [
                    .. container.Children.Select(child => child with { Node = FlipContainer(child.Node, id) })
                ],
            },
            _ => node,
        };

    private static DesignNode Rewrite(DesignNode node, LogoSourceSpec secondary, SeparatorSpec? separator) =>
        node switch
        {
            LogoNode logo when logo.NodeId == "classic-logo-secondary" => logo with { Source = secondary },
            ContainerNode container => container with
            {
                Layout =
                container.NodeId == "classic-brand" && separator is not null && container.Layout is StackLayout stack
                    ? stack with { Separator = separator }
                    : container.Layout,
                Children =
                [
                    .. container.Children.Select(child =>
                        child with { Node = Rewrite(child.Node, secondary, separator) })
                ],
            },
            _ => node,
        };

    [Fact]
    public void Glyph_separators_carry_strict_font_and_measured_shape_while_schema_and_hash_remain_required()
    {
        var definition = Source;
        var root       = Root(definition);
        definition = WithRoot(definition,
            root with
            {
                Layout =
                new StackLayout
                {
                    Direction = StackDirection.Horizontal, Separator = new GlyphSeparator { Text = "|" }
                },
                Children =
                [
                    root.Children[0], new ChildSlot { Node = root.Children[0].Node with { NodeId = "second-text" } }
                ],
            });
        var snapshot = _serializer.CreateSnapshot(definition);
        var result   = Evaluator().Evaluate(snapshot, new ImageMetadata { CameraModel = "Camera" }, Output);
        Assert.Single(result.Document.GlyphSeparators);
        Assert.NotNull(Assert.Single(result.Document.GlyphSeparators).Value.ResolvedFont);
        Assert.True(result.Document.Layout.InfoBars[0].Root.Separator!.NaturalMainSize > 0);
        Assert.Throws<JsonException>(() =>
            Evaluator().Evaluate(snapshot with { ContentHash = new string('0', 64) }, new ImageMetadata(), Output));
    }

    [Fact]
    public void A_metadata_backend_error_is_only_queried_by_actual_bindings_and_does_not_erase_an_explicit_value()
    {
        var metadata = new ImageMetadata { ReadError = "ExifTool unavailable" };
        var error    = Assert.Throws<ContainerLayoutException>(() => Evaluate(Source, metadata));
        Assert.Contains("ExifTool unavailable", error.Message);
        var literal = WithContent(Source,
            new DesignTextContent { Segments = [new LiteralSegment { Value = "Static design" }] });
        literal = literal with { Formatting = literal.Formatting with { CameraModelSymbols = true } };
        Assert.Equal("Static design", TextPaint(Evaluate(literal, metadata)).Text);
        Assert.Equal("Manual override", TextPaint(Evaluate(Source,
            new ImageMetadata { CameraModel = "Manual override", ReadError = "ExifTool unavailable" })).Text);
    }

    [Fact]
    public void Visibility_auto_logo_and_camera_symbol_policy_report_requested_metadata_read_errors()
    {
        var metadata = new ImageMetadata { ReadError = "ExifTool unavailable" };
        var definition = WithContent(Source,
            new DesignTextContent { Segments = [new LiteralSegment { Value = "Static" }] });
        var root = Root(definition);
        definition = WithRoot(definition,
            root with { Visibility = new MetadataPresentVisibility(MetadataFieldNames.CameraMake) });
        Assert.Contains("visibility.field",
            Assert.Throws<ContainerLayoutException>(() => Evaluate(definition, metadata)).Path);

        definition = WithRoot(Source,
            Root(Source) with
            {
                Children =
                [
                    new ChildSlot
                    {
                        Node = new LogoNode
                        {
                            NodeId = "automatic-logo",
                            Source = new AutoLogoSource(),
                            Size   = new NodeSize { Width = Fixed(64), Height = Fixed(64) },
                        }
                    }
                ]
            });
        Assert.Contains("source.camera.make",
            Assert.Throws<ContainerLayoutException>(() => Evaluate(definition, metadata)).Path);

        definition = Source;
        definition = definition with { Formatting = definition.Formatting with { CameraModelSymbols = true } };
        var overriddenModel = new ImageMetadata { CameraModel = "Z6", ReadError = "ExifTool unavailable" };
        Assert.Contains("camera.make",
            Assert.Throws<ContainerLayoutException>(() => Evaluate(definition, overriddenModel)).Path);
        Assert.Equal("ℤ 6",
            TextPaint(Evaluate(definition,
                    new ImageMetadata
                    {
                        CameraMake = "NIKON", CameraModel = "Z6", ReadError = "ExifTool unavailable",
                    }))
                .Text);
    }

    [Fact]
    public void Local_blur_reports_a_context_diagnostic()
    {
        var definition      = WithRoot(Source, Root(Source) with { Background = new BlurredPhotoBackground() });
        // 校验层提前拒绝容器级 BlurredPhotoBackground，并在路径中明确指出 .background。
        var validationError = Assert.Throws<JsonException>(() => _serializer.CreateSnapshot(definition));
        Assert.Contains("background", validationError.Message);
        Assert.Contains("Only a solid background is supported on a container", validationError.Message);
    }

    [Theory]
    [InlineData("Sony", "SONY")]
    [InlineData("SONY", "SONY")]
    [InlineData("Canon", "CANON")]
    [InlineData("CANON INC.", "CANON")]
    [InlineData("NIKON CORPORATION", "NIKON")]
    [InlineData("Leica Camera AG", "LEICA")]
    [InlineData("OM Digital Solutions", "OM SYSTEM")]
    [InlineData("Sigma", "SIGMA")]
    public void Camera_make_field_evaluates_to_normalized_uppercase(string rawMake, string expected)
    {
        var definition = WithContent(Source,
            new DesignTextContent { Segments = [new MetadataBinding { Field = MetadataFieldNames.CameraMake }], });
        var result = Evaluate(definition, new ImageMetadata { CameraMake = rawMake });
        Assert.Equal(expected, TextPaint(result).Text);
    }

    [Fact]
    public void Card_frame_evaluates_studio_sample_camera_make_as_sony_wordmark()
    {
        var cardFrame = _serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "templates", "card_frame", "template.json")));
        var sampleMetadata = new StudioSamplePhoto().Metadata.ApplyTo(new ImageMetadata());
        var result         = Evaluate(cardFrame, sampleMetadata);
        var occurrenceId   = Assert.Single(result.Occurrences, pair => pair.Value.NodeId == "card-logo").Key;
        var graphic        = Assert.IsType<ContainerGraphicPaint>(result.Document.Leaves[occurrenceId]);
        Assert.Equal("brand.sony.wordmark", graphic.AssetId);
    }

    [Theory]
    [InlineData("card_frame", "card-logo", "SONY", "brand.sony.wordmark")]
    [InlineData("card_frame", "card-logo", "FUJIFILM", "brand.fujifilm.wordmark")]
    [InlineData("card_frame", "card-logo", "Canon", "brand.canon.wordmark")]
    [InlineData("card_frame", "card-logo", "OPPO", "brand.oppo.wordmark")]
    [InlineData("card_frame", "card-logo", "Apple", "brand.apple.symbol")]
    [InlineData("blur_frame", "blur-logo", "SONY", "brand.sony.wordmark")]
    [InlineData("blur_frame", "blur-logo", "Canon", "brand.canon.wordmark")]
    [InlineData("classic_camera", "classic-logo", "SONY", "brand.sony.symbol")]
    [InlineData("classic_camera", "classic-logo", "FUJIFILM", "brand.fujifilm.wordmark")]
    [InlineData("impression_frame", "impression-logo", "SONY", "brand.sony.symbol")]
    public void Builtin_templates_resolve_auto_logo_according_to_template_preference(
        string templateId, string nodeId, string cameraMake, string expectedAssetId)
    {
        var definition = _serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "templates", templateId, "template.json")));
        var result       = Evaluate(definition, new ImageMetadata { CameraMake = cameraMake });
        var occurrenceId = Assert.Single(result.Occurrences, pair => pair.Value.NodeId == nodeId).Key;
        var graphic      = Assert.IsType<ContainerGraphicPaint>(result.Document.Leaves[occurrenceId]);
        Assert.Equal(expectedAssetId, graphic.AssetId);
    }

    [Fact]
    public void Blur_frame_text_fallback_renders_uppercase_make_and_card_frame_hides_unknown_maker()
    {
        var blurDefinition = _serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "templates", "blur_frame", "template.json")));

        var mamiyaBlur = Evaluate(blurDefinition, new ImageMetadata { CameraMake = "Mamiya" });
        var mamiyaOcc  = Assert.Single(mamiyaBlur.Occurrences, pair => pair.Value.NodeId == "blur-logo").Key;
        var text       = Assert.IsType<ContainerTextPaint>(mamiyaBlur.Document.Leaves[mamiyaOcc]);
        Assert.Equal("MAMIYA", text.Text);

        var emptyBlur    = Evaluate(blurDefinition, new ImageMetadata { CameraMake = " " });
        var emptyBlurOcc = Assert.Single(emptyBlur.Occurrences, pair => pair.Value.NodeId == "blur-logo").Key;
        Assert.DoesNotContain(emptyBlurOcc, emptyBlur.Document.Leaves.Keys);

        var cardDefinition = _serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "templates", "card_frame", "template.json")));

        var mamiyaCard    = Evaluate(cardDefinition, new ImageMetadata { CameraMake = "Mamiya" });
        var mamiyaCardOcc = Assert.Single(mamiyaCard.Occurrences, pair => pair.Value.NodeId == "card-logo").Key;
        Assert.DoesNotContain(mamiyaCardOcc, mamiyaCard.Document.Leaves.Keys);

        var emptyCard    = Evaluate(cardDefinition, new ImageMetadata { CameraMake = " " });
        var emptyCardOcc = Assert.Single(emptyCard.Occurrences, pair => pair.Value.NodeId == "card-logo").Key;
        Assert.DoesNotContain(emptyCardOcc, emptyCard.Document.Leaves.Keys);
    }

    [Fact]
    public void LabelColumn_does_not_leak_orphan_automatic_foregrounds_for_hidden_outlined_labels()
    {
        var baseDef = Source with
        {
            RootTextStyle = Source.RootTextStyle with
            {
                Foreground = StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = "#FF111111" }),
            },
        };
        var root = Root(baseDef) with
        {
            Layout = new StackLayout { Direction = StackDirection.Vertical },
            Children =
            [
                new ChildSlot
                {
                    Node = new TextNode
                    {
                        NodeId     = "hidden-labeled",
                        Enabled    = true,
                        Visibility = new MetadataPresentVisibility(MetadataFieldNames.CameraModel),
                        Label      = new TextLabel { Text = "CAM", Box = TextLabelBox.Outline },
                        TextStyle = new TextStyle
                        {
                            Foreground = StyleValue<ForegroundSpec>.Explicit(new AutoContrastForeground
                            {
                                Reference = ContrastReference.PlacementBackground,
                            }),
                        },
                        Content = new DesignTextContent
                        {
                            Segments = [new MetadataBinding { Field = MetadataFieldNames.CameraModel }],
                        },
                    },
                },
            ],
        };
        var definition = WithRoot(baseDef, root);

        var result = Evaluate(definition, new ImageMetadata());

        Assert.Empty(result.AutomaticForegrounds);
        Assert.All(result.AutomaticForegrounds.Keys, key => Assert.True(result.Document.Leaves.ContainsKey(key)));
    }

    private TemplateDefinitionEvaluator Evaluator() =>
        new(_serializer, new FontRegistry(), new LogoRegistry(), new Measurement());

    private TemplateEvaluationResult Evaluate(TemplateDefinition definition, ImageMetadata metadata) =>
        Evaluator().Evaluate(_serializer.CreateSnapshot(definition), metadata, Output);

    private static ContainerTextPaint TextPaint(TemplateEvaluationResult result) =>
        Assert.IsType<ContainerTextPaint>(Assert.Single(result.Document.Leaves).Value);

    private static ContainerNode Root(TemplateDefinition definition) => (ContainerNode)definition.InfoBars[0].Root;

    private static TemplateDefinition WithRoot(TemplateDefinition definition, ContainerNode root) => definition with
    {
        InfoBars = definition.InfoBars.SetItem(0, definition.InfoBars[0] with { Root = root })
    };

    private static TemplateDefinition WithContent(TemplateDefinition definition, DesignTextContent content)
    {
        var root = Root(definition);
        return WithRoot(definition,
            root with
            {
                Children =
                [
                    root.Children[0] with { Node = ((TextNode)root.Children[0].Node) with { Content = content } }
                ]
            });
    }

    private static FixedAxisSize Fixed(double value) => new() { Value = new AbsoluteLength(value) };

    private sealed class Measurement : ITextMeasurementService
    {
        public TextMeasurement Measure(string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
            bool syntheticItalic = false, bool syntheticBold = false, NativeFontFallbacks? fontFallbacks = null) =>
            new(fontSizePx * text.Length / 2, fontSizePx * 0.8, -fontSizePx * 0.2, fontSizePx, (uint)text.Length,
                new TextInkBounds(true, 0, -fontSizePx * 0.8, fontSizePx * text.Length / 2, fontSizePx * 0.2));
    }
}
