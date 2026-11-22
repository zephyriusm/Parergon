using Parergon.App.Models.Logos;
using Parergon.App.Services.Logos;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LogoSizingRuleRegistryTests
{
    [Theory]
    [InlineData(189, 100, "compact")]
    [InlineData(190, 100, "wide")]
    [InlineData(191, 100, "wide")]
    [InlineData(100, 200, "compact")]
    public void Default_rules_select_the_container_from_intrinsic_aspect_ratio(
        int width, int height, string expectedRuleId)
    {
        var rule = LogoSizingRule.Select(new LogoIntrinsicSize(width, height));

        Assert.Equal(expectedRuleId, rule.Id);
    }

    [Fact]
    public void Omitted_rules_use_the_default_containers_for_version_three_manifests()
    {
        var registry = CreateRegistry(null, 500, 100);

        var resource = Assert.Single(registry.Resources);
        var resolved = registry.ResolveRequired("shape.test");

        Assert.Empty(registry.Warnings);
        Assert.Equal(new LogoSizingRule("wide", 1.9m, 160m, 40m), resource.SizingRule);
        Assert.Same(resource.SizingRule, resolved.SizingRule);
    }

    [Theory]
    [InlineData(799, "wide")]
    [InlineData(800, "ultrawide")]
    [InlineData(1300, "ultrawide")]
    public void An_additional_manifest_threshold_selects_a_new_container_without_code_changes(
        int width, string expectedRuleId)
    {
        var registry = CreateRegistry("""
                                      [
                                        { "id": "compact", "minAspectRatio": 0, "widthLogical": 75, "heightLogical": 75 },
                                        { "id": "wide", "minAspectRatio": 1.9, "widthLogical": 160, "heightLogical": 40 },
                                        { "id": "ultrawide", "minAspectRatio": 8, "widthLogical": 240, "heightLogical": 40 }
                                      ]
                                      """, width, 100);

        var resolved = registry.ResolveRequired("shape.test");

        Assert.Empty(registry.Warnings);
        Assert.Equal(expectedRuleId, resolved.SizingRule!.Id);
        if (expectedRuleId == "ultrawide")
        {
            Assert.Equal(240m, resolved.SizingRule.WidthLogical);
            Assert.Equal(40m, resolved.SizingRule.HeightLogical);
        }
    }

    [Fact]
    public void Primary_design_keeps_one_rule_when_color_variants_have_different_intrinsic_sizes()
    {
        var registry = CreateRegistry("""
                                      [
                                        { "id": "compact", "minAspectRatio": 0, "widthLogical": 60, "heightLogical": 60 },
                                        { "id": "wide", "minAspectRatio": 1.9, "widthLogical": 180, "heightLogical": 35 }
                                      ]
                                      """, 190, 100);

        var resolved = registry.ResolveRequired("shape.test");

        Assert.Empty(registry.Warnings);
        Assert.Equal(new LogoIntrinsicSize(190m, 100m), resolved.IntrinsicSize);
        Assert.Equal(new LogoIntrinsicSize(380m, 200m), resolved.WhiteVariant!.IntrinsicSize);
        Assert.Equal(new LogoSizingRule("wide", 1.9m, 180m, 35m), resolved.SizingRule);
        Assert.Same(Assert.Single(registry.Resources).SizingRule, resolved.SizingRule);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[1]")]
    [InlineData("[]")]
    [InlineData("[null]")]
    [InlineData("[{\"id\":\"\",\"minAspectRatio\":0,\"widthLogical\":75,\"heightLogical\":75}]")]
    [InlineData("[{\"id\":\"compact\",\"minAspectRatio\":1,\"widthLogical\":75,\"heightLogical\":75}]")]
    [InlineData("[{\"id\":\"compact\",\"minAspectRatio\":-1,\"widthLogical\":75,\"heightLogical\":75}]")]
    [InlineData("[{\"id\":\"compact\",\"minAspectRatio\":0,\"widthLogical\":0,\"heightLogical\":75}]")]
    [InlineData("[{\"id\":\"compact\",\"minAspectRatio\":0,\"widthLogical\":75,\"heightLogical\":-1}]")]
    [InlineData("[{\"id\":\"compact\",\"widthLogical\":75,\"heightLogical\":75}]")]
    [InlineData("[{\"id\":\"compact\",\"minAspectRatio\":0,\"heightLogical\":75}]")]
    [InlineData("[{\"id\":\"compact\",\"minAspectRatio\":0,\"widthLogical\":75}]")]
    [InlineData("""
                [
                  { "id": "compact", "minAspectRatio": 0, "widthLogical": 75, "heightLogical": 75 },
                  { "id": "compact", "minAspectRatio": 1.9, "widthLogical": 160, "heightLogical": 40 }
                ]
                """)]
    [InlineData("""
                [
                  { "id": "compact", "minAspectRatio": 0, "widthLogical": 75, "heightLogical": 75 },
                  { "id": "wide", "minAspectRatio": 0, "widthLogical": 160, "heightLogical": 40 }
                ]
                """)]
    [InlineData("""
                [
                  { "id": "compact", "minAspectRatio": 0, "widthLogical": 75, "heightLogical": 75 },
                  { "id": "wide", "minAspectRatio": 3, "widthLogical": 160, "heightLogical": 40 },
                  { "id": "ultrawide", "minAspectRatio": 2, "widthLogical": 240, "heightLogical": 40 }
                ]
                """)]
    public void Invalid_sizing_configuration_rejects_the_entire_brand_manifest(string sizingRules)
    {
        var registry = CreateRegistry(sizingRules, 500, 100);

        Assert.Empty(registry.Resources);
        Assert.Contains(registry.Warnings, warning => warning.Code == LogoRegistryWarningCode.ManifestInvalid);
    }

    private static LogoRegistry CreateRegistry(string? sizingRules, int width, int height)
    {
        var sizingProperty = sizingRules is null ? string.Empty : $"\"sizingRules\": {sizingRules},";
        var directory = CreateManifestDirectory($$"""
                                                  {
                                                    "version": 3,
                                                    {{sizingProperty}}
                                                    "brands": [{ "id": "brand.test", "name": "Test",
                                                      "logos": [{ "id": "shape.test", "name": "Test",
                                                        "variants": { "black": "black.svg", "white": "white.svg" }
                                                      }]
                                                    }]
                                                  }
                                                  """, width, height);
        return new LogoRegistry(new LogoRegistryOptions(directory));
    }

    private static string CreateManifestDirectory(string manifest, int width, int height)
    {
        var directory = Path.Combine(Path.GetTempPath(), "logo-sizing-fixtures-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "logos.json"), manifest);
        File.WriteAllText(Path.Combine(directory, "black.svg"),
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}\" height=\"{height}\"><rect width=\"{width}\" height=\"{height}\" fill=\"black\"/></svg>");
        File.WriteAllText(Path.Combine(directory, "white.svg"),
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width * 2}\" height=\"{height * 2}\"><rect width=\"{width * 2}\" height=\"{height * 2}\" fill=\"white\"/></svg>");
        return directory;
    }
}
