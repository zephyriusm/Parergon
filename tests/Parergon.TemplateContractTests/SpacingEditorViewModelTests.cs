using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class SpacingEditorViewModelTests {
    [Fact]
    public void Classic_camera_spacing_editor_exposes_info_bar_and_sidebar_sizes_together() {
        var loader = new TemplateLoader(
            new TemplateJsonSerializer(),
            new WatermarkTemplateValidator());
        var loadResult = loader.LoadWithCapabilities(
            Path.Combine(
                AppContext.BaseDirectory,
                "fixtures", "legacy_templates",
                "classic_camera",
                "template.json"));
        var effective = new EffectiveTemplateBuilder(
            new WatermarkTemplateValidator()).Build(loadResult.Template);
        var editor = new SpacingEditorViewModel(_ => { });

        editor.Configure(effective, loadResult.Capabilities);

        Assert.True(editor.IsVisible);
        Assert.Equal(2, editor.Editors.Count);

        var infoBarEditor = Assert.Single(editor.Editors,
            percentageEditor => percentageEditor.PropertyKey is InfoBarSizeKey);
        Assert.Equal("InfoBar Size", infoBarEditor.Label);
        Assert.Equal(10d, infoBarEditor.Value);
        Assert.Equal(0d, infoBarEditor.Minimum);
        Assert.Equal(30d, infoBarEditor.Maximum);
        Assert.Equal(1d, infoBarEditor.Step);
        Assert.Equal("10%", infoBarEditor.DisplayValue);

        var sidebarEditor = Assert.Single(editor.Editors,
            percentageEditor => percentageEditor.PropertyKey is SidebarWidthKey);
        Assert.Equal("Sidebar Size", sidebarEditor.Label);
        Assert.Equal(3d, sidebarEditor.Value);
        Assert.Equal(0d, sidebarEditor.Minimum);
        Assert.Equal(10d, sidebarEditor.Maximum);
        Assert.Equal(1d, sidebarEditor.Step);
        Assert.Equal("3%", sidebarEditor.DisplayValue);

        editor.Dispose();
    }

    [Fact]
    public void Minimal_spacing_editor_hides_info_bar_size_when_the_template_has_no_info_bar() {
        var loader = new TemplateLoader(
            new TemplateJsonSerializer(),
            new WatermarkTemplateValidator());
        var loadResult = loader.LoadWithCapabilities(
            Path.Combine(
                AppContext.BaseDirectory,
                "fixtures", "legacy_templates",
                "minimal",
                "template.json"));
        var effective = new EffectiveTemplateBuilder(
            new WatermarkTemplateValidator()).Build(loadResult.Template);
        var editor = new SpacingEditorViewModel(_ => { });

        editor.Configure(effective, loadResult.Capabilities);

        var percentageEditor = Assert.Single(editor.Editors);
        Assert.True(editor.IsVisible);
        Assert.IsType<SidebarWidthKey>(percentageEditor.PropertyKey);
        Assert.Equal("Sidebar Size", percentageEditor.Label);
        Assert.Equal(2d, percentageEditor.Value);
        Assert.Equal(0d, percentageEditor.Minimum);
        Assert.Equal(10d, percentageEditor.Maximum);
        Assert.Equal(1d, percentageEditor.Step);
        Assert.Equal("2%", percentageEditor.DisplayValue);

        editor.Dispose();
    }

    [Fact]
    public void Background_editor_exposes_fixed_modes_and_formats_blur_as_a_percentage() {
        var loader = new TemplateLoader(
            new TemplateJsonSerializer(),
            new WatermarkTemplateValidator());
        var loadResult = loader.LoadWithCapabilities(
            Path.Combine(
                AppContext.BaseDirectory,
                "fixtures", "legacy_templates",
                "classic_camera",
                "template.json"));
        var effective = new EffectiveTemplateBuilder(
            new WatermarkTemplateValidator()).Build(loadResult.Template);
        var editor = new BackgroundEditorViewModel(_ => { });

        editor.Configure(effective, loadResult.Capabilities);

        Assert.Equal(
            [BackgroundMode.White, BackgroundMode.Black],
            editor.ModeOptions.Select(option => option.Value));
        Assert.False(editor.IsBlurVisible);
        var blurEditor = Assert.IsType<PercentagePropertyEditorViewModel>(editor.BlurEditor);
        Assert.Equal(50d, blurEditor.Value);
        Assert.Equal("50%", blurEditor.DisplayValue);

        editor.Dispose();
    }

    [Fact]
    public void Spacing_editor_hides_sidebar_size_when_the_template_has_no_border() {
        var template = new TemplateJsonSerializer().Deserialize(File.ReadAllText(
            Path.Combine(
                AppContext.BaseDirectory,
                "fixtures", "legacy_templates",
                "classic_camera",
                "template.json")));
        template = new WatermarkTemplate {
            FormatVersion = template.FormatVersion,
            Id = template.Id,
            Name = template.Name,
            Description = template.Description,
            Tags = template.Tags,
            Canvas = template.Canvas,
            Frame = new FrameDefinition {
                Top = new FrameSideSpec { Type = FrameSideType.None },
                Right = new FrameSideSpec { Type = FrameSideType.None },
                Bottom = template.Frame.Bottom,
                Left = new FrameSideSpec { Type = FrameSideType.None },
            },
            MetadataDefaults = template.MetadataDefaults,
            InfoBars = template.InfoBars,
            Overlays = template.Overlays,
        };
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(template);
        var capabilities = new ResolvedCapabilitySet([
            new ResolvedCapability {
                PropertyKey = new SidebarWidthKey(),
                Mode = CapabilityMode.Editable,
                Minimum = 0m,
                Maximum = 10m,
                Step = 1m,
                Target = new WatermarkCapabilityTarget {
                    Kind = CapabilityTargetKind.FrameBorderGroup,
                    DefaultPercent = 2m,
                },
            },
        ]);
        var editor = new SpacingEditorViewModel(_ => { });

        editor.Configure(effective, capabilities);

        Assert.False(editor.IsVisible);
        Assert.Empty(editor.Editors);
        editor.Dispose();
    }

    [Fact]
    public void Percentage_editor_commits_the_latest_value_once_on_release() {
        AvaloniaTestRuntime.EnsureInitialized();
        var commands = new List<PropertyEditCommand>();
        using var editor = new PercentagePropertyEditorViewModel(commands.Add);
        editor.Configure(CreateCapability(), 10m);

        editor.Value = 11d;
        editor.Value = 12d;
        editor.Value = 14d;
        editor.CommitNow();
        editor.CommitNow();

        var command = Assert.Single(commands);
        Assert.IsType<InfoBarSizeKey>(command.PropertyKey);
        Assert.Equal(14m, Assert.IsType<PercentageValue>(command.Value).Percent);
    }

    [Fact]
    public void Spacing_editor_refreshes_limits_and_cancels_pending_input_when_capabilities_change() {
        AvaloniaTestRuntime.EnsureInitialized();
        var loadResult = new TemplateLoader(
            new TemplateJsonSerializer(),
            new WatermarkTemplateValidator()).LoadWithCapabilities(
                Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loadResult.Template);
        var commands = new List<PropertyEditCommand>();
        using var editor = new SpacingEditorViewModel(commands.Add);
        editor.Configure(effective, loadResult.Capabilities);
        var sidebarEditor = editor.Editors.Single(item => item.PropertyKey is SidebarWidthKey);
        var defaultValue = sidebarEditor.Value;
        sidebarEditor.Value = 6d;

        var fixedCapabilities = new ResolvedCapabilitySet(loadResult.Capabilities.Select(capability =>
            capability.PropertyKey is SidebarWidthKey
                ? capability with { Mode = CapabilityMode.Fixed, Maximum = 5m, Step = 0.5m }
                : capability));
        editor.Configure(effective, fixedCapabilities);
        sidebarEditor = editor.Editors.Single(item => item.PropertyKey is SidebarWidthKey);
        Assert.Equal(5d, sidebarEditor.Maximum);
        Assert.Equal(0.5d, sidebarEditor.Step);
        Assert.Equal(defaultValue, sidebarEditor.Value);
        Assert.False(sidebarEditor.IsEditable);
        sidebarEditor.CommitNow();
        Assert.Empty(commands);

        var hiddenCapabilities = new ResolvedCapabilitySet(fixedCapabilities.Select(capability =>
            capability with { Mode = CapabilityMode.Hidden }));
        editor.Configure(effective, hiddenCapabilities);
        Assert.False(editor.IsVisible);
        Assert.Empty(editor.Editors);
    }

    [Fact]
    public void Percentage_editor_configuration_cancels_a_pending_value_for_the_previous_template() {
        AvaloniaTestRuntime.EnsureInitialized();
        var commands = new List<PropertyEditCommand>();
        using var editor = new PercentagePropertyEditorViewModel(commands.Add);
        editor.Configure(CreateCapability(), 10m);
        editor.Value = 18d;

        editor.Configure(CreateCapability(), 10m);
        editor.CommitNow();

        Assert.Empty(commands);
        Assert.Equal(10d, editor.Value);
    }

    [Fact]
    public void Percentage_editor_preserves_fractional_percentage_values() {
        AvaloniaTestRuntime.EnsureInitialized();
        var commands = new List<PropertyEditCommand>();
        using var editor = new PercentagePropertyEditorViewModel(commands.Add);
        editor.Configure(CreateCapability(step: 0.5m), 10m);

        editor.Value = 15.5d;
        editor.CommitNow();

        var command = Assert.Single(commands);
        Assert.Equal(15.5m, Assert.IsType<PercentageValue>(command.Value).Percent);
        Assert.Equal("15.5%", editor.DisplayValue);
    }

    [Fact]
    public void Percentage_editor_marks_a_value_committed_before_a_reentrant_submit() {
        AvaloniaTestRuntime.EnsureInitialized();
        var commands = new List<PropertyEditCommand>();
        PercentagePropertyEditorViewModel? editor = null;
        using var ownedEditor = new PercentagePropertyEditorViewModel(command => {
            commands.Add(command);
            Assert.InRange(commands.Count, 1, 2);
            editor!.CommitNow();
            if (commands.Count == 1) {
                editor.Value = 12d;
                editor.CommitNow();
            }
        });
        editor = ownedEditor;
        editor.Configure(CreateCapability(), 10m);
        editor.Value = 11d;

        editor.CommitNow();
        editor.CommitNow();

        Assert.Equal([11m, 12m], commands.Select(command =>
            Assert.IsType<PercentageValue>(command.Value).Percent).ToArray());
        Assert.Equal(12d, editor.Value);
        Assert.Equal("12%", editor.DisplayValue);
    }

    [Fact]
    public void Percentage_editor_does_not_resubmit_the_same_value_after_submission_throws() {
        AvaloniaTestRuntime.EnsureInitialized();
        var commands = new List<PropertyEditCommand>();
        var failure = new InvalidOperationException("Submission failed.");
        using var editor = new PercentagePropertyEditorViewModel(command => {
            commands.Add(command);
            if (commands.Count == 1) {
                throw failure;
            }
        });
        editor.Configure(CreateCapability(), 10m);
        editor.Value = 11d;

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(editor.CommitNow));
        editor.CommitNow();
        Assert.Single(commands);
        editor.Value = 12d;
        editor.CommitNow();

        Assert.Equal([11m, 12m], commands.Select(command =>
            Assert.IsType<PercentageValue>(command.Value).Percent).ToArray());
    }

    [Fact]
    public void Percentage_editor_converts_and_formats_a_value_before_submission() {
        AvaloniaTestRuntime.EnsureInitialized();
        var commands = new List<PropertyEditCommand>();
        using var editor = new PercentagePropertyEditorViewModel(commands.Add);
        editor.Configure(CreateCapability(), 10m);

        Assert.Throws<OverflowException>(() => editor.Value = double.MaxValue);
        Assert.Equal(double.MaxValue, editor.Value);
        Assert.Equal("10%", editor.DisplayValue);
        Assert.Empty(commands);
        editor.Value = 12.5d;
        Assert.Equal("12.5%", editor.DisplayValue);
        Assert.Empty(commands);
        editor.CommitNow();

        Assert.Equal(12.5m, Assert.IsType<PercentageValue>(Assert.Single(commands).Value).Percent);
    }

    private static ResolvedCapability CreateCapability(decimal step = 1m) {
        return new ResolvedCapability {
            PropertyKey = new InfoBarSizeKey(),
            Mode = CapabilityMode.Editable,
            Minimum = 5m,
            Maximum = 30m,
            Step = step,
            Target = new WatermarkCapabilityTarget {
                Kind = CapabilityTargetKind.InfoBarPlacement,
                Side = CanvasSide.Bottom,
                InfoBarId = "bottom-info",
                DefaultPercent = 10m,
            },
        };
    }
}
