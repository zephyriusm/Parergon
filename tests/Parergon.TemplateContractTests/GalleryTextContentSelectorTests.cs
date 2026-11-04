using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryTextContentSelectorTests {
    [Fact]
    public Task One_content_selector_edits_metadata_and_custom_text_without_losing_binding_options() => AvaloniaTestRuntime.RunAsync(async () => {
        var binding = new MetadataBinding {
            Field = "camera.model", Prefix = "[", Suffix = "]", OnMissing = new FallbackTextPolicy { Text = "unknown" },
        };
        var editor = Editor(new DesignTextContent { Separator = " / ", Segments = [binding] });
        await WithViewAsync(editor, async view => {
            var selector = view.FindControl<ComboBox>("GalleryTextContentSelector")!;
            var input = view.FindControl<TextBox>("GalleryCustomTextInput")!;
            Assert.Same(selector, Assert.Single(view.GetVisualDescendants().OfType<ComboBox>(), control =>
                control.IsVisible && control.GetVisualAncestors().TakeWhile(parent => !ReferenceEquals(parent, view))
                    .OfType<Control>().All(parent => parent.IsVisible)));
            Assert.False(editor.IsDirty);
            Assert.Equal(0, editor.InputRevision);
            Assert.Equal("metadata:camera.model", Assert.IsType<GalleryFieldOption>(selector.SelectedItem).Value);
            Assert.False(input.IsVisible);
            Assert.False(editor.ShowModeSelector);
            Assert.Equal(editor.MetadataOptions.Select(option => option.Label),
                editor.ContentOptions.Where(option => option.Value.StartsWith("metadata:", StringComparison.Ordinal)).Select(option => option.Label));

            await SelectAsync(selector, editor, "metadata:lens.model");
            Assert.Equal("metadata", editor.SelectedMode.Value);
            Assert.Equal("lens.model", editor.MetadataField);
            var captured = Capture(editor);
            Assert.Equal(" / ", captured.Separator);
            Assert.Equal(binding with { Field = "lens.model" }, Assert.IsType<MetadataBinding>(Assert.Single(captured.Segments)));
            editor.AcceptCommittedValue(editor.Capture().Value);
            Assert.False(editor.IsDirty);
            Assert.Equal("metadata:lens.model", Assert.IsType<GalleryFieldOption>(selector.SelectedItem).Value);

            await SelectAsync(selector, editor, "literal");
            Assert.True(input.IsVisible);
            input.SetCurrentValue(TextBox.TextProperty, "My caption");
            Assert.Equal("My caption", Assert.IsType<LiteralSegment>(Assert.Single(Capture(editor).Segments)).Value);

            await SelectAsync(selector, editor, "metadata:camera.model");
            Assert.False(input.IsVisible);
            Assert.Equal(binding, Assert.IsType<MetadataBinding>(Assert.Single(Capture(editor).Segments)));
        });
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Structured_content_opens_without_edits_and_keeps_its_original_segment_editor(bool multipleSegments) => AvaloniaTestRuntime.RunAsync(async () => {
        var binding = new MetadataBinding {
            Field = "capture.dateTimeOriginal", Prefix = "[", Suffix = "]", Formatter = new DateTimeFormatter { Format = "yyyy/MM" },
            OnMissing = new FallbackTextPolicy { Text = "unknown" },
        };
        var content = new DesignTextContent {
            Separator = " · ", Segments = multipleSegments ? [new LiteralSegment { Value = "Taken" }, binding] : [binding],
        };
        var editor = Editor(content);
        await WithViewAsync(editor, async view => {
            var selector = view.FindControl<ComboBox>("GalleryTextContentSelector")!;
            Assert.Equal("original", Assert.IsType<GalleryFieldOption>(selector.SelectedItem).Value);
            Assert.True(Assert.Single(view.GetVisualDescendants().OfType<Expander>()).IsVisible);
            Assert.False(editor.IsDirty);
            Assert.Equal(0, editor.InputRevision);
            Assert.Same(content, Capture(editor));

            await SelectAsync(selector, editor, "metadata:camera.model");
            await SelectAsync(selector, editor, "original");
            Assert.False(editor.IsDirty);
            Assert.Same(content, Capture(editor));

            var segments = editor.TypedEditor.Find("Segments")!;
            segments.Children[multipleSegments ? 1 : 0].Find("Prefix")!.TextValue = "Date: ";
            var captured = Capture(editor);
            var edited = Assert.IsType<MetadataBinding>(captured.Segments[multipleSegments ? 1 : 0]);
            Assert.Equal("Date: ", edited.Prefix);
            Assert.Equal("]", edited.Suffix);
            Assert.Equal("yyyy/MM", Assert.IsType<DateTimeFormatter>(edited.Formatter).Format);
            Assert.Equal("unknown", Assert.IsType<FallbackTextPolicy>(edited.OnMissing).Text);
            Assert.Equal(content.Separator, captured.Separator);
            Assert.Equal(content.Segments.Length, captured.Segments.Length);
            Assert.Equal("[", binding.Prefix);
        });
    });

    [Fact]
    public Task Buffer_restore_and_editor_rebinding_refresh_selection_and_readonly_content_stays_unchanged() => AvaloniaTestRuntime.RunAsync(async () => {
        var initial = new DesignTextContent { Segments = [new MetadataBinding { Field = "camera.model" }] };
        var editor = Editor(initial);
        editor.SelectedContentOption = editor.ContentOptions.Single(option => option.Value == "literal");
        editor.LiteralText = "Pending caption";
        var buffer = editor.CaptureInputBuffer();
        editor.SelectedContentOption = editor.ContentOptions.Single(option => option.Value == "metadata:camera.model");
        await WithViewAsync(editor, async view => {
            var selector = view.FindControl<ComboBox>("GalleryTextContentSelector")!;
            editor.RestoreInputBuffer(buffer);
            await DrainBindingsAsync();
            Assert.Equal("literal", Assert.IsType<GalleryFieldOption>(selector.SelectedItem).Value);
            Assert.Equal("Pending caption", view.FindControl<TextBox>("GalleryCustomTextInput")!.Text);

            var restored = Editor(new DesignTextContent { Segments = [new MetadataBinding { Field = "lens.model" }] });
            // A choice still queued for the old field must not edit either field after rebinding.
            selector.SetCurrentValue(ComboBox.SelectedItemProperty, editor.ContentOptions.Single(option => option.Value == "metadata:camera.model"));
            view.DataContext = restored;
            await DrainBindingsAsync();
            Assert.Equal("metadata:lens.model", Assert.IsType<GalleryFieldOption>(selector.SelectedItem).Value);
            Assert.False(restored.IsDirty);
            Assert.Equal(0, restored.InputRevision);
            Assert.Equal("", restored.LiteralText);
            Assert.Equal("literal", editor.SelectedContentOption!.Value);
            Assert.False(view.FindControl<TextBox>("GalleryCustomTextInput")!.IsVisible);

            var readOnly = Editor(initial, CapabilityMode.Readonly);
            view.DataContext = readOnly;
            await DrainBindingsAsync();
            Assert.False(selector.IsEffectivelyEnabled);
            await SelectAsync(selector, readOnly, "literal");
            Assert.Equal("metadata:camera.model", readOnly.SelectedContentOption!.Value);
            Assert.False(readOnly.IsDirty);
            Assert.Equal(0, readOnly.InputRevision);
            Assert.Equal("Pending caption", editor.LiteralText);
        });
    });

    private static async Task SelectAsync(ComboBox selector, GalleryFieldEditorViewModel editor, string value) {
        selector.SetCurrentValue(ComboBox.SelectedItemProperty, editor.ContentOptions.Single(option => option.Value == value));
        await DrainBindingsAsync();
    }

    private static async Task DrainBindingsAsync() =>
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

    private static DesignTextContent Capture(GalleryFieldEditorViewModel editor) =>
        Assert.IsType<GalleryValue<DesignTextContent>>(editor.Capture().Value).Value;

    private static GalleryFieldEditorViewModel Editor(DesignTextContent content, CapabilityMode mode = CapabilityMode.Editable) {
        var rule = new CapabilityRule { Target = new TemplateCapabilityTarget(), Property = "text.content", Mode = mode };
        return new(new(rule.Target, rule), new GalleryValue<DesignTextContent>(content), _ => Task.CompletedTask,
            _ => Task.CompletedTask, new LocalizationService("en-US", preferencePath: null));
    }

    private static async Task WithViewAsync(GalleryFieldEditorViewModel editor, Func<GalleryFieldEditorView, Task> check) {
        var view = new GalleryFieldEditorView { DataContext = editor };
        var window = new Window { Content = view };
        try {
            window.Measure(new Size(420, 900));
            window.Arrange(new Rect(0, 0, 420, 900));
            window.UpdateLayout();
            await DrainBindingsAsync();
            await check(view);
        } finally {
            view.DataContext = null;
            window.Close();
        }
    }
}
