using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Templates;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContentToolbarBatchIntegrationTests {
    private static readonly WatermarkPropertyTarget Primary = new("bottom-info", "lens-model");
    private static readonly WatermarkPropertyTarget Secondary = new("bottom-info", "camera-model");

    static ContentToolbarBatchIntegrationTests() {
        AvaloniaTestRuntime.EnsureInitialized();
    }

    [Fact]
    public void Mixed_size_is_passive_and_an_explicit_edit_commits_only_selected_targets_once() {
        using var services = CreateServices();
        var viewModel = OpenClassic(services);
        SelectPrimaryAndSecondary(viewModel);
        var original = CaptureText(viewModel);
        var originalRevision = Revision(viewModel);
        var size = viewModel.TypographyEditor.CurrentTarget!.SizeEditor!;

        Assert.True(size.IsMixed);
        Assert.Equal("Mixed", size.Text);
        size.Commit();

        Assert.Equal(originalRevision, Revision(viewModel));
        Assert.False(viewModel.HasUnsavedTemplateChanges);
        Assert.False(viewModel.ContentEditor.IsDirty);
        AssertTextUnchanged(original, CaptureText(viewModel));

        size.Text = "16 pt";
        size.Commit();

        Assert.Equal(originalRevision + 1, Revision(viewModel));
        Assert.True(viewModel.HasUnsavedTemplateChanges);
        Assert.False(viewModel.ContentEditor.IsDirty);
        var edited = CaptureText(viewModel);
        foreach (var (target, text) in original) {
            Assert.Equal(target == Primary || target == Secondary
                ? text with { FontSizePt = 16m }
                : text, edited[target]);
        }
        Assert.Equal(new[] { Primary, Secondary }, viewModel.ContentEditor.SelectedContentTargets);
        Assert.Equal(new[] { Primary, Secondary }, viewModel.ContentEditor.ApplyToOptions
            .Where(slot => slot.IsSelected).Select(slot => slot.Target).ToArray());
        Assert.False(viewModel.TypographyEditor.CurrentTarget!.SizeEditor!.IsMixed);

        viewModel.ContentEditor.SelectContentTarget(Primary);

        Assert.Equal(Primary, Assert.Single(viewModel.ContentEditor.SelectedContentTargets));
        Assert.Equal(Primary, Assert.Single(viewModel.ContentEditor.ApplyToOptions, slot => slot.IsSelected).Target);
        Assert.Equal(Primary, viewModel.TypographyEditor.CurrentTarget!.Target);
        Assert.Equal(originalRevision + 1, Revision(viewModel));
        AssertTextUnchanged(edited, CaptureText(viewModel));
    }

    [Fact]
    public void Editing_mixed_color_preserves_individual_fonts_emphasis_sizes_and_content() {
        using var services = CreateServices();
        var viewModel = OpenClassic(services, new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [
                    new InfoBarItemRuntimeOverride {
                        ItemId = "lens-model",
                        FontId = "font.montserrat.bold",
                        Italic = true,
                        FontSizePt = 18m,
                        Color = new ArgbColor(255, 255, 0, 0),
                    },
                    new InfoBarItemRuntimeOverride {
                        ItemId = "camera-model",
                        FontId = "font.eb-garamond.regular",
                        FontSizePt = 10m,
                        Color = new ArgbColor(255, 0, 0, 255),
                    },
                ],
            }],
        });
        SelectPrimaryAndSecondary(viewModel);
        var toolbar = viewModel.TypographyEditor.CurrentTarget!;
        var original = CaptureText(viewModel);
        var originalRevision = Revision(viewModel);
        Assert.True(toolbar.IsFontMixed);
        Assert.True(toolbar.IsBoldMixed);
        Assert.True(toolbar.IsItalicMixed);
        Assert.True(toolbar.SizeEditor!.IsMixed);
        Assert.True(toolbar.ColorEditor!.IsMixed);
        Assert.False(viewModel.HasUnsavedTemplateChanges);

        toolbar.ColorEditor.HexText = "#123456";
        toolbar.ColorEditor.ApplyHexCommand.Execute(null);

        Assert.Equal(originalRevision + 1, Revision(viewModel));
        Assert.True(viewModel.HasUnsavedTemplateChanges);
        Assert.False(viewModel.ContentEditor.IsDirty);
        var edited = CaptureText(viewModel);
        foreach (var (target, text) in original) {
            Assert.Equal(target == Primary || target == Secondary
                ? text with { Color = new ArgbColor(255, 18, 52, 86), AutoForeground = false }
                : text, edited[target]);
        }
        Assert.Equal(new[] { Primary, Secondary }, viewModel.ContentEditor.SelectedContentTargets);
        var updated = viewModel.TypographyEditor.CurrentTarget!;
        Assert.True(updated.IsFontMixed);
        Assert.True(updated.IsBoldMixed);
        Assert.True(updated.IsItalicMixed);
        Assert.True(updated.SizeEditor!.IsMixed);
        Assert.False(updated.ColorEditor!.IsMixed);
        Assert.Equal("#123456", updated.ColorEditor.CurrentHex);
    }

    private static ServiceProvider CreateServices() {
        return new ServiceCollection()
            .AddWatermarkApplication()
            .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
            .BuildServiceProvider();
    }

    private static MainViewModel OpenClassic(ServiceProvider services, RuntimeTemplateOverrides? savedOverrides = null) {
        var loaded = services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
        var viewModel = services.GetRequiredService<MainViewModel>();
        viewModel.SetActiveTemplateEntry("toolbar-batch", loaded.Template.Id, "Toolbar Batch",
            loaded.Template, loaded.Capabilities, savedOverrides);
        return viewModel;
    }

    private static void SelectPrimaryAndSecondary(MainViewModel viewModel) {
        viewModel.ContentEditor.SelectContentTarget(Primary);
        viewModel.ContentEditor.ToggleContentTarget(Secondary);
    }

    private static long Revision(MainViewModel viewModel) => ReadField<long>(viewModel, "_effectiveTemplateRevision");

    private static T ReadField<T>(MainViewModel viewModel, string name) =>
        (T)typeof(MainViewModel).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(viewModel)!;

    private static Dictionary<WatermarkPropertyTarget, TextSnapshot> CaptureText(MainViewModel viewModel) {
        var effective = ReadField<EffectiveTemplate>(viewModel, "_effectiveTemplate");
        var snapshots = new Dictionary<WatermarkPropertyTarget, TextSnapshot>();
        foreach (var infoBar in effective.InfoBars) {
            foreach (var item in infoBar.Items) {
                if (item is EffectiveTextInfoBarItem text) {
                    snapshots.Add(new WatermarkPropertyTarget(infoBar.Id, text.Id), Snapshot(text.Font, text.Content));
                } else if (item is EffectiveCombinationInfoBarItem combination) {
                    foreach (var leaf in combination.Items) {
                        snapshots.Add(new WatermarkPropertyTarget(infoBar.Id, CombinationItemId: combination.Id,
                            LeafId: leaf.Id), Snapshot(leaf.Font, leaf.Content));
                    }
                }
            }
        }
        return snapshots;
    }

    private static TextSnapshot Snapshot(FontSpec font, TextContent content) => new(
        font.FontId, font.FontSizePt, font.Bold, font.Italic, font.Color,
        font.AutoForeground, JsonSerializer.Serialize(content));

    private static void AssertTextUnchanged(
        IReadOnlyDictionary<WatermarkPropertyTarget, TextSnapshot> expected,
        IReadOnlyDictionary<WatermarkPropertyTarget, TextSnapshot> actual) {
        Assert.Equal(expected.Count, actual.Count);
        foreach (var (target, text) in expected) {
            Assert.Equal(text, actual[target]);
        }
    }

    private sealed record TextSnapshot(string FontId, decimal FontSizePt, bool Bold, bool Italic,
        ArgbColor? Color, bool AutoForeground, string Content);
}
