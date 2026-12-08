using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Configuration;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class StudioAnnotationOverlayTests : IDisposable
{
    private readonly string _root = Path.Combine(
        AppContext.BaseDirectory, "test-artifacts", "studio-annotation-overlay", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData(1.0, 1.0, 100.3)]
    [InlineData(1.0, 1.5, 100.3)]
    [InlineData(1.0, 2.0, 100.3)]
    [InlineData(1.25, 1.0, 123.7)]
    [InlineData(1.25, 1.5, 123.7)]
    [InlineData(1.25, 2.0, 123.7)]
    [InlineData(1.5, 1.0, 211.4)]
    [InlineData(1.5, 1.5, 211.4)]
    [InlineData(1.5, 2.0, 211.4)]
    [InlineData(2.0, 1.0, 317.8)]
    [InlineData(2.0, 1.5, 317.8)]
    [InlineData(2.0, 2.0, 317.8)]
    public void SnapStrokeCoordinate_aligns_odd_physical_strokes_to_centers_and_even_to_edges(
        double dpr, double strokeWidth, double coord)
    {
        var physical = StudioAnnotationGeometry.ComputePhysicalStrokeWidth(strokeWidth, dpr);
        var snapped  = StudioAnnotationGeometry.SnapStrokeCoordinate(coord, strokeWidth, dpr);
        var mapped   = snapped * dpr;

        if (physical % 2 == 1)
        {
            var frac = mapped - Math.Floor(mapped);
            Assert.True(Math.Abs(frac - 0.5d) < 1e-6d,
                $"Odd physical stroke ({physical}px @ dpr={dpr}) should align to pixel center, got mapped={mapped:F6}");
        }
        else
        {
            var roundedDelta = Math.Abs(mapped - Math.Round(mapped, MidpointRounding.AwayFromZero));
            Assert.True(roundedDelta < 1e-6d,
                $"Even physical stroke ({physical}px @ dpr={dpr}) should align to pixel boundary, got mapped={mapped:F6}");
        }
    }

    [Theory]
    [InlineData(1.0, 1.5, 0.0)]
    [InlineData(1.0, 1.5, 1.0)]
    [InlineData(1.0, 2.0, 0.0)]
    [InlineData(1.0, 2.0, 1.0)]
    [InlineData(1.25, 1.5, 1.0)]
    [InlineData(1.25, 2.0, 1.0)]
    [InlineData(1.5, 1.5, 1.0)]
    [InlineData(1.5, 2.0, 1.0)]
    [InlineData(2.0, 1.5, 1.0)]
    [InlineData(2.0, 2.0, 1.0)]
    public void SnapOuterStrokeRect_expands_outward_without_intruding_content_across_dprs(
        double dpr, double strokeWidth, double visualPadding)
    {
        var raw        = new Rect(18.64, 20.6, 546.72, 31.1);
        var snapped    = StudioAnnotationGeometry.SnapOuterStrokeRect(raw, strokeWidth, dpr, visualPadding);
        var halfStroke = strokeWidth * 0.5d;

        Assert.True(snapped.Left + halfStroke <= raw.Left - visualPadding + 1e-6d,
            $"Left edge intruded: snapped.Left={snapped.Left}, raw.Left={raw.Left}, pad={visualPadding}");
        Assert.True(snapped.Top + halfStroke <= raw.Top - visualPadding + 1e-6d,
            $"Top edge intruded: snapped.Top={snapped.Top}, raw.Top={raw.Top}, pad={visualPadding}");
        Assert.True(snapped.Right - halfStroke >= raw.Right + visualPadding - 1e-6d,
            $"Right edge intruded: snapped.Right={snapped.Right}, raw.Right={raw.Right}, pad={visualPadding}");
        Assert.True(snapped.Bottom - halfStroke >= raw.Bottom + visualPadding - 1e-6d,
            $"Bottom edge intruded: snapped.Bottom={snapped.Bottom}, raw.Bottom={raw.Bottom}, pad={visualPadding}");

        var physical = StudioAnnotationGeometry.ComputePhysicalStrokeWidth(strokeWidth, dpr);
        foreach (var edge in new[] { snapped.Left, snapped.Top, snapped.Right, snapped.Bottom })
        {
            var mapped = edge * dpr;
            if (physical % 2 == 1)
            {
                var frac = mapped - Math.Floor(mapped);
                Assert.True(Math.Abs(frac - 0.5d) < 1e-6d,
                    $"Odd physical stroke ({physical}px @ dpr={dpr}) should align to pixel center, got mapped={mapped:F6}");
            }
            else
            {
                var roundedDelta = Math.Abs(mapped - Math.Round(mapped, MidpointRounding.AwayFromZero));
                Assert.True(roundedDelta < 1e-6d,
                    $"Even physical stroke ({physical}px @ dpr={dpr}) should align to pixel boundary, got mapped={mapped:F6}");
            }
        }
    }

    [Fact]
    public void ShouldDrawCornerHandles_hides_handles_when_target_is_smaller_than_16px()
    {
        Assert.False(StudioAnnotationGeometry.ShouldDrawCornerHandles(new Rect(10, 10, 15.9, 24)));
        Assert.False(StudioAnnotationGeometry.ShouldDrawCornerHandles(new Rect(10, 10, 24, 15.9)));
        Assert.True(StudioAnnotationGeometry.ShouldDrawCornerHandles(new Rect(10, 10, 16, 16)));
        Assert.True(StudioAnnotationGeometry.ShouldDrawCornerHandles(new Rect(10, 10, 120, 32)));
    }

    [Theory]
    [InlineData(1.0, 10.2)]
    [InlineData(1.0, 10.7)]
    [InlineData(1.25, 14.33)]
    [InlineData(1.5, 22.41)]
    [InlineData(2.0, 31.26)]
    public void SnapToPhysicalPixel_aligns_coordinates_to_exact_integer_physical_pixels(double dpr, double coord)
    {
        var snapped = StudioAnnotationGeometry.SnapToPhysicalPixel(coord, dpr);
        var mapped  = snapped * dpr;
        var delta   = Math.Abs(mapped - Math.Round(mapped, MidpointRounding.AwayFromZero));
        Assert.True(delta < 1e-6d, $"Expected integer physical pixel at dpr={dpr}, got mapped={mapped:F6}");
    }

    [Fact]
    public void ComputeOpticalInkCenterY_prefers_ink_metrics_and_falls_back_cleanly()
    {
        // 示例：总高 16、下伸超出 0、真实墨迹高 10 -> 底部对齐 16，墨迹范围 [6, 16]，中心 11.0
        var center = StudioAnnotationGeometry.ComputeOpticalInkCenterY(16d, 10d, 0d);
        Assert.Equal(11d, center, 4);

        // 无效墨迹高度时回退至逻辑行高中心
        Assert.Equal(8d, StudioAnnotationGeometry.ComputeOpticalInkCenterY(16d, 0d, 0d), 4);
        Assert.Equal(8d, StudioAnnotationGeometry.ComputeOpticalInkCenterY(16d, double.NaN, 0d), 4);
    }

    [Fact]
    public Task SingleLineRichBadge_shares_single_baseline_and_centers_vertically_in_badge() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var uiFont = Application.Current?.TryFindResource("Font.UI", out var found) == true && found is FontFamily ff
                ? ff
                : FontFamily.Default;

            var text = new FormattedText(
                "悬停 · 相机厂商 · 115.7 × 30.8 du",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface(uiFont, FontStyle.Normal, FontWeight.Normal),
                12.0d,
                Brushes.Black);
            text.SetFontWeight(FontWeight.SemiBold, 5, 4);   // 相机厂商
            text.SetFontWeight(FontWeight.SemiBold, 12, 5);  // 115.7
            text.SetFontWeight(FontWeight.SemiBold, 20, 4);  // 30.8

            var localBounds = text.BuildGeometry(default)!.Bounds;
            Assert.True(localBounds.Height > 0d);

            const double targetCenterY = 23.0d;
            var inkCenterY = localBounds.Top + localBounds.Height * 0.5d;
            var originY    = StudioAnnotationGeometry.SnapToPhysicalPixel(targetCenterY - inkCenterY, 1.0d);
            var placed     = text.BuildGeometry(new Point(0, originY))!.Bounds;
            var actualMidY = (placed.Top + placed.Bottom) * 0.5d;

            Assert.True(Math.Abs(actualMidY - targetCenterY) <= 0.5d,
                $"Single-line rich badge center {actualMidY:F2} deviated from target {targetCenterY:F2}");
            Assert.True(text.Baseline > 0d);
        });

    [Fact]
    public Task RichBadgeFormattedText_preserves_separator_spacing_and_single_baseline_with_ui_font() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var uiFont = Application.Current?.TryFindResource("Font.UI", out var found) == true && found is FontFamily ff
                ? ff
                : FontFamily.Default;
            var rich = new FormattedText(
                "底部信息栏 · 984 × 56 du",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface(uiFont, FontStyle.Normal, FontWeight.Normal),
                12.0d,
                Brushes.Black);
            rich.SetForegroundBrush(Brushes.Black, 0, 5);
            rich.SetFontWeight(FontWeight.SemiBold, 0, 5);
            rich.SetForegroundBrush(Brushes.Gray, 5, 3);
            rich.SetForegroundBrush(Brushes.Black, 8, 3);
            rich.SetFontWeight(FontWeight.SemiBold, 8, 3);
            rich.SetForegroundBrush(Brushes.Gray, 11, 3);
            rich.SetForegroundBrush(Brushes.Black, 14, 2);
            rich.SetFontWeight(FontWeight.SemiBold, 14, 2);
            rich.SetForegroundBrush(Brushes.Gray, 16, 3);

            var compact = new FormattedText(
                "底部信息栏984×56du",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface(uiFont, FontStyle.Normal, FontWeight.Normal),
                12.0d,
                Brushes.Black);

            Assert.True(rich.WidthIncludingTrailingWhitespace > compact.WidthIncludingTrailingWhitespace + 8d);
            Assert.True(rich.Height > 0d);
            Assert.True(rich.Baseline > 0d);
        });

    [Fact]
    public void ComputeExternalBadgePlacement_flips_and_clamps_near_viewport_edges_for_horizontal_vertical_and_overlay()
    {
        var viewport = new Size(800, 500);
        var badge    = new Size(140, 28);

        // 1. 水平信息栏常规位置：默认在下方 10px
        var hBar       = new Rect(100, 220, 600, 60);
        var hTarget    = new Rect(320, 232, 160, 32);
        var normalH    = StudioAnnotationGeometry.ComputeExternalBadgePlacement(hTarget, hBar, badge, viewport, isHorizontalBar: true);
        Assert.False(normalH.IsFlipped);
        Assert.Equal(hBar.Bottom + 10d, normalH.BadgeRect.Top, 4);

        // 2. 水平信息栏贴底边时自动翻至上方
        var bottomBar  = new Rect(100, 420, 600, 60);
        var bTarget    = new Rect(320, 434, 160, 28);
        var flippedH   = StudioAnnotationGeometry.ComputeExternalBadgePlacement(bTarget, bottomBar, badge, viewport, isHorizontalBar: true);
        Assert.True(flippedH.IsFlipped);
        Assert.True(flippedH.BadgeRect.Bottom <= bottomBar.Top - 10d + 1e-4);
        Assert.True(flippedH.BadgeRect.Top >= 8d);

        // 3. 目标紧贴左边缘与右边缘时，横坐标执行 8px 安全边距钳位
        var leftTarget  = new Rect(2, 232, 24, 28);
        var rightTarget = new Rect(784, 232, 14, 28);
        var clampedL    = StudioAnnotationGeometry.ComputeExternalBadgePlacement(leftTarget, hBar, badge, viewport, isHorizontalBar: true);
        var clampedR    = StudioAnnotationGeometry.ComputeExternalBadgePlacement(rightTarget, hBar, badge, viewport, isHorizontalBar: true);
        Assert.True(clampedL.BadgeRect.Left >= 8d);
        Assert.True(clampedR.BadgeRect.Right <= viewport.Width - 8d);

        // 4. 竖向信息栏紧贴右边时自动翻至左侧
        var rightBar   = new Rect(690, 60, 90, 380);
        var vTarget    = new Rect(705, 180, 60, 80);
        var flippedV   = StudioAnnotationGeometry.ComputeExternalBadgePlacement(vTarget, rightBar, badge, viewport, isHorizontalBar: false);
        Assert.True(flippedV.IsFlipped);
        Assert.True(flippedV.BadgeRect.Right <= rightBar.Left - 10d + 1e-4);
        Assert.True(flippedV.BadgeRect.Left >= 8d);

        // 5. 叠加信息栏：排斥区取 Bar 与照片区并集，外部标签与照片区零交集
        var photoRect     = new Rect(120, 60, 560, 360);
        var overlayBar    = new Rect(160, 320, 240, 56);
        var exclusion     = StudioAnnotationGeometry.ComputeExclusionRect(overlayBar, photoRect);
        var overlayBadge  = StudioAnnotationGeometry.ComputeExternalBadgePlacement(
            new Rect(180, 332, 90, 28), exclusion, badge, viewport, isHorizontalBar: true);
        Assert.False(overlayBadge.BadgeRect.Intersects(photoRect));
    }

    [Fact]
    public void ComputeExternalBadgePlacement_prefers_opposite_side_when_requested_and_falls_back_when_tight()
    {
        var viewport = new Size(800, 500);
        var badge    = new Size(160, 28);

        // 1. 横版信息栏上下均宽裕，preferLowSide=true 时胶囊优先落在上方（与下方标尺分置）
        var hBar      = new Rect(100, 200, 600, 60);
        var hTarget   = new Rect(320, 215, 160, 30);
        var topBadge  = StudioAnnotationGeometry.ComputeExternalBadgePlacement(
            hTarget, hBar, badge, viewport, isHorizontalBar: true, preferLowSide: true);
        Assert.True(topBadge.IsFlipped);
        Assert.True(topBadge.BadgeRect.Bottom <= hBar.Top - 10d + 1e-4);

        // 上方空间不足时回退到下方
        var nearTopBar = new Rect(100, 20, 600, 60);
        var nearTarget = new Rect(320, 35, 160, 30);
        var fallbackH  = StudioAnnotationGeometry.ComputeExternalBadgePlacement(
            nearTarget, nearTopBar, badge, viewport, isHorizontalBar: true, preferLowSide: true);
        Assert.False(fallbackH.IsFlipped);
        Assert.True(fallbackH.BadgeRect.Top >= nearTopBar.Bottom + 10d - 1e-4);

        // 2. 竖版信息栏左右均宽裕，preferLowSide=true 时胶囊优先落在左侧（与右侧标尺分置）
        var vBar      = new Rect(300, 60, 180, 380);
        var vTarget   = new Rect(330, 180, 100, 30);
        var leftBadge = StudioAnnotationGeometry.ComputeExternalBadgePlacement(
            vTarget, vBar, badge, viewport, isHorizontalBar: false, preferLowSide: true);
        Assert.True(leftBadge.IsFlipped);
        Assert.True(leftBadge.BadgeRect.Right <= vBar.Left - 10d + 1e-4);

        // 左侧空间不足时回退到右侧
        var nearLeftBar = new Rect(30, 60, 180, 380);
        var nearVTarget = new Rect(60, 180, 100, 30);
        var fallbackV   = StudioAnnotationGeometry.ComputeExternalBadgePlacement(
            nearVTarget, nearLeftBar, badge, viewport, isHorizontalBar: false, preferLowSide: true);
        Assert.False(fallbackV.IsFlipped);
        Assert.True(fallbackV.BadgeRect.Left >= nearLeftBar.Right + 10d - 1e-4);
    }

    [Fact]
    public void ComputeVerticalRulerTrackOffsets_prevents_inner_label_from_crossing_outer_and_chain_tracks()
    {
        var offsets = StudioAnnotationGeometry.ComputeVerticalRulerTrackOffsets(
            innerTrackGap: 26d,
            minOuterTrackGap: 48d,
            minChainTrackGap: 70d,
            innerLabelWidth: 42d,
            outerLabelWidth: 48d);

        // 内层文字从 26 + 6 开始占 42px（右缘 74），外层轨必须留在其右侧且保持清晰间距
        Assert.Equal(26d, offsets.InnerOffset, 4);
        Assert.True(offsets.OuterOffset >= 26d + 6d + 42d + 14d);
        Assert.True(offsets.ChainOffset >= offsets.OuterOffset + 6d + 48d + 14d);
        Assert.True(offsets.TotalRequiredWidth >= offsets.OuterOffset + 6d + 48d);

        // 无内层标签时维持最小基础轨距
        var minimal = StudioAnnotationGeometry.ComputeVerticalRulerTrackOffsets(26d, 48d, 70d, 0d, 48d);
        Assert.Equal(48d, minimal.OuterOffset, 4);
    }

    [Fact]
    public void ResolveCrossAxisDualSides_splits_narrow_margins_and_keeps_same_side_when_roomy()
    {
        // 单侧空间宽裕：同侧堆叠
        var roomy = StudioAnnotationGeometry.ResolveCrossAxisDualSides(
            lowMargin: 90d, highMargin: 90d, sameSideRequired: 76d, singleTrackRequired: 38d);
        Assert.False(roomy.IsSplit);
        Assert.True(roomy.OuterOnHighSide);
        Assert.True(roomy.InnerOnHighSide);

        // 单侧都装不下双轨（各 42px），但足够各放一条单轨：自动分置两侧
        var narrow = StudioAnnotationGeometry.ResolveCrossAxisDualSides(
            lowMargin: 42d, highMargin: 42d, sameSideRequired: 76d, singleTrackRequired: 38d);
        Assert.True(narrow.IsSplit);
        Assert.NotEqual(narrow.OuterOnHighSide, narrow.InnerOnHighSide);

        // 另一侧空间极其局促时，不强拆到越界侧
        var crampedLow = StudioAnnotationGeometry.ResolveCrossAxisDualSides(
            lowMargin: 10d, highMargin: 50d, sameSideRequired: 76d, singleTrackRequired: 38d);
        Assert.False(crampedLow.IsSplit);
        Assert.True(crampedLow.OuterOnHighSide);
    }

    [Fact]
    public void LayoutChainSegments_staggers_narrow_adjacent_segments_without_overlap()
    {
        var segments = new[]
        {
            new ChainSegmentInput(100, 120, "20"),
            new ChainSegmentInput(120, 126, "6"),
            new ChainSegmentInput(126, 140, "14"),
            new ChainSegmentInput(140, 260, "120"),
        };

        var layouts = StudioAnnotationGeometry.LayoutChainSegments(segments, baseTrackCoord: 300d, outwardSign: 1d, labelExtent: 26d);
        Assert.Equal(4, layouts.Count);
        Assert.True(layouts[0].IsStaggered);
        Assert.True(layouts[1].IsStaggered);
        Assert.False(layouts[3].IsStaggered);

        // 所有错层标签横向间距满足至少 26px，不发生重合
        var staggered = layouts.Where(l => l.IsStaggered).ToArray();
        for (var i = 1; i < staggered.Length; i++)
        {
            Assert.True(staggered[i].LabelCenter - staggered[i - 1].LabelCenter >= 26d);
        }
    }

    [Fact]
    public Task BuiltInThemes_derive_accessible_annotation_palettes_across_all_modes() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var white = new ArgbColor(255, 255, 255, 255);
            var black = new ArgbColor(255, 0, 0, 0);

            foreach (var theme in BuiltInThemes.All)
            {
                foreach (var mode in new[] { ApplicationTheme.Light, ApplicationTheme.Dark })
                {
                    var palette = ThemeService.BuildPalette(theme, mode);
                    var ann     = palette.Annotation;

                    // 1. Obsidian Dark/Light 及所有主题选框在白底和黑底均不能隐身
                    var selRgb    = new ArgbColor(255, ann.SelectionLine.Red, ann.SelectionLine.Green, ann.SelectionLine.Blue);
                    var vsWhiteLc = Math.Abs(PerceptualColor.ComputeApcaLc(selRgb, white));
                    var vsBlackLc = Math.Abs(PerceptualColor.ComputeApcaLc(selRgb, black));
                    Assert.True(vsWhiteLc >= 35.0d, $"{theme.Id} ({mode}) SelectionLine vs #FFFFFF |Lc|={vsWhiteLc:F1} < 35");
                    Assert.True(vsBlackLc >= 30.0d, $"{theme.Id} ({mode}) SelectionLine vs #000000 |Lc|={vsBlackLc:F1} < 30");

                    // 2. 圆角尺寸标签保持无色偏中性浮层实底填充、文字高对比度，且暗色模式下明显抬升于暗房舞台之上
                    Assert.Equal((byte)255, ann.BadgeFill.Alpha);
                    var valRgb    = new ArgbColor(255, ann.BadgeValueText.Red, ann.BadgeValueText.Green, ann.BadgeValueText.Blue);
                    var badgeTextLc = Math.Abs(PerceptualColor.ComputeApcaLc(valRgb, ann.BadgeFill));
                    Assert.True(badgeTextLc >= 60.0d, $"{theme.Id} ({mode}) BadgeValueText on BadgeFill |Lc|={badgeTextLc:F1} < 60");

                    var colors = mode == ApplicationTheme.Light ? theme.Light : theme.Dark;
                    if (ThemeSerializer.TryParseArgb(colors.Background, out var themeBg))
                    {
                        var bgLch         = PerceptualColor.FromArgb(themeBg);
                        var badgeFillLch  = PerceptualColor.FromArgb(ann.BadgeFill);
                        var badgeBorderLch = PerceptualColor.FromArgb(ann.BadgeBorder);
                        Assert.True(Math.Abs(badgeFillLch.C - bgLch.C) < 0.02d,
                            $"{theme.Id} ({mode}) BadgeFill should stay hue-neutral (chroma {badgeFillLch.C:F3} vs bg {bgLch.C:F3})");
                        Assert.True(Math.Abs(badgeBorderLch.C - bgLch.C) < 0.02d,
                            $"{theme.Id} ({mode}) BadgeBorder should stay hue-neutral (chroma {badgeBorderLch.C:F3} vs bg {bgLch.C:F3})");

                        if (mode == ApplicationTheme.Dark)
                        {
                            var stageL = PerceptualColor.FromArgb(palette.BackgroundWorkspaceStage).L;
                            Assert.True(badgeFillLch.L - stageL > 0.04d,
                                $"{theme.Id} ({mode}) BadgeFill lightness {badgeFillLch.L:F3} should lift cleanly above stage {stageL:F3}");
                        }
                    }

                    // 3. 高饱和主题（Amber / Crimson）标签填充保持克制，不使用纯 Accent 大面积铺底
                    if (theme.Id is BuiltInThemes.AmberThemeId or BuiltInThemes.CrimsonThemeId)
                    {
                        var seedColor = ThemeSerializer.TryParseArgb(colors.Accent, out var parsed)
                            ? parsed
                            : ann.PrimaryLine;
                        var badgeC = PerceptualColor.FromArgb(ann.BadgeFill).C;
                        var seedC  = PerceptualColor.FromArgb(seedColor).C;
                        Assert.True(badgeC < seedC * 0.5d, $"{theme.Id} ({mode}) BadgeFill chroma {badgeC:F3} should stay restrained vs Accent {seedC:F3}");
                    }
                }
            }

            // 验证运行时 ResourceDictionary 正确注入全部 11 个标注色资源
            var service = ThemeService.CreateInMemory();
            try
            {
                service.Initialize();
                service.SetActiveTheme(BuiltInThemes.ObsidianThemeId);
                service.SetTheme(ApplicationTheme.Dark);
                var app      = Application.Current!;
                var expected = ThemeService.BuildPalette(service.ActiveTheme, ApplicationTheme.Dark).Annotation;
                foreach (var (key, color) in new[]
                         {
                             ("Brush.Annotation.SelectionLine", expected.SelectionLine),
                             ("Brush.Annotation.PenetratingLine", expected.PenetratingLine),
                             ("Brush.Annotation.PrimaryLine", expected.PrimaryLine),
                             ("Brush.Annotation.PrimaryCap", expected.PrimaryCap),
                             ("Brush.Annotation.SecondaryLine", expected.SecondaryLine),
                             ("Brush.Annotation.ExtensionLine", expected.ExtensionLine),
                             ("Brush.Annotation.BadgeFill", expected.BadgeFill),
                             ("Brush.Annotation.BadgeBorder", expected.BadgeBorder),
                             ("Brush.Annotation.BadgeValueText", expected.BadgeValueText),
                             ("Brush.Annotation.BadgeUnitText", expected.BadgeUnitText),
                             ("Brush.Annotation.HandleFill", expected.HandleFill),
                         })
                {
                    Assert.True(app.TryFindResource(key, app.ActualThemeVariant, out var resource), $"Missing {key}");
                    var brush = Assert.IsAssignableFrom<ISolidColorBrush>(resource);
                    Assert.Equal(Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue), brush.Color);
                }
            }
            finally
            {
                service.ResetToDefault();
            }
        });

    [Fact]
    public void AnnotationDensityLevel_persists_and_toggles_between_off_and_last_active_level()
    {
        Directory.CreateDirectory(_root);
        var settingsPath = Path.Combine(_root, "settings.json");
        var config       = new ApplicationConfigurationService(null, settingsPath);
        Assert.Equal(AnnotationDensityLevel.Standard, config.Configuration.Global.AnnotationDensity);

        var repository = new ControlledStudioRepository(StudioTestFixtures.Document());
        var serializer = new TemplateDocumentSerializer();
        using var studio = new StudioWorkspaceViewModel(
            repository,
            new StudioSaveService(repository),
            new StudioDraftFactory(serializer, config),
            new StudioStructureEditor(serializer),
            serializer,
            new LocalizationService("en-US", preferencePath: null),
            configuration: config);

        studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
        Assert.Equal(AnnotationDensityLevel.Standard, studio.AnnotationDensity);
        Assert.True(studio.ShowPreviewGuides);

        // 切换为 Detailed 应写入 settings.json，跨实例重载恢复
        studio.SetAnnotationDensityCommand.Execute(AnnotationDensityLevel.Detailed);
        Assert.Equal(AnnotationDensityLevel.Detailed, studio.AnnotationDensity);
        Assert.True(studio.IsAnnotationDetailed);

        var reloaded = new ApplicationConfigurationService(null, settingsPath);
        Assert.Equal(AnnotationDensityLevel.Detailed, reloaded.Configuration.Global.AnnotationDensity);
        var json = JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject();
        Assert.Equal("detailed", json["global"]!["annotationDensity"]!.GetValue<string>());

        // Ctrl+;（TogglePreviewGuidesCommand）应在 Off 与 Detailed 之间往返而不丢失上一次档位
        studio.TogglePreviewGuidesCommand.Execute(null);
        Assert.Equal(AnnotationDensityLevel.Off, studio.AnnotationDensity);
        Assert.False(studio.ShowPreviewGuides);

        studio.TogglePreviewGuidesCommand.Execute(null);
        Assert.Equal(AnnotationDensityLevel.Detailed, studio.AnnotationDensity);
        Assert.True(studio.ShowPreviewGuides);

        // 恢复默认 Standard 后移除稀疏覆盖键
        studio.AnnotationDensity = AnnotationDensityLevel.Standard;
        Assert.Null(JsonNode.Parse(File.ReadAllText(settingsPath))!["global"]);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void Bordered_selection_padding_keeps_corner_handles_outside_container_border(double dpr)
    {
        Assert.Equal(1.0d, StudioAnnotationGeometry.ResolveSelectionPadding(false));
        Assert.Equal(4.0d, StudioAnnotationGeometry.ResolveSelectionPadding(true));

        var raw     = new Rect(40.25, 22.75, 160d, 44d);
        var padding = StudioAnnotationGeometry.ResolveSelectionPadding(true);
        var snapped = StudioAnnotationGeometry.SnapOuterStrokeRect(raw, 2.0d, dpr, padding);
        const double handleHalf = 2.5d;
        // 5x5px 控制点内沿（corner +/- 2.5）仍与容器边界保留净空，不会压在真实线框四角上。
        Assert.True(snapped.Left + handleHalf < raw.Left - 1.0d);
        Assert.True(snapped.Top + handleHalf < raw.Top - 1.0d);
        Assert.True(snapped.Right - handleHalf > raw.Right + 1.0d);
        Assert.True(snapped.Bottom - handleHalf > raw.Bottom + 1.0d);
    }

    [Fact]
    public void Selection_flash_opacity_pulses_smoothly_and_returns_zero_after_duration()
    {
        Assert.Equal(0d, StudioAnnotationGeometry.ComputeSelectionFlashOpacity(-10d));
        Assert.Equal(0d, StudioAnnotationGeometry.ComputeSelectionFlashOpacity(0d), 6);
        var peak1 = StudioAnnotationGeometry.ComputeSelectionFlashOpacity(
            StudioAnnotationGeometry.SelectionFlashDurationMs * 0.15d);
        var dip   = StudioAnnotationGeometry.ComputeSelectionFlashOpacity(
            StudioAnnotationGeometry.SelectionFlashDurationMs * 0.45d);
        var peak2 = StudioAnnotationGeometry.ComputeSelectionFlashOpacity(
            StudioAnnotationGeometry.SelectionFlashDurationMs * 0.65d);
        Assert.Equal(1.0d, peak1, 3);
        Assert.InRange(dip, 0.2d, 0.25d);
        Assert.InRange(peak2, 0.88d, 0.92d);
        Assert.Equal(0d, StudioAnnotationGeometry.ComputeSelectionFlashOpacity(
            StudioAnnotationGeometry.SelectionFlashDurationMs));
        Assert.Equal(0d, StudioAnnotationGeometry.ComputeSelectionFlashOpacity(
            StudioAnnotationGeometry.SelectionFlashDurationMs + 500d));
    }

    [Fact]
    public Task Overlay_hides_box_in_finished_view_and_flashes_briefly_when_switching_nodes_with_annotations_off() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var control = new StudioPreviewOverlayControl { Width = 800, Height = 500 };
            var image   = new Rect(50, 50, 700, 400);
            var vp      = new Parergon.App.Models.Rendering.Containers.DuRect(0, 0, 700, 400);
            var regionA = new[] { new Parergon.App.Models.Rendering.Containers.DuRect(20, 20, 120, 40) };
            var regionB = new[] { new Parergon.App.Models.Rendering.Containers.DuRect(160, 20, 140, 40) };

            StudioPreviewOverlaySnapshot Snap(
                bool isInfoBar,
                AnnotationDensityLevel density,
                string? nodeId,
                IReadOnlyList<Parergon.App.Models.Rendering.Containers.DuRect> regions) => new(
                ImageRect: image,
                ViewportDu: vp,
                Density: density,
                IsInfoBarView: isInfoBar,
                IsCanvasSelected: false,
                SelectedRegions: regions,
                SelectedName: nodeId ?? "",
                SelectedSizeDu: new(120, 40),
                SelectedNeighborSpan: null,
                HoveredRegions: [],
                HoveredName: "",
                HoveredSizeDu: null,
                HoveredNeighborSpan: null,
                IsHoveringSelectedNode: false,
                HoveredHandle: null,
                HoveredHandleText: "",
                InfoBarRuler: null,
                LayoutGuides: [],
                CanvasBounds: vp,
                HighlightSide: null,
                SelectedNodeId: nodeId,
                SelectedHasBorder: true,
                HoveredHasBorder: false);

            // 1. 初次以标注关闭状态进入信息栏不主动闪烁
            control.UpdateSnapshot(Snap(true, AnnotationDensityLevel.Off, "node-a", regionA));
            Assert.Equal(0d, control.CurrentFlashOpacity);

            // 2. 在信息栏关闭标注时切换到另一个节点，触发闪烁并在结束后自动归零
            control.UpdateSnapshot(Snap(true, AnnotationDensityLevel.Off, "node-b", regionB));
            control.AdvanceSelectionFlash(StudioAnnotationGeometry.SelectionFlashDurationMs * 0.15d);
            Assert.True(control.CurrentFlashOpacity > 0.9d);
            control.AdvanceSelectionFlash(StudioAnnotationGeometry.SelectionFlashDurationMs + 10d);
            Assert.Equal(0d, control.CurrentFlashOpacity);

            // 3. 切回标注开启或切至成片视图时立即停止闪烁
            control.UpdateSnapshot(Snap(true, AnnotationDensityLevel.Off, "node-a", regionA));
            control.AdvanceSelectionFlash(StudioAnnotationGeometry.SelectionFlashDurationMs * 0.15d);
            Assert.True(control.CurrentFlashOpacity > 0.9d);
            control.UpdateSnapshot(Snap(true, AnnotationDensityLevel.Standard, "node-a", regionA));
            Assert.Equal(0d, control.CurrentFlashOpacity);

            control.UpdateSnapshot(Snap(true, AnnotationDensityLevel.Off, "node-a", regionA));
            control.UpdateSnapshot(Snap(true, AnnotationDensityLevel.Off, "node-b", regionB));
            control.AdvanceSelectionFlash(StudioAnnotationGeometry.SelectionFlashDurationMs * 0.15d);
            Assert.True(control.CurrentFlashOpacity > 0.9d);
            control.UpdateSnapshot(Snap(false, AnnotationDensityLevel.Off, "node-b", regionB));
            Assert.Equal(0d, control.CurrentFlashOpacity);
        });
}
