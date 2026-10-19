using Parergon.App.Services.Fonts;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class FontAssetIntegrationTests {
    [Fact]
    public void Bundled_registry_contains_the_current_families_and_no_missing_files() {
        var registry = new FontRegistry();

        Assert.Empty(registry.Warnings);
        Assert.Equal(52, registry.Count);
        Assert.Equal(16, registry.Resources.Select(font => font.AbsolutePath).Distinct().Count());
        Assert.Equal("font.pingfang-sc.regular", registry.ResolveDefault().Resource.Id);
        Assert.All(registry.Resources, font => Assert.True(font.IsAvailable, font.RelativePath));
        Assert.Equal(
            ["Alibaba PuHuiTi 3.0", "EB Garamond", "Italianno", "Montserrat", "Noto Sans Math", "Oxanium", "PingFang SC", "Source Han Sans SC", "Source Han Serif SC", "Tangerine"],
            registry.Resources.Select(font => font.Family).Distinct().Order(StringComparer.Ordinal).ToArray());
        Assert.DoesNotContain(registry.Resources, font => font.Id.StartsWith("font.roboto.", StringComparison.Ordinal)
            || font.Id.StartsWith("font.alibaba-puhuiti-2.", StringComparison.Ordinal));
    }

    [Fact]
    public void Bundled_registry_preserves_all_file_weight_and_instance_mappings() {
        var registry = new FontRegistry();
        var checkedIds = new HashSet<string>(StringComparer.Ordinal);
        CheckFamily("alibaba-puhuiti-3", "Alibaba PuHuiTi 3.0", null, null, 0,
            [("regular", "Regular", 400, 0, "AlibabaPuHuiTi-3-55-Regular.otf"),
                ("bold", "Bold", 700, 0, "AlibabaPuHuiTi-3-85-Bold.otf")]);
        CheckFamily("pingfang-sc", "PingFang SC", null, null, 0,
            [("regular", "Regular", 400, 0, "PingFangSC-Regular.ttf"),
                ("semibold", "SemiBold", 600, 0, "PingFangSC-Semibold.ttf")]);
        CheckFamily("eb-garamond", "EB Garamond", "EBGaramond-VariableFont_wght.ttf", "EBGaramond-Italic-VariableFont_wght.ttf", 0,
            [("regular", "Regular", 400, 1, null), ("medium", "Medium", 500, 2, null),
                ("semibold", "SemiBold", 600, 3, null), ("bold", "Bold", 700, 4, null),
                ("extra-bold", "ExtraBold", 800, 5, null)]);
        CheckFamily("montserrat", "Montserrat", "Montserrat-VariableFont_wght.ttf", "Montserrat-Italic-VariableFont_wght.ttf", 0,
            [("thin", "Thin", 100, 1, null), ("extra-light", "ExtraLight", 200, 2, null),
                ("light", "Light", 300, 3, null), ("regular", "Regular", 400, 4, null),
                ("medium", "Medium", 500, 5, null), ("semibold", "SemiBold", 600, 6, null),
                ("bold", "Bold", 700, 7, null), ("extra-bold", "ExtraBold", 800, 8, null),
                ("black", "Black", 900, 9, null)]);
        CheckFamily("source-han-sans-sc", "Source Han Sans SC", "SourceHanSans-VF.otf.ttc", null, 2,
            [("extra-light", "ExtraLight", 250, 1, null), ("light", "Light", 300, 2, null),
                ("normal", "Normal", 350, 3, null), ("regular", "Regular", 400, 4, null),
                ("medium", "Medium", 500, 5, null), ("bold", "Bold", 700, 6, null),
                ("heavy", "Heavy", 900, 7, null)]);
        CheckFamily("source-han-serif-sc", "Source Han Serif SC", "SourceHanSerif-VF.otf.ttc", null, 2,
            [("extra-light", "ExtraLight", 250, 1, null), ("light", "Light", 300, 2, null),
                ("regular", "Regular", 400, 3, null), ("medium", "Medium", 500, 4, null),
                ("semibold", "SemiBold", 600, 5, null), ("bold", "Bold", 700, 6, null),
                ("heavy", "Heavy", 900, 7, null)]);
        CheckFamily("italianno", "Italianno", null, null, 0,
            [("regular", "Regular", 400, 0, "Italianno-Regular.ttf")]);
        CheckFamily("oxanium", "Oxanium", null, null, 0,
            [("regular", "Regular", 400, 0, "Oxanium-Regular.ttf"),
                ("bold", "Bold", 700, 0, "Oxanium-Bold.ttf")]);
        CheckFamily("tangerine", "Tangerine", null, null, 0,
            [("regular", "Regular", 400, 0, "Tangerine-Regular.ttf"),
                ("bold", "Bold", 700, 0, "Tangerine-Bold.ttf")]);
        CheckFamily("noto-sans-math", "Noto Sans Math", null, null, 0,
            [("regular", "Regular", 400, 0, "NotoSansMath-Regular.ttf")]);
        Assert.Equal(registry.Count, checkedIds.Count);

        void CheckFamily(
            string key,
            string name,
            string? file,
            string? italicFile,
            int faceIndex,
            (string Key, string Style, int Weight, int Instance, string? File)[] variants) {
            foreach (var variant in variants) {
                CheckFace($"font.{key}.{variant.Key}", variant.Style, variant.File ?? file!);
                if (italicFile is not null) {
                    var italicKey = variant.Key == "regular" ? "italic" : variant.Key + "-italic";
                    var italicStyle = variant.Style == "Regular" ? "Italic" : variant.Style + " Italic";
                    CheckFace($"font.{key}.{italicKey}", italicStyle, italicFile);
                }

                void CheckFace(string id, string style, string expectedFile) {
                    var font = registry.ResolveRequired(id);
                    Assert.True(checkedIds.Add(id));
                    Assert.Equal(name, font.Family);
                    Assert.Equal(style, font.Style);
                    Assert.Equal($"{name} {style}", font.DisplayName);
                    Assert.Equal(expectedFile, font.RelativePath);
                    Assert.Equal(variant.Weight, font.Weight);
                    Assert.Equal(faceIndex, font.FaceIndex);
                    Assert.Equal(variant.Instance, font.NamedInstanceIndex);
                }
            }
        }
    }

    [Theory]
    [InlineData("font.eb-garamond")]
    [InlineData("font.montserrat")]
    public void Regular_and_bold_instances_in_one_file_produce_different_native_metrics(string familyId) {
        var registry = new FontRegistry();
        var regular = registry.ResolveRequired(familyId + ".regular");
        var bold = registry.ResolveRequired(familyId + ".bold");
        var service = new NativeTextMeasurementService();

        Assert.Equal(regular.AbsolutePath, bold.AbsolutePath);
        Assert.NotEqual(regular.FreeTypeFaceIndex, bold.FreeTypeFaceIndex);
        var regularMetrics = service.Measure(regular.AbsolutePath, "Watermark 012345", 32, regular.FreeTypeFaceIndex);
        var boldMetrics = service.Measure(bold.AbsolutePath, "Watermark 012345", 32, bold.FreeTypeFaceIndex);

        Assert.NotEqual(regularMetrics.AdvanceWidthPx, boldMetrics.AdvanceWidthPx);
    }

    [Theory]
    [InlineData("font.source-han-sans-sc.regular", 4)]
    [InlineData("font.source-han-sans-sc.bold", 6)]
    [InlineData("font.source-han-serif-sc.regular", 3)]
    [InlineData("font.source-han-serif-sc.bold", 6)]
    public void Chinese_collection_faces_use_the_SC_member_and_named_weight(string fontId, int instanceIndex) {
        var font = new FontRegistry().ResolveRequired(fontId);

        Assert.Equal(2, font.FaceIndex);
        Assert.Equal(instanceIndex, font.NamedInstanceIndex);
        var metrics = new NativeTextMeasurementService().Measure(
            font.AbsolutePath, "照片水印", 32, font.FreeTypeFaceIndex);

        Assert.Equal(4u, metrics.GlyphCount);
        Assert.True(metrics.InkBounds.HasInk);
        Assert.True(metrics.AdvanceWidthPx > 0);
    }

    [Theory]
    [InlineData("font.italianno.regular", false)]
    [InlineData("font.italianno.regular", true)]
    [InlineData("font.pingfang-sc.regular", false)]
    public void Synthetic_bold_preserves_shaping_and_expands_real_ink_without_polluting_cached_faces(
        string fontId, bool italic) {
        var font = new FontRegistry().ResolveRequired(fontId);
        var service = new NativeTextMeasurementService();
        var regular = service.Measure(font.AbsolutePath, "Watermark 012345", 48, font.FreeTypeFaceIndex, italic);
        var bold = service.Measure(font.AbsolutePath, "Watermark 012345", 48, font.FreeTypeFaceIndex, italic, true);
        var regularAgain = service.Measure(font.AbsolutePath, "Watermark 012345", 48, font.FreeTypeFaceIndex, italic);

        Assert.Equal(regular.AdvanceWidthPx, bold.AdvanceWidthPx);
        Assert.Equal(regular.GlyphCount, bold.GlyphCount);
        Assert.True(bold.InkBounds.WidthPx >= regular.InkBounds.WidthPx);
        Assert.True(bold.InkBounds.HeightPx >= regular.InkBounds.HeightPx);
        Assert.NotEqual(regular.InkBounds, bold.InkBounds);
        Assert.Equal(regular, regularAgain);
    }

    [Theory]
    [InlineData("font.alibaba-puhuiti-3.regular")]
    [InlineData("font.alibaba-puhuiti-3.bold")]
    [InlineData("font.source-han-sans-sc.regular")]
    [InlineData("font.source-han-sans-sc.bold")]
    [InlineData("font.source-han-serif-sc.regular")]
    [InlineData("font.source-han-serif-sc.bold")]
    public void Synthetic_italic_changes_real_ink_bounds_and_preserves_shaped_advances(string fontId) {
        var font = new FontRegistry().ResolveRequired(fontId);
        var service = new NativeTextMeasurementService();
        var upright = service.Measure(font.AbsolutePath, "照片水印 HHHH", 48, font.FreeTypeFaceIndex);
        var oblique = service.Measure(font.AbsolutePath, "照片水印 HHHH", 48, font.FreeTypeFaceIndex, true);
        var uprightAgain = service.Measure(font.AbsolutePath, "照片水印 HHHH", 48, font.FreeTypeFaceIndex);

        Assert.Equal(upright.AdvanceWidthPx, oblique.AdvanceWidthPx);
        Assert.Equal(upright.LineHeightPx, oblique.LineHeightPx);
        Assert.Equal(upright.GlyphCount, oblique.GlyphCount);
        Assert.True(oblique.InkBounds.RightPx > upright.InkBounds.RightPx);
        Assert.Equal(upright.InkBounds, uprightAgain.InkBounds);
    }
}
