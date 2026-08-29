using Watermark.App.Models.Logos;
using Watermark.App.Services.Logos;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class LogoRegistryTests
{
    [Fact]
    public void Resolve_required_uses_the_real_nikon_png_intrinsic_dimensions()
    {
        var registry = new LogoRegistry();

        var logo = registry.ResolveRequired("brand.nikon");

        Assert.Equal(LogoFormat.Png, logo.Format);
        Assert.Equal(2500m, logo.IntrinsicSize.WidthPx);
        Assert.Equal(2500m, logo.IntrinsicSize.HeightPx);
        Assert.Equal(
            Path.Combine(AppContext.BaseDirectory, "assets", "logos", "nikon.png"),
            logo.AbsolutePath);
    }

    [Fact]
    public void Resolve_required_reads_svg_dimensions_from_the_registry_fixture()
    {
        var fixtureDirectory = Path.Combine(AppContext.BaseDirectory, "fixtures");
        var registry = new LogoRegistry(new LogoRegistryOptions(fixtureDirectory));

        var logo = registry.ResolveRequired("fixture.svg");

        Assert.Equal(LogoFormat.Svg, logo.Format);
        Assert.Equal(120m, logo.IntrinsicSize.WidthPx);
        Assert.Equal(40m, logo.IntrinsicSize.HeightPx);
        Assert.EndsWith("logo-registry.svg", logo.AbsolutePath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Resolve_required_reports_an_unknown_logical_id_without_falling_back_to_a_path()
    {
        var registry = new LogoRegistry();

        var exception = Assert.Throws<LogoResolutionException>(
            () => registry.ResolveRequired("missing.logo"));

        Assert.Equal(LogoResolutionErrorCode.UnknownLogo, exception.Code);
        Assert.Contains("missing.logo", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_required_reports_a_registered_but_missing_file()
    {
        var fixtureDirectory = Path.Combine(AppContext.BaseDirectory, "fixtures");
        var registry = new LogoRegistry(new LogoRegistryOptions(fixtureDirectory));

        var exception = Assert.Throws<LogoResolutionException>(
            () => registry.ResolveRequired("missing.fixture"));

        Assert.Equal(LogoResolutionErrorCode.LogoFileUnavailable, exception.Code);
        Assert.Contains("missing.fixture", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Try_resolve_asset_id_by_make_matches_normalized_make_with_longest_pattern()
    {
        var registry = new LogoRegistry();

        Assert.Equal("brand.nikon", registry.TryResolveAssetIdByMake("NIKON CORPORATION"));
        Assert.Equal("brand.pentax", registry.TryResolveAssetIdByMake("PENTAX RICOH IMAGING"));
        Assert.Equal("brand.sony-alpha", registry.TryResolveAssetIdByMake("sony"));
        Assert.Null(registry.TryResolveAssetIdByMake("UNKNOWN MAKE"));
        Assert.Null(registry.TryResolveAssetIdByMake("   "));
        Assert.Null(registry.TryResolveAssetIdByMake(null));
    }

    [Fact]
    public void Try_get_fallback_asset_id_returns_the_single_declared_fallback()
    {
        Assert.Equal("brand.empty", new LogoRegistry().TryGetFallbackAssetId());

        var fixtureDirectory = Path.Combine(AppContext.BaseDirectory, "fixtures");
        Assert.Equal(
            "fixture.fallback",
            new LogoRegistry(new LogoRegistryOptions(fixtureDirectory)).TryGetFallbackAssetId());
    }

    [Fact]
    public void Resources_expose_display_names_without_exposing_picker_paths()
    {
        var registry = new LogoRegistry();

        var nikon = Assert.Single(registry.Resources, resource => resource.Id == "brand.nikon");

        Assert.Equal("Nikon", nikon.DisplayName);
        Assert.True(nikon.IsAvailable);
        Assert.DoesNotContain(".png", nikon.DisplayName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Load_rejects_version_1_manifests()
    {
        var directory = CreateTempManifestDirectory(
            """
            {
              "version": 1,
              "logos": [
                { "id": "legacy", "file": "legacy.png", "format": "png" }
              ]
            }
            """);

        var registry = new LogoRegistry(new LogoRegistryOptions(directory));

        Assert.Contains(
            registry.Warnings,
            warning => warning.Code == LogoRegistryWarningCode.ManifestInvalid
                && warning.Message.Contains("version 2", StringComparison.Ordinal));
        Assert.Empty(registry.Resources);
    }

    [Fact]
    public void Load_reports_duplicate_fallbacks_and_keeps_the_first()
    {
        var directory = CreateTempManifestDirectory(
            """
            {
              "version": 2,
              "logos": [
                { "id": "first", "file": "one.png", "format": "png", "fallback": true },
                { "id": "second", "file": "two.png", "format": "png", "fallback": true }
              ]
            }
            """);

        var registry = new LogoRegistry(new LogoRegistryOptions(directory));

        Assert.Contains(
            registry.Warnings,
            warning => warning.Code == LogoRegistryWarningCode.MultipleFallbackLogos);
        Assert.Equal("first", registry.TryGetFallbackAssetId());
    }

    private static string CreateTempManifestDirectory(string manifestJson)
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "watermark-logo-fixtures-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "logos.json"), manifestJson);
        return directory;
    }
}
