using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.Views.Controls;
using Parergon.App.Views.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryObjectCardLayoutTests
{
    [Fact]
    public Task Built_in_templates_group_cards_by_region_with_one_open_card_and_a_summary_each() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            gallery.SelectedInspectorTabIndex = 0;
            foreach (var id in new[]
                     {
                         "builtin.overlay-frame", "builtin.impression-frame", "builtin.travel-journal",
                         "builtin.blur-frame"
                     })
            {
                gallery.SelectTemplateForPreview(gallery.LibraryEntries.Single(entry => entry.TemplateId == id));
                await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                fixture.Arrange();
                Assert.NotEmpty(gallery.ObjectCards);
                Assert.Single(gallery.ObjectCards, card => card.IsExpanded);
                Assert.All(gallery.ObjectCards,
                    card => Assert.False(string.IsNullOrWhiteSpace(card.Summary), card.Name));
                Assert.Equal(gallery.ObjectCards, gallery.ObjectCardGroups.SelectMany(group => group.Cards));
                Assert.All(gallery.ObjectCardGroups,
                    group => Assert.Equal(gallery.ObjectCardGroups.Count > 1, group.ShowTitle));
                Assert.Equal(gallery.ObjectCardGroups.Count,
                    gallery.ObjectCardGroups.Select(group => group.Title).Distinct().Count());
                fixture.Capture("cards-" + id["builtin.".Length..]);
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

            // The colour field has half of its row, which still shows the value at the narrowest inspector.
            var grid =
                fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!.FindControl<Grid>(
                    "GalleryWorkspaceGrid")!;
            grid.ColumnDefinitions[4].Width = new GridLength(260);
            fixture.Arrange();
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
            }, DispatcherPriority.Background);
            fixture.Arrange();
            var colorField = fixture.Window.GetVisualDescendants().OfType<ColorField>()
                .First(field => field.Name == "GalleryTextColorField" && field.IsVisible);
            Assert.False(colorField.IsCompact);
            Assert.DoesNotContain("compact", colorField.Frame.Classes);
            Assert.True(colorField.Bounds.Width >= GalleryObjectCardView.ColorHexMinimumWidth);
            fixture.Capture("cards-narrow");
        });

    [Fact]
    public Task Logo_field_is_a_thumbnail_trigger_that_opens_a_tile_grid() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            gallery.SelectedInspectorTabIndex = 0;
            gallery.SelectTemplateForPreview(gallery.LibraryEntries.Single(entry =>
                entry.TemplateId == "builtin.impression-frame"));
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            var card = gallery.ObjectCards.First(item => item.GraphicField is not null);
            card.IsExpanded = true;
            fixture.Arrange();
            var editor = card.GraphicField!;
            var trigger = fixture.Window.GetVisualDescendants().OfType<Button>()
                .Single(button =>
                    button.Name == "GalleryLogoPickerButton" && ReferenceEquals(button.DataContext, editor));
            Assert.True(trigger.IsVisible);
            Assert.Equal(40, trigger.Bounds.Height);
            AssertChevronCenter(trigger, trigger.GetVisualDescendants().OfType<PathIcon>()
                .Single(icon => icon.Classes.Contains("gallery-logo-chevron")));
            Assert.Equal(editor.LogoOptions[0], editor.SelectedLogo);
            Assert.DoesNotContain(fixture.Window.GetVisualDescendants().OfType<ComboBox>(),
                combo => ReferenceEquals(combo.DataContext, editor) &&
                         combo.GetSelfAndVisualAncestors().OfType<Visual>().All(item => item.IsVisible));
            Assert.True(trigger.GetVisualDescendants().OfType<LogoThumbnail>().Single().HasImage);
            // 自动档位的标签与品牌说明应在同一 TextBlock 内以 Run 共用基线，避免中英文字体行高差导致上下错位。
            var pickerLabel = Assert.Single(trigger.GetVisualDescendants().OfType<TextBlock>());
            Assert.Equal("GalleryLogoPickerLabel", pickerLabel.Name);
            Assert.Equal(VerticalAlignment.Center, pickerLabel.VerticalAlignment);
            var pickerRuns = Assert.IsAssignableFrom<InlineCollection>(pickerLabel.Inlines).OfType<Run>().ToArray();
            Assert.Equal(2, pickerRuns.Length);
            Assert.Equal("自动", pickerRuns[0].Text);
            Assert.Equal("\u2002" + editor.SelectedLogo!.Detail, pickerRuns[1].Text);
            Assert.Contains("gallery-option-detail", pickerRuns[1].Classes);
            Assert.NotNull(pickerRuns[1].Foreground);
            Assert.NotEqual(pickerLabel.Foreground, pickerRuns[1].Foreground);
            Assert.Single(pickerLabel.TextLayout.TextLines);
            fixture.Capture("cards-logo");

            var flyout = Assert.IsType<Flyout>(trigger.Flyout);
            flyout.ShowAt(trigger);
            Assert.True(flyout.IsOpen);
            var panel = Assert.IsType<Border>(flyout.Content);
            panel.UpdateLayout();

            Button[] Tiles()
            {
                panel.UpdateLayout();
                return panel.GetVisualDescendants().OfType<Button>()
                    .Where(button => button.Classes.Contains("gallery-logo-tile")).ToArray();
            }

            var back = panel.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "GalleryLogoBrandBack");
            // First level: automatic, none, then one tile per brand.
            var tiles = Tiles();
            Assert.Equal(editor.LogoTiles.Count, tiles.Length);
            Assert.True(tiles.Length < editor.LogoOptions.Count);
            Assert.False(back.IsVisible);
            Assert.Single(tiles, tile => tile.Classes.Contains("selected"));
            Assert.Contains("selected", tiles[0].Classes);
            Assert.All(tiles.Skip(2),
                tile => Assert.True(tile.GetVisualDescendants().OfType<LogoThumbnail>().Single().HasImage));
            fixture.CaptureControl(panel, "cards-logo-picker");

            // A brand with several logos opens them on a second level instead of choosing.
            var sony = tiles.Single(tile => tile.DataContext is GalleryLogoOption { BrandId: "brand.sony" });
            sony.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.True(flyout.IsOpen);
            Assert.True(editor.SelectedLogo!.IsAutomatic);
            tiles = Tiles();
            Assert.True(back.IsVisible);
            Assert.Equal(["brand.sony.symbol", "brand.sony.wordmark", "brand.sony.alpha", "brand.sony.g", "brand.sony.g-master"],
                tiles.Select(tile => ((GalleryLogoOption)tile.DataContext!).AssetId));
            Assert.Equal(["Symbol", "Wordmark", "Alpha", "G", "G Master"],
                tiles.Select(tile => ((GalleryLogoOption)tile.DataContext!).TileCaption));
            fixture.CaptureControl(panel, "cards-logo-picker-brand");
            back.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            tiles = Tiles();
            Assert.Equal(editor.LogoTiles.Count, tiles.Length);

            tiles.Single(tile => tile.DataContext is GalleryLogoOption { AssetId: "brand.canon.wordmark" })
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.False(flyout.IsOpen);
            Assert.Equal("brand.canon.wordmark", editor.SelectedLogo?.AssetId);
            await gallery.AutoEditWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            card = gallery.ObjectCards.First(item => item.Target == card.Target);
            Assert.True(card.IsModified);
            Assert.StartsWith("Canon", card.Summary, StringComparison.Ordinal);
            fixture.Arrange();
            var updatedTrigger = fixture.Window.GetVisualDescendants().OfType<Button>()
                .Single(button =>
                    button.Name == "GalleryLogoPickerButton" && ReferenceEquals(button.DataContext, card.GraphicField));
            var updatedLabel = Assert.Single(updatedTrigger.GetVisualDescendants().OfType<TextBlock>());
            var updatedRuns  = updatedLabel.Inlines!.OfType<Run>().ToArray();
            Assert.Equal("Canon", updatedRuns[0].Text);
            Assert.Equal(string.Empty, updatedRuns[1].Text);
            fixture.Capture("cards-logo-registered");
        });

    [Fact]
    public Task Classic_logo_card_pairs_two_logos_with_a_separator_and_a_swap() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            gallery.SelectedInspectorTabIndex = 0;
            gallery.SelectTemplateForPreview(gallery.LibraryEntries.Single(entry =>
                entry.TemplateId == "builtin.classic-camera"));
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            async Task Settle()
            {
                await gallery.AutoEditWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            }

            // Both logos and the separator live on one Logo card; no logo has a card of its own.
            var card = Assert.Single(gallery.ObjectCards, item => item.HasLogoPair);
            Assert.DoesNotContain(gallery.ObjectCards,
                item => !item.HasLogoPair &&
                        item.Fields.Any(editor => editor.IsGraphicSource || editor.IsSeparatorPicker));
            Assert.Equal("Logo", card.Name);
            Assert.Equal("主 Logo", card.PrimaryLogoField!.Label);
            Assert.Equal("副 Logo", card.SecondaryLogoField!.Label);
            Assert.Equal("分隔符", card.LogoSeparatorField!.Label);
            Assert.True(card.PrimaryLogoField.SelectedLogo!.IsAutomatic);
            Assert.True(card.SecondaryLogoField.SelectedLogo!.IsNone);
            Assert.False(card.IsLogoSeparatorActive);
            Assert.Equal(["|", "×", "␣", "·"], card.LogoSeparatorField.SeparatorOptions.Select(option => option.Glyph));
            Assert.Equal("|", card.LogoSeparatorField.SelectedSeparator!.Glyph);
            var brand = card.PrimaryLogoField.SelectedLogo.Detail!;
            Assert.StartsWith("自动 · " + brand, card.Summary, StringComparison.Ordinal);
            Assert.DoesNotContain("|", card.Summary, StringComparison.Ordinal);

            card.IsExpanded = true;
            fixture.Arrange();
            var separatorView = fixture.Window.GetVisualDescendants().OfType<ContentControl>()
                .Single(control => control.Name == "GalleryLogoSeparator");
            Assert.False(separatorView.IsEffectivelyEnabled);
            Assert.Equal(4,
                separatorView.GetVisualDescendants().OfType<ToggleButton>()
                    .Count(button => button.Classes.Contains("gallery-separator-option")));
            var pickers = fixture.Window.GetVisualDescendants().OfType<Button>().Where(button =>
                button.Name == "GalleryLogoPickerButton"
                && button.GetSelfAndVisualAncestors().OfType<Visual>().TakeWhile(visual => visual is not TopLevel)
                    .All(visual => visual.IsVisible)).ToArray();
            Assert.Equal([card.PrimaryLogoField, card.SecondaryLogoField],
                pickers.Select(button => button.DataContext));
            fixture.Capture("cards-logo-pair");

            var zeiss = card.SecondaryLogoField.LogoOptions.Single(option => option.AssetId == "brand.zeiss.symbol");
            card.SecondaryLogoField.SelectedLogo = zeiss;
            await Settle();
            card = gallery.ObjectCards.Single(item => item.HasLogoPair);
            Assert.True(card.IsLogoSeparatorActive);
            Assert.StartsWith("自动 · " + brand + " | " + zeiss.Label, card.Summary, StringComparison.Ordinal);

            card.LogoSeparatorField!.SelectedSeparator = card.LogoSeparatorField.SeparatorOptions[1];
            await Settle();
            card = gallery.ObjectCards.Single(item => item.HasLogoPair);
            Assert.StartsWith("自动 · " + brand + " × " + zeiss.Label, card.Summary, StringComparison.Ordinal);

            // Swapping exchanges the values, so "automatic" can sit on the right.
            Assert.True(card.SwapLogosCommand!.CanExecute(null));
            card.SwapLogosCommand.Execute(null);
            await Settle();
            card = gallery.ObjectCards.Single(item => item.HasLogoPair);
            Assert.Equal("brand.zeiss.symbol", card.PrimaryLogoField!.SelectedLogo!.AssetId);
            Assert.True(card.SecondaryLogoField!.SelectedLogo!.IsAutomatic);
            Assert.StartsWith(zeiss.Label + " × 自动 · " + brand, card.Summary, StringComparison.Ordinal);
            Assert.True(card.IsModified);
            card.IsExpanded = true;
            fixture.Arrange();
            fixture.Capture("cards-logo-pair-set");
        });

    [Fact]
    public Task Automatic_logo_names_the_photo_brand_when_the_photo_is_chosen_after_the_template() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            gallery.SelectTemplateForPreview(gallery.LibraryEntries.Single(entry =>
                entry.TemplateId == "builtin.classic-camera"));
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            var photo = gallery.Session.SelectedImage!;
            var logos = new Parergon.App.Services.Logos.LogoRegistry();
            var expected = logos.Resources
                .Single(resource => resource.Id == logos.TryResolveAssetIdByMake(photo.Metadata.CameraMake)).BrandName;
            Assert.NotNull(logos.TryResolveAssetIdByMake(photo.Metadata.CameraMake));

            string? Shown() =>
                gallery.ObjectCards.Single(item => item.HasLogoPair).PrimaryLogoField!.SelectedLogo!.Detail;

            Assert.Equal(expected, Shown());

            // Choosing the photo again builds the cards at once, before its file is read; they follow when it is.
            gallery.Session.SelectedImage = null;
            gallery.Session.SelectedImage = photo;
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
            while (!gallery.Session.HasSourceImage)
            {
                Assert.True(DateTime.UtcNow < deadline, "The sample was not read again.");
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Assert.Equal(expected, Shown());
            Assert.StartsWith("自动 · " + expected, gallery.ObjectCards.Single(item => item.HasLogoPair).Summary,
                StringComparison.Ordinal);
        });

    [Fact]
    public Task Classic_text_cards_pick_and_order_fields_as_chips() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            gallery.SelectedInspectorTabIndex = 0;
            gallery.SelectTemplateForPreview(gallery.LibraryEntries.Single(entry =>
                entry.TemplateId == "builtin.classic-camera"));
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            // The settings card's first row, named after the fields it shows.
            var settings = gallery.ObjectCards.Single(card => card.Name == "参数");
            Assert.Equal(["拍摄参数", "拍摄时间"], settings.Rows.Select(row => row.Name));
            var exposure = settings.Rows[0];
            var content  = exposure.ContentField!;
            Assert.Equal(["焦距", "光圈", "快门速度", "ISO"], content.TextChips.Select(chip => chip.Label));
            Assert.Equal("␣", content.SelectedTextSeparator!.Glyph);
            Assert.True(exposure.HasTypographyControls);

            settings.IsExpanded = true;
            fixture.Arrange();
            var editor = fixture.Window.GetVisualDescendants().OfType<GalleryFieldEditorView>()
                .Single(view => ReferenceEquals(view.DataContext, content));
            Assert.Equal(4, GalleryTextContentSelectorTests.Chips(editor).Length);
            var chipBox = editor.FindControl<Border>("GalleryTextChipBox")!;
            var chipAdd = editor.FindControl<Button>("GalleryTextChipAdd")!;
            var settingsCardView = fixture.Window.GetVisualDescendants().OfType<GalleryObjectCardView>()
                .Single(card => ReferenceEquals(card.DataContext, settings));
            var galleryFont   = settingsCardView.FindControl<ComboBox>("GalleryFontFamilySelector")!;
            var galleryWeight = settingsCardView.FindControl<ComboBox>("GalleryWeightSelector")!;
            var gallerySize   = settingsCardView.FindControl<FontSizeEditor>("GalleryCompactFontSize")!;
            AssertChevronCenter(chipBox, chipAdd.GetVisualDescendants().OfType<PathIcon>().Single());
            AssertChevronCenter(galleryFont, galleryFont.GetVisualDescendants().OfType<PathIcon>().Single(icon => icon.Name == "DropDownGlyph"));
            AssertChevronCenter(galleryWeight, galleryWeight.GetVisualDescendants().OfType<PathIcon>().Single(icon => icon.Name == "DropDownGlyph"));
            AssertChevronCenter(gallerySize, gallerySize.FindControl<PathIcon>("FontSizeChevronIcon")!);
            fixture.Capture("cards-text-chips");

            var trigger = editor.FindControl<Button>("GalleryTextChipAdd")!;
            var flyout  = Assert.IsType<Flyout>(trigger.Flyout);
            flyout.ShowAt(trigger);
            var panel = Assert.IsType<Border>(flyout.Content);
            panel.Measure(new Size(400, 600));
            panel.Arrange(new Rect(panel.DesiredSize));
            var optionButtons = panel.GetVisualDescendants().OfType<Button>()
                .Where(button => button.Classes.Contains("gallery-chip-option")).ToArray();
            Assert.NotEmpty(optionButtons);
            foreach (var optionButton in optionButtons)
            {
                var optionTexts = optionButton.GetVisualDescendants().OfType<TextBlock>()
                    .Where(text => text.IsVisible).ToArray();
                Assert.All(optionTexts, text => Assert.Equal(VerticalAlignment.Center, text.VerticalAlignment));
                if (optionTexts.Length == 2)
                {
                    var leftCenter  = optionTexts[0].TranslatePoint(default, optionButton)!.Value.Y + optionTexts[0].Bounds.Height / 2.0;
                    var rightCenter = optionTexts[1].TranslatePoint(default, optionButton)!.Value.Y + optionTexts[1].Bounds.Height / 2.0;
                    Assert.Equal(leftCenter, rightCenter, 1.0);
                }
            }
            fixture.CaptureControl(panel, "cards-text-chips-fields");
            flyout.Hide();

            // Removing ISO and switching to a bar separator reaches the photo's instance.
            content.ToggleChipField(Parergon.App.Models.Images.MetadataFieldNames.ExposureIso);
            content.SelectedTextSeparator = content.TextSeparatorOptions.Single(option => option.Glyph == "|");
            await gallery.AutoEditWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            settings = gallery.ObjectCards.Single(card => card.Name == "参数");
            exposure = settings.Rows[0];
            Assert.Equal(["焦距", "光圈", "快门速度"], exposure.ContentField!.TextChips.Select(chip => chip.Label));
            Assert.True(exposure.IsModified);
            Assert.True(settings.IsModified);
            settings.IsExpanded = true;
            fixture.Arrange();
            fixture.Capture("cards-text-chips-edited");
        });

    private static void AssertChevronCenter(Control host, PathIcon chevron)
    {
        var viewbox = chevron.GetVisualDescendants().OfType<Viewbox>().Single();
        Assert.Equal(16.0, viewbox.Bounds.Width, 0.5);
        Assert.Equal(16.0, viewbox.Bounds.Height, 0.5);
        var origin = viewbox.TranslatePoint(default, host)!.Value;
        var fromRight = host.Bounds.Width - (origin.X + viewbox.Bounds.Width / 2.0);
        Assert.Equal(15.0, fromRight, 0.5);
    }
}
