using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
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
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class PhotoCornersTests {
    static PhotoCornersTests() {
        var context = SynchronizationContext.Current;
        try {
            AvaloniaTestRuntime.EnsureInitialized();
        } finally {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    [Fact]
    public void Property_pipeline_commits_rounding_without_capability_sidecar_and_preserves_other_edits() {
        using var services = CreateServices();
        var template = Load("minimal").Template;
        var current = new RuntimeTemplateOverrides { BackgroundModeOverride = BackgroundMode.Black };
        var result = services.GetRequiredService<WatermarkPropertyEditService>().Apply(
            template, current, ResolvedCapabilitySet.Empty, 12,
            new PropertyEditCommand(new PhotoCornersKey(), new PhotoCornersValue(true, 7m)));

        Assert.True(result.Status == PropertyEditStatus.Committed, result.Error ?? result.Status.ToString());
        Assert.Equal(13, result.Revision);
        Assert.Equal(new PhotoCornersRuntimeOverride(true, 7m), result.CandidateOverrides!.PhotoCorners);
        Assert.Equal(BackgroundMode.Black, result.CandidateOverrides.BackgroundModeOverride);
        Assert.True(result.CandidateEffectiveTemplate!.PhotoCorners.Enabled);
        Assert.Equal(7m, result.CandidateEffectiveTemplate.PhotoCorners.RadiusLogical);
        Assert.Null(current.PhotoCorners);
        Assert.Equal(0m, template.Canvas.PhotoCornerRadiusLogical);

        var unrelated = services.GetRequiredService<WatermarkPropertyEditService>().Apply(
            template, result.CandidateOverrides, Load("minimal").Capabilities, 13,
            new PropertyEditCommand(new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Blurry)));
        Assert.True(unrelated.Status == PropertyEditStatus.Committed, unrelated.Error ?? unrelated.Status.ToString());
        Assert.Equal(new PhotoCornersRuntimeOverride(true, 7m), unrelated.CandidateOverrides!.PhotoCorners);
    }

    [Theory]
    [InlineData("-0.1")]
    [InlineData("101")]
    [InlineData("100.1")]
    [InlineData("2.1")]
    [InlineData("2.11")]
    public void Property_pipeline_rejects_unsupported_runtime_values(string input) {
        using var services = CreateServices();
        var value = decimal.Parse(input, System.Globalization.CultureInfo.InvariantCulture);
        var result = services.GetRequiredService<WatermarkPropertyEditService>().Apply(
            Load("minimal").Template, new RuntimeTemplateOverrides(), ResolvedCapabilitySet.Empty, 12,
            new PropertyEditCommand(new PhotoCornersKey(), new PhotoCornersValue(true, value)));

        Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        Assert.Null(result.CandidateOverrides);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void Property_pipeline_accepts_integer_range_boundaries(int radius) {
        using var services = CreateServices();
        var result = services.GetRequiredService<WatermarkPropertyEditService>().Apply(
            Load("minimal").Template, new RuntimeTemplateOverrides(), ResolvedCapabilitySet.Empty, 12,
            new PropertyEditCommand(new PhotoCornersKey(), new PhotoCornersValue(true, radius)));

        Assert.True(result.Status == PropertyEditStatus.Committed, result.Error ?? result.Status.ToString());
        Assert.Equal(new PhotoCornersSettings(true, radius), result.CandidateEffectiveTemplate!.PhotoCorners);
    }

    [Fact]
    public void Clone_comparer_and_reset_include_both_rounding_fields() {
        var template = Load("minimal").Template;
        var current = new RuntimeTemplateOverrides { PhotoCorners = new PhotoCornersRuntimeOverride(false, 7m) };
        var clone = RuntimeTemplateOverridesCloner.Clone(current);

        Assert.NotSame(current, clone);
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(current, clone));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(current,
            new RuntimeTemplateOverrides { PhotoCorners = new PhotoCornersRuntimeOverride(true, 7m) }));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(current,
            new RuntimeTemplateOverrides { PhotoCorners = new PhotoCornersRuntimeOverride(false, 8m) }));
        Assert.True(WatermarkResetService.HasWatermarkOverrides(current));

        var reset = new WatermarkResetService(new EffectiveTemplateBuilder(new WatermarkTemplateValidator()))
            .ResetWatermark(template, current, 12);
        Assert.Equal(WatermarkResetStatus.Committed, reset.Status);
        Assert.Null(reset.CandidateOverrides!.PhotoCorners);
        Assert.False(reset.CandidateEffectiveTemplate!.PhotoCorners.Enabled);
        Assert.Equal(PhotoCornersSettings.DefaultRadiusLogical, reset.CandidateEffectiveTemplate.PhotoCorners.RadiusLogical);
        Assert.False(WatermarkResetService.HasWatermarkOverrides(reset.CandidateOverrides));
        Assert.Equal(new PhotoCornersRuntimeOverride(false, 7m), current.PhotoCorners);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void User_template_round_trip_keeps_the_switch_and_radius(bool enabled) {
        var loaded = Load("minimal");
        var serializer = new UserTemplateSerializer();
        var document = serializer.Create(Guid.NewGuid().ToString("N"), "Rounded", loaded.Template.Id,
            loaded.Template, loaded.Capabilities, BuiltInTemplateDefaults.Standard,
            new RuntimeTemplateOverrides { PhotoCorners = new PhotoCornersRuntimeOverride(enabled, 7m) },
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

        var restored = serializer.Deserialize(serializer.Serialize(document));

        Assert.Equal(new PhotoCornersRuntimeOverride(enabled, 7m), restored.SavedOverrides.PhotoCorners);
        Assert.Equal(5, restored.BaseTemplateSnapshot.FormatVersion);
        Assert.Equal(document.PresetRevision, restored.PresetRevision);
        Assert.Equal(new PhotoCornersSettings(enabled, 7m),
            Build(restored.BaseTemplateSnapshot, restored.SavedOverrides.PhotoCorners).PhotoCorners);
    }

    [Theory]
    [InlineData("2.1", 2, true)]
    [InlineData("2.5", 3, true)]
    [InlineData("7.3", 7, true)]
    [InlineData("7.3", 7, false)]
    public void Legacy_saved_decimal_radius_loads_as_an_integer_and_preserves_other_fields(
        string legacyRadius, int expectedRadius, bool enabled) {
        var loaded = Load("minimal");
        var serializer = new UserTemplateSerializer();
        var document = serializer.Create(Guid.NewGuid().ToString("N"), "Rounded", loaded.Template.Id,
            loaded.Template, loaded.Capabilities, BuiltInTemplateDefaults.Standard,
            new RuntimeTemplateOverrides {
                PhotoCorners = new PhotoCornersRuntimeOverride(enabled, PhotoCornersSettings.DefaultRadiusLogical),
                BackgroundModeOverride = BackgroundMode.Black,
            }, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var root = JsonNode.Parse(serializer.Serialize(document))!;
        root["savedOverrides"]!["photoCorners"]!["radiusLogical"] =
            decimal.Parse(legacyRadius, System.Globalization.CultureInfo.InvariantCulture);

        var restored = serializer.Deserialize(root.ToJsonString());

        Assert.Equal(new PhotoCornersRuntimeOverride(enabled, expectedRadius), restored.SavedOverrides.PhotoCorners);
        Assert.Equal(BackgroundMode.Black, restored.SavedOverrides.BackgroundModeOverride);
        Assert.Equal(document.PresetRevision, restored.PresetRevision);
        Assert.Equal(document.Id, restored.Id);
        Assert.Equal(document.CreatedAt, restored.CreatedAt);
        Assert.Equal(document.UpdatedAt, restored.UpdatedAt);
        Assert.Equal(new PhotoCornersSettings(enabled, expectedRadius),
            Build(restored.BaseTemplateSnapshot, restored.SavedOverrides.PhotoCorners).PhotoCorners);

        var savedJson = serializer.Serialize(restored);
        Assert.Equal((decimal)expectedRadius,
            JsonNode.Parse(savedJson)!["savedOverrides"]!["photoCorners"]!["radiusLogical"]!.GetValue<decimal>());
        var savedAgain = serializer.Deserialize(savedJson);
        Assert.Equal(restored.SavedOverrides.PhotoCorners, savedAgain.SavedOverrides.PhotoCorners);
        Assert.Equal(BackgroundMode.Black, savedAgain.SavedOverrides.BackgroundModeOverride);
        Assert.Equal(document.PresetRevision, savedAgain.PresetRevision);
    }

    [Theory]
    [InlineData("2.11")]
    [InlineData("-0.1")]
    [InlineData("-10")]
    [InlineData("50.1")]
    [InlineData("100.1")]
    public void Legacy_saved_invalid_radius_is_rejected_instead_of_migrated(string invalidRadius) {
        var loaded = Load("minimal");
        var serializer = new UserTemplateSerializer();
        var document = serializer.Create(Guid.NewGuid().ToString("N"), "Rounded", loaded.Template.Id,
            loaded.Template, loaded.Capabilities, BuiltInTemplateDefaults.Standard,
            new RuntimeTemplateOverrides {
                PhotoCorners = new PhotoCornersRuntimeOverride(true, PhotoCornersSettings.DefaultRadiusLogical),
            }, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var root = JsonNode.Parse(serializer.Serialize(document))!;
        root["savedOverrides"]!["photoCorners"]!["radiusLogical"] =
            decimal.Parse(invalidRadius, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Throws<JsonException>(() => serializer.Deserialize(root.ToJsonString()));
    }

    [Theory]
    [InlineData(1000, 500, 7.0)]
    [InlineData(2000, 1000, 14.0)]
    [InlineData(1000, 10, 5.0)]
    public void Native_preview_and_export_share_the_scaled_and_clamped_radius(int width, int height, double expected) {
        using var services = CreateServices();
        var effective = Build(Load("minimal").Template, new PhotoCornersRuntimeOverride(true, 7m));
        var source = new LoadedImage("rounding-source.png", ImageFileFormat.Png,
            new RasterImageSize(width, height), null, new ImageMetadata());
        var builder = services.GetRequiredService<NativeRenderRequestBuilder>();
        var preview = builder.CreatePreviewCompositionWithDiagnostics(effective, source).Composition;
        var export = builder.Create(effective, source, new NativeOutputImage("rounding-output.png", NativeImageFormat.Png));

        Assert.Equal(expected, preview.Photo!.CornerRadiusPx, 6);
        Assert.Equal(preview.Photo, export.Composition.Photo);
        var disabled = Build(Load("minimal").Template, new PhotoCornersRuntimeOverride(false, 7m));
        Assert.Null(builder.CreatePreviewCompositionWithDiagnostics(disabled, source).Composition.Photo);
    }

    [Theory]
    [InlineData(150)]
    [InlineData(12.3)]
    public void Existing_template_radius_keeps_its_rendering_and_reset_baseline(double radius) {
        var serializer = new TemplateJsonSerializer();
        var root = JsonNode.Parse(serializer.Serialize(Load("minimal").Template))!;
        root["formatVersion"] = 6;
        root["canvas"]!["photoCornerRadiusLogical"] = radius;
        var template = serializer.Deserialize(root.ToJsonString());
        var effective = Build(template);

        Assert.Equal(new PhotoCornersSettings(true, (decimal)radius), effective.PhotoCorners);
        var reset = new WatermarkResetService(new EffectiveTemplateBuilder(new WatermarkTemplateValidator()))
            .ResetWatermark(template,
                new RuntimeTemplateOverrides { PhotoCorners = new PhotoCornersRuntimeOverride(false, 7m) }, 0);
        Assert.Equal(new PhotoCornersSettings(true, (decimal)radius), reset.CandidateEffectiveTemplate!.PhotoCorners);
    }

    private static TemplateLoadResult Load(string directory) {
        return new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", directory, "template.json"));
    }

    private static EffectiveTemplate Build(WatermarkTemplate template, PhotoCornersRuntimeOverride? corners = null) {
        return new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template,
            new RuntimeTemplateOverrides { PhotoCorners = corners });
    }

    private static ServiceProvider CreateServices(IUserTemplateRepository? repository = null) {
        var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null));
        if (repository is not null) {
            services.AddSingleton(repository);
            services.AddSingleton<UserTemplateService>();
        }
        return services.BuildServiceProvider();
    }

    private sealed class MemoryRepository : IUserTemplateRepository {
        private readonly Dictionary<string, UserTemplateDocument> _documents = [];
        private readonly UserTemplateSerializer _serializer = new();

        public Action? BeforeCreate { get; set; }

        public Task<IReadOnlyList<UserTemplateLoadResult>> LoadAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UserTemplateLoadResult>>(_documents.Values
                .Select(document => new UserTemplateLoadResult(document.Id, document, null)).ToArray());

        public Task<UserTemplateDocument> LoadAsync(string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_serializer.Deserialize(_serializer.Serialize(_documents[id])));

        public Task CreateAsync(UserTemplateDocument document, CancellationToken cancellationToken = default) {
            BeforeCreate?.Invoke();
            _documents.Add(document.Id, _serializer.Deserialize(_serializer.Serialize(document)));
            return Task.CompletedTask;
        }

        public Task UpdateAsync(UserTemplateDocument document, CancellationToken cancellationToken = default,
            DateTimeOffset? expectedUpdatedAt = null) {
            if (expectedUpdatedAt is { } expected && _documents[document.Id].UpdatedAt != expected) {
                throw new InvalidOperationException("The saved template version changed.");
            }
            _documents[document.Id] = _serializer.Deserialize(_serializer.Serialize(document));
            return Task.CompletedTask;
        }

        public Task<UserTemplateDocument> RenameAsync(string id, string name, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteAsync(string id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
