using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Converters;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Gallery;
using Parergon.App.Views.Shared;
using Parergon.App.Views.Shell;
using Parergon.App.Views.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class NullIfWhiteSpaceConverterTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("\t\r\n", null)]
    [InlineData("Classic camera", "Classic camera")]
    public void Convert_returns_null_for_null_or_whitespace_and_preserves_text(string? input, string? expected)
    {
        var result = NullIfWhiteSpaceConverter.Instance.Convert(input, typeof(object), null, CultureInfo.InvariantCulture);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void ConvertBack_returns_unset_value()
    {
        var result = NullIfWhiteSpaceConverter.Instance.ConvertBack("text", typeof(string), null, CultureInfo.InvariantCulture);

        Assert.Equal(AvaloniaProperty.UnsetValue, result);
    }

    [Fact]
    public Task StudioTemplateBrowserView_clears_tooltip_when_description_is_blank_and_keeps_non_blank_description() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService("en-US", preferencePath: null);
            localization.Initialize();

            var builtInWithoutDescription = StudioTestFixtures.Document(builtIn: true) with
            {
                TemplateId = "builtin.no-desc",
                Name = "Built-in No Description",
                Description = "",
            };
            var userWithDescription = StudioTestFixtures.Document(builtIn: false) with
            {
                TemplateId = "user-with-desc",
                Name = "User With Description",
                Description = "Custom template description",
            };
            var userBlankDescription = StudioTestFixtures.Document(builtIn: false) with
            {
                TemplateId = "user-blank-desc",
                Name = "User Blank Description",
                Description = "   ",
            };

            var repository = new StaticLibrary([builtInWithoutDescription, userWithDescription, userBlankDescription]);
            using var services = new ServiceCollection()
                .AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(localization)
                .AddSingleton<ITemplateLibraryRepository>(repository)
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();

            var workspace = services.GetRequiredService<WorkspaceViewModel>();
            var window = new MainWindow(localization) { DataContext = workspace, ShowInTaskbar = false };
            try
            {
                window.Show();
                workspace.ShowStudioCommand.Execute(null);
                await workspace.Studio.InitializeAsync(TestContext.Current.CancellationToken);

                window.Measure(new Size(1280, 780));
                window.Arrange(new Rect(0, 0, 1280, 780));
                window.UpdateLayout();

                var browser = window.GetVisualDescendants().OfType<StudioTemplateBrowserView>().First();
                var cardButtons = browser.GetVisualDescendants()
                    .OfType<Button>()
                    .Where(button => button.DataContext is StudioTemplateCardViewModel)
                    .ToArray();

                var builtInButton = Assert.Single(cardButtons,
                    button => ((StudioTemplateCardViewModel)button.DataContext!).Entry.TemplateId == "builtin.no-desc");
                var userDescButton = Assert.Single(cardButtons,
                    button => ((StudioTemplateCardViewModel)button.DataContext!).Entry.TemplateId == "user-with-desc");
                var userBlankButton = Assert.Single(cardButtons,
                    button => ((StudioTemplateCardViewModel)button.DataContext!).Entry.TemplateId == "user-blank-desc");

                Assert.Null(ToolTip.GetTip(builtInButton));
                Assert.Equal("Custom template description", ToolTip.GetTip(userDescButton));
                Assert.Null(ToolTip.GetTip(userBlankButton));
            }
            finally
            {
                window.DataContext = null;
                window.Close();
                workspace.Studio.ActiveDraft?.Close();
            }
        });

    [Fact]
    public Task TemplateLibraryCardView_clears_tooltip_when_description_is_blank_and_keeps_non_blank_description() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var blankDoc = StudioTestFixtures.Document(builtIn: true) with { Description = "" };
            var descDoc = StudioTestFixtures.Document(builtIn: true) with { Description = "Built-in summary" };

            using var blankEntry = new StudioLibraryEntryViewModel(blankDoc);
            using var descEntry = new StudioLibraryEntryViewModel(descDoc);

            var blankCard = new TemplateLibraryCardView { DataContext = blankEntry };
            var descCard = new TemplateLibraryCardView { DataContext = descEntry };
            var panel = new StackPanel { Children = { blankCard, descCard } };
            var window = new Window { Content = panel, Width = 320, Height = 400, ShowInTaskbar = false };

            try
            {
                window.Show();
                window.UpdateLayout();

                var blankStack = Assert.IsType<StackPanel>(blankCard.Content);
                var descStack = Assert.IsType<StackPanel>(descCard.Content);

                Assert.Null(ToolTip.GetTip(blankStack));
                Assert.Equal("Built-in summary", ToolTip.GetTip(descStack));
            }
            finally
            {
                window.Content = null;
                window.Close();
            }
        });

    [Fact]
    public Task GalleryStyleStripView_clears_tooltip_when_description_is_blank_and_keeps_non_blank_description() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService("en-US", preferencePath: null);
            localization.Initialize();

            var builtInWithoutDescription = StudioTestFixtures.Document(builtIn: true) with
            {
                TemplateId = "builtin.no-desc",
                Name = "Built-in No Description",
                Description = "",
            };
            var userWithDescription = StudioTestFixtures.Document(builtIn: false) with
            {
                TemplateId = "user-with-desc",
                Name = "User With Description",
                Description = "Custom template description",
            };
            var userBlankDescription = StudioTestFixtures.Document(builtIn: false) with
            {
                TemplateId = "user-blank-desc",
                Name = "User Blank Description",
                Description = "   ",
            };

            var repository = new StaticLibrary([builtInWithoutDescription, userWithDescription, userBlankDescription]);
            using var services = new ServiceCollection()
                .AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(localization)
                .AddSingleton<ITemplateLibraryRepository>(repository)
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();

            var workspace = services.GetRequiredService<WorkspaceViewModel>();
            var window = new MainWindow(localization) { DataContext = workspace, ShowInTaskbar = false };
            try
            {
                window.Show();
                await workspace.Gallery.InitializeAsync(TestContext.Current.CancellationToken);

                window.Measure(new Size(1280, 780));
                window.Arrange(new Rect(0, 0, 1280, 780));
                window.UpdateLayout();

                var styleStrip = window.GetVisualDescendants().OfType<GalleryStyleStripView>().Single();
                var cardButtons = styleStrip.GetVisualDescendants()
                    .OfType<Button>()
                    .Where(button => button.DataContext is GalleryTemplateCardViewModel)
                    .ToArray();

                var builtInButton = Assert.Single(cardButtons,
                    button => ((GalleryTemplateCardViewModel)button.DataContext!).Entry.TemplateId == "builtin.no-desc");
                var userDescButton = Assert.Single(cardButtons,
                    button => ((GalleryTemplateCardViewModel)button.DataContext!).Entry.TemplateId == "user-with-desc");
                var userBlankButton = Assert.Single(cardButtons,
                    button => ((GalleryTemplateCardViewModel)button.DataContext!).Entry.TemplateId == "user-blank-desc");

                Assert.Null(ToolTip.GetTip(builtInButton));
                Assert.Equal("Custom template description", ToolTip.GetTip(userDescButton));
                Assert.Null(ToolTip.GetTip(userBlankButton));
            }
            finally
            {
                window.DataContext = null;
                window.Close();
                workspace.Studio.ActiveDraft?.Close();
            }
        });

    private sealed class StaticLibrary(TemplateLibraryDocument[] documents) : ITemplateLibraryRepository
    {
        public Task<IReadOnlyList<TemplateLibraryLoadResult>> LoadAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TemplateLibraryLoadResult>>(
                documents.Select(document => new TemplateLibraryLoadResult("memory", document, null)).ToArray());

        public Task<TemplateLibraryDocument> LoadAsync(string templateId, CancellationToken cancellationToken = default) =>
            Task.FromResult(documents.Single(document => document.TemplateId == templateId));

        public Task<TemplateLibraryDocument> CreateAsync(TemplateEntryMetadata metadata, TemplateSnapshot snapshot,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<TemplateLibraryDocument> SaveAsync(string templateId, long expectedEntryVersion,
            TemplateEntryMetadata metadata, TemplateSnapshot snapshot, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<TemplateLibraryDocument> RenameAsync(string templateId, long expectedEntryVersion, string name,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task DeleteAsync(string templateId, long expectedEntryVersion,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
