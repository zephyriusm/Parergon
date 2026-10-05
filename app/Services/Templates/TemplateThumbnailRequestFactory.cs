using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Templates;

public sealed class TemplateThumbnailRequestFactory {
    private readonly UserTemplateSerializer _serializer;
    private readonly EffectiveTemplateBuilder _builder;
    private readonly TemplateThumbnailSettings _settings;

    public TemplateThumbnailRequestFactory(
        UserTemplateSerializer serializer,
        EffectiveTemplateBuilder builder,
        TemplateThumbnailSettings settings) {
        _serializer = serializer;
        _builder = builder;
        _settings = settings;
    }

    public TemplateThumbnailRequest CreateForPreset(TemplateLoadResult preset) {
        ArgumentNullException.ThrowIfNull(preset);
        var document = _serializer.Create(
            "d6c75b39108b48269d1f61f137b61f1b", "Preview", preset.Template.Id,
            preset.Template, preset.Capabilities, _builder.DefaultsSnapshot,
            new RuntimeTemplateOverrides(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        return CreateForUser(document);
    }

    public TemplateThumbnailRequest CreateForUser(UserTemplateDocument document) {
        // This boundary validates and detaches all nested collections before a
        // worker can read them. Working drafts never enter the thumbnail path.
        var json = _serializer.Serialize(document);
        var snapshot = _serializer.Deserialize(json);
        using var parsed = JsonDocument.Parse(json);
        var overrides = parsed.RootElement.GetProperty("savedOverrides").GetRawText();
        var fingerprint = string.Join("|", "template-thumbnail-v3", TemplateThumbnailSample.Version,
            _settings.TargetLongEdge.ToString(System.Globalization.CultureInfo.InvariantCulture),
            snapshot.PresetRevision.ToUpperInvariant(), overrides);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)));
        return new TemplateThumbnailRequest(key,
            _builder.Build(snapshot.BaseTemplateSnapshot, snapshot.SavedOverrides, snapshot.DefaultsSnapshot),
            _settings.TargetLongEdge);
    }
}
