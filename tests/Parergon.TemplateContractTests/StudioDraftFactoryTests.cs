using Avalonia.Media.Imaging;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioDraftFactoryTests : IDisposable
{
    private readonly string _directory =
        Path.GetFullPath(Path.Combine(Path.GetTempPath(), "parergon-studio-factory-" + Guid.NewGuid().ToString("N")));

    [Fact]
    public void New_design_is_complete_detached_dirty_and_has_unique_design_identities()
    {
        var serializer = new TemplateDocumentSerializer();
        var factory    = new StudioDraftFactory(serializer, new ApplicationConfigurationService(null, null));
        var first      = factory.Create("  First  ");
        var second     = factory.Create("Second");
        Assert.Equal("First", first.Metadata.Name);
        Assert.Null(first.Metadata.PreviewSample);
        Assert.True(first.HasUnsavedChanges);
        Assert.Null(first.SaveTarget);
        Assert.Null(first.Baseline);
        Assert.Equal(first.DraftId, first.Source.DraftId);
        Assert.NotEqual(first.DraftId, second.DraftId);
        Assert.NotEqual(first.WorkingDefinition.InfoBars[0].Id, second.WorkingDefinition.InfoBars[0].Id);
        Assert.NotEqual(first.WorkingDefinition.InfoBars[0].Root.NodeId,
            second.WorkingDefinition.InfoBars[0].Root.NodeId);
        Assert.Null(first.WorkingDefinition.InfoBars[0].Root.Size);
        Assert.Equal(10, first.WorkingDefinition.FormatVersion);
        Assert.Empty(new TemplateDocumentValidator().Validate(first.WorkingDefinition));
        Assert.NotEmpty(serializer.SerializeSnapshot(serializer.CreateSnapshot(first.WorkingDefinition)));
        Assert.Throws<ArgumentException>(() => factory.Create(" "));
    }

    [Fact]
    public Task New_design_uses_a_registered_card_that_releases_its_bitmap_without_affecting_other_cards() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var serializer = new TemplateDocumentSerializer();
            var draft =
                new StudioDraftFactory(serializer, new ApplicationConfigurationService(null, null))
                    .Create("New design");
            var original = StudioTestFixtures.Document(builtIn: true);
            var document = original with
            {
                Name = draft.Metadata.Name,
                PreviewSample = draft.Metadata.PreviewSample,
                CurrentRevision = original.CurrentRevision with
                {
                    Snapshot = serializer.CreateSnapshot(draft.WorkingDefinition),
                },
            };
            var       thumbnails = new LibraryThumbnailService();
            using var first      = new StudioLibraryEntryViewModel(document, thumbnails);
            using var second     = new StudioLibraryEntryViewModel(document, thumbnails);
            var       bitmap     = first.Thumbnail;
            Assert.NotNull(bitmap);
            Assert.NotNull(second.Thumbnail);
            Assert.Same(bitmap, first.Thumbnail);
            Assert.NotSame(bitmap, second.Thumbnail);
            Assert.Empty(thumbnails.Warnings);
            first.Dispose();
            Assert.Null(first.Thumbnail);
            first.Dispose();
            Assert.Null(first.Thumbnail);
            using var readable = new MemoryStream();
            second.Thumbnail!.Save(readable, PngBitmapEncoderOptions.Default);
            Assert.True(readable.Length > 8);
        });

    [Fact]
    public void Creation_captures_the_model_symbol_setting_once()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "defaults.json");
        File.WriteAllText(path, """{ "schemaVersion": 1, "global": { "cameraModelSymbols": true } }""");
        var configuration = new ApplicationConfigurationService(path, null);
        Assert.Empty(configuration.Warnings);
        var factory = new StudioDraftFactory(new TemplateDocumentSerializer(), configuration);
        var first   = factory.Create("First");
        Assert.True(first.WorkingDefinition.Formatting.CameraModelSymbols);
        Assert.IsType<HideSegmentPolicy>(first.WorkingDefinition.Formatting.OnMissing);
        Assert.Equal("montserrat", first.WorkingDefinition.RootTextStyle.Font!.FamilyId!.Value);

        configuration.SetCameraModelSymbols(false);
        var second = factory.Create("Second");
        Assert.False(second.WorkingDefinition.Formatting.CameraModelSymbols);
        Assert.True(first.WorkingDefinition.Formatting.CameraModelSymbols);
    }

    public void Dispose()
    {
        var temporaryRoot = Path.GetFullPath(Path.GetTempPath())
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (_directory.StartsWith(temporaryRoot, StringComparison.OrdinalIgnoreCase) && Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
