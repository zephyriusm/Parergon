using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.WatermarkEditing;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class SliderPropertyResetTests {
    [Theory]
    [InlineData("infoBar.size")]
    [InlineData("sidebar.width")]
    [InlineData("background.blur")]
    [InlineData("background.shadow")]
    public void Reset_clears_only_the_requested_property_and_is_idempotent(string name) {
        using var services = CreateServices();
        var loaded = Load(services);
        var current = new RuntimeTemplateOverrides {
            InfoBarPosition = new InfoBarPositionRuntimeOverride { InfoBarId = "bottom-info", Side = CanvasSide.Left },
            InfoBarSize = new InfoBarSizeRuntimeOverride { InfoBarId = "bottom-info", Percent = 16m },
            SidebarWidth = new SidebarWidthRuntimeOverride { Percent = 6m },
            BackgroundModeOverride = BackgroundMode.Black,
            BackgroundBlurOverride = NormalizedIntensity.FromPercent(80m),
            BackgroundShadowOverride = NormalizedIntensity.FromPercent(60m),
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride { Percent = 7m, Color = ArgbColor.Parse("#FF123456") },
                Right = new FrameSideRuntimeOverride { Percent = 8m },
                Bottom = new FrameSideRuntimeOverride { Percent = 22m },
                Left = new FrameSideRuntimeOverride { Percent = 9m },
            },
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "lens-model", FontSizePt = 18m }],
            }],
        };
        var original = RuntimeTemplateOverridesCloner.Clone(current);
        var command = ResetCommand(loaded, name);
        var service = services.GetRequiredService<WatermarkPropertyEditService>();

        var result = service.Apply(loaded.Template, current, loaded.Capabilities, 12, command);

        Assert.True(result.Status == PropertyEditStatus.Committed, result.Error);
        Assert.Equal(13, result.Revision);
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(original, current));
        var candidate = result.CandidateOverrides!;
        Assert.Equal(CanvasSide.Left, candidate.InfoBarPosition!.Side);
        Assert.Equal(BackgroundMode.Black, candidate.BackgroundModeOverride);
        Assert.Equal(name == "infoBar.size" ? null : 16m, candidate.InfoBarSize?.Percent);
        Assert.Equal(name == "sidebar.width" ? null : 6m, candidate.SidebarWidth?.Percent);
        Assert.Equal(name == "background.blur" ? null : 80m, candidate.BackgroundBlurOverride?.Percent);
        Assert.Equal(name == "background.shadow" ? null : 60m, candidate.BackgroundShadowOverride?.Percent);
        Assert.Equal(ArgbColor.Parse("#FF123456"), candidate.Frame!.Top!.Color);
        Assert.Equal(name == "sidebar.width" ? null : 7m, candidate.Frame.Top.Percent);
        Assert.Equal(name == "sidebar.width" ? null : 8m, candidate.Frame.Right?.Percent);
        Assert.Equal(name == "sidebar.width" ? null : 9m, candidate.Frame.Left?.Percent);
        Assert.Equal(name == "infoBar.size" ? null : 22m, candidate.Frame.Bottom?.Percent);
        Assert.Equal(18m, candidate.InfoBars[0].Items[0].FontSizePt);
        Assert.NotSame(current.InfoBars, candidate.InfoBars);

        // Per-side size patches must follow the original sides through the
        // InfoBar position swap, without resetting its position or colors.
        var effective = result.CandidateEffectiveTemplate!;
        Assert.Equal(name == "infoBar.size" ? 10m : 16m, effective.Frame.Left.Percent);
        Assert.Equal(name == "sidebar.width" ? 3m : 6m, effective.Frame.Bottom.Percent);
        var second = service.Apply(loaded.Template, candidate, loaded.Capabilities, 13, command);
        Assert.Equal(PropertyEditStatus.NoChange, second.Status);
        Assert.Null(second.Revision);
    }

    [Theory]
    [InlineData("infoBar.size")]
    [InlineData("sidebar.width")]
    [InlineData("background.blur")]
    [InlineData("background.shadow")]
    public void Reset_removes_explicit_default_payloads_and_restores_a_clean_session(string name) {
        using var services = CreateServices();
        var loaded = Load(services);
        var baseline = services.GetRequiredService<EffectiveTemplateBuilder>().Build(loaded.Template);
        var current = new RuntimeTemplateOverrides {
            InfoBarSize = name == "infoBar.size"
                ? new InfoBarSizeRuntimeOverride { InfoBarId = "bottom-info", Percent = baseline.Frame.Bottom.Percent } : null,
            SidebarWidth = name == "sidebar.width" ? new SidebarWidthRuntimeOverride { Percent = baseline.Frame.Top.Percent } : null,
            BackgroundBlurOverride = name == "background.blur" ? baseline.Background.Blur : null,
            BackgroundShadowOverride = name == "background.shadow" ? baseline.Background.Shadow : null,
        };

        var result = services.GetRequiredService<WatermarkPropertyEditService>()
            .Apply(loaded.Template, current, loaded.Capabilities, 3, ResetCommand(loaded, name));

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(new RuntimeTemplateOverrides(), result.CandidateOverrides));
        Assert.False(WatermarkResetService.HasWatermarkOverrides(result.CandidateOverrides!));
    }

    [Fact]
    public void Reset_restores_fractional_defaults_and_saved_default_snapshots() {
        using var services = CreateServices();
        var loaded = Load(services);
        var json = JsonNode.Parse(new TemplateJsonSerializer().Serialize(loaded.Template))!;
        json["frame"]!["bottom"]!["percent"] = 10.5m;
        json.AsObject().Remove("background");
        var template = new TemplateJsonSerializer().Deserialize(json.ToJsonString());
        var defaults = new BuiltInTemplateDefaults {
            Background = new BackgroundSettings {
                Blur = NormalizedIntensity.FromPercent(37m),
                Shadow = NormalizedIntensity.FromPercent(23m),
            },
        };
        var serializer = new UserTemplateSerializer();
        var document = serializer.Create(Guid.NewGuid().ToString("N"), "Slider defaults", template.Id,
            template, loaded.Capabilities, defaults, new RuntimeTemplateOverrides {
                InfoBarSize = new InfoBarSizeRuntimeOverride { InfoBarId = "bottom-info", Percent = 18m },
                BackgroundBlurOverride = NormalizedIntensity.FromPercent(80m),
                BackgroundShadowOverride = NormalizedIntensity.FromPercent(70m),
            }, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        document = serializer.Deserialize(serializer.Serialize(document));
        var host = services.GetRequiredService<MainViewModel>();
        host.SetActiveTemplateEntry(document.Id, document.PresetId, document.Name,
            document.BaseTemplateSnapshot, loaded.Capabilities, document.SavedOverrides, document.DefaultsSnapshot);

        host.SpacingEditor.Editors.Single(editor => editor.PropertyKey is InfoBarSizeKey).ResetCommand.Execute(null);
        host.BackgroundEditor.BlurEditor!.ResetCommand.Execute(null);
        host.BackgroundEditor.ShadowEditor!.ResetCommand.Execute(null);

        Assert.Equal(10.5d, host.SpacingEditor.Editors.Single(editor => editor.PropertyKey is InfoBarSizeKey).Value);
        Assert.Equal(37d, host.BackgroundEditor.BlurEditor!.Value);
        Assert.Equal(23d, host.BackgroundEditor.ShadowEditor!.Value);
        Assert.False(host.CanResetWatermark);
        Assert.True(host.HasUnsavedTemplateChanges);
    }

    [Theory]
    [InlineData(CapabilityMode.Fixed)]
    [InlineData(CapabilityMode.Hidden)]
    public void Reset_requires_an_editable_capability(CapabilityMode mode) {
        using var services = CreateServices();
        var loaded = Load(services);
        var capabilities = new ResolvedCapabilitySet(loaded.Capabilities.Select(capability => capability with { Mode = mode }));
        var current = new RuntimeTemplateOverrides { SidebarWidth = new SidebarWidthRuntimeOverride { Percent = 6m } };

        var result = services.GetRequiredService<WatermarkPropertyEditService>()
            .Apply(loaded.Template, current, capabilities, 8, ResetCommand(loaded, "sidebar.width"));

        Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(result.Revision);
        Assert.Equal(6m, current.SidebarWidth.Percent);
    }

    [Fact]
    public Task Reset_discards_pending_pointer_input_and_keeps_content_drafts() => AvaloniaTestRuntime.RunAsync(async () => {
        using var services = CreateServices();
        var loaded = Load(services);
        var host = services.GetRequiredService<MainViewModel>();
        host.SetActiveTemplate(loaded.Template, loaded.Capabilities);
        var slot = host.ContentEditor.InfoBars.SelectMany(bar => bar.Slots).First();
        slot.ApplyOption(slot.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
        slot.SimpleCustomText = "Unfinished text";
        var editor = host.SpacingEditor.Editors.Single(editor => editor.PropertyKey is SidebarWidthKey);
        editor.Value = 7d;

        editor.ResetCommand.Execute(null);
        editor.CommitNow();
        await Task.Delay(PercentagePropertyEditorViewModel.CommitDebounce + TimeSpan.FromMilliseconds(30));

        Assert.Equal(3d, editor.Value);
        Assert.True(host.ContentEditor.IsDirty);
        Assert.Equal("Unfinished text", slot.SimpleCustomText);
    });

    private static PropertyEditCommand ResetCommand(TemplateLoadResult loaded, string name) =>
        new(loaded.Capabilities.Single(capability => capability.PropertyKey.CanonicalName == name).PropertyKey,
            new SliderDefaultValue());

    private static TemplateLoadResult Load(ServiceProvider services) => services.GetRequiredService<TemplateLoader>()
        .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));

    private static ServiceProvider CreateServices() => new ServiceCollection()
        .AddWatermarkApplication()
        .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
        .BuildServiceProvider();
}
