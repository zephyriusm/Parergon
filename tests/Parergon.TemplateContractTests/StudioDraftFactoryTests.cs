using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels;
using Avalonia.Media.Imaging;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioDraftFactoryTests : IDisposable {
    private readonly string _directory = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "parergon-studio-factory-" + Guid.NewGuid().ToString("N")));

    [Fact]
    public void New_design_is_complete_detached_dirty_and_has_unique_design_identities() {
        var serializer = new TemplateDocumentSerializer();
        var factory = new StudioDraftFactory(serializer, new ApplicationConfigurationService(null, null));
        var first = factory.Create("  First  ");
        var second = factory.Create("Second");
        Assert.Equal("First", first.Metadata.Name);
        Assert.Equal("v8.minimal", first.Metadata.ThumbnailId);
        Assert.True(first.HasUnsavedChanges);
        Assert.Null(first.SaveTarget);
        Assert.Null(first.Baseline);
        Assert.Equal(first.DraftId, first.Source.DraftId);
        Assert.NotEqual(first.DraftId, second.DraftId);
        Assert.NotEqual(first.WorkingDefinition.InfoBars[0].InfoBarId, second.WorkingDefinition.InfoBars[0].InfoBarId);
        Assert.NotEqual(first.WorkingDefinition.InfoBars[0].Root.NodeId, second.WorkingDefinition.InfoBars[0].Root.NodeId);
        Assert.NotEqual(first.WorkingDefinition.Placements[0].PlacementId, second.WorkingDefinition.Placements[0].PlacementId);
        Assert.Null(first.WorkingDefinition.InfoBars[0].Root.Size);
        Assert.Equal(8, first.WorkingDefinition.FormatVersion);
        Assert.Equal(2, first.WorkingCapabilities.FormatVersion);
        Assert.Empty(new TemplateDocumentValidator().Validate(first.WorkingDefinition, first.WorkingCapabilities));
        Assert.NotEmpty(serializer.SerializeSnapshot(serializer.CreateSnapshot(first.WorkingDefinition, first.WorkingCapabilities)));
        Assert.Throws<ArgumentException>(() => factory.Create(" "));
    }

    [Fact]
    public Task New_design_uses_a_registered_card_that_releases_its_bitmap_without_affecting_other_cards() => AvaloniaTestRuntime.RunAsync(() => {
        var serializer = new TemplateDocumentSerializer();
        var draft = new StudioDraftFactory(serializer, new ApplicationConfigurationService(null, null)).Create("New design");
        var original = StudioTestFixtures.Document();
        var document = original with {
            Name = draft.Metadata.Name,
            ThumbnailId = draft.Metadata.ThumbnailId,
            CurrentRevision = original.CurrentRevision with {
                Snapshot = serializer.CreateSnapshot(draft.WorkingDefinition, draft.WorkingCapabilities),
            },
        };
        var registry = new TemplatePreviewRegistry();
        using var first = new StudioLibraryEntryViewModel(document, registry);
        using var second = new StudioLibraryEntryViewModel(document, registry);
        var bitmap = first.Thumbnail;
        Assert.NotNull(bitmap);
        Assert.NotNull(second.Thumbnail);
        Assert.Same(bitmap, first.Thumbnail);
        Assert.NotSame(bitmap, second.Thumbnail);
        Assert.Empty(registry.Warnings);
        first.Dispose();
        Assert.Null(first.Thumbnail);
        first.Dispose();
        Assert.Null(first.Thumbnail);
        using var readable = new MemoryStream();
        second.Thumbnail!.Save(readable, PngBitmapEncoderOptions.Default);
        Assert.True(readable.Length > 8);
    });

    [Theory]
    [InlineData("white", "#FFFFFFFF")]
    [InlineData("black", "#FF000000")]
    [InlineData("blurry", null)]
    public void Creation_captures_only_representable_preferences_once(string mode, string? expectedColor) {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "defaults.json");
        File.WriteAllText(path, $$"""
            { "schemaVersion": 1, "global": { "cameraModelSymbols": true }, "templateDefaults": {
                "borderPercent": 7, "borderColor": "#FF123456", "background": { "mode": "{{mode}}", "blur": 67 },
                "metadataDefaults": { "onMissing": "fallback" }, "backgroundShadowPercent": 90,
                "infoBar": { "defaultFontId": "legacy-face", "logoScalePercent": 20 }
            } }
            """);
        var configuration = new ApplicationConfigurationService(path, null);
        Assert.Empty(configuration.Warnings);
        var factory = new StudioDraftFactory(new TemplateDocumentSerializer(), configuration);
        var first = factory.Create("First");
        var definition = first.WorkingDefinition;
        Assert.True(definition.Formatting.CameraModelSymbols);
        Assert.IsType<HideSegmentPolicy>(definition.Formatting.OnMissing);
        Assert.Equal("montserrat", definition.RootTextStyle.Font!.FamilyId!.Value);
        Assert.Equal(70, Assert.IsType<AbsoluteLength>(Assert.IsType<BorderFrameEdge>(definition.Frame.Top).Thickness).Value);
        Assert.Equal("#FF123456", Assert.IsType<BorderFrameEdge>(definition.Frame.Left).Color);
        Assert.IsType<InfoBarFrameEdge>(definition.Frame.Bottom);
        if (expectedColor is null) Assert.Equal(67, Assert.IsType<BlurredPhotoBackground>(definition.Background).Blur);
        else Assert.Equal(expectedColor, Assert.IsType<SolidBackground>(definition.Background).Color);

        configuration.SetCameraModelSymbols(false);
        var second = factory.Create("Second");
        Assert.False(second.WorkingDefinition.Formatting.CameraModelSymbols);
        Assert.True(first.WorkingDefinition.Formatting.CameraModelSymbols);
    }

    public void Dispose() {
        var temporaryRoot = Path.GetFullPath(Path.GetTempPath())
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (_directory.StartsWith(temporaryRoot, StringComparison.OrdinalIgnoreCase) && Directory.Exists(_directory)) {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
