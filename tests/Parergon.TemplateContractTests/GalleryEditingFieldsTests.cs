using System.Collections.Immutable;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryEditingFieldsTests
{
    [Fact]
    public void Structured_segments_keep_formatter_and_policy_while_chips_reorder_and_change_the_separator()
    {
        var content = new DesignTextContent
        {
            Separator = " · ",
            Segments =
            [
                new LiteralSegment { Value = "Taken" }, new MetadataBinding
                {
                    Field     = "camera.model",
                    Prefix    = "[",
                    Suffix    = "]",
                    Formatter = new DateTimeFormatter { Format = "yyyy/MM" },
                    OnMissing = new FallbackTextPolicy { Text  = "unknown" },
                },
            ]
        };
        var editor = Editor("text.content", new GalleryValue<DesignTextContent>(content));
        Assert.True(editor.IsComplexText);
        Assert.Equal(2, editor.TextChips.Count);
        editor.SelectedTextSeparator = editor.TextSeparatorOptions.Single(option => option.Glyph == "/");
        editor.MoveChip(editor.TextChips[1], 0);

        var captured = Assert.IsType<GalleryValue<DesignTextContent>>(editor.Capture().Value).Value;
        Assert.Equal(" / ", captured.Separator);
        var binding = Assert.IsType<MetadataBinding>(captured.Segments[0]);
        Assert.Equal("[", binding.Prefix);
        Assert.Equal("]", binding.Suffix);
        Assert.Equal("yyyy/MM", Assert.IsType<DateTimeFormatter>(binding.Formatter).Format);
        Assert.Equal("unknown", Assert.IsType<FallbackTextPolicy>(binding.OnMissing).Text);
        Assert.IsType<LiteralSegment>(captured.Segments[1]);
        Assert.Equal(" · ", content.Separator);
        Assert.IsType<LiteralSegment>(content.Segments[0]);
        Assert.Equal("yyyy/MM",
            Assert.IsType<DateTimeFormatter>(Assert.IsType<MetadataBinding>(content.Segments[1]).Formatter).Format);
    }

    public static IEnumerable<object[]> TypedValues()
    {
        yield return ["text.font.weight", new GalleryValue<int>(600)];
        yield return ["text.font.slant", new GalleryValue<FontSlant>(FontSlant.Italic)];
        yield return ["text.font.fallbackFamilyIds", new GalleryValue<ImmutableArray<string>>(["montserrat"])];
        yield return ["text.foreground", new GalleryValue<ForegroundSpec>(new SolidForeground { Color = "#FF336699" })];
        yield return ["container.padding", new GalleryValue<Insets>(new() { Left                      = 12, Top = 8 })];
        yield return
            ["container.background", new GalleryValue<BackgroundSpec>(new SolidBackground { Color = "#FFEEEEEE" })];
        yield return ["container.border", new GalleryValue<ContainerBorder>(new() { Foreground = new SolidForeground { Color = "#FF112233" }, Width = 3 })];
        yield return
        [
            "placement.thickness",
            new GalleryValue<AxisSize>(
                new FixedAxisSize { Value = new RelativeLength(.1, LengthReference.PhotoHeight) })
        ];
        yield return ["placement.anchor", new GalleryValue<OverlayAnchor>(OverlayAnchor.BottomRight)];
        yield return
        [
            "placement.offset",
            new GalleryValue<DesignOffset>(new()
            {
                X = new AbsoluteLength(5), Y = new RelativeLength(.2, LengthReference.PhotoWidth)
            })
        ];
        yield return ["placement.reference", new GalleryValue<OverlayReference>(new CanvasOverlayReference())];
        yield return ["placement.clip", new GalleryValue<OverlayClip>(OverlayClip.Reference)];
        yield return
            ["formatting.onMissing", new GalleryValue<MissingValuePolicy>(new FallbackTextPolicy { Text = "missing" })];
    }

    [Theory]
    [MemberData(nameof(TypedValues))]
    public void Fixed_catalog_typed_values_round_trip_without_json_input(string property, GalleryOverrideValue value)
    {
        var editor = Editor(property, value);
        Assert.True(editor.IsSupported);
        Assert.True(editor.UsesTypedEditor);
        Assert.False(editor.IsDirty);
        var captured = editor.Capture();
        Assert.Equal(JsonSerializer.Serialize(value, value.GetType(), TemplateDocumentSerializer.Options),
            JsonSerializer.Serialize(captured.Value, captured.Value.GetType(), TemplateDocumentSerializer.Options));
        // The UI model exposes kind selectors, typed leaves and arrays rather than a JSON text buffer.
        Assert.NotNull(editor.TypedEditor);
        Assert.False(editor.TypedEditor.IsText && property != "text.font.weight");

        var original = JsonSerializer.Serialize(value, value.GetType(), TemplateDocumentSerializer.Options);
        var tree     = editor.TypedEditor;
        switch (property)
        {
            case "text.font.weight":
                tree.TextValue = "700";
                break;
            case "text.font.slant":
                Choose(tree, nameof(FontSlant.Normal));
                break;
            case "text.font.fallbackFamilyIds":
                tree.AddItemCommand.Execute(null);
                tree.Children[1].TextValue = "pingfang-sc";
                break;
            case "text.foreground":
                Choose(tree, nameof(AutoContrastForeground));
                Choose(tree.Find("Reference")!, nameof(ContrastReference.PlacementBackground));
                break;
            case "container.padding":
                tree.Find("Left")!.TextValue = "21";
                break;
            case "container.background":
                Choose(tree, nameof(BlurredPhotoBackground));
                tree.Find("Blur")!.TextValue = "20";
                break;
            case "container.border":
                tree.Find("Width")!.TextValue = "4";
                break;
            case "placement.thickness":
                Choose(tree, nameof(ContentAxisSize));
                tree.Find("Min", "Value")!.TextValue = "12";
                break;
            case "placement.anchor":
                Choose(tree, nameof(OverlayAnchor.TopLeft));
                break;
            case "placement.offset":
                Choose(tree.Find("X")!, nameof(RelativeLength));
                tree.Find("X", "Ratio")!.TextValue = "0.3";
                Choose(tree.Find("X", "Reference")!, nameof(LengthReference.PhotoHeight));
                break;
            case "placement.reference":
                Choose(tree, nameof(PhotoOverlayReference));
                break;
            case "placement.clip":
                Choose(tree, nameof(OverlayClip.Canvas));
                break;
            case "formatting.onMissing":
                Choose(tree, nameof(HideNodePolicy));
                break;
            default:
                throw new InvalidOperationException("No mutation scenario for " + property);
        }

        Assert.True(editor.IsDirty);
        var edited = editor.Capture().Value;
        Assert.NotEqual(original,
            JsonSerializer.Serialize(edited, edited.GetType(), TemplateDocumentSerializer.Options));
        Assert.Equal(original, JsonSerializer.Serialize(value, value.GetType(), TemplateDocumentSerializer.Options));
        switch (property)
        {
            case "text.font.weight":
                Assert.Equal(700, Assert.IsType<GalleryValue<int>>(edited).Value);
                break;
            case "text.font.slant":
                Assert.Equal(FontSlant.Normal, Assert.IsType<GalleryValue<FontSlant>>(edited).Value);
                break;
            case "text.font.fallbackFamilyIds":
                Assert.Equal(["montserrat", "pingfang-sc"],
                    Assert.IsType<GalleryValue<ImmutableArray<string>>>(edited).Value);
                break;
            case "text.foreground":
                Assert.Equal(ContrastReference.PlacementBackground,
                    Assert.IsType<AutoContrastForeground>(Assert.IsType<GalleryValue<ForegroundSpec>>(edited).Value)
                        .Reference);
                break;
            case "container.padding":
                var padding = Assert.IsType<GalleryValue<Insets>>(edited).Value;
                Assert.Equal(21, padding.Left);
                Assert.Equal(8, padding.Top);
                break;
            case "container.background":
                Assert.Equal(20,
                    Assert.IsType<BlurredPhotoBackground>(Assert.IsType<GalleryValue<BackgroundSpec>>(edited).Value)
                        .Blur);
                break;
            case "container.border":
                var border = Assert.IsType<GalleryValue<ContainerBorder>>(edited).Value;
                Assert.Equal(4, border.Width);
                Assert.Equal("#FF112233", Assert.IsType<SolidForeground>(border.Foreground).Color);
                break;
            case "placement.thickness":
                Assert.Equal(12,
                    Assert.IsType<AbsoluteLength>(Assert
                        .IsType<ContentAxisSize>(Assert.IsType<GalleryValue<AxisSize>>(edited).Value).Min).Value);
                break;
            case "placement.anchor":
                Assert.Equal(OverlayAnchor.TopLeft, Assert.IsType<GalleryValue<OverlayAnchor>>(edited).Value);
                break;
            case "placement.offset":
                var offset = Assert.IsType<GalleryValue<DesignOffset>>(edited).Value;
                Assert.Equal(new RelativeLength(.3, LengthReference.PhotoHeight), offset.X);
                Assert.Equal(new RelativeLength(.2, LengthReference.PhotoWidth), offset.Y);
                break;
            case "placement.reference":
                Assert.IsType<PhotoOverlayReference>(Assert.IsType<GalleryValue<OverlayReference>>(edited).Value);
                break;
            case "placement.clip":
                Assert.Equal(OverlayClip.Canvas, Assert.IsType<GalleryValue<OverlayClip>>(edited).Value);
                break;
            case "formatting.onMissing":
                Assert.IsType<HideNodePolicy>(Assert.IsType<GalleryValue<MissingValuePolicy>>(edited).Value);
                break;
        }
    }

    [Fact]
    public Task Actual_controls_commit_typed_number_enum_and_inherit_inputs_to_the_field_buffer() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var original = new Insets { Left = 12, Top = 8 };
            var padding  = Editor("container.padding", new GalleryValue<Insets>(original));
            WithView(padding, view =>
            {
                var left = padding.TypedEditor.Find("Left")!;
                var input = Assert.Single(view.GetVisualDescendants().OfType<TextBox>(),
                    control => ReferenceEquals(control.DataContext, left));
                input.SetCurrentValue(TextBox.TextProperty, "27");
                Assert.Equal("27", left.TextValue);
                var value = Assert.IsType<GalleryValue<Insets>>(padding.Capture().Value).Value;
                Assert.Equal(27, value.Left);
                Assert.Equal(8, value.Top);
                Assert.Equal(12, original.Left);
                Assert.Null(view.FindControl<CheckBox>("GalleryFieldSelectionToggle"));
            });

            var anchor = Editor("placement.anchor", new GalleryValue<OverlayAnchor>(OverlayAnchor.BottomRight));
            WithView(anchor, view =>
            {
                var selector = Assert.Single(view.GetVisualDescendants().OfType<ComboBox>(),
                    control => ReferenceEquals(control.DataContext, anchor.TypedEditor));
                selector.SetCurrentValue(ComboBox.SelectedItemProperty,
                    anchor.TypedEditor.Options.Single(option => option.Value == nameof(OverlayAnchor.TopLeft)));
                Assert.Equal(OverlayAnchor.TopLeft,
                    Assert.IsType<GalleryValue<OverlayAnchor>>(anchor.Capture().Value).Value);
            });

            var missing = Editor("text.font.weight", new GalleryMissingValue());
            WithView(missing, view =>
            {
                var specify = view.FindControl<CheckBox>("GalleryFieldSpecifyValueToggle")!;
                Assert.False(missing.CanEditTypedValue);
                specify.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                Assert.True(missing.UseTypedValue);
                Assert.True(missing.CanEditTypedValue);
                var input = Assert.Single(view.GetVisualDescendants().OfType<TextBox>(),
                    control => ReferenceEquals(control.DataContext, missing.TypedEditor));
                input.SetCurrentValue(TextBox.TextProperty, "700");
                Assert.Equal(700, Assert.IsType<GalleryValue<int>>(missing.Capture().Value).Value);
                var inherit = Assert.Single(view.GetVisualDescendants().OfType<CheckBox>(), control =>
                    ReferenceEquals(control.DataContext, missing.TypedEditor) &&
                    control.Name == "PropertyInheritToggle");
                inherit.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                Assert.IsType<GalleryInheritValue>(missing.Capture().Value);
                specify.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                Assert.False(missing.IsDirty);
            });

            var fonts = new FontRegistry();
            var families = new[]
            {
                Editor("text.font.familyId", new GalleryMissingValue(), fonts: fonts),
                Editor("text.font.familyId", new GalleryInheritValue(), fonts: fonts),
                Editor("text.font.familyId", new GalleryValue<string>("montserrat"), fonts: fonts),
            };
            foreach (var family in families)
            {
                family.EffectiveStyleSummary = "montserrat";
                var revision = family.InputRevision;
                WithView(family, view =>
                {
                    Assert.False(family.IsDirty);
                    Assert.Equal(revision, family.InputRevision);
                    Assert.Null(view.FindControl<CheckBox>("GalleryFieldSelectionToggle"));
                    Assert.False(view.FindControl<CheckBox>("GalleryFieldSpecifyValueToggle")!.IsVisible);
                    Assert.False(view.FindControl<CheckBox>("GalleryFieldSimpleStyleInheritToggle")!.IsVisible);
                    var selector = view.FindControl<ComboBox>("GalleryFontFamilySelector")!;
                    Assert.True(selector.IsEffectivelyEnabled);
                    var alternate = family.FontFamilyOptions.First(option => option.Value != "montserrat");
                    selector.SetCurrentValue(ComboBox.SelectedItemProperty, alternate);
                    Assert.Equal(alternate.Value, Assert.IsType<GalleryValue<string>>(family.Capture().Value).Value);
                    Assert.True(family.IsDirty);
                });
            }

            var readOnlyFamily =
                Editor(
                    new CapabilityRule
                    {
                        Target   = new TemplateCapabilityTarget(),
                        Property = "text.font.familyId",
                        Mode     = CapabilityMode.Readonly,
                    }, new GalleryValue<string>("montserrat"), fonts: fonts);
            WithView(readOnlyFamily, view =>
            {
                var selector = view.FindControl<ComboBox>("GalleryFontFamilySelector")!;
                Assert.False(selector.IsEffectivelyEnabled);
                selector.SetCurrentValue(ComboBox.SelectedItemProperty,
                    readOnlyFamily.FontFamilyOptions.First(option => option.Value != "montserrat"));
                Assert.False(readOnlyFamily.IsDirty);
                Assert.Equal("montserrat", readOnlyFamily.SelectedFontFamily!.Value);
            });
        });

    [Fact]
    public Task Restored_pending_selector_buffers_update_the_actual_combo_boxes() => AvaloniaTestRuntime.RunAsync(() =>
    {
        var metadata = Editor("text.content",
            new GalleryValue<DesignTextContent>(new() { Segments = [new MetadataBinding { Field = "camera.model" }] }));
        metadata.MetadataField = "lens.model";
        var metadataBuffer = metadata.CaptureInputBuffer();
        metadata.MetadataField = "camera.model";
        WithView(metadata, view =>
        {
            string? Chip() =>
                (Assert.Single(GalleryTextContentSelectorTests.Chips(view)).DataContext as GalleryTextChip)?.Field;

            Assert.Equal("camera.model", Chip());
            metadata.RestoreInputBuffer(metadataBuffer);
            Assert.Equal("lens.model", Chip());
        });

        var logos = new LogoRegistry();
        var logoIds = logos.Resources.Where(resource => resource.IsAvailable).Select(resource => resource.Id).Take(2)
            .ToArray();
        Assert.Equal(2, logoIds.Length);
        var logo = Editor("graphic.source",
            new GalleryValue<LogoSourceSpec>(new RegisteredLogoSource { AssetId = logoIds[0] }), logos: logos);
        logo.AssetId = logoIds[1];
        var logoBuffer = logo.CaptureInputBuffer();
        logo.AssetId = logoIds[0];
        WithView(logo, view =>
        {
            var selector = Selector(view, logoIds[0]);
            Assert.Equal(logoIds[0], Assert.IsType<GalleryFieldOption>(selector.SelectedItem).Value);
            logo.RestoreInputBuffer(logoBuffer);
            Assert.Equal(logoIds[1], Assert.IsType<GalleryFieldOption>(selector.SelectedItem).Value);
        });

        var family    = Editor("text.font.familyId", new GalleryValue<string>("montserrat"), fonts: new FontRegistry());
        var alternate = family.FontFamilyOptions.First(option => option.Value != "montserrat").Value;
        family.StringValue = alternate;
        var familyBuffer = family.CaptureInputBuffer();
        family.StringValue = "montserrat";
        WithView(family, view =>
        {
            var selector = Selector(view, "montserrat");
            Assert.Equal("montserrat", Assert.IsType<GalleryFieldOption>(selector.SelectedItem).Value);
            family.RestoreInputBuffer(familyBuffer);
            Assert.Equal(alternate, Assert.IsType<GalleryFieldOption>(selector.SelectedItem).Value);
            family.StringValue = "montserrat";
            Assert.Equal("montserrat", Assert.IsType<GalleryFieldOption>(selector.SelectedItem).Value);
        });
    });

    private static ComboBox Selector(GalleryFieldEditorView view, string value) => Assert.Single(
        view.GetVisualDescendants().OfType<ComboBox>(),
        control => control.ItemsSource is IEnumerable<GalleryFieldOption> options &&
                   options.Any(option => option.Value == value));

    [Fact]
    public Task A_card_separator_field_hides_its_view_when_it_has_no_spacing() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var editor = Editor("stack.separator", new GalleryMissingValue());
            editor.IsCardSeparatorVisible = false;
            WithView(editor, view =>
            {
                var root = view.FindControl<Border>("GalleryFieldEditorRoot");
                Assert.NotNull(root);
                Assert.False(root!.IsVisible);
                editor.IsCardSeparatorVisible = true;
                Assert.True(root.IsVisible);
            });
            await Task.CompletedTask;
        });

    private static void WithView(GalleryFieldEditorViewModel editor, Action<GalleryFieldEditorView> check)
    {
        editor.TypedEditor.IsExpanded = true;
        var view   = new GalleryFieldEditorView { DataContext = editor };
        var window = new Window { Content                     = view };
        try
        {
            window.Measure(new Size(420, 900));
            window.Arrange(new Rect(0, 0, 420, 900));
            window.UpdateLayout();
            check(view);
        }
        finally
        {
            view.DataContext = null;
            window.Close();
        }
    }

    private static void Choose(StudioPropertyEditorViewModel editor, string value) =>
        editor.SelectedOption = editor.Options.Single(option => option.Value == value);

    [Fact]
    public void Missing_inherit_explicit_and_restricted_values_keep_distinct_intents()
    {
        var missing = Editor("text.font.weight", new GalleryMissingValue());
        Assert.False(missing.IsDirty);
        missing.UseTypedValue = true;
        Assert.Equal(400, Assert.IsType<GalleryValue<int>>(missing.Capture().Value).Value);
        missing.TypedEditor.IsInherited = true;
        Assert.IsType<GalleryInheritValue>(missing.Capture().Value);
        missing.TypedEditor.IsInherited = false;
        missing.TypedEditor.TextValue   = "600.5";
        Assert.Throws<InvalidOperationException>(() => missing.Capture());
        Assert.Equal("600.5", missing.TypedEditor.TextValue);

        var rule = new CapabilityRule
        {
            Target        = new TemplateCapabilityTarget(),
            Property      = "text.font.weight",
            Mode          = CapabilityMode.Editable,
            Range         = new NumericRange { Min = 400, Max = 700 },
            AllowedValues = [JsonSerializer.SerializeToElement(400), JsonSerializer.SerializeToElement(700)]
        };
        var restricted = Editor(rule, new GalleryValue<int>(400));
        restricted.TypedEditor.TextValue = "600";
        Assert.Throws<InvalidOperationException>(() => restricted.Capture());
        restricted.TypedEditor.TextValue = "900";
        Assert.Throws<InvalidOperationException>(() => restricted.Capture());
        restricted.TypedEditor.TextValue = "700";
        Assert.Equal(700, Assert.IsType<GalleryValue<int>>(restricted.Capture().Value).Value);
    }

    private static GalleryFieldEditorViewModel Editor(string property, GalleryOverrideValue value,
        LogoRegistry? logos = null, FontRegistry? fonts = null) => Editor(
        new CapabilityRule
        {
            Target = new TemplateCapabilityTarget(), Property = property, Mode = CapabilityMode.Editable
        }, value, logos, fonts);

    private static GalleryFieldEditorViewModel Editor(CapabilityRule rule, GalleryOverrideValue value,
        LogoRegistry? logos = null, FontRegistry? fonts = null) => new(new(rule.Target, rule),
        value, _ => Task.CompletedTask, _ => Task.CompletedTask, new LocalizationService("en-US", preferencePath: null),
        logos: logos, fonts: fonts);
}
