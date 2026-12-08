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
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shared;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Gallery;
using Parergon.App.Views.Shell;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryTemplateLibraryTests
{
    [Fact]
    public Task An_unselected_cards_open_context_menu_edits_that_card_through_the_workspace_command() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService("en-US", preferencePath: null);
            localization.Initialize();
            var original = StudioTestFixtures.Document();
            using var services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ITemplateLibraryRepository>(new ControlledStudioRepository(original))
                .AddSingleton<ILocalizationService>(localization)
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();
            var          workspace = services.GetRequiredService<WorkspaceViewModel>();
            var          window    = new MainWindow(localization) { DataContext = workspace, ShowInTaskbar = false };
            ContextMenu? menu      = null;
            try
            {
                window.Show();
                await workspace.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
                var selected = workspace.Gallery.SelectedTemplate;
                var id       = Guid.NewGuid().ToString("N");
                var other = new StudioLibraryEntryViewModel(original with
                {
                    TemplateId = id,
                    Name = "Right-click camera",
                    CurrentRevision = original.CurrentRevision with { TemplateId = id },
                });
                workspace.Gallery.LibraryEntries.Add(other);
                window.Measure(new Size(1280, 800));
                window.Arrange(new Rect(0, 0, 1280, 800));
                window.UpdateLayout();
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                }, DispatcherPriority.Background);

                var galleryView = window.GetVisualDescendants().OfType<GalleryStyleStripView>().Single();
                var card = Assert.Single(galleryView.GetVisualDescendants().OfType<Button>(), button =>
                    button.DataContext is GalleryTemplateCardViewModel item && ReferenceEquals(item.Entry, other));
                menu = Assert.IsType<ContextMenu>(card.ContextMenu);
                menu.Open(card);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                }, DispatcherPriority.Background);
                var edit = Assert.IsType<MenuItem>(Assert.Single(menu.Items));
                Assert.True(menu.IsOpen);
                Assert.Same(workspace.OpenSelectedTemplateInStudioCommand, edit.Command);
                Assert.Same(other, edit.CommandParameter);
                Assert.True(edit.Command!.CanExecute(edit.CommandParameter));
                Assert.True(edit.IsEffectivelyEnabled);
                Assert.Same(selected, workspace.Gallery.SelectedTemplate);

                edit.Command.Execute(edit.CommandParameter);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                }, DispatcherPriority.Background);

                Assert.True(workspace.IsStudioActive);
                Assert.Equal(other.TemplateId, workspace.Studio.ActiveDraft!.Source.TemplateId);
                Assert.Equal(other.Name, workspace.Studio.ActiveDraft.Metadata.Name);
                Assert.Same(selected, workspace.Gallery.SelectedTemplate);
                Assert.Empty(workspace.Gallery.Session.Images);
            }
            finally
            {
                menu?.Close();
                window.DataContext = null;
                window.Close();
                workspace.Studio.ActiveDraft?.Close();
            }
        });

    [Fact]
    public void Search_narrows_the_card_list_and_clearing_restores_every_card()
    {
        var       entries    = Entries();
        using var browser    = new TemplateLibraryBrowserViewModel(entries, LocalizationService.English);
        var       selections = 0;
        using var library =
            new GalleryTemplateLibraryViewModel(browser, LocalizationService.English, _ => selections++);
        Assert.Equal(entries.Count, library.Cards.Count);

        library.SearchText = "Horizontal";
        Assert.Equal(TemplateCategory.Horizontal, Assert.Single(library.Cards).Entry.Category);
        library.SearchText = "Vertical";
        Assert.Equal(TemplateCategory.Vertical, Assert.Single(library.Cards).Entry.Category);
        library.SearchText = "";

        Assert.Equal(entries.Count, library.Cards.Count);
        Assert.Equal(0, selections);
    }

    [Fact]
    public void Only_explicit_card_selection_requests_a_preview_and_selection_is_shared_across_categories()
    {
        var       entries  = Entries();
        using var browser  = new TemplateLibraryBrowserViewModel(entries, LocalizationService.English);
        var       selected = new List<StudioLibraryEntryViewModel>();
        using var library = new GalleryTemplateLibraryViewModel(browser, LocalizationService.English, entry =>
        {
            selected.Add(entry);
            browser.SelectedEntry = entry;
        });
        Assert.Empty(selected);

        var vertical = library.Cards.Single(card => card.Entry.Category == TemplateCategory.Vertical);
        vertical.SelectCommand.Execute(null);
        Assert.Same(vertical.Entry, browser.SelectedEntry);
        Assert.Same(vertical.Entry, library.SelectedEntry);
        Assert.Same(vertical, Assert.Single(library.Cards, card => card.IsSelected));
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
    public void Cards_keep_pure_frame_and_composite_templates_in_category_order_and_use_existing_entry_objects()
    {
        var       entries = Entries();
        using var browser = new TemplateLibraryBrowserViewModel(entries, LocalizationService.English);
        using var library = new GalleryTemplateLibraryViewModel(browser, LocalizationService.English,
            entry => browser.SelectedEntry = entry);
        Assert.Equal(
            [
                TemplateCategory.Horizontal, TemplateCategory.Vertical, TemplateCategory.Overlay,
                TemplateCategory.Composite, TemplateCategory.Frame
            ],
            library.Cards.Select(card => card.Entry.Category));
        Assert.All(library.Cards, card => Assert.Contains(card.Entry, entries));
    }

    [Fact]
    public void Style_strip_filters_narrow_the_flat_card_list_to_one_category()
    {
        var       entries = Entries();
        using var browser = new TemplateLibraryBrowserViewModel(entries, LocalizationService.English);
        using var library = new GalleryTemplateLibraryViewModel(browser, LocalizationService.English,
            entry => browser.SelectedEntry = entry);
        Assert.Equal(7, library.Filters.Count);
        Assert.Null(library.SelectedFilter.Category);
        Assert.Equal(entries.Count, library.Cards.Count);
        var overlayCard = library.Cards.Single(card => card.Entry.Category == TemplateCategory.Overlay);

        var overlay = library.Filters.Single(filter => filter.Category == TemplateCategory.Overlay);
        overlay.SelectCommand.Execute(null);
        Assert.Same(overlay, library.SelectedFilter);
        Assert.Single(library.Filters, filter => filter.IsSelected);
        var card = Assert.Single(library.Cards);
        Assert.Same(overlayCard, card);

        library.Filters[0].SelectCommand.Execute(null);
        Assert.Equal(entries.Count, library.Cards.Count);
    }

    [Fact]
    public void Mine_shows_every_template_that_is_not_built_in()
    {
        var entries = Entries();
        var builtIn = new StudioLibraryEntryViewModel(entries[0].Document with
        {
            TemplateId = "classic_camera", Source = TemplateSourceKind.BuiltIn
        });
        entries[0] = builtIn;
        using var browser = new TemplateLibraryBrowserViewModel(entries, LocalizationService.English);
        using var library = new GalleryTemplateLibraryViewModel(browser, LocalizationService.English,
            entry => browser.SelectedEntry = entry);
        var mine = library.Filters[1];
        Assert.True(mine.IsMine);
        Assert.Equal("Mine", mine.Label);
        mine.SelectCommand.Execute(null);
        Assert.Equal(entries.Count - 1, library.Cards.Count);
        Assert.DoesNotContain(library.Cards, card => ReferenceEquals(card.Entry, builtIn));
    }

    private static ObservableCollection<StudioLibraryEntryViewModel> Entries() =>
    [
        Entry("horizontal", TemplateCategory.Horizontal),
        Entry("vertical", TemplateCategory.Vertical),
        Entry("overlay", TemplateCategory.Overlay),
        Entry("composite", TemplateCategory.Composite),
        Entry("frame", TemplateCategory.Frame),
    ];

    private static StudioLibraryEntryViewModel Entry(string id, TemplateCategory category)
    {
        var document   = StudioTestFixtures.Document();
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

        return new(document with
        {
            TemplateId = id,
            Name = category + " camera",
            Description = "",
            CurrentRevision = document.CurrentRevision with
            {
                Snapshot = document.CurrentRevision.Snapshot with { Definition = definition }
            },
        });
    }
}
