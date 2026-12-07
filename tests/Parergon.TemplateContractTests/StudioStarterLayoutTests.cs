using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>The starting layouts of a new template: one valid template file per category.</summary>
public sealed class StudioStarterLayoutTests
{
    private static readonly TemplateDocumentSerializer Serializer = new();

    [Fact]
    public void Each_starter_is_a_valid_template_file_of_its_own_category()
    {
        Assert.Equal(Enum.GetValues<TemplateCategory>().Where(category => category != TemplateCategory.None).Order(),
            StudioStarterLayouts.All.Select(starter => starter.Category).Order());
        foreach (var starter in StudioStarterLayouts.All)
        {
            var definition = StudioStarterLayouts.Load(Serializer, starter.Key);
            Serializer.CreateSnapshot(definition);
            Assert.Equal(starter.Category, TemplateCategoryClassifier.Classify(definition));
            // Written the way the template writer writes it, so it reads like any other template file. Set
            // PARERGON_WRITE_STARTERS to the repository root to rewrite the files in that form.
            if (Environment.GetEnvironmentVariable("PARERGON_WRITE_STARTERS") is { Length: > 0 } root)
            {
                File.WriteAllText(
                    Path.Combine(root, "app", "Services", "Templates", "Studio", "Starters", starter.Key + ".json"),
                    Serializer.SerializeDefinition(definition).Replace("\r\n", "\n").TrimEnd() + "\n");
                continue;
            }

            Assert.Equal(Normalize(Serializer.SerializeDefinition(definition)),
                Normalize(StudioStarterLayouts.ReadFile(starter.Key)));
        }
    }

    [Fact]
    public void A_new_draft_starts_from_the_chosen_layout_with_the_current_model_symbol_setting()
    {
        var configuration = new ApplicationConfigurationService(null, null);
        var factory       = new StudioDraftFactory(Serializer, configuration);
        var draft         = factory.Create("New", StudioStarterLayouts.LeftRight);
        Assert.Equal(TemplateCategory.Vertical, TemplateCategoryClassifier.Classify(draft.WorkingDefinition));
        Assert.Equal(configuration.Configuration.Global.CameraModelSymbols,
            draft.WorkingDefinition.Formatting.CameraModelSymbols);
        Assert.Equal(TemplateCategory.Horizontal,
            TemplateCategoryClassifier.Classify(factory.Create("Default").WorkingDefinition));
        Assert.Throws<ArgumentException>(() => factory.Create("New", "spiral"));
    }

    [Fact]
    public void New_offers_the_five_layouts_and_adding_an_object_asks_for_its_name()
    {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        Assert.Equal(StudioStarterLayouts.All.Select(starter => starter.Key),
            workspace.StarterOptions.Select(option => option.Key));
        Assert.All(workspace.StarterOptions, option => Assert.False(string.IsNullOrWhiteSpace(option.Label)));
        workspace.StarterOptions.Single(option => option.Key == StudioStarterLayouts.LeftRight).Command.Execute(null);
        Assert.Equal(TemplateCategory.Vertical,
            TemplateCategoryClassifier.Classify(workspace.ActiveDraft!.WorkingDefinition));
        Assert.False(workspace.HasUnsavedChanges && workspace.ActiveDraft.SaveTarget is not null);

        var asked = 0;
        workspace.NameFocusRequested += () => asked++;
        workspace.SelectedNode       =  workspace.RootNodes[0];
        workspace.AddTextCommand.Execute(null);
        Assert.Equal(1, asked);
        Assert.IsType<TextNode>(workspace.SelectedNode!.Node);
    }

    [Fact]
    public void Starter_layouts_and_template_filters_share_the_same_category_order()
    {
        TemplateCategory[] expectedOrder =
        [
            TemplateCategory.Horizontal, TemplateCategory.Vertical, TemplateCategory.Overlay,
            TemplateCategory.Composite, TemplateCategory.Frame,
        ];
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();

        Assert.Equal(expectedOrder, StudioStarterLayouts.All.Select(starter => starter.Category));
        Assert.Equal(expectedOrder, workspace.TemplateFilters.Skip(1).Select(filter => filter.Category!.Value));
        Assert.Equal(expectedOrder, workspace.FilteredStarterOptions.Select(option => option.Category));
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n").Trim();
}
