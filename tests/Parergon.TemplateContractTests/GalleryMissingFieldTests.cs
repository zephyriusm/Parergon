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
    public void Optional_absent_declarations_can_be_displayed_overridden_and_reset(string property) {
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
        var field = Assert.Single(service.GetFields(instance));

        var missing = service.GetDeclaredValue(instance, field.Target, property);
        Assert.IsType<GalleryMissingValue>(missing);
        var editor = new GalleryFieldEditorViewModel(field, missing, _ => Task.CompletedTask,
            _ => Task.CompletedTask, LocalizationService.English);
        Assert.False(editor.IsSupported);
        Assert.False(editor.IsDirty);
        Assert.False(editor.ApplyCommand.CanExecute(null));

        GalleryOverrideValue value = property switch {
            "container.background" => new GalleryValue<BackgroundSpec>(new SolidBackground { Color = "#FFFFFFFF" }),
            "container.border" => new GalleryValue<ContainerBorder>(new ContainerBorder { Width = 1, Color = "#FF000000" }),
            _ => new GalleryValue<SeparatorSpec>(new GlyphSeparator { Text = "|" }),
        };
        service.Commit(instance, service.CaptureCandidate(instance, [new(field.Target, property, value)]));
        Assert.IsNotType<GalleryMissingValue>(service.GetDeclaredValue(instance, field.Target, property));
        Assert.Single(instance.Overrides);

        service.Commit(instance, service.CaptureCandidate(instance, [], [new(field.Target, property)]));
        Assert.IsType<GalleryMissingValue>(service.GetDeclaredValue(instance, field.Target, property));
        Assert.Empty(instance.Overrides);
        Assert.Equal(instance.Snapshot.ContentHash, service.Materialize(instance).Snapshot.ContentHash);
    }
}
