using System.Globalization;
using System.Text.Json;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryPointSizeEditingTests {
    [Fact]
    public void Reading_du_as_points_uses_the_photo_output_context_without_creating_an_edit() {
        using var session = Create();
        var revision = session.Field.InputRevision;
        Assert.True(session.Card.CanEditFontSize);
        Assert.Equal("25", session.Card.FontSizeText);
        Assert.Equal(revision, session.Field.InputRevision);
        Assert.False(session.Field.IsDirty);
        AssertSize(session.Field, FontSizeUnit.Du, 26);
    }

    [Theory]
    [InlineData(FontSizeUnit.Du, false, FontSizeUnit.Du, 26.041666666666668)]
    [InlineData(FontSizeUnit.Pt, false, FontSizeUnit.Du, 26.041666666666668)]
    [InlineData(FontSizeUnit.Pt, true, FontSizeUnit.Pt, 25)]
    public void Point_input_uses_du_when_allowed_and_keeps_pt_for_pt_only_capabilities(
        FontSizeUnit originalUnit, bool onlyPoints, FontSizeUnit storedUnit, double storedValue) {
        var original = new DesignFontSize { Value = originalUnit == FontSizeUnit.Du ? 26 : 24.96, Unit = originalUnit };
        using var session = Create(original, onlyPoints: onlyPoints);
        Assert.False(session.Field.IsDirty);
        session.Card.FontSizeText = "25";
        Assert.Equal("25", session.Card.FontSizeText);
        Assert.True(session.Field.IsDirty);
        AssertSize(session.Field, storedUnit, storedValue);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Point_input_is_validated_in_the_actual_storage_unit(bool onlyPoints) {
        var size = new DesignFontSize { Value = onlyPoints ? 18 : 26, Unit = onlyPoints ? FontSizeUnit.Pt : FontSizeUnit.Du };
        using var session = Create(size, onlyPoints: onlyPoints, ranges: new FontSizeRanges {
            Du = new NumericRange { Min = 1, Max = onlyPoints ? 1000 : 26 },
            Pt = new NumericRange { Min = 1, Max = onlyPoints ? 24 : 1000 },
        });
        session.Card.FontSizeText = "25.1";
        Assert.Equal("25.1", session.Card.FontSizeText);
        Assert.True(session.Field.IsDirty);
        Assert.Throws<InvalidOperationException>(() => session.Field.Capture());
        session.Card.FontSizeText = "23";
        AssertSize(session.Field, onlyPoints ? FontSizeUnit.Pt : FontSizeUnit.Du,
            onlyPoints ? 23 : 23 * 300d / 72 / 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Round_trip_noise_does_not_reject_an_exact_allowed_du_value_or_range_boundary(bool rangeBoundary) {
        var sevenDu = new DesignFontSize { Value = 7, Unit = FontSizeUnit.Du };
        using var session = Create(sevenDu, outputContext: Context(6000),
            allowedValues: rangeBoundary ? null : [sevenDu],
            ranges: rangeBoundary ? new FontSizeRanges { Du = new NumericRange { Min = 1, Max = 7 } } : null);
        session.Card.FontSizeText = "10.08";
        var captured = Assert.IsType<GalleryValue<DesignFontSize>>(session.Field.Capture().Value).Value;
        Assert.Equal(FontSizeUnit.Du, captured.Unit);
        Assert.Equal(7d, captured.Value);
    }

    [Fact]
    public void Mixed_allowed_units_preserve_the_exact_permitted_value_selected_through_points() {
        var twentyDu = new DesignFontSize { Value = 20, Unit = FontSizeUnit.Du };
        var twelvePt = new DesignFontSize { Value = 12, Unit = FontSizeUnit.Pt };
        using var session = Create(twentyDu, allowedValues: [twentyDu, twelvePt]);
        session.Card.FontSizeText = "12";
        var first = session.Field.Capture().Value;
        var points = Assert.IsType<GalleryValue<DesignFontSize>>(first).Value;
        Assert.Equal(FontSizeUnit.Pt, points.Unit);
        Assert.Equal(12d, points.Value);
        session.Field.AcceptCommittedValue(first);

        session.Card.FontSizeText = "19.2";
        var designUnits = Assert.IsType<GalleryValue<DesignFontSize>>(session.Field.Capture().Value).Value;
        Assert.Equal(FontSizeUnit.Du, designUnits.Unit);
        Assert.Equal(20d, designUnits.Value);
    }

    [Fact]
    public void Partial_and_invalid_text_is_preserved_and_repeated_commits_do_not_accumulate_conversion_error() {
        using var session = Create();
        foreach (var invalid in new[] { "-", "unfinished", "" }) {
            session.Card.FontSizeText = invalid;
            Assert.Equal(invalid, session.Card.FontSizeText);
            Assert.True(session.Field.IsDirty);
            Assert.Throws<InvalidOperationException>(() => session.Field.Capture());
        }
        foreach (var text in new[] { "25", "12.", "24.96", "25", "24.96" }) {
            session.Card.FontSizeText = text;
            var value = session.Field.Capture().Value;
            Assert.True(GalleryFontSizeInputPolicy.TryNormalize(text, out var normalized));
            var expected = double.Parse(normalized, CultureInfo.InvariantCulture) * 300d / 72 / 4;
            AssertSize(session.Field, FontSizeUnit.Du, expected);
            session.Field.AcceptCommittedValue(value);
            Assert.False(session.Field.IsDirty);
            Assert.Equal(normalized, session.Card.FontSizeText);
            AssertSize(session.Field, FontSizeUnit.Du, expected);
        }
    }

    [Theory]
    [InlineData("12.")]
    [InlineData("-")]
    public void A_rebound_card_restores_the_original_point_input_and_its_validation_intent(string text) {
        using var session = Create();
        session.Card.FontSizeText = "25";
        var committed = session.Field.Capture().Value;
        session.Field.AcceptCommittedValue(committed);
        session.Card.FontSizeText = text;
        var buffer = session.Field.CaptureInputBuffer();

        var rebound = Editor(session.Target, session.Rule, committed, session.Definition);
        rebound.RestoreInputBuffer(buffer);
        using var card = Card(rebound, session.Definition, Context(4000));
        Assert.Equal(text == "12." ? "12" : text, card.FontSizeText);
        Assert.True(rebound.IsDirty);
        if (text == "-") Assert.Throws<InvalidOperationException>(() => rebound.Capture());
        else AssertSize(rebound, FontSizeUnit.Du, 12.5);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("inherit")]
    public void Missing_and_inherited_sizes_display_the_effective_parent_in_points_without_creating_an_override(string declaration) {
        using var session = Create(declaration: declaration);
        var revision = session.Field.InputRevision;
        Assert.Equal("25", session.Card.FontSizeText);
        Assert.Equal(revision, session.Field.InputRevision);
        Assert.False(session.Field.IsDirty);
        if (declaration == "missing") Assert.Throws<InvalidOperationException>(() => session.Field.Capture());
        else Assert.IsType<GalleryInheritValue>(session.Field.Capture().Value);

        session.Card.FontSizeText = "25";
        AssertSize(session.Field, FontSizeUnit.Du, 26.041666666666668);
    }

    [Fact]
    public void A_readonly_size_or_missing_conversion_context_cannot_be_changed_by_the_point_adapter() {
        using var session = Create(mode: CapabilityMode.Readonly);
        Assert.False(session.Card.CanEditFontSize);
        Assert.Equal("25", session.Card.FontSizeText);
        var before = session.Field.CaptureInputBuffer();
        session.Card.FontSizeText = "25";
        Assert.Equal(before, session.Field.CaptureInputBuffer());
        Assert.False(session.Field.IsDirty);

        using var editable = Create();
        using var noContext = Card(editable.Field, editable.Definition, null);
        var editableBefore = editable.Field.CaptureInputBuffer();
        Assert.False(noContext.CanEditFontSize);
        noContext.FontSizeText = "25";
        Assert.Equal(editableBefore, editable.Field.CaptureInputBuffer());
    }

    [Theory]
    [InlineData(FontSizeUnit.Du, "48")]
    [InlineData(FontSizeUnit.Pt, "25")]
    public void A_new_photo_context_changes_only_the_display_of_du_declarations(FontSizeUnit unit, string largerDisplay) {
        using var session = Create(new DesignFontSize { Value = unit == FontSizeUnit.Du ? 26 : 24.96, Unit = unit });
        using var larger = Card(session.Field, session.Definition, Context(8000));
        Assert.Equal("25", session.Card.FontSizeText);
        Assert.Equal(largerDisplay, larger.FontSizeText);
        Assert.False(session.Field.IsDirty);
        AssertSize(session.Field, unit, unit == FontSizeUnit.Du ? 26 : 24.96);
    }

    [Theory]
    [InlineData("4.90000", "5")]
    [InlineData("72.222", "48")]
    [InlineData("48.222", "48")]
    [InlineData("5.05", "5.1")]
    [InlineData("11.05", "11.1")]
    [InlineData("12.0", "12")]
    [InlineData("12.44", "12.4")]
    [InlineData("12.45", "12.5")]
    public void Normalized_point_values_are_the_only_values_written_to_design_units(string input, string expected) {
        using var session = Create();
        session.Card.FontSizeText = input;
        Assert.Equal(expected, session.Card.FontSizeText);
        var points = double.Parse(expected, CultureInfo.InvariantCulture);
        AssertSize(session.Field, FontSizeUnit.Du, GalleryFontSizeConverter.FromPoints(points, FontSizeUnit.Du, Context(4000)));
        session.Field.AcceptCommittedValue(session.Field.Capture().Value);
        Assert.Equal(expected, session.Card.FontSizeText);
        Assert.False(session.Field.IsDirty);
    }

    private static void AssertSize(GalleryFieldEditorViewModel field, FontSizeUnit unit, double expected) {
        var size = Assert.IsType<GalleryValue<DesignFontSize>>(field.Capture().Value).Value;
        Assert.Equal(unit, size.Unit);
        Assert.Equal(expected, size.Value, 10);
    }

    private static ContainerOutputContext Context(int longEdge) => new(
        new RasterImageSize(longEdge, longEdge / 2), new RasterImageSize(longEdge, longEdge / 2), 300);

    private static GalleryObjectCardViewModel Card(GalleryFieldEditorViewModel field, TemplateDefinition definition,
        ContainerOutputContext? context) => new([field], [field], definition, null, LocalizationService.English, outputContext: context);

    private static GalleryFieldEditorViewModel Editor(CapabilityTarget target, CapabilityRule rule, GalleryOverrideValue value,
        TemplateDefinition definition) => new(new(target, rule), value, _ => Task.CompletedTask, _ => Task.CompletedTask,
            LocalizationService.English, definition: definition);

    private static Session Create(DesignFontSize? size = null, bool onlyPoints = false, string declaration = "explicit",
        CapabilityMode mode = CapabilityMode.Editable, FontSizeRanges? ranges = null,
        ContainerOutputContext? outputContext = null, IReadOnlyList<DesignFontSize>? allowedValues = null) {
        size ??= new() { Value = 26, Unit = FontSizeUnit.Du };
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var bar = source.InfoBars[0];
        var root = (ContainerNode)bar.Root;
        var text = (TextNode)root.Children[0].Node;
        var style = declaration switch {
            "missing" => new TextStyle(),
            "inherit" => new TextStyle { FontSize = StyleValue<DesignFontSize>.Inherited() },
            _ => new TextStyle { FontSize = StyleValue<DesignFontSize>.Explicit(size) },
        };
        text = text with { TextStyle = style };
        var definition = source with {
            RootTextStyle = source.RootTextStyle with { FontSize = StyleValue<DesignFontSize>.Explicit(new() { Value = 26, Unit = FontSizeUnit.Du }) },
            InfoBars = [bar with { Root = root with { Children = root.Children.SetItem(0, root.Children[0] with { Node = text }) } }],
        };
        var target = new NodeCapabilityTarget { NodeId = text.NodeId, PlacementId = definition.Placements[0].PlacementId };
        var rule = new CapabilityRule { Target = target, Property = "text.fontSize", Mode = mode,
            AllowedUnits = onlyPoints ? [FontSizeUnit.Pt] : [FontSizeUnit.Du, FontSizeUnit.Pt], Ranges = ranges,
            AllowedValues = allowedValues is null ? [] : [.. allowedValues.Select(value => JsonSerializer.SerializeToElement(value, TemplateDocumentSerializer.Options))],
        };
        GalleryOverrideValue current = declaration switch {
            "missing" => new GalleryMissingValue(), "inherit" => new GalleryInheritValue(), _ => new GalleryValue<DesignFontSize>(size),
        };
        var field = Editor(target, rule, current, definition);
        return new(target, rule, definition, field, Card(field, definition, outputContext ?? Context(4000)));
    }

    private sealed record Session(CapabilityTarget Target, CapabilityRule Rule, TemplateDefinition Definition,
        GalleryFieldEditorViewModel Field, GalleryObjectCardViewModel Card) : IDisposable {
        public void Dispose() => Card.Dispose();
    }
}
