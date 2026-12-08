using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Native;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Exporting;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class OutputExportTests
{
    [Fact]
    public void Native_and_managed_export_request_layouts_match()
    {
        var status = NativeExportFileInterop.GetNativeExportFileRequestAbiLayout(out var nativeLayout);

        Assert.Equal(NativeExportFileStatus.Success, status);
        Assert.Equal((uint)Marshal.SizeOf<NativeExportFileRequestRaw>(), nativeLayout.StructSize);
        Assert.Equal(OffsetOf(nameof(NativeExportFileRequestRaw.Orientation)), nativeLayout.OrientationOffset);
        Assert.Equal(OffsetOf(nameof(NativeExportFileRequestRaw.RenderRequestJsonUtf8)),
            nativeLayout.RenderRequestJsonUtf8Offset);
        Assert.Equal(OffsetOf(nameof(NativeExportFileRequestRaw.RenderRequestJsonSize)),
            nativeLayout.RenderRequestJsonSizeOffset);
    }

    [Fact]
    public Task Auto_export_preserves_png_and_never_overwrites() => AvaloniaTestRuntime.RunAsync(async () =>
    {
        using var serviceProvider = new ServiceCollection()
            .AddWatermarkApplication()
            .BuildServiceProvider();
        var exportService = serviceProvider.GetRequiredService<IGalleryTemplateRenderService>();
        var templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "minimal", "template.json");
        var snapshot = serviceProvider.GetRequiredService<TemplateFileRenderService>().LoadSnapshot(templatePath);
        var sourcePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");
        var outputDirectory = Directory.CreateTempSubdirectory("WatermarkOutputTests-");

        try
        {
            GalleryPhotoRenderInput[] inputs = [new("photo", sourcePath, snapshot)];
            var first = await exportService.ExportAsync(inputs, outputDirectory.FullName, OutputFormatMode.Auto,
                NativeRenderContract.DefaultJpegQuality, null, CancellationToken.None);
            var original = File.ReadAllBytes(Path.Combine(outputDirectory.FullName, "nikon_watermarked.png"));
            var second = await exportService.ExportAsync(inputs, outputDirectory.FullName, OutputFormatMode.Auto,
                NativeRenderContract.DefaultJpegQuality, null, CancellationToken.None);
            var jpeg = await exportService.ExportAsync(inputs, outputDirectory.FullName, OutputFormatMode.Jpeg,
                NativeRenderContract.DefaultJpegQuality, null, CancellationToken.None);

            Assert.Equal(1, first.Succeeded);
            Assert.Equal(0, first.Failed);
            Assert.Equal(1, second.Succeeded);
            Assert.Equal(0, second.Failed);
            Assert.Equal(1, jpeg.Succeeded);
            Assert.Equal(0, jpeg.Failed);
            var firstPath  = Path.Combine(outputDirectory.FullName, "nikon_watermarked.png");
            var secondPath = Path.Combine(outputDirectory.FullName, "nikon_watermarked_01.png");
            var jpegPath   = Path.Combine(outputDirectory.FullName, "nikon_watermarked.jpg");
            Assert.True(File.Exists(firstPath));
            Assert.True(File.Exists(secondPath));
            Assert.True(File.Exists(jpegPath));
            Assert.Equal(original, File.ReadAllBytes(firstPath));
            Assert.Equal(
                new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 },
                File.ReadAllBytes(firstPath)[..8]);
            Assert.Equal(
                new byte[] { 0xff, 0xd8, 0xff },
                File.ReadAllBytes(jpegPath)[..3]);
        }
        finally
        {
            outputDirectory.Delete(recursive: true);
        }
    });

    [Fact]
    public void Output_editor_shows_jpeg_quality_only_when_the_batch_can_emit_jpeg()
    {
        var editor = new OutputEditorViewModel(
            new Parergon.App.Services.Localization.LocalizationService("en-US", preferencePath: null));
        editor.DestinationFolder = AppContext.BaseDirectory;

        editor.UpdateSelection(2, 0, 2);
        Assert.False(editor.IsJpegQualityVisible);

        editor.UpdateSelection(3, 1, 2);
        Assert.True(editor.IsJpegQualityVisible);
        Assert.Equal("Auto · 1 JPEG / 2 PNG", editor.HeaderSummary);

        editor.FormatOptions.Single(option => option.Value == OutputFormatMode.Png)
            .SelectCommand.Execute(null);
        Assert.False(editor.IsJpegQualityVisible);
    }

    [Fact]
    public void Output_reset_restores_folder_format_and_quality_defaults()
    {
        var systemDefault = Path.Combine(AppContext.BaseDirectory, "default-pictures", "Parergon");
        var editor = new OutputEditorViewModel(
            new LocalizationService("en-US", preferencePath: null),
            configurationService: null,
            systemDefaultFolder: systemDefault);
        editor.DestinationFolder = AppContext.BaseDirectory;
        editor.FormatOptions.Single(option => option.Value == OutputFormatMode.Jpeg)
            .SelectCommand.Execute(null);
        editor.JpegQuality  = 70;
        editor.OutputSuffix = "_custom";
        editor.AppendSuffix = false;

        Assert.True(editor.CanReset);
        editor.ResetCommand.Execute(null);

        Assert.Equal(Path.GetFullPath(systemDefault), editor.DestinationFolder);
        Assert.Equal(OutputFormatMode.Auto, editor.FormatMode);
        Assert.Equal(95, editor.JpegQuality);
        Assert.True(editor.AppendSuffix);
        Assert.Equal(OutputPathPlanner.DefaultFileNameSuffix, editor.OutputSuffix);
        Assert.False(editor.CanReset);
    }

    [Fact]
    public void Default_output_folder_resolves_pictures_parergon_and_falls_back_to_user_profile()
    {
        var picturesRoot = Path.Combine(AppContext.BaseDirectory, "sample-pictures");
        Assert.Equal(
            Path.GetFullPath(Path.Combine(picturesRoot, "Parergon")),
            DefaultOutputFolderProvider.ResolveDefaultFolder(picturesDirectory: picturesRoot));

        var userProfile = Path.Combine(AppContext.BaseDirectory, "sample-user");
        Assert.Equal(
            Path.GetFullPath(Path.Combine(userProfile, "Pictures", "Parergon")),
            DefaultOutputFolderProvider.ResolveDefaultFolder(picturesDirectory: string.Empty,
                userProfileDirectory: userProfile));

        Assert.Equal(
            string.Empty,
            DefaultOutputFolderProvider.ResolveDefaultFolder(picturesDirectory: string.Empty,
                userProfileDirectory: string.Empty));
    }

    [Fact]
    public Task Export_creates_missing_folder_and_supports_custom_or_empty_suffix_safely() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var serviceProvider = new ServiceCollection()
                .AddWatermarkApplication()
                .BuildServiceProvider();
            var exportService = serviceProvider.GetRequiredService<IGalleryTemplateRenderService>();
            var templatePath = Path.Combine(AppContext.BaseDirectory, "templates", "minimal", "template.json");
            var snapshot = serviceProvider.GetRequiredService<TemplateFileRenderService>().LoadSnapshot(templatePath);
            var sourcePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");
            var root = Directory.CreateTempSubdirectory("ParergonExportNamingTests-");
            var nonExistentFolder = Path.Combine(root.FullName, "Parergon");

            try
            {
                GalleryPhotoRenderInput[] inputs = [new("photo", sourcePath, snapshot)];
                var noSuffixFirst = await exportService.ExportAsync(inputs, nonExistentFolder, OutputFormatMode.Auto,
                    NativeRenderContract.DefaultJpegQuality, string.Empty, null, CancellationToken.None);
                var noSuffixSecond = await exportService.ExportAsync(inputs, nonExistentFolder, OutputFormatMode.Auto,
                    NativeRenderContract.DefaultJpegQuality, string.Empty, null, CancellationToken.None);
                var customSuffix = await exportService.ExportAsync(inputs, nonExistentFolder, OutputFormatMode.Auto,
                    NativeRenderContract.DefaultJpegQuality, "_parergon", null, CancellationToken.None);

                Assert.Equal(0, noSuffixFirst.Failed);
                Assert.Equal(0, noSuffixSecond.Failed);
                Assert.Equal(0, customSuffix.Failed);
                Assert.True(File.Exists(Path.Combine(nonExistentFolder, "nikon.png")));
                Assert.True(File.Exists(Path.Combine(nonExistentFolder, "nikon_01.png")));
                Assert.True(File.Exists(Path.Combine(nonExistentFolder, "nikon_parergon.png")));
            }
            finally
            {
                root.Delete(recursive: true);
            }
        });

    [Fact]
    public void Output_editor_validates_suffix_and_persists_defaults_via_configuration()
    {
        var tempRoot = Directory.CreateTempSubdirectory("OutputEditorDefaults-");
        try
        {
            var settingsPath  = Path.Combine(tempRoot.FullName, "settings.json");
            var systemDefault = Path.Combine(tempRoot.FullName, "Pictures", "Parergon");
            var customFolder  = Path.Combine(tempRoot.FullName, "CustomExport");
            var config        = new ApplicationConfigurationService(null, settingsPath);
            var localization  = new LocalizationService("en-US", preferencePath: null);
            var editor        = new OutputEditorViewModel(localization, config, systemDefault);

            Assert.Equal(Path.GetFullPath(systemDefault), editor.DestinationFolder);
            Assert.True(editor.IsConfigured);
            Assert.False(editor.CanSaveAsDefault);

            editor.OutputSuffix = "bad/suffix";
            Assert.True(editor.HasSuffixError);
            Assert.False(editor.CanSaveAsDefault);

            editor.OutputSuffix = "_frame";
            Assert.False(editor.HasSuffixError);
            Assert.Equal("IMG_0001_frame.jpg", editor.FileNameExample);
            editor.DestinationFolder = customFolder;
            editor.FormatOptions.Single(option => option.Value == OutputFormatMode.Jpeg).SelectCommand.Execute(null);
            editor.JpegQuality      = 85;
            editor.SkipExportDialog = true;
            Assert.True(editor.CanSaveAsDefault);

            editor.SaveAsDefaultCommand.Execute(null);
            Assert.False(editor.CanSaveAsDefault);

            var reloaded = new OutputEditorViewModel(localization,
                new ApplicationConfigurationService(null, settingsPath), systemDefault);
            Assert.Equal(Path.GetFullPath(customFolder), reloaded.DestinationFolder);
            Assert.Equal(OutputFormatMode.Jpeg, reloaded.FormatMode);
            Assert.Equal(85, reloaded.JpegQuality);
            Assert.Equal("_frame", reloaded.OutputSuffix);
            Assert.True(reloaded.SkipExportDialog);

            reloaded.AppendSuffix = false;
            Assert.Equal("IMG_0001.jpg", reloaded.FileNameExample);
        }
        finally
        {
            tempRoot.Delete(recursive: true);
        }
    }

    private static uint OffsetOf(string fieldName)
    {
        return checked((uint)Marshal.OffsetOf<NativeExportFileRequestRaw>(fieldName).ToInt64());
    }
}
