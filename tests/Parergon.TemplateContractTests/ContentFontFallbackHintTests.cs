using System.ComponentModel;
using System.Threading.Channels;
using Parergon.App.Models.Templates;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContentFontFallbackHintTests {
    [Fact]
    public async Task Literal_text_displays_the_actual_hint_and_clears_it_when_text_is_empty() {
        var service = new StubHintService();
        using var token = CreateToken(service, "照片");
        var call = await service.NextCallAsync();
        Assert.Equal("照片", call.Text);
        call.Completion.SetResult("Montserrat → Source Han Sans SC（“照片”）");
        await WaitForHintAsync(token, "Montserrat → Source Han Sans SC（“照片”）");
        Assert.True(token.HasFontFallbackHint);

        token.LiteralValue = "  ";

        Assert.Null(token.FontFallbackHint);
        Assert.False(token.HasFontFallbackHint);
        await Task.Delay(180, TestContext.Current.CancellationToken);
        Assert.Equal(1, service.CallCount);
        Assert.Equal("  ", Assert.IsType<LiteralText>(token.BuildSegment()).Value);
    }

    [Fact]
    public async Task Rapid_text_changes_are_debounced_to_the_latest_text() {
        var service = new StubHintService();
        using var token = CreateToken(service);
        token.LiteralValue = "照";
        token.LiteralValue = "照片";
        token.LiteralValue = "照片 Photo";

        var call = await service.NextCallAsync();
        Assert.Equal("照片 Photo", call.Text);
        call.Completion.SetResult("Source Han Sans SC");
        await WaitForHintAsync(token, "Source Han Sans SC");
        Assert.Equal(1, service.CallCount);
    }

    [Fact]
    public async Task An_older_result_cannot_replace_the_hint_for_new_text() {
        var service = new StubHintService();
        using var token = CreateToken(service, "Old");
        var oldCall = await service.NextCallAsync();
        token.LiteralValue = "新文字";
        var newCall = await service.NextCallAsync();
        Assert.True(oldCall.CancellationToken.IsCancellationRequested);
        newCall.Completion.SetResult("Current font");
        await WaitForHintAsync(token, "Current font");

        oldCall.Completion.SetResult("Old font");
        await Task.Delay(180, TestContext.Current.CancellationToken);

        Assert.Equal("Current font", token.FontFallbackHint);
    }

    [Fact]
    public async Task No_fallback_hides_a_previous_hint() {
        var service = new StubHintService();
        using var token = CreateToken(service, "照片");
        var first = await service.NextCallAsync();
        first.Completion.SetResult("Source Han Sans SC");
        await WaitForHintAsync(token, "Source Han Sans SC");
        token.LiteralValue = "Photo";
        Assert.False(token.HasFontFallbackHint);
        var second = await service.NextCallAsync();
        second.Completion.SetResult(null);
        await Task.Delay(180, TestContext.Current.CancellationToken);

        Assert.Null(token.FontFallbackHint);
        Assert.False(token.HasFontFallbackHint);
    }

    [Fact]
    public async Task Disposing_a_token_cancels_and_ignores_its_pending_result() {
        var service = new StubHintService();
        var token = CreateToken(service, "照片");
        var call = await service.NextCallAsync();

        token.Dispose();
        Assert.True(call.CancellationToken.IsCancellationRequested);
        call.Completion.SetResult("Source Han Sans SC");
        await Task.Delay(180, TestContext.Current.CancellationToken);

        Assert.Null(token.FontFallbackHint);
    }

    [Fact]
    public async Task Metadata_tokens_do_not_request_a_literal_font_hint() {
        var service = new StubHintService();
        using var token = new ContentDraftTokenViewModel(
            new MetadataField { Priority = 1, Source = "cameraModel" },
            static _ => { }, static (_, _) => { }, static () => { },
            font: Font("font.montserrat.regular"), fontFallbackHintService: service);

        await Task.Delay(180, TestContext.Current.CancellationToken);

        Assert.Equal(0, service.CallCount);
        Assert.False(token.HasFontFallbackHint);
    }

    [Fact]
    public async Task Simple_and_advanced_editors_share_the_same_token_hint() {
        var loaded = LoadClassic();
        var overrides = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, overrides);
        var service = new StubHintService();
        using var editor = new ContentSectionEditorViewModel(
            static _ => ContentSectionEditResult.NoChange(), static () => { },
            fontFallbackHintService: service);
        editor.Configure(loaded.Template, effective, overrides, loaded.Capabilities);
        var slot = editor.InfoBars.Single().Slots.Single(candidate => candidate.Target.ItemId == "lens-model");
        slot.ApplyOption(slot.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
        slot.SimpleCustomText = "照片";
        var call = await service.NextCallAsync();
        var effectiveFont = effective.InfoBars.Single().Items.OfType<EffectiveTextInfoBarItem>()
            .Single(item => item.Id == "lens-model").Font;
        Assert.Same(effectiveFont, call.Font);
        call.Completion.SetResult("Source Han Sans SC");
        await WaitForHintAsync(Assert.Single(slot.Tokens), "Source Han Sans SC");
        Assert.Equal("Source Han Sans SC", slot.SimpleCustomTextFontFallbackHint);
        Assert.True(slot.HasSimpleCustomTextFontFallbackHint);

        slot.IsAdvancedEditorVisible = true;

        Assert.False(slot.HasSimpleCustomTextFontFallbackHint);
        Assert.True(Assert.Single(slot.Tokens).HasFontFallbackHint);
        Assert.Equal("照片", Assert.IsType<LiteralText>(Assert.Single(slot.BuildDraft().Content.Segments)).Value);
    }

    [Fact]
    public async Task Combination_leaf_diagnostics_refresh_after_a_font_override() {
        var loaded = LoadClassic();
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Leaves = [new InfoBarLeafRuntimeOverride {
                    CombinationItemId = "shooting-metadata", LeafId = "shoot-time",
                    FontId = "font.montserrat.regular", Bold = true, Italic = true,
                    ContentOverride = new TextContent {
                        Segments = [new LiteralText { Priority = 1, Value = "照片" }],
                    },
                    ContentMode = ContentMode.Custom,
                }],
            }],
        };
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var effective = builder.Build(loaded.Template, overrides);
        var service = new StubHintService();
        using var editor = new ContentSectionEditorViewModel(
            static _ => ContentSectionEditResult.NoChange(), static () => { },
            fontFallbackHintService: service);
        editor.Configure(loaded.Template, effective, overrides, loaded.Capabilities);
        var first = await service.NextCallAsync();
        Assert.Equal("font.montserrat.regular", first.Font.FontId);
        Assert.True(first.Font.Bold);
        Assert.True(first.Font.Italic);

        overrides.InfoBars[0].Leaves[0] = new InfoBarLeafRuntimeOverride {
            CombinationItemId = "shooting-metadata", LeafId = "shoot-time",
            FontId = "font.source-han-sans-sc.regular",
            ContentOverride = overrides.InfoBars[0].Leaves[0].ContentOverride,
            ContentMode = ContentMode.Custom,
        };
        editor.Configure(loaded.Template, builder.Build(loaded.Template, overrides), overrides, loaded.Capabilities);
        var second = await service.NextCallAsync();
        Assert.True(first.CancellationToken.IsCancellationRequested);
        Assert.Equal("font.source-han-sans-sc.regular", second.Font.FontId);
        second.Completion.SetResult("Latest font");
        var slot = editor.InfoBars.Single().Slots.Single(candidate => candidate.Target.LeafId == "shoot-time");
        await WaitForHintAsync(Assert.Single(slot.Tokens), "Latest font");
        first.Completion.SetResult("Old font");
        await Task.Delay(180, TestContext.Current.CancellationToken);
        Assert.Equal("Latest font", slot.SimpleCustomTextFontFallbackHint);
    }

    private static ContentDraftTokenViewModel CreateToken(StubHintService service, string text = "") {
        return new ContentDraftTokenViewModel(
            new LiteralText { Priority = 1, Value = text },
            static _ => { }, static (_, _) => { }, static () => { },
            font: Font("font.montserrat.regular"), fontFallbackHintService: service);
    }

    private static FontSpec Font(string id) => new() { FontId = id, FontSizePt = 12 };

    private static async Task WaitForHintAsync(ContentDraftTokenViewModel token, string expected) {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, PropertyChangedEventArgs args) {
            if (args.PropertyName == nameof(token.FontFallbackHint) && token.FontFallbackHint == expected) {
                completed.TrySetResult();
            }
        }

        token.PropertyChanged += Changed;
        try {
            if (token.FontFallbackHint != expected) {
                await completed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            }
        }
        finally {
            token.PropertyChanged -= Changed;
        }
    }

    private static TemplateLoadResult LoadClassic() => new TemplateLoader(
        new TemplateJsonSerializer(), new WatermarkTemplateValidator()).LoadWithCapabilities(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));

    private sealed class StubHintService : IFontFallbackHintService {
        private readonly Channel<HintCall> _calls = Channel.CreateUnbounded<HintCall>();
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);

        public Task<string?> GetHintAsync(FontSpec font, string text, CancellationToken cancellationToken = default) {
            var call = new HintCall(font, text, cancellationToken);
            Interlocked.Increment(ref _callCount);
            _calls.Writer.TryWrite(call);
            // Deliberately ignore cancellation so the editor must reject stale results itself.
            return call.Completion.Task;
        }

        public async Task<HintCall> NextCallAsync() => await _calls.Reader.ReadAsync(
            TestContext.Current.CancellationToken).AsTask().WaitAsync(
                TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    private sealed record HintCall(FontSpec Font, string Text, CancellationToken CancellationToken) {
        public TaskCompletionSource<string?> Completion { get; } = new(
            TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
