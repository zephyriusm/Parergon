using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateDocumentValidatorTests {
    private readonly TemplateDocumentValidator _validator = new();

    [Fact]
    public void Contract_example_is_valid_without_rendering_resources() {
        var (definition, capabilities) = Example();
        Assert.Empty(_validator.Validate(definition, capabilities));
    }

    [Fact]
    public void Versions_and_uninitialized_collections_produce_diagnostics() {
        var (definition, capabilities) = Example();
        AssertError(definition with { FormatVersion = 7, TextStyles = default },
            capabilities with { FormatVersion = 1, Rules = default }, "formatVersion", "textStyles", "rules");
    }

    [Fact]
    public void Root_style_requires_complete_explicit_requests() {
        var (definition, capabilities) = Example();
        var style = definition.RootTextStyle with {
            Font = definition.RootTextStyle.Font! with {
                FamilyId = StyleValue<string>.Inherited(),
                FallbackFamilyIds = null,
            },
        };
        AssertError(definition with { RootTextStyle = style }, capabilities, "familyId", "fallbackFamilyIds");
    }

    [Fact]
    public void Root_size_and_missing_shared_styles_are_rejected() {
        var (definition, capabilities) = Example();
        var root = Root(definition) with { Size = new NodeSize(), StyleId = "missing" };
        AssertError(WithRoot(definition, root), capabilities, ".root.size", ".root.styleId");
    }

    [Fact]
    public void Excessive_in_memory_tree_depth_returns_a_diagnostic() {
        var (definition, capabilities) = Example();
        var root = Root(definition);
        for (var depth = 0; depth < 150; depth++) {
            root = new ContainerNode {
                NodeId = "wrapper-" + depth,
                Layout = new StackLayout { Direction = StackDirection.Vertical },
                Children = [new ChildSlot { Node = root }],
            };
        }
        Assert.Contains(_validator.Validate(WithRoot(definition, root), capabilities),
            error => error.Message.Contains("nesting depth", StringComparison.Ordinal));
    }

    [Fact]
    public void Repeated_node_ownership_is_rejected_before_snapshot_capture() {
        var (definition, capabilities) = Example();
        var root = Root(definition);
        AssertError(WithRoot(definition, root with { Children = [root.Children[0], root.Children[0]] }),
            capabilities, "children[1]");
    }

    [Fact]
    public void Node_ids_are_unique_across_infoBars_but_use_ordinal_case() {
        var (definition, capabilities) = Example();
        var root = Root(definition);
        var child = (TextNode)root.Children[0].Node;
        var other = definition.InfoBars[0] with {
            InfoBarId = "other-bar",
            Root = root with { NodeId = "other-root", Children = [new ChildSlot { Node = child with { } }] },
        };
        AssertError(definition with { InfoBars = definition.InfoBars.Add(other) }, capabilities, ".nodeId");
        other = other with {
            Root = root with { NodeId = "other-root", Children = [new ChildSlot { Node = child with { NodeId = "Camera-model" } }] },
        };
        Assert.Empty(_validator.Validate(definition with { InfoBars = definition.InfoBars.Add(other) }, capabilities));
    }

    [Fact]
    public void Every_frame_placement_requires_exactly_one_side_reference() {
        var (definition, capabilities) = Example();
        AssertError(definition with {
            Frame = definition.Frame with { Top = definition.Frame.Bottom },
        }, capabilities, ".frame");
        AssertError(definition with {
            Frame = definition.Frame with { Bottom = new NoFrameEdge() },
        }, capabilities, ".frame");
        AssertError(definition with {
            Frame = definition.Frame with { Bottom = new InfoBarFrameEdge { PlacementId = "missing" } },
        }, capabilities, ".frame.bottom.placementId");
    }

    [Fact]
    public void Canvas_span_and_aspect_expansion_require_a_content_side_placement() {
        var (definition, capabilities) = Example();
        var placement = (FramePlacement)definition.Placements[0];
        var spanning = placement with { Span = PlacementSpan.Canvas };
        AssertError(definition with { Placements = [spanning] }, capabilities, ".frame.bottom.placementId");
        var left = definition with {
            Placements = [spanning],
            Frame = definition.Frame with { Bottom = new NoFrameEdge(), Left = definition.Frame.Bottom },
            Canvas = definition.Canvas with { MinimumAspectRatio = 1.05 },
        };
        Assert.Empty(_validator.Validate(left, capabilities));
        AssertError(left with { Placements = [spanning with { Thickness = new FixedAxisSize { Value = new AbsoluteLength(50) } }] },
            capabilities, ".canvas.widthExpansionSide");
    }

    [Fact]
    public void Structural_thickness_disallows_fill_and_parent_references() {
        var (definition, capabilities) = Example();
        var placement = (FramePlacement)definition.Placements[0];
        AssertError(definition with { Placements = [placement with { Thickness = new FillAxisSize() }] },
            capabilities, ".thickness");
        AssertError(definition with { Placements = [placement with {
            Thickness = new FixedAxisSize { Value = new RelativeLength(0.2, LengthReference.ParentWidth) },
        }] }, capabilities, ".thickness.value.reference");
    }

    [Fact]
    public void Overlay_reference_requires_a_structural_placement() {
        var (definition, capabilities) = Example();
        var overlay = new OverlayPlacement {
            PlacementId = "overlay",
            InfoBarId = "camera-info",
            Reference = new FramePlacementOverlayReference { PlacementId = "overlay" },
            Offset = new DesignOffset { X = new AbsoluteLength(-20), Y = new RelativeLength(-0.1, LengthReference.PhotoHeight) },
        };
        AssertError(definition with { Placements = definition.Placements.Add(overlay) }, capabilities, ".reference.placementId");
        overlay = overlay with { Reference = new FramePlacementOverlayReference { PlacementId = "bottom-placement" } };
        Assert.Empty(_validator.Validate(definition with { Placements = definition.Placements.Add(overlay) }, capabilities));
    }

    [Fact]
    public void Axes_validate_static_bounds_but_defer_photo_dependent_comparisons() {
        var (definition, capabilities) = Example();
        var root = Root(definition);
        var text = (TextNode)root.Children[0].Node;
        TemplateDefinition Sized(AxisSize axis) => WithRoot(definition, root with {
            Children = [new ChildSlot { Node = text with { Size = new NodeSize { Width = axis } } }],
        });
        AssertError(Sized(new FixedAxisSize { Value = new AbsoluteLength(5), Min = new AbsoluteLength(10) }), capabilities, ".size.width.value");
        AssertError(Sized(new ContentAxisSize { Min = new AbsoluteLength(10), Max = new AbsoluteLength(5) }), capabilities, ".size.width");
        AssertError(Sized(new FillAxisSize { Weight = double.NaN }), capabilities, ".size.width.weight");
        Assert.Empty(_validator.Validate(Sized(new ContentAxisSize {
            Min = new RelativeLength(0.1, LengthReference.PhotoWidth), Max = new RelativeLength(0.5, LengthReference.PhotoHeight),
        }), capabilities));
    }

    [Fact]
    public void Grid_requires_explicit_nonoverlapping_cells_and_stack_rejects_grid_parameters() {
        var (definition, capabilities) = Example();
        var root = Root(definition);
        var grid = new GridLayout { Rows = [new ContentAxisSize()], Columns = [new FillAxisSize()] };
        var first = root.Children[0] with { Layout = new ChildLayout { Row = 0, Column = 0 } };
        var second = new ChildSlot { Node = first.Node with { NodeId = "other" }, Layout = new ChildLayout { Row = 0, Column = 0 } };
        AssertError(WithRoot(definition, root with { Layout = grid, Children = [first, second] }), capabilities, "children[0].layout");
        AssertError(WithRoot(definition, root with { Layout = grid }), capabilities, ".layout.row", ".layout.column");
        AssertError(WithRoot(definition, root with { Children = [first] }), capabilities, ".layout");
    }

    [Theory]
    [InlineData("#FFGG0000")]
    [InlineData("#FFFFFF")]
    [InlineData("FFFFFFFF")]
    [InlineData("")]
    public void Invalid_colors_are_rejected(string color) {
        var (definition, capabilities) = Example();
        AssertError(definition with { Background = new SolidBackground { Color = color } }, capabilities, ".background.color");
    }

    [Theory]
    [InlineData("C:\\fonts\\face.ttf")]
    [InlineData("/tmp/font.ttf")]
    [InlineData("https://example.com/font.ttf")]
    [InlineData(" family ")]
    public void Resource_requests_cannot_store_paths_or_urls(string familyId) {
        var (definition, capabilities) = Example();
        var style = definition.RootTextStyle with {
            Font = definition.RootTextStyle.Font! with { FamilyId = StyleValue<string>.Explicit(familyId) },
        };
        AssertError(definition with { RootTextStyle = style }, capabilities, ".font.familyId");
    }

    [Fact]
    public void Graphics_require_a_design_axis_and_an_atomic_source() {
        var (definition, _) = Example();
        var capabilities = new TemplateCapabilities { FormatVersion = 2, Rules = [] };
        var logo = new LogoNode { NodeId = "logo", Source = new AutoLogoSource() };
        var root = Root(definition) with { Children = [new ChildSlot { Node = logo }] };
        AssertError(WithRoot(definition, root), capabilities, ".size");
        logo = logo with { Size = new NodeSize { Width = new FixedAxisSize { Value = new AbsoluteLength(40) } } };
        Assert.Empty(_validator.Validate(WithRoot(definition, root with { Children = [new ChildSlot { Node = logo }] }), capabilities));
    }

    [Fact]
    public void Disabled_subtrees_still_validate_declarations_and_unicode() {
        var (definition, capabilities) = Example();
        var root = Root(definition);
        var text = (TextNode)root.Children[0].Node;
        var invalid = text with {
            Enabled = false,
            Visibility = new MetadataPresentVisibility("EXIF:ISO"),
            Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "\ud800" }] },
        };
        AssertError(WithRoot(definition, root with { Children = [new ChildSlot { Node = invalid }] }),
            capabilities, ".visibility.field", ".segments[0].value");
    }

    [Fact]
    public void Formatter_type_units_and_precision_are_checked_before_evaluation() {
        var (definition, capabilities) = Example();
        var root = Root(definition);
        var text = (TextNode)root.Children[0].Node;
        TemplateDefinition Bound(string field, MetadataFormatter formatter) => WithRoot(definition, root with {
            Children = [new ChildSlot { Node = text with { Content = new DesignTextContent {
                Segments = [new MetadataBinding { Field = field, Formatter = formatter }],
            } } }],
        });
        AssertError(Bound("camera.model", new NumberFormatter()), capabilities, ".formatter");
        AssertError(Bound("exposure.iso", new NumberFormatter { Unit = "mm" }), capabilities, ".formatter.unit");
        AssertError(Bound("exposure.iso", new NumberFormatter { Format = "F999999999" }), capabilities, ".formatter.format");
        AssertError(Bound("exposure.iso", new DateTimeFormatter { Format = "yyyy" }), capabilities, ".formatter");
        AssertError(Bound("exposure.shutterSpeed", new ShutterSpeedFormatter { Precision = 16 }), capabilities, ".formatter.precision");
        Assert.Empty(_validator.Validate(Bound("exposure.focalLength", new NumberFormatter { Format = "F1", Unit = "mm" }), capabilities));
    }

    [Fact]
    public void Capability_rules_reject_global_and_appearance_overlap_even_when_unplaced() {
        var (definition, capabilities) = Example();
        var rule = capabilities.Rules[0];
        AssertError(definition, capabilities with { Rules = [rule, rule] }, ".rules[1]");
        AssertError(definition with { Placements = [], Frame = definition.Frame with { Bottom = new NoFrameEdge() } },
            capabilities with { Rules = [rule, rule] }, ".rules[1]");
        var appearance = rule with { Target = new NodeCapabilityTarget { NodeId = "camera-model", PlacementId = "bottom-placement" } };
        AssertError(definition, capabilities with { Rules = [rule, appearance] }, ".rules[1]");
    }

    [Theory]
    [InlineData("text.fontSize", "{\"value\":\"bad\",\"unit\":\"du\"}")]
    [InlineData("text.fontSize", "{\"value\":12,\"unit\":\"du\",\"extra\":true}")]
    [InlineData("text.content", "{\"segments\":[{\"type\":\"metadata\",\"field\":\"unknown\"}]}")]
    [InlineData("text.font.weight", "1001")]
    [InlineData("node.enabled", "\"true\"")]
    [InlineData("text.foreground", "{\"mode\":\"inherit\",\"color\":\"#FF000000\"}")]
    [InlineData("text.font.familyId", "\"/tmp/font\"")]
    public void Capability_allowed_values_use_the_property_type(string property, string json) {
        var (definition, _) = Example();
        using var parsed = JsonDocument.Parse(json);
        var capability = new CapabilityRule {
            Target = new NodeCapabilityTarget { NodeId = "camera-model" },
            Property = property,
            Mode = CapabilityMode.Editable,
            AllowedValues = [parsed.RootElement],
        };
        AssertError(definition, new TemplateCapabilities { FormatVersion = 2, Rules = [capability] }, ".allowedValues[0]");
    }

    [Fact]
    public void Font_size_ranges_are_per_unit_and_do_not_apply_to_inherit() {
        var (definition, capabilities) = Example();
        var rule = capabilities.Rules[1];
        using var inherited = JsonDocument.Parse("{\"mode\":\"inherit\"}");
        Assert.Empty(_validator.Validate(definition, capabilities with {
            Rules = [rule with { AllowedValues = [inherited.RootElement] }],
        }));
        AssertError(definition, capabilities with {
            Rules = [rule with { Range = new NumericRange { Min = 8 } }],
        }, ".range");
        using var value = JsonDocument.Parse("{\"value\":80,\"unit\":\"pt\"}");
        AssertError(definition, capabilities with { Rules = [rule with { AllowedValues = [value.RootElement] }] }, ".allowedValues[0].value");
    }

    private void AssertError(TemplateDefinition definition, TemplateCapabilities capabilities, params string[] paths) {
        var errors = _validator.Validate(definition, capabilities);
        foreach (var path in paths) Assert.Contains(errors, error => error.Path.Contains(path, StringComparison.Ordinal));
    }

    private static ContainerNode Root(TemplateDefinition definition) => (ContainerNode)definition.InfoBars[0].Root;

    private static TemplateDefinition WithRoot(TemplateDefinition definition, ContainerNode root) => definition with {
        InfoBars = [definition.InfoBars[0] with { Root = root }],
    };

    private static (TemplateDefinition Definition, TemplateCapabilities Capabilities) Example() {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "fixtures", "template_v8_minimal.json")));
        var serializer = new TemplateDocumentSerializer();
        return (serializer.DeserializeDefinition(json.RootElement.GetProperty("definition").GetRawText()),
            serializer.DeserializeCapabilities(json.RootElement.GetProperty("capabilities").GetRawText()));
    }
}
