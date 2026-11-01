using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.WatermarkEditing;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LogoBaseScaleTests {
    public static IEnumerable<object[]> LogoAdjustments =>
        from assetId in new[] { "brand.nikon", "brand.lumix" }
        from percent in new[] { -50, 25, 75 }
        select new object[] { assetId, percent };

    [Theory]
    [InlineData("brand.nikon")]
    [InlineData("brand.lumix")]
    public void Grid_template_base_matches_the_equivalent_user_adjustment(string assetId) {
        var baseline = BuildGrid(assetId, 1.5m, 0m);
        var adjusted = BuildGrid(assetId, 1m, 50m);

        AssertSameGeometry(baseline.Items, adjusted.Items);
        Assert.Equal(Assert.Single(baseline.Items.OfType<ResolvedConnectorInfoBarItem>()).FontSizePx!.Value,
            Assert.Single(adjusted.Items.OfType<ResolvedConnectorInfoBarItem>()).FontSizePx!.Value, 8);
    }

    [Theory]
    [MemberData(nameof(LogoAdjustments))]
    public void Grid_user_adjustment_multiplies_the_template_base_for_compact_and_wide_logos(string assetId, int percent) {
        var plan = BuildGrid(assetId, 1.5m, percent);
        var expectedHeight = StandardHeight(assetId) * 1.5d * (1d + percent / 100d);
        var logos = plan.Items.OfType<ResolvedLogoInfoBarItem>()
            .Where(item => item.Id is "primary-logo" or "secondary-logo").ToArray();

        Assert.Equal(2, logos.Length);
        foreach (var logo in logos) {
            Assert.Equal(expectedHeight, logo.Bounds.Height, 8);
            Assert.Equal((double)(logo.Logo.IntrinsicSize.WidthPx / logo.Logo.IntrinsicSize.HeightPx),
                logo.Bounds.Width / logo.Bounds.Height, 8);
        }
        var connector = Assert.Single(plan.Items.OfType<ResolvedConnectorInfoBarItem>());
        Assert.Equal(expectedHeight * 0.7d, connector.FontSizePx!.Value, 8);
    }

    [Theory]
    [InlineData("brand.nikon")]
    [InlineData("brand.lumix")]
    public void Template_base_does_not_resize_decorative_icons_text_or_item_gaps(string assetId) {
        var original = BuildGrid(assetId, 1m, 0m);
        var enlarged = BuildGrid(assetId, 1.5m, 0m);
        foreach (var id in new[] { "row-anchor", "decoration", "caption" }) {
            AssertRect(original.Items.Single(item => item.Id == id).Bounds,
                enlarged.Items.Single(item => item.Id == id).Bounds);
        }
        Assert.Equal(Assert.Single(original.Items.OfType<ResolvedTextInfoBarItem>()).FontSizePx,
            Assert.Single(enlarged.Items.OfType<ResolvedTextInfoBarItem>()).FontSizePx, 8);
        foreach (var plan in new[] { original, enlarged }) {
            var logoTwo = plan.Items.Single(item => item.Id == "secondary-logo");
            var connector = plan.Items.Single(item => item.Id == "logo-connector");
            var logoOne = plan.Items.Single(item => item.Id == "primary-logo");
            Assert.Equal(7d, connector.Bounds.X - Right(logoTwo.Bounds), 8);
            Assert.Equal(7d, logoOne.Bounds.X - Right(connector.Bounds), 8);
            Assert.Equal(7d, plan.Items.Single(item => item.Id == "decoration").Bounds.X
                - Right(plan.Items.Single(item => item.Id == "caption").Bounds), 8);
        }
    }

    [Theory]
    [InlineData("brand.nikon")]
    [InlineData("brand.lumix")]
    public void Impression_label_value_base_matches_the_equivalent_user_adjustment(string assetId) {
        using var services = CreateServices();
        var loaded = Load(services, "impression_frame");
        var baseline = Compose(services, WithBase(loaded.Template, 1.5m), assetId, 0m);
        var adjusted = Compose(services, WithBase(loaded.Template, 1m), assetId, 50m);

        Assert.Equal(baseline.Layout.CanvasSize, adjusted.Layout.CanvasSize);
        AssertSameGeometry(Assert.Single(baseline.InfoBarPlacements).Items,
            Assert.Single(adjusted.InfoBarPlacements).Items);
        foreach (var original in Assert.Single(baseline.InfoBarPlacements).Items.OfType<NativeTextInfoBarItem>()) {
            Assert.Equal(original.FontSizePx, Assert.Single(adjusted.InfoBarPlacements).Items
                .OfType<NativeTextInfoBarItem>().Single(item => item.Id == original.Id).FontSizePx, 8);
        }
    }

    [Theory]
    [MemberData(nameof(LogoAdjustments))]
    public void Impression_label_value_slider_remains_relative_to_its_template_base(string assetId, int percent) {
        using var services = CreateServices();
        var template = WithBase(Load(services, "impression_frame").Template, 1.5m);
        var plan = Compose(services, template, assetId, percent);
        var logo = Assert.Single(Assert.Single(plan.InfoBarPlacements).Items.OfType<NativeLogoInfoBarItem>(),
            item => item.Id == "primary-logo");
        var expectedHeight = StandardHeight(assetId) * 12d * 1.5d * (1d + percent / 100d);

        // Header measurement contains artwork inside whole physical pixels.
        Assert.InRange(logo.Bounds.Height, expectedHeight - 1.000001d, expectedHeight + 0.000001d);
        Assert.Equal((double)(logo.Logo.IntrinsicSize.WidthPx / logo.Logo.IntrinsicSize.HeightPx),
            logo.Bounds.Width / logo.Bounds.Height, 8);
    }

    [Theory]
    [InlineData(-50)]
    [InlineData(0)]
    [InlineData(50)]
    public void User_template_round_trip_preserves_the_template_base_and_independent_slider(int percent) {
        using var services = CreateServices();
        var loaded = Load(services, "impression_frame");
        var template = WithBase(loaded.Template, 1.5m);
        var overrides = SourceAndScale(template, "brand.nikon", percent);
        var serializer = new UserTemplateSerializer();
        var document = serializer.Create(Guid.NewGuid().ToString("N"), "Logo template base", template.Id,
            template, loaded.Capabilities, BuiltInTemplateDefaults.Standard, overrides,
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

        var json = serializer.Serialize(document);
        var saved = serializer.Deserialize(json);
        var effective = services.GetRequiredService<EffectiveTemplateBuilder>()
            .Build(saved.BaseTemplateSnapshot, saved.SavedOverrides);
        Assert.Equal(1.5m, Assert.Single(saved.BaseTemplateSnapshot.InfoBars).LogoBaseScale);
        Assert.Equal(0m, Assert.Single(saved.BaseTemplateSnapshot.InfoBars).LogoScalePercent);
        Assert.Equal((decimal)percent, Assert.Single(saved.SavedOverrides.InfoBars).LogoScalePercent);
        Assert.Equal(1.5m, Assert.Single(effective.InfoBars).LogoBaseScale);
        Assert.Equal((decimal)percent, Assert.Single(effective.InfoBars).LogoScalePercent);
        var root = JsonNode.Parse(json)!;
        Assert.Null(root["savedOverrides"]!["infoBars"]![0]!["logoBaseScale"]);
        var before = Compose(services, template, "brand.nikon", percent);
        var after = Compose(services, effective);
        AssertSameGeometry(Assert.Single(before.InfoBarPlacements).Items, Assert.Single(after.InfoBarPlacements).Items);
    }

    [Theory]
    [InlineData("impression_frame", 1.5)]
    [InlineData("classic_camera", 1.0)]
    public Task Slider_reset_restores_zero_and_keeps_the_template_base(string templateName, double expectedBase) =>
        AvaloniaTestRuntime.RunAsync(() => {
            using var services = CreateServices();
            var loaded = Load(services, templateName);
            var infoBarId = Assert.Single(loaded.Template.InfoBars).Id;
            var current = new RuntimeTemplateOverrides {
                InfoBars = [new InfoBarRuntimeOverride { InfoBarId = infoBarId, LogoScalePercent = 25m }],
            };
            var builder = services.GetRequiredService<EffectiveTemplateBuilder>();
            var effective = builder.Build(loaded.Template, current);
            var edits = services.GetRequiredService<WatermarkPropertyEditService>();
            long revision = 0;
            LogoEditorViewModel? editor = null;
            editor = new LogoEditorViewModel(new LogoRegistry(), (_, _) => { }, submitSize: command => {
                var result = edits.Apply(loaded.Template, current, loaded.Capabilities, revision, command);
                Assert.Equal(PropertyEditStatus.Committed, result.Status);
                current = result.CandidateOverrides!;
                effective = result.CandidateEffectiveTemplate!;
                revision = result.Revision!.Value;
                editor!.Configure(effective, loaded.Capabilities);
            });
            using (editor) {
                editor.Configure(effective, loaded.Capabilities);
                Assert.Equal(25d, editor.SizeEditor.Value);
                editor.SizeEditor.Value = 50d;

                // The double-tap behavior invokes this same reset command.
                editor.SizeEditor.ResetCommand.Execute(null);
                editor.SizeEditor.CommitNow();

                Assert.Equal(0d, editor.SizeEditor.Value);
                Assert.Equal(0m, Assert.Single(effective.InfoBars).LogoScalePercent);
                Assert.Equal((decimal)expectedBase, Assert.Single(effective.InfoBars).LogoBaseScale);
                Assert.DoesNotContain(current.InfoBars, bar => bar.LogoScalePercent is not null);
            }
        });

    [Fact]
    public void Presets_keep_classic_at_the_standard_base_and_store_impressions_larger_base_separately() {
        using var services = CreateServices();
        var classic = Load(services, "classic_camera").Template;
        var impression = Load(services, "impression_frame").Template;
        var builder = services.GetRequiredService<EffectiveTemplateBuilder>();

        Assert.Null(Assert.Single(classic.InfoBars).LogoBaseScale);
        Assert.Equal(1m, Assert.Single(builder.Build(classic).InfoBars).LogoBaseScale);
        Assert.Equal(0m, Assert.Single(builder.Build(classic).InfoBars).LogoScalePercent);
        Assert.Equal(1.5m, Assert.Single(impression.InfoBars).LogoBaseScale);
        Assert.Equal(0m, Assert.Single(impression.InfoBars).LogoScalePercent);
    }

    [Fact]
    public void An_omitted_template_base_inherits_one_and_stays_omitted_when_serialized() {
        var template = CreateGridTemplate("brand.nikon", null);
        var serializer = new TemplateJsonSerializer();
        var json = serializer.Serialize(template);
        var restored = serializer.Deserialize(json);

        Assert.DoesNotContain("logoBaseScale", json, StringComparison.Ordinal);
        Assert.Null(Assert.Single(restored.InfoBars).LogoBaseScale);
        Assert.Equal(1m, Assert.Single(new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(restored).InfoBars).LogoBaseScale);
    }

    [Theory]
    [InlineData(0.125)]
    [InlineData(1.5)]
    [InlineData(3)]
    public void Template_base_accepts_positive_fractional_multipliers(double scale) {
        var template = CreateGridTemplate("brand.nikon", (decimal)scale);

        Assert.Empty(new WatermarkTemplateValidator().Validate(template));
        var restored = new TemplateJsonSerializer().Deserialize(new TemplateJsonSerializer().Serialize(template));
        Assert.Equal((decimal)scale, Assert.Single(new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(restored).InfoBars).LogoBaseScale);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.5)]
    public void Template_base_rejects_non_positive_values(double scale) {
        var template = CreateGridTemplate("brand.nikon", (decimal)scale);

        Assert.Contains(new WatermarkTemplateValidator().Validate(template),
            error => error.Path.EndsWith(".logoBaseScale", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public void Template_base_is_rejected_for_legacy_format_versions(int version) {
        var root = JsonNode.Parse(new TemplateJsonSerializer().Serialize(CreateGridTemplate("brand.nikon", 1.5m)))!;
        root["formatVersion"] = version;
        var template = new TemplateJsonSerializer().Deserialize(root.ToJsonString());

        Assert.Contains(new WatermarkTemplateValidator().Validate(template),
            error => error.Path.EndsWith(".logoBaseScale", StringComparison.Ordinal));
    }

    private static ResolvedInfoBarRenderPlan BuildGrid(string assetId, decimal baseScale, decimal percent) {
        var registry = new LogoRegistry();
        var definition = CreateGridTemplate(assetId, baseScale);
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(definition, SourceAndScale(definition, assetId, percent, includeSecondLogo: true));
        var infoBar = Assert.Single(effective.InfoBars);
        // Fixed decorative row heights leave both logos ample space without
        // changing row edges when the logo baseline or slider changes.
        var placement = new ResolvedInfoBarPlacement("test", infoBar.Id, infoBar,
            new PixelRect(0, 0, 4000, 2000), 2000, 2000, 1d);
        var builder = new InfoBarPlanBuilder(new MetadataTextResolver(), new FontRegistry(), registry,
            new LogoBrandResolver(registry), new InfoBarGridResolver(), new StubTextMeasurementService());
        return Assert.Single(builder.CreateContentPlans(effective, [placement], new ImageMetadata(), new VisualScale(1000)).Plans);
    }

    private static WatermarkTemplate CreateGridTemplate(string assetId, decimal? baseScale) => new() {
        FormatVersion = 7, Id = "logo-base-scale", Name = "Logo base scale",
        Canvas = new CanvasDefinition { CoordinateSystem = CoordinateSystem.Percent, VisualReference = VisualReference.LongEdge },
        Frame = new FrameDefinition {
            Top = new FrameSideSpec { Type = FrameSideType.None },
            Right = new FrameSideSpec { Type = FrameSideType.None },
            Bottom = new FrameSideSpec { Type = FrameSideType.InfoBar, Percent = 20, InfoBarId = "logos" },
            Left = new FrameSideSpec { Type = FrameSideType.None },
        },
        InfoBars = [new InfoBar {
            Id = "logos", DefaultFontId = "font.source-han-sans-sc.regular", AutoForeground = true, LogoBaseScale = baseScale,
            LogoScalePercent = 0m, ItemGapLogical = 7m,
            Items = [
                new LogoInfoBarItem { Id = "primary-logo", AssetId = assetId, Order = 100, Row = 0, RowSpan = 2, Column = InfoBarColumn.Left },
                new ConnectorInfoBarItem { Id = "logo-connector", Symbol = "×", Order = 200, Row = 0, RowSpan = 2, Column = InfoBarColumn.Left, VisualScale = 0.7m },
                new LogoInfoBarItem { Id = "secondary-logo", AssetId = assetId, Order = 300, Row = 0, RowSpan = 2, Column = InfoBarColumn.Left },
                new IconInfoBarItem { Id = "row-anchor", AssetId = "icon.camera.aperture", HeightLogical = 240m, Order = 100, Row = 0, Column = InfoBarColumn.Right },
                new IconInfoBarItem { Id = "decoration", AssetId = "icon.camera.aperture", HeightLogical = 40m, Order = 100, Row = 1, Column = InfoBarColumn.Right },
                new TextInfoBarItem {
                    Id = "caption", Order = 200, Row = 1, Column = InfoBarColumn.Right,
                    Content = new TextContent { Segments = [new LiteralText { Value = "Fixed caption" }] },
                    Font = new FontSpec { FontId = "font.source-han-sans-sc.regular", FontSizePt = 12m },
                },
            ],
        }],
    };

    private static RuntimeTemplateOverrides SourceAndScale(WatermarkTemplate template, string assetId,
        decimal percent, bool includeSecondLogo = false) {
        var infoBar = Assert.Single(template.InfoBars);
        var logos = new List<LogoSourceRuntimeOverride> {
            new() { Slot = LogoSlot.Logo1, InfoBarId = infoBar.Id, ItemId = "primary-logo", Source = LogoSource.Registered(assetId) },
        };
        if (includeSecondLogo) {
            logos.Add(new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo2, InfoBarId = infoBar.Id, ItemId = "secondary-logo", Source = LogoSource.Registered(assetId),
            });
        }
        return new RuntimeTemplateOverrides {
            Logos = logos,
            InfoBars = [new InfoBarRuntimeOverride { InfoBarId = infoBar.Id, LogoScalePercent = percent }],
        };
    }

    private static NativeCompositionPlan Compose(ServiceProvider services, WatermarkTemplate template, string assetId, decimal percent) {
        var effective = services.GetRequiredService<EffectiveTemplateBuilder>().Build(template, SourceAndScale(template, assetId, percent));
        return Compose(services, effective);
    }

    private static NativeCompositionPlan Compose(ServiceProvider services, EffectiveTemplate effective) {
        var source = new LoadedImage(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"),
            ImageFileFormat.Png, new RasterImageSize(12000, 8000), null, new ImageMetadata {
                CameraMake = "NIKON", CameraModel = "Z6", LensModel = "50mm", Aperture = 2.8,
                ShutterSpeedSeconds = 0.004m, Iso = 100,
            });
        return services.GetRequiredService<NativeRenderRequestBuilder>()
            .CreatePreviewCompositionWithDiagnostics(effective, source).Composition;
    }

    private static double StandardHeight(string assetId) {
        var resource = Assert.Single(new LogoRegistry().Resources, logo => logo.Id == assetId);
        var intrinsic = Assert.IsType<LogoIntrinsicSize>(resource.IntrinsicSize);
        var sizing = resource.SizingRule ?? LogoSizingRule.Select(intrinsic);
        return (double)Math.Min(sizing.HeightLogical, sizing.WidthLogical / (intrinsic.WidthPx / intrinsic.HeightPx));
    }

    private static WatermarkTemplate WithBase(WatermarkTemplate template, decimal baseScale) {
        var serializer = new TemplateJsonSerializer();
        var root = JsonNode.Parse(serializer.Serialize(template))!;
        root["infoBars"]![0]!["logoBaseScale"] = baseScale;
        root["infoBars"]![0]!["logoScalePercent"] = 0;
        return serializer.Deserialize(root.ToJsonString());
    }

    private static void AssertSameGeometry(IReadOnlyList<ResolvedInfoBarItem> expected, IReadOnlyList<ResolvedInfoBarItem> actual) =>
        AssertSameGeometry(expected.Select(item => (item.Id, item.Bounds, item.ClipBounds)),
            actual.Select(item => (item.Id, item.Bounds, item.ClipBounds)));

    private static void AssertSameGeometry(IReadOnlyList<NativeInfoBarItem> expected, IReadOnlyList<NativeInfoBarItem> actual) =>
        AssertSameGeometry(expected.Select(item => (item.Id, item.Bounds, item.ClipBounds)),
            actual.Select(item => (item.Id, item.Bounds, item.ClipBounds)));

    private static void AssertSameGeometry(IEnumerable<(string Id, ContentPixelRect Bounds, ContentPixelRect ClipBounds)> expected,
        IEnumerable<(string Id, ContentPixelRect Bounds, ContentPixelRect ClipBounds)> actual) {
        var first = expected.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
        var second = actual.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
        Assert.Equal(first.Select(item => item.Id), second.Select(item => item.Id));
        for (var index = 0; index < first.Length; index++) {
            AssertRect(first[index].Bounds, second[index].Bounds);
            AssertRect(first[index].ClipBounds, second[index].ClipBounds);
        }
    }

    private static void AssertRect(ContentPixelRect expected, ContentPixelRect actual) {
        Assert.Equal(expected.X, actual.X, 6);
        Assert.Equal(expected.Y, actual.Y, 6);
        Assert.Equal(expected.Width, actual.Width, 6);
        Assert.Equal(expected.Height, actual.Height, 6);
    }

    private static double Right(ContentPixelRect bounds) => bounds.X + bounds.Width;

    private static TemplateLoadResult Load(ServiceProvider services, string templateName) =>
        services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", templateName, "template.json"));

    private static ServiceProvider CreateServices() => new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
}
