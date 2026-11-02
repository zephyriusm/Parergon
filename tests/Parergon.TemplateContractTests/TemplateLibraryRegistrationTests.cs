using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateLibraryRegistrationTests : IDisposable {
    private readonly string _temporaryParent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Parergon.RetiredStoreTests"));
    private readonly string _root;

    public TemplateLibraryRegistrationTests() => _root = Path.Combine(_temporaryParent, Guid.NewGuid().ToString("N"));

    [Fact]
    public void Application_registration_only_provides_the_new_template_store() {
        var services = new ServiceCollection().AddWatermarkApplication();
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(UserTemplateStoreOptions));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IUserTemplateRepository));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(UserTemplateService));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(ITemplateLibraryRepository));
        // Preset thumbnails still use the detached, in-memory snapshot codec.
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(UserTemplateSerializer));
    }

    [Fact]
    public Task Gallery_and_studio_ignore_retired_directories_and_only_save_to_the_new_library() => AvaloniaTestRuntime.RunAsync(async () => {
        var paths = new ApplicationDataPaths(_root);
        var retired = Path.Combine(paths.RootDirectory, "user-templates");
        var retiredLegacy = Path.Combine(paths.LegacyRootDirectory, "user-templates");
        Directory.CreateDirectory(retired);
        Directory.CreateDirectory(retiredLegacy);
        var oldFile = Path.Combine(retired, "11111111111111111111111111111111.json");
        var legacyFile = Path.Combine(retiredLegacy, "22222222222222222222222222222222.json");
        byte[] original = [0xff, 0xfe, 0x7b, 0x00];
        await File.WriteAllBytesAsync(oldFile, original, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(legacyFile, "{ obsolete locked data", TestContext.Current.CancellationToken);
        using var locked = new FileStream(legacyFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .AddSingleton(new TemplateExitPreferences(preferencePath: null))
            .AddSingleton(new TemplateLibraryStoreOptions { DirectoryPath = paths.TemplateLibraryDirectory })
            .BuildServiceProvider();
        var workspace = services.GetRequiredService<WorkspaceViewModel>();
        Assert.Null(services.GetService<IUserTemplateRepository>());
        Assert.Null(services.GetService<UserTemplateService>());
        await workspace.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
        await workspace.Studio.InitializeAsync(TestContext.Current.CancellationToken);
        Assert.NotEmpty(workspace.Gallery.LibraryEntries);
        Assert.All(workspace.Gallery.LibraryEntries, entry => Assert.Equal(
            Parergon.App.Models.Templates.Documents.TemplateSourceKind.BuiltIn, entry.Document.Source));
        Assert.False(workspace.Gallery.HasError);
        Assert.All(workspace.Studio.LibraryEntries, entry => Assert.Equal(
            Parergon.App.Models.Templates.Documents.TemplateSourceKind.BuiltIn, entry.Document.Source));
        Assert.False(workspace.Studio.HasError);
        Assert.False(Directory.Exists(paths.TemplateLibraryDirectory));

        workspace.Studio.NewCommand.Execute(null);
        workspace.Studio.MetadataName = "Only the new library";
        await workspace.Studio.SaveCommand.ExecuteAsync(null);
        Assert.False(workspace.Studio.HasError, workspace.Studio.ErrorMessage);
        var saved = Assert.Single(workspace.Studio.LibraryEntries, entry => entry.Document.Source
            == Parergon.App.Models.Templates.Documents.TemplateSourceKind.User).Document;
        Assert.Equal(2, saved.SchemaVersion);
        Assert.True(File.Exists(Path.Combine(paths.TemplateLibraryDirectory, saved.TemplateId + ".json")));
        Assert.Equal(original, await File.ReadAllBytesAsync(oldFile, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(retired));
        Assert.Single(Directory.GetFiles(retiredLegacy));
        Assert.False(File.Exists(Path.Combine(paths.RootDirectory, ".legacy-templates-migrated-v1")));
    });

    public void Dispose() {
        var resolved = Path.GetFullPath(_root);
        if (resolved.StartsWith(_temporaryParent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            && Directory.Exists(resolved)) Directory.Delete(resolved, recursive: true);
    }
}
