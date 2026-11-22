using Parergon.App.Models.Logos;
using Parergon.App.Services.Logos;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LogoRegistryTests
{
    [Fact]
    public void Resolve_required_uses_the_real_nikon_svg_intrinsic_dimensions()
    {
        var registry = new LogoRegistry();

        var logo = registry.ResolveRequired("brand.nikon");

        Assert.Equal(LogoFormat.Svg, logo.Format);
        Assert.Equal(200m, logo.IntrinsicSize.WidthPx);
        Assert.Equal(200m, logo.IntrinsicSize.HeightPx);
        Assert.True(logo.PreserveColor);
        Assert.Equal(
            Path.Combine(AppContext.BaseDirectory, "assets", "logos", "Nikon-color.svg"),
            logo.AbsolutePath);
    }

    [Fact]
    public void Resolve_required_reads_svg_dimensions_from_the_registry_fixture()
    {
        var fixtureDirectory = Path.Combine(AppContext.BaseDirectory, "fixtures");
        var registry         = new LogoRegistry(new LogoRegistryOptions(fixtureDirectory));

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

        var exception = Assert.Throws<LogoResolutionException>(() => registry.ResolveRequired("missing.logo"));

        Assert.Equal(LogoResolutionErrorCode.UnknownLogo, exception.Code);
        Assert.Contains("missing.logo", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_required_reports_a_registered_but_missing_file()
    {
        var fixtureDirectory = Path.Combine(AppContext.BaseDirectory, "fixtures");
        var registry         = new LogoRegistry(new LogoRegistryOptions(fixtureDirectory));

        var exception = Assert.Throws<LogoResolutionException>(() => registry.ResolveRequired("missing.fixture"));

        Assert.Equal(LogoResolutionErrorCode.LogoFileUnavailable, exception.Code);
        Assert.Contains("missing.fixture", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Try_resolve_asset_id_by_make_matches_normalized_make_with_longest_pattern()
    {
        var registry = new LogoRegistry();

        Assert.Equal("brand.nikon", registry.TryResolveAssetIdByMake("NIKON CORPORATION"));
        Assert.Equal("brand.pentax", registry.TryResolveAssetIdByMake("PENTAX RICOH IMAGING"));
        var sonyId = registry.TryResolveAssetIdByMake("sony");
        Assert.Equal("brand.sony.s", sonyId);
        var sony = registry.ResolveRequired(sonyId!);
        Assert.True(sony.PreserveColor);
        Assert.EndsWith("Sony_S_Color.svg", sony.AbsolutePath, StringComparison.Ordinal);
        Assert.Null(registry.TryResolveAssetIdByMake("UNKNOWN MAKE"));
        Assert.Null(registry.TryResolveAssetIdByMake("   "));
        Assert.Null(registry.TryResolveAssetIdByMake(null));
    }

    [Fact]
    public void Try_get_fallback_asset_id_returns_the_single_declared_fallback()
    {
        Assert.Equal("brand.nikon", new LogoRegistry().TryGetFallbackAssetId());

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

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Load_rejects_flat_logo_manifests(int version)
    {
        var directory = CreateTempManifestDirectory(
            $$"""
              {
                "version": {{version}},
                "logos": [
                  { "id": "legacy", "file": "legacy.png", "format": "png" }
                ]
              }
              """);

        var registry = new LogoRegistry(new LogoRegistryOptions(directory));

        Assert.Contains(
            registry.Warnings,
            warning => warning.Code == LogoRegistryWarningCode.ManifestInvalid
                       && warning.Message.Contains("3", StringComparison.Ordinal));
        Assert.Empty(registry.Resources);
    }

    [Fact]
    public void Load_reports_duplicate_fallbacks_and_keeps_the_first()
    {
        var directory = CreateTempManifestDirectory(
            """
            {
              "version": 3,
              "brands": [
                { "id": "brand.first", "name": "First", "fallback": true,
                  "logos": [{ "id": "first", "name": "First", "variants": { "color": "one.png" } }] },
                { "id": "brand.second", "name": "Second", "fallback": true,
                  "logos": [{ "id": "second", "name": "Second", "variants": { "color": "two.png" } }] }
              ]
            }
            """);

        var registry = new LogoRegistry(new LogoRegistryOptions(directory));

        Assert.Contains(
            registry.Warnings,
            warning => warning.Code == LogoRegistryWarningCode.MultipleFallbackLogos);
        Assert.Null(registry.TryGetFallbackAssetId());
    }

    [Fact]
    public void Product_registry_contains_only_available_svg_shapes_without_warnings()
    {
        var registry = new LogoRegistry();

        Assert.Empty(registry.Warnings);
        Assert.NotEmpty(registry.Resources);
        Assert.All(registry.Resources, resource =>
        {
            Assert.True(resource.IsAvailable, resource.Id);
            Assert.Equal(LogoFormat.Svg, resource.Format);
            Assert.NotNull(resource.IntrinsicSize);
        });
        var sony = registry.Resources.Where(resource => resource.BrandId == "brand.sony").ToArray();
        Assert.Equal(new[] { "brand.sony.s", "brand.sony.g", "brand.sony.g-master", "brand.sony.alpha" },
            sony.Select(resource => resource.Id));
        Assert.All(sony.Take(3), resource =>
        {
            Assert.True(resource.ColorVariant?.IsAvailable);
            Assert.Null(resource.BlackVariant);
            Assert.Null(resource.WhiteVariant);
        });
        Assert.Null(sony[3].ColorVariant);
        Assert.True(sony[3].BlackVariant?.IsAvailable);
        Assert.EndsWith("Sony_Alpha_Black.svg", sony[3].BlackVariant!.AbsolutePath, StringComparison.Ordinal);
        Assert.Null(sony[3].WhiteVariant);
        Assert.Null(registry.Resources.FirstOrDefault(resource => resource.Id == "brand.sony.simple"));
        Assert.Equal(2, registry.Resources.Count(resource => resource.BrandId == "brand.hasselblad"));
    }

    [Fact]
    public void Auto_prefers_color_across_shapes_then_uses_manifest_order_while_manual_keeps_its_shape()
    {
        var directory = CreateVariantManifest("""
                                              { "version": 3, "brands": [{ "id": "brand.test", "name": "Test", "makePatterns": ["TEST"],
                                                "logos": [
                                                  { "id": "shape.mono", "name": "Mono", "variants": { "black": "black.svg", "white": "white.svg" } },
                                                  { "id": "shape.first-color", "name": "First color", "variants": { "color": "color.svg" } },
                                                  { "id": "shape.second-color", "name": "Second color", "variants": { "color": "color.svg" } }
                                                ] }] }
                                              """);
        var registry = new LogoRegistry(new LogoRegistryOptions(directory));
        Assert.Empty(registry.Warnings);
        var automaticId = registry.TryResolveAssetIdByMake("TEST CAMERA");
        Assert.Equal("shape.first-color", automaticId);
        var automatic = registry.ResolveRequired(automaticId!);
        Assert.Equal("shape.first-color", automatic.AssetId);
        Assert.True(automatic.PreserveColor);
        var manual = registry.ResolveRequired("shape.mono");
        Assert.Equal("shape.mono", manual.AssetId);
        Assert.False(manual.PreserveColor);
        Assert.EndsWith("black.svg", manual.BlackVariant!.AbsolutePath, StringComparison.Ordinal);
        Assert.EndsWith("white.svg", manual.WhiteVariant!.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_color_falls_back_to_the_same_shapes_available_monochrome_variants()
    {
        var directory = CreateVariantManifest("""
                                              { "version": 3, "brands": [{ "id": "brand.test", "name": "Test", "makePatterns": ["TEST"],
                                                "logos": [{ "id": "shape.test", "name": "Test", "variants": {
                                                  "color": "missing.svg", "black": "black.svg", "white": "white.svg"
                                                } }] }] }
                                              """);
        var registry = new LogoRegistry(new LogoRegistryOptions(directory));

        var logo = registry.ResolveRequired("shape.test");

        Assert.False(logo.PreserveColor);
        Assert.Equal("shape.test", registry.TryResolveAssetIdByMake("TEST"));
        Assert.EndsWith("black.svg", logo.AbsolutePath, StringComparison.Ordinal);
        Assert.NotNull(logo.WhiteVariant);
        Assert.Contains(registry.Warnings, warning => warning.Code == LogoRegistryWarningCode.LogoFileUnavailable);
    }

    [Fact]
    public void Svg_point_units_and_an_external_doctype_load_without_resolving_external_resources()
    {
        var directory = CreateVariantManifest("""
                                              { "version": 3, "brands": [{ "id": "brand.test", "name": "Test",
                                                "logos": [{ "id": "shape.test", "name": "Test", "variants": { "black": "units.svg" } }] }] }
                                              """);
        File.WriteAllText(Path.Combine(directory, "units.svg"), """
                                                                <!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd">
                                                                <svg xmlns="http://www.w3.org/2000/svg" width="72pt" height="36pt" viewBox="0 0 120 60"><path d="M0 0H120V60H0Z"/></svg>
                                                                """);
        var registry = new LogoRegistry(new LogoRegistryOptions(directory));

        var logo = registry.ResolveRequired("shape.test");

        Assert.Empty(registry.Warnings);
        Assert.Equal(new LogoIntrinsicSize(96m, 48m), logo.IntrinsicSize);
    }

    [Fact]
    public void A_mismatched_white_canvas_is_disabled_instead_of_stretching_the_shape()
    {
        var directory = CreateVariantManifest("""
                                              { "version": 3, "brands": [{ "id": "brand.test", "name": "Test",
                                                "logos": [{ "id": "shape.test", "name": "Test", "variants": {
                                                  "black": "black.svg", "white": "square.svg"
                                                } }] }] }
                                              """);
        File.WriteAllText(Path.Combine(directory, "square.svg"),
            """<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100"><path fill="white" d="M0 0H100V100H0Z"/></svg>""");
        var registry = new LogoRegistry(new LogoRegistryOptions(directory));

        var logo = registry.ResolveRequired("shape.test");

        Assert.NotNull(logo.BlackVariant);
        Assert.Null(logo.WhiteVariant);
        Assert.Contains(registry.Warnings, warning => warning.Code == LogoRegistryWarningCode.InvalidLogoEntry);
    }

    private static string CreateVariantManifest(string manifest)
    {
        var directory = CreateTempManifestDirectory(manifest);
        foreach (var (name, color) in new[] { ("black", "black"), ("white", "white"), ("color", "red") })
        {
            File.WriteAllText(Path.Combine(directory, name + ".svg"),
                $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"20\"><path fill=\"{color}\" d=\"M0 0H100V20H0Z\"/></svg>");
        }

        return directory;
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
