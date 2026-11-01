using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Native;
using Parergon.App.Services.Templates;
using Parergon.App.Services.WatermarkEditing;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using SkiaSharp;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LogoLayoutAndSizeTests {
    [Theory]
    [InlineData("left")]
    [InlineData("center")]
    [InlineData("right")]
    public void Saved_template_order_does_not_change_the_slot_sequence(string column) {
        using var services = CreateServices();
        var loaded = Load(services, "card_frame");
        var serializer = new TemplateJsonSerializer();
        var document = JsonNode.Parse(serializer.Serialize(loaded.Template))!;
        var logos = document["infoBars"]![0]!["items"]!.AsArray()
            .Where(item => item!["id"]!.GetValue<string>() is "primary-logo" or "secondary-logo" or "logo-connector")
            .ToArray();
        foreach (var item in logos) {
            item!["column"] = column;
        }
        logos.Single(item => item!["id"]!.GetValue<string>() == "primary-logo")!["order"] = 300;
        logos.Single(item => item!["id"]!.GetValue<string>() == "secondary-logo")!["order"] = 100;
        loaded = loaded with { Template = serializer.Deserialize(document.ToJsonString()) };

        var items = Compose(services, loaded, 0).InfoBarPlacements.SelectMany(bar => bar.Items).ToArray();

        Assert.True(items.Single(item => item.Id == "secondary-logo").Bounds.X
            < items.Single(item => item.Id == "logo-connector").Bounds.X);
        Assert.True(items.Single(item => item.Id == "logo-connector").Bounds.X
            < items.Single(item => item.Id == "primary-logo").Bounds.X);
    }

    [Theory]
    [InlineData("classic_camera")]
    [InlineData("bury_frame")]
    [InlineData("card_frame")]
    public void All_logo_groups_render_slot_two_separator_slot_one(string templateName) {
        using var services = CreateServices();
        var loaded = Load(services, templateName);
        var original = new TemplateJsonSerializer().Serialize(loaded.Template);

        var composition = Compose(services, loaded, 0m);
        var items = composition.InfoBarPlacements.SelectMany(bar => bar.Items).ToArray();
        var first = Assert.Single(items.OfType<NativeLogoInfoBarItem>(), item => item.Id == "primary-logo");
        var second = Assert.Single(items.OfType<NativeLogoInfoBarItem>(), item => item.Id == "secondary-logo");
        var connector = Assert.Single(items.OfType<NativeConnectorInfoBarItem>(), item => item.Id == "logo-connector");

        Assert.True(second.Bounds.X + second.Bounds.Width <= connector.Bounds.X);
        Assert.True(connector.Bounds.X + connector.Bounds.Width <= first.Bounds.X);
        Assert.Equal("brand.nikon", first.Logo.AssetId);
        Assert.Equal("brand.sony.alpha", second.Logo.AssetId);
        Assert.Equal(original, new TemplateJsonSerializer().Serialize(loaded.Template));
    }

    [Theory]
    [InlineData("classic_camera")]
    [InlineData("bury_frame")]
    [InlineData("card_frame")]
    public void Percent_scales_both_logos_and_connector_without_changing_the_canvas(string templateName) {
        using var services = CreateServices();
        var loaded = Load(services, templateName);
        var full = Compose(services, loaded, 0m);
        var half = Compose(services, loaded, -50m);
        var enlarged = Compose(services, loaded, 50m);

        Assert.Equal(full.Layout.CanvasSize, half.Layout.CanvasSize);
        Assert.Equal(full.Layout.CanvasSize, enlarged.Layout.CanvasSize);
        foreach (var original in full.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeLogoInfoBarItem>()) {
            var scaled = Assert.Single(half.InfoBarPlacements.SelectMany(bar => bar.Items)
                .OfType<NativeLogoInfoBarItem>(), item => item.Id == original.Id);
            // Each requested size is fitted independently. A constrained default
            // can already be smaller than the standard, while the half-size target fits.
            Assert.True(scaled.Bounds.Width <= original.Bounds.Width);
            Assert.True(scaled.Bounds.Height <= original.Bounds.Height);
            Assert.Equal(original.Bounds.Width / original.Bounds.Height,
                scaled.Bounds.Width / scaled.Bounds.Height, 8);
        }
        var originalConnector = full.InfoBarPlacements.SelectMany(bar => bar.Items)
            .OfType<NativeConnectorInfoBarItem>().Single();
        var scaledConnector = half.InfoBarPlacements.SelectMany(bar => bar.Items)
            .OfType<NativeConnectorInfoBarItem>().Single();
        Assert.True(scaledConnector.Bounds.Height <= originalConnector.Bounds.Height);
        Assert.Equal(2, enlarged.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeLogoInfoBarItem>().Count());
        foreach (var logo in enlarged.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeLogoInfoBarItem>()) {
            Assert.True(logo.Bounds.Y >= Math.Ceiling(logo.ClipBounds.Y));
            Assert.True(logo.Bounds.Y + logo.Bounds.Height <= logo.ClipBounds.Y + logo.ClipBounds.Height);
        }
    }

    [Theory]
    [InlineData(-76)]
    [InlineData(76)]
    [InlineData(12.5)]
    public void Out_of_range_and_fractional_percentages_are_rejected(double percent) {
        using var services = CreateServices();
        var loaded = Load(services);
        var current = new RuntimeTemplateOverrides();

        var result = services.GetRequiredService<WatermarkPropertyEditService>().Apply(
            loaded.Template, current, loaded.Capabilities, 4,
            new PropertyEditCommand(new LogoSizeKey(), new PercentageValue((decimal)percent)));

        Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(current.LogoSizePercent);
        Assert.Throws<ArgumentException>(() => services.GetRequiredService<EffectiveTemplateBuilder>()
            .Build(loaded.Template, new RuntimeTemplateOverrides {
                InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "bottom-info", LogoScalePercent = (decimal)percent }],
            }));
    }

    [Fact]
    public void Scale_survives_other_edits_cloning_saving_and_individual_resets() {
        using var services = CreateServices();
        var loaded = Load(services);
        var service = services.GetRequiredService<WatermarkPropertyEditService>();
        var current = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "bottom-info", LogoScalePercent = 37m }],
        };
        long revision = 0;
        foreach (var command in new PropertyEditCommand[] {
            new(new PhotoCornersKey(), new PhotoCornersValue(true, 25m)),
            new(new InfoBarPositionKey(), new InfoBarPositionValue(CanvasSide.Left)),
            new(new InfoBarSizeKey(), new PercentageValue(18m)),
            new(new SidebarWidthKey(), new PercentageValue(6m)),
            new(new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Black)),
            new(new BackgroundBlurKey(), new NormalizedIntensityValue(NormalizedIntensity.FromPercent(80m))),
            new(new LogoSourceKey(1), new LogoSourceValue(LogoSource.Registered("brand.sony.alpha"))),
            new(new InfoBarSizeKey(), new SliderDefaultValue()),
        }) {
            var result = service.Apply(loaded.Template, current, loaded.Capabilities, revision, command);
            Assert.True(result.Status == PropertyEditStatus.Committed,
                $"{command.PropertyKey.CanonicalName}: {result.Status}: {result.Error}");
            current = result.CandidateOverrides!;
            revision = result.Revision!.Value;
            Assert.Equal(37m, current.InfoBars.Single(bar => bar.InfoBarId == "bottom-info").LogoScalePercent);
            Assert.Equal(37m, result.CandidateEffectiveTemplate!.InfoBars.Single().LogoScalePercent);
        }
        Assert.Equal(37m, RuntimeTemplateOverridesCloner.Clone(current).InfoBars.Single().LogoScalePercent);
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(current, new RuntimeTemplateOverrides()));
        var serializer = new UserTemplateSerializer();
        var document = serializer.Create(Guid.NewGuid().ToString("N"), "Logo sizing", loaded.Template.Id,
            loaded.Template, loaded.Capabilities, BuiltInTemplateDefaults.Standard, current,
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var saved = serializer.Deserialize(serializer.Serialize(document));
        Assert.Equal(37m, saved.SavedOverrides.InfoBars.Single().LogoScalePercent);
        Assert.Equal(37m, services.GetRequiredService<EffectiveTemplateBuilder>()
            .Build(saved.BaseTemplateSnapshot, saved.SavedOverrides).InfoBars.Single().LogoScalePercent);

        var reset = service.Apply(loaded.Template, current, loaded.Capabilities, revision,
            new PropertyEditCommand(new LogoSizeKey(), new SliderDefaultValue()));
        Assert.Equal(PropertyEditStatus.Committed, reset.Status);
        Assert.DoesNotContain(reset.CandidateOverrides!.InfoBars, bar => bar.LogoScalePercent is not null);
        Assert.Equal(0m, reset.CandidateEffectiveTemplate!.InfoBars.Single().LogoScalePercent);
        Assert.Equal(BackgroundMode.Black, reset.CandidateOverrides.BackgroundModeOverride);
        Assert.Equal(6m, reset.CandidateOverrides.SidebarWidth!.Percent);
        Assert.Equal(current.Logos[0].Source, reset.CandidateOverrides.Logos[0].Source);
        Assert.Equal(PropertyEditStatus.NoChange, service.Apply(loaded.Template, reset.CandidateOverrides,
            loaded.Capabilities, reset.Revision!.Value,
            new PropertyEditCommand(new LogoSizeKey(), new SliderDefaultValue())).Status);
    }

    [Fact]
    public void Watermark_reset_recognizes_a_scale_only_patch() {
        using var services = CreateServices();
        var loaded = Load(services);
        var current = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "bottom-info", LogoScalePercent = -20m }],
        };

        Assert.True(WatermarkResetService.HasWatermarkOverrides(current));
        var reset = services.GetRequiredService<WatermarkResetService>().ResetWatermark(loaded.Template, current, 1);

        Assert.NotNull(reset.CandidateOverrides);
        Assert.Empty(reset.CandidateOverrides.InfoBars);
        Assert.False(WatermarkResetService.HasWatermarkOverrides(reset.CandidateOverrides));
    }

    [Theory]
    [InlineData(-50)]
    [InlineData(0)]
    [InlineData(50)]
    public void Content_sized_single_logo_templates_use_the_same_scale(int percent) {
        using var services = CreateServices();
        var loaded = Load(services, "impression_frame");
        var effective = services.GetRequiredService<EffectiveTemplateBuilder>().Build(loaded.Template,
            new RuntimeTemplateOverrides {
                InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "left-info", LogoScalePercent = percent }],
            });
        var source = new LoadedImage(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"),
            ImageFileFormat.Png, new RasterImageSize(1000, 600), null,
            new ImageMetadata { CameraMake = "NIKON", CameraModel = "Logo test", LensModel = "Lens" });

        var plan = services.GetRequiredService<NativeRenderRequestBuilder>()
            .CreatePreviewCompositionWithDiagnostics(effective, source).Composition;

        var logos = plan.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeLogoInfoBarItem>()
            .Where(item => item.Id == "primary-logo").ToArray();
        Assert.Single(logos);
        foreach (var logo in logos) {
            Assert.True(logo.Bounds.Y >= Math.Ceiling(logo.ClipBounds.Y));
            Assert.True(logo.Bounds.Y + logo.Bounds.Height <= logo.ClipBounds.Y + logo.ClipBounds.Height);
        }
    }

    [Fact]
    public Task Slider_commits_before_switching_templates_and_restores_each_value() => AvaloniaTestRuntime.RunAsync(() => {
        using var services = CreateServices();
        var loaded = Load(services);
        var host = services.GetRequiredService<MainViewModel>();
        host.SetActiveTemplateEntry("first", loaded.Template.Id, "First", loaded.Template, loaded.Capabilities);
        var slider = host.LogoEditor.SizeEditor;
        slider.Value = 25;

        host.SetActiveTemplateEntry("second", loaded.Template.Id, "Second", loaded.Template, loaded.Capabilities);
        Assert.Equal(0d, slider.Value);
        host.SetActiveTemplateEntry("first", loaded.Template.Id, "First", loaded.Template, loaded.Capabilities);
        Assert.Same(slider, host.LogoEditor.SizeEditor);
        Assert.Equal(25d, slider.Value);
        slider.ResetCommand.Execute(null);
        Assert.Equal(0d, slider.Value);
    });

    [Fact]
    public Task Real_controls_preserve_logo_two_separator_logo_one_then_size_then_corners() => AvaloniaTestRuntime.RunAsync(() => {
        using var services = CreateServices();
        var loaded = Load(services, "card_frame");
        var host = services.GetRequiredService<MainViewModel>();
        host.SetActiveTemplateEntry("view", loaded.Template.Id, "View", loaded.Template, loaded.Capabilities,
            new RuntimeTemplateOverrides {
                InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "bottom-info", LogoScalePercent = 50m }],
            });
        var gallery = new GalleryView { DataContext = host };
        var window = new Window { Content = gallery };
        try {
            window.Measure(new Size(1280, 1000));
            window.Arrange(new Rect(0, 0, 1280, 1000));
            var controls = window.GetVisualDescendants().ToArray();
            var first = controls.OfType<ComboBox>().Single(control => ReferenceEquals(control.ItemsSource, host.LogoEditor.Logo1!.Options));
            var second = controls.OfType<ComboBox>().Single(control => ReferenceEquals(control.ItemsSource, host.LogoEditor.Logo2!.Options));
            var separator = controls.OfType<ComboBox>().Single(control => control.Name == "LogoDelimiterComboBox");
            var slider = controls.OfType<Slider>().Single(control => ReferenceEquals(control.DataContext, host.LogoEditor.SizeEditor));
            var corner = controls.OfType<Grid>().Single(control => control.Classes.Contains("watermark-corner-row"));

            Assert.True(Position(second).X < Position(separator).X);
            Assert.True(Position(separator).X < Position(first).X);
            Assert.True(Position(first).Y < Position(slider).Y);
            Assert.True(Position(slider).Y < Position(corner).Y);
            Assert.Equal(-75d, slider.Minimum);
            Assert.Equal(75d, slider.Maximum);
            Assert.Equal(50d, slider.Value);
            Assert.Equal("50%", host.LogoEditor.SizeEditor.DisplayValue);
            Assert.NotNull(SliderResetBehavior.GetCommand(slider));
            slider.Value = 40;
            host.LogoEditor.SizeEditor.CommitNow();
            Assert.Equal(40d, host.LogoEditor.SizeEditor.Value);
            Assert.Same(slider, window.GetVisualDescendants().OfType<Slider>()
                .Single(control => ReferenceEquals(control.DataContext, host.LogoEditor.SizeEditor)));
            slider.Value = -25;
            host.LogoEditor.SizeEditor.CommitNow();
            Assert.Equal(-25d, host.LogoEditor.SizeEditor.Value);
            Assert.Equal("-25%", host.LogoEditor.SizeEditor.DisplayValue);

            Point Position(Control control) => control.TranslatePoint(default, window)
                ?? throw new InvalidOperationException("Control is detached from the window.");
        }
        finally {
            gallery.DataContext = null;
            window.Close();
        }
    });

    [Theory]
    [InlineData(-75)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(75)]
    public void Signed_percentages_export_without_invalid_raster_dimensions(int percent) {
        using var services = CreateServices();
        var loaded = Load(services, "card_frame");
        var directory = Directory.CreateTempSubdirectory("ParergonLogoSize-").FullName;
        var sourcePath = Path.Combine(directory, "source.png");
        using (var bitmap = new SKBitmap(400, 300)) {
            bitmap.Erase(SKColors.Silver);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(sourcePath);
            data.SaveTo(stream);
        }
        var effective = services.GetRequiredService<EffectiveTemplateBuilder>().Build(loaded.Template, Overrides(percent));
        var source = new LoadedImage(sourcePath, ImageFileFormat.Png, new RasterImageSize(400, 300), null,
            new ImageMetadata { CameraMake = "NIKON", CameraModel = "Logo test", LensModel = "Lens" });
        var output = Path.Combine(directory, "scaled.png");
        var request = services.GetRequiredService<NativeRenderRequestBuilder>().Create(effective, source,
            new NativeOutputImage(output, NativeImageFormat.Png));

        services.GetRequiredService<NativeImageExportWriter>().Write(request, null);

        using var rendered = SKBitmap.Decode(output);
        Assert.NotNull(rendered);
        Assert.Equal(request.Composition.Layout.CanvasSize.Width, rendered.Width);
        Assert.Equal(request.Composition.Layout.CanvasSize.Height, rendered.Height);
    }

    private static NativeCompositionPlan Compose(ServiceProvider services, TemplateLoadResult loaded, decimal percent) {
        var effective = services.GetRequiredService<EffectiveTemplateBuilder>().Build(loaded.Template, Overrides(percent));
        var source = new LoadedImage(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"),
            ImageFileFormat.Png, new RasterImageSize(1000, 600), null,
            new ImageMetadata { CameraMake = "NIKON", CameraModel = "Logo test", LensModel = "Lens" });
        return services.GetRequiredService<NativeRenderRequestBuilder>()
            .CreatePreviewCompositionWithDiagnostics(effective, source).Composition;
    }

    private static RuntimeTemplateOverrides Overrides(decimal percent) => new() {
        Logos = [
            new LogoSourceRuntimeOverride { Slot = LogoSlot.Logo1, InfoBarId = "bottom-info", ItemId = "primary-logo", Source = LogoSource.Registered("brand.nikon") },
            new LogoSourceRuntimeOverride { Slot = LogoSlot.Logo2, InfoBarId = "bottom-info", ItemId = "secondary-logo", Source = LogoSource.Registered("brand.sony.alpha") },
        ],
        InfoBars = [new InfoBarRuntimeOverride {
            InfoBarId = "bottom-info",
            LogoScalePercent = percent,
            Items = [new InfoBarItemRuntimeOverride { ItemId = "logo-connector", Active = true }],
        }],
    };

    private static TemplateLoadResult Load(ServiceProvider services, string templateName = "classic_camera") =>
        services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", templateName, "template.json"));

    private static ServiceProvider CreateServices() => new ServiceCollection().AddWatermarkApplication()
        .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null)).BuildServiceProvider();
}
