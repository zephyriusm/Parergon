using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Native;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Controls;
using Parergon.App.Views.Shell;
using Parergon.App.Views.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class V8StudioPreviewViewTests
{
    [Fact]
    public Task Formal_builtin_and_real_photo_render_in_studio_and_applied_structure_refreshes_the_image() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            var       studio  = fixture.Workspace.Studio;
            await studio.InitializeAsync(TestContext.Current.CancellationToken);
            var builtin = studio.LibraryEntries.Single(entry => entry.TemplateId == "builtin.classic-camera");
            await studio.OpenTemplateCommand.ExecuteAsync(builtin);
            var draft    = studio.ActiveDraft!;
            var baseline = draft.Baseline;
            var hash     = baseline!.Snapshot.ContentHash;
            Assert.Equal(TemplateSourceKind.BuiltIn, builtin.Document.Source);
            Assert.False(studio.HasUnsavedChanges);
            Assert.Null(draft.SaveTarget);

            var photo = Path.Combine(AppContext.BaseDirectory, "photos", "DSC_0411-3.jpg");
            Assert.True(File.Exists(photo), "The formal Studio preview acceptance photo is missing: " + photo);
            await studio.SetPreviewPhotoAsync(photo, TestContext.Current.CancellationToken);
            Assert.False(studio.HasPreviewError, studio.PreviewError);
            Assert.True(studio.HasPreviewBitmap);
            Assert.False(studio.IsPreviewBusy);
            Assert.False(studio.HasUnsavedChanges);
            Assert.False(studio.HasPendingInputs);
            Assert.Equal(0, draft.EditRevision);
            Assert.Same(baseline, draft.Baseline);
            var preview = studio.PreviewBitmap!;
            var plan    = studio.PreviewPlan!;
            // The opened draft selects its first object, so the centre directly renders that info bar at viewport pixel density.
            Assert.True(studio.IsInfoBarView);
            Assert.Same(studio.PreviewImage, fixture.View.FindStudioControl<Image>("StudioPreviewImage")!.Source);
            Assert.Same(preview, Assert.IsType<WriteableBitmap>(studio.PreviewImage));
            Assert.NotEmpty(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
                .OfType<NativeTextInfoBarItem>());
            Assert.NotEmpty(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
                .OfType<NativeLogoInfoBarItem>());
            Assert.InRange(Math.Max(preview.PixelSize.Width, preview.PixelSize.Height), 1, 1280);
            Assert.True(plan.OutputContext.TargetPhotoSize.Width > preview.PixelSize.Width);
            Assert.NotEmpty(studio.PreviewContextSummary);
            fixture.Capture("studio-v8-classic");

            fixture.Workspace.ShowGalleryCommand.Execute(null);
            Assert.Same(preview, studio.PreviewBitmap);
            fixture.Workspace.ShowStudioCommand.Execute(null);
            Assert.Same(preview, studio.PreviewBitmap);
            Assert.Same(draft, studio.ActiveDraft);
            Assert.Same(plan, studio.PreviewPlan);

            // Studio has no PPI input; the preview renders without one.
            Assert.Null(fixture.View.FindStudioControl<TextBox>("StudioPreviewPpiInput"));
            Assert.Null(studio.PreviewPlan!.OutputContext.OutputPpi);
            Assert.False(studio.HasUnsavedChanges);
            Assert.Equal(0, draft.EditRevision);
            Assert.Same(baseline, draft.Baseline);
            var beforeEdit = studio.PreviewBitmap;
            var beforePlan = studio.PreviewPlan;
            var beforeRoot = Assert.Single(beforePlan.Layout.Placements).Root;
            var originalGap = Assert
                .IsType<StackLayout>(Assert.IsType<ContainerNode>(draft.WorkingDefinition.InfoBars[0].Root).Layout).Gap;
            fixture.Arrange();
            fixture.View.FindStudioControl<UnitNumberField>("StudioStackGapInput")!.ValueInput.SetCurrentValue(
                TextBox.TextProperty,
                (originalGap + 13).ToString("G", CultureInfo.InvariantCulture));
            Assert.True(studio.HasPendingInputs);
            // Edits publish on their own after a short pause; the old image stays until the new one is ready.
            await studio.LiveApplyWork;
            Assert.False(studio.HasPendingInputs);
            Assert.Same(beforeEdit, studio.PreviewBitmap);
            await studio.PreviewWork;

            Assert.False(studio.HasPreviewError, studio.PreviewError);
            Assert.True(studio.HasPreviewBitmap);
            Assert.NotSame(beforeEdit, studio.PreviewBitmap);
            Assert.NotSame(beforePlan, studio.PreviewPlan);
            Assert.Same(studio.PreviewImage, fixture.View.FindStudioControl<Image>("StudioPreviewImage")!.Source);
            Assert.True(studio.HasUnsavedChanges);
            Assert.False(studio.HasPendingInputs);
            Assert.Same(baseline, draft.Baseline);
            Assert.Equal(hash, draft.Baseline!.Snapshot.ContentHash);
            var afterRoot = Assert.Single(studio.PreviewPlan!.Layout.Placements).Root;
            Assert.True(beforeRoot.Children.Count > 1);
            Assert.True(afterRoot.Children.Count > 1);
            Assert.NotEqual(beforeRoot.Children[1].Bounds.X, afterRoot.Children[1].Bounds.X);
            fixture.Capture("studio-v8-classic-edited");
        });

    private sealed class Fixture : IDisposable
    {
        private readonly string _parent =
            Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Parergon.V8StudioPreviewViewTests"));

        private readonly string          _root;
        private readonly ServiceProvider _services;

        public Fixture()
        {
            _root = Path.Combine(_parent, Guid.NewGuid().ToString("N"));
            var localization = new LocalizationService("en-US", preferencePath: null);
            localization.Initialize();
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(localization)
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .AddSingleton(new TemplateLibraryStoreOptions { DirectoryPath = Path.Combine(_root, "library") })
                .BuildServiceProvider();
            Workspace = _services.GetRequiredService<WorkspaceViewModel>();
            Window    = new MainWindow(localization) { DataContext = Workspace };
            View      = Window.FindControl<StudioView>("StudioWorkspaceView")!;
            Workspace.ShowStudioCommand.Execute(null);
            Arrange();
        }

        public WorkspaceViewModel Workspace
        {
            get;
        }

        public MainWindow Window
        {
            get;
        }

        public StudioView View
        {
            get;
        }

        public void Arrange()
        {
            Window.Measure(new Size(1280, 780));
            Window.Arrange(new Rect(0, 0, 1280, 780));
            Window.UpdateLayout();
            var content = (Control)Window.Content!;
            foreach (var child in content.GetVisualDescendants().OfType<Layoutable>())
            {
                child.InvalidateMeasure();
                child.InvalidateArrange();
            }

            content.InvalidateMeasure();
            content.InvalidateArrange();
            content.Measure(new Size(1280, 780));
            content.Arrange(new Rect(0, 0, 1280, 780));
            content.UpdateLayout();
        }

        public void Capture(string name)
        {
            var directory = Environment.GetEnvironmentVariable("PARERGON_V8_PREVIEW_ARTIFACT_DIR");
            if (string.IsNullOrEmpty(directory))
            {
                return;
            }

            Arrange();
            Directory.CreateDirectory(directory);
            using var bitmap = new RenderTargetBitmap(new PixelSize(1280, 780));
            bitmap.Render((Visual)Window.Content!);
            bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
            Workspace.Studio.PreviewBitmap!.Save(Path.Combine(directory, name + "-preview.png"),
                PngBitmapEncoderOptions.Default);
        }

        public void Dispose()
        {
            Window.DataContext = null;
            Window.Close();
            Workspace.Studio.ActiveDraft?.Close();
            _services.Dispose();
            var resolved = Path.GetFullPath(_root);
            if (!resolved.StartsWith(_parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "The Studio preview test directory escaped its temporary boundary.");
            }

            if (Directory.Exists(resolved))
            {
                Directory.Delete(resolved, recursive: true);
            }
        }
    }
}
