using Watermark.App.Models.Logos;
using Watermark.App.Services.Logos;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class LogoSourceResolverTests {
    [Fact]
    public void Auto_resolves_case_insensitive_make_without_using_the_fallback() {
        var resolver = new LogoSourceResolver(new LogoRegistry());

        Assert.True(resolver.TryResolve(LogoSource.Auto, "sony", out var logo));
        Assert.Equal("brand.sony-alpha", logo!.AssetId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Unknown manufacturer")]
    public void Auto_without_a_make_match_resolves_to_nikon(string? cameraMake) {
        var resolver = new LogoSourceResolver(new LogoRegistry());

        Assert.True(resolver.TryResolve(LogoSource.Auto, cameraMake, out var logo));
        Assert.Equal("brand.nikon", logo!.AssetId);
    }

    [Fact]
    public void Registered_and_none_sources_are_explicit_and_type_safe() {
        var resolver = new LogoSourceResolver(new LogoRegistry());

        Assert.True(resolver.TryResolve(
            LogoSource.Registered("brand.nikon"),
            cameraMake: "SONY",
            out var registered));
        Assert.Equal("brand.nikon", registered!.AssetId);

        Assert.False(resolver.TryResolve(LogoSource.None, cameraMake: "NIKON", out var none));
        Assert.Null(none);
        Assert.False(resolver.TryResolve(
            LogoSource.Registered("unknown.logo"),
            cameraMake: null,
            out var unknown));
        Assert.Null(unknown);
    }

    [Fact]
    public void Auto_falls_back_when_the_matched_resource_is_unavailable() {
        var directory = Path.Combine(Path.GetTempPath(), "watermark-unavailable-logo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "assets", "logos", "nikon.png"), Path.Combine(directory, "nikon.png"));
        File.WriteAllText(Path.Combine(directory, "logos.json"), """
            {
              "version": 2,
              "logos": [
                { "id": "brand.sony-alpha", "file": "missing.png", "format": "png", "makePatterns": ["SONY"] },
                { "id": "brand.nikon", "file": "nikon.png", "format": "png", "fallback": true }
              ]
            }
            """);
        var resolver = new LogoSourceResolver(new LogoRegistry(new LogoRegistryOptions(directory)));

        Assert.True(resolver.TryResolve(LogoSource.Auto, "SONY", out var auto));
        Assert.Equal("brand.nikon", auto!.AssetId);
        Assert.False(resolver.TryResolve(LogoSource.Registered("brand.sony-alpha"), "SONY", out var registered));
        Assert.Null(registered);
        Assert.False(resolver.TryResolve(LogoSource.None, "SONY", out var none));
        Assert.Null(none);
    }
}
