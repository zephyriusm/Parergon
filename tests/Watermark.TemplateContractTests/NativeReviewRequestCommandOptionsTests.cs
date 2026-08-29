using Watermark.App.Services.Native;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class NativeReviewRequestCommandOptionsTests
{
    [Fact]
    public void Parse_creates_a_no_gui_native_review_request_command()
    {
        var command = NativeReviewRequestCommandOptions.Parse([
            "native-review-request",
            "--input",
            "input.jpg",
            "--template",
            "template.json",
            "--output",
            "output.png",
            "--request",
            "request.json",
        ]);

        Assert.Equal("input.jpg", command.InputPath);
        Assert.Equal("template.json", command.TemplatePath);
        Assert.Equal("output.png", command.OutputPath);
        Assert.Equal("request.json", command.RequestPath);
    }

    [Fact]
    public void Parse_rejects_missing_duplicate_and_unknown_review_options()
    {
        var missing = Assert.Throws<ArgumentException>(() => NativeReviewRequestCommandOptions.Parse([
            "native-review-request",
            "--input",
            "input.jpg",
        ]));
        var duplicate = Assert.Throws<ArgumentException>(() => NativeReviewRequestCommandOptions.Parse([
            "native-review-request",
            "--input",
            "first.jpg",
            "--input",
            "second.jpg",
            "--template",
            "template.json",
            "--output",
            "output.png",
            "--request",
            "request.json",
        ]));
        var unknown = Assert.Throws<ArgumentException>(() => NativeReviewRequestCommandOptions.Parse([
            "native-review-request",
            "--input",
            "input.jpg",
            "--template",
            "template.json",
            "--output",
            "output.png",
            "--request",
            "request.json",
            "--destination",
            "unused.png",
        ]));

        Assert.Contains("requires --input, --template, --output, and --request", missing.Message);
        Assert.Contains("may only be specified once", duplicate.Message);
        Assert.Contains("Unknown native review request option", unknown.Message);
    }
}
