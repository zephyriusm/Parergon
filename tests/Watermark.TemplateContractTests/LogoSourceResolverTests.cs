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
    public void Auto_without_a_make_match_resolves_to_no_logo(string? cameraMake) {
        var resolver = new LogoSourceResolver(new LogoRegistry());

        Assert.False(resolver.TryResolve(LogoSource.Auto, cameraMake, out var logo));
        Assert.Null(logo);
    }

    [Fact]
    public void Registered_and_none_sources_are_explicit_and_type_safe() {
        var resolver = new LogoSourceResolver(new LogoRegistry());

        Assert.True(resolver.TryResolve(
            LogoSource.Registered("brand.nikon"),
            cameraMake: null,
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
}
