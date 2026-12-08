using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateDocumentValidatorTests
{
    private readonly TemplateDocumentValidator _validator = new();

    [Fact]
    public void Contract_example_is_valid_without_rendering_resources()
    {
        var definition = Example();
        Assert.Empty(_validator.Validate(definition));
    }

    [Fact]
    public void Versions_and_uninitialized_collections_produce_diagnostics()
    {
        var definition = Example();
        AssertError(definition with { FormatVersion = 7, TextStyles = default }, "formatVersion", "textStyles");
    }

    [Fact]
    public void Root_style_requires_complete_explicit_requests()
    {
        var definition = Example();
        var style = definition.RootTextStyle with
        {
            Font = definition.RootTextStyle.Font! with
            {
                FamilyId = StyleValue<string>.Inherited(), FallbackFamilyIds = null,
            },
        };
        AssertError(definition with { RootTextStyle = style }, "familyId", "fallbackFamilyIds");
    }

    [Fact]
    public void Root_size_and_missing_shared_styles_are_rejected()
    {
        var definition = Example();
        var root       = Root(definition) with { Size = new NodeSize(), StyleId = "missing" };
        AssertError(WithRoot(definition, root), ".root.size", ".root.styleId");
    }

    [Fact]
    public void Excessive_in_memory_tree_depth_returns_a_diagnostic()
    {
        var definition = Example();
        var root       = Root(definition);
        for (var depth = 0; depth < 150; depth++)
        {
            root = new ContainerNode
            {
                NodeId   = "wrapper-" + depth,
                Layout   = new StackLayout { Direction = StackDirection.Vertical },
                Children = [new ChildSlot { Node = root }],
            };
        }

        Assert.Contains(_validator.Validate(WithRoot(definition, root)),
            error => error.Message.Contains("nesting depth", StringComparison.Ordinal));
    }

    [Fact]
    public void Repeated_node_ownership_is_rejected_before_snapshot_capture()
    {
        var definition = Example();
        var root       = Root(definition);
        AssertError(WithRoot(definition, root with { Children = [root.Children[0], root.Children[0]] }), "children[1]");
    }

    [Fact]
    public void Node_ids_are_unique_across_infoBars_but_use_ordinal_case()
    {
        var definition = Example();
        var root       = Root(definition);
        var child      = (TextNode)root.Children[0].Node;
        var other = StudioTestFixtures.Overlay("other-bar") with
        {
            Root = root with { NodeId = "other-root", Children = [new ChildSlot { Node = child with { } }] },
        };
        AssertError(definition with { Overlays = [other] }, ".nodeId");
        other = other with
        {
            Root = root with
            {
                NodeId = "other-root",
                Children = [new ChildSlot { Node = child with { NodeId = "Camera-model" } }]
            },
        };
        Assert.Empty(_validator.Validate(definition with { Overlays = [other] }));
    }

    [Fact]
    public void Every_infoBar_has_one_owner_and_a_unique_id()
    {
        var definition = Example();
        // The same InfoBar object on two sides is owned twice.
        AssertError(definition with { Frame = definition.Frame with { Top = definition.Frame.Bottom }, }, ".bar.id");
        var bottom = Assert.IsType<InfoBarFrameEdge>(definition.Frame.Bottom).Bar;
        AssertError(definition with { Overlays = [StudioTestFixtures.Overlay(bottom.Id)], }, ".overlays[0].id");
        AssertError(
            definition with { Frame = definition.Frame with { Bottom = new InfoBarFrameEdge { Bar = null! } }, },
            ".frame.bottom.bar");
    }

    [Fact]
    public void Canvas_span_and_aspect_expansion_require_a_content_side_infoBar()
    {
        var definition = Example();
        var bar        = Assert.IsType<InfoBarFrameEdge>(definition.Frame.Bottom).Bar;
        var spanning   = new InfoBarFrameEdge { Bar = bar with { Span = PlacementSpan.Canvas } };
        AssertError(definition with { Frame = definition.Frame with { Bottom = spanning } }, ".frame.bottom.bar.span");
        var left = definition with
        {
            Frame = definition.Frame with { Bottom = new NoFrameEdge(), Left = spanning },
            Canvas = definition.Canvas with { MinimumAspectRatio = 1.05 },
        };
        Assert.Empty(_validator.Validate(left));
        AssertError(
            left with
            {
                Frame = left.Frame with
                {
                    Left = new InfoBarFrameEdge
                    {
                        Bar = spanning.Bar with
                        {
                            Thickness = new FixedAxisSize { Value = new AbsoluteLength(50) }
                        }
                    }
                }
            }, ".canvas.widthExpansionSide");
    }

    [Fact]
    public void Structural_thickness_disallows_fill_and_parent_references()
    {
        var definition = Example();
        var bar        = Assert.IsType<InfoBarFrameEdge>(definition.Frame.Bottom).Bar;
        AssertError(definition with { InfoBars = [bar with { Thickness = new FillAxisSize() }] }, ".thickness");
        AssertError(
            definition with
            {
                InfoBars =
                [
                    bar with
                    {
                        Thickness = new FixedAxisSize
                        {
                            Value = new RelativeLength(0.2, LengthReference.ParentWidth)
                        },
                    }
                ]
            }, ".thickness.value.reference");
    }

    [Fact]
    public void Overlay_reference_requires_a_side_that_holds_an_infoBar()
    {
        var definition = Example();
        var overlay = StudioTestFixtures.Overlay() with
        {
            Reference = new FrameSideOverlayReference { Side = FrameSide.Top },
            Offset = new DesignOffset
            {
                X = new AbsoluteLength(-20), Y = new RelativeLength(-0.1, LengthReference.PhotoHeight)
            },
        };
        AssertError(definition with { Overlays = [overlay] }, ".reference.side");
        overlay = overlay with { Reference = new FrameSideOverlayReference { Side = FrameSide.Bottom } };
        Assert.Empty(_validator.Validate(definition with { Overlays = [overlay] }));
    }

    [Fact]
    public void Axes_validate_static_bounds_but_defer_photo_dependent_comparisons()
    {
        var definition = Example();
        var root       = Root(definition);
        var text       = (TextNode)root.Children[0].Node;

        TemplateDefinition Sized(AxisSize axis) => WithRoot(definition,
            root with { Children = [new ChildSlot { Node = text with { Size = new NodeSize { Width = axis } } }], });

        AssertError(Sized(new FixedAxisSize { Value = new AbsoluteLength(5), Min = new AbsoluteLength(10) }),
            ".size.width.value");
        AssertError(Sized(new ContentAxisSize { Min = new AbsoluteLength(10), Max = new AbsoluteLength(5) }),
            ".size.width");
        AssertError(Sized(new FillAxisSize { Weight = double.NaN }), ".size.width.weight");
        Assert.Empty(_validator.Validate(Sized(new ContentAxisSize
        {
            Min = new RelativeLength(0.1, LengthReference.PhotoWidth),
            Max = new RelativeLength(0.5, LengthReference.PhotoHeight),
        })));
    }

    [Fact]
    public void Grid_requires_explicit_nonoverlapping_cells_and_stack_rejects_grid_parameters()
    {
        var definition = Example();
        var root       = Root(definition);
        var grid       = new GridLayout { Rows = [new ContentAxisSize()], Columns = [new FillAxisSize()] };
        var first      = root.Children[0] with { Layout = new ChildLayout { Row = 0, Column = 0 } };
        var second = new ChildSlot
        {
            Node = first.Node with { NodeId = "other" }, Layout = new ChildLayout { Row = 0, Column = 0 }
        };
        AssertError(WithRoot(definition, root with { Layout = grid, Children = [first, second] }),
            "children[0].layout");
        AssertError(WithRoot(definition, root with { Layout = grid }), ".layout.row", ".layout.column");
        AssertError(WithRoot(definition, root with { Children = [first] }), ".layout");
    }

    [Theory]
    [InlineData("#FFGG0000")]
    [InlineData("#FFFFFF")]
    [InlineData("FFFFFFFF")]
    [InlineData("")]
    public void Invalid_colors_are_rejected(string color)
    {
        var definition = Example();
        AssertError(definition with { Background = new SolidBackground { Color = color } }, ".background.color");
    }

    [Theory]
    [InlineData("C:\\fonts\\face.ttf")]
    [InlineData("/tmp/font.ttf")]
    [InlineData("https://example.com/font.ttf")]
    [InlineData(" family ")]
    public void Resource_requests_cannot_store_paths_or_urls(string familyId)
    {
        var definition = Example();
        var style = definition.RootTextStyle with
        {
            Font = definition.RootTextStyle.Font! with { FamilyId = StyleValue<string>.Explicit(familyId) },
        };
        AssertError(definition with { RootTextStyle = style }, ".font.familyId");
    }

    [Fact]
    public void Automatic_and_explicit_logo_sizes_validate_while_invalid_explicit_sizes_still_fail()
    {
        var definition = Example();
        var omitted    = new LogoNode { NodeId = "logo", Source = new AutoLogoSource() };
        var root       = Root(definition) with { Children = [new ChildSlot { Node = omitted }] };
        Assert.Empty(_validator.Validate(WithRoot(definition, root)));

        var dualContent = omitted with
        {
            Size = new NodeSize { Width = new ContentAxisSize(), Height = new ContentAxisSize() }
        };
        Assert.Empty(_validator.Validate(WithRoot(definition,
            root with { Children = [new ChildSlot { Node = dualContent }] })));

        var invalidSize = omitted with
        {
            Size = new NodeSize
            {
                Width  = new FixedAxisSize { Value = new AbsoluteLength(-5) },
                Height = new ContentAxisSize { Min = new AbsoluteLength(40), Max = new AbsoluteLength(20) },
            }
        };
        AssertError(WithRoot(definition, root with { Children = [new ChildSlot { Node = invalidSize }] }),
            ".size.width", ".size.height");
    }

    [Fact]
    public void Disabled_subtrees_still_validate_declarations_and_unicode()
    {
        var definition = Example();
        var root       = Root(definition);
        var text       = (TextNode)root.Children[0].Node;
        var invalid = text with
        {
            Enabled = false,
            Visibility = new MetadataPresentVisibility("EXIF:ISO"),
            Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "\ud800" }] },
        };
        AssertError(WithRoot(definition, root with { Children = [new ChildSlot { Node = invalid }] }),
            ".visibility.field", ".segments[0].value");
    }

    [Fact]
    public void Formatter_type_units_and_precision_are_checked_before_evaluation()
    {
        var definition = Example();
        var root       = Root(definition);
        var text       = (TextNode)root.Children[0].Node;

        TemplateDefinition Bound(string field, MetadataFormatter formatter) => WithRoot(definition,
            root with
            {
                Children =
                [
                    new ChildSlot
                    {
                        Node = text with
                        {
                            Content = new DesignTextContent
                            {
                                Segments =
                                [
                                    new MetadataBinding { Field = field, Formatter = formatter }
                                ],
                            }
                        }
                    }
                ],
            });

        AssertError(Bound("camera.model", new NumberFormatter()), ".formatter");
        AssertError(Bound("exposure.iso", new NumberFormatter { Unit     = "mm" }), ".formatter.unit");
        AssertError(Bound("exposure.iso", new NumberFormatter { Format   = "F999999999" }), ".formatter.format");
        AssertError(Bound("exposure.iso", new DateTimeFormatter { Format = "yyyy" }), ".formatter");
        AssertError(Bound("exposure.shutterSpeed", new ShutterSpeedFormatter { Precision = 16 }),
            ".formatter.precision");
        Assert.Empty(_validator.Validate(Bound("exposure.focalLength",
            new NumberFormatter { Format = "F1", Unit = "mm" })));
    }

    [Fact]
    public void Container_background_rejects_blurred_photo_while_canvas_still_supports_it()
    {
        var definition = Example();
        Assert.Empty(_validator.Validate(definition with { Background = new BlurredPhotoBackground { Blur = 50d }, }));

        var root          = Root(definition);
        var invalidCanvas = WithRoot(definition, root with { Background = new BlurredPhotoBackground { Blur = 40d } });
        AssertError(invalidCanvas, ".background");

        var validSolid = WithRoot(definition, root with { Background = new SolidBackground { Color = "#FF112233" } });
        Assert.Empty(_validator.Validate(validSolid));
    }

    [Fact]
    public void Node_displayName_rejects_unpaired_unicode_surrogates()
    {
        var definition = Example();
        var root       = Root(definition);
        var text       = (TextNode)root.Children[0].Node;
        var invalid = WithRoot(definition,
            root with { Children = [new ChildSlot { Node = text with { DisplayName = "\ud800" } }] });
        AssertError(invalid, ".displayName");
    }

    [Fact]
    public void Metadata_validation_checks_names_tags_preview_samples_and_origins()
    {
        var valid = new TemplateEntryMetadata
        {
            Name          = "Valid entry",
            Description   = "Safe description",
            Tags          = ["camera", "exif"],
            Category      = TemplateCategory.Frame,
            PreviewSample = "default",
            Origin        = new TemplateOrigin { TemplateId = "builtin.classic-camera", ContentRevision = 1 },
        };
        Assert.Empty(_validator.Validate(valid));
        Assert.Contains(_validator.Validate(valid with { Name = "" }), error => error.Path == "$.name");
        Assert.Contains(_validator.Validate(valid with { Name = "bad\nname" }), error => error.Path == "$.name");
        Assert.Contains(_validator.Validate(valid with { Description = "\ud800" }),
            error => error.Path == "$.description");
        Assert.Contains(_validator.Validate(valid with { Tags = ["dup", "dup"] }),
            error => error.Path == "$.tags[1]");
        Assert.Contains(_validator.Validate(valid with { PreviewSample = "../escape" }),
            error => error.Path == "$.previewSample");
        Assert.Contains(_validator.Validate(valid with { Origin = new TemplateOrigin() }),
            error => error.Path == "$.origin");
    }

    private void AssertError(TemplateDefinition definition, params string[] paths)
    {
        var errors = _validator.Validate(definition);
        foreach (var path in paths)
        {
            Assert.Contains(errors, error => error.Path.Contains(path, StringComparison.Ordinal));
        }
    }

    private static ContainerNode Root(TemplateDefinition definition) => (ContainerNode)definition.InfoBars[0].Root;

    private static TemplateDefinition WithRoot(TemplateDefinition definition, ContainerNode root) => definition with
    {
        InfoBars = [definition.InfoBars[0] with { Root = root }],
    };

    private static TemplateDefinition Example()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "fixtures", "template_v8_minimal.json")));
        var serializer = new TemplateDocumentSerializer();
        return serializer.DeserializeStoredDefinition(json.RootElement.GetProperty("definition").GetRawText());
    }
}
