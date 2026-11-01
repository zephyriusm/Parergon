using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Services.Templates;
using Parergon.App.Services.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class UserTemplateSerializerTests {
    private readonly UserTemplateSerializer _serializer = new();
    private static readonly DateTimeOffset SavedAt = new(2026, 9, 17, 8, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Full_configuration_round_trips_without_flattening_the_original_geometry() {
        var document = CreateDocument(CreateRichOverrides());
        var reloaded = _serializer.Deserialize(_serializer.Serialize(document));
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator(), reloaded.DefaultsSnapshot)
            .Build(reloaded.BaseTemplateSnapshot, reloaded.SavedOverrides);

        Assert.Equal(document.Id, reloaded.Id);
        Assert.Equal(document.PresetRevision, reloaded.PresetRevision);
        Assert.Equal(10m, reloaded.BaseTemplateSnapshot.Frame.Bottom.Percent);
        Assert.Equal(FrameSideType.InfoBar, effective.Frame.Left.Type);
        Assert.Equal(10m, effective.Frame.Left.TemplatePercent);
        Assert.Equal(16m, effective.Frame.Left.Percent);
        Assert.Equal(new NormalizedIntensity(0.73m), effective.Background.Blur);
        Assert.Equal(new NormalizedIntensity(0.26m), effective.Background.Shadow);
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(document.SavedOverrides, reloaded.SavedOverrides));

        var bar = reloaded.SavedOverrides.InfoBars[0];
        Assert.Equal(new SeparatorOverride(SeparatorOverrideMode.Explicit, " · "), bar.DefaultSeparatorOverride);
        Assert.Equal(ContentMode.Custom, bar.Items[0].ContentMode);
        Assert.Equal(SeparatorOverrideMode.None, bar.Items[0].SeparatorOverride!.Mode);
        Assert.Equal(ContentMode.Standard, bar.Leaves[0].ContentMode);
        Assert.Equal(SeparatorOverrideMode.Inherit, bar.Leaves[0].SeparatorOverride!.Mode);
        Assert.IsType<MetadataField>(bar.Leaves[0].ContentOverride!.Segments[0]);
        Assert.IsType<AutoLogoSource>(reloaded.SavedOverrides.Logos[0].Source);
        Assert.IsType<RegisteredLogoSource>(reloaded.SavedOverrides.Logos[1].Source);
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("none")]
    [InlineData("registered")]
    public void Logo_sources_have_an_explicit_lossless_protocol(string type) {
        LogoSource source = type switch {
            "auto" => LogoSource.Auto,
            "none" => LogoSource.None,
            _ => LogoSource.Registered("brand.nikon"),
        };
        var document = CreateDocument(new RuntimeTemplateOverrides {
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo1,
                InfoBarId = "bottom-info",
                ItemId = "primary-logo",
                Source = source,
            }],
        });
        var json = _serializer.Serialize(document);
        var node = JsonNode.Parse(json)!;
        Assert.Equal(type, node["savedOverrides"]!["logos"]![0]!["source"]!["type"]!.GetValue<string>());
        Assert.Equal(source, _serializer.Deserialize(json).SavedOverrides.Logos[0].Source);
    }

    [Fact]
    public void Logo_connector_text_round_trips_in_a_saved_child_template() {
        var document = CreateDocument(new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride {
                    ItemId = "logo-connector",
                    Active = true,
                    ConnectorText = "和 /",
                }],
            }],
        });

        var reloaded = _serializer.Deserialize(_serializer.Serialize(document));
        var connector = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(reloaded.BaseTemplateSnapshot, reloaded.SavedOverrides)
            .InfoBars.SelectMany(bar => bar.Items)
            .OfType<EffectiveConnectorInfoBarItem>()
            .Single(item => item.Id == "logo-connector");

        Assert.Equal("和 /", reloaded.SavedOverrides.InfoBars.Single().Items.Single().ConnectorText);
        Assert.True(connector.IsActive);
        Assert.Equal("和 /", connector.Symbol);
    }

    [Fact]
    public void Creation_copies_mutable_data_and_does_not_follow_future_preset_changes() {
        var loaded = LoadClassic();
        var overrides = CreateRichOverrides();
        var document = CreateDocument(overrides, loaded);
        var json = _serializer.Serialize(document);
        loaded.Template.Tags.Clear();
        loaded.Template.InfoBars[0].Items.Clear();
        overrides.InfoBars[0].Items[0].ContentOverride!.Segments.Clear();
        overrides.Logos.Clear();

        Assert.NotEmpty(document.BaseTemplateSnapshot.InfoBars[0].Items);
        Assert.NotEmpty(document.BaseTemplateSnapshot.Tags);
        Assert.NotEmpty(document.SavedOverrides.InfoBars[0].Items[0].ContentOverride!.Segments);
        Assert.Equal(2, document.SavedOverrides.Logos.Count);
        Assert.Equal(json, _serializer.Serialize(document));
        Assert.Equal(json, _serializer.Serialize(_serializer.Deserialize(json)));
    }

    [Theory]
    [InlineData("classic_camera")]
    [InlineData("bury_frame")]
    [InlineData("minimal")]
    public void Capability_snapshot_resolves_to_the_same_editor_surface(string templateDirectory) {
        var loaded = new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", templateDirectory, "template.json"));
        var document = CreateDocument(loaded: loaded);
        var capabilities = _serializer.ResolveCapabilities(_serializer.Deserialize(_serializer.Serialize(document)));

        Assert.Equal(loaded.Capabilities.Count, capabilities.Count);
        for (var index = 0; index < capabilities.Count; index++) {
            var expected = loaded.Capabilities[index];
            var actual = capabilities[index];
            Assert.Equal(expected.PropertyKey, actual.PropertyKey);
            Assert.Equal(expected.Mode, actual.Mode);
            Assert.Equal(expected.Target is null ? null : expected.Target with { DefaultContent = null },
                actual.Target is null ? null : actual.Target with { DefaultContent = null });
            Assert.True(TextContentUtilities.AreEqual(expected.Target?.DefaultContent, actual.Target?.DefaultContent));
            Assert.Equal(expected.AllowedValues, actual.AllowedValues);
            Assert.Equal(expected.AllowedBackgroundModes, actual.AllowedBackgroundModes);
            Assert.Equal(expected.AllowedContentSources, actual.AllowedContentSources);
            Assert.Equal(expected.AllowedMetadataFields, actual.AllowedMetadataFields);
            Assert.Equal(expected.AllowedFontIds, actual.AllowedFontIds);
            Assert.Equal(expected.Editable, actual.Editable);
            Assert.Equal(expected.AllowDisable, actual.AllowDisable);
            Assert.Equal(expected.AllowMetadataField, actual.AllowMetadataField);
            Assert.Equal(expected.AllowLiteralText, actual.AllowLiteralText);
            Assert.Equal(expected.AllowPreset, actual.AllowPreset);
            Assert.Equal(expected.AllowCustomTemplate, actual.AllowCustomTemplate);
            Assert.Equal(expected.AllowAuto, actual.AllowAuto);
            Assert.Equal(expected.AllowNone, actual.AllowNone);
            Assert.Equal(expected.Minimum, actual.Minimum);
            Assert.Equal(expected.Maximum, actual.Maximum);
            Assert.Equal(expected.Step, actual.Step);
        }
    }

    [Fact]
    public void Revision_tracks_all_baseline_snapshots_but_not_user_name_edits_or_timestamps() {
        var loaded = LoadClassic();
        var first = CreateDocument(loaded: loaded);
        var second = _serializer.Create(
            Guid.NewGuid().ToString("N"), "Another name", loaded.Template.Id,
            loaded.Template, loaded.Capabilities, BuiltInTemplateDefaults.Standard,
            CreateRichOverrides(), SavedAt, SavedAt.AddDays(1));
        Assert.Equal(first.PresetRevision, second.PresetRevision);

        var changedDefaults = CreateDocument(loaded: loaded, defaults: new BuiltInTemplateDefaults { BorderPercent = 3m });
        Assert.NotEqual(first.PresetRevision, changedDefaults.PresetRevision);
        var noCapabilities = _serializer.Create(
            Guid.NewGuid().ToString("N"), "No editor", loaded.Template.Id,
            loaded.Template, ResolvedCapabilitySet.Empty, BuiltInTemplateDefaults.Standard,
            new RuntimeTemplateOverrides(), SavedAt, SavedAt);
        Assert.NotEqual(first.PresetRevision, noCapabilities.PresetRevision);
        loaded.Template.Tags.Add("updated");
        Assert.NotEqual(first.PresetRevision, CreateDocument(loaded: loaded).PresetRevision);
    }

    [Theory]
    [InlineData("schemaVersion")]
    [InlineData("baseTemplateSnapshot")]
    [InlineData("capabilitiesSnapshot")]
    public void Unsupported_document_and_snapshot_versions_are_rejected(string target) {
        var root = ToNode(CreateDocument());
        if (target == "schemaVersion") {
            root[target] = 99;
        }
        else {
            root[target]!["formatVersion"] = 99;
        }
        Assert.Throws<JsonException>(() => _serializer.Deserialize(root.ToJsonString()));
    }

    [Theory]
    [InlineData("id", "../child")]
    [InlineData("id", "00000000000000000000000000000000")]
    [InlineData("id", "ABCDEF12345678901234567890123456")]
    [InlineData("name", " ")]
    [InlineData("name", " untrimmed ")]
    [InlineData("presetId", "another-preset")]
    [InlineData("presetRevision", "invalid")]
    public void Invalid_document_identity_is_rejected(string key, string value) {
        var root = ToNode(CreateDocument());
        root[key] = value;
        Assert.Throws<JsonException>(() => _serializer.Deserialize(root.ToJsonString()));
    }

    [Fact]
    public void All_default_fields_must_be_explicit_to_prevent_future_default_drift() {
        foreach (var path in new[] {
            new[] { "borderPercent" },
            new[] { "borderColor" },
            new[] { "background" },
            new[] { "background", "mode" },
            new[] { "background", "blur" },
            new[] { "background", "shadow" },
            new[] { "metadataDefaults" },
            new[] { "metadataDefaults", "onMissing" },
        }) {
            var root = ToNode(CreateDocument());
            var parent = root["defaultsSnapshot"]!.AsObject();
            if (path.Length == 2) {
                parent = parent[path[0]]!.AsObject();
            }
            parent.Remove(path[^1]);
            Assert.Throws<JsonException>(() => _serializer.Deserialize(root.ToJsonString()));
        }
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("null-list")]
    [InlineData("null-element")]
    [InlineData("unknown-target")]
    [InlineData("duplicate-item")]
    [InlineData("invalid-enum")]
    [InlineData("numeric-enum")]
    [InlineData("invalid-range")]
    [InlineData("capability-range")]
    [InlineData("invalid-intensity")]
    [InlineData("invalid-logo")]
    [InlineData("font-path")]
    [InlineData("timestamp")]
    [InlineData("baseline-change")]
    public void Malformed_or_semantically_invalid_saved_data_is_rejected(string error) {
        var root = ToNode(CreateDocument(CreateRichOverrides()));
        var patch = root["savedOverrides"]!;
        switch (error) {
            case "unknown": root["extra"] = true; break;
            case "null-list": patch["infoBars"] = null; break;
            case "null-element": patch["infoBars"]!.AsArray().Add((JsonNode?)null); break;
            case "unknown-target": patch["infoBars"]![0]!["items"]![0]!["itemId"] = "missing"; break;
            case "duplicate-item":
                patch["infoBars"]![0]!["items"]!.AsArray().Add(patch["infoBars"]![0]!["items"]![0]!.DeepClone());
                break;
            case "invalid-enum": patch["infoBars"]![0]!["items"]![0]!["contentMode"] = "future"; break;
            case "numeric-enum": patch["backgroundModeOverride"] = 1; break;
            case "invalid-range": patch["infoBarSize"]!["percent"] = -1; break;
            case "capability-range": patch["infoBarSize"]!["percent"] = 31; break;
            case "invalid-intensity": patch["backgroundBlurOverride"] = 1.1m; break;
            case "invalid-logo": patch["logos"]![0]!["source"]!["assetId"] = "extra"; break;
            case "font-path": patch["infoBars"]![0]!["items"]![0]!["fontId"] = "C:/fonts/custom.ttf"; break;
            case "timestamp": root["updatedAt"] = SavedAt.AddSeconds(-1); break;
            case "baseline-change": root["baseTemplateSnapshot"]!["frame"]!["bottom"]!["percent"] = 11; break;
        }
        Assert.Throws<JsonException>(() => _serializer.Deserialize(root.ToJsonString()));
    }

    [Fact]
    public void Duplicate_json_properties_and_missing_required_metadata_are_rejected() {
        var json = _serializer.Serialize(CreateDocument());
        Assert.Throws<JsonException>(() => _serializer.Deserialize(json.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 1, \"schemaVersion\": 1", StringComparison.Ordinal)));
        var root = JsonNode.Parse(json)!.AsObject();
        root.Remove("createdAt");
        Assert.Throws<JsonException>(() => _serializer.Deserialize(root.ToJsonString()));
    }

    [Fact]
    public void Serialization_validates_in_memory_candidates_as_strictly_as_loaded_data() {
        var document = CreateDocument();
        Assert.Throws<JsonException>(() => _serializer.Serialize(document with { SchemaVersion = 2 }));
        Assert.Throws<JsonException>(() => _serializer.Serialize(document with { Name = new string('x', 81) }));
        Assert.Throws<JsonException>(() => _serializer.Serialize(document with { UpdatedAt = SavedAt.AddMinutes(-1) }));
        Assert.Throws<JsonException>(() => _serializer.Serialize(document with {
            SavedOverrides = new RuntimeTemplateOverrides { BackgroundModeOverride = (BackgroundMode)900 },
        }));
        document.BaseTemplateSnapshot.Tags.Add("modified");
        Assert.Throws<JsonException>(() => _serializer.Serialize(document));
    }

    [Fact]
    public void Prepared_snapshot_matches_the_protocol_round_trip_and_resolved_capabilities() {
        var document = CreateDocument(CreateRichOverrides());
        var json = _serializer.Serialize(document);
        var roundTripped = _serializer.Deserialize(json);
        var expectedCapabilities = _serializer.ResolveCapabilities(roundTripped);

        var prepared = _serializer.Prepare(document);

        Assert.Equal(json, prepared.Json);
        Assert.Equal(json, _serializer.Serialize(prepared.Document));
        Assert.Equal(json, _serializer.Serialize(roundTripped));
        Assert.Equal(document.PresetRevision, prepared.Document.PresetRevision);
        Assert.Equal(JsonSerializer.Serialize(expectedCapabilities), JsonSerializer.Serialize(prepared.Capabilities));
    }

    [Fact]
    public void Legacy_v6_serialized_bytes_and_revision_match_the_preparation_baseline() {
        var loaded = LoadClassic() with {
            Template = new TemplateJsonSerializer().Deserialize(File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "fixtures", "classic_camera_v6.json"))),
        };
        var defaults = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).DefaultsSnapshot;
        var document = _serializer.Create(
            "d6c75b39108b48269d1f61f137b61f1b", "Snapshot compatibility", loaded.Template.Id,
            loaded.Template, loaded.Capabilities, defaults, new RuntimeTemplateOverrides(),
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

        var json = _serializer.Serialize(document);

        Assert.Equal("D54B31F286A01F8D38A65D3C992BD95F2429D62BCDA5F42DB68119D3C4146B7D", document.PresetRevision);
        Assert.Equal("125ACDC18759CC420747A3FDA6890A2CF6C9BBF123C53927FF12E42714A32CE2",
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))));
    }

    [Fact]
    public void Preparation_and_opening_a_session_detach_nested_input_collections() {
        var document = CreateDocument(CreateRichOverrides());
        var prepared = _serializer.Prepare(document);
        var service = CreateSessionService();
        var session = service.OpenSession(document);
        var capabilitiesJson = JsonSerializer.Serialize(prepared.Capabilities);

        document.BaseTemplateSnapshot.Tags.Add("changed after opening");
        document.BaseTemplateSnapshot.InfoBars[0].Items.Clear();
        document.CapabilitiesSnapshot.Properties!.Clear();
        document.SavedOverrides.InfoBars[0].Items[0].ContentOverride!.Segments.Clear();
        document.SavedOverrides.Logos.Clear();

        Assert.Equal(prepared.Json, _serializer.Serialize(prepared.Document));
        Assert.Equal(capabilitiesJson, JsonSerializer.Serialize(prepared.Capabilities));
        Assert.Equal(capabilitiesJson, JsonSerializer.Serialize(session.Capabilities));
        Assert.DoesNotContain("changed after opening", session.BaseTemplate.Tags);
        Assert.NotEmpty(session.BaseTemplate.InfoBars[0].Items);
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(prepared.Document.SavedOverrides, session.SavedOverrides));
        Assert.Equal(2, session.SavedOverrides.Logos.Count);
    }

    [Theory]
    [InlineData("json-tree-before-schema")]
    [InlineData("schema-before-name")]
    [InlineData("name-before-corners")]
    [InlineData("corners-before-revision")]
    [InlineData("capability-before-revision")]
    [InlineData("revision")]
    public void Preparation_and_session_opening_preserve_protocol_validation_failures(string error) {
        var document = CreateDocument();
        var fractionalCorners = new RuntimeTemplateOverrides {
            PhotoCorners = new PhotoCornersRuntimeOverride(true, 7.1m),
        };
        var invalid = error switch {
            "json-tree-before-schema" => document with {
                SchemaVersion = 2,
                SavedOverrides = new RuntimeTemplateOverrides { InfoBars = null! },
            },
            "schema-before-name" => document with { SchemaVersion = 2, Name = " untrimmed " },
            "name-before-corners" => document with { Name = " untrimmed ", SavedOverrides = fractionalCorners },
            "corners-before-revision" => document with { SavedOverrides = fractionalCorners, PresetRevision = "invalid" },
            "capability-before-revision" => document with {
                PresetRevision = "invalid",
                SavedOverrides = new RuntimeTemplateOverrides {
                    InfoBarSize = new InfoBarSizeRuntimeOverride { InfoBarId = "bottom-info", Percent = 31m },
                },
            },
            _ => document with { PresetRevision = "invalid" },
        };
        var expected = Assert.Throws<JsonException>(() =>
            _serializer.ResolveCapabilities(_serializer.Deserialize(_serializer.Serialize(invalid))));

        var preparationError = Assert.Throws<JsonException>(() => _serializer.Prepare(invalid));
        var sessionError = Assert.Throws<JsonException>(() => CreateSessionService().OpenSession(invalid));

        Assert.Equal(expected.Message, preparationError.Message);
        Assert.Equal(expected.Message, sessionError.Message);
        Assert.Equal(expected.InnerException?.GetType(), preparationError.InnerException?.GetType());
        Assert.Equal(expected.InnerException?.GetType(), sessionError.InnerException?.GetType());
    }

    [Theory]
    [InlineData("7.1", 7)]
    [InlineData("7.5", 8)]
    [InlineData("49.9", 50)]
    public void Preparation_preserves_legacy_load_upgrades_and_rejects_fractional_in_memory_edits(
        string legacyRadius, int expectedRadius) {
        var radius = decimal.Parse(legacyRadius, System.Globalization.CultureInfo.InvariantCulture);
        var document = CreateDocument(new RuntimeTemplateOverrides {
            PhotoCorners = new PhotoCornersRuntimeOverride(true, 12m),
        });
        var root = ToNode(document);
        root["savedOverrides"]!["photoCorners"]!["radiusLogical"] = radius;
        var upgraded = _serializer.Deserialize(root.ToJsonString());

        var prepared = _serializer.Prepare(upgraded);

        Assert.Equal(new PhotoCornersRuntimeOverride(true, expectedRadius), prepared.Document.SavedOverrides.PhotoCorners);
        Assert.Equal(_serializer.Serialize(upgraded), prepared.Json);
        Assert.Equal(prepared.Json, _serializer.Serialize(_serializer.Deserialize(prepared.Json)));

        var edited = document with {
            SavedOverrides = new RuntimeTemplateOverrides {
                PhotoCorners = new PhotoCornersRuntimeOverride(true, radius),
            },
        };
        var expected = Assert.Throws<JsonException>(() => _serializer.Serialize(edited));
        Assert.Equal(expected.Message, Assert.Throws<JsonException>(() => _serializer.Prepare(edited)).Message);
    }

    private UserTemplateService CreateSessionService() {
        var repository = new UserTemplateRepository(_serializer, new UserTemplateStoreOptions {
            DirectoryPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
        });
        return new UserTemplateService(_serializer, repository);
    }

    private UserTemplateDocument CreateDocument(
        RuntimeTemplateOverrides? overrides = null,
        TemplateLoadResult? loaded = null,
        BuiltInTemplateDefaults? defaults = null) {
        loaded ??= LoadClassic();
        return _serializer.Create(
            Guid.NewGuid().ToString("N"), "Travel signature", loaded.Template.Id,
            loaded.Template, loaded.Capabilities, defaults ?? BuiltInTemplateDefaults.Standard,
            overrides ?? new RuntimeTemplateOverrides(), SavedAt, SavedAt);
    }

    private JsonObject ToNode(UserTemplateDocument document) {
        return JsonNode.Parse(_serializer.Serialize(document))!.AsObject();
    }

    private static TemplateLoadResult LoadClassic() {
        return new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
    }

    private static RuntimeTemplateOverrides CreateRichOverrides() {
        return new RuntimeTemplateOverrides {
            InfoBarPosition = new InfoBarPositionRuntimeOverride { InfoBarId = "bottom-info", Side = CanvasSide.Left },
            InfoBarSize = new InfoBarSizeRuntimeOverride { InfoBarId = "bottom-info", Percent = 16m },
            SidebarWidth = new SidebarWidthRuntimeOverride { Percent = 3m },
            BackgroundModeOverride = BackgroundMode.Black,
            BackgroundBlurOverride = new NormalizedIntensity(0.73m),
            BackgroundShadowOverride = new NormalizedIntensity(0.26m),
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " · "),
                Items = [new InfoBarItemRuntimeOverride {
                    ItemId = "camera-model",
                    FontId = "font.pingfang-sc.medium",
                    FontSizePt = 13m,
                    Color = ArgbColor.Parse("#FF123456"),
                    ContentMode = ContentMode.Custom,
                    SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.None),
                    ContentOverride = new TextContent {
                        Segments = [new LiteralText { Priority = 2, Value = "Signature / " }, new MetadataField { Priority = 1, Source = "camera.model" }],
                    },
                }, new InfoBarItemRuntimeOverride {
                    ItemId = "logo-connector",
                    Active = true,
                }],
                Leaves = [new InfoBarLeafRuntimeOverride {
                    CombinationItemId = "shooting-metadata",
                    LeafId = "shoot-time",
                    ContentMode = ContentMode.Standard,
                    SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Inherit),
                    ContentOverride = new TextContent {
                        Segments = [new MetadataField { Priority = 1, Source = "capture.dateTimeOriginal", DateFormat = "yyyy-MM-dd" }],
                    },
                }],
            }],
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo1,
                InfoBarId = "bottom-info",
                ItemId = "primary-logo",
                Source = LogoSource.Auto,
            }, new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo2,
                InfoBarId = "bottom-info",
                ItemId = "secondary-logo",
                Source = LogoSource.Registered("brand.nikon"),
            }],
        };
    }
}
