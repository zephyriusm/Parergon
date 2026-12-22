using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Shell;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class StatusBarAspectRatioTests
{
    [Fact]
    public void Catalog_is_strictly_increasing_symmetric_and_includes_extended_photo_print_ratios()
    {
        var catalog = AspectRatioAnalyzer.Catalog;
        Assert.Equal(21, catalog.Count);

        for (var i = 1; i < catalog.Count; i++)
        {
            Assert.True(catalog[i].Ratio > catalog[i - 1].Ratio,
                $"Catalog ratio at {i} ({catalog[i].Label}) must exceed {catalog[i - 1].Label}.");
        }

        // 关于 1:1 严格倒数对称
        for (var i = 0; i < catalog.Count; i++)
        {
            var mirror = catalog[catalog.Count - 1 - i];
            Assert.Equal(1d, catalog[i].Ratio * mirror.Ratio, precision: 6);
        }

        var labels = catalog.Select(entry => entry.Label).ToHashSet(StringComparer.Ordinal);
        foreach (var required in new[] { "24:65", "1:2.39", "1:2", "9:16", "10:16", "2:3", "1:√2", "5:7", "3:4", "4:5", "1:1", "5:4", "4:3", "7:5", "√2:1", "3:2", "16:10", "16:9", "2:1", "2.39:1", "65:24" })
        {
            Assert.Contains(required, labels);
        }
    }

    [Fact]
    public void Analyzer_computes_blur_frame_comparison_neighbors_closer_side_and_exact_formatting()
    {
        // 对应真实照片 7008×4672 (3:2) 套用 Blur Frame 后约 7709×5450 (≈ √2:1, 1.4145)
        var result = AspectRatioAnalyzer.Analyze(
            new RasterImageSize(7008, 4672),
            new RasterImageSize(7008, 4672),
            new RasterImageSize(7709, 5450));

        Assert.NotNull(result);
        Assert.False(result.IsCropped);
        Assert.Equal("3:2", result.OriginalPhoto.MatchedStandard?.Label);
        Assert.Equal("√2:1", result.FramedCanvas!.MatchedStandard?.Label);
        Assert.Equal("7:5", result.LowerNeighbor!.Entry.Label);
        Assert.Equal("3:2", result.UpperNeighbor!.Entry.Label);
        Assert.Equal(AspectRatioNeighborSide.Lower, result.CloserSide);
        Assert.Equal(2, result.DecimalPlaces);

        var presentation = AspectRatioStatusPresentation.Create(result, LocalizationService.English)!;
        Assert.Equal(AspectRatioDisplayMode.Mix, presentation.DisplayMode);
        Assert.Equal("7:5 (1.40)", presentation.LowerFullText);
        Assert.Equal("7:5", presentation.LowerCompactText);
        Assert.Equal("7008×4672 (1.50)", presentation.PhotoText);
        Assert.Equal("7709×5450 (1.41)", presentation.CanvasText);
        Assert.Equal("3:2 (1.50)", presentation.UpperFullText);
        Assert.Equal("3:2", presentation.UpperCompactText);
        Assert.Equal("W/H = 1.41", presentation.PrimaryRatioFormulaText);
        Assert.True(presentation.IsLowerCloser);
        Assert.False(presentation.IsUpperCloser);
        Assert.True(presentation.ShowRuler);
        Assert.Equal(["4:3", "7:5", "√2:1", "3:2", "16:10"],
            presentation.Spectrum.Stops.Select(stop => stop.Entry.Label).ToArray());

        // 默认 mix 模式（工作单位为 du）：未裁原图用 px + MP，模板成片与下方增量用 du
        Assert.True(presentation.IsMixMode);
        Assert.Equal("7008 × 4672 px", presentation.EffectiveSizeText);
        Assert.Equal("32.7 MP", presentation.EffectiveMpDisplayText);
        Assert.Equal("1100 × 778 du", presentation.CanvasSizeText);
        Assert.Equal("", presentation.CanvasMpDisplayText);
        Assert.Equal("-W 11 du or +H 8.1 du", presentation.LowerDetail!.AdjustmentDeltaText);
        Assert.Equal("+W 66 du or -H 44 du", presentation.UpperDetail!.AdjustmentDeltaText);
        Assert.Contains("L/R -5.6 du each", presentation.LowerDetail.DeltaToolTip);

        // 切到全 px 模式：全部展示 px + MP
        presentation.SelectPixelsModeCommand.Execute(null);
        Assert.True(presentation.IsPixelsMode);
        Assert.Equal("7008 × 4672 px", presentation.EffectiveSizeText);
        Assert.Equal("32.7 MP", presentation.EffectiveMpDisplayText);
        Assert.Equal("7709 × 5450 px", presentation.CanvasSizeText);
        Assert.Equal("42.0 MP", presentation.CanvasMpDisplayText);
        Assert.Equal("-W 79 px or +H 56 px", presentation.LowerDetail!.AdjustmentDeltaText);
        Assert.Equal("+W 466 px or -H 311 px", presentation.UpperDetail!.AdjustmentDeltaText);

        // 切到全 du 模式：全部展示 du 且 MP 列留空
        presentation.SelectDuModeCommand.Execute(null);
        Assert.True(presentation.IsDuMode);
        Assert.False(presentation.IsMixMode);
        Assert.False(presentation.IsPixelsMode);
        Assert.Equal("1000 × 667 du", presentation.EffectiveSizeText);
        Assert.Equal("", presentation.EffectiveMpDisplayText);
        Assert.Equal("1100 × 778 du", presentation.CanvasSizeText);
        Assert.Equal("", presentation.CanvasMpDisplayText);
        Assert.Equal("-W 11 du or +H 8.1 du", presentation.LowerDetail!.AdjustmentDeltaText);
        Assert.Equal("+W 66 du or -H 44 du", presentation.UpperDetail!.AdjustmentDeltaText);
        Assert.Contains("L/R -5.6 du each", presentation.LowerDetail.DeltaToolTip);
    }

    [Fact]
    public void Analyzer_disambiguates_three_decimals_and_preserves_monotonic_inequality_in_portrait_and_cross_square()
    {
        // 竖幅严格落在 1:√2 (0.7071) 与 5:7 (0.7143) 正中（0.7107）：两位小数会全部冲突为 0.71，自动升为三位小数
        var tightPortrait = AspectRatioAnalyzer.Analyze(
            new RasterImageSize(4672, 7008),
            new RasterImageSize(4672, 7008),
            new RasterImageSize(1000, 1407));

        Assert.NotNull(tightPortrait);
        Assert.Null(tightPortrait.FramedCanvas!.MatchedStandard);
        Assert.Equal("1:√2", tightPortrait.LowerNeighbor!.Entry.Label);
        Assert.Equal("5:7", tightPortrait.UpperNeighbor!.Entry.Label);
        Assert.Equal(3, tightPortrait.DecimalPlaces);
        Assert.True(tightPortrait.LowerNeighbor.Entry.Ratio < tightPortrait.PrimaryMetrics.Ratio);
        Assert.True(tightPortrait.PrimaryMetrics.Ratio < tightPortrait.UpperNeighbor.Entry.Ratio);

        var portraitPres = AspectRatioStatusPresentation.Create(tightPortrait, LocalizationService.English)!;
        Assert.Equal("1:√2 (0.707)", portraitPres.LowerFullText);
        Assert.Equal("5:7 (0.714)", portraitPres.UpperFullText);
        Assert.Contains("(0.711)", portraitPres.CanvasText);

        // 竖幅命中 1:√2（1000×1408，0.7102）：左邻 2:3、右邻 5:7，因 0.71 与右邻两位小数冲突，仍自动升为三位小数
        var matchedIsoAPortrait = AspectRatioAnalyzer.Analyze(
            new RasterImageSize(4672, 7008),
            new RasterImageSize(4672, 7008),
            new RasterImageSize(1000, 1408));
        Assert.NotNull(matchedIsoAPortrait);
        Assert.Equal("1:√2", matchedIsoAPortrait.FramedCanvas!.MatchedStandard?.Label);
        Assert.Equal("2:3", matchedIsoAPortrait.LowerNeighbor!.Entry.Label);
        Assert.Equal("5:7", matchedIsoAPortrait.UpperNeighbor!.Entry.Label);
        Assert.Equal(3, matchedIsoAPortrait.DecimalPlaces);

        // 横图 5:4 加高底栏跨过 1:1 变为 0.947（微竖），平滑落在 4:5 (0.80) < T < 1:1 (1.00) 且更靠近右侧 1:1
        var crossSquare = AspectRatioAnalyzer.Analyze(
            new RasterImageSize(1250, 1000),
            new RasterImageSize(1250, 1000),
            new RasterImageSize(1250, 1320));

        Assert.NotNull(crossSquare);
        Assert.Equal("4:5", crossSquare.LowerNeighbor!.Entry.Label);
        Assert.Equal("1:1", crossSquare.UpperNeighbor!.Entry.Label);
        Assert.Equal(AspectRatioNeighborSide.Upper, crossSquare.CloserSide);
        Assert.Equal(2, crossSquare.DecimalPlaces);
    }

    [Fact]
    public void Analyzer_handles_out_of_range_ratios_scope_label_and_cropped_photo_deltas()
    {
        var ultraWide = AspectRatioAnalyzer.Analyze(
            new RasterImageSize(3000, 1000),
            new RasterImageSize(3000, 1000));
        Assert.NotNull(ultraWide);
        Assert.Equal("65:24", ultraWide.LowerNeighbor!.Entry.Label);
        Assert.Null(ultraWide.UpperNeighbor);
        Assert.Equal(AspectRatioNeighborSide.Lower, ultraWide.CloserSide);

        var ultraTall = AspectRatioAnalyzer.Analyze(
            new RasterImageSize(1000, 3000),
            new RasterImageSize(1000, 3000));
        Assert.NotNull(ultraTall);
        Assert.Null(ultraTall.LowerNeighbor);
        Assert.Equal("24:65", ultraTall.UpperNeighbor!.Entry.Label);
        Assert.Equal(AspectRatioNeighborSide.Upper, ultraTall.CloserSide);

        // 2.39:1 两位小数时不重复写成 "2.39:1 (2.39)"
        var scopeNeighbor = AspectRatioAnalyzer.Analyze(
            new RasterImageSize(2100, 1000),
            new RasterImageSize(2100, 1000));
        Assert.NotNull(scopeNeighbor);
        Assert.Equal("2:1", scopeNeighbor.LowerNeighbor!.Entry.Label);
        Assert.Equal("2.39:1", scopeNeighbor.UpperNeighbor!.Entry.Label);
        var scopePres = AspectRatioStatusPresentation.Create(scopeNeighbor, LocalizationService.English)!;
        Assert.Equal("2.39:1", scopePres.UpperFullText);

        // 裁剪后原图与裁后区分开，且像素差精确对应目标比例
        var cropped = AspectRatioAnalyzer.Analyze(
            new RasterImageSize(6000, 4000),
            new RasterImageSize(4000, 3000),
            new RasterImageSize(4400, 3600),
            CanvasPaddingAppliedSource.OuterMatSymmetric);
        Assert.NotNull(cropped);
        Assert.True(cropped.IsCropped);
        Assert.Equal(new RasterImageSize(6000, 4000), cropped.OriginalPhoto.PixelSize);
        Assert.Equal(new RasterImageSize(4000, 3000), cropped.EffectivePhoto.PixelSize);
        Assert.Equal(new RasterImageSize(4400, 3600), cropped.FramedCanvas!.PixelSize);
        Assert.Equal("1:1", cropped.LowerNeighbor!.Entry.Label);
        Assert.Equal("5:4", cropped.UpperNeighbor!.Entry.Label);
        Assert.Equal(AspectRatioNeighborSide.Upper, cropped.CloserSide);
        Assert.Equal(4500 - 4400, cropped.UpperNeighbor.WidthDeltaPixels);
        Assert.Equal(3520 - 3600, cropped.UpperNeighbor.HeightDeltaPixels);

        // mix 模式下已裁剪：原图用 px，裁后照片与模板成片及增量均随当前工作单位（当前为 du）
        var croppedMixDu = AspectRatioStatusPresentation.Create(
            cropped,
            LocalizationService.English,
            AspectRatioDisplayMode.Mix,
            workingUnit: LayoutMeasurementUnit.Du)!;
        Assert.Equal("6000 × 4000 px", croppedMixDu.OriginalSizeText);
        Assert.Equal("24.0 MP", croppedMixDu.OriginalMpDisplayText);
        Assert.Equal("1000 × 750 du", croppedMixDu.EffectiveSizeText);
        Assert.Equal("", croppedMixDu.EffectiveMpDisplayText);
        Assert.Equal("1100 × 900 du", croppedMixDu.CanvasSizeText);
        Assert.Equal("", croppedMixDu.CanvasMpDisplayText);
        Assert.Equal("+W 25 du or -H 20 du", croppedMixDu.UpperDetail!.AdjustmentDeltaText);

        // 预留验证：当未来设置页将工作单位切换为 px 时，mix 自动跟随工作单位变为 px，而显式切 du 仍可强制看 du
        var croppedMixPx = AspectRatioStatusPresentation.Create(
            cropped,
            LocalizationService.English,
            AspectRatioDisplayMode.Mix,
            workingUnit: LayoutMeasurementUnit.Pixels)!;
        Assert.Equal("6000 × 4000 px", croppedMixPx.OriginalSizeText);
        Assert.Equal("4000 × 3000 px", croppedMixPx.EffectiveSizeText);
        Assert.Equal("12.0 MP", croppedMixPx.EffectiveMpDisplayText);
        Assert.Equal("4400 × 3600 px", croppedMixPx.CanvasSizeText);
        Assert.Equal("15.8 MP", croppedMixPx.CanvasMpDisplayText);
        Assert.Equal("+W 100 px or -H 80 px", croppedMixPx.UpperDetail!.AdjustmentDeltaText);
        croppedMixPx.SelectDuModeCommand.Execute(null);
        Assert.Equal("1500 × 1000 du", croppedMixPx.OriginalSizeText);
        Assert.Equal("1000 × 750 du", croppedMixPx.EffectiveSizeText);
        Assert.Equal("1100 × 900 du", croppedMixPx.CanvasSizeText);
    }

    [Fact]
    public Task Responsive_aspect_panel_keeps_only_the_closer_side_when_horizontal_space_is_constrained() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            // Case 1: 更接近左侧 (7:5 < 1.414 < 3:2)
            var lowerCloser = AspectRatioStatusPresentation.Create(
                AspectRatioAnalyzer.Analyze(
                    new RasterImageSize(7008, 4672),
                    new RasterImageSize(7008, 4672),
                    new RasterImageSize(7709, 5450)),
                LocalizationService.English)!;

            var viewLower = new AspectRatioStatusBarView { Status = lowerCloser };
            var window = new Window
            {
                Width = 800,
                Height = 120,
                ShowInTaskbar = false,
                Content = viewLower,
            };
            window.Show();
            try
            {
                var panel = viewLower.ResponsivePanel;

                // 宽裕空间：完整双侧
                viewLower.Measure(new Size(640, 27));
                viewLower.Arrange(new Rect(0, 0, 640, 27));
                Assert.Equal(AspectRatioDisplayTier.Full, panel.ActiveDisplayTier);
                Assert.True(panel.IsLowerSlotShown);
                Assert.True(panel.IsUpperSlotShown);
                var fullWidth = viewLower.DesiredSize.Width;

                // 收窄至略低于完整宽度：仅保留更近的左侧，隐藏右侧
                var narrowForCloser = fullWidth - 36d;
                viewLower.Measure(new Size(narrowForCloser, 27));
                viewLower.Arrange(new Rect(0, 0, narrowForCloser, 27));
                Assert.Equal(AspectRatioDisplayTier.CloserSideFull, panel.ActiveDisplayTier);
                Assert.True(panel.IsLowerSlotShown);
                Assert.False(panel.IsUpperSlotShown);
                Assert.True(viewLower.DesiredSize.Width <= narrowForCloser + 0.5d);

                // Case 2: 更接近右侧 (16:10 < 1.74 < 16:9)
                var upperCloser = AspectRatioStatusPresentation.Create(
                    AspectRatioAnalyzer.Analyze(
                        new RasterImageSize(6000, 4000),
                        new RasterImageSize(6000, 4000),
                        new RasterImageSize(1740, 1000)),
                    LocalizationService.English)!;
                viewLower.Status = upperCloser;

                viewLower.Measure(new Size(640, 27));
                viewLower.Arrange(new Rect(0, 0, 640, 27));
                Assert.Equal(AspectRatioDisplayTier.Full, panel.ActiveDisplayTier);
                var upperFullWidth = viewLower.DesiredSize.Width;

                var narrowForUpper = upperFullWidth - 36d;
                viewLower.Measure(new Size(narrowForUpper, 27));
                viewLower.Arrange(new Rect(0, 0, narrowForUpper, 27));
                Assert.Equal(AspectRatioDisplayTier.CloserSideFull, panel.ActiveDisplayTier);
                Assert.False(panel.IsLowerSlotShown);
                Assert.True(panel.IsUpperSlotShown);
                Assert.True(viewLower.DesiredSize.Width <= narrowForUpper + 0.5d);

                // 极端窄幅：继续逐级退化且不超出预算
                viewLower.Measure(new Size(150, 27));
                viewLower.Arrange(new Rect(0, 0, 150, 27));
                Assert.True(panel.ActiveDisplayTier is AspectRatioDisplayTier.CoreOnly or AspectRatioDisplayTier.CanvasOnly);
                Assert.False(panel.IsLowerSlotShown);
                Assert.False(panel.IsUpperSlotShown);
            }
            finally
            {
                window.Close();
            }

            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("zh-CN", 1280, 800)]
    [InlineData("zh-CN", 980, 620)]
    [InlineData("en-US", 1280, 800)]
    [InlineData("en-US", 980, 620)]
    public Task Gallery_and_Studio_status_bars_show_non_overlapping_aspect_ratios_and_detail_flyouts(
        string culture, int width, int height) =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture(culture, width, height);
            await fixture.PreparePhotoAsync();
            fixture.Window.ShowInTaskbar = false;
            fixture.Window.Show();
            Dispatcher.UIThread.RunJobs();
            fixture.Arrange();

            var statusBar     = fixture.Window.FindControl<Border>("WorkspaceStatusBar")!;
            var galleryAspect = fixture.Window.FindControl<AspectRatioStatusBarView>("GalleryStatusBarAspectRatio")!;
            var galleryMsg    = fixture.Window.FindControl<TextBlock>("GalleryStatusBarMessage")!;
            var galleryTpl    = fixture.Window.FindControl<TextBlock>("GalleryStatusBarTemplate")!;

            // 1. Gallery 底栏保持 27px 且左/中/右互不重叠，默认档位为 mix
            Assert.Equal(27d, statusBar.Bounds.Height, 1);
            Assert.True(fixture.Workspace.Gallery.HasAspectRatioStatus);
            Assert.True(galleryAspect.IsEffectivelyVisible);
            Assert.NotNull(galleryAspect.Status);
            Assert.True(galleryAspect.Status!.HasCanvas);
            Assert.Equal(AspectRatioDisplayMode.Mix, galleryAspect.Status.DisplayMode);

            GalleryWorkspaceLayoutTests.AssertInside(galleryAspect.TriggerButton, statusBar);
            var galleryAspectBounds = GalleryWorkspaceLayoutTests.BoundsIn(galleryAspect, statusBar);
            var galleryMsgBounds    = GalleryWorkspaceLayoutTests.BoundsIn(galleryMsg, statusBar);
            var galleryTplBounds    = GalleryWorkspaceLayoutTests.BoundsIn(galleryTpl, statusBar);
            Assert.True(galleryMsgBounds.Right <= galleryAspectBounds.Left + 0.5d,
                $"Gallery message ({galleryMsgBounds.Right}) overlapped aspect widget ({galleryAspectBounds.Left}).");
            Assert.True(galleryAspectBounds.Right <= galleryTplBounds.Left + 0.5d,
                $"Gallery aspect widget ({galleryAspectBounds.Right}) overlapped template label ({galleryTplBounds.Left}).");

            // 点击展开 Gallery 画幅详情 Flyout
            var galleryFlyout = Assert.IsType<Flyout>(galleryAspect.TriggerButton.Flyout);
            galleryFlyout.ShowAt(galleryAspect.TriggerButton);
            Dispatcher.UIThread.RunJobs();
            var galleryCard = Assert.IsType<AspectRatioDetailCardView>(galleryFlyout.Content);
            Assert.NotEmpty(galleryCard.FindControl<TextBlock>("AspectFlyoutEffectiveSize")!.Text ?? "");
            Assert.NotEmpty(galleryCard.FindControl<TextBlock>("AspectFlyoutCanvasSize")!.Text ?? "");
            galleryFlyout.Hide();

            // 在 Gallery 中手动切换为 du，验证跨裁剪与刷新后保留用户选择，且与 Studio 互相独立
            galleryAspect.Status.SelectDuModeCommand.Execute(null);
            Assert.Equal(AspectRatioDisplayMode.Du, fixture.Workspace.Gallery.AspectRatioStatus!.DisplayMode);

            // 切入构图裁剪模式：成片部分退化隐藏，仍显示当前照片尺寸比例并保持 du 档位
            fixture.Workspace.Gallery.SetCropMode(true);
            Dispatcher.UIThread.RunJobs();
            fixture.Arrange();
            Assert.True(fixture.Workspace.Gallery.HasAspectRatioStatus);
            Assert.False(fixture.Workspace.Gallery.AspectRatioStatus!.HasCanvas);
            Assert.Equal(AspectRatioDisplayMode.Du, fixture.Workspace.Gallery.AspectRatioStatus.DisplayMode);
            fixture.Workspace.Gallery.SetCropMode(false);
            await fixture.Workspace.Gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            Assert.True(fixture.Workspace.Gallery.AspectRatioStatus!.HasCanvas);
            Assert.Equal(AspectRatioDisplayMode.Du, fixture.Workspace.Gallery.AspectRatioStatus.DisplayMode);

            // 2. 切到 Studio 工作区：底栏同样保持 27px 并展示原图与模板成片比例
            fixture.Workspace.OpenSelectedTemplateInStudioCommand.Execute(null);
            Assert.True(fixture.Workspace.IsStudioActive);
            await fixture.Workspace.Studio.InitializeAsync(TestContext.Current.CancellationToken);
            await fixture.Workspace.Studio.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            fixture.Arrange();

            var studioAspect = fixture.Window.FindControl<AspectRatioStatusBarView>("StudioStatusBarAspectRatio")!;
            var studioState  = fixture.Window.FindControl<TextBlock>("StudioStatusBarState")!;
            var studioPhoto  = fixture.Window.FindControl<TextBlock>("StudioStatusBarPhoto")!;

            Assert.Equal(27d, statusBar.Bounds.Height, 1);
            Assert.True(fixture.Workspace.Studio.HasAspectRatioStatus);
            Assert.True(studioAspect.IsEffectivelyVisible);
            Assert.True(studioAspect.Status!.HasCanvas);
            // Studio 同样默认使用 mix 档位
            Assert.Equal(AspectRatioDisplayMode.Mix, studioAspect.Status.DisplayMode);

            GalleryWorkspaceLayoutTests.AssertInside(studioAspect.TriggerButton, statusBar);
            var studioAspectBounds = GalleryWorkspaceLayoutTests.BoundsIn(studioAspect, statusBar);
            var studioStateBounds  = GalleryWorkspaceLayoutTests.BoundsIn(studioState, statusBar);
            var studioPhotoBounds  = GalleryWorkspaceLayoutTests.BoundsIn(studioPhoto, statusBar);
            Assert.True(studioStateBounds.Right <= studioAspectBounds.Left + 0.5d,
                $"Studio state ({studioStateBounds.Right}) overlapped aspect widget ({studioAspectBounds.Left}).");
            Assert.True(studioAspectBounds.Right <= studioPhotoBounds.Left + 0.5d,
                $"Studio aspect widget ({studioAspectBounds.Right}) overlapped photo name ({studioPhotoBounds.Left}).");

            var studioFlyout = Assert.IsType<Flyout>(studioAspect.TriggerButton.Flyout);
            studioFlyout.ShowAt(studioAspect.TriggerButton);
            Dispatcher.UIThread.RunJobs();
            var studioCard = Assert.IsType<AspectRatioDetailCardView>(studioFlyout.Content);
            Assert.NotEmpty(studioCard.FindControl<RadicalTextBlock>("AspectFlyoutCanvasRatio")!.Text ?? "");
            studioFlyout.Hide();

            // Studio 切回 px 后，验证语言切换时 Gallery(du) 与 Studio(px) 各自保持独立记忆
            studioAspect.Status.SelectPixelsModeCommand.Execute(null);
            Assert.Equal(AspectRatioDisplayMode.Pixels, fixture.Workspace.Studio.AspectRatioStatus!.DisplayMode);

            // 3. Studio 触发输入校验错误时，诊断按钮、定位/复制按钮与中间画幅比例控件均保持在 27px 底栏内且互不重叠
            fixture.Workspace.Studio.SelectCanvasCommand.Execute(null);
            fixture.Workspace.Studio.LayoutPanel!.PhotoRadius = "-8";
            Assert.False(fixture.Workspace.Studio.TryApplyInputs());
            Dispatcher.UIThread.RunJobs();
            fixture.Arrange();

            var studioCopyButton = fixture.Window.FindControl<Button>("StudioCopyDiagnosticButton")!;
            Assert.Equal(27d, statusBar.Bounds.Height, 1);
            GalleryWorkspaceLayoutTests.AssertInside(studioCopyButton, statusBar);
            GalleryWorkspaceLayoutTests.AssertInside(studioAspect.TriggerButton, statusBar);
            var studioCopyBounds       = GalleryWorkspaceLayoutTests.BoundsIn(studioCopyButton, statusBar);
            var studioAspectErrBounds  = GalleryWorkspaceLayoutTests.BoundsIn(studioAspect, statusBar);
            Assert.True(studioCopyBounds.Right <= studioAspectErrBounds.Left + 0.5d,
                $"Studio diagnostic copy ({studioCopyBounds.Right}) overlapped aspect widget ({studioAspectErrBounds.Left}).");

            // 4. 运行时切换中英文，画幅详情标题与提示文本同步本地化
            var targetCulture = culture == "zh-CN" ? "en-US" : "zh-CN";
            fixture.Workspace.Gallery.Session.ChangeLanguageCommand.Execute(targetCulture);
            Dispatcher.UIThread.RunJobs();
            var expectedHeader = targetCulture == "zh-CN" ? "画幅比例详情" : "Aspect Ratio Details";
            Assert.Equal(expectedHeader, fixture.Workspace.Gallery.AspectRatioStatus!.HeaderTitle);
            Assert.Equal(expectedHeader, fixture.Workspace.Studio.AspectRatioStatus!.HeaderTitle);
            Assert.Equal(AspectRatioDisplayMode.Du, fixture.Workspace.Gallery.AspectRatioStatus.DisplayMode);
            Assert.Equal(AspectRatioDisplayMode.Pixels, fixture.Workspace.Studio.AspectRatioStatus.DisplayMode);
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Detail_card_renders_optical_ruler_and_neutral_closer_card_in_both_themes(bool darkTheme) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var localization = new LocalizationService("zh-CN", preferencePath: null);
            localization.Initialize();

            var comparison = AspectRatioAnalyzer.Analyze(
                new RasterImageSize(7008, 4672),
                new RasterImageSize(7008, 4672),
                new RasterImageSize(7681, 5429));
            var presentation = AspectRatioStatusPresentation.Create(comparison, localization)!;

            var card = new AspectRatioDetailCardView { DataContext = presentation };
            var surface = new Border
            {
                Padding = new Thickness(12),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                Child = card,
            };
            surface.Bind(Border.BackgroundProperty, surface.GetResourceObservable("Brush.Background.Surface"));
            surface.Bind(Border.BorderBrushProperty, surface.GetResourceObservable("Brush.Border.Default"));

            var window = new Window
            {
                Width = 510,
                Height = 420,
                ShowInTaskbar = false,
                RequestedThemeVariant = darkTheme ? ThemeVariant.Dark : ThemeVariant.Light,
                Background = Brushes.Transparent,
                Content = new Border
                {
                    Padding = new Thickness(10),
                    Child = surface,
                },
            };
            window.Show();
            try
            {
                window.Measure(new Size(510, 420));
                window.Arrange(new Rect(0, 0, 510, 420));
                Dispatcher.UIThread.RunJobs();

                var lowerCard     = card.FindControl<Border>("AspectFlyoutLowerCard")!;
                var upperCard     = card.FindControl<Border>("AspectFlyoutUpperCard")!;
                var effectiveSize = card.FindControl<TextBlock>("AspectFlyoutEffectiveSize")!;
                var effectiveMp   = card.FindControl<TextBlock>("AspectFlyoutEffectiveMp")!;
                var canvasSize    = card.FindControl<TextBlock>("AspectFlyoutCanvasSize")!;
                var canvasMp      = card.FindControl<TextBlock>("AspectFlyoutCanvasMp")!;
                var scaleNote     = card.FindControl<TextBlock>("AspectFlyoutDuScaleNote")!;
                var lowerDelta    = card.FindControl<TextBlock>("AspectFlyoutLowerDelta")!;
                var upperDelta    = card.FindControl<TextBlock>("AspectFlyoutUpperDelta")!;

                // 1. 默认 mix 模式：原图 px + MP，模板成片与下方增量用 du，换算基准常驻显示
                Assert.True(presentation.IsMixMode);
                Assert.True(lowerCard.IsVisible);
                Assert.True(upperCard.IsVisible);
                Assert.Contains("closer", lowerCard.Classes);
                Assert.DoesNotContain("closer", upperCard.Classes);
                Assert.Equal("W/H = 1.41", card.FindControl<TextBlock>("AspectFlyoutFormula")!.Text);
                Assert.Equal("7008 × 4672 px", effectiveSize.Text);
                Assert.Equal("32.7 MP", effectiveMp.Text);
                Assert.Equal("1096 × 775 du", canvasSize.Text);
                Assert.Equal("", canvasMp.Text);
                Assert.Equal("-W 11 du 或 +H 8.2 du", lowerDelta.Text);
                Assert.Equal("+W 66 du 或 -H 44 du", upperDelta.Text);
                Assert.True(scaleNote.IsVisible);
                Assert.DoesNotContain("reference", scaleNote.Classes);
                Assert.Contains("1 du = 7.01 px", scaleNote.Text);

                var mixHeight          = surface.Bounds.Height;
                var mixEffectiveRight  = effectiveSize.TranslatePoint(new Point(effectiveSize.Bounds.Width, 0), surface)!.Value.X;
                var mixCanvasRight     = canvasSize.TranslatePoint(new Point(canvasSize.Bounds.Width, 0), surface)!.Value.X;
                var pixelWidth         = Math.Max(1, (int)Math.Ceiling(surface.Bounds.Width * 2d));
                var pixelHeight        = Math.Max(1, (int)Math.Ceiling(surface.Bounds.Height * 2d));

                // 宽幅下 5 个档位通过 B-1 微调全部无冲突显示
                Assert.Equal(5, card.RulerControl.LastVisibleStopLabels.Count);

                var outDir = Environment.GetEnvironmentVariable("PARERGON_ASPECT_UI_REVIEW_DIRECTORY");
                if (!string.IsNullOrWhiteSpace(outDir))
                {
                    Directory.CreateDirectory(outDir);
                    using var mixBitmap = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight), new Vector(192, 192));
                    mixBitmap.Render(surface);
                    var mixName = darkTheme ? "aspect-detail-card-mix-dark.png" : "aspect-detail-card-mix-light.png";
                    mixBitmap.Save(Path.Combine(outDir, mixName), PngBitmapEncoderOptions.Default);
                }

                // 2. 切至全 px 模式：验证弹窗高度严格零跳动、尺寸列右边缘不晃动、换算注记保持常驻（浅化参考态）
                presentation.SelectPixelsModeCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.Measure(new Size(510, 440));
                window.Arrange(new Rect(0, 0, 510, 440));
                Assert.Equal(mixHeight, surface.Bounds.Height, 1);
                Assert.Equal(mixEffectiveRight,
                    effectiveSize.TranslatePoint(new Point(effectiveSize.Bounds.Width, 0), surface)!.Value.X, 1);
                Assert.Equal(mixCanvasRight,
                    canvasSize.TranslatePoint(new Point(canvasSize.Bounds.Width, 0), surface)!.Value.X, 1);
                Assert.Equal("7008 × 4672 px", effectiveSize.Text);
                Assert.Equal("32.7 MP", effectiveMp.Text);
                Assert.Equal("7681 × 5429 px", canvasSize.Text);
                Assert.Equal("41.7 MP", canvasMp.Text);
                Assert.Equal("-W 80 px 或 +H 57 px", lowerDelta.Text);
                Assert.Equal("+W 463 px 或 -H 308 px", upperDelta.Text);
                Assert.True(scaleNote.IsVisible);
                Assert.Contains("reference", scaleNote.Classes);

                if (!string.IsNullOrWhiteSpace(outDir))
                {
                    using var pxBitmap = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight), new Vector(192, 192));
                    pxBitmap.Render(surface);
                    var name = darkTheme ? "aspect-detail-card-dark.png" : "aspect-detail-card-light.png";
                    pxBitmap.Save(Path.Combine(outDir, name), PngBitmapEncoderOptions.Default);
                }

                // 验证悬停查表：px 模式下吸附 3:2 展示 px 差值；切到 du / mix 模式实时切换为 du 差值
                var stop3x2 = presentation.Spectrum.Stops.Single(s => s.Entry.Label == "3:2");
                card.RulerControl.SetHoverAtNormalizedPosition(stop3x2.NormalizedPosition);
                Dispatcher.UIThread.RunJobs();
                Assert.True(card.HoverReadoutControl.IsVisible);
                Assert.Contains("3:2 (W/H = 1.50)", card.HoverReadoutControl.Text);
                Assert.Contains("+W 463 px 或 -H 308 px", card.HoverReadoutControl.Text);

                if (!string.IsNullOrWhiteSpace(outDir) && darkTheme)
                {
                    using var hoverBitmap = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight), new Vector(192, 192));
                    hoverBitmap.Render(surface);
                    hoverBitmap.Save(Path.Combine(outDir, "aspect-detail-card-hover-dark.png"), PngBitmapEncoderOptions.Default);
                }

                // 3. 切至全 du 模式：弹窗高度与尺寸列右边缘依然零跳动，全行转为 du 且 MP 占位留空
                presentation.SelectDuModeCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.Measure(new Size(510, 440));
                window.Arrange(new Rect(0, 0, 510, 440));
                Assert.Equal(mixHeight, surface.Bounds.Height, 1);
                Assert.Equal(mixEffectiveRight,
                    effectiveSize.TranslatePoint(new Point(effectiveSize.Bounds.Width, 0), surface)!.Value.X, 1);
                Assert.Equal(mixCanvasRight,
                    canvasSize.TranslatePoint(new Point(canvasSize.Bounds.Width, 0), surface)!.Value.X, 1);
                Assert.Equal("1000 × 667 du", effectiveSize.Text);
                Assert.Equal("", effectiveMp.Text);
                Assert.Equal("1096 × 775 du", canvasSize.Text);
                Assert.Equal("", canvasMp.Text);
                Assert.Equal("-W 11 du 或 +H 8.2 du", lowerDelta.Text);
                Assert.Equal("+W 66 du 或 -H 44 du", upperDelta.Text);
                Assert.True(scaleNote.IsVisible);
                Assert.DoesNotContain("reference", scaleNote.Classes);
                Assert.Contains("+W 66 du 或 -H 44 du", card.HoverReadoutControl.Text);

                if (!string.IsNullOrWhiteSpace(outDir))
                {
                    card.RulerControl.SetHoverAtNormalizedPosition(null);
                    Dispatcher.UIThread.RunJobs();
                    using var duBitmap = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight), new Vector(192, 192));
                    duBitmap.Render(surface);
                    var duName = darkTheme ? "aspect-detail-card-du-dark.png" : "aspect-detail-card-du-light.png";
                    duBitmap.Save(Path.Combine(outDir, duName), PngBitmapEncoderOptions.Default);
                    card.RulerControl.SetHoverAtNormalizedPosition(stop3x2.NormalizedPosition);
                    Dispatcher.UIThread.RunJobs();
                }

                presentation.SelectMixModeCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Assert.Contains("+W 66 du 或 -H 44 du", card.HoverReadoutControl.Text);

                // 验证自由位置悬停（不吸附标准档位）
                card.RulerControl.SetHoverAtNormalizedPosition(0.50d);
                Dispatcher.UIThread.RunJobs();
                Assert.NotNull(card.RulerControl.ActiveHoverProbe);
                Assert.Null(card.RulerControl.ActiveHoverProbe!.SnappedStandard);
                Assert.StartsWith("W/H = ", card.HoverReadoutControl.Text, StringComparison.Ordinal);

                // 移出后恢复默认说明
                card.RulerControl.SetHoverAtNormalizedPosition(null);
                Dispatcher.UIThread.RunJobs();
                Assert.False(card.HoverReadoutControl.IsVisible);

                // 验证窄幅下 B-1 密集区按优先级省略次要档位标签，优先保留紧邻左右界
                card.RulerControl.Measure(new Size(220, 76));
                card.RulerControl.Arrange(new Rect(0, 0, 220, 76));
                using var narrowBitmap = new RenderTargetBitmap(new PixelSize(440, 152), new Vector(192, 192));
                narrowBitmap.Render(card.RulerControl);
                Assert.True(card.RulerControl.LastVisibleStopLabels.Count < 5);
                Assert.Contains("7:5", card.RulerControl.LastVisibleStopLabels);
                Assert.Contains("3:2", card.RulerControl.LastVisibleStopLabels);
            }
            finally
            {
                window.Close();
            }

            // 同时验证竖幅 1:√2 在多档位滑条刻度与左侧邻近卡片中的真根号渲染
            var portraitComparison = AspectRatioAnalyzer.Analyze(
                new RasterImageSize(4672, 7008),
                new RasterImageSize(4672, 7008),
                new RasterImageSize(1000, 1407));
            var portraitPresentation = AspectRatioStatusPresentation.Create(portraitComparison, localization)!;
            var portraitCard         = new AspectRatioDetailCardView { DataContext = portraitPresentation };
            var portraitSurface = new Border
            {
                Padding = new Thickness(12),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                Child = portraitCard,
            };
            portraitSurface.Bind(Border.BackgroundProperty, portraitSurface.GetResourceObservable("Brush.Background.Surface"));
            portraitSurface.Bind(Border.BorderBrushProperty, portraitSurface.GetResourceObservable("Brush.Border.Default"));

            var portraitWindow = new Window
            {
                Width = 510,
                Height = 420,
                ShowInTaskbar = false,
                RequestedThemeVariant = darkTheme ? ThemeVariant.Dark : ThemeVariant.Light,
                Background = Brushes.Transparent,
                Content = new Border
                {
                    Padding = new Thickness(10),
                    Child = portraitSurface,
                },
            };
            portraitWindow.Show();
            try
            {
                portraitWindow.Measure(new Size(510, 420));
                portraitWindow.Arrange(new Rect(0, 0, 510, 420));
                Dispatcher.UIThread.RunJobs();

                var pw = Math.Max(1, (int)Math.Ceiling(portraitSurface.Bounds.Width * 2d));
                var ph = Math.Max(1, (int)Math.Ceiling(portraitSurface.Bounds.Height * 2d));
                using var portraitBitmap = new RenderTargetBitmap(new PixelSize(pw, ph), new Vector(192, 192));
                portraitBitmap.Render(portraitSurface);

                var outDir = Environment.GetEnvironmentVariable("PARERGON_ASPECT_UI_REVIEW_DIRECTORY");
                if (!string.IsNullOrWhiteSpace(outDir) && darkTheme)
                {
                    Directory.CreateDirectory(outDir);
                    portraitBitmap.Save(
                        Path.Combine(outDir, "aspect-detail-card-portrait-dark.png"),
                        PngBitmapEncoderOptions.Default);
                }
            }
            finally
            {
                portraitWindow.Close();
            }

            return Task.CompletedTask;
        });
}
