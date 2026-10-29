using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Native;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioFullEditingLoopTests {
    [Fact]
    public Task Typed_edit_history_file_round_trip_and_draft_application_share_the_real_preview_and_export_plan() =>
        AvaloniaTestRuntime.RunAsync(async () => {
            var root = Path.Combine(AppContext.BaseDirectory, "studio-full-editing-artifacts", Guid.NewGuid().ToString("N"));
            var output = Path.Combine(root, "output");
            Directory.CreateDirectory(output);
            using var services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .AddSingleton(new TemplateExitPreferences(preferencePath: null))
                .AddSingleton(new TemplateLibraryStoreOptions { DirectoryPath = Path.Combine(root, "library") })
                .BuildServiceProvider();
            var workspace = services.GetRequiredService<WorkspaceViewModel>();
            var studio = workspace.Studio;
            var initial = StudioTestFixtures.Document();
            studio.OpenDraft(StudioDraft.FromLibrary(initial));
            workspace.ShowStudioCommand.Execute(null);
            studio.SelectedNode = studio.RootNodes[0].Children[0];
            var textId = studio.SelectedNode!.NodeId;
            studio.NodeEditor!.UseLiteralCommand.Execute(null);
            studio.NodeEditor.LiteralText = "STUDIO COMPLETE LOOP";
            var canvas = studio.DesignInspector!.FindSection("template")!.Children.Single(item => item.Name == nameof(TemplateDefinition.Canvas));
            canvas.Children.Single(item => item.Name == nameof(DesignCanvas.PhotoCornerRadius)).TextValue = "6";
            Assert.True(studio.TryApplyInputs(), studio.ErrorMessage);
            Assert.Equal(1, studio.ActiveDraft!.EditRevision);
            Assert.Equal(6, studio.ActiveDraft.WorkingDefinition.Canvas.PhotoCornerRadius);
            studio.UndoCommand.Execute(null);
            Assert.False(studio.HasUnsavedChanges);
            studio.RedoCommand.Execute(null);
            Assert.Equal(textId, studio.SelectedNode!.NodeId);
            Assert.Equal("STUDIO COMPLETE LOOP", Text(studio.ActiveDraft.WorkingDefinition).Value);

            studio.SaveAsCommand.Execute(null);
            studio.SaveName = "Studio complete editing acceptance";
            await studio.ConfirmNameCommand.ExecuteAsync(null);
            Assert.False(studio.HasError, studio.ErrorMessage);
            Assert.False(studio.HasUnsavedChanges);
            var repository = services.GetRequiredService<ITemplateLibraryRepository>();
            var saved = await repository.LoadAsync(studio.ActiveDraft.SaveTarget!.TemplateId, TestContext.Current.CancellationToken);
            studio.CloseDraftCommand.Execute(null);
            studio.OpenDraft(StudioDraft.FromLibrary(saved));
            Assert.Equal(textId, Assert.IsType<ContainerNode>(studio.ActiveDraft!.WorkingDefinition.InfoBars[0].Root).Children[0].Node.NodeId);
            Assert.Equal(6, studio.ActiveDraft.WorkingDefinition.Canvas.PhotoCornerRadius);

            var sample = Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
            await studio.SetPreviewPhotoAsync(sample, TestContext.Current.CancellationToken);
            Assert.False(studio.HasPreviewError, studio.PreviewError);
            Assert.NotNull(studio.PreviewBitmap);
            var probe = services.GetRequiredService<ImageProbeService>().Probe(sample);
            var photo = new ImageItemViewModel(probe, 192) { IsSelected = true };
            workspace.Gallery.Session.Images.Add(photo);
            workspace.Gallery.OutputPpiText = "300";
            Assert.True(await workspace.ApplyStudioDraftToGalleryAsync(TestContext.Current.CancellationToken), studio.ErrorMessage);
            Assert.True(workspace.IsGalleryActive);
            var instance = photo.V8WatermarkInstance!;
            Assert.Equal(studio.ActiveDraft.DraftId, instance.Source.DraftId);
            Assert.Null(instance.Source.TemplateId);
            Assert.Equal(saved.CurrentRevision.Snapshot.ContentHash, instance.Snapshot.ContentHash);

            var instances = services.GetRequiredService<GalleryInstanceService>();
            var input = new GalleryPhotoRenderInput(photo.PhotoId, sample, instances.Materialize(instance).Snapshot, OutputPpi: 300);
            var renderer = services.GetRequiredService<IGalleryTemplateRenderService>();
            var validated = await renderer.ValidateAsync(input, TestContext.Current.CancellationToken);
            var preview = await renderer.PreviewAsync(input, 512, TestContext.Current.CancellationToken);
            using var bitmap = preview.Bitmap;
            var contracts = services.GetRequiredService<NativeRenderContractSerializer>();
            Assert.Equal(contracts.SerializeCompositionUtf8(validated.Plan.Composition), contracts.SerializeCompositionUtf8(preview.Plan.Composition));
            Assert.Contains(preview.Plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>(),
                item => item.Text == "STUDIO COMPLETE LOOP");
            Assert.Equal(512, Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height));
            var exported = await renderer.ExportAsync([input], output, OutputFormatMode.Png, 95,
                cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(1, exported.Succeeded);
            Assert.Empty(exported.Failures);
            using var image = new Bitmap(Assert.Single(Directory.GetFiles(output, "*.png")));
            Assert.Equal(validated.Plan.Composition.Layout.CanvasSize.Width, image.PixelSize.Width);
            Assert.Equal(validated.Plan.Composition.Layout.CanvasSize.Height, image.PixelSize.Height);
            Assert.False(studio.HasUnsavedChanges);
        });

    private static LiteralSegment Text(TemplateDefinition definition) => Assert.IsType<LiteralSegment>(Assert.Single(
        Assert.IsType<TextNode>(Assert.IsType<ContainerNode>(definition.InfoBars[0].Root).Children[0].Node).Content.Segments));
}
