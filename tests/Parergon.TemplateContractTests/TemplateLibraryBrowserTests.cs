using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Shared;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Gallery;
using Parergon.App.Views.Shell;
using Parergon.App.Views.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class TemplateLibraryBrowserTests
{
    [Fact]
    public Task Actual_views_bind_filters_cards_management_and_language_at_1280_by_780() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService("en-US", preferencePath: null);
            localization.Initialize();
            var serializer = new TemplateDocumentSerializer();
            var bundled = new BundledTemplateLibraryRepository(new TemplateLibraryRepository(serializer,
                    new TemplateLibraryStoreOptions
                    {
                        DirectoryPath = Path.Combine(Path.GetTempPath(),
                            "Parergon-browser-nonexistent-" + Guid.NewGuid().ToString("N"))
                    }),
                serializer,
                new BundledTemplateLibraryOptions
                {
                    DirectoryPath = Path.Combine(AppContext.BaseDirectory, "templates")
                });
            var documents = (await bundled.LoadAllAsync(TestContext.Current.CancellationToken))
                .Where(result => result.IsSuccess).Select(result => result.Document!).ToArray();
            var classic = documents.Single(document => document.TemplateId == "builtin.classic-camera");
            var userId  = Guid.NewGuid().ToString("N");
            var user = classic with
            {
                TemplateId = userId,
                Name = "User camera",
                Source = TemplateSourceKind.User,
                CurrentRevision = classic.CurrentRevision with { TemplateId = userId }
            };
            var repository = new ViewLibrary([.. documents, user]);
            using var services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(localization).AddSingleton<ITemplateLibraryRepository>(repository)
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();
            var workspace = services.GetRequiredService<WorkspaceViewModel>();
            var window    = new MainWindow(localization) { DataContext = workspace, ShowInTaskbar = false };
            try
            {
                window.Show();
                await workspace.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
                var browser = workspace.Gallery.LibraryBrowser;
                browser.SelectedCategory      = browser.CategoryOptions.Single(option => option.Key == "frame");
                browser.SelectedFrameCategory = browser.FrameCategoryOptions.Single(option => option.Key == "vertical");
                var galleryLibrary = workspace.Gallery.GalleryLibrary;
                Arrange();
                var galleryView = window.GetVisualDescendants().OfType<GalleryStyleStripView>().Single();
                var list        = galleryView.FindControl<ItemsControl>("GalleryStyleStripCards")!;
                Assert.Same(galleryLibrary.Cards, list.ItemsSource);
                var galleryCards = galleryLibrary.Cards.ToArray();
                Assert.Equal(browser.VisibleEntries.Count, galleryCards.Length);
                Assert.All(galleryCards, card => Assert.Equal(TemplateCategory.Vertical, card.Entry.Category));
                Assert.Same(workspace.Gallery.SelectedTemplate,
                    Assert.Single(galleryCards, card => card.IsSelected).Entry);
                Assert.NotEmpty(browser.VisibleEntries);
                Assert.NotNull(browser.VisibleEntries[0].Thumbnail);
                Capture("gallery-frame-vertical");
                localization.SetCulture("zh-CN");
                Assert.Equal("全部", browser.CategoryOptions[0].Label);
                Assert.Equal("内置", browser.VisibleEntries[0].SourceLabel);
                Assert.Equal("vertical", browser.SelectedFrameCategory.Key);
                Assert.Contains(browser.SelectedSource, browser.SourceOptions);
                Assert.Same(workspace.Gallery.SelectedTemplate, galleryLibrary.SelectedEntry);
                Capture("gallery-frame-vertical-zh");
                localization.SetCulture("en-US");
                browser.SelectedCategory = browser.CategoryOptions.Single(option => option.Key == "overlay");
                Assert.Single(browser.VisibleEntries);
                Capture("gallery-overlay");

                workspace.ShowStudioCommand.Execute(null);
                await workspace.Studio.InitializeAsync(TestContext.Current.CancellationToken);
                Arrange();
                // The Studio start page groups the library into the user's templates and the built-in ones.
                var userEntry = workspace.Studio.LibraryEntries.First(entry => entry.IsUserTemplate);
                Assert.Contains(workspace.Studio.MyTemplates, card => ReferenceEquals(card.Entry, userEntry));
                Assert.All(workspace.Studio.BuiltInTemplates, card => Assert.False(card.IsUserTemplate));
                Assert.False(
                    workspace.Studio.DeleteTemplateCommand.CanExecute(workspace.Studio.BuiltInTemplates[0].Entry));
                workspace.Studio.DeleteTemplateCommand.Execute(userEntry);
                Assert.True(workspace.Studio.IsLibraryDialogOpen);
                Capture("studio-user-delete-confirmation");
                workspace.Studio.CancelDialogCommand.Execute(null);
                await workspace.Studio.OpenTemplateCommand.ExecuteAsync(userEntry);
                Assert.False(workspace.Studio.HasError, workspace.Studio.ErrorMessage);
                Arrange();
                Assert.False(workspace.Studio.IsLibraryExpanded);
                var studioView = window.FindControl<StudioView>("StudioWorkspaceView")!;
                Assert.True(studioView.FindStudioControl<TreeView>("StudioStructureTree")!.Bounds.Height > 0);
                Capture("studio-library-design-opened");
            }
            finally
            {
                window.DataContext = null;
                window.Close();
                workspace.Studio.ActiveDraft?.Close();
            }

            void Arrange()
            {
                window.Measure(new Size(1280, 780));
                window.Arrange(new Rect(0, 0, 1280, 780));
                window.UpdateLayout();
                var content = (Control)window.Content!;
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

            void Capture(string name)
            {
                var directory = Environment.GetEnvironmentVariable("PARERGON_STUDIO_REVIEW_DIRECTORY");
                if (string.IsNullOrWhiteSpace(directory))
                {
                    return;
                }

                Arrange();
                Directory.CreateDirectory(directory);
                using var bitmap = new RenderTargetBitmap(new PixelSize(1280, 780));
                bitmap.Render((Visual)window.Content!);
                bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
            }
        });

    [Fact]
    public void Frame_parent_and_direction_children_follow_structure_in_both_sources()
    {
        var       entries = Entries();
        using var browser = new TemplateLibraryBrowserViewModel(entries, LocalizationService.English);
        Assert.Equal(5, browser.VisibleEntries.Count);
        Assert.Equal("horizontal", browser.VisibleEntries[0].TemplateId);
        browser.SelectedCategory = browser.CategoryOptions.Single(option => option.Key == "frame");
        Assert.True(browser.ShowFrameCategories);
        Assert.Equal(3, browser.VisibleEntries.Count);
        browser.SelectedFrameCategory = browser.FrameCategoryOptions.Single(option => option.Key == "vertical");
        Assert.Equal("vertical", Assert.Single(browser.VisibleEntries).TemplateId);
        browser.SelectedSource = browser.SourceOptions.Single(option => option.Key == "builtin");
        Assert.Empty(browser.VisibleEntries);
        Assert.Null(browser.SelectedEntry);
        Assert.True(browser.IsEmpty);
        browser.SelectedCategory = browser.CategoryOptions.Single(option => option.Key == "overlay");
        Assert.False(browser.ShowFrameCategories);
        Assert.Equal("overlay", Assert.Single(browser.VisibleEntries).TemplateId);
    }

    [Fact]
    public void Search_matches_name_description_and_tags_and_collection_updates_preserve_filter()
    {
        var       entries = Entries();
        using var browser = new TemplateLibraryBrowserViewModel(entries, LocalizationService.English);
        browser.SearchText = "TRAVEL Camera";
        Assert.Equal("vertical", Assert.Single(browser.VisibleEntries).TemplateId);
        Assert.Equal("vertical", browser.SelectedEntry!.TemplateId);
        var original = entries.Single(entry => entry.TemplateId == "vertical");
        entries.Remove(original);
        Assert.True(browser.IsEmpty);
        entries.Add(
            new StudioLibraryEntryViewModel(original.Document with { Name = "Another camera", EntryVersion = 8 }));
        Assert.Equal("Another camera", Assert.Single(browser.VisibleEntries).Name);
        Assert.Contains("1", browser.CountLabel);
        browser.SearchText = "unmatched";
        Assert.Null(browser.SelectedEntry);
    }

    [Fact]
    public async Task Studio_renames_and_deletes_only_after_confirmation_without_modifying_open_draft()
    {
        var       document   = StudioTestFixtures.Document();
        var       repository = new MemoryLibrary(document);
        using var studio     = StudioMinimumLoopTests.CreateWorkspace(repository);
        await studio.InitializeAsync(TestContext.Current.CancellationToken);
        await studio.OpenSelectedCommand.ExecuteAsync(null);
        var draft  = studio.ActiveDraft!;
        var target = draft.SaveTarget;
        studio.RenameLibraryEntryCommand.Execute(null);
        Assert.True(studio.IsLibraryDialogOpen);
        studio.LibraryEntryName = "Renamed camera";
        Assert.Equal(0, repository.Writes);
        await studio.ConfirmLibraryOperationCommand.ExecuteAsync(null);
        Assert.Equal("Renamed camera", Assert.Single(studio.LibraryEntries).Name);
        Assert.Equal(document.EntryVersion, repository.ExpectedVersion);
        Assert.Same(draft, studio.ActiveDraft);
        Assert.Equal(document.Name, draft.Metadata.Name);
        Assert.Equal(target, draft.SaveTarget);
        Assert.True(studio.HasNotification);
        studio.DeleteLibraryEntryCommand.Execute(null);
        studio.CancelDialogCommand.Execute(null);
        Assert.Single(studio.LibraryEntries);
        Assert.Equal(1, repository.Writes);
        studio.DeleteLibraryEntryCommand.Execute(null);
        Assert.True(studio.IsLibraryDialogOpen);
        await studio.ConfirmLibraryOperationCommand.ExecuteAsync(null);
        Assert.Empty(studio.LibraryEntries);
        Assert.Null(studio.SelectedLibraryEntry);
        Assert.False(studio.IsModalOpen);
        Assert.Same(draft, studio.ActiveDraft);
        Assert.False(draft.IsClosed);
    }

    [Fact]
    public async Task Built_ins_are_read_only_and_stale_entry_operations_keep_the_library()
    {
        using var builtInStudio =
            StudioMinimumLoopTests.CreateWorkspace(new MemoryLibrary(StudioTestFixtures.Document(true)));
        await builtInStudio.InitializeAsync(TestContext.Current.CancellationToken);
        Assert.False(builtInStudio.RenameLibraryEntryCommand.CanExecute(null));
        Assert.False(builtInStudio.DeleteLibraryEntryCommand.CanExecute(null));

        var       document   = StudioTestFixtures.Document();
        var       repository = new MemoryLibrary(document) { Conflict = true };
        using var studio     = StudioMinimumLoopTests.CreateWorkspace(repository);
        await studio.InitializeAsync(TestContext.Current.CancellationToken);
        studio.DeleteLibraryEntryCommand.Execute(null);
        await studio.ConfirmLibraryOperationCommand.ExecuteAsync(null);
        Assert.Equal(document, Assert.Single(studio.LibraryEntries).Document);
        Assert.True(studio.HasError);
        Assert.False(studio.IsModalOpen);
    }

    private static ObservableCollection<StudioLibraryEntryViewModel> Entries() =>
    [
        Entry("vertical", TemplateCategory.Vertical, false, "Travel camera", "travel"),
        Entry("horizontal", TemplateCategory.Horizontal, true, "Camera"),
        Entry("frame", TemplateCategory.Frame, false, "Plain frame"),
        Entry("overlay", TemplateCategory.Overlay, true, "Overlay"),
        Entry("composite", TemplateCategory.Composite, false, "Composite"),
    ];

    private static StudioLibraryEntryViewModel Entry(string id, TemplateCategory category, bool builtIn, string name,
        string tag = "")
    {
        var document   = StudioTestFixtures.Document(builtIn);
        var definition = document.CurrentRevision.Snapshot.Definition;
        definition = StudioTestFixtures.OnSide(definition, category switch
        {
            TemplateCategory.Horizontal or TemplateCategory.Composite => FrameSide.Bottom,
            TemplateCategory.Vertical => FrameSide.Left,
            _ => null,
        });
        if (category is TemplateCategory.Overlay or TemplateCategory.Composite)
        {
            definition = definition with { Overlays = [StudioTestFixtures.Overlay()] };
        }

        return new StudioLibraryEntryViewModel(document with
        {
            TemplateId = id,
            Name = name,
            Description = "Camera layout",
            Tags = tag.Length == 0 ? [] : [tag],
            CurrentRevision = document.CurrentRevision with
            {
                Snapshot = document.CurrentRevision.Snapshot with { Definition = definition }
            },
        });
    }

    private sealed class MemoryLibrary(TemplateLibraryDocument document) : ITemplateLibraryRepository
    {
        private TemplateLibraryDocument? _document = document;

        public int Writes
        {
            get;
            private set;
        }

        public long ExpectedVersion
        {
            get;
            private set;
        }

        public bool Conflict
        {
            get;
            init;
        }

        public Task<IReadOnlyList<TemplateLibraryLoadResult>> LoadAllAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TemplateLibraryLoadResult>>(_document is null
                ? []
                : [new("memory", _document, null)]);

        public Task<TemplateLibraryDocument>
            LoadAsync(string templateId, CancellationToken cancellationToken = default) => Task.FromResult(_document!);

        public Task<TemplateLibraryDocument> CreateAsync(TemplateEntryMetadata metadata, TemplateSnapshot snapshot,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<TemplateLibraryDocument> SaveAsync(string templateId, long expectedEntryVersion,
            TemplateEntryMetadata metadata, TemplateSnapshot snapshot, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<TemplateLibraryDocument> RenameAsync(string templateId, long expectedEntryVersion, string name,
            CancellationToken cancellationToken = default)
        {
            Check(templateId, expectedEntryVersion);
            return Task.FromResult(_document = _document! with
            {
                Name = name, EntryVersion = expectedEntryVersion + 1
            });
        }

        public Task DeleteAsync(string templateId, long expectedEntryVersion,
            CancellationToken cancellationToken = default)
        {
            Check(templateId, expectedEntryVersion);
            _document = null;
            return Task.CompletedTask;
        }

        private void Check(string templateId, long expectedEntryVersion)
        {
            if (Conflict)
            {
                throw new TemplateLibraryConflictException(templateId, expectedEntryVersion, _document);
            }

            ExpectedVersion = expectedEntryVersion;
            Writes++;
        }
    }

    private sealed class ViewLibrary(TemplateLibraryDocument[] documents) : ITemplateLibraryRepository
    {
        public Task<IReadOnlyList<TemplateLibraryLoadResult>> LoadAllAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TemplateLibraryLoadResult>>(documents
                .Select(document => new TemplateLibraryLoadResult("memory", document, null)).ToArray());

        public Task<TemplateLibraryDocument>
            LoadAsync(string templateId, CancellationToken cancellationToken = default) =>
            Task.FromResult(documents.Single(document => document.TemplateId == templateId));

        public Task<TemplateLibraryDocument> CreateAsync(TemplateEntryMetadata metadata, TemplateSnapshot snapshot,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<TemplateLibraryDocument> SaveAsync(string templateId, long expectedEntryVersion,
            TemplateEntryMetadata metadata, TemplateSnapshot snapshot, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<TemplateLibraryDocument> RenameAsync(string templateId, long expectedEntryVersion, string name,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task DeleteAsync(string templateId, long expectedEntryVersion,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
