using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryMissingFieldTests {
    [Theory]
    [InlineData("container.background")]
    [InlineData("container.border")]
    [InlineData("stack.separator")]
    public async Task Optional_absent_declarations_can_be_displayed_overridden_and_reset(string property) {
        var serializer = new TemplateDocumentSerializer();
        var document = StudioTestFixtures.Document();
        var snapshot = document.CurrentRevision.Snapshot;
        var root = Assert.IsType<ContainerNode>(snapshot.Definition.InfoBars[0].Root);
        Assert.Null(root.Background);
        Assert.Null(root.Border);
        Assert.Null(Assert.IsType<StackLayout>(root.Layout).Separator);
        var rule = new CapabilityRule {
            Target = new NodeCapabilityTarget { NodeId = root.NodeId },
            Property = property,
            Mode = CapabilityMode.Editable,
        };
        snapshot = serializer.CreateSnapshot(snapshot.Definition, snapshot.Capabilities with { Rules = [rule] });
        document = document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
        var service = new GalleryInstanceService(serializer);
        var instance = service.Apply(document, "photo");
        var instanceId = instance.InstanceId;
        var capturedSnapshot = instance.Snapshot;
        var source = instance.Source;
        var field = Assert.Single(service.GetFields(instance));

        var missing = service.GetDeclaredValue(instance, field.Target, property);
        Assert.IsType<GalleryMissingValue>(missing);
        GalleryFieldEditorViewModel CreateEditor() => new(field, service.GetDeclaredValue(instance, field.Target, property),
            input => { service.Commit(instance, service.CaptureCandidate(instance, [input.Capture()])); return Task.CompletedTask; },
            _ => { service.Commit(instance, service.CaptureCandidate(instance, [], [new(field.Target, property)])); return Task.CompletedTask; },
            LocalizationService.English, definition: instance.Snapshot.Definition);
        var editor = CreateEditor();
        var picker = property == "stack.separator";
        Assert.True(editor.IsSupported);
        Assert.True(editor.IsEditable);
        // The separator is a row of fixed choices with none selected; the other properties use the typed editor.
        Assert.Equal(!picker, editor.UsesTypedEditor);
        Assert.Equal(picker, editor.IsSeparatorPicker);
        if (picker) Assert.Null(editor.SelectedSeparator);
        else {
            Assert.True(editor.HasMissingDeclaration);
            Assert.False(editor.UseTypedValue);
            Assert.False(editor.CanEditTypedValue);
        }
        Assert.False(editor.IsDirty);
        Assert.False(editor.ApplyCommand.CanExecute(null));
        Assert.Throws<InvalidOperationException>(() => editor.Capture());
        Assert.Empty(instance.Overrides);

        if (!picker) {
            editor.UseTypedValue = true;
            Assert.True(editor.CanEditTypedValue);
        }
        switch (property) {
            case "container.background":
                editor.TypedEditor.SelectedOption = editor.TypedEditor.Options.Single(option => option.Value == nameof(SolidBackground));
                editor.TypedEditor.Find("Color")!.TextValue = "#FFFFFFFF";
                break;
            case "container.border":
                editor.TypedEditor.Find("Width")!.TextValue = "1";
                editor.TypedEditor.Find("Color")!.TextValue = "#FF000000";
                break;
            default:
                editor.SelectedSeparator = editor.SeparatorOptions.Single(option => option.Glyph == "|");
                break;
        }
        Assert.True(editor.IsDirty);
        Assert.True(editor.ApplyCommand.CanExecute(null));
        await editor.ApplyCommand.ExecuteAsync(null);
        var committed = service.GetDeclaredValue(instance, field.Target, property);
        switch (property) {
            case "container.background":
                Assert.Equal("#FFFFFFFF", Assert.IsType<SolidBackground>(Assert.IsType<GalleryValue<BackgroundSpec>>(committed).Value).Color);
                break;
            case "container.border":
                var border = Assert.IsType<GalleryValue<ContainerBorder>>(committed).Value;
                Assert.Equal(1, border.Width);
                Assert.Equal("#FF000000", border.Color);
                break;
            default:
                Assert.Equal("|", Assert.IsType<GlyphSeparator>(Assert.IsType<GalleryValue<SeparatorSpec>>(committed).Value).Text);
                break;
        }
        Assert.Single(instance.Overrides);
        Assert.Equal(1, instance.EditRevision);

        var applied = CreateEditor();
        Assert.False(applied.HasMissingDeclaration);
        Assert.False(applied.IsDirty);
        Assert.True(applied.ResetCommand.CanExecute(null));
        await applied.ResetCommand.ExecuteAsync(null);
        Assert.IsType<GalleryMissingValue>(service.GetDeclaredValue(instance, field.Target, property));
        Assert.Empty(instance.Overrides);
        Assert.Equal(2, instance.EditRevision);
        Assert.Equal(instanceId, instance.InstanceId);
        Assert.Same(capturedSnapshot, instance.Snapshot);
        Assert.Same(source, instance.Source);
        Assert.Equal(instance.Snapshot.ContentHash, service.Materialize(instance).Snapshot.ContentHash);
        Assert.False(CreateEditor().IsDirty);
        Assert.Throws<InvalidOperationException>(() => CreateEditor().Capture());
    }
}
