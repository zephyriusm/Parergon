using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryTemplateLibraryTests {
    [Fact]
    public Task An_unselected_cards_open_context_menu_edits_that_card_through_the_workspace_command() => AvaloniaTestRuntime.RunAsync(async () => {
        var localization = new LocalizationService("en-US", preferencePath: null);
        localization.Initialize();
        var original = StudioTestFixtures.Document();
        using var services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton<ITemplateLibraryRepository>(new ControlledStudioRepository(original))
            .AddSingleton<ILocalizationService>(localization)
            .AddSingleton(new ApplicationConfigurationService(null, null))

            .BuildServiceProvider();
        var workspace = services.GetRequiredService<WorkspaceViewModel>();
        var window = new MainWindow(localization) { DataContext = workspace, ShowInTaskbar = false };
        ContextMenu? menu = null;
        try {
            window.Show();
            await workspace.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
            var selected = workspace.Gallery.SelectedTemplate;
            var id = Guid.NewGuid().ToString("N");
            var other = new StudioLibraryEntryViewModel(original with {
                TemplateId = id, Name = "Right-click camera",
                CurrentRevision = original.CurrentRevision with { TemplateId = id },
            });
            workspace.Gallery.LibraryEntries.Add(other);
            foreach (var group in workspace.Gallery.GalleryLibrary.Groups) group.IsExpanded = true;
            window.Measure(new Size(1280, 800));
            window.Arrange(new Rect(0, 0, 1280, 800));
            window.UpdateLayout();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

            var galleryView = window.GetVisualDescendants().OfType<GalleryV8LibraryView>().Single();
            var card = Assert.Single(galleryView.GetVisualDescendants().OfType<Button>(), button =>
                button.DataContext is GalleryTemplateCardViewModel item && ReferenceEquals(item.Entry, other));
            menu = Assert.IsType<ContextMenu>(card.ContextMenu);
            menu.Open(card);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            var edit = Assert.IsType<MenuItem>(Assert.Single(menu.Items));
            Assert.True(menu.IsOpen);
            Assert.Same(workspace.OpenSelectedTemplateInStudioCommand, edit.Command);
            Assert.Same(other, edit.CommandParameter);
            Assert.True(edit.Command!.CanExecute(edit.CommandParameter));
            Assert.True(edit.IsEffectivelyEnabled);
            Assert.Same(selected, workspace.Gallery.SelectedTemplate);

            edit.Command.Execute(edit.CommandParameter);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

            Assert.True(workspace.IsStudioActive);
            Assert.Equal(other.TemplateId, workspace.Studio.ActiveDraft!.Source.TemplateId);
            Assert.Equal(other.Name, workspace.Studio.ActiveDraft.Metadata.Name);
            Assert.Same(selected, workspace.Gallery.SelectedTemplate);
            Assert.Empty(workspace.Gallery.Session.Images);
        } finally {
            menu?.Close();
            window.DataContext = null;
            window.Close();
            workspace.Studio.ActiveDraft?.Close();
        }
    });

    [Fact]
    public void Search_expands_matching_categories_and_clearing_restores_the_previous_independent_state() {
        var entries = Entries();
        using var browser = new TemplateLibraryBrowserViewModel(entries, LocalizationService.English);
        var selections = 0;
        using var library = new GalleryTemplateLibraryViewModel(browser, LocalizationService.English, _ => selections++);
        var horizontal = library.Groups.Single(group => group.Category == TemplateCategory.Horizontal);
        var vertical = library.Groups.Single(group => group.Category == TemplateCategory.Vertical);
        var frame = library.Groups.Single(group => group.Category == TemplateCategory.Frame);
        Assert.True(horizontal.IsExpanded);
        Assert.False(vertical.IsExpanded);
        horizontal.IsExpanded = false;
        vertical.IsExpanded = true;
        frame.IsExpanded = true;

        library.SearchText = "Horizontal";
        Assert.True(horizontal.IsExpanded);
        Assert.False(vertical.IsExpanded);
        Assert.Single(horizontal.Entries);
        Assert.Empty(vertical.Entries);
        library.SearchText = "Vertical";
        Assert.False(horizontal.IsExpanded);
        Assert.True(vertical.IsExpanded);
        library.SearchText = "";

        Assert.False(horizontal.IsExpanded);
        Assert.True(vertical.IsExpanded);
        Assert.True(frame.IsExpanded);
        Assert.Equal(0, selections);
    }

    [Fact]
    public void Only_explicit_card_selection_requests_a_preview_and_selection_is_shared_across_categories() {
        var entries = Entries();
        using var browser = new TemplateLibraryBrowserViewModel(entries, LocalizationService.English);
        var selected = new List<StudioLibraryEntryViewModel>();
        using var library = new GalleryTemplateLibraryViewModel(browser, LocalizationService.English, entry => {
            selected.Add(entry);
            browser.SelectedEntry = entry;
        });
        foreach (var group in library.Groups) group.IsExpanded = true;
        Assert.Empty(selected);

        var vertical = library.Groups.Single(group => group.Category == TemplateCategory.Vertical).Entries.Single();
        vertical.SelectCommand.Execute(null);
        Assert.Same(vertical.Entry, browser.SelectedEntry);
        Assert.Same(vertical.Entry, library.SelectedEntry);
        Assert.Same(vertical, Assert.Single(library.Groups.SelectMany(group => group.Entries), card => card.IsSelected));
        Assert.Single(selected);

        library.SearchText = "Horizontal";
        Assert.Single(selected);
        Assert.Equal("Horizontal camera", browser.SelectedEntry!.Name);
        library.SearchText = "missing";
        Assert.True(library.IsEmpty);
        Assert.False(library.HasSelection);
        Assert.Single(selected);
    }

    [Fact]
    public void Grouping_keeps_pure_frame_and_composite_templates_and_uses_existing_entry_objects() {
        var entries = Entries();
        using var browser = new TemplateLibraryBrowserViewModel(entries, LocalizationService.English);
        using var library = new GalleryTemplateLibraryViewModel(browser, LocalizationService.English, entry => browser.SelectedEntry = entry);
        Assert.Equal(5, library.Groups.Count);
        foreach (var group in library.Groups) {
            var card = Assert.Single(group.Entries);
            Assert.Contains(card.Entry, entries);
            Assert.Equal(group.Category, card.Entry.Category);
        }
    }

    [Fact]
    public void Style_strip_filters_narrow_the_flat_card_list_to_one_category() {
        var entries = Entries();
        using var browser = new TemplateLibraryBrowserViewModel(entries, LocalizationService.English);
        using var library = new GalleryTemplateLibraryViewModel(browser, LocalizationService.English, entry => browser.SelectedEntry = entry);
        Assert.Equal(6, library.Filters.Count);
        Assert.Null(library.SelectedFilter.Category);
        Assert.Equal(library.Groups.SelectMany(group => group.Entries), library.Cards);

        var overlay = library.Filters.Single(filter => filter.Category == TemplateCategory.Overlay);
        overlay.SelectCommand.Execute(null);
        Assert.Same(overlay, library.SelectedFilter);
        Assert.Single(library.Filters, filter => filter.IsSelected);
        var card = Assert.Single(library.Cards);
        Assert.Same(library.Groups.Single(group => group.Category == TemplateCategory.Overlay).Entries.Single(), card);

        library.Filters[0].SelectCommand.Execute(null);
        Assert.Equal(entries.Count, library.Cards.Count);
    }

    private static ObservableCollection<StudioLibraryEntryViewModel> Entries() => [
        Entry("horizontal", TemplateCategory.Horizontal),
        Entry("vertical", TemplateCategory.Vertical),
        Entry("overlay", TemplateCategory.Overlay),
        Entry("composite", TemplateCategory.Composite),
        Entry("frame", TemplateCategory.Frame),
    ];

    private static StudioLibraryEntryViewModel Entry(string id, TemplateCategory category) {
        var document = StudioTestFixtures.Document();
        var definition = document.CurrentRevision.Snapshot.Definition;
        var structural = (FramePlacement)definition.Placements[0];
        var empty = new NoFrameEdge();
        definition = definition with {
            Frame = new DesignFrame { Top = empty, Right = empty, Bottom = empty, Left = empty },
            Placements = [],
        };
        if (category is TemplateCategory.Horizontal or TemplateCategory.Composite) definition = definition with {
            Frame = definition.Frame with { Bottom = new InfoBarFrameEdge { PlacementId = structural.PlacementId } },
            Placements = [structural],
        };
        if (category == TemplateCategory.Vertical) definition = definition with {
            Frame = definition.Frame with { Left = new InfoBarFrameEdge { PlacementId = structural.PlacementId } },
            Placements = [structural],
        };
        if (category is TemplateCategory.Overlay or TemplateCategory.Composite) definition = definition with {
            Placements = definition.Placements.Add(new OverlayPlacement {
                PlacementId = "overlay", InfoBarId = structural.InfoBarId, Reference = new PhotoOverlayReference(),
            }),
        };
        return new(document with {
            TemplateId = id, Name = category + " camera", Description = "",
            CurrentRevision = document.CurrentRevision with { Snapshot = document.CurrentRevision.Snapshot with { Definition = definition } },
        });
    }
}
