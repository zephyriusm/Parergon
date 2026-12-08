using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryContinuousFieldEditingTests
{
    [Fact]
    public void Weight_can_return_to_the_original_value_after_a_live_commit_without_replacing_the_editor()
    {
        var session = Create("text.font.weight",
            new TextStyle { Font = new FontRequest { Weight = StyleValue<int>.Explicit(400) } });
        var typed = session.Editor.TypedEditor;
        SetAndCommit(session, 700);
        SetAndCommit(session, 400);
        SetAndCommit(session, 700);
        Assert.Same(typed, session.Editor.TypedEditor);
    }

    [Theory]
    [InlineData("text.font.slant")]
    [InlineData("text.align")]
    public void Enum_buttons_can_cycle_back_through_the_initial_value_and_inheritance(string property)
    {
        var style = property == "text.align"
            ? new TextStyle { Alignment = StyleValue<TextAlignment>.Explicit(TextAlignment.Left) }
            : new TextStyle { Font = new FontRequest { Slant = StyleValue<FontSlant>.Explicit(FontSlant.Normal) } };
        var session = Create(property, style);
        if (property == "text.align")
        {
            SetAndCommit(session, TextAlignment.Center);
            SetAndCommit(session, TextAlignment.Right);
            SetAndCommit(session, TextAlignment.Left);
        }
        else
        {
            SetAndCommit(session, FontSlant.Italic);
            SetAndCommit(session, FontSlant.Normal);
        }

        session.Editor.TypedEditor.IsInherited = true;
        Assert.True(session.Editor.IsDirty);
        Commit(session);
        Assert.IsType<GalleryInheritValue>(session.Editor.Capture().Value);
        if (property == "text.align")
        {
            SetAndCommit(session, TextAlignment.Right);
        }
        else
        {
            SetAndCommit(session, FontSlant.Italic);
        }
    }

    [Fact]
    public void Solid_color_can_return_to_the_original_color_after_a_live_commit()
    {
        var session = Create("text.foreground",
            new TextStyle
            {
                Foreground = StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = "#FF111111" }),
            });
        var typed = session.Editor.TypedEditor;
        foreach (var color in new[] { "#FFFF0000", "#FF111111", "#FF0000FF" })
        {
            session.Editor.SetForegroundColor(color);
            Assert.True(session.Editor.IsDirty);
            Commit(session);
            Assert.Equal(color,
                Assert.IsType<SolidForeground>(Assert
                    .IsType<GalleryValue<ForegroundSpec>>(session.Editor.Capture().Value).Value).Color);
        }

        // 支持从固定色切换回自动对比色（默认 PlacementBackground），并可再次切回固定色。
        session.Editor.SetForegroundColor("");
        Assert.True(session.Editor.IsDirty);
        Commit(session);
        var automatic = Assert.IsType<AutoContrastForeground>(
            Assert.IsType<GalleryValue<ForegroundSpec>>(session.Editor.Capture().Value).Value);
        Assert.Equal(ContrastReference.PlacementBackground, automatic.Reference);

        session.Editor.SetForegroundColor("#FF223344");
        Assert.True(session.Editor.IsDirty);
        Commit(session);
        Assert.Equal("#FF223344",
            Assert.IsType<SolidForeground>(Assert
                .IsType<GalleryValue<ForegroundSpec>>(session.Editor.Capture().Value).Value).Color);

        Assert.Same(typed, session.Editor.TypedEditor);
    }

    [Fact]
    public void Setting_empty_foreground_color_preserves_existing_photo_auto_contrast_reference()
    {
        var session = Create("text.foreground",
            new TextStyle
            {
                Foreground = StyleValue<ForegroundSpec>.Explicit(new AutoContrastForeground
                {
                    Reference = ContrastReference.Photo
                }),
            });

        session.Editor.SetForegroundColor("");
        Assert.False(session.Editor.IsDirty);
        var preserved = Assert.IsType<AutoContrastForeground>(
            Assert.IsType<GalleryValue<ForegroundSpec>>(session.Editor.Capture().Value).Value);
        Assert.Equal(ContrastReference.Photo, preserved.Reference);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("inherit")]
    [InlineData("explicit")]
    public void Font_family_keeps_its_editor_kind_and_buffer_through_explicit_and_inherited_commits(string declaration)
    {
        var style = declaration switch
        {
            "inherit" => new TextStyle { Font = new FontRequest { FamilyId = StyleValue<string>.Inherited() } },
            "explicit" => new TextStyle
            {
                Font = new FontRequest { FamilyId = StyleValue<string>.Explicit("montserrat") }
            },
            _ => null,
        };
        var session   = Create("text.font.familyId", style);
        var typed     = session.Editor.TypedEditor;
        var usesTyped = session.Editor.UsesTypedEditor;
        foreach (var family in new[] { "source-han-sans-sc", "montserrat" })
        {
            SetAndCommit(session, family);
            Assert.Equal(usesTyped, session.Editor.UsesTypedEditor);
            Assert.False(session.Editor.IsDirty);
        }

        if (session.Editor.IsSimpleStyle)
        {
            session.Editor.SimpleStyleInherit = true;
        }
        else
        {
            session.Editor.TypedEditor.IsInherited = true;
        }

        Commit(session);
        Assert.IsType<GalleryInheritValue>(session.Editor.Capture().Value);
        SetAndCommit(session, "source-han-sans-sc");
        Assert.Equal(usesTyped, session.Editor.UsesTypedEditor);
        Assert.Same(typed, session.Editor.TypedEditor);
    }

    [Fact]
    public void Structured_text_can_restore_its_original_fragment_after_a_live_commit()
    {
        var session = Create("text.content", null,
            new DesignTextContent
            {
                Segments =
                    [new LiteralSegment { Value = "Prefix" }, new MetadataBinding { Field = "camera.model" }],
                Separator = " ",
            });
        var first = session.Editor.TextChips[0];
        foreach (var text in new[] { "Edited", "Prefix", "Again" })
        {
            first.Text = text;
            Assert.True(session.Editor.IsDirty);
            Commit(session);
            var actual = Assert.IsType<GalleryValue<DesignTextContent>>(session.Editor.Capture().Value).Value;
            Assert.Equal(text, Assert.IsType<LiteralSegment>(actual.Segments[0]).Value);
            Assert.IsType<MetadataBinding>(actual.Segments[1]);
        }

        Assert.Same(first, session.Editor.TextChips[0]);
    }

    [Fact]
    public void Literal_text_updates_its_committed_baseline_without_losing_later_input()
    {
        var session = Create("text.content", null,
            new DesignTextContent { Segments = [new LiteralSegment { Value = "Original" }] });
        foreach (var text in new[] { "Changed", "Original", "Changed again" })
        {
            session.Editor.LiteralText = text;
            Assert.True(session.Editor.IsDirty);
            Commit(session);
            Assert.False(session.Editor.IsDirty);
            Assert.Equal(text, Assert.IsType<LiteralSegment>(Assert.Single(
                Assert.IsType<GalleryValue<DesignTextContent>>(session.Editor.Capture().Value).Value.Segments)).Value);
        }
    }

    [Fact]
    public void Missing_font_size_becomes_explicit_without_retaining_an_inert_template_mode()
    {
        var session = Create("text.fontSize", null);
        session.Editor.SelectedMode = session.Editor.ModeOptions.Single(option => option.Value == "explicit");
        session.Editor.FontSizeText = "30";
        Commit(session);
        Assert.DoesNotContain(session.Editor.ModeOptions, option => option.Value == "template");
        session.Editor.FontSizeText = "24";
        Assert.True(session.Editor.IsDirty);
        Commit(session);
        Assert.Equal(24, Assert.IsType<GalleryValue<DesignFontSize>>(session.Editor.Capture().Value).Value.Value);
    }

    [Fact]
    public void A_typed_font_family_buffer_survives_rebinding_after_its_missing_declaration_became_explicit()
    {
        var session = Create("text.font.familyId", null);
        SetAndCommit(session, "source-han-sans-sc");
        session.Editor.SetToolbarValue("montserrat");
        var buffer  = session.Editor.CaptureInputBuffer();
        var rebound = Rebind(session, buffer);
        Assert.True(rebound.UsesTypedEditor);
        Assert.Equal("montserrat", Assert.IsType<GalleryValue<string>>(rebound.Capture().Value).Value);
        Assert.True(rebound.IsDirty);
    }

    [Fact]
    public void A_simple_font_family_buffer_survives_rebinding_after_its_explicit_declaration_became_inherited()
    {
        var session = Create("text.font.familyId",
            new TextStyle { Font = new FontRequest { FamilyId = StyleValue<string>.Explicit("montserrat") } });
        session.Editor.SimpleStyleInherit = true;
        Commit(session);
        session.Editor.SetToolbarValue("source-han-sans-sc");
        var buffer  = session.Editor.CaptureInputBuffer();
        var rebound = Rebind(session, buffer);
        Assert.True(rebound.IsSimpleStyle);
        Assert.Equal("source-han-sans-sc", Assert.IsType<GalleryValue<string>>(rebound.Capture().Value).Value);
        Assert.True(rebound.IsDirty);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("inherit")]
    [InlineData("explicit")]
    public void An_unregistered_family_is_not_silently_replaced_by_the_previous_typed_option(string declaration)
    {
        var style = declaration switch
        {
            "inherit" => new TextStyle { Font = new FontRequest { FamilyId = StyleValue<string>.Inherited() } },
            "explicit" => new TextStyle
            {
                Font = new FontRequest { FamilyId = StyleValue<string>.Explicit("montserrat") }
            },
            _ => null,
        };
        var session = Create("text.font.familyId", style);
        Assert.NotEmpty(session.Editor.FontFamilyOptions);
        Assert.DoesNotContain(session.Editor.FontFamilyOptions, option => option.Value == "inter");
        var before = session.Editor.CaptureInputBuffer();
        Assert.False(session.Editor.AllowsToolbarValue("inter"));
        session.Editor.SetToolbarValue("inter");
        Assert.Equal(before, session.Editor.CaptureInputBuffer());
        Assert.False(session.Editor.IsDirty);
        SetAndCommit(session, "source-han-sans-sc");
    }

    [Fact]
    public void Inherited_family_display_updates_without_creating_an_edit_when_its_resolved_parent_changes()
    {
        var session = Create("text.font.familyId", null);
        session.Editor.EffectiveStyleSummary = "montserrat";
        Assert.Equal("montserrat", session.Editor.SelectedFontFamily!.Value);
        var revision      = session.Editor.InputRevision;
        var notifications = 0;
        session.Editor.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(GalleryFieldEditorViewModel.SelectedFontFamily))
            {
                notifications++;
            }
        };
        session.Editor.EffectiveStyleSummary = "source-han-sans-sc";
        Assert.Equal("source-han-sans-sc", session.Editor.SelectedFontFamily!.Value);
        Assert.True(notifications > 0);
        Assert.Equal(revision, session.Editor.InputRevision);
        Assert.False(session.Editor.IsDirty);
    }

    private static GalleryFieldEditorViewModel Rebind(Session session, GalleryFieldEditorViewModel.InputBuffer buffer)
    {
        var field = session.Editor.Field;
        var rebound = new GalleryFieldEditorViewModel(field,
            session.Service.GetDeclaredValue(session.Instance, field.Target, field.Rule.Property),
            _ => Task.CompletedTask,
            _ => Task.CompletedTask, LocalizationService.English, definition: session.Instance.Snapshot.Definition,
            fonts: new FontRegistry());
        rebound.RestoreInputBuffer(buffer);
        return rebound;
    }

    private static void SetAndCommit<T>(Session session, T value) where T : notnull
    {
        session.Editor.SetToolbarValue(value);
        Assert.True(session.Editor.IsDirty);
        Commit(session);
        Assert.Equal(value, Assert.IsType<GalleryValue<T>>(session.Editor.Capture().Value).Value);
        Assert.False(session.Editor.IsDirty);
    }

    private static void Commit(Session session)
    {
        var edit = session.Editor.Capture();
        session.Service.Commit(session.Instance, session.Service.CaptureCandidate(session.Instance, [edit]));
        session.Editor.AcceptCommittedValue(session.Service.GetDeclaredValue(session.Instance, edit.Target,
            edit.Property));
        Assert.False(session.Editor.IsDirty);
    }

    private static Session Create(string property, TextStyle? style, DesignTextContent? content = null)
    {
        var serializer = new TemplateDocumentSerializer();
        var document   = StudioTestFixtures.Document();
        var definition = document.CurrentRevision.Snapshot.Definition;
        var root       = (ContainerNode)definition.InfoBars[0].Root;
        var text       = (TextNode)root.Children[0].Node;
        text = text with { TextStyle = style, Content = content ?? text.Content };
        definition = definition with
        {
            InfoBars =
            [
                definition.InfoBars[0] with
                {
                    Root = root with { Children = [root.Children[0] with { Node = text }] }
                }
            ]
        };
        var snapshot = serializer.CreateSnapshot(definition);
        document = document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
        var service  = new GalleryInstanceService(serializer);
        var instance = service.Apply(document, "photo");
        var field    = service.GetFields(instance).Single(item => item.Rule.Property == property);
        var editor = new GalleryFieldEditorViewModel(field, service.GetDeclaredValue(instance, field.Target, property),
            _ => Task.CompletedTask, _ => Task.CompletedTask, LocalizationService.English, definition: definition,
            fonts: new FontRegistry());
        return new(editor, instance, service);
    }

    private sealed record Session(
        GalleryFieldEditorViewModel Editor,
        GalleryWatermarkInstance Instance,
        GalleryInstanceService Service);
}
