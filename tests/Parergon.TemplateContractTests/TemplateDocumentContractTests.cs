using System.Text.Json;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateDocumentContractTests
{
    private readonly TemplateDocumentSerializer _serializer = new();

    [Fact]
    public void Contract_example_round_trips_as_a_complete_design_snapshot()
    {
        var snapshot = Capture(ReadExample());

        var json     = _serializer.SerializeSnapshot(snapshot);
        var restored = _serializer.DeserializeSnapshot(json);

        Assert.Equal(snapshot.ContentHash, restored.ContentHash);
        Assert.Equal(json, _serializer.SerializeSnapshot(restored));
        Assert.Equal(9, restored.Definition.FormatVersion);
        Assert.DoesNotContain("defaultsSnapshot", json, StringComparison.Ordinal);
        Assert.DoesNotContain("savedOverrides", json, StringComparison.Ordinal);
        Assert.DoesNotContain("faceId", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Structure_edits_and_an_added_overlay_survive_a_snapshot_round_trip()
    {
        var content    = ReadExample();
        var definition = content["definition"]!;
        var children   = definition["frame"]!["bottom"]!["bar"]!["root"]!["children"]!.AsArray();
        children.Insert(0, JsonNode.Parse("""
                                          {
                                              "layout": {},
                                              "node": {
                                                  "kind": "text",
                                                  "nodeId": "new-title",
                                                  "content": {
                                                      "segments": [{ "type": "literal", "value": "Camera" }],
                                                      "separator": " "
                                                  }
                                              }
                                          }
                                          """));
        definition["overlays"]!.AsArray().Add(JsonNode.Parse("""
                                                             {
                                                                 "id": "caption",
                                                                 "reference": { "kind": "frame", "side": "bottom" },
                                                                 "background": { "mode": "solid", "color": "#FFFFFFFF" },
                                                                 "root": { "kind": "container", "nodeId": "caption-root", "layout": { "type": "stack", "direction": "horizontal" } }
                                                             }
                                                             """));

        var snapshot = Capture(content);
        var restored = JsonNode.Parse(_serializer.SerializeSnapshot(
            _serializer.DeserializeSnapshot(_serializer.SerializeSnapshot(snapshot))))!;
        var savedDefinition = restored["definition"]!;
        var savedChildren   = savedDefinition["frame"]!["bottom"]!["bar"]!["root"]!["children"]!;

        Assert.Equal("new-title", savedChildren[0]!["node"]!["nodeId"]!.GetValue<string>());
        Assert.Equal("camera-model", savedChildren[1]!["node"]!["nodeId"]!.GetValue<string>());
        Assert.Equal("camera-info", savedDefinition["frame"]!["bottom"]!["bar"]!["id"]!.GetValue<string>());
        var overlay = Assert.Single(savedDefinition["overlays"]!.AsArray());
        Assert.Equal("bottom", overlay!["reference"]!["side"]!.GetValue<string>());
        Assert.Null(savedDefinition["placements"]);
        Assert.Null(savedDefinition["infoBars"]);
        Assert.Null(restored["capabilities"]);
        Assert.NotEqual(Capture(ReadExample()).ContentHash, snapshot.ContentHash);
    }

    [Fact]
    public void Nested_grid_graphics_rules_and_inherited_styles_round_trip_without_flattening()
    {
        var original    = Capture(ReadExample());
        var definition  = original.Definition;
        var root        = (ContainerNode)definition.InfoBars[0].Root;
        var graphicSize = new NodeSize { Width = new FixedAxisSize { Value = new AbsoluteLength(32) } };
        var grid = new ContainerNode
        {
            NodeId = "parameter-grid",
            Layout = new GridLayout
            {
                Rows    = [new ContentAxisSize(), new FillAxisSize()],
                Columns = [new FixedAxisSize { Value = new AbsoluteLength(40) }, new ContentAxisSize()],
            },
            TextStyle = new TextStyle { FontSize    = StyleValue<DesignFontSize>.Inherited() },
            Border    = new ContainerBorder { Width = 1.5, Foreground = new SolidForeground { Color = "#80445566" } },
            Children =
            [
                new ChildSlot
                {
                    Layout = new ChildLayout { Row = 0, Column             = 0 },
                    Node   = new LogoNode { NodeId = "second-logo", Source = new NoLogoSource(), Size = graphicSize },
                },
                new ChildSlot
                {
                    Layout = new ChildLayout { Row = 0, Column = 1 },
                    Node = new LogoNode
                    {
                        NodeId = "brand-logo",
                        Source = new RegisteredLogoSource { AssetId = "brand.nikon" },
                        Size   = graphicSize
                    },
                },
                new ChildSlot
                {
                    Layout = new ChildLayout { Row = 1, Column = 0 },
                    Node = new TextNode
                    {
                        NodeId = "grid-caption",
                        Content = new DesignTextContent
                        {
                            Segments = [new LiteralSegment { Value = "Shot" }]
                        }
                    },
                },
                new ChildSlot
                {
                    Layout = new ChildLayout { Row = 1, Column = 1 },
                    Node = new TextNode
                    {
                        NodeId  = "grid-note",
                        Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "RAW" }] },
                        Size    = new NodeSize { Width = new FixedAxisSize { Value = new AbsoluteLength(12) } }
                    },
                },
            ],
        };
        definition = definition with
        {
            InfoBars =
            [
                definition.InfoBars[0] with
                {
                    Root = root with { Children = root.Children.Add(new ChildSlot { Node = grid }) },
                }
            ]
        };
        var snapshot = _serializer.CreateSnapshot(definition);

        var json     = _serializer.SerializeSnapshot(snapshot);
        var restored = _serializer.DeserializeSnapshot(json);
        var savedGrid =
            Assert.IsType<ContainerNode>(((ContainerNode)restored.Definition.InfoBars[0].Root).Children[1].Node);

        Assert.IsType<GridLayout>(savedGrid.Layout);
        Assert.True(savedGrid.TextStyle!.FontSize!.Inherit);
        Assert.Collection(savedGrid.Children,
            slot => Assert.IsType<LogoNode>(slot.Node),
            slot => Assert.IsType<LogoNode>(slot.Node),
            slot => Assert.IsType<TextNode>(slot.Node),
            slot => Assert.IsType<TextNode>(slot.Node));
        Assert.Equal(json, _serializer.SerializeSnapshot(restored));
    }

    [Fact]
    public void Unregistered_font_requests_do_not_require_a_render_context_to_persist()
    {
        var content = ReadExample();
        content["definition"]!["rootTextStyle"]!["font"]!["familyId"] = "not-yet-registered";

        var snapshot = Capture(content);
        var restored = JsonNode.Parse(_serializer.SerializeSnapshot(
            _serializer.DeserializeSnapshot(_serializer.SerializeSnapshot(snapshot))))!;

        Assert.Equal("not-yet-registered",
            restored["definition"]!["rootTextStyle"]!["font"]!["familyId"]!.GetValue<string>());
        Assert.Equal(24, restored["definition"]!["rootTextStyle"]!["fontSize"]!.GetValue<double>());
    }

    private TemplateSnapshot Capture(JsonObject content)
    {
        var definition = _serializer.DeserializeStoredDefinition(content["definition"]!.ToJsonString());
        return _serializer.CreateSnapshot(definition);
    }

    private static JsonObject ReadExample() => JsonNode.Parse(File.ReadAllText(Path.Combine(
        AppContext.BaseDirectory, "fixtures", "template_v8_minimal.json")))!.AsObject();
}
