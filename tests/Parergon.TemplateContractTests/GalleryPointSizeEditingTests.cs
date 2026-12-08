using System.Globalization;
using System.Text.Json;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryPointSizeEditingTests
{
    [Fact]
    public void Reading_du_as_points_uses_the_photo_output_context_without_creating_an_edit()
    {
        using var session  = Create();
        var       revision = session.Field.InputRevision;
        Assert.True(session.Card.CanEditFontSize);
        Assert.Equal("25", session.Card.FontSizeText);
        Assert.Equal(revision, session.Field.InputRevision);
        Assert.False(session.Field.IsDirty);
        AssertSize(session.Field, 26);
    }

    [Fact]
    public void Point_input_is_stored_as_the_equivalent_du_value()
    {
        using var session = Create();
        Assert.False(session.Field.IsDirty);
        session.Card.FontSizeText = "25";
        Assert.Equal("25", session.Card.FontSizeText);
        Assert.True(session.Field.IsDirty);
        AssertSize(session.Field, 26.041666666666668);
    }

    [Fact]
    public void Partial_and_invalid_text_is_preserved_and_repeated_commits_do_not_accumulate_conversion_error()
    {
        using var session = Create();
        foreach (var invalid in new[] { "-", "unfinished", "" })
        {
            session.Card.FontSizeText = invalid;
            Assert.Equal(invalid, session.Card.FontSizeText);
            Assert.True(session.Field.IsDirty);
            Assert.Throws<InvalidOperationException>(() => session.Field.Capture());
        }

        foreach (var text in new[] { "25", "12.", "24.96", "25", "24.96" })
        {
            session.Card.FontSizeText = text;
            var value = session.Field.Capture().Value;
            Assert.True(GalleryFontSizeInputPolicy.TryNormalize(text, out var normalized));
            var expected = double.Parse(normalized, CultureInfo.InvariantCulture) * 300d / 72 / 4;
            AssertSize(session.Field, expected);
            session.Field.AcceptCommittedValue(value);
            Assert.False(session.Field.IsDirty);
            Assert.Equal(normalized, session.Card.FontSizeText);
            AssertSize(session.Field, expected);
        }
    }

    [Theory]
    [InlineData("12.")]
    [InlineData("-")]
    public void A_rebound_card_restores_the_original_point_input_and_its_validation_intent(string text)
    {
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
        if (text == "-")
        {
            Assert.Throws<InvalidOperationException>(() => rebound.Capture());
        }
        else
        {
            AssertSize(rebound, 12.5);
        }
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("inherit")]
    public void Missing_and_inherited_sizes_display_the_effective_parent_in_points_without_creating_an_override(
        string declaration)
    {
        using var session  = Create(declaration: declaration);
        var       revision = session.Field.InputRevision;
        Assert.Equal("25", session.Card.FontSizeText);
        Assert.Equal(revision, session.Field.InputRevision);
        Assert.False(session.Field.IsDirty);
        if (declaration == "missing")
        {
            Assert.Throws<InvalidOperationException>(() => session.Field.Capture());
        }
        else
        {
            Assert.IsType<GalleryInheritValue>(session.Field.Capture().Value);
        }

        session.Card.FontSizeText = "25";
        AssertSize(session.Field, 26.041666666666668);
    }

    [Fact]
    public void A_readonly_size_or_missing_conversion_context_cannot_be_changed_by_the_point_adapter()
    {
        using var session = Create(mode: CapabilityMode.Readonly);
        Assert.False(session.Card.CanEditFontSize);
        Assert.Equal("25", session.Card.FontSizeText);
        var before = session.Field.CaptureInputBuffer();
        session.Card.FontSizeText = "25";
        Assert.Equal(before, session.Field.CaptureInputBuffer());
        Assert.False(session.Field.IsDirty);

        using var editable       = Create();
        using var noContext      = Card(editable.Field, editable.Definition, null);
        var       editableBefore = editable.Field.CaptureInputBuffer();
        Assert.False(noContext.CanEditFontSize);
        noContext.FontSizeText = "25";
        Assert.Equal(editableBefore, editable.Field.CaptureInputBuffer());
    }

    [Fact]
    public void A_new_photo_context_changes_only_the_points_shown_for_the_same_du_value()
    {
        using var session = Create();
        using var larger  = Card(session.Field, session.Definition, Context(8000));
        Assert.Equal("25", session.Card.FontSizeText);
        Assert.Equal("48", larger.FontSizeText);
        Assert.False(session.Field.IsDirty);
        AssertSize(session.Field, 26);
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
    public void Normalized_point_values_are_the_only_values_written_to_design_units(string input, string expected)
    {
        using var session = Create();
        session.Card.FontSizeText = input;
        Assert.Equal(expected, session.Card.FontSizeText);
        var points = double.Parse(expected, CultureInfo.InvariantCulture);
        AssertSize(session.Field, GalleryFontSizeConverter.FromPoints(points, Context(4000)));
        session.Field.AcceptCommittedValue(session.Field.Capture().Value);
        Assert.Equal(expected, session.Card.FontSizeText);
        Assert.False(session.Field.IsDirty);
    }

    private static void AssertSize(GalleryFieldEditorViewModel field, double expected)
    {
        var size = Assert.IsType<GalleryValue<DesignFontSize>>(field.Capture().Value).Value;
        Assert.Equal(expected, size.Value, 10);
    }

    private static ContainerOutputContext Context(int longEdge) => new(
        new RasterImageSize(longEdge, longEdge / 2), new RasterImageSize(longEdge, longEdge / 2), 300);

    private static GalleryObjectCardViewModel Card(GalleryFieldEditorViewModel field, TemplateDefinition definition,
        ContainerOutputContext? context) =>
        new([field], [field], definition, null, LocalizationService.English, outputContext: context)
        {
            FontSizeUnit = FontSizeUnit.Pt
        };

    private static GalleryFieldEditorViewModel Editor(CapabilityTarget target, CapabilityRule rule,
        GalleryOverrideValue value,
        TemplateDefinition definition) => new(new(target, rule), value, _ => Task.CompletedTask,
        _ => Task.CompletedTask,
        LocalizationService.English, definition: definition);

    private static Session Create(DesignFontSize? size = null, string declaration = "explicit",
        CapabilityMode mode = CapabilityMode.Editable, ContainerOutputContext? outputContext = null)
    {
        size ??= new() { Value = 26 };
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var bar    = source.InfoBars[0];
        var root   = (ContainerNode)bar.Root;
        var text   = (TextNode)root.Children[0].Node;
        var style = declaration switch
        {
            "missing" => new TextStyle(),
            "inherit" => new TextStyle { FontSize = StyleValue<DesignFontSize>.Inherited() },
            _ => new TextStyle { FontSize         = StyleValue<DesignFontSize>.Explicit(size) },
        };
        text = text with { TextStyle = style };
        var definition = source with
        {
            RootTextStyle =
            source.RootTextStyle with { FontSize = StyleValue<DesignFontSize>.Explicit(new() { Value = 26 }) },
            InfoBars =
            [
                bar with
                {
                    Root = root with
                    {
                        Children = root.Children.SetItem(0, root.Children[0] with { Node = text })
                    }
                }
            ],
        };
        var target = new NodeCapabilityTarget { NodeId = text.NodeId };
        var rule   = new CapabilityRule { Target       = target, Property = "text.fontSize", Mode = mode };
        GalleryOverrideValue current = declaration switch
        {
            "missing" => new GalleryMissingValue(),
            "inherit" => new GalleryInheritValue(),
            _ => new GalleryValue<DesignFontSize>(size),
        };
        var field = Editor(target, rule, current, definition);
        return new(target, rule, definition, field, Card(field, definition, outputContext ?? Context(4000)));
    }

    private sealed record Session(
        CapabilityTarget Target,
        CapabilityRule Rule,
        TemplateDefinition Definition,
        GalleryFieldEditorViewModel Field,
        GalleryObjectCardViewModel Card) : IDisposable
    {
        public void Dispose() => Card.Dispose();
    }
}
