using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class OverlayFrameTests {
    private const string OverlayId = "parameter-overlay";
    private const string InfoBarId = "overlay-info";
    private const string ItemId = "shooting-params";
    private readonly WatermarkTemplateValidator _validator = new();
    private readonly TemplateJsonSerializer _serializer = new();

    [Fact]
    public void PresetExposesNinePositionsAndOneMetadataOnlyContentTarget() {
        var loaded = LoadOverlay();
        var position = Assert.Single(loaded.Capabilities, capability => capability.PropertyKey is OverlayPositionKey);
        var content = Assert.Single(loaded.Capabilities, capability => capability.PropertyKey is ContentSourceKey);

        Assert.Equal("overlay-frame", loaded.Template.Id);
        Assert.Equal("overlay.position", position.PropertyKey.CanonicalName);
        Assert.Equal(CapabilityMode.Editable, position.Mode);
        Assert.Equal(OverlayId, position.Target!.OverlayId);
        Assert.Equal(Enum.GetValues<OverlayAnchor>(), position.AllowedOverlayAnchors);
        Assert.True(content.Editable);
        Assert.True(content.AllowMetadataField);
        Assert.False(content.AllowLiteralText);
        Assert.Equal(ItemId, content.Target!.ItemId);
        Assert.Equal(InfoBarId, content.Target.InfoBarId);
        Assert.DoesNotContain(loaded.Capabilities, capability => capability.PropertyKey is LogoSourceKey
            or SidebarWidthKey or InfoBarSizeKey or InfoBarPositionKey);
        Assert.DoesNotContain(loaded.Template.InfoBars.SelectMany(infoBar => infoBar.Items),
            item => item is LogoInfoBarItem);
    }

    [Fact]
    public void DefaultCompositionKeepsThePhotoSizeAndRendersFourWhiteLinesOnATransparentBackground() {
        var size = new RasterImageSize(2000, 1500);
        var composition = BuildComposition(BuildEffective(), size, ShootingMetadata());
        var infoBar = Assert.Single(composition.InfoBarPlacements);
        var lines = Lines(composition);

        Assert.Equal(size, composition.Layout.CanvasSize);
        Assert.Equal(new PixelRect(0, 0, size.Width, size.Height), composition.Layout.ImageBounds);
        Assert.All(new[] {
            composition.Layout.Frame.Top, composition.Layout.Frame.Right,
            composition.Layout.Frame.Bottom, composition.Layout.Frame.Left,
        }, side => Assert.Equal(FrameSideType.None, side.Type));
        Assert.True(infoBar.BackgroundColor is null || infoBar.BackgroundColor.Value.Alpha == 0);
        Assert.Equal(["50mm", "F 2.8", "1/125s", "ISO 400"], lines.Select(line => line.Text));
        Assert.Equal(4, infoBar.Items.Count);
        Assert.All(lines, line => {
            Assert.True(line.AutoForeground);
            Assert.DoesNotContain('\n', line.Text);
            Assert.DoesNotContain('\r', line.Text);
        });
        AssertConsecutiveLines(lines);
        AssertFullyVisible(composition);
    }

    [Theory]
    [InlineData(OverlayAnchor.TopLeft, 0, 0)]
    [InlineData(OverlayAnchor.TopCenter, 1, 0)]
    [InlineData(OverlayAnchor.TopRight, 2, 0)]
    [InlineData(OverlayAnchor.CenterLeft, 0, 1)]
    [InlineData(OverlayAnchor.Center, 1, 1)]
    [InlineData(OverlayAnchor.CenterRight, 2, 1)]
    [InlineData(OverlayAnchor.BottomLeft, 0, 2)]
    [InlineData(OverlayAnchor.BottomCenter, 1, 2)]
    [InlineData(OverlayAnchor.BottomRight, 2, 2)]
    public void EachAnchorPlacesTheContentAtTheCorrespondingPhotoPositionAndAlignsItsColumn(
        OverlayAnchor anchor, int column, int row) {
        var size = new RasterImageSize(2000, 1500);
        var effective = BuildEffective(PositionOverride(anchor));
        var composition = BuildComposition(effective, size, ShootingMetadata());
        var bounds = Assert.Single(composition.Layout.Overlays).Bounds;
        var lines = Lines(composition);
        const double inset = 60d;
        var expectedX = column switch {
            0 => inset,
            1 => (size.Width - bounds.Width) / 2d,
            _ => size.Width - inset - bounds.Width,
        };
        var expectedY = row switch {
            0 => inset,
            1 => (size.Height - bounds.Height) / 2d,
            _ => size.Height - inset - bounds.Height,
        };

        Assert.InRange(Math.Abs(expectedX - bounds.X), 0d, 1d);
        Assert.InRange(Math.Abs(expectedY - bounds.Y), 0d, 1d);
        Assert.Equal(anchor, Assert.Single(effective.Overlays).Anchor);
        foreach (var line in lines) {
            var actual = column switch {
                0 => line.Bounds.X,
                1 => line.Bounds.X + line.Bounds.Width / 2d,
                _ => line.Bounds.X + line.Bounds.Width,
            };
            var expected = column switch {
                0 => bounds.X,
                1 => bounds.X + bounds.Width / 2d,
                _ => bounds.X + bounds.Width,
            };
            Assert.InRange(Math.Abs(expected - actual), 0d, 1d);
        }
        AssertConsecutiveLines(lines);
        AssertFullyVisible(composition);
    }

    [Fact]
    public void OverhangingInkFitsWithoutOverlappingRowsAndSelectionOrderOverridesPriority() {
        var selected = new TextContent { Segments = [
            new MetadataField { Source = MetadataFieldNames.ExposureIso, Priority = 100 },
            new MetadataField { Source = MetadataFieldNames.ExposureAperture, Priority = 900 },
            new MetadataField { Source = MetadataFieldNames.ExposureFocalLength, Priority = 400 },
        ] };
        foreach (var anchor in Enum.GetValues<OverlayAnchor>()) {
            var effective = BuildEffective(new RuntimeTemplateOverrides {
                OverlayPosition = new OverlayPositionRuntimeOverride { OverlayId = OverlayId, Anchor = anchor },
                InfoBars = ContentOverride(selected).InfoBars,
            });
            var composition = BuildComposition(effective, new RasterImageSize(2000, 1500), ShootingMetadata(),
                new OverhangingTextMeasurementService());
            var lines = Lines(composition);
            var overlay = Assert.Single(composition.Layout.Overlays).Bounds;

            Assert.Equal(["ISO 400", "F 2.8", "50mm"], lines.Select(line => line.Text));
            double? previousInkBottom = null;
            foreach (var line in lines) {
                // Native centers its original font line box in Bounds before adding the ascender.
                var baseline = line.Bounds.Y + (line.Bounds.Height - 10d) / 2d + 8d;
                var inkLeft = line.Bounds.X - 3d;
                var inkRight = line.Bounds.X + line.Bounds.Width + 4d;
                var inkTop = baseline - 12d;
                var inkBottom = baseline + 4d;
                var clip = line.ClipBounds;

                Assert.Equal(10d, line.Bounds.Height);
                Assert.InRange(inkLeft, clip.X, clip.X + clip.Width);
                Assert.InRange(inkRight, clip.X, clip.X + clip.Width);
                Assert.InRange(inkTop, clip.Y, clip.Y + clip.Height);
                Assert.InRange(inkBottom, clip.Y, clip.Y + clip.Height);
                if (previousInkBottom is { } previousBottom) {
                    Assert.True(inkTop >= previousBottom);
                }
                previousInkBottom = inkBottom;

                var actualAlignment = anchor switch {
                    OverlayAnchor.TopLeft or OverlayAnchor.CenterLeft or OverlayAnchor.BottomLeft => inkLeft,
                    OverlayAnchor.TopCenter or OverlayAnchor.Center or OverlayAnchor.BottomCenter => (inkLeft + inkRight) / 2d,
                    _ => inkRight,
                };
                var expectedAlignment = anchor switch {
                    OverlayAnchor.TopLeft or OverlayAnchor.CenterLeft or OverlayAnchor.BottomLeft => overlay.X,
                    OverlayAnchor.TopCenter or OverlayAnchor.Center or OverlayAnchor.BottomCenter => overlay.X + overlay.Width / 2d,
                    _ => overlay.X + overlay.Width,
                };
                Assert.Equal(expectedAlignment, actualAlignment, 10);
            }
            AssertFullyVisible(composition);
        }
    }

    [Theory]
    [InlineData(2000, 1000)]
    [InlineData(1000, 2000)]
    [InlineData(2000, 2000)]
    [InlineData(2005, 997)]
    public void PhotoLongEdgeControlsBothEdgeInsetsAcrossPortraitLandscapeAndOddSizes(int width, int height) {
        var size = new RasterImageSize(width, height);
        var composition = BuildComposition(BuildEffective(), size, ShootingMetadata());
        var bounds = Assert.Single(composition.Layout.Overlays).Bounds;
        var expectedInset = Math.Max(width, height) * 0.03d;

        Assert.Equal(size, composition.Layout.CanvasSize);
        Assert.InRange(Math.Abs(expectedInset - (width - bounds.X - bounds.Width)), 0d, 1d);
        Assert.InRange(Math.Abs(expectedInset - (height - bounds.Y - bounds.Height)), 0d, 1d);
        AssertFullyVisible(composition);
    }

    [Fact]
    public void ContentSelectionReordersParametersAndAddsOrRemovesRowsThroughTheEditPipeline() {
        var loaded = LoadOverlay();
        var service = CreateEditService();
        var selected = MetadataContent(MetadataFieldNames.ExposureIso, MetadataFieldNames.CameraModel,
            MetadataFieldNames.ExposureShutterSpeed, MetadataFieldNames.ExposureAperture,
            MetadataFieldNames.ExposureFocalLength);
        var result = service.Apply(loaded.Template, new RuntimeTemplateOverrides(), loaded.Capabilities, 7,
            new PropertyEditCommand(new ContentSourceKey(), new ContentTextValue(selected),
                new WatermarkPropertyTarget(InfoBarId, ItemId)));

        Assert.True(result.Status == PropertyEditStatus.Committed, result.Error);
        var composition = BuildComposition(result.CandidateEffectiveTemplate!, new RasterImageSize(2000, 1500), ShootingMetadata());
        Assert.Equal(["ISO 400", "Nikon Zf", "1/125s", "F 2.8", "50mm"], Lines(composition).Select(line => line.Text));
        AssertConsecutiveLines(Lines(composition));
        AssertFullyVisible(composition);

        var reduced = service.Apply(loaded.Template, result.CandidateOverrides!, loaded.Capabilities,
            result.Revision!.Value, new PropertyEditCommand(new ContentSourceKey(),
                new ContentTextValue(MetadataContent(MetadataFieldNames.ExposureAperture)),
                new WatermarkPropertyTarget(InfoBarId, ItemId)));
        Assert.True(reduced.Status == PropertyEditStatus.Committed, reduced.Error);
        var reducedComposition = BuildComposition(reduced.CandidateEffectiveTemplate!, new RasterImageSize(2000, 1500), ShootingMetadata());
        Assert.Equal("F 2.8", Assert.Single(Lines(reducedComposition)).Text);
        Assert.True(Assert.Single(reducedComposition.Layout.Overlays).Bounds.Height
            < Assert.Single(composition.Layout.Overlays).Bounds.Height);
        Assert.Equal(4, GetTemplateText(loaded.Template).Content.Segments.Count);
    }

    [Fact]
    public void MissingParametersLeaveOnlyVisibleRowsWithoutBlankLineGaps() {
        var size = new RasterImageSize(2000, 1500);
        var missing = BuildComposition(BuildEffective(), size, new ImageMetadata { Aperture = 2.8, Iso = 400 });
        var selected = BuildComposition(BuildEffective(ContentOverride(MetadataContent(
            MetadataFieldNames.ExposureAperture, MetadataFieldNames.ExposureIso))), size, ShootingMetadata());
        var missingLines = Lines(missing);
        var selectedLines = Lines(selected);

        Assert.Equal(["F 2.8", "ISO 400"], missingLines.Select(line => line.Text));
        Assert.Equal(Assert.Single(selected.Layout.Overlays).Bounds, Assert.Single(missing.Layout.Overlays).Bounds);
        Assert.Equal(selectedLines.Select(line => line.Bounds), missingLines.Select(line => line.Bounds));
        AssertConsecutiveLines(missingLines);
    }

    [Fact]
    public void NoMetadataLeavesTheEntirePhotoAndNoInformationItems() {
        var size = new RasterImageSize(2000, 1500);
        var composition = BuildComposition(BuildEffective(), size, new ImageMetadata());

        Assert.Equal(size, composition.Layout.CanvasSize);
        Assert.Equal(new PixelRect(0, 0, size.Width, size.Height), composition.Layout.ImageBounds);
        Assert.Empty(composition.InfoBarPlacements.SelectMany(infoBar => infoBar.Items));
    }

    [Fact]
    public void FontSizeChangesResizeTheAutomaticContentBoundsAndKeepTheEdgeAnchor() {
        var size = new RasterImageSize(2000, 1500);
        var original = BuildComposition(BuildEffective(new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = InfoBarId,
                Items = [new InfoBarItemRuntimeOverride { ItemId = ItemId, FontSizePt = 12m }],
            }],
        }), size, ShootingMetadata());
        var enlarged = BuildComposition(BuildEffective(new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = InfoBarId,
                Items = [new InfoBarItemRuntimeOverride { ItemId = ItemId, FontSizePt = 24m }],
            }],
        }), size, ShootingMetadata());
        var originalBounds = Assert.Single(original.Layout.Overlays).Bounds;
        var enlargedBounds = Assert.Single(enlarged.Layout.Overlays).Bounds;

        Assert.True(enlargedBounds.Width > originalBounds.Width);
        Assert.True(enlargedBounds.Height > originalBounds.Height);
        Assert.Equal(originalBounds.X + originalBounds.Width, enlargedBounds.X + enlargedBounds.Width);
        Assert.Equal(originalBounds.Y + originalBounds.Height, enlargedBounds.Y + enlargedBounds.Height);
        Assert.All(Lines(enlarged), line => Assert.Equal(Lines(original)[0].FontSizePx * 2d, line.FontSizePx, 10));
        AssertFullyVisible(enlarged);
    }

    [Theory]
    [InlineData(10, 2000)]
    [InlineData(2000, 10)]
    public void ExtremeAspectRatiosClampTheOverlayAndClipsToThePhoto(int width, int height) {
        var size = new RasterImageSize(width, height);
        var composition = BuildComposition(BuildEffective(), size, ShootingMetadata());
        var bounds = Assert.Single(composition.Layout.Overlays).Bounds;

        Assert.Equal(size, composition.Layout.CanvasSize);
        Assert.InRange(bounds.X, 0, width);
        Assert.InRange(bounds.Y, 0, height);
        Assert.InRange(bounds.X + bounds.Width, 0, width);
        Assert.InRange(bounds.Y + bounds.Height, 0, height);
        Assert.All(composition.InfoBarPlacements.SelectMany(infoBar => infoBar.Items), item => {
            Assert.InRange(item.ClipBounds.X, 0d, width);
            Assert.InRange(item.ClipBounds.Y, 0d, height);
            Assert.InRange(item.ClipBounds.X + item.ClipBounds.Width, 0d, width);
            Assert.InRange(item.ClipBounds.Y + item.ClipBounds.Height, 0d, height);
        });
    }

    [Fact]
    public void RuntimePositionIsClonedComparedAndResetWithoutChangingThePreset() {
        var loaded = LoadOverlay();
        var current = PositionOverride(OverlayAnchor.TopLeft);
        var clone = RuntimeTemplateOverridesCloner.Clone(current);

        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(current, clone));
        Assert.NotSame(current.OverlayPosition, clone.OverlayPosition);
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(current, PositionOverride(OverlayAnchor.Center)));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(current, new RuntimeTemplateOverrides()));
        Assert.True(WatermarkResetService.HasWatermarkOverrides(current));
        var reset = new WatermarkResetService(new EffectiveTemplateBuilder(_validator)).ResetWatermark(loaded.Template, current, 12);
        Assert.True(reset.Status == WatermarkResetStatus.Committed, reset.Error);
        Assert.Equal(13, reset.Revision);
        Assert.Null(reset.CandidateOverrides!.OverlayPosition);
        Assert.False(WatermarkResetService.HasWatermarkOverrides(reset.CandidateOverrides));
        Assert.Equal(OverlayAnchor.BottomRight, Assert.Single(reset.CandidateEffectiveTemplate!.Overlays).Anchor);
        Assert.Equal(OverlayAnchor.BottomRight, Assert.Single(loaded.Template.Overlays).Anchor);
        Assert.Equal(OverlayAnchor.TopLeft, current.OverlayPosition!.Anchor);
    }

    [Fact]
    public void PositionCapabilityCommitsEveryAnchorAndRejectsDisallowedValues() {
        var loaded = LoadOverlay();
        var service = CreateEditService();
        foreach (var anchor in Enum.GetValues<OverlayAnchor>()) {
            var result = service.Apply(loaded.Template, new RuntimeTemplateOverrides(), loaded.Capabilities, 0,
                new PropertyEditCommand(new OverlayPositionKey(), new OverlayPositionValue(anchor)));
            if (anchor == OverlayAnchor.BottomRight) {
                Assert.Equal(PropertyEditStatus.NoChange, result.Status);
                Assert.Null(result.CandidateOverrides);
                continue;
            }
            Assert.True(result.Status == PropertyEditStatus.Committed, result.Error);
            Assert.Equal(OverlayId, result.CandidateOverrides!.OverlayPosition!.OverlayId);
            Assert.Equal(anchor, Assert.Single(result.CandidateEffectiveTemplate!.Overlays).Anchor);
        }

        var position = Assert.Single(loaded.Capabilities, capability => capability.PropertyKey is OverlayPositionKey);
        var restricted = new ResolvedCapabilitySet([position with { AllowedOverlayAnchors = [OverlayAnchor.TopLeft] }]);
        var rejected = service.Apply(loaded.Template, new RuntimeTemplateOverrides(), restricted, 0,
            new PropertyEditCommand(new OverlayPositionKey(), new OverlayPositionValue(OverlayAnchor.BottomRight)));
        Assert.Equal(PropertyEditStatus.ValidationFailed, rejected.Status);
        Assert.Null(rejected.CandidateOverrides);
    }

    [Fact]
    public void ContentAndTypographyEditsPreserveAnExistingOverlayPosition() {
        var loaded = LoadOverlay();
        var service = CreateEditService();
        var sized = service.Apply(loaded.Template, PositionOverride(OverlayAnchor.TopLeft), loaded.Capabilities, 0,
            new PropertyEditCommand(new TypographyFontSizeKey(), new FontSizePtValue(18m),
                new WatermarkPropertyTarget(InfoBarId, ItemId)));
        Assert.True(sized.Status == PropertyEditStatus.Committed, sized.Error);
        var selected = service.Apply(loaded.Template, sized.CandidateOverrides!, loaded.Capabilities,
            sized.Revision!.Value, new PropertyEditCommand(new ContentSourceKey(),
                new ContentTextValue(MetadataContent(MetadataFieldNames.ExposureIso)),
                new WatermarkPropertyTarget(InfoBarId, ItemId)));
        Assert.True(selected.Status == PropertyEditStatus.Committed, selected.Error);
        Assert.Equal(OverlayAnchor.TopLeft, selected.CandidateOverrides!.OverlayPosition!.Anchor);
        var composition = BuildComposition(selected.CandidateEffectiveTemplate!, new RasterImageSize(2000, 1500), ShootingMetadata());
        var line = Assert.Single(Lines(composition));
        Assert.Equal("ISO 400", line.Text);
        Assert.Equal(48d, line.FontSizePx, 10);
        Assert.Equal(60, Assert.Single(composition.Layout.Overlays).Bounds.X);

        var rejected = service.Apply(loaded.Template, selected.CandidateOverrides, loaded.Capabilities,
            selected.Revision!.Value, new PropertyEditCommand(new ContentSourceKey(),
                new ContentTextValue(new TextContent { Segments = [new LiteralText { Value = "Custom" }] }),
                new WatermarkPropertyTarget(InfoBarId, ItemId)));
        Assert.Equal(PropertyEditStatus.ValidationFailed, rejected.Status);
        Assert.Null(rejected.CandidateOverrides);
    }

    [Fact]
    public void SavedChildRestoresPositionSelectedParametersAndFontSize() {
        var loaded = LoadOverlay();
        var overrides = new RuntimeTemplateOverrides {
            OverlayPosition = new OverlayPositionRuntimeOverride { OverlayId = OverlayId, Anchor = OverlayAnchor.TopCenter },
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = InfoBarId,
                Items = [new InfoBarItemRuntimeOverride {
                    ItemId = ItemId, FontSizePt = 18m,
                    ContentOverride = MetadataContent(MetadataFieldNames.ExposureIso, MetadataFieldNames.CameraModel),
                }],
            }],
        };
        var persistence = new UserTemplateSerializer();
        var savedAt = new DateTimeOffset(2026, 10, 3, 0, 0, 0, TimeSpan.Zero);
        var saved = persistence.Create(Guid.NewGuid().ToString("N"), "My Overlay", loaded.Template.Id,
            loaded.Template, loaded.Capabilities, BuiltInTemplateDefaults.Standard, overrides, savedAt, savedAt);
        var restored = persistence.Deserialize(persistence.Serialize(saved));
        var effective = new EffectiveTemplateBuilder(_validator, restored.DefaultsSnapshot)
            .Build(restored.BaseTemplateSnapshot, restored.SavedOverrides);
        var composition = BuildComposition(effective, new RasterImageSize(2000, 1500), ShootingMetadata());

        Assert.Equal("overlay-frame", restored.PresetId);
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(overrides, restored.SavedOverrides));
        Assert.Equal(OverlayAnchor.TopCenter, Assert.Single(effective.Overlays).Anchor);
        Assert.Equal(OverlayContentLayout.ParameterLines, Assert.Single(restored.BaseTemplateSnapshot.Overlays).ContentLayout);
        Assert.Equal(["ISO 400", "Nikon Zf"], Lines(composition).Select(line => line.Text));
        Assert.All(Lines(composition), line => Assert.Equal(48d, line.FontSizePx, 10));
        var capability = Assert.Single(persistence.ResolveCapabilities(restored), candidate => candidate.PropertyKey is OverlayPositionKey);
        Assert.Equal(Enum.GetValues<OverlayAnchor>(), capability.AllowedOverlayAnchors);
        AssertFullyVisible(composition);
    }

    [Fact]
    public void InvalidRuntimeOverlayTargetsAndAnchorsAreRejected() {
        var template = LoadOverlay().Template;
        var builder = new EffectiveTemplateBuilder(_validator);

        Assert.Throws<ArgumentException>(() => builder.Build(template, new RuntimeTemplateOverrides {
            OverlayPosition = new OverlayPositionRuntimeOverride { OverlayId = "missing", Anchor = OverlayAnchor.Center },
        }));
        Assert.Throws<ArgumentException>(() => builder.Build(template, PositionOverride((OverlayAnchor)999)));
    }

    private TemplateLoadResult LoadOverlay() => new TemplateLoader(_serializer, _validator)
        .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "overlay_frame", "template.json"));

    private EffectiveTemplate BuildEffective(RuntimeTemplateOverrides? overrides = null) =>
        new EffectiveTemplateBuilder(_validator).Build(LoadOverlay().Template, overrides);

    private static NativeCompositionPlan BuildComposition(EffectiveTemplate effective, RasterImageSize size,
        ImageMetadata metadata, ITextMeasurementService? measurementService = null) {
        var registry = new LogoRegistry();
        var planBuilder = new InfoBarPlanBuilder(new MetadataTextResolver(), new FontRegistry(), registry,
            new LogoBrandResolver(registry), new InfoBarGridResolver(), measurementService ?? new StubTextMeasurementService());
        var builder = new NativeRenderRequestBuilder(planBuilder, new TemplateGeometryResolver(), new VisualScaleResolver());
        return builder.CreatePreviewCompositionWithDiagnostics(effective,
            new LoadedImage("sample.png", ImageFileFormat.Png, size, null, metadata)).Composition;
    }

    private static WatermarkPropertyEditService CreateEditService() => new(new WatermarkOverrideReducer(),
        new EffectiveTemplateBuilder(new WatermarkTemplateValidator()),
        new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));

    private static RuntimeTemplateOverrides PositionOverride(OverlayAnchor anchor) => new() {
        OverlayPosition = new OverlayPositionRuntimeOverride { OverlayId = OverlayId, Anchor = anchor },
    };

    private static RuntimeTemplateOverrides ContentOverride(TextContent content) => new() {
        InfoBars = [new InfoBarRuntimeOverride {
            InfoBarId = InfoBarId,
            Items = [new InfoBarItemRuntimeOverride { ItemId = ItemId, ContentOverride = content }],
        }],
    };

    private static TextContent MetadataContent(params string[] sources) => new() {
        Segments = sources.Select(source => (TextSegment)new MetadataField { Source = source }).ToList(),
    };

    private static ImageMetadata ShootingMetadata() => new() {
        CameraMake = "NIKON CORPORATION", CameraModel = "Nikon Zf", FocalLengthMillimeters = 50,
        Aperture = 2.8, ShutterSpeedSeconds = 1m / 125m, Iso = 400,
    };

    private static TextInfoBarItem GetTemplateText(WatermarkTemplate template) =>
        Assert.IsType<TextInfoBarItem>(Assert.Single(template.InfoBars.Single(infoBar => infoBar.Id == InfoBarId).Items));

    private static NativeTextInfoBarItem[] Lines(NativeCompositionPlan composition) => composition.InfoBarPlacements
        .SelectMany(infoBar => infoBar.Items).OfType<NativeTextInfoBarItem>().OrderBy(line => line.Bounds.Y).ToArray();

    private static void AssertConsecutiveLines(IReadOnlyList<NativeTextInfoBarItem> lines) {
        for (var index = 1; index < lines.Count; index++) {
            Assert.True(lines[index].Bounds.Y >= lines[index - 1].Bounds.Y + lines[index - 1].Bounds.Height);
        }
    }

    private static void AssertFullyVisible(NativeCompositionPlan composition) {
        var bounds = Assert.Single(composition.Layout.Overlays).Bounds;
        var photo = composition.Layout.ImageBounds;
        Assert.InRange(bounds.X, photo.X, photo.X + photo.Width);
        Assert.InRange(bounds.Y, photo.Y, photo.Y + photo.Height);
        Assert.InRange(bounds.X + bounds.Width, photo.X, photo.X + photo.Width);
        Assert.InRange(bounds.Y + bounds.Height, photo.Y, photo.Y + photo.Height);
        Assert.All(composition.InfoBarPlacements.SelectMany(infoBar => infoBar.Items), item => {
            Assert.InRange(item.Bounds.X, bounds.X - 1d, bounds.X + bounds.Width);
            Assert.InRange(item.Bounds.Y, bounds.Y - 1d, bounds.Y + bounds.Height);
            Assert.InRange(item.Bounds.X + item.Bounds.Width, bounds.X, bounds.X + bounds.Width + 1d);
            Assert.InRange(item.Bounds.Y + item.Bounds.Height, bounds.Y, bounds.Y + bounds.Height + 1d);
            Assert.True(item.ClipBounds.X <= item.Bounds.X);
            Assert.True(item.ClipBounds.Y <= item.Bounds.Y);
            Assert.True(item.ClipBounds.X + item.ClipBounds.Width >= item.Bounds.X + item.Bounds.Width);
            Assert.True(item.ClipBounds.Y + item.ClipBounds.Height >= item.Bounds.Y + item.Bounds.Height);
        });
    }

    private sealed class OverhangingTextMeasurementService : ITextMeasurementService {
        public TextMeasurement Measure(string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
            bool syntheticItalic = false, bool syntheticBold = false,
            Parergon.App.Models.Native.NativeFontFallbacks? fontFallbacks = null) {
            var advance = text.Length * 5d;
            return new TextMeasurement(advance, 8d, -2d, 10d, (uint)text.Length,
                new TextInkBounds(true, -3d, -12d, advance + 4d, 4d));
        }
    }
}
