using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.Views.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>Text content is edited as chips: one per segment, in order, joined by a chosen separator.</summary>
public sealed class GalleryTextContentSelectorTests
{
    [Fact]
    public Task Add_field_menu_contains_only_the_twelve_supported_choices_and_custom_text() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var editor = Editor(new DesignTextContent
            {
                Segments = [new MetadataBinding { Field = MetadataFieldNames.CameraModel }]
            });
            string[] expected =
            [
                MetadataFieldNames.CameraMake, MetadataFieldNames.CameraModel, MetadataFieldNames.LensMake,
                MetadataFieldNames.LensModel,
                MetadataFieldNames.ExposureFocalLength, MetadataFieldNames.ExposureFocalLength35mm,
                MetadataFieldNames.ExposureAperture,
                MetadataFieldNames.ExposureShutterSpeed, MetadataFieldNames.ExposureIso,
                MetadataFieldNames.CaptureDateTimeOriginal, GalleryTextFieldCatalog.GpsCoordinates,
                MetadataFieldNames.AuthorArtist,
            ];
            Assert.Equal(expected, editor.ChipFieldOptions.Select(option => option.Field));
            Assert.Equal(27, MetadataFieldNames.All.Count);
            Assert.DoesNotContain(GalleryTextFieldCatalog.GpsCoordinates, MetadataFieldNames.All);
            await WithViewAsync(editor, view =>
            {
                var add    = view.FindControl<Button>("GalleryTextChipAdd")!;
                var flyout = Assert.IsType<Flyout>(add.Flyout);
                var panel  = Assert.IsType<Border>(flyout.Content);
                var customText = Assert.Single(panel.GetLogicalDescendants().OfType<Button>(),
                    button => button.Name == "GalleryTextChipAddLiteral");
                Assert.NotNull(customText);
                Assert.Equal(13, editor.ChipFieldOptions.Count + 1);
                return Task.CompletedTask;
            });
        });

    [Fact]
    public void Hidden_existing_fields_and_authored_date_formats_remain_unchanged_and_clean()
    {
        var content = new DesignTextContent
        {
            Separator = " / ",
            Segments =
            [
                new MetadataBinding
                {
                    Field     = MetadataFieldNames.SoftwareName,
                    Prefix    = "Edited in ",
                    OnMissing = new FallbackTextPolicy { Text = "Unknown" }
                },
                new MetadataBinding { Field = MetadataFieldNames.ExposureMode },
                new MetadataBinding
                {
                    Field     = MetadataFieldNames.GpsLatitude,
                    Formatter = new NumberFormatter { Format = "+0.00;-0.00;0", Unit = "degree" }
                },
                new MetadataBinding
                {
                    Field = MetadataFieldNames.GpsLongitude, Formatter = new NumberFormatter { Format = "0.####" }
                },
                new MetadataBinding
                {
                    Field     = MetadataFieldNames.CaptureDateTimeOriginal,
                    Formatter = new DateTimeFormatter { Format = "dd MMM yyyy" }
                },
            ]
        };
        var editor = Editor(content);

        Assert.Equal(content.Segments.Length, editor.TextChips.Count);
        Assert.Equal(content.Segments.OfType<MetadataBinding>().Select(binding => binding.Field),
            editor.TextChips.Select(chip => chip.Field));
        Assert.Same(content, Capture(editor));
        Assert.False(editor.IsDirty);
        Assert.Equal(0, editor.InputRevision);
        Assert.DoesNotContain(editor.ChipFieldOptions, option => option.Field is MetadataFieldNames.SoftwareName
            or MetadataFieldNames.ExposureMode or MetadataFieldNames.GpsLatitude or MetadataFieldNames.GpsLongitude);
    }

    [Fact]
    public void Adding_or_reselecting_capture_date_uses_seconds_without_changing_an_untouched_template()
    {
        var editor = Editor(new DesignTextContent
        {
            Segments = [new MetadataBinding { Field = MetadataFieldNames.CameraModel }]
        });
        editor.ToggleChipField(MetadataFieldNames.CaptureDateTimeOriginal);
        var added = Assert.IsType<MetadataBinding>(Capture(editor).Segments[1]);
        Assert.Equal("yyyy-MM-dd HH:mm:ss", Assert.IsType<DateTimeFormatter>(added.Formatter).Format);

        var authored = new MetadataBinding
        {
            Field     = MetadataFieldNames.CaptureDateTimeOriginal,
            Prefix    = "Taken ",
            Formatter = new DateTimeFormatter { Format = "yyyy/MM/dd" }
        };
        var existing = Editor(new DesignTextContent { Segments = [authored] });
        Assert.False(existing.IsDirty);
        existing.ToggleChipField(MetadataFieldNames.CaptureDateTimeOriginal);
        existing.ToggleChipField(MetadataFieldNames.CaptureDateTimeOriginal);
        var reselected = Assert.IsType<MetadataBinding>(Assert.Single(Capture(existing).Segments));
        Assert.Equal("yyyy-MM-dd HH:mm:ss", Assert.IsType<DateTimeFormatter>(reselected.Formatter).Format);
        Assert.Equal(authored.Prefix, reselected.Prefix);
    }

    [Fact]
    public Task Chips_show_each_segment_and_editing_them_keeps_the_template_formatting() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var aperture = new MetadataBinding
            {
                Field     = MetadataFieldNames.ExposureAperture,
                Prefix    = "f/",
                Formatter = new NumberFormatter { Format = "0.#" }
            };
            var content = new DesignTextContent
            {
                Separator = "  ",
                Segments =
                [
                    new MetadataBinding
                    {
                        Field     = MetadataFieldNames.ExposureFocalLength,
                        Formatter = new NumberFormatter { Format = "0.#", Unit = "mm" }
                    },
                    aperture,
                ]
            };
            var editor = Editor(content);
            await WithViewAsync(editor, async view =>
            {
                var chips = Chips(view);
                Assert.Equal(["Focal length", "Aperture"],
                    chips.Select(chip => ((GalleryTextChip)chip.DataContext!).Label));
                Assert.False(editor.IsDirty);
                Assert.Same(content.Segments[1], ((GalleryTextChip)chips[1].DataContext!).Segment);
                Assert.True(editor.IsTextSeparatorActive);
                Assert.Equal("␣", editor.SelectedTextSeparator!.Glyph);
                Assert.True(editor.ChipFieldOptions
                    .Single(option => option.Field == MetadataFieldNames.ExposureAperture).IsChecked);

                // Adding a field gives it the usual formatting; checking it again removes it.
                editor.ToggleChipField(MetadataFieldNames.ExposureIso);
                var iso = Assert.IsType<MetadataBinding>(Capture(editor).Segments[2]);
                Assert.Equal("ISO ", iso.Prefix);
                Assert.True(editor.ChipFieldOptions.Single(option => option.Field == MetadataFieldNames.ExposureIso)
                    .IsChecked);
                editor.ToggleChipField(MetadataFieldNames.ExposureIso);
                Assert.False(editor.IsDirty);

                // Removing then re-adding a template field brings back its own formatting.
                editor.ToggleChipField(MetadataFieldNames.ExposureAperture);
                Assert.Single(Capture(editor).Segments);
                Assert.False(editor.IsTextSeparatorActive);
                editor.ToggleChipField(MetadataFieldNames.ExposureAperture);
                Assert.Equal(aperture, Capture(editor).Segments[1]);

                // Reorder and separator.
                editor.MoveChip(editor.TextChips[1], 0);
                editor.SelectedTextSeparator = editor.TextSeparatorOptions.Single(option => option.Glyph == "|");
                var captured = Capture(editor);
                Assert.Equal(" | ", captured.Separator);
                Assert.Equal(aperture, captured.Segments[0]);
                await DrainBindingsAsync();
                Assert.Equal(["Aperture", "Focal length"],
                    Chips(view).Select(chip => ((GalleryTextChip)chip.DataContext!).Label));

                // The chip's remove button removes it.
                var remove = Chips(view)[0].GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Classes.Contains("gallery-chip-remove"));
                remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal([MetadataFieldNames.ExposureFocalLength], editor.TextChips.Select(chip => chip.Field));
            });
        });

    [Fact]
    public Task Custom_text_chips_are_typed_inline_and_an_empty_content_is_refused() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var editor = Editor(new DesignTextContent { Segments = [new MetadataBinding { Field = "camera.model" }] });
            await WithViewAsync(editor, async view =>
            {
                var chip = editor.AddLiteralChip()!;
                await DrainBindingsAsync();
                var input = Chips(view)[1].GetVisualDescendants().OfType<TextBox>().Single();
                Assert.True(input.IsVisible);
                input.SetCurrentValue(TextBox.TextProperty, "Shot on");
                editor.MoveChip(chip, 0);
                var captured = Capture(editor);
                Assert.Equal("Shot on", Assert.IsType<LiteralSegment>(captured.Segments[0]).Value);
                Assert.Equal("camera.model", Assert.IsType<MetadataBinding>(captured.Segments[1]).Field);

                editor.RemoveChip(editor.TextChips[1]);
                Assert.True(editor.IsLiteralText);
                Assert.Equal("Shot on", editor.LiteralText);
                editor.RemoveChip(editor.TextChips[0]);
                Assert.True(editor.IsDirty);
                Assert.Throws<InvalidOperationException>(() => editor.Capture());
                await DrainBindingsAsync();
                Assert.True(view.GetVisualDescendants().OfType<TextBlock>()
                    .Single(text => text.Classes.Contains("gallery-chip-placeholder")).IsVisible);
            });
        });

    [Fact]
    public Task Buffer_restore_rebuilds_chips_and_readonly_content_stays_unchanged() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var initial = new DesignTextContent { Segments = [new MetadataBinding { Field = "camera.model" }] };
            var editor  = Editor(initial);
            editor.ToggleChipField("lens.model");
            editor.SelectedTextSeparator = editor.TextSeparatorOptions.Single(option => option.Glyph == "·");
            var buffer = editor.CaptureInputBuffer();
            editor.ToggleChipField("lens.model");
            await WithViewAsync(editor, async view =>
            {
                Assert.Single(Chips(view));
                editor.RestoreInputBuffer(buffer);
                await DrainBindingsAsync();
                Assert.Equal(["camera.model", "lens.model"],
                    Chips(view).Select(chip => ((GalleryTextChip)chip.DataContext!).Field));
                Assert.True(editor.TextSeparatorOptions.Single(option => option.Glyph == "·").IsSelected);
                Assert.True(editor.ChipFieldOptions.Single(option => option.Field == "lens.model").IsChecked);

                var readOnly = Editor(initial, CapabilityMode.Readonly);
                view.DataContext = readOnly;
                await DrainBindingsAsync();
                readOnly.ToggleChipField("lens.model");
                readOnly.AddLiteralChip();
                readOnly.RemoveChip(readOnly.TextChips[0]);
                Assert.Single(readOnly.TextChips);
                Assert.False(readOnly.IsDirty);
                Assert.Equal(0, readOnly.InputRevision);
                Assert.False(view.FindControl<Border>("GalleryTextChipBox")!.GetVisualAncestors().OfType<Control>()
                    .First(control => control is StackPanel).IsEffectivelyEnabled);
            });
        });

    /// <summary>The chip controls in item order, after a layout pass of the (never shown) test window.</summary>
    internal static Control[] Chips(GalleryFieldEditorView view)
    {
        if (TopLevel.GetTopLevel(view) is Layoutable root)
        {
            root.Measure(new Size(420, 900));
            root.Arrange(new Rect(0, 0, 420, 900));
        }

        var items = view.FindControl<ItemsControl>("GalleryTextChips")!;
        return Enumerable.Range(0, items.ItemCount).Select(index => items.ContainerFromIndex(index))
            .Select(container =>
            {
                container!.Measure(Size.Infinity);
                return container;
            }).Select(container => container.GetSelfAndVisualDescendants().OfType<Border>()
                .First(border => border.Classes.Contains("gallery-chip"))).Cast<Control>().ToArray();
    }

    private static async Task DrainBindingsAsync() =>
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
        }, DispatcherPriority.Background);

    private static DesignTextContent Capture(GalleryFieldEditorViewModel editor) =>
        Assert.IsType<GalleryValue<DesignTextContent>>(editor.Capture().Value).Value;

    private static GalleryFieldEditorViewModel Editor(DesignTextContent content,
        CapabilityMode mode = CapabilityMode.Editable)
    {
        var rule = new CapabilityRule
        {
            Target = new TemplateCapabilityTarget(), Property = "text.content", Mode = mode
        };
        return new(new(rule.Target, rule), new GalleryValue<DesignTextContent>(content), _ => Task.CompletedTask,
            _ => Task.CompletedTask, new LocalizationService("en-US", preferencePath: null));
    }

    private static async Task WithViewAsync(GalleryFieldEditorViewModel editor,
        Func<GalleryFieldEditorView, Task> check)
    {
        var view   = new GalleryFieldEditorView { DataContext = editor };
        var window = new Window { Content                     = view };
        try
        {
            window.Measure(new Size(420, 900));
            window.Arrange(new Rect(0, 0, 420, 900));
            window.UpdateLayout();
            await DrainBindingsAsync();
            await check(view);
        }
        finally
        {
            view.DataContext = null;
            window.Close();
        }
    }
}
