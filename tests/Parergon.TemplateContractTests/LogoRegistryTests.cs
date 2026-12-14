using System.Text.Json;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Logos;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LogoRegistryTests
{
    private const string FixtureLogoSvg =
        "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"120\" height=\"40\" viewBox=\"0 0 120 40\"/>";

    [Fact]
    public void Bundled_nikon_symbol_and_wordmark_resolve_with_expected_kinds_and_sizes()
    {
        var registry = new LogoRegistry();

        var symbol   = registry.ResolveRequired("brand.nikon.symbol");
        var wordmark = registry.ResolveRequired("brand.nikon.wordmark");

        Assert.Equal("brand.nikon.symbol", symbol.AssetId);
        Assert.Equal(LogoKind.Symbol, symbol.Kind);
        Assert.True(symbol.PreserveColor);
        Assert.True(symbol.HasColor);
        Assert.False(symbol.IsMonochromeOnly);
        Assert.Equal(LogoFormat.Svg, symbol.Format);
        Assert.Equal(new LogoIntrinsicSize(200m, 200m), symbol.IntrinsicSize);
        Assert.True(File.Exists(symbol.AbsolutePath));

        Assert.Equal("brand.nikon.wordmark", wordmark.AssetId);
        Assert.Equal(LogoKind.Wordmark, wordmark.Kind);
        Assert.False(wordmark.PreserveColor);
        Assert.True(wordmark.IsMonochromeOnly);
        Assert.NotNull(wordmark.MonoVariant);
        Assert.Equal(new LogoIntrinsicSize(885m, 245m), wordmark.IntrinsicSize);
    }

    [Fact]
    public void Missing_logo_throws_structured_unknown_logo_error()
    {
        var registry = new LogoRegistry();

        var error = Assert.Throws<LogoResolutionException>(() => registry.ResolveRequired("brand.missing"));

        Assert.Equal(LogoResolutionErrorCode.UnknownLogo, error.Code);
    }

    [Fact]
    public void Broken_file_path_is_reported_before_resolution_fails()
    {
        var fixtureDirectory = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var registry         = new LogoRegistry(new LogoRegistryOptions(fixtureDirectory));
        var broken           = registry.TryGet("brand.fixture.missing");

        Assert.NotNull(broken);
        Assert.False(broken.IsAvailable);
        Assert.Contains(registry.Warnings, warning =>
            warning.Code == LogoRegistryWarningCode.LogoFileUnavailable
         && warning.Path == broken.AbsolutePath);

        var error = Assert.Throws<LogoResolutionException>(() => registry.ResolveRequired("brand.fixture.missing"));

        Assert.Equal(LogoResolutionErrorCode.LogoFileUnavailable, error.Code);
    }

    [Fact]
    public void Make_resolver_handles_preferred_kind_and_unknown_makers()
    {
        var registry = new LogoRegistry();

        // Nikon: Symbol 优先返回 symbol，Wordmark 优先返回 wordmark
        Assert.Equal("brand.nikon.symbol", registry.TryResolveAssetIdByMake("NIKON CORPORATION", LogoPreference.Symbol));
        Assert.Equal("brand.nikon.wordmark", registry.TryResolveAssetIdByMake("nikon", LogoPreference.Wordmark));

        // Sony: Symbol 优先返回 symbol，Wordmark 优先返回 wordmark，且不误选 extras
        Assert.Equal("brand.sony.symbol", registry.TryResolveAssetIdByMake("SONY", LogoPreference.Symbol));
        Assert.Equal("brand.sony.wordmark", registry.TryResolveAssetIdByMake("SONY", LogoPreference.Wordmark));

        // Fujifilm 只有 wordmark：allowOtherKind=true 时回退到 wordmark，allowOtherKind=false 时返回 null
        Assert.Equal("brand.fujifilm.wordmark",
            registry.TryResolveAssetIdByMake("FUJIFILM", LogoPreference.Symbol, allowOtherKind: true));
        Assert.Null(registry.TryResolveAssetIdByMake("FUJIFILM", LogoPreference.Symbol, allowOtherKind: false));

        // Apple 声明了 wordmark: "@symbol"，因此 Wordmark 偏好同样合法命中 symbol
        Assert.Equal("brand.apple.symbol",
            registry.TryResolveAssetIdByMake("Apple", LogoPreference.Wordmark, allowOtherKind: true));
        Assert.Equal("brand.apple.symbol",
            registry.TryResolveAssetIdByMake("Apple", LogoPreference.Wordmark, allowOtherKind: false));

        // Canon 仅声明了 wordmark 且无 alias：Symbol + allowOtherKind=false 时返回 null
        Assert.Equal("brand.canon.wordmark",
            registry.TryResolveAssetIdByMake("Canon", LogoPreference.Symbol, allowOtherKind: true));
        Assert.Null(registry.TryResolveAssetIdByMake("Canon", LogoPreference.Symbol, allowOtherKind: false));

        // Xiaomi 使用小米颜色图标，Huawei 使用 Xmage，OPPO 使用彩色文字标 + 单色备用
        Assert.Equal("brand.xiaomi.symbol", registry.TryResolveAssetIdByMake("Xiaomi", LogoPreference.Wordmark));
        Assert.Equal("brand.huawei.wordmark", registry.TryResolveAssetIdByMake("HUAWEI", LogoPreference.Symbol));
        Assert.Equal("brand.oppo.wordmark", registry.TryResolveAssetIdByMake("OPPO", LogoPreference.Symbol));

        // 已移除全局伪造兜底：未知厂商返回 null
        Assert.Null(registry.TryResolveAssetIdByMake("MAMIYA"));
        Assert.Null(registry.TryResolveAssetIdByMake("  "));
        Assert.Null(registry.TryResolveAssetIdByMake(null));
    }

    [Fact]
    public void Bundled_manifest_exposes_brand_slots_color_modes_and_extras()
    {
        var registry = new LogoRegistry();

        Assert.Empty(registry.Warnings);

        // Sony: symbol + wordmark + Alpha/G/G Master extras
        var sony = registry.Resources.Where(resource => resource.BrandId == "brand.sony").ToArray();
        Assert.Equal(new[]
            {
                "brand.sony.symbol",
                "brand.sony.wordmark",
                "brand.sony.alpha",
                "brand.sony.g",
                "brand.sony.g-master"
            },
            sony.Select(resource => resource.Id).ToArray());
        Assert.False(sony[0].IsExtra);
        Assert.False(sony[1].IsExtra);
        Assert.True(sony[2].IsExtra);
        Assert.True(sony[2].IsMonochromeOnly);
        Assert.EndsWith("alpha.svg", sony[2].MonoVariant!.AbsolutePath, StringComparison.Ordinal);

        // Fujifilm: color + onDark 双彩色变体
        var fuji = registry.TryGet("brand.fujifilm.wordmark")!;
        Assert.Equal(LogoKind.Wordmark, fuji.Kind);
        Assert.True(fuji.HasColor);
        Assert.False(fuji.IsMonochromeOnly);
        Assert.NotNull(fuji.ColorVariant);
        Assert.NotNull(fuji.OnDarkVariant);
        Assert.Null(fuji.MonoVariant);

        // Leica: 彩色文字 + 单色文字同时存在
        var leicaWordmark = registry.TryGet("brand.leica.wordmark")!;
        Assert.True(leicaWordmark.HasColor);
        Assert.False(leicaWordmark.IsMonochromeOnly);
        Assert.NotNull(leicaWordmark.ColorVariant);
        Assert.NotNull(leicaWordmark.MonoVariant);

        // Xiaomi & Huawei alias 去重：只各自注册一条记录
        Assert.Single(registry.Resources, resource => resource.BrandId == "brand.xiaomi");
        Assert.Single(registry.Resources, resource => resource.BrandId == "brand.huawei");
        Assert.Equal(2, registry.Resources.Count(resource => resource.BrandId == "brand.hasselblad"));
    }

    [Fact]
    public void Extras_are_excluded_from_auto_make_matching()
    {
        var directory = CreateTempDirectory();
        WriteSvg(Path.Combine(directory, "gmaster.svg"), 100, 100);
        File.WriteAllText(Path.Combine(directory, "logos.json"),
            """
            {
              "version": 4,
              "brands": [
                {
                  "name": "OnlyExtra",
                  "match": ["ONLYEXTRA", "GM"],
                  "extras": [
                    { "name": "G Master", "symbol": { "mono": "gmaster.svg" } }
                  ]
                }
              ]
            }
            """);

        var registry = new LogoRegistry(new LogoRegistryOptions(directory));

        Assert.Single(registry.Resources);
        Assert.True(registry.Resources[0].IsExtra);
        Assert.Null(registry.TryResolveAssetIdByMake("ONLYEXTRA"));
        Assert.Null(registry.TryResolveAssetIdByMake("GM"));
    }

    [Fact]
    public void Manifest_supports_jsonc_comments_trailing_commas_slugs_dir_and_case_insensitive_lookup()
    {
        var directory = CreateTempDirectory();
        var subDir    = Path.Combine(directory, "hassel_dir");
        Directory.CreateDirectory(subDir);
        WriteSvg(Path.Combine(subDir, "sym.svg"), 120, 120);
        WriteSvg(Path.Combine(subDir, "word.svg"), 360, 60);

        File.WriteAllText(Path.Combine(directory, "logos.json"),
            """
            {
              // 顶部注释
              "version": 4,
              "brands": [
                {
                  /* 多行注释与 dir 子目录 */
                  "name": "Leica_Camera.AG",
                  "dir": "hassel_dir",
                  "symbol": "sym.svg",
                  "wordmark": { "mono": "word.svg" },
                },
              ],
            }
            """);

        var registry = new LogoRegistry(new LogoRegistryOptions(directory));

        Assert.Empty(registry.Warnings);
        var symbol = registry.TryGet("BRAND.LEICA-CAMERA-AG.SYMBOL");
        Assert.NotNull(symbol);
        Assert.Equal("brand.leica-camera-ag.symbol", symbol.Id);
        Assert.Equal("brand.leica-camera-ag.wordmark",
            registry.TryResolveAssetIdByMake("leica_camera.ag", LogoPreference.Wordmark));
    }

    [Fact]
    public void Slot_aliases_and_invalid_alias_targets_behave_as_specified()
    {
        var directory = CreateTempDirectory();
        WriteSvg(Path.Combine(directory, "only.svg"), 100, 100);
        File.WriteAllText(Path.Combine(directory, "logos.json"),
            """
            {
              "version": 4,
              "brands": [
                {
                  "name": "AliasBrand",
                  "symbol": "only.svg",
                  "wordmark": "@symbol"
                },
                {
                  "name": "LoopBrand",
                  "symbol": "@wordmark",
                  "wordmark": "@symbol"
                },
                {
                  "name": "DanglingBrand",
                  "symbol": "@wordmark"
                }
              ]
            }
            """);

        var registry = new LogoRegistry(new LogoRegistryOptions(directory));

        // AliasBrand 只注册 1 条，但按 Symbol 或 Wordmark 均解析到同一资源
        Assert.Single(registry.Resources);
        Assert.Equal("brand.aliasbrand.symbol",
            registry.TryResolveAssetIdByMake("ALIASBRAND", LogoPreference.Symbol));
        Assert.Equal("brand.aliasbrand.symbol",
            registry.TryResolveAssetIdByMake("ALIASBRAND", LogoPreference.Wordmark));
        Assert.Same(
            registry.GetBrandCover("brand.aliasbrand", LogoPreference.Symbol),
            registry.GetBrandCover("brand.aliasbrand", LogoPreference.Wordmark));

        // LoopBrand 互指 + DanglingBrand 悬空别名 + DanglingBrand 无有效资源 = 3 条 InvalidLogoEntry 警告
        Assert.Equal(3, registry.Warnings.Count(warning => warning.Code == LogoRegistryWarningCode.InvalidLogoEntry));
    }

    [Fact]
    public void User_manifest_merges_slot_by_slot_without_reading_default_user_dir_when_unset()
    {
        var bundledDir = CreateTempDirectory();
        var userDir    = CreateTempDirectory();
        WriteSvg(Path.Combine(bundledDir, "canon_word.svg"), 300, 80);
        WriteSvg(Path.Combine(bundledDir, "sony_sym.svg"), 100, 100);
        WriteSvg(Path.Combine(userDir, "canon_sym.svg"), 100, 100);
        WriteSvg(Path.Combine(userDir, "sony_user_sym.svg"), 100, 100);
        WriteSvg(Path.Combine(userDir, "custom.svg"), 180, 60);

        File.WriteAllText(Path.Combine(bundledDir, "logos.json"),
            """
            {
              "version": 4,
              "brands": [
                { "name": "Canon", "wordmark": { "mono": "canon_word.svg" } },
                { "name": "Sony", "symbol": "sony_sym.svg" }
              ]
            }
            """);
        File.WriteAllText(Path.Combine(userDir, "logos.json"),
            """
            {
              "version": 4,
              "brands": [
                { "name": "Canon", "symbol": "canon_sym.svg" },
                { "name": "Sony", "symbol": "sony_user_sym.svg" },
                { "name": "MyCustom", "wordmark": { "mono": "custom.svg" } }
              ]
            }
            """);

        // 未传入 UserLogoDirectory 时忽略用户目录
        var isolated = new LogoRegistry(new LogoRegistryOptions(bundledDir));
        Assert.Null(isolated.TryGet("brand.mycustom.wordmark"));
        Assert.Null(isolated.TryGet("brand.canon.symbol"));

        // 显式注入 UserLogoDirectory 后按槽位合并
        var merged = new LogoRegistry(new LogoRegistryOptions(bundledDir, UserLogoDirectory: userDir));
        Assert.Empty(merged.Warnings);
        // Canon 保留内置 wordmark，新增用户 symbol
        Assert.NotNull(merged.TryGet("brand.canon.wordmark"));
        Assert.NotNull(merged.TryGet("brand.canon.symbol"));
        Assert.True(merged.TryGet("brand.canon.symbol")!.HasMultipleBrandLogos);
        // Sony.symbol 被用户目录同名槽位覆盖
        Assert.Equal(Path.Combine(userDir, "sony_user_sym.svg"), merged.TryGet("brand.sony.symbol")!.AbsolutePath);
        // 新增品牌正常生效且可用 EXIF 匹配
        Assert.Equal("brand.mycustom.wordmark", merged.TryResolveAssetIdByMake("MYCUSTOM", LogoPreference.Wordmark));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Legacy_manifest_versions_are_rejected_with_manifest_invalid(int legacyVersion)
    {
        var directory = CreateTempDirectory();
        WriteSvg(Path.Combine(directory, "logo.svg"), 100, 100);
        File.WriteAllText(Path.Combine(directory, "logos.json"),
            $$"""
            {
              "version": {{legacyVersion}},
              "brands": [
                { "name": "Nikon", "symbol": "logo.svg" }
              ]
            }
            """);

        var registry = new LogoRegistry(new LogoRegistryOptions(directory));

        Assert.Empty(registry.Resources);
        Assert.Contains(registry.Warnings, warning => warning.Code == LogoRegistryWarningCode.ManifestInvalid);
    }

    [Fact]
    public void Aspect_ratio_mismatch_warns_and_keeps_primary_variant()
    {
        var directory = CreateTempDirectory();
        WriteSvg(Path.Combine(directory, "color.svg"), 100, 100);
        WriteSvg(Path.Combine(directory, "ondark.svg"), 200, 100);
        File.WriteAllText(Path.Combine(directory, "logos.json"),
            """
            {
              "version": 4,
              "brands": [
                {
                  "name": "BadRatio",
                  "symbol": { "color": "color.svg", "onDark": "ondark.svg" }
                }
              ]
            }
            """);

        var registry = new LogoRegistry(new LogoRegistryOptions(directory));
        var resource = registry.TryGet("brand.badratio.symbol");

        Assert.NotNull(resource);
        Assert.NotNull(resource.OnDarkVariant);
        Assert.False(resource.OnDarkVariant!.IsAvailable);
        Assert.Contains(registry.Warnings, warning => warning.Code == LogoRegistryWarningCode.InvalidLogoEntry);
    }

    [Fact]
    public void Duplicate_variant_paths_or_invalid_name_emit_warnings()
    {
        var directory = CreateTempDirectory();
        WriteSvg(Path.Combine(directory, "same.svg"), 120, 40);
        File.WriteAllText(Path.Combine(directory, "logos.json"),
            """
            {
              "version": 4,
              "brands": [
                {
                  "name": "Bad/Name",
                  "symbol": "same.svg"
                },
                {
                  "name": "BadVariant",
                  "wordmark": { "black": "same.svg" }
                },
                {
                  "name": "EmptyVariant",
                  "wordmark": {}
                }
              ]
            }
            """);

        var registry = new LogoRegistry(new LogoRegistryOptions(directory));

        Assert.Null(registry.TryGet("brand.bad-name.symbol"));
        Assert.Null(registry.TryGet("brand.badvariant.wordmark"));
        Assert.Null(registry.TryGet("brand.emptyvariant.wordmark"));
        Assert.True(registry.Warnings.Count(w => w.Code == LogoRegistryWarningCode.InvalidLogoEntry) >= 3);
    }

    [Fact]
    public void Relative_manifest_and_missing_user_manifest_work_as_expected()
    {
        var directory = CreateTempDirectory();
        var svgPath   = Path.Combine(directory, "sample.svg");
        WriteSvg(svgPath, 120, 40);
        var manifestPath = Path.Combine(directory, "nested", "logos.json");
        Directory.CreateDirectory(Path.GetDirectoryName(manifestPath)!);
        File.WriteAllText(manifestPath,
            """
            {
              "version": 4,
              "brands": [
                { "name": "TestBrand", "symbol": "sample.svg" }
              ]
            }
            """);

        var missingUserDir = Path.Combine(directory, "nonexistent-user");
        var registry = new LogoRegistry(new LogoRegistryOptions(directory, manifestPath, missingUserDir));

        var resolved = registry.ResolveRequired("brand.testbrand.symbol");
        Assert.Equal(Path.GetFullPath(svgPath), resolved.AbsolutePath);
        Assert.Empty(registry.Warnings);
    }

    [Fact]
    public void Legacy_sizingRules_in_user_manifest_is_silently_ignored_without_affecting_brands()
    {
        var builtInDir = CreateTempDirectory();
        WriteSvg(Path.Combine(builtInDir, "builtin.svg"), 120, 40);
        File.WriteAllText(Path.Combine(builtInDir, "logos.json"),
            """
            {
              "version": 4,
              "brands": [
                { "name": "BuiltInBrand", "wordmark": "builtin.svg" }
              ]
            }
            """);

        var userDir = CreateTempDirectory();
        WriteSvg(Path.Combine(userDir, "custom.svg"), 160, 40);
        File.WriteAllText(Path.Combine(userDir, "logos.json"),
            """
            {
              "version": 4,
              "sizingRules": [
                { "id": "compact", "minAspectRatio": 0, "widthLogical": 48, "heightLogical": 48 },
                { "id": "wide", "minAspectRatio": 1.8, "widthLogical": 80, "heightLogical": 20 }
              ],
              "brands": [
                { "name": "UserBrand", "wordmark": "custom.svg" }
              ]
            }
            """);

        var registry = new LogoRegistry(new LogoRegistryOptions(builtInDir, null, userDir));

        Assert.Empty(registry.Warnings);
        Assert.NotNull(registry.TryGet("brand.builtinbrand.wordmark"));
        Assert.NotNull(registry.TryGet("brand.userbrand.wordmark"));
    }

    [Fact]
    public void Malformed_brand_or_extra_is_isolated_without_discarding_valid_brands()
    {
        var directory = CreateTempDirectory();
        WriteSvg(Path.Combine(directory, "good.svg"), 120, 40);
        File.WriteAllText(Path.Combine(directory, "logos.json"),
            """
            {
              "version": 4,
              "brands": [
                { "name": 123, "wordmark": "good.svg" },
                { "name": "BadMatch", "match": null, "wordmark": "good.svg" },
                {
                  "name": "GoodBrand",
                  "match": [],
                  "wordmark": "good.svg",
                  "extras": [
                    { "name": 999, "symbol": "good.svg" },
                    { "name": "ValidExtra", "symbol": "good.svg" }
                  ]
                }
              ]
            }
            """);

        var registry = new LogoRegistry(new LogoRegistryOptions(directory));

        Assert.NotNull(registry.TryGet("brand.goodbrand.wordmark"));
        Assert.NotNull(registry.TryGet("brand.goodbrand.validextra"));
        Assert.Null(registry.TryResolveAssetIdByMake("GOODBRAND"));
        Assert.DoesNotContain(registry.Warnings, w => w.Code == LogoRegistryWarningCode.ManifestInvalid);
        Assert.True(registry.Warnings.Count(w => w.Code == LogoRegistryWarningCode.InvalidLogoEntry) >= 3);
    }

    private static string CreateTempDirectory()
    {
        return Directory.CreateTempSubdirectory("ParergonLogoRegistryTests-").FullName;
    }

    private static void WriteSvg(string path, int width, int height)
    {
        File.WriteAllText(path,
            $"""<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}" viewBox="0 0 {width} {height}"/>""");
    }
}
