using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryObjectCardLayoutTests {
    [Fact]
    public Task Built_in_templates_group_cards_by_region_with_one_open_card_and_a_summary_each() =>
        AvaloniaTestRuntime.RunAsync(async () => {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            gallery.SelectedInspectorTabIndex = 0;
            foreach (var id in new[] { "builtin.overlay-frame-v8", "builtin.impression-frame-v8", "builtin.travel-journal-v8", "builtin.bury-frame-v8" }) {
                gallery.SelectTemplateForPreview(gallery.LibraryEntries.Single(entry => entry.TemplateId == id));
                await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                fixture.Arrange();
                Assert.NotEmpty(gallery.ObjectCards);
                Assert.Single(gallery.ObjectCards, card => card.IsExpanded);
                Assert.All(gallery.ObjectCards, card => Assert.False(string.IsNullOrWhiteSpace(card.Summary), card.Name));
                Assert.Equal(gallery.ObjectCards, gallery.ObjectCardGroups.SelectMany(group => group.Cards));
                Assert.All(gallery.ObjectCardGroups, group => Assert.Equal(gallery.ObjectCardGroups.Count > 1, group.ShowTitle));
                Assert.Equal(gallery.ObjectCardGroups.Count, gallery.ObjectCardGroups.Select(group => group.Title).Distinct().Count());
                fixture.Capture("cards-" + id["builtin.".Length..^"-v8".Length]);
            }

            // A changed object shows the mark and an object-level reset that restores the template.
            var card = gallery.ObjectCards.First(item => item.HasColorControl);
            card.IsExpanded = true;
            Assert.True(card.TrySetForegroundHex("C2410C"));
            await gallery.AutoEditWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            card = gallery.ObjectCards.First(item => item.Target == card.Target);
            Assert.True(card.IsModified);
            Assert.Equal("C2410C", card.ForegroundHex);
            fixture.Arrange();
            fixture.Capture("cards-modified");
            Assert.True(card.ResetObjectCommand.CanExecute(null));
            await card.ResetObjectCommand.ExecuteAsync(null);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Assert.False(gallery.ObjectCards.First(item => item.Target == card.Target).IsModified);

            // At the narrowest inspector only the swatch remains.
            var grid = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!.FindControl<Grid>("GalleryWorkspaceGrid")!;
            grid.ColumnDefinitions[4].Width = new GridLength(260);
            fixture.Arrange();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            fixture.Arrange();
            var colorField = fixture.Window.GetVisualDescendants().OfType<Border>().First(border => border.Name == "GalleryTextColorField" && border.IsVisible);
            Assert.Contains("compact", colorField.Classes);
            fixture.Capture("cards-narrow");
        });
}
