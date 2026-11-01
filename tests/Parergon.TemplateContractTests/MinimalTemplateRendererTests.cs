using System.Text.Json.Nodes;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class MinimalTemplateRendererTests {
    private readonly TemplateJsonSerializer _serializer = new();
    private readonly TemplateLayoutCalculator _layoutCalculator = new();
    private readonly MinimalTemplateRenderer _renderer;

    public MinimalTemplateRendererTests() {
        _renderer = new MinimalTemplateRenderer(_layoutCalculator);
    }

    [Fact]
    public void Calculate_uses_long_edge_visual_scale_for_all_border_edges() {
        var template = LoadTemplate("minimal");

        var layout = _layoutCalculator.Calculate(template, new RasterImageSize(2000, 1000));

        Assert.Equal(40, layout.FrameThickness.Top);
        Assert.Equal(40, layout.FrameThickness.Right);
        Assert.Equal(40, layout.FrameThickness.Bottom);
        Assert.Equal(40, layout.FrameThickness.Left);
        Assert.Equal(2080, layout.CanvasSize.Width);
        Assert.Equal(1080, layout.CanvasSize.Height);
    }

    [Fact]
    public void Serializer_rejects_legacy_canvas_reference_instead_of_reinterpreting_it() {
        var root = JsonNode.Parse(File.ReadAllText(GetTemplatePath("minimal")))!.AsObject();
        root["canvas"]!["reference"] = "height";

        Assert.Throws<System.Text.Json.JsonException>(() => _serializer.Deserialize(root.ToJsonString()));
    }

    [Fact]
    public void Create_render_plan_preserves_the_minimal_template_frame() {
        var template = LoadTemplate("minimal");

        var renderPlan = _renderer.CreateRenderPlan(template, new RasterImageSize(1000, 500));

        Assert.Equal(20, renderPlan.Layout.FrameThickness.Top);
        Assert.Equal(new ArgbColor(255, 255, 255, 255), renderPlan.TopFrameColor);
        Assert.Equal(renderPlan.TopFrameColor, renderPlan.RightFrameColor);
        Assert.Equal(renderPlan.TopFrameColor, renderPlan.BottomFrameColor);
        Assert.Equal(renderPlan.TopFrameColor, renderPlan.LeftFrameColor);
    }

    [Fact]
    public void Create_render_plan_rejects_information_bars_until_a_later_phase() {
        var template = LoadTemplate("classic_camera");

        Assert.Throws<NotSupportedException>(() =>
            _renderer.CreateRenderPlan(template, new RasterImageSize(1000, 500)));
    }

    private WatermarkTemplate LoadTemplate(string templateDirectory) {
        return _serializer.Deserialize(File.ReadAllText(GetTemplatePath(templateDirectory)));
    }

    private static string GetTemplatePath(string templateDirectory) {
        return Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", templateDirectory, "template.json");
    }
}
