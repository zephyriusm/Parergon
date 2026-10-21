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
    private readonly TemplatePreviewRegistry? _previews;

    public TemplateThumbnailRequestFactory(
        UserTemplateSerializer serializer,
        EffectiveTemplateBuilder builder,
        TemplateThumbnailSettings settings,
        ApplicationConfigurationService? configuration = null,
        TemplatePreviewRegistry? previews = null) {
        _serializer = serializer;
        _builder = builder;
        _settings = settings;
        _configuration = configuration;
        _previews = previews;
    }

    public TemplateThumbnailRequest CreateForPreset(TemplateLoadResult preset,
        MetadataFormattingOptions? formattingOptions = null, bool useRegisteredSample = true) {
        ArgumentNullException.ThrowIfNull(preset);
        var document = _serializer.Create(
            "d6c75b39108b48269d1f61f137b61f1b", "Preview", preset.Template.Id,
            preset.Template, preset.Capabilities, _builder.DefaultsSnapshot,
            new RuntimeTemplateOverrides(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        return Create(document, formattingOptions, useRegisteredSample, isPreset: true) with {
            UseRegisteredPreview = useRegisteredSample,
        };
    }

    public TemplateThumbnailRequest CreateForUser(UserTemplateDocument document,
        MetadataFormattingOptions? formattingOptions = null, bool useRegisteredSample = true) =>
        Create(document, formattingOptions, useRegisteredSample, isPreset: false);

    private TemplateThumbnailRequest Create(UserTemplateDocument document,
        MetadataFormattingOptions? formattingOptions, bool useRegisteredSample, bool isPreset) {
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
        if (!isPreset) {
            fingerprint += "|saved-preview";
        }
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)));
        var request = new TemplateThumbnailRequest(key,
            _builder.Build(snapshot.BaseTemplateSnapshot, snapshot.SavedOverrides, snapshot.DefaultsSnapshot),
            _settings.TargetLongEdge) { FormattingOptions = formattingOptions };
        var sample = useRegisteredSample ? _previews?.TryGetSample(snapshot.PresetId) : null;
        return sample is null ? request : AttachSample(request, sample);
    }

    internal static TemplateThumbnailRequest AttachSample(TemplateThumbnailRequest request, TemplatePreviewSample sample) =>
        request with {
            Sample = sample,
            Key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Key + "|" + sample.Identity))),
        };
}
