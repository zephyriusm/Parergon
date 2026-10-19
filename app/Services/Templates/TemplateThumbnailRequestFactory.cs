using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Configuration;

namespace Parergon.App.Services.Templates;

public sealed class TemplateThumbnailRequestFactory {
    private readonly UserTemplateSerializer _serializer;
    private readonly EffectiveTemplateBuilder _builder;
    private readonly TemplateThumbnailSettings _settings;
    private readonly ApplicationConfigurationService? _configuration;

    public TemplateThumbnailRequestFactory(
        UserTemplateSerializer serializer,
        EffectiveTemplateBuilder builder,
        TemplateThumbnailSettings settings,
        ApplicationConfigurationService? configuration = null) {
        _serializer = serializer;
        _builder = builder;
        _settings = settings;
        _configuration = configuration;
    }

    public TemplateThumbnailRequest CreateForPreset(TemplateLoadResult preset, MetadataFormattingOptions? formattingOptions = null) {
        ArgumentNullException.ThrowIfNull(preset);
        var document = _serializer.Create(
            "d6c75b39108b48269d1f61f137b61f1b", "Preview", preset.Template.Id,
            preset.Template, preset.Capabilities, _builder.DefaultsSnapshot,
            new RuntimeTemplateOverrides(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        return CreateForUser(document, formattingOptions);
    }

    public TemplateThumbnailRequest CreateForUser(UserTemplateDocument document, MetadataFormattingOptions? formattingOptions = null) {
        // This boundary validates and detaches all nested collections before a
        // worker can read them. Working drafts never enter the thumbnail path.
        var prepared = _serializer.Prepare(document);
        var snapshot = prepared.Document;
        formattingOptions ??= new MetadataFormattingOptions(_configuration?.Configuration.Global.CameraModelSymbols ?? false);
        using var parsed = JsonDocument.Parse(prepared.Json);
        var overrides = parsed.RootElement.GetProperty("savedOverrides").GetRawText();
        var fingerprint = string.Join("|", "template-thumbnail-v3", TemplateThumbnailSample.Version,
            _settings.TargetLongEdge.ToString(System.Globalization.CultureInfo.InvariantCulture),
            snapshot.PresetRevision.ToUpperInvariant(), overrides);
        if (formattingOptions.CameraModelSymbols) {
            fingerprint += "|camera-model-symbols";
        }
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)));
        return new TemplateThumbnailRequest(key,
            _builder.Build(snapshot.BaseTemplateSnapshot, snapshot.SavedOverrides, snapshot.DefaultsSnapshot),
            _settings.TargetLongEdge) { FormattingOptions = formattingOptions };
    }
}
