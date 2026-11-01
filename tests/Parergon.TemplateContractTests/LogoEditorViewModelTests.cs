using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LogoEditorViewModelTests {
    [Fact]
    public void Picker_keeps_brand_shapes_in_manifest_order_without_exposing_color_versions() {
        var registry = new LogoRegistry();
        var loaded = Load("card_frame");
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template);
        var editor = new LogoEditorViewModel(registry, (_, _) => { });
        editor.Configure(effective, loaded.Capabilities);
        var slot = Assert.Single(editor.Slots, item => item.Slot == LogoSlot.Logo1);
        var registered = slot.Options.Where(option => option.Source is RegisteredLogoSource).ToArray();

        Assert.Equal(registry.Resources.Select(resource => resource.Id), registered
            .Select(option => Assert.IsType<RegisteredLogoSource>(option.Source).AssetId));
        var sony = registered.Where(option => Assert.IsType<RegisteredLogoSource>(option.Source)
            .AssetId.StartsWith("brand.sony.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(new[] { "Sony · S", "Sony · G", "Sony · G Master", "Sony · Alpha" },
            sony.Select(option => option.DisplayName));
        Assert.All(sony, option => Assert.DoesNotContain(".svg", option.DisplayName, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Logo_delimiter_dropdown_retains_selection_and_custom_input_during_live_refresh() {
        var loaded = Load("classic_camera");
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var service = new WatermarkPropertyEditService(
            new WatermarkOverrideReducer(),
            builder,
            new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));
        var overrides = new RuntimeTemplateOverrides();
        var effective = builder.Build(loaded.Template);
        long revision = 0;
        LogoEditorViewModel? editor = null;
        editor = new LogoEditorViewModel(
            new LogoRegistry(),
            (_, _) => { },
            submitConnectorText: text => {
                var result = service.Apply(
                    loaded.Template,
                    overrides,
                    loaded.Capabilities,
                    revision,
                    new PropertyEditCommand(new LogoConnectorTextKey(), new LogoConnectorTextValue(text)));
                Assert.Equal(PropertyEditStatus.Committed, result.Status);
                overrides = result.CandidateOverrides!;
                effective = result.CandidateEffectiveTemplate!;
                revision = result.Revision!.Value;
                editor!.Configure(effective, loaded.Capabilities);
            });
        editor.Configure(effective, loaded.Capabilities);
        var connector = editor.Connector;
        var options = connector.SeparatorOptions;
        var multiplication = options.Single(option => option.DisplayName == "×");

        connector.SelectedSeparator = multiplication;

        Assert.Same(options, connector.SeparatorOptions);
        Assert.Same(multiplication, connector.SelectedSeparator);
        var effectiveConnector = effective.InfoBars.SelectMany(bar => bar.Items)
            .OfType<EffectiveConnectorInfoBarItem>().Single(item => item.Id == "logo-connector");
        Assert.True(effectiveConnector.IsActive);
        Assert.Equal(" × ", effectiveConnector.Symbol);

        connector.SelectedSeparator = options.Single(option => option.Override.Mode == SeparatorOverrideMode.Inherit);
        Assert.Equal(string.Empty, connector.Text);
        Assert.Empty(overrides.InfoBars);

        var custom = options.Single(option => option.IsCustom);
        connector.SelectedSeparator = custom;
        connector.Text = "与 /";
        Assert.True(connector.IsCustomSeparatorVisible);
        Assert.Same(custom, connector.SelectedSeparator);
        Assert.Equal("与 /", overrides.InfoBars.Single().Items.Single().ConnectorText);
        Assert.Contains("与 /", custom.ToolTip);

        var space = options.Single(option => option.Override.Value == " " && !option.IsCustom);
        connector.SelectedSeparator = space;
        Assert.Same(space, connector.SelectedSeparator);
        effectiveConnector = effective.InfoBars.SelectMany(bar => bar.Items)
            .OfType<EffectiveConnectorInfoBarItem>().Single(item => item.Id == "logo-connector");
        Assert.True(effectiveConnector.IsActive);
        Assert.Equal(" ", effectiveConnector.Symbol);

        connector.SelectedSeparator = options.Single(option => option.Override.Mode == SeparatorOverrideMode.None);
        Assert.False(connector.IsCustomSeparatorVisible);
        Assert.Equal(string.Empty, connector.Text);
        Assert.False(effective.InfoBars.SelectMany(bar => bar.Items)
            .OfType<EffectiveConnectorInfoBarItem>().Single(item => item.Id == "logo-connector").IsActive);

        connector.SelectedSeparator = custom;
        Assert.Equal("与 /", connector.Text);
        Assert.Same(custom, connector.SelectedSeparator);
        Assert.True(connector.IsCustomSeparatorVisible);
    }

    [Fact]
    public void Logo_delimiter_uses_the_template_default_and_localized_content_options() {
        var localization = new LocalizationService("zh-CN", preferencePath: null);
        var submitted = new List<string>();
        var connector = new LogoConnectorEditorViewModel(submitted.Add, localization);
        connector.Configure(" / ", true, " × ");
        Assert.False(connector.IsCustomSeparatorVisible);
        var contentOptions = SeparatorOptionViewModel.CreateOptions(" × ", "×", localization);
        Assert.Equal(contentOptions.Select(option => option.DisplayName),
            connector.SeparatorOptions.Select(option => option.DisplayName));
        Assert.Contains(connector.SeparatorOptions, option => option.DisplayName == "自定义...");

        connector.SelectedSeparator = connector.SeparatorOptions.Single(option =>
            option.Override.Mode == SeparatorOverrideMode.Inherit);
        Assert.Equal(" × ", Assert.Single(submitted));

        connector.RefreshLocalization();
        Assert.Single(submitted);
        Assert.Equal(SeparatorOverrideMode.Inherit, connector.SelectedSeparator!.Override.Mode);
        Assert.Equal(" × ", connector.Text);
    }

    [Fact]
    public void Logo_connector_text_edits_preview_and_can_be_cleared() {
        var loaded = Load("classic_camera");
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var service = new WatermarkPropertyEditService(
            new WatermarkOverrideReducer(),
            builder,
            new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));
        var overrides = new RuntimeTemplateOverrides();
        var effective = builder.Build(loaded.Template);
        long revision = 0;
        var editor = new LogoEditorViewModel(
            new LogoRegistry(),
            (_, _) => { },
            submitConnectorText: text => {
                var result = service.Apply(
                    loaded.Template,
                    overrides,
                    loaded.Capabilities,
                    revision,
                    new PropertyEditCommand(
                        new LogoConnectorTextKey(),
                        new LogoConnectorTextValue(text)));
                Assert.Equal(PropertyEditStatus.Committed, result.Status);
                overrides = result.CandidateOverrides!;
                effective = result.CandidateEffectiveTemplate!;
                revision = result.Revision!.Value;
            });
        editor.Configure(effective, loaded.Capabilities);
        Assert.True(editor.Connector.IsVisible);
        Assert.Equal(string.Empty, editor.Connector.Text);

        editor.Connector.Text = "与 /";
        var connector = effective.InfoBars.SelectMany(bar => bar.Items)
            .OfType<EffectiveConnectorInfoBarItem>()
            .Single(item => item.Id == "logo-connector");
        Assert.True(connector.IsActive);
        Assert.Equal("与 /", connector.Symbol);
        Assert.Equal("与 /", overrides.InfoBars.Single().Items.Single().ConnectorText);

        editor.Configure(effective, loaded.Capabilities);
        editor.Connector.Text = string.Empty;
        connector = effective.InfoBars.SelectMany(bar => bar.Items)
            .OfType<EffectiveConnectorInfoBarItem>()
            .Single(item => item.Id == "logo-connector");
        Assert.False(connector.IsActive);
        Assert.Equal(string.Empty, editor.Connector.Text);
    }

    [Fact]
    public void Classic_camera_logo_editor_exposes_registered_logo_options() {
        var templateLoader = new TemplateLoader(
            new TemplateJsonSerializer(),
            new WatermarkTemplateValidator());
        var loadResult = templateLoader.LoadWithCapabilities(
            Path.Combine(
                AppContext.BaseDirectory,
                "fixtures", "legacy_templates",
                "classic_camera",
                "template.json"));
        var effectiveTemplate = new EffectiveTemplateBuilder(
            new WatermarkTemplateValidator()).Build(loadResult.Template);
        var editor = new LogoEditorViewModel(
            new LogoRegistry(),
            (_, _) => { });

        editor.Configure(effectiveTemplate, loadResult.Capabilities);

        Assert.True(editor.IsVisible);
        Assert.Equal(2, editor.Slots.Count);
        Assert.Contains(
            editor.Slots[0].Options,
            option => option.Source is RegisteredLogoSource { AssetId: "brand.nikon" });
        Assert.Contains(
            editor.Slots[1].Options,
            option => option.Source is RegisteredLogoSource { AssetId: "brand.nikon" });
    }

    [Theory]
    [InlineData("classic_camera")]
    [InlineData("impression_frame")]
    [InlineData("bury_frame")]
    [InlineData("card_frame")]
    public void Preset_logo_pickers_follow_template_activation_defaults(string templateDirectory) {
        var loaded = Load(templateDirectory);
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template);
        var editor = new LogoEditorViewModel(new LogoRegistry(), (_, _) => { });

        editor.Configure(effective, loaded.Capabilities);

        var primary = Assert.Single(editor.Slots, slot => slot.Slot == LogoSlot.Logo1);
        var primaryDefault = templateDirectory == "bury_frame" ? LogoSource.None : LogoSource.Auto;
        Assert.Equal(primaryDefault, primary.SelectedOption!.Source);
        Assert.True(primary.SelectedOption.IsAvailable);
        if (templateDirectory == "bury_frame") {
            Assert.DoesNotContain(primary.Options, option => option.Source == LogoSource.Auto);
        }
        Assert.Contains(primary.Options, option => option.Source == LogoSource.Registered("brand.nikon") && option.IsAvailable);
        Assert.DoesNotContain(primary.Options, option => option.Source == LogoSource.Registered("brand.empty"));
        var secondary = editor.Slots.SingleOrDefault(slot => slot.Slot == LogoSlot.Logo2);
        if (secondary is not null) {
            Assert.Equal(LogoSource.None, secondary.SelectedOption!.Source);
        }
    }

    [Theory]
    [InlineData("classic_camera", false)]
    [InlineData("impression_frame", false)]
    [InlineData("impression_frame", true)]
    [InlineData("bury_frame", false)]
    [InlineData("card_frame", false)]
    public void Choosing_nikon_stays_explicit_and_selecting_the_template_default_removes_the_override(string templateDirectory, bool legacySnapshot) {
        var loaded = Load(templateDirectory);
        if (legacySnapshot) {
            var definitions = new CapabilityLoader().Load(Path.GetDirectoryName(loaded.TemplatePath)!).Definitions
                .Select(definition => definition.PropertyKey == new LogoSourceKey(1)
                    ? definition with { AllowAuto = false }
                    : definition).ToArray();
            loaded = loaded with { Capabilities = new CapabilityResolver().Resolve(loaded.Template, definitions) };
            Assert.False(definitions.Single(definition => definition.PropertyKey == new LogoSourceKey(1)).AllowAuto);
        }
        var registry = new LogoRegistry();
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var service = new WatermarkPropertyEditService(new WatermarkOverrideReducer(), builder,
            new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()), registry);
        var current = new RuntimeTemplateOverrides();
        var effective = builder.Build(loaded.Template);
        long revision = 0;
        var editor = new LogoEditorViewModel(registry, (slot, source) => {
            var result = service.Apply(loaded.Template, current, loaded.Capabilities, revision,
                new PropertyEditCommand(new LogoSourceKey(slot), new LogoSourceValue(source)));
            Assert.Equal(PropertyEditStatus.Committed, result.Status);
            current = result.CandidateOverrides!;
            effective = result.CandidateEffectiveTemplate!;
            revision = result.Revision!.Value;
        });
        editor.Configure(effective, loaded.Capabilities);
        var primary = editor.Slots.Single(slot => slot.Slot == LogoSlot.Logo1);
        var primaryDefault = templateDirectory == "bury_frame" ? LogoSource.None : LogoSource.Auto;
        Assert.Equal(primaryDefault, primary.SelectedOption!.Source);
        Assert.True(primary.SelectedOption.IsAvailable);

        primary.SelectedOption = primary.Options.Single(option => option.Source == LogoSource.Registered("brand.nikon"));

        Assert.Equal(LogoSource.Registered("brand.nikon"), Assert.Single(current.Logos).Source);
        Assert.True(LogoSlotResolver.TryResolve(loaded.Template, LogoSlot.Logo1, out var target));
        var configured = effective.InfoBars.Single(bar => bar.Id == target!.InfoBarId).Items
            .OfType<EffectiveLogoInfoBarItem>().Single(item => item.Id == target!.ItemId).ConfiguredSource;
        Assert.True(new LogoSourceResolver(registry).TryResolve(configured!, "SONY", out var logo));
        Assert.Equal("brand.nikon", logo!.AssetId);
        editor.Configure(effective, loaded.Capabilities);
        primary = editor.Slots.Single(slot => slot.Slot == LogoSlot.Logo1);
        Assert.Equal(LogoSource.Registered("brand.nikon"), primary.SelectedOption!.Source);

        primary.SelectedOption = primary.Options.Single(option => option.Source == primaryDefault);

        Assert.Empty(current.Logos);
        editor.Configure(effective, loaded.Capabilities);
        Assert.Equal(primaryDefault, editor.Slots.Single(slot => slot.Slot == LogoSlot.Logo1).SelectedOption!.Source);
    }

    private static TemplateLoadResult Load(string templateDirectory) {
        return new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", templateDirectory, "template.json"));
    }
}
