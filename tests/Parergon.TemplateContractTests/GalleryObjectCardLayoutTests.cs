using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.ViewModels;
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

    [Fact]
    public Task Logo_field_is_a_thumbnail_trigger_that_opens_a_tile_grid() =>
        AvaloniaTestRuntime.RunAsync(async () => {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            gallery.SelectedInspectorTabIndex = 0;
            gallery.SelectTemplateForPreview(gallery.LibraryEntries.Single(entry => entry.TemplateId == "builtin.impression-frame-v8"));
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            var card = gallery.ObjectCards.First(item => item.GraphicField is not null);
            card.IsExpanded = true;
            fixture.Arrange();
            var editor = card.GraphicField!;
            var trigger = fixture.Window.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "GalleryLogoPickerButton" && ReferenceEquals(button.DataContext, editor));
            Assert.True(trigger.IsVisible);
            Assert.Equal(40, trigger.Bounds.Height);
            Assert.Equal(editor.LogoOptions[0], editor.SelectedLogo);
            Assert.DoesNotContain(fixture.Window.GetVisualDescendants().OfType<ComboBox>(),
                combo => ReferenceEquals(combo.DataContext, editor) && combo.GetSelfAndVisualAncestors().OfType<Visual>().All(item => item.IsVisible));
            Assert.True(trigger.GetVisualDescendants().OfType<LogoThumbnail>().Single().HasImage);
            fixture.Capture("cards-logo");

            var flyout = Assert.IsType<Flyout>(trigger.Flyout);
            flyout.ShowAt(trigger);
            Assert.True(flyout.IsOpen);
            var panel = Assert.IsType<Border>(flyout.Content);
            panel.UpdateLayout();
            var tiles = panel.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("gallery-logo-tile")).ToArray();
            Assert.Equal(editor.LogoOptions.Count, tiles.Length);
            Assert.Single(tiles, tile => tile.Classes.Contains("selected"));
            Assert.Contains("selected", tiles[0].Classes);
            Assert.All(tiles.Skip(2), tile => Assert.True(tile.GetVisualDescendants().OfType<LogoThumbnail>().Single().HasImage));
            fixture.CaptureControl(panel, "cards-logo-picker");

            tiles.Single(tile => tile.DataContext is GalleryLogoOption { AssetId: "brand.canon" })
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.False(flyout.IsOpen);
            Assert.Equal("brand.canon", editor.SelectedLogo?.AssetId);
            await gallery.AutoEditWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            card = gallery.ObjectCards.First(item => item.Target == card.Target);
            Assert.True(card.IsModified);
            Assert.StartsWith("Canon", card.Summary, StringComparison.Ordinal);
            fixture.Arrange();
            fixture.Capture("cards-logo-registered");
        });
}
