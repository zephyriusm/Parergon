using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class StudioSamplePhotoTests
{
    [Fact]
    public async Task A_draft_opened_without_a_photo_previews_on_the_sample_with_preset_data_and_null_placeholders()
    {
        var path = Path.Combine(Path.GetTempPath(), "parergon-sample-" + Guid.NewGuid().ToString("N") + ".png");
        await File.WriteAllBytesAsync(path, [0], TestContext.Current.CancellationToken);
        try
        {
            var       previews  = new RecordingPreviews();
            using var workspace = Create(previews, new StudioSamplePhoto { Path = path });
            workspace.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
            await workspace.PreviewWork;

            Assert.Equal(Path.GetFullPath(path), workspace.PreviewPhotoPath);
            Assert.True(workspace.IsPreviewSample);
            Assert.Equal("Sample photo · Sony ILCE-7M4", workspace.PreviewPhotoName);
            var metadata = Assert.IsType<ImageMetadataOverride>(previews.Metadata);
            Assert.Equal("SONY", metadata.CameraMake);
            Assert.Equal("ILCE-7M4", metadata.CameraModel);
            Assert.Equal("24-70mm F2.8 DG DN | Art 019", metadata.LensModel);
            Assert.Equal(70, metadata.FocalLengthMillimeters);
            Assert.Equal(14, metadata.Aperture);
            Assert.Equal(0.004m, metadata.ShutterSpeedSeconds);
            Assert.Equal(100, metadata.Iso);
            Assert.Equal(new DateTime(2025, 5, 4, 17, 13, 13), metadata.DateTimeOriginal);
            var applied = metadata.ApplyTo(new ImageMetadata());
            Assert.Equal(105, applied.FocalLength35Millimeters);
            Assert.Equal("SIGMA", applied.LensMake);
            Assert.Equal(30.5728, applied.GpsLatitude);
            Assert.Equal(104.0668, applied.GpsLongitude);
            Assert.Equal(500, applied.GpsAltitudeMeters);
            Assert.Equal(0, applied.GpsDirectionDegrees);
            Assert.Equal("Chang He", applied.Artist);
            Assert.Equal("© 2025 Chang He", applied.Copyright);
            Assert.Equal("ILCE-7M4 v4.00", applied.SoftwareName);
            var policy = Assert.IsType<FallbackTextPolicy>(previews.Snapshot!.Definition.Formatting.OnMissing);
            Assert.Equal("NULL", policy.Text);
            // The placeholder is a preview aid only: the draft keeps its own policy.
            Assert.IsNotType<FallbackTextPolicy>(workspace.ActiveDraft!.WorkingDefinition.Formatting.OnMissing);

            await workspace.SetPreviewPhotoAsync(path, TestContext.Current.CancellationToken);
            Assert.False(workspace.IsPreviewSample);
            Assert.Null(previews.Metadata);
            Assert.IsNotType<FallbackTextPolicy>(previews.Snapshot!.Definition.Formatting.OnMissing);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Without_a_sample_file_the_preview_waits_for_a_chosen_photo()
    {
        var previews = new RecordingPreviews();
        using var workspace = Create(previews,
            new StudioSamplePhoto { Path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".png") });
        workspace.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
        Assert.Equal("", workspace.PreviewPhotoPath);
        Assert.Equal(0, previews.Calls);
    }

    private static StudioWorkspaceViewModel Create(ITemplatePreviewService previews, StudioSamplePhoto sample)
    {
        var repository = new ControlledStudioRepository(StudioTestFixtures.Document());
        var serializer = new TemplateDocumentSerializer();
        return new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
            new StudioDraftFactory(serializer, new ApplicationConfigurationService(null, null)),
            new StudioStructureEditor(serializer), serializer, new LocalizationService("en-US", preferencePath: null),
            previews, samplePhoto: sample);
    }

    private sealed class RecordingPreviews : ITemplatePreviewService
    {
        public int Calls
        {
            get;
            private set;
        }

        public TemplateSnapshot? Snapshot
        {
            get;
            private set;
        }

        public ImageMetadataOverride? Metadata
        {
            get;
            private set;
        }

        public Task<TemplatePreviewResult> RenderAsync(TemplateSnapshot snapshot, string photoPath,
            double? outputPpi = null,
            int previewLongEdge = 1280, CancellationToken cancellationToken = default) => Record(snapshot, null);

        public Task<TemplatePreviewResult> RenderWithMetadataAsync(TemplateSnapshot snapshot, string photoPath,
            ImageMetadataOverride metadataOverride, double? outputPpi = null, int previewLongEdge = 1280,
            CancellationToken cancellationToken = default) => Record(snapshot, metadataOverride);

        private Task<TemplatePreviewResult> Record(TemplateSnapshot snapshot, ImageMetadataOverride? metadata)
        {
            Calls++;
            Snapshot = snapshot;
            Metadata = metadata;
            return Task.FromException<TemplatePreviewResult>(new InvalidOperationException("Recorded only."));
        }
    }
}
