using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class RenderCommandOptionsTests
{
    [Fact]
    public void Parse_creates_a_minimal_render_request()
    {
        var request = RenderCommandOptions.Parse([
            "render",
            "--input",
            "input.jpg",
            "--template",
            "minimal.json",
            "--output",
            "output.jpg",
        ]);

        Assert.Equal("input.jpg", request.InputPath);
        Assert.Equal("minimal.json", request.TemplatePath);
        Assert.Equal("output.jpg", request.OutputPath);
        Assert.Equal(95, request.JpegQuality);
    }

    [Fact]
    public void Parse_rejects_missing_required_options()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            RenderCommandOptions.Parse([
                "render",
                "--input",
                "input.jpg",
            ]));

        Assert.Contains("requires --input, --template, and --output", exception.Message);
    }

    [Fact]
    public void Parse_rejects_duplicate_and_unknown_options()
    {
        var duplicateException = Assert.Throws<ArgumentException>(() =>
            RenderCommandOptions.Parse([
                "render",
                "--input",
                "first.jpg",
                "--input",
                "second.jpg",
                "--template",
                "minimal.json",
                "--output",
                "output.jpg",
            ]));
        var unknownException = Assert.Throws<ArgumentException>(() =>
            RenderCommandOptions.Parse([
                "render",
                "--input",
                "input.jpg",
                "--template",
                "minimal.json",
                "--destination",
                "output.jpg",
            ]));

        Assert.Contains("only be specified once", duplicateException.Message);
        Assert.Contains("Unknown render option", unknownException.Message);
    }
}
