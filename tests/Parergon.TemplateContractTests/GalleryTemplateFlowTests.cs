using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services;
using Parergon.App.Services.Exporting;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryTemplateFlowTests {
    [Fact]
    public Task Photo_switch_restores_only_that_photos_committed_edits_and_content_draft() {
        return AvaloniaTestRuntime.RunAsync(() => {
            using var services = CreateServices();
            using var host = services.GetRequiredService<MainViewModel>();
            var loaded = LoadClassic(services);
            var first = AddPhoto(host, "one");
            var second = AddPhoto(host, "two");
            host.SelectedImage = first;
            host.SetActiveTemplate(loaded.Template, loaded.Capabilities);
            var firstInstance = first.WatermarkInstance!;
            ChangeBackground(host, BackgroundMode.Black);
            var lens = LensSlot(host);
            lens.ClearAllCommand.Execute(null);
            Assert.True(host.ContentEditor.IsDirty);
            Assert.Equal(1, firstInstance.EditRevision);

            host.SelectedImage = second;
            Assert.Null(host.ActiveWatermarkInstance);
            Assert.Null(host.ActiveTemplateId);
            host.SetActiveTemplate(loaded.Template, loaded.Capabilities);
            Assert.NotEqual(firstInstance.InstanceId, second.WatermarkInstance!.InstanceId);
            Assert.Equal(0, second.WatermarkInstance.EditRevision);
            Assert.Null(second.WatermarkInstance.Overrides.BackgroundModeOverride);
            Assert.False(host.ContentEditor.IsDirty);
            Assert.NotEmpty(LensSlot(host).Tokens);
            Assert.False(host.HasUnsavedTemplateChanges);
            Assert.False(host.IsTemplateEntryDirty(loaded.Template.Id));

            host.SelectedImage = first;
            Assert.Same(firstInstance, host.ActiveWatermarkInstance);
            Assert.Equal(BackgroundMode.Black, firstInstance.Overrides.BackgroundModeOverride);
            Assert.True(host.ContentEditor.IsDirty);
            Assert.Empty(LensSlot(host).Tokens);
            Assert.Equal(1, firstInstance.EditRevision);
            Assert.NotEmpty(loaded.Template.InfoBars);
        });
    }

    [Fact]
    public Task Reapply_replaces_the_instance_and_invalid_apply_keeps_it_and_its_draft() {
        return AvaloniaTestRuntime.RunAsync(() => {
            using var services = CreateServices();
            using var host = services.GetRequiredService<MainViewModel>();
            var loaded = LoadClassic(services);
            var photo = AddPhoto(host, "photo");
            host.SelectedImage = photo;
            host.SetActiveTemplate(loaded.Template, loaded.Capabilities);
            var initial = photo.WatermarkInstance!;
            ChangeBackground(host, BackgroundMode.Black);
            host.SetActiveTemplate(loaded.Template, loaded.Capabilities);
            var reapplied = photo.WatermarkInstance!;
            Assert.NotEqual(initial.InstanceId, reapplied.InstanceId);
            Assert.Null(reapplied.Overrides.BackgroundModeOverride);
            Assert.Equal(0, reapplied.EditRevision);
            LensSlot(host).ClearAllCommand.Execute(null);

            Assert.Throws<ArgumentException>(() => host.SetActiveTemplateEntry(
                "broken", loaded.Template.Id, "Broken", loaded.Template, loaded.Capabilities,
                new RuntimeTemplateOverrides {
                    InfoBarPosition = new InfoBarPositionRuntimeOverride {
                        InfoBarId = "missing", Side = CanvasSide.Top,
                    },
                }));
            Assert.Same(reapplied, photo.WatermarkInstance);
            Assert.Same(reapplied, host.ActiveWatermarkInstance);
            Assert.True(host.ContentEditor.IsDirty);
            Assert.Empty(LensSlot(host).Tokens);
        });
    }

    [Fact]
    public Task Gallery_reset_restores_the_captured_user_baseline_and_never_targets_the_library() {
        return AvaloniaTestRuntime.RunAsync(async () => {
            using var services = CreateServices();
            using var host = services.GetRequiredService<MainViewModel>();
            var loaded = LoadClassic(services);
            var photo = AddPhoto(host, "photo");
            host.SelectedImage = photo;
            host.SetActiveTemplateEntry("user-entry", loaded.Template.Id, "Published", loaded.Template,
                loaded.Capabilities, new RuntimeTemplateOverrides { BackgroundModeOverride = BackgroundMode.Black });
            var instance = photo.WatermarkInstance!;
            Assert.False(host.CanResetWatermark);
            ChangeBackground(host, BackgroundMode.White);
            Assert.True(host.CanResetWatermark);
            host.ResetWatermarkCommand.Execute(null);
            Assert.Equal(BackgroundMode.Black, instance.Overrides.BackgroundModeOverride);
            Assert.False(host.CanResetWatermark);
            Assert.False(host.TemplateBrowser.SaveAsCommand.CanExecute(null));
            Assert.False(host.TemplateBrowser.SaveCommand.CanExecute(null));
            await Assert.ThrowsAsync<InvalidOperationException>(() => host.SaveActiveTemplateAsAsync("Copy", TestContext.Current.CancellationToken));
            await Assert.ThrowsAsync<InvalidOperationException>(() => host.SaveActiveTemplateAsync(TestContext.Current.CancellationToken));
            Assert.Same(instance, photo.WatermarkInstance);
        });
    }

    [Fact]
    public Task Export_captures_each_selected_photos_template_even_when_an_unapplied_photo_is_active() {
        return AvaloniaTestRuntime.RunAsync(async () => {
            var exporter = new CapturingExporter();
            using var services = CreateServices(exporter);
            using var host = services.GetRequiredService<MainViewModel>();
            var loaded = LoadClassic(services);
            var first = AddPhoto(host, "one");
            var second = AddPhoto(host, "two");
            host.SelectedImage = first;
            host.SetActiveTemplate(loaded.Template, loaded.Capabilities);
            ChangeBackground(host, BackgroundMode.Black);
            host.SelectedImage = second;
            host.SetActiveTemplate(loaded.Template, loaded.Capabilities);
            host.ToggleSelectAllImagesCommand.Execute(null);
            host.OutputEditor.DestinationFolder = AppContext.BaseDirectory;
            Assert.True(host.ExportSelectedCommand.CanExecute(null));

            host.SelectedImage = AddPhoto(host, "unapplied");
            Assert.Null(host.ActiveWatermarkInstance);
            Assert.True(host.ExportSelectedCommand.CanExecute(null));
            await host.ExportSelectedCommand.ExecuteAsync(null);
            Assert.NotNull(exporter.Job?.PhotoTemplates);
            Assert.Equal(BackgroundMode.Black, exporter.Job!.PhotoTemplates![first.SourcePath].Background.Mode);
            Assert.Equal(BackgroundMode.White, exporter.Job.PhotoTemplates[second.SourcePath].Background.Mode);
            Assert.Equal(2, exporter.Job.SourcePaths.Count);
        });
    }

    [Fact]
    public Task Published_content_is_the_main_editors_local_reset_baseline() {
        return AvaloniaTestRuntime.RunAsync(() => {
            using var services = CreateServices();
            using var host = services.GetRequiredService<MainViewModel>();
            var loaded = LoadClassic(services);
            host.SelectedImage = AddPhoto(host, "photo");
            host.SetActiveTemplateEntry("published", loaded.Template.Id, "Published", loaded.Template,
                loaded.Capabilities, new RuntimeTemplateOverrides {
                    InfoBars = [new InfoBarRuntimeOverride {
                        InfoBarId = "bottom-info",
                        Items = [new InfoBarItemRuntimeOverride {
                            ItemId = "lens-model", ContentMode = ContentMode.Custom,
                            ContentOverride = new TextContent {
                                Segments = [new LiteralText { Priority = 1000, Value = "Published signature" }],
                            },
                        }],
                    }],
                });
            Assert.False(host.ContentEditor.CanReset);
            var slot = LensSlot(host);
            Assert.False(slot.CanReset);
            slot.SimpleCustomText = "Photo adjustment";
            host.ContentEditor.ApplyCommand.Execute(null);
            host.ContentEditor.ResetCommand.Execute(null);
            Assert.Equal("Published signature", LensSlot(host).SimpleCustomText);
            Assert.False(host.ContentEditor.CanReset);
        });
    }

    [Fact]
    public Task Gallery_rejects_undeclared_instance_fields_without_changing_the_photo() {
        return AvaloniaTestRuntime.RunAsync(() => {
            using var services = CreateServices();
            using var host = services.GetRequiredService<MainViewModel>();
            var loaded = LoadClassic(services);
            var photo = AddPhoto(host, "photo");
            host.SelectedImage = photo;
            host.SetActiveTemplate(loaded.Template, loaded.Capabilities);
            var result = host.ApplyPropertyEdit(new PropertyEditCommand(new PhotoCornersKey(), new PhotoCornersValue(true, 10m)));
            Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
            Assert.Equal(0, photo.WatermarkInstance!.EditRevision);
            Assert.Null(photo.WatermarkInstance.Overrides.PhotoCorners);
            Assert.False(host.PhotoCornersEditor.IsVisible);
        });
    }

    [Fact]
    public Task Choosing_a_candidate_without_photos_does_not_create_a_gallery_instance() {
        return AvaloniaTestRuntime.RunAsync(() => {
            using var services = CreateServices();
            using var host = services.GetRequiredService<MainViewModel>();
            var loaded = LoadClassic(services);
            host.SetActiveTemplate(loaded.Template, loaded.Capabilities);
            Assert.Null(host.ActiveWatermarkInstance);
            var photo = AddPhoto(host, "photo");
            host.SelectedImage = photo;
            Assert.Null(photo.WatermarkInstance);
            Assert.Null(host.ActiveWatermarkInstance);
        });
    }

    private static ServiceProvider CreateServices(IImageExportService? exporter = null) {
        var services = new ServiceCollection().AddWatermarkApplication();
        if (exporter is not null) {
            services.AddSingleton(exporter);
        }
        return services.BuildServiceProvider();
    }

    private sealed class CapturingExporter : IImageExportService {
        public ExportJob? Job { get; private set; }

        public Task<ExportResult> ExportAsync(ExportJob job, IProgress<ExportProgress>? progress, CancellationToken cancellationToken) {
            Job = job;
            return Task.FromResult(new ExportResult(job.SourcePaths.Count, job.SourcePaths.Count, 0, false, []));
        }
    }

    private static TemplateLoadResult LoadClassic(IServiceProvider services) => services.GetRequiredService<TemplateLoader>()
        .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));

    private static ImageItemViewModel AddPhoto(MainViewModel host, string name) {
        var path = Path.Combine(AppContext.BaseDirectory, name + ".jpg");
        var size = new RasterImageSize(100, 100);
        var photo = new ImageItemViewModel(new ImageProbe(path, new ImageFileVersion(1, 1), path,
            ImageFileFormat.Jpeg, size, size, 1), 100);
        host.Images.Add(photo);
        return photo;
    }

    private static ContentSlotEditorViewModel LensSlot(MainViewModel host) => host.ContentEditor.InfoBars
        .SelectMany(bar => bar.Slots).Single(slot => slot.Target.ItemId == "lens-model");

    private static void ChangeBackground(MainViewModel host, BackgroundMode mode) {
        var result = host.ApplyPropertyEdit(new PropertyEditCommand(new BackgroundModeKey(), new BackgroundModeValue(mode)));
        Assert.Equal(PropertyEditStatus.Committed, result.Status);
    }
}
