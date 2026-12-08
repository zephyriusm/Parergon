using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.Views.Controls;
using Parergon.App.Views.Gallery;
using Parergon.App.Views.Shared;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryLiveInspectorLayoutTests
{
    [Fact]
    public Task Text_card_controls_commit_real_fields_repeatedly_without_replacing_the_live_controls() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("en-US", 1280, 800,
                Path.Combine(RepositoryRoot(), "build", "gallery-simplified-review"));
            await fixture.PreparePhotoAsync();
            var gallery    = fixture.Workspace.Gallery;
            var document   = gallery.SelectedTemplate!.Document;
            var draft      = StudioDraft.FromLibrary(document);
            var definition = document.CurrentRevision.Snapshot.Definition;

            // Alignment is offered only where a text's box can be wider than its line: stretch every vertical stack.
            static DesignNode Stretch(DesignNode node) => node is not ContainerNode container
                ? node
                : container with
                {
                    Layout = container.Layout is StackLayout { Direction: StackDirection.Vertical } stack
                        ? stack with { CrossAlign = CrossAlignment.Stretch }
                        : container.Layout,
                    Children =
                    [
                        .. container.Children.Select(child => child with
                        {
                            Node = Stretch(child.Node), Layout = child.Layout with { AlignSelf = null }
                        })
                    ],
                };

            definition = definition.MapBars(bar => bar with { Root = Stretch(bar.Root) });
            draft.UpdateContent(definition with
            {
                RootTextStyle = definition.RootTextStyle with
                {
                    Font = definition.RootTextStyle.Font! with
                    {
                        FallbackFamilyIds = StyleValue<ImmutableArray<string>>.Explicit([])
                    },
                },
                TextStyles =
                [
                    .. definition.TextStyles.Select(style => style.Font is { } font
                        ? style with { Font = font with { FallbackFamilyIds = null } }
                        : style)
                ]
            });
            Assert.True(await gallery.ApplyDraftAsync(draft), gallery.Error);
            // The classic template's text objects are rows of composite cards: split one open to reach its own controls.
            var card = gallery.ObjectCards.SelectMany(item => item.Rows.Prepend(item))
                .First(item => item.HasWeightControl && item.HasSlantControl && item.HasAlignmentControls &&
                               item.HasColorControl
                               // A bold row names its own fallback font, which has no italic face; a regular row follows the template.
                               && !item.IsBold);
            if (card.Parent is { } parent)
            {
                parent.IsExpanded = true;
                parent.IsSplit    = true;
            }

            card.IsExpanded = true;
            fixture.Arrange();
            var view = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var cardView = Assert.Single(view.GetVisualDescendants().OfType<GalleryObjectCardView>(),
                control => ReferenceEquals(control.DataContext, card));
            Assert.False(gallery.HasPendingInputs);
            // The weight is a list of what the font can show; there is no bold button.
            Assert.Null(cardView.FindControl<ToggleButton>("GalleryBoldButton"));
            var weight = cardView.FindControl<ComboBox>("GalleryWeightSelector")!;
            var italic = cardView.FindControl<ToggleButton>("GalleryItalicButton")!;
            Assert.True(weight.IsVisible && weight.IsEnabled);
            Assert.Equal(card.SelectedWeight, weight.SelectedItem);
            foreach (var name in new[] { "bold", "regular" })
            {
                weight.SelectedItem = card.WeightOptions.Single(option => option.Value == name);
                Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
                Assert.Equal(name, card.SelectedWeight!.Value);
                Assert.Equal(name == "bold", card.IsBold);
                Assert.Equal(name, ((GalleryFieldOption)weight.SelectedItem!).Value);
                Assert.False(card.WeightField!.IsDirty);
                Assert.Contains(gallery.ObjectCards.SelectMany(item => item.Rows.Prepend(item)),
                    item => ReferenceEquals(item, card));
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

            // The size box shows du, the value the template holds: what is typed is stored as it is, a whole number.
            var sizeInput = cardView.FindControl<FontSizeEditor>("GalleryCompactFontSize")!;
            Assert.Equal(FontSizeUnit.Du, sizeInput.Unit);
            Assert.Equal("du", sizeInput.FindControl<TextBlock>("FontSizeUnitLabel")!.Text);
            Assert.Equal(card.FontSizeText, sizeInput.Text);
            Assert.True(int.TryParse(sizeInput.Text, out _), sizeInput.Text);
            foreach (var (draftText, normalizedText, stored) in new[]
                     {
                         ("30", "30", 30d), ("30.4", "30", 30d), ("29.5", "30", 30d), ("22.6", "23", 23d),
                         ("0.3", "1", 1d), ("5000", "999", 999d)
                     })
            {
                sizeInput.DraftText = draftText;
                // A draft that rounds to the value already shown is still submitted, and changes nothing.
                sizeInput.CommitEdit();
                Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
                Assert.Equal(normalizedText, sizeInput.Text);
                Assert.Equal(normalizedText, card.FontSizeText);
                var storedSize = Assert.IsType<GalleryValue<DesignFontSize>>(card.FontSizeField!.Capture().Value).Value;
                Assert.Equal(stored, storedSize.Value);
            }

            sizeInput.DraftText = "30";
            Assert.True(sizeInput.CommitEdit());
            Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
            Assert.Contains("30 du", card.Summary);

            var colorField  = cardView.FindControl<ColorField>("GalleryTextColorField")!;
            Assert.True(colorField.AllowsAutoContrast);
            var colorPicker = colorField.ColorPicker;
            var colorFlyout = colorPicker.ColorFlyout;
            colorFlyout.ShowAt(colorPicker.FindControl<Button>("ColorPickerButton")!);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
            }, DispatcherPriority.Background);
            var color = colorPicker.HexInput;
            try
            {
                Assert.True(colorFlyout.IsOpen);
                foreach (var value in new[] { "#FF324252", "#FF182838", "#FF324252" })
                {
                    color.SetCurrentValue(TextBox.TextProperty, value);
                    Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
                    var foreground = Assert.IsType<GalleryValue<ForegroundSpec>>(card.ForegroundField!.Capture().Value)
                        .Value;
                    Assert.Equal(value, Assert.IsType<SolidForeground>(foreground).Color);
                    Assert.Equal(Color.Parse(value),
                        Assert.IsAssignableFrom<ISolidColorBrush>(card.ForegroundBrush).Color);
                    Assert.Same(color, colorPicker.HexInput);
                    Assert.Equal(Color.Parse(value), Color.Parse("#" + color.Text!.TrimStart('#')));
                }

                var panel = Assert.IsAssignableFrom<Border>(colorFlyout.Content);
                Assert.Equal(220, panel.Bounds.Width, 1);
                using var popupBitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(panel.Bounds.Width),
                    (int)Math.Ceiling(panel.Bounds.Height)));
                popupBitmap.Render(panel);
                popupBitmap.Save(
                    Path.Combine(RepositoryRoot(), "build", "gallery-simplified-review", "text-color-picker.png"),
                    PngBitmapEncoderOptions.Default);

                // 点击独立“自动对比色”按钮可切换到 AutoContrastForeground 并正确回显与渲染。
                var autoButton = panel.GetLogicalDescendants().OfType<Button>()
                    .Single(button => button.Name == "ColorAutoContrastButton");
                autoButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.True(await gallery.FlushPendingEditsAsync(), gallery.Error);
                var autoSpec = Assert.IsType<AutoContrastForeground>(
                    Assert.IsType<GalleryValue<ForegroundSpec>>(card.ForegroundField!.Capture().Value).Value);
                Assert.Equal(ContrastReference.PlacementBackground, autoSpec.Reference);
                Assert.Equal(string.Empty, card.ForegroundColor);
                Assert.Equal(string.Empty, card.ForegroundHex);
                Assert.True(colorPicker.IsAutoContrast);
                Assert.Equal("Automatic contrast", card.ForegroundField!.EffectiveStyleSummary);
            }
            finally
            {
                colorFlyout.Hide();
            }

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
    public Task Object_cards_and_each_inspector_page_fit_with_only_the_right_aligned_export_action(string culture,
        int width, int height) =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var       output  = Path.Combine(RepositoryRoot(), "build", "gallery-simplified-review");
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture(culture, width, height, output);
            await fixture.PreparePhotoAsync();
            var gallery = fixture.Workspace.Gallery;
            var view    = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var tabs    = view.FindControl<TabControl>("GalleryInspectorTabs")!;
            Assert.Equal(3, tabs.Items.Count);
            Assert.NotEmpty(gallery.ObjectCards);
            Assert.Single(gallery.ObjectCards, card => card.IsExpanded);

            // One card is open at a time: opening any card closes the others.
            foreach (var card in gallery.ObjectCards)
            {
                card.IsExpanded = true;
                Assert.Same(card, Assert.Single(gallery.ObjectCards, item => item.IsExpanded));
            }

            gallery.ObjectCards[0].IsExpanded = true;
            fixture.Arrange();
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
            }, DispatcherPriority.Background);
            AssertNoBatchControls(view, gallery);
            fixture.Capture("effects-multiple-cards");
            AssertActionsFit(view);
            AssertCardsFit(view);

            tabs.SelectedIndex = 1;
            fixture.Capture("photo-information");
            AssertActionsFit(view);
            var imageDataPanel = view.FindControl<ImageDataPanelView>("GalleryImageDataPanel")!;
            Assert.Same(imageDataPanel, tabs.SelectedContent);
            var photoInfoScroll = imageDataPanel.FindControl<ScrollViewer>("ImageDataContentScroll")!;
            Assert.Contains(tabs, photoInfoScroll.GetVisualAncestors());
            tabs.SelectedIndex = 2;
            fixture.Capture("export-settings");
            AssertActionsFit(view);
            var exportScroll = view.FindControl<ScrollViewer>("GalleryExportSettingsScroll")!;
            Assert.Same(exportScroll, tabs.SelectedContent);
            Assert.Contains(tabs, exportScroll.GetVisualAncestors());
            Assert.DoesNotContain(exportScroll.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text?.Contains("PPI", StringComparison.OrdinalIgnoreCase) == true);
            Assert.Single(exportScroll.GetVisualDescendants().OfType<ProgressBar>());
            var statusCard = exportScroll.GetVisualDescendants().OfType<Border>()
                .Single(border => border.Name == "GalleryExportStatusCard");
            Assert.False(statusCard.IsVisible);
            var exampleText = exportScroll.GetVisualDescendants().OfType<TextBlock>()
                .Single(text => text.Name == "OutputFileNameExampleText");
            Assert.Equal(gallery.Session.OutputEditor.FileNameExampleDisplay, exampleText.Text);
            var exportForm = Assert.Single(exportScroll.GetVisualDescendants().OfType<ExportSettingsFormView>());
            GalleryWorkspaceLayoutTests.AssertExportFormPreferencesLayout(exportForm, culture);

            AssertNoBatchControls(view, gallery);
        });

    private static void AssertNoBatchControls(GalleryView view, GalleryWorkspaceViewModel gallery)
    {
        var controls = view.GetLogicalDescendants().OfType<Control>()
            .Concat(view.GetVisualDescendants().OfType<Control>()).Distinct().ToArray();
        Assert.DoesNotContain(controls,
            control => control.Name is "GalleryFieldSelectionToggle" or "GalleryFieldBatchPanel"
                or "GalleryBatchSourceField");
        foreach (var card in controls.OfType<GalleryObjectCardView>())
        {
            Assert.DoesNotContain(card.GetLogicalDescendants().OfType<GalleryFieldEditorView>(), field =>
                field.DataContext is GalleryFieldEditorViewModel editor
                && editor.Field.Rule.Property is "text.font.weight" or "text.font.slant" or "text.align");
        }
    }

    private static void AssertCardsFit(GalleryView view)
    {
        var tabs = view.FindControl<TabControl>("GalleryInspectorTabs")!;
        var templateTitle = view.GetVisualDescendants().OfType<TextBlock>()
            .FirstOrDefault(text => text.Classes.Contains("gallery-template-title"));
        var moreButton = view.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => button.Name == "GalleryTemplateMoreButton");
        var firstCard = view.GetVisualDescendants().OfType<GalleryObjectCardView>().FirstOrDefault();
        if (templateTitle is not null && moreButton is { IsVisible: true } && firstCard is not null)
        {
            Assert.Equal(0.0, moreButton.Margin.Right, 0.1);
            Assert.Equal(
                firstCard.TranslatePoint(default, tabs)!.Value.X,
                templateTitle.TranslatePoint(default, tabs)!.Value.X,
                1.0);
            Assert.Equal(6.0,
                moreButton.TranslatePoint(new Point(moreButton.Bounds.Width, 0), tabs)!.Value.X -
                firstCard.TranslatePoint(new Point(firstCard.Bounds.Width, 0), tabs)!.Value.X,
                1.0);
        }

        foreach (var card in view.GetVisualDescendants().OfType<GalleryObjectCardView>())
        {
            var left = card.TranslatePoint(default, tabs)!.Value.X;
            Assert.True(left >= -1 && left + card.Bounds.Width <= tabs.Bounds.Width + 1);
            var expander = card.FindControl<Expander>("GalleryObjectExpander")!;
            var header = Assert.Single(expander.GetVisualDescendants().OfType<ToggleButton>(), button =>
                button.Name == "ExpanderHeader" &&
                ReferenceEquals(button.GetVisualAncestors().OfType<Expander>().First(), expander));
            Assert.True(header.CornerRadius.TopLeft >= 6.0,
                $"Expected >= 6px card header CornerRadius, got {header.CornerRadius}.");
            var arrow = Assert.Single(header.GetVisualDescendants().OfType<PathIcon>(),
                icon => icon.Name == "PART_PathIcon");
            var name = card.FindControl<TextBlock>("GalleryObjectName")!;
            var position = card.FindControl<TextBlock>("GalleryObjectSummary")!;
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
            if (expander.IsExpanded)
            {
                var content       = card.FindControl<StackPanel>("GalleryObjectContent")!;
                var contentOrigin = content.TranslatePoint(default, expander)!.Value;
                var headerOrigin  = header.TranslatePoint(default, expander)!.Value;
                Assert.True(contentOrigin.X >= 11);
                Assert.True(contentOrigin.Y >= headerOrigin.Y + header.Bounds.Height + 11);
                AssertTypographyFits(card);
            }
        }
    }

    private static void AssertTypographyFits(GalleryObjectCardView card)
    {
        if (card.DataContext is not GalleryObjectCardViewModel model || !model.HasTypographyControls)
        {
            return;
        }

        var reset = card.FindControl<Button>("GalleryObjectResetButton")!;
        Assert.Same(model.ResetObjectCommand, reset.Command);
        Assert.Equal(model.IsModified, reset.IsVisible);
        var toolbar   = card.FindControl<StackPanel>("GalleryTypographyToolbar")!;
        // Rows of two equal halves: the font across both; weight | size; colour | italic; and alignment on a single text.
        var family    = card.FindControl<ComboBox>("GalleryFontFamilySelector")!;
        var primary   = card.FindControl<Grid>("GalleryTypographyWeightRow")!;
        var secondary = card.FindControl<Grid>("GalleryTypographyColorRow")!;
        var alignRow  = card.FindControl<Grid>("GalleryTypographyAlignRow")!;
        Assert.True(toolbar.Bounds.Height <= 190,
            $"Typography toolbar is taller than its four rows: {toolbar.Bounds}.");
        Assert.Equal(model.HasAlignmentControls, alignRow.IsVisible);
        double Top(Control control) => control.TranslatePoint(default, toolbar)!.Value.Y;
        double Left(Control control) => control.TranslatePoint(default, toolbar)!.Value.X;
        if (family.IsVisible)
        {
            Assert.Equal(toolbar.Bounds.Width, family.Bounds.Width, 1);
            if (primary.IsVisible)
            {
                Assert.True(Top(primary) >= Top(family) + family.Bounds.Height + 5);
            }
        }

        var weight = card.FindControl<ComboBox>("GalleryWeightSelector")!;
        var size   = card.FindControl<FontSizeEditor>("GalleryCompactFontSize")!;
        if (weight.IsVisible && size.IsVisible)
        {
            Assert.Equal(weight.Bounds.Width, size.Bounds.Width, 1);
            Assert.Equal(primary.Bounds.Width, weight.Bounds.Width + primary.ColumnSpacing + size.Bounds.Width, 1);
        }

        foreach (var row in new[] { primary, secondary, alignRow }.Where(row => row.IsVisible))
        {
            foreach (var control in row.Children.Where(control => control.IsVisible))
            {
                var origin = control.TranslatePoint(default, row)!.Value;
                Assert.True(origin.X >= -1 && origin.Y >= -1
                                           && origin.X + control.Bounds.Width <= row.Bounds.Width + 1
                                           && origin.Y + control.Bounds.Height <= row.Bounds.Height + 1,
                    $"{control.Name ?? control.GetType().Name} exceeds typography row {row.Bounds.Size} at {origin} with {control.Bounds.Size}.");
            }
        }

        if (primary.IsVisible)
        {
            Assert.True(Top(secondary) >= Top(primary) + primary.Bounds.Height + 5);
        }

        var half       = (secondary.Bounds.Width - secondary.ColumnSpacing) / 2;
        var colorField = card.FindControl<ColorField>("GalleryTextColorField")!;
        var italic     = card.FindControl<Control>("GalleryFontStyleTrack")!;
        // Italic starts the right half, under the size, and does not fill it.
        if (model.HasSlantControl)
        {
            Assert.Equal(half + secondary.ColumnSpacing, Left(italic), 1);
            Assert.True(italic.Bounds.Width < half / 2);
            if (size.IsVisible)
            {
                Assert.Equal(Left(size), Left(italic), 1);
            }

            if (model.HasColorControl)
            {
                Assert.Equal(Top(colorField), Top(italic), 3);
            }
        }

        // Alignment fills the left half of its own row, each button a third of it.
        if (model.HasAlignmentControls)
        {
            var track = card.FindControl<Control>("GalleryAlignTrack")!;
            Assert.True(Top(alignRow) >= Top(secondary) + secondary.Bounds.Height + 5);
            Assert.Equal(0, Left(track), 1);
            Assert.Equal(half, track.Bounds.Width, 1);
            foreach (var name in new[] { "GalleryAlignLeft", "GalleryAlignCenter", "GalleryAlignRight" })
            {
                var alignment = card.FindControl<RadioButton>(name)!;
                if (!alignment.IsVisible)
                {
                    continue;
                }

                Assert.IsType<PathIcon>(alignment.Content);
                Assert.True(alignment.Bounds.Width > 26 && alignment.Bounds.Width <= half / 3 + 1);
            }
        }

        if (!model.HasColorControl)
        {
            return;
        }

        // The colour field fills the left half. The typed value shows whenever the half has room for it;
        // otherwise only the swatch remains.
        var hex = colorField.HexInput;
        Assert.Equal(half < GalleryObjectCardView.ColorHexMinimumWidth, colorField.IsCompact);
        Assert.Equal(colorField.IsCompact, colorField.Frame.Classes.Contains("compact"));
        if (!colorField.IsCompact)
        {
            Assert.Equal(half, colorField.Bounds.Width, 1);
        }

        Assert.Equal(0, Left(colorField), 1);
        Assert.Equal(!colorField.IsCompact, hex.IsVisible);
        if (hex.IsVisible)
        {
            Assert.Equal(model.ForegroundHex, hex.Text);
        }
    }

    private static void AssertActionsFit(GalleryView view)
    {
        var toolbar = view.FindControl<Border>("GalleryContextToolbar")!;
        var button  = view.FindControl<Button>("GalleryExportButton")!;
        Assert.Equal(HorizontalAlignment.Right, button.HorizontalAlignment);
        var origin = button.TranslatePoint(default, toolbar)!.Value;
        Assert.True(button.Bounds.Width > 0 && origin.X >= -1 && origin.Y >= -1
                    && origin.X + button.Bounds.Width <= toolbar.Bounds.Width + 1 &&
                    origin.Y + button.Bounds.Height <= toolbar.Bounds.Height + 1,
            $"{button.Name} extends beyond the toolbar {toolbar.Bounds.Size} at {origin}.");
        Assert.Equal(toolbar.Bounds.Width - toolbar.Padding.Right, origin.X + button.Bounds.Width, 1);
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<Border>(),
            border => border.Classes.Contains("bottom-bar"));
        foreach (var name in new[] { "GalleryMoreActionsButton", "GallerySyncSelectedButton" })
        {
            Assert.Null(view.FindControl<Button>(name));
        }
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Parergon.slnx")))
            {
                return directory.FullName;
            }
        }

        return Directory.GetCurrentDirectory();
    }
}
