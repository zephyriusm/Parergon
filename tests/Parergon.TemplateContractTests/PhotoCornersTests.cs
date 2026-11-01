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
    public void New_editor_defaults_to_disabled_rounding_and_integer_radius() {
        var edits = new List<PropertyEditCommand>();
        var editor = new PhotoCornersEditorViewModel(edits.Add);
        editor.Configure(Build(Load("minimal").Template));

        Assert.True(editor.IsVisible);
        Assert.True(editor.IsEditable);
        Assert.False(editor.IsEnabled);
        Assert.Equal("12", editor.Text);
        Assert.Empty(edits);

        editor.Configure(null);
        Assert.False(editor.IsVisible);
        Assert.False(editor.IsEditable);
    }

    [Theory]
    [InlineData("-10", "0")]
    [InlineData("-10.0", "0")]
    [InlineData("-10.111111", "0")]
    [InlineData("-0.5", "0")]
    [InlineData("100", "100")]
    [InlineData("100.00", "100")]
    [InlineData("100.11111", "100")]
    [InlineData("101", "100")]
    [InlineData("2.111111", "2")]
    [InlineData("2.0000", "2")]
    [InlineData("2.1", "2")]
    [InlineData("2.4999999999999999", "2")]
    [InlineData("2.4999999999999999999999999999999999999", "2")]
    [InlineData("2.5000000000000000000000000000000000000", "3")]
    [InlineData("3.5", "4")]
    [InlineData("99.49", "99")]
    [InlineData("99.5", "100")]
    [InlineData("0", "0")]
    [InlineData("0.5", "1")]
    [InlineData("+00012.499", "12")]
    public void Input_normalizes_only_when_committed(string input, string expected) {
        var edits = new List<PropertyEditCommand>();
        var editor = new PhotoCornersEditorViewModel(edits.Add);
        editor.Configure(Build(Load("minimal").Template));

        editor.Text = input;
        Assert.Equal(input, editor.Text);
        Assert.Empty(edits);
        editor.Commit();

        Assert.Equal(expected, editor.Text);
        Assert.All(edits, command => {
            Assert.IsType<PhotoCornersKey>(command.PropertyKey);
            var value = Assert.IsType<PhotoCornersValue>(command.Value);
            Assert.False(value.Enabled);
            Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), value.RadiusLogical);
        });
        var count = edits.Count;
        editor.Commit();
        Assert.Equal(count, edits.Count);
    }

    [Theory]
    [InlineData(false, "100")]
    [InlineData(true, "0")]
    public void Very_large_numeric_input_clamps_without_overflow(bool negative, string expected) {
        var edits = new List<PropertyEditCommand>();
        var editor = new PhotoCornersEditorViewModel(edits.Add);
        editor.Configure(Build(Load("minimal").Template));

        editor.Text = (negative ? "-" : "") + new string('9', 400) + ".111111";
        editor.Commit();

        Assert.Equal(expected, editor.Text);
        Assert.Single(edits);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-")]
    [InlineData(".")]
    [InlineData("abc")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public void Invalid_input_restores_the_previous_committed_value(string input) {
        var edits = new List<PropertyEditCommand>();
        var editor = new PhotoCornersEditorViewModel(edits.Add);
        editor.Configure(Build(Load("minimal").Template,
            new PhotoCornersRuntimeOverride(true, 7m)));

        editor.Text = input;
        editor.Commit();

        Assert.Equal("7", editor.Text);
        Assert.True(editor.IsEnabled);
        Assert.Empty(edits);
    }

    [Fact]
    public void Toggle_preserves_the_radius_when_switched_off_and_back_on() {
        var edits = new List<PropertyEditCommand>();
        var editor = new PhotoCornersEditorViewModel(edits.Add);
        editor.Configure(Build(Load("minimal").Template,
            new PhotoCornersRuntimeOverride(true, 7m)));

        editor.IsEnabled = false;
        editor.IsEnabled = true;

        Assert.Equal([false, true], edits.Select(command => Assert.IsType<PhotoCornersValue>(command.Value).Enabled));
        Assert.All(edits, command => Assert.Equal(7m, Assert.IsType<PhotoCornersValue>(command.Value).RadiusLogical));
        Assert.Equal("7", editor.Text);
    }

    [Fact]
    public void Configuring_another_template_discards_an_unfinished_input() {
        var edits = new List<PropertyEditCommand>();
        var editor = new PhotoCornersEditorViewModel(edits.Add);
        editor.Configure(Build(Load("minimal").Template));
        editor.Text = "24.777";

        editor.Configure(Build(Load("classic_camera").Template));
        editor.Commit();

        Assert.Equal("12", editor.Text);
        Assert.Empty(edits);
    }

    [Fact]
    public void Configuring_the_same_template_after_an_unrelated_edit_preserves_unfinished_input() {
        var edits = new List<PropertyEditCommand>();
        var template = Load("minimal").Template;
        var editor = new PhotoCornersEditorViewModel(edits.Add);
        editor.Configure(Build(template));
        editor.Text = "24.777";

        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template,
            new RuntimeTemplateOverrides { BackgroundModeOverride = BackgroundMode.Black });
        editor.Configure(effective);

        Assert.Equal("24.777", editor.Text);
        Assert.Empty(edits);
        editor.Commit();
        Assert.Equal("25", editor.Text);
        Assert.Equal(25m, Assert.IsType<PhotoCornersValue>(Assert.Single(edits).Value).RadiusLogical);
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

    [Fact]
    public void Template_sessions_restore_committed_rounding_and_reset_to_template_defaults() {
        using var services = CreateServices();
        var viewModel = services.GetRequiredService<MainViewModel>();
        var first = Load("minimal");
        var second = Load("classic_camera");
        viewModel.SetActiveTemplate(first.Template, first.Capabilities);
        viewModel.PhotoCornersEditor.IsEnabled = true;
        viewModel.PhotoCornersEditor.Text = "7.333";
        viewModel.PhotoCornersEditor.Commit();
        Assert.True(viewModel.HasUnsavedTemplateChanges);

        viewModel.SetActiveTemplate(second.Template, second.Capabilities);
        Assert.False(viewModel.PhotoCornersEditor.IsEnabled);
        Assert.Equal("12", viewModel.PhotoCornersEditor.Text);
        viewModel.SetActiveTemplate(first.Template, first.Capabilities);
        Assert.True(viewModel.PhotoCornersEditor.IsEnabled);
        Assert.Equal("7", viewModel.PhotoCornersEditor.Text);

        viewModel.ResetWatermarkCommand.Execute(null);
        Assert.False(viewModel.PhotoCornersEditor.IsEnabled);
        Assert.Equal("12", viewModel.PhotoCornersEditor.Text);
        Assert.False(viewModel.HasUnsavedTemplateChanges);
    }

    [Fact]
    public void Switching_templates_commits_unfinished_radius_to_the_previous_session() {
        using var services = CreateServices();
        var viewModel = services.GetRequiredService<MainViewModel>();
        var first = Load("minimal");
        var second = Load("classic_camera");
        viewModel.SetActiveTemplate(first.Template, first.Capabilities);
        viewModel.PhotoCornersEditor.IsEnabled = true;
        viewModel.PhotoCornersEditor.Text = "7.333";

        viewModel.SetActiveTemplate(second.Template, second.Capabilities);
        Assert.False(viewModel.PhotoCornersEditor.IsEnabled);
        Assert.Equal("12", viewModel.PhotoCornersEditor.Text);
        Assert.False(viewModel.HasUnsavedTemplateChanges);

        viewModel.SetActiveTemplate(first.Template, first.Capabilities);
        Assert.True(viewModel.PhotoCornersEditor.IsEnabled);
        Assert.Equal("7", viewModel.PhotoCornersEditor.Text);
        Assert.True(viewModel.HasUnsavedTemplateChanges);
    }

    [Fact]
    public async Task Save_commits_radius_input_and_restores_a_saved_rounding_baseline() {
        var repository = new MemoryRepository();
        using var services = CreateServices(repository);
        var viewModel = services.GetRequiredService<MainViewModel>();
        var loaded = Load("minimal");
        viewModel.SetActiveTemplate(loaded.Template, loaded.Capabilities);
        viewModel.PhotoCornersEditor.IsEnabled = true;
        viewModel.PhotoCornersEditor.Text = "7.333";

        var saved = await viewModel.SaveActiveTemplateAsAsync("Rounded", TestContext.Current.CancellationToken);
        Assert.Equal(new PhotoCornersRuntimeOverride(true, 7m), saved.SavedOverrides.PhotoCorners);
        Assert.Equal("7", viewModel.PhotoCornersEditor.Text);
        Assert.False(viewModel.HasUnsavedTemplateChanges);

        viewModel.PhotoCornersEditor.Text = "8.888";
        var updated = await viewModel.SaveActiveTemplateAsync(TestContext.Current.CancellationToken);
        Assert.Equal(new PhotoCornersRuntimeOverride(true, 9m), updated.SavedOverrides.PhotoCorners);
        viewModel.PhotoCornersEditor.IsEnabled = false;
        viewModel.RestoreSavedTemplateCommand.Execute(null);
        Assert.True(viewModel.PhotoCornersEditor.IsEnabled);
        Assert.Equal("9", viewModel.PhotoCornersEditor.Text);
        Assert.False(viewModel.HasUnsavedTemplateChanges);
    }

    [Fact]
    public async Task Editing_only_saved_radius_text_enables_save_and_saves_the_normalized_value() {
        var repository = new MemoryRepository();
        using var services = CreateServices(repository);
        var viewModel = services.GetRequiredService<MainViewModel>();
        var loaded = Load("minimal");
        viewModel.SetActiveTemplate(loaded.Template, loaded.Capabilities);
        viewModel.PhotoCornersEditor.IsEnabled = true;
        viewModel.PhotoCornersEditor.Text = "7";
        var saved = await viewModel.SaveActiveTemplateAsAsync("Rounded", TestContext.Current.CancellationToken);
        Assert.False(viewModel.PhotoCornersEditor.IsDirty);
        Assert.False(viewModel.TemplateBrowser.SaveCommand.CanExecute(null));
        var saveStateChanges = 0;
        viewModel.TemplateBrowser.SaveCommand.CanExecuteChanged += (_, _) => saveStateChanges++;

        viewModel.PhotoCornersEditor.Text = "8.888";

        Assert.True(viewModel.PhotoCornersEditor.IsDirty);
        Assert.True(viewModel.HasUnsavedTemplateChanges);
        Assert.True(viewModel.TemplateBrowser.SaveCommand.CanExecute(null));
        Assert.True(saveStateChanges > 0);
        await viewModel.TemplateBrowser.SaveCommand.ExecuteAsync(null);

        var updated = await repository.LoadAsync(saved.Id, TestContext.Current.CancellationToken);
        Assert.Equal(new PhotoCornersRuntimeOverride(true, 9m), updated.SavedOverrides.PhotoCorners);
        Assert.Equal("9", viewModel.PhotoCornersEditor.Text);
        Assert.False(viewModel.PhotoCornersEditor.IsDirty);
        Assert.False(viewModel.HasUnsavedTemplateChanges);
        Assert.False(viewModel.TemplateBrowser.SaveCommand.CanExecute(null));
        Assert.False(viewModel.TemplateBrowser.HasError);
    }

    [Fact]
    public async Task Save_as_preserves_new_radius_input_created_after_the_save_snapshot() {
        var repository = new MemoryRepository();
        using var services = CreateServices(repository);
        var viewModel = services.GetRequiredService<MainViewModel>();
        var loaded = Load("minimal");
        viewModel.SetActiveTemplate(loaded.Template, loaded.Capabilities);
        viewModel.PhotoCornersEditor.IsEnabled = true;
        viewModel.PhotoCornersEditor.Text = "7.333";
        var originalEntryId = viewModel.ActiveTemplateEntryId;
        repository.BeforeCreate = () => viewModel.PhotoCornersEditor.Text = "8.888";

        var saved = await viewModel.SaveActiveTemplateAsAsync("Rounded", TestContext.Current.CancellationToken);

        Assert.Equal(new PhotoCornersRuntimeOverride(true, 7m), saved.SavedOverrides.PhotoCorners);
        Assert.Equal(saved.SavedOverrides.PhotoCorners,
            (await repository.LoadAsync(saved.Id, TestContext.Current.CancellationToken)).SavedOverrides.PhotoCorners);
        Assert.NotEqual(originalEntryId, saved.Id);
        Assert.Equal(originalEntryId, viewModel.ActiveTemplateEntryId);
        Assert.Equal("8.888", viewModel.PhotoCornersEditor.Text);
        Assert.True(viewModel.PhotoCornersEditor.IsDirty);
        Assert.True(viewModel.HasUnsavedTemplateChanges);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Restore_and_reset_discard_radius_text_to_their_saved_and_template_baselines(bool overrideRadius) {
        using var services = CreateServices(new MemoryRepository());
        var viewModel = services.GetRequiredService<MainViewModel>();
        var loaded = Load("impression_frame");
        viewModel.SetActiveTemplate(loaded.Template, loaded.Capabilities);
        if (overrideRadius) {
            viewModel.PhotoCornersEditor.Text = "7";
            viewModel.PhotoCornersEditor.Commit();
        }
        await viewModel.SaveActiveTemplateAsAsync("Rounded", TestContext.Current.CancellationToken);
        var savedText = viewModel.PhotoCornersEditor.Text;
        Assert.False(viewModel.HasUnsavedTemplateChanges);

        viewModel.PhotoCornersEditor.Text = "18.888";
        Assert.True(viewModel.PhotoCornersEditor.IsDirty);
        Assert.True(viewModel.RestoreSavedTemplateCommand.CanExecute(null));
        viewModel.RestoreSavedTemplateCommand.Execute(null);

        Assert.Equal(savedText, viewModel.PhotoCornersEditor.Text);
        Assert.False(viewModel.PhotoCornersEditor.IsDirty);
        Assert.False(viewModel.HasUnsavedTemplateChanges);

        viewModel.PhotoCornersEditor.Text = "23.444";
        Assert.True(viewModel.PhotoCornersEditor.IsDirty);
        Assert.True(viewModel.ResetWatermarkCommand.CanExecute(null));
        viewModel.ResetWatermarkCommand.Execute(null);

        Assert.Equal("12", viewModel.PhotoCornersEditor.Text);
        Assert.True(viewModel.PhotoCornersEditor.IsEnabled);
        Assert.False(viewModel.PhotoCornersEditor.IsDirty);
        Assert.Equal(overrideRadius, viewModel.HasUnsavedTemplateChanges);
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
    [InlineData(150, "150")]
    [InlineData(12.3, "12")]
    public void Existing_template_radius_keeps_its_rendering_and_reset_baseline(double radius, string displayedRadius) {
        var serializer = new TemplateJsonSerializer();
        var root = JsonNode.Parse(serializer.Serialize(Load("minimal").Template))!;
        root["formatVersion"] = 6;
        root["canvas"]!["photoCornerRadiusLogical"] = radius;
        var template = serializer.Deserialize(root.ToJsonString());
        var effective = Build(template);

        Assert.Equal(new PhotoCornersSettings(true, (decimal)radius), effective.PhotoCorners);
        var edits = new List<PropertyEditCommand>();
        var editor = new PhotoCornersEditorViewModel(edits.Add);
        editor.Configure(effective);
        editor.Commit();
        Assert.Equal(displayedRadius, editor.Text);
        Assert.Empty(edits);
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
