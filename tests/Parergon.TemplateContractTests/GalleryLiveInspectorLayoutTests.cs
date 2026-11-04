using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Collections.Immutable;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryLiveInspectorLayoutTests {
    [Fact]
    public Task Text_card_controls_commit_real_fields_repeatedly_without_replacing_the_live_controls() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new GalleryWorkspaceLayoutTests.Fixture("en-US", 1280, 800, Path.Combine(RepositoryRoot(), "build", "gallery-simplified-review"));
        await fixture.PreparePhotoAsync();
        var gallery = fixture.Workspace.Gallery;
        var document = gallery.SelectedTemplate!.Document;
        var draft = StudioDraft.FromLibrary(document);
        var definition = document.CurrentRevision.Snapshot.Definition;
        draft.UpdateContent(definition with { RootTextStyle = definition.RootTextStyle with {
            Font = definition.RootTextStyle.Font! with { FallbackFamilyIds = StyleValue<ImmutableArray<string>>.Explicit([]) },
        } }, document.CurrentRevision.Snapshot.Capabilities);
        Assert.True(await gallery.ApplyDraftAsync(draft), gallery.Error);
        var card = gallery.ObjectCards.First(item => item.HasWeightControl && item.HasSlantControl && item.HasAlignmentControls && item.HasColorControl);
        card.IsExpanded = true;
        fixture.Arrange();
        var view = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
        var cardView = Assert.Single(view.GetVisualDescendants().OfType<GalleryObjectCardView>(), control => ReferenceEquals(control.DataContext, card));
        Assert.False(gallery.HasPendingInputs);
        var bold = cardView.FindControl<ToggleButton>("GalleryBoldButton")!;
        var italic = cardView.FindControl<ToggleButton>("GalleryItalicButton")!;
        var originalBold = card.IsBold;
        for (var repeat = 0; repeat < 2; repeat++) {
            Assert.True(bold.Command!.CanExecute(null));
            bold.Command.Execute(null);
            Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
            Assert.Equal(repeat == 0 ? !originalBold : originalBold, bold.IsChecked == true);
            Assert.False(card.WeightField!.IsDirty);
            Assert.Contains(gallery.ObjectCards, item => ReferenceEquals(item, card));
        }
        Assert.True(italic.Command!.CanExecute(null));
        italic.Command.Execute(null);
        Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
        Assert.Equal(card.IsItalic, italic.IsChecked == true);

        var center = cardView.FindControl<RadioButton>("GalleryAlignCenter")!;
        center.Command!.Execute(null);
        Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
        Assert.True(center.IsChecked);
        Assert.False(cardView.FindControl<RadioButton>("GalleryAlignLeft")!.IsChecked);
        Assert.False(cardView.FindControl<RadioButton>("GalleryAlignRight")!.IsChecked);

        var photoSize = gallery.Session.SelectedImage!.NormalizedPixelSize;
        var output = new ContainerOutputContext(photoSize, photoSize, 300);
        var pointSize = GalleryFontSizeConverter.ToPoints(new DesignFontSize { Value = 30, Unit = FontSizeUnit.Du }, output);
        var pointText = GalleryFontSizeInputPolicy.Format(pointSize);
        pointSize = double.Parse(pointText, System.Globalization.CultureInfo.InvariantCulture);
        var sizeInput = cardView.FindControl<GalleryFontSizeEditor>("GalleryCompactFontSize")!;
        var initialPointText = sizeInput.Text;
        sizeInput.DraftText = initialPointText.Contains('.') ? initialPointText + "0" : initialPointText + ".0";
        Assert.True(sizeInput.CommitEdit());
        Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
        var roundedInitial = double.Parse(initialPointText, System.Globalization.CultureInfo.InvariantCulture);
        var normalizedSize = Assert.IsType<GalleryValue<DesignFontSize>>(card.FontSizeField!.Capture().Value).Value;
        Assert.Equal(GalleryFontSizeConverter.FromPoints(roundedInitial, FontSizeUnit.Du, output), normalizedSize.Value, 10);
        sizeInput.DraftText = pointText;
        Assert.True(sizeInput.CommitEdit());
        Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
        Assert.Equal(pointText, card.FontSizeText);
        Assert.Equal(pointText, sizeInput.Text);
        var storedSize = Assert.IsType<GalleryValue<DesignFontSize>>(card.FontSizeField!.Capture().Value).Value;
        Assert.Equal(FontSizeUnit.Du, storedSize.Unit);
        Assert.Equal(GalleryFontSizeConverter.FromPoints(pointSize, FontSizeUnit.Du, output), storedSize.Value, 10);
        foreach (var (draftText, normalizedText, normalizedPointSize) in new[] { ("4.90000", "5", 5d), ("72.222", "48", 48d) }) {
            sizeInput.DraftText = draftText;
            Assert.True(sizeInput.CommitEdit());
            Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
            Assert.Equal(normalizedText, sizeInput.Text);
            var boundedSize = Assert.IsType<GalleryValue<DesignFontSize>>(card.FontSizeField.Capture().Value).Value;
            Assert.Equal(GalleryFontSizeConverter.FromPoints(normalizedPointSize, FontSizeUnit.Du, output), boundedSize.Value, 10);
        }
        sizeInput.DraftText = pointText;
        Assert.True(sizeInput.CommitEdit());
        Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);

        var colorPicker = cardView.FindControl<BlockColorPicker>("GalleryTextColorPicker")!;
        var colorFlyout = colorPicker.ColorFlyout;
        colorFlyout.ShowAt(colorPicker.FindControl<Button>("ColorPickerButton")!);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        var color = colorPicker.HexInput;
        try {
            Assert.True(colorFlyout.IsOpen);
            foreach (var value in new[] { "#FF324252", "#FF182838", "#FF324252" }) {
                color.SetCurrentValue(TextBox.TextProperty, value);
                Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
                var foreground = Assert.IsType<GalleryValue<ForegroundSpec>>(card.ForegroundField!.Capture().Value).Value;
                Assert.Equal(value, Assert.IsType<SolidForeground>(foreground).Color);
                Assert.Equal(Color.Parse(value), Assert.IsAssignableFrom<ISolidColorBrush>(card.ForegroundBrush).Color);
                Assert.Same(color, colorPicker.HexInput);
                Assert.Equal(Color.Parse(value), Color.Parse(color.Text!));
            }
            var panel = Assert.IsAssignableFrom<Control>(colorFlyout.Content);
            Assert.Equal(220, panel.Bounds.Width, 1);
            using var popupBitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(panel.Bounds.Width), (int)Math.Ceiling(panel.Bounds.Height)));
            popupBitmap.Render(panel);
            popupBitmap.Save(Path.Combine(RepositoryRoot(), "build", "gallery-simplified-review", "text-color-picker.png"), PngBitmapEncoderOptions.Default);
        } finally { colorFlyout.Hide(); }
        await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.False(gallery.HasPreviewError, gallery.PreviewError);
        Assert.True(gallery.Session.HasPreviewBitmap);
        fixture.Capture("text-toolbar-live-edits");
    });

    [Theory]
    [InlineData("en-US", 1280, 800)]
    [InlineData("zh-CN", 1280, 800)]
    [InlineData("en-US", 980, 620)]
    [InlineData("zh-CN", 980, 620)]
    public Task Object_cards_and_each_inspector_page_fit_with_only_the_right_aligned_export_action(string culture, int width, int height) =>
        AvaloniaTestRuntime.RunAsync(async () => {
            var output = Path.Combine(RepositoryRoot(), "build", "gallery-simplified-review");
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture(culture, width, height, output);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            var view = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var tabs = view.FindControl<TabControl>("GalleryInspectorTabs")!;
            Assert.Equal(3, tabs.Items.Count);
            Assert.Null(view.FindControl<TextBox>("GalleryV8PpiInput"));
            Assert.Null(view.FindControl<Button>("GalleryV8ApplyTemplateButton"));
            Assert.NotEmpty(gallery.ObjectCards);
            Assert.Single(gallery.ObjectCards, card => card.IsExpanded);

            foreach (var card in gallery.ObjectCards) card.IsExpanded = true;
            fixture.Arrange();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            AssertNoBatchControls(view, gallery);
            fixture.Capture("effects-multiple-cards");
            AssertActionsFit(view);
            AssertCardsFit(view);

            tabs.SelectedIndex = 1;
            fixture.Capture("photo-information");
            AssertActionsFit(view);
            Assert.Same(view.FindControl<ScrollViewer>("GalleryPhotoInfoScroll"), tabs.SelectedContent);
            Assert.Contains(tabs, view.FindControl<ScrollViewer>("GalleryPhotoInfoScroll")!.GetVisualAncestors());
            tabs.SelectedIndex = 2;
            fixture.Capture("export-settings");
            AssertActionsFit(view);
            var exportScroll = view.FindControl<ScrollViewer>("GalleryExportSettingsScroll")!;
            Assert.Same(exportScroll, tabs.SelectedContent);
            Assert.Contains(tabs, exportScroll.GetVisualAncestors());
            Assert.DoesNotContain(exportScroll.GetVisualDescendants().OfType<TextBlock>(), text => text.Text?.Contains("PPI", StringComparison.OrdinalIgnoreCase) == true);
            Assert.Single(exportScroll.GetVisualDescendants().OfType<ProgressBar>());
            Assert.Contains(exportScroll.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == gallery.Session.ExportSummary);

            AssertNoBatchControls(view, gallery);
        });

    private static void AssertNoBatchControls(GalleryView view, GalleryWorkspaceViewModel gallery) {
        var controls = view.GetLogicalDescendants().OfType<Control>()
            .Concat(view.GetVisualDescendants().OfType<Control>()).Distinct().ToArray();
        Assert.DoesNotContain(controls, control => control.Name is "GalleryFieldSelectionToggle" or "GalleryFieldBatchPanel" or "GalleryBatchSourceField");
        foreach (var card in controls.OfType<GalleryObjectCardView>()) {
            Assert.DoesNotContain(card.GetLogicalDescendants().OfType<GalleryFieldEditorView>(), field =>
                field.DataContext is GalleryFieldEditorViewModel editor
                && editor.Field.Rule.Property is "text.font.weight" or "text.font.slant" or "text.align");
        }
        Assert.DoesNotContain(controls.OfType<Button>(), button => ReferenceEquals(button.Command, gallery.SelectMatchingFieldsCommand)
            || ReferenceEquals(button.Command, gallery.ClearFieldSelectionCommand) || ReferenceEquals(button.Command, gallery.ApplySelectedFieldsCommand));
    }

    private static void AssertCardsFit(GalleryView view) {
        var tabs = view.FindControl<TabControl>("GalleryInspectorTabs")!;
        foreach (var card in view.GetVisualDescendants().OfType<GalleryObjectCardView>()) {
            var left = card.TranslatePoint(default, tabs)!.Value.X;
            Assert.True(left >= -1 && left + card.Bounds.Width <= tabs.Bounds.Width + 1);
            var expander = card.FindControl<Expander>("GalleryObjectExpander")!;
            var header = Assert.Single(expander.GetVisualDescendants().OfType<ToggleButton>(), button =>
                button.Name == "ExpanderHeader" && ReferenceEquals(button.GetVisualAncestors().OfType<Expander>().First(), expander));
            var arrow = Assert.Single(header.GetVisualDescendants().OfType<PathIcon>(), icon => icon.Name == "PART_PathIcon");
            var name = card.FindControl<TextBlock>("GalleryObjectName")!;
            var position = card.FindControl<TextBlock>("GalleryObjectPosition")!;
            var nameOrigin = name.TranslatePoint(default, header)!.Value;
            var positionOrigin = position.TranslatePoint(default, header)!.Value;
            // Semi rotates the glyph when expanded; compare its allocated layout slot.
            var arrowBounds = arrow.Bounds.TransformToAABB(arrow.GetVisualParent()!.TransformToVisual(header)!.Value);
            Assert.True(header.Bounds.Height >= 56);
            Assert.True(nameOrigin.X >= 11 && nameOrigin.Y >= 9);
            Assert.True(positionOrigin.Y >= nameOrigin.Y + name.Bounds.Height + 3);
            Assert.True(nameOrigin.X + name.Bounds.Width <= arrowBounds.Left - 7);
            Assert.True(positionOrigin.X + position.Bounds.Width <= arrowBounds.Left - 7);
            Assert.True(positionOrigin.Y + position.Bounds.Height <= header.Bounds.Height - 9);
            Assert.True(arrowBounds.Right <= header.Bounds.Width - 11,
                $"Arrow layout slot {arrowBounds} leaves insufficient right inset in header {header.Bounds.Size} with padding {header.Padding}.");
            if (expander.IsExpanded) {
                var content = card.FindControl<StackPanel>("GalleryObjectContent")!;
                var contentOrigin = content.TranslatePoint(default, expander)!.Value;
                var headerOrigin = header.TranslatePoint(default, expander)!.Value;
                Assert.True(contentOrigin.X >= 11);
                Assert.True(contentOrigin.Y >= headerOrigin.Y + header.Bounds.Height + 11);
                AssertTypographyFits(card);
            }
        }
    }

    private static void AssertTypographyFits(GalleryObjectCardView card) {
        if (card.DataContext is not GalleryObjectCardViewModel model || !model.HasTypographyControls) return;
        var header = card.FindControl<Grid>("GalleryTypographyHeader")!;
        var reset = card.FindControl<Button>("GalleryResetTextAppearanceButton")!;
        Assert.Same(model.ResetAppearanceCommand, reset.Command);
        var resetOrigin = reset.TranslatePoint(default, header)!.Value;
        Assert.Equal(header.Bounds.Width, resetOrigin.X + reset.Bounds.Width, 1);
        var toolbar = card.FindControl<StackPanel>("GalleryTypographyToolbar")!;
        var primary = card.FindControl<Grid>("GalleryTypographyPrimaryRow")!;
        var secondary = card.FindControl<Grid>("GalleryTypographySecondaryRow")!;
        Assert.True(toolbar.Bounds.Height <= 72, $"Typography toolbar is taller than two compact rows: {toolbar.Bounds}.");
        foreach (var row in new[] { primary, secondary }) {
            foreach (var control in row.Children.Where(control => control.IsVisible)) {
                var origin = control.TranslatePoint(default, row)!.Value;
                Assert.True(origin.X >= -1 && origin.Y >= -1
                    && origin.X + control.Bounds.Width <= row.Bounds.Width + 1
                    && origin.Y + control.Bounds.Height <= row.Bounds.Height + 1,
                    $"{control.Name ?? control.GetType().Name} exceeds typography row {row.Bounds.Size} at {origin} with {control.Bounds.Size}.");
            }
        }
        var primaryOrigin = primary.TranslatePoint(default, toolbar)!.Value;
        var secondaryOrigin = secondary.TranslatePoint(default, toolbar)!.Value;
        Assert.True(secondaryOrigin.Y >= primaryOrigin.Y + primary.Bounds.Height + 5);
        if (!model.HasAlignmentControls) return;
        foreach (var name in new[] { "GalleryAlignLeft", "GalleryAlignCenter", "GalleryAlignRight" }) {
            var alignment = card.FindControl<RadioButton>(name)!;
            if (!alignment.IsVisible) continue;
            Assert.IsType<PathIcon>(alignment.Content);
            Assert.Equal(28, alignment.Bounds.Width, 1);
        }
    }

    private static void AssertActionsFit(GalleryView view) {
        var footer = Assert.Single(view.GetVisualDescendants().OfType<Border>(), border => border.Classes.Contains("bottom-bar"));
        var button = Assert.Single(footer.GetVisualDescendants().OfType<Button>());
        Assert.Equal("GalleryExportButton", button.Name);
        Assert.Same(button, view.FindControl<Button>("GalleryExportButton"));
        Assert.Equal(HorizontalAlignment.Right, button.HorizontalAlignment);
        var origin = button.TranslatePoint(default, footer)!.Value;
        Assert.True(button.Bounds.Width > 0 && origin.X >= -1 && origin.Y >= -1
            && origin.X + button.Bounds.Width <= footer.Bounds.Width + 1 && origin.Y + button.Bounds.Height <= footer.Bounds.Height + 1,
            $"{button.Name} extends beyond footer {footer.Bounds.Size} at {origin}.");
        Assert.Equal(footer.Bounds.Width - footer.Padding.Right - footer.BorderThickness.Right, origin.X + button.Bounds.Width, 1);
        Assert.DoesNotContain(footer.GetVisualDescendants().OfType<Control>(), control => control is ProgressBar or CheckBox
            || control.Classes.Contains("collection-context") || control.Classes.Contains("export-status") || control.Classes.Contains("export-summary"));
        foreach (var name in new[] { "GalleryUndoButton", "GalleryRedoButton", "GalleryMoreActionsButton", "GallerySyncSelectedButton" }) {
            Assert.Null(view.FindControl<Button>(name));
        }
    }

    private static string RepositoryRoot() {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent) {
            if (File.Exists(Path.Combine(directory.FullName, "Parergon.slnx"))) return directory.FullName;
        }
        return Directory.GetCurrentDirectory();
    }
}
