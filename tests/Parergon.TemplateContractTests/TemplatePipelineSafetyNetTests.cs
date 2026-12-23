using System.Diagnostics;
using System.Security.Cryptography;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>
/// Stage 4 重构安全网：锁定全部内置模板与 Starter 的规范 JSON SHA-256 金标准、
/// 验证异步观测作用域隔离，并记录热路径的校验/哈希/Guard 调用基线。
/// </summary>
public sealed class TemplatePipelineSafetyNetTests : IDisposable
{
    private static readonly IReadOnlyDictionary<string, string> GoldenBuiltInHashes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["builtin.blur-frame"]       = "fe8dfcdd2dbdad0dff37b120316b7d7787c804f82cee261c43794d3b8b8126eb",
            ["builtin.card-frame"]       = "4d1ca4058082a2e0a494762f1a89ef5b3a26e9ad896f4664b97ff94ef5341074",
            ["builtin.classic-camera"]   = "f387c428dfa59525b5b4ee0fc09342a98e34dd3eb33bfc4f91be8c1199bb8a65",
            ["builtin.complex-frame"]    = "95819b0786e84e84f48ccccb6a05b018155032e792fb2cf14fe1481a70e3fd84",
            ["builtin.impression-frame"] = "98d08d5ae9555eb69077934f283e9dd5d5da7c392b004444b8c01a0ef5c3a01f",
            ["builtin.minimal"]          = "37bd4f3dbe994acdc1781ed19c60313e6c61a704c98582015e2939651006e0a4",
            ["builtin.overlay-frame"]    = "44abdb9221ae25b753171733f53afc1028fb9ac8cf7140fc02529ca99399c7bd",
        };

    private static readonly IReadOnlyDictionary<string, string> GoldenStarterHashes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [StudioStarterLayouts.TopBottom] = "f00d98e9393e36ef09e640c6c1eb092ba8b2ff9017a6c050d841340f901d8e17",
            [StudioStarterLayouts.LeftRight] = "1149accff90401fd703f4b45cccfe5564b8b19abf7d854168f73851286820837",
            [StudioStarterLayouts.Overlay]   = "7c39a905d85a1fa6c9d751961cd0284bb1887ca6f324105baa3263820023eb5d",
            [StudioStarterLayouts.Composite] = "5fe200ea5be9e87bcfd8923835bd722c3f7d923465bb77c7db4163f669dc6728",
            [StudioStarterLayouts.Frame]     = "bbebb49aed0ad8a67cb8cd460ddce88fb5243641668b1abe24debac077250f51",
        };

    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "Parergon.SafetyNetTests",
        Guid.NewGuid().ToString("N"));

    private readonly TemplateDocumentSerializer _serializer = new();
    private readonly ITestOutputHelper          _output;

    public TemplatePipelineSafetyNetTests(ITestOutputHelper output)
    {
        _output = output;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task BuiltIn_templates_match_locked_canonical_json_sha256_golden_hashes_and_roundtrip_identically()
    {
        var catalog = CreateBundledCatalog();
        var results = await catalog.LoadAllAsync(TestContext.Current.CancellationToken);

        Assert.All(results, result => Assert.Null(result.Error));
        var documents = results
            .Select(result => result.Document!)
            .OrderBy(doc => doc.TemplateId, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            GoldenBuiltInHashes.Keys.OrderBy(key => key, StringComparer.Ordinal),
            documents.Select(doc => doc.TemplateId));

        foreach (var document in documents)
        {
            var expectedBytes = TemplateDocumentSerializer.EncodeValidatedCanonicalJson(
                document.CurrentRevision.Snapshot.Definition);
            var actualHash = Convert.ToHexStringLower(SHA256.HashData(expectedBytes));
            Assert.Equal(GoldenBuiltInHashes[document.TemplateId], document.CurrentRevision.Snapshot.ContentHash);
            Assert.Equal(GoldenBuiltInHashes[document.TemplateId], actualHash);

            var roundTripped = _serializer.Deserialize(_serializer.Serialize(document));
            var roundTrippedBytes = TemplateDocumentSerializer.EncodeValidatedCanonicalJson(
                roundTripped.CurrentRevision.Snapshot.Definition);
            Assert.Equal(expectedBytes, roundTrippedBytes);
        }
    }

    [Fact]
    public void Studio_starter_layouts_match_locked_canonical_json_sha256_golden_hashes()
    {
        Assert.Equal(
            GoldenStarterHashes.Keys.OrderBy(key => key, StringComparer.Ordinal),
            StudioStarterLayouts.All.Select(item => item.Key).OrderBy(key => key, StringComparer.Ordinal));

        foreach (var starter in StudioStarterLayouts.All)
        {
            var definition = StudioStarterLayouts.Load(_serializer, starter.Key);
            var snapshot   = _serializer.CreateSnapshot(definition);
            var canonical  = TemplateDocumentSerializer.EncodeValidatedCanonicalJson(snapshot.Definition);
            var actualHash = Convert.ToHexStringLower(SHA256.HashData(canonical));
            Assert.Equal(GoldenStarterHashes[starter.Key], snapshot.ContentHash);
            Assert.Equal(GoldenStarterHashes[starter.Key], actualHash);

            var roundTripped = _serializer.DeserializeDefinition(_serializer.SerializeDefinition(snapshot.Definition));
            var roundTrippedCanonical = TemplateDocumentSerializer.EncodeValidatedCanonicalJson(roundTripped);
            Assert.Equal(canonical, roundTrippedCanonical);
        }
    }

    [Fact]
    public async Task TemplateValidationObserver_isolates_concurrent_async_scopes()
    {
        var validator  = new TemplateDocumentValidator();
        var definition = StudioStarterLayouts.Load(_serializer, StudioStarterLayouts.TopBottom);
        var barrier    = new Barrier(2);

        var taskA = Task.Run(() =>
        {
            using var scope = TemplateValidationObserver.BeginScope();
            barrier.SignalAndWait(TestContext.Current.CancellationToken);
            validator.Validate(definition);
            validator.Validate(definition);
            barrier.SignalAndWait(TestContext.Current.CancellationToken);
            return (scope.DefinitionValidations, scope.LibraryValidations, scope.ContentHashes, scope.JsonGuardParses);
        }, TestContext.Current.CancellationToken);

        var taskB = Task.Run(() =>
        {
            using var scope = TemplateValidationObserver.BeginScope();
            barrier.SignalAndWait(TestContext.Current.CancellationToken);
            validator.Validate(definition);
            var snapshot = _serializer.CreateSnapshot(definition);
            _ = _serializer.DeserializeSnapshot(_serializer.SerializeSnapshot(snapshot));
            barrier.SignalAndWait(TestContext.Current.CancellationToken);
            return (scope.DefinitionValidations, scope.LibraryValidations, scope.ContentHashes, scope.JsonGuardParses);
        }, TestContext.Current.CancellationToken);

        var (a, b) = (await taskA, await taskB);
        Assert.Equal((2, 0, 0, 0), a);
        Assert.Equal((4, 0, 3, 1), b);
    }

    [Fact]
    public async Task Template_hot_paths_record_baseline_validation_and_hash_amplification()
    {
        var catalog = CreateBundledCatalog();
        var builtin = await catalog.LoadAsync("builtin.classic-camera", TestContext.Current.CancellationToken);

        // 1. Serialize(document)
        using (var scope = TemplateValidationObserver.BeginScope())
        {
            var sw = Stopwatch.StartNew();
            _ = _serializer.Serialize(builtin);
            sw.Stop();
            Report("Serialize(document)", scope, sw);
            Assert.Equal(1, scope.TotalValidations);
            Assert.Equal(1, scope.ContentHashes);
            Assert.Equal(0, scope.JsonGuardParses);
        }

        // 2. ValidateSnapshot & DeserializeSnapshot(SerializeSnapshot(snapshot))
        var snapshot = builtin.CurrentRevision.Snapshot;
        using (var scope = TemplateValidationObserver.BeginScope())
        {
            var sw = Stopwatch.StartNew();
            _ = _serializer.ValidateSnapshot(snapshot);
            sw.Stop();
            Report("ValidateSnapshot", scope, sw);
            Assert.Equal(1, scope.TotalValidations);
            Assert.Equal(1, scope.ContentHashes);
            Assert.Equal(0, scope.JsonGuardParses);
        }

        using (var scope = TemplateValidationObserver.BeginScope())
        {
            var sw = Stopwatch.StartNew();
            _ = _serializer.DeserializeSnapshot(_serializer.SerializeSnapshot(snapshot));
            sw.Stop();
            Report("SnapshotRoundTrip", scope, sw);
            Assert.Equal(2, scope.TotalValidations);
            Assert.Equal(2, scope.ContentHashes);
            Assert.Equal(1, scope.JsonGuardParses);
        }

        // 3. BundledTemplateLibraryRepository 冷加载与热缓存
        var coldCatalog = CreateBundledCatalog();
        using (var scope = TemplateValidationObserver.BeginScope())
        {
            var sw     = Stopwatch.StartNew();
            var loaded = await coldCatalog.LoadAllAsync(TestContext.Current.CancellationToken);
            sw.Stop();
            Report("BundledLoadAllAsync(cold)", scope, sw);
            Assert.Equal(GoldenBuiltInHashes.Count, loaded.Count(item => item.IsSuccess));
            Assert.Equal(7, scope.DefinitionValidations);
            Assert.Equal(7, scope.LibraryValidations);
            Assert.Equal(7, scope.ContentHashes);
            Assert.Equal(14, scope.JsonGuardParses);
        }

        using (var scope = TemplateValidationObserver.BeginScope())
        {
            var sw     = Stopwatch.StartNew();
            var cached = await catalog.LoadAsync("builtin.classic-camera", TestContext.Current.CancellationToken);
            sw.Stop();
            Report("BundledLoadAsync(id)", scope, sw);
            Assert.NotSame(builtin.CurrentRevision.Snapshot.Definition, cached.CurrentRevision.Snapshot.Definition);
            Assert.Equal(0, scope.TotalValidations);
            Assert.Equal(0, scope.ContentHashes);
            Assert.Equal(0, scope.JsonGuardParses);
        }

        // 4. StudioDraft.CommitEdit (单次编辑)
        var draft   = StudioDraft.FromLibrary(builtin, _serializer);
        var capture = draft.CaptureEdit();
        var editedDefinition = draft.WorkingDefinition with
        {
            Canvas = draft.WorkingDefinition.Canvas with { PhotoCornerRadius = 16d },
        };
        using (var scope = TemplateValidationObserver.BeginScope())
        {
            var sw = Stopwatch.StartNew();
            Assert.True(draft.CommitEdit(capture, editedDefinition, draft.Metadata));
            sw.Stop();
            Report("StudioDraft.CommitEdit", scope, sw);
            Assert.Equal(1, scope.TotalValidations);
            Assert.Equal(1, scope.ContentHashes);
            Assert.Equal(0, scope.JsonGuardParses);
        }

        // 5. TemplateLibraryRepository.CreateAsync
        var userRepo = new TemplateLibraryRepository(
            _serializer,
            new TemplateLibraryStoreOptions { DirectoryPath = Path.Combine(_root, "create-repo") });
        var metadata = new TemplateEntryMetadata
        {
            Name = "Baseline Probe Template", Description = "Safety net creation baseline", Tags = ["probe"],
        };
        using (var scope = TemplateValidationObserver.BeginScope())
        {
            var sw = Stopwatch.StartNew();
            _ = await userRepo.CreateAsync(metadata, snapshot,
                cancellationToken: TestContext.Current.CancellationToken);
            sw.Stop();
            Report("Repository.CreateAsync", scope, sw);
            Assert.Equal(1, scope.TotalValidations);
            Assert.Equal(1, scope.ContentHashes);
            Assert.Equal(0, scope.JsonGuardParses);
        }

        // 6. StudioOverflowCheckService.Check (24 次场景共用 1 次校验)
        var fonts       = new FontRegistry();
        var logos       = new LogoRegistry();
        var measurement = new FakeTextMeasurement();
        var overflowCheck = new StudioOverflowCheckService(
            new TemplateDefinitionEvaluator(_serializer, fonts, logos, measurement),
            new ContainerNativePlanBuilder(new ContainerPlacementResolver(new ContainerLayoutEngine()), fonts, logos,
                measurement),
            _serializer);
        using (var scope = TemplateValidationObserver.BeginScope())
        {
            var sw = Stopwatch.StartNew();
            var results = overflowCheck.Check(builtin.CurrentRevision.Snapshot.Definition,
                TestContext.Current.CancellationToken);
            sw.Stop();
            Report("StudioOverflowCheck.Check", scope, sw);
            Assert.Equal(StudioOverflowCheckService.Ratios.Count * StudioOverflowCheckService.LensModels.Count,
                results.Count);
            Assert.Equal(1, scope.TotalValidations);
            Assert.Equal(1, scope.ContentHashes);
            Assert.Equal(0, scope.JsonGuardParses);
        }
    }

    private sealed class FakeTextMeasurement : ITextMeasurementService
    {
        public TextMeasurement Measure(string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
            bool syntheticItalic = false, bool syntheticBold = false, NativeFontFallbacks? fontFallbacks = null) =>
            new(fontSizePx * text.Length / 2, fontSizePx * 0.8, -fontSizePx * 0.2, fontSizePx, (uint)text.Length,
                new TextInkBounds(true, 0, -fontSizePx * 0.8, fontSizePx * text.Length / 2, fontSizePx * 0.2));
    }

    private void Report(string name, TemplateValidationObserver.Session scope, Stopwatch sw) =>
        _output.WriteLine(
            $"BASELINE|{name}|DefVal={scope.DefinitionValidations}|LibVal={scope.LibraryValidations}|TotalVal={scope.TotalValidations}|Hashes={scope.ContentHashes}|Guard={scope.JsonGuardParses}|ElapsedMs={sw.Elapsed.TotalMilliseconds:F2}");

    private BundledTemplateLibraryRepository CreateBundledCatalog() => new(
        new TemplateLibraryRepository(
            _serializer,
            new TemplateLibraryStoreOptions { DirectoryPath = Path.Combine(_root, "user") }),
        _serializer,
        new BundledTemplateLibraryOptions { DirectoryPath = Path.Combine(AppContext.BaseDirectory, "templates"), });
}
