using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Controls;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LogoSizePolicyTests
{
    private static readonly TemplateDocumentSerializer Serializer = new();

    [Theory]
    [InlineData("auto", true, "auto")]
    [InlineData("AUTO", true, "auto")]
    [InlineData("自动", true, "auto")]
    [InlineData(" 56 ", true, "56")]
    [InlineData("47.5", true, "48")]
    [InlineData("2", true, "16")]
    [InlineData("999", true, "240")]
    [InlineData("", false, "")]
    [InlineData("not-a-size", false, "")]
    [InlineData("NaN", false, "")]
    public void TryNormalize_handles_auto_rounding_clamping_and_invalid_inputs(string raw, bool expectedOk,
        string expectedNormalized)
    {
        var ok = LogoSizePolicy.TryNormalize(raw, out var normalized);
        Assert.Equal(expectedOk, ok);
        if (expectedOk)
        {
            Assert.Equal(expectedNormalized, normalized);
        }
    }

    [Fact]
    public void
        ResolveAutoHeight_prefers_known_container_width_falls_back_to_photo_and_allows_height_constraint_below_28()
    {
        // 底部横栏：参考宽度 1000 du -> base 55 du；9:16 竖图参考宽度 562.5 -> base 30.9375 du
        Assert.Equal(55d, LogoSizePolicy.ResolveAutoHeight(1000, knownWidthDu: 1000, availableHeightDu: null), 4);
        Assert.Equal(562.5 * 0.055,
            LogoSizePolicy.ResolveAutoHeight(562.5, knownWidthDu: 562.5, availableHeightDu: null), 4);

        // 左侧窄栏内容宽 120 du：优先使用 120 而非照片宽 1000 -> Clamp(6.6, 28, 72) = 28 du
        Assert.Equal(28d, LogoSizePolicy.ResolveAutoHeight(1000, knownWidthDu: 120, availableHeightDu: null), 4);

        // 300 du 独立容器：优先使用 300 -> Clamp(16.5, 28, 72) = 28 du
        Assert.Equal(28d, LogoSizePolicy.ResolveAutoHeight(1000, knownWidthDu: 300, availableHeightDu: null), 4);

        // 容器宽度依赖子元素（knownWidthDu == null）时，退回使用照片宽度
        Assert.Equal(55d, LogoSizePolicy.ResolveAutoHeight(1000, knownWidthDu: null, availableHeightDu: null), 4);

        // 极矮固定信息栏：内高 32，上下 padding 12 -> 可用高度 20 -> 20 * 0.75 = 15 < 28，不突破约束
        Assert.Equal(15d, LogoSizePolicy.ResolveAutoHeight(1000, knownWidthDu: 1000, availableHeightDu: 20), 4);
    }

    [Fact]
    public void ResolveOpticallyBalancedSize_compresses_wide_logos_and_caps_against_extreme_ratios_and_narrow_widths()
    {
        // 1:1 方形标（如 Nikon）和竖标（如 Apple 0.82:1）保持目标高度，不放大
        var square = LogoSizePolicy.ResolveOpticallyBalancedSize(40, 1.0);
        Assert.Equal(40d, square.Width, 4);
        Assert.Equal(40d, square.Height, 4);

        var vertical = LogoSizePolicy.ResolveOpticallyBalancedSize(40, 0.82);
        Assert.Equal(40d, vertical.Height, 4);
        Assert.Equal(40d * 0.82, vertical.Width, 4);

        // 4.2:1（Canon）、5.1:1（Lumix）、6.0:1（Fujifilm）：软压缩后高度柔和递减、保持精确宽高比
        var canon    = LogoSizePolicy.ResolveOpticallyBalancedSize(40, 4.2);
        var lumix    = LogoSizePolicy.ResolveOpticallyBalancedSize(40, 5.1);
        var fujifilm = LogoSizePolicy.ResolveOpticallyBalancedSize(40, 6.0);
        Assert.True(canon.Height is > 25 and < 28);
        Assert.True(lumix.Height < canon.Height && lumix.Width > canon.Width);
        Assert.Equal(5.1, lumix.Width / lumix.Height, 4);
        Assert.Equal(6.0, fujifilm.Width / fujifilm.Height, 4);

        // 13.1:1 超宽纯文字标（Hasselblad text）：触发 4.5 * targetHeight 最大宽上限（180），高度同步紧贴收缩无死空白
        var extreme = LogoSizePolicy.ResolveOpticallyBalancedSize(40, 13.1);
        Assert.Equal(180d, extreme.Width, 4);
        Assert.Equal(180d / 13.1, extreme.Height, 4);

        // 极窄容器（可用宽 60 du）：进一步封顶到 60，盒子紧贴实际比例
        var narrow = LogoSizePolicy.ResolveOpticallyBalancedSize(40, 5.0, availableWidthDu: 60);
        Assert.Equal(60d, narrow.Width, 4);
        Assert.Equal(12d, narrow.Height, 4);
    }

    [Fact]
    public void Wordmark_width_limit_allows_wider_wordmarks_than_symbols_before_soft_compression()
    {
        var symbolWide = LogoSizePolicy.ResolveOpticallyBalancedSize(40, 10.0,
            maxWidthFactor: LogoSizePolicy.MaxSoftCompressedWidthFactor);
        var wordmarkWide = LogoSizePolicy.ResolveOpticallyBalancedSize(40, 10.0,
            maxWidthFactor: LogoSizePolicy.WordmarkMaxSoftCompressedWidthFactor);

        // Symbol/默认 宽限 4.5x：10^0.7 ≈ 5.01 > 4.5 触发封顶，180 / 10 = 18
        Assert.Equal(180d, symbolWide.Width, 4);
        Assert.Equal(18d, symbolWide.Height, 4);
        // Wordmark 宽限 6.5x：10^0.7 ≈ 5.01 < 6.5 未触及封顶，保持视觉均衡比例
        Assert.Equal(40d * Math.Pow(10.0, 0.7), wordmarkWide.Width, 4);
        Assert.Equal(40d / Math.Pow(10.0, 0.3), wordmarkWide.Height, 4);
    }

    [Fact]
    public void Evaluator_and_plan_builder_apply_auto_known_space_without_dead_whitespace_or_cycles()
    {
        var logos      = new LogoRegistry();
        var lumix      = logos.ResolveRequired("brand.lumix.wordmark");
        var lumixRatio = (double)lumix.IntrinsicSize.WidthPx / (double)lumix.IntrinsicSize.HeightPx;
        var builder = new ContainerNativePlanBuilder(new ContainerPlacementResolver(new ContainerLayoutEngine()),
            new FontRegistry(), logos, new NativeTextMeasurementService());
        var evaluator =
            new TemplateDefinitionEvaluator(Serializer, new FontRegistry(), logos, new NativeTextMeasurementService());

        var baseDef = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var contextLandscape =
            new ContainerOutputContext(new RasterImageSize(3000, 2000), new RasterImageSize(1500, 1000));
        var contextPortrait =
            new ContainerOutputContext(new RasterImageSize(1080, 1920), new RasterImageSize(1080, 1920));
        var metadata = new ImageMetadata { CameraMake = "LUMIX" };

        // 1. 底部横栏：自动尺寸在 3:2 横图与 9:16 窄竖图下自适应且紧贴比例
        var autoLogo = new LogoNode
        {
            NodeId = "auto-logo", Source = new RegisteredLogoSource { AssetId = "brand.lumix.wordmark" }, Size = null
        };
        var bottomDef = baseDef with
        {
            Frame = baseDef.Frame with
            {
                Bottom = new InfoBarFrameEdge
                {
                    Bar = new FrameInfoBar
                    {
                        Id        = "bottom",
                        Thickness = new ContentAxisSize(),
                        Root = new ContainerNode
                        {
                            NodeId   = "bottom-root",
                            Layout   = new StackLayout { Direction = StackDirection.Horizontal },
                            Children = [new ChildSlot { Node = autoLogo }],
                        },
                    },
                },
            },
        };

        var landscapePlan =
            builder.Build(evaluator.Evaluate(Serializer.CreateSnapshot(bottomDef), metadata, contextLandscape).Document,
                contextLandscape);
        var portraitPlan =
            builder.Build(evaluator.Evaluate(Serializer.CreateSnapshot(bottomDef), metadata, contextPortrait).Document,
                contextPortrait);
        var landscapeBox = FindBox(landscapePlan.Layout.Placements[0].Root, "auto-logo");
        var portraitBox  = FindBox(portraitPlan.Layout.Placements[0].Root, "auto-logo");
        Assert.Equal(lumixRatio, landscapeBox.Width / landscapeBox.Height, 3);
        Assert.Equal(lumixRatio, portraitBox.Width / portraitBox.Height, 3);
        Assert.True(landscapeBox.Height > portraitBox.Height);

        // 2. 极矮固定底栏（总厚 32，inset 0，padding 上下共 12 -> 可用高度 20 -> 期望压低至 15）
        var crampedDef = baseDef with
        {
            Frame = baseDef.Frame with
            {
                Bottom = new InfoBarFrameEdge
                {
                    Bar = new FrameInfoBar
                    {
                        Id        = "cramped",
                        Thickness = new FixedAxisSize { Value = new AbsoluteLength(32) },
                        Root = new ContainerNode
                        {
                            NodeId   = "cramped-root",
                            Layout   = new StackLayout { Direction = StackDirection.Horizontal },
                            Padding  = new Insets { Top            = 6, Bottom = 6 },
                            Children = [new ChildSlot { Node = autoLogo }],
                        },
                    },
                },
            },
        };
        var crampedPlan =
            builder.Build(
                evaluator.Evaluate(Serializer.CreateSnapshot(crampedDef), metadata, contextLandscape).Document,
                contextLandscape);
        var crampedBox      = FindBox(crampedPlan.Layout.Placements[0].Root, "auto-logo");
        var expectedCramped = LogoSizePolicy.ResolveOpticallyBalancedSize(15, lumixRatio, 1000);
        Assert.Equal(expectedCramped.Width, crampedBox.Width, 3);
        Assert.Equal(expectedCramped.Height, crampedBox.Height, 3);
        Assert.True(crampedBox.Height <= 20);

        // 3. 极窄左侧固定栏（内容宽 60 du）：受 availableWidthDu 封顶而不溢出
        var narrowLeftDef = baseDef with
        {
            Frame = baseDef.Frame with
            {
                Bottom = new NoFrameEdge(),
                Left = new InfoBarFrameEdge
                {
                    Bar = new FrameInfoBar
                    {
                        Id        = "left",
                        Thickness = new FixedAxisSize { Value = new AbsoluteLength(80) },
                        Root = new ContainerNode
                        {
                            NodeId   = "left-root",
                            Layout   = new StackLayout { Direction = StackDirection.Vertical },
                            Padding  = new Insets { Left           = 10, Right = 10 },
                            Children = [new ChildSlot { Node = autoLogo }],
                        },
                    },
                },
            },
        };
        var leftPlan =
            builder.Build(
                evaluator.Evaluate(Serializer.CreateSnapshot(narrowLeftDef), metadata, contextLandscape).Document,
                contextLandscape);
        var leftBox = FindBox(leftPlan.Layout.Placements[0].Root, "auto-logo");
        Assert.Equal(60d, leftBox.Width, 3);
        Assert.Equal(60d / lumixRatio, leftBox.Height, 3);

        // 4. Overlay 内部固定宽 300 du 的独立容器，嵌套在随内容 Overlay 中，能正确传递 300 du 参考宽
        var overlayDef = baseDef with
        {
            Overlays =
            [
                new OverlayInfoBar
                {
                    Id        = "overlay",
                    Reference = new PhotoOverlayReference(),
                    Root = new ContainerNode
                    {
                        NodeId = "overlay-root",
                        Layout = new StackLayout { Direction = StackDirection.Vertical },
                        Children =
                        [
                            new ChildSlot
                            {
                                Node = new ContainerNode
                                {
                                    NodeId = "overlay-card",
                                    Size = new NodeSize
                                    {
                                        Width = new FixedAxisSize { Value = new AbsoluteLength(300) }
                                    },
                                    Layout   = new StackLayout { Direction = StackDirection.Horizontal },
                                    Children = [new ChildSlot { Node = autoLogo }],
                                },
                            },
                        ],
                    },
                },
            ],
        };
        var overlayPlan =
            builder.Build(
                evaluator.Evaluate(Serializer.CreateSnapshot(overlayDef), metadata, contextLandscape).Document,
                contextLandscape);
        var overlayBox      = FindBox(overlayPlan.Layout.Placements.Single(p => p.Id == "overlay").Root, "auto-logo");
        var expectedOverlay = LogoSizePolicy.ResolveOpticallyBalancedSize(28, lumixRatio, 300);
        Assert.Equal(expectedOverlay.Width, overlayBox.Width, 3);
        Assert.Equal(expectedOverlay.Height, overlayBox.Height, 3);

        // 5. 手动单值（如 72 du）与旧模板双轴固定（如 Impression Frame 的 120×72）保持各自预期
        var singleHeightLogo = autoLogo with { NodeId = "manual-logo", Size = LogoSizePolicy.CreateNodeSize("72"), };
        var legacyFixedLogo = new LogoNode
        {
            NodeId = "legacy-logo",
            Source = new RegisteredLogoSource { AssetId = "brand.nikon.symbol" },
            Size = new NodeSize
            {
                Width  = new FixedAxisSize { Value = new AbsoluteLength(120) },
                Height = new FixedAxisSize { Value = new AbsoluteLength(72) },
            },
        };
        var mixedDef = bottomDef with
        {
            Frame = bottomDef.Frame with
            {
                Bottom = new InfoBarFrameEdge
                {
                    Bar = new FrameInfoBar
                    {
                        Id        = "bottom",
                        Thickness = new ContentAxisSize(),
                        Root = new ContainerNode
                        {
                            NodeId = "bottom-root",
                            Layout = new StackLayout { Direction = StackDirection.Horizontal },
                            Children =
                            [
                                new ChildSlot { Node = singleHeightLogo },
                                new ChildSlot { Node = legacyFixedLogo },
                            ],
                        },
                    },
                },
            },
        };
        var mixedPlan =
            builder.Build(evaluator.Evaluate(Serializer.CreateSnapshot(mixedDef), metadata, contextLandscape).Document,
                contextLandscape);
        var manualBox      = FindBox(mixedPlan.Layout.Placements[0].Root, "manual-logo");
        var legacyBox      = FindBox(mixedPlan.Layout.Placements[0].Root, "legacy-logo");
        var expectedManual = LogoSizePolicy.ResolveOpticallyBalancedSize(72, lumixRatio);
        Assert.Equal(expectedManual.Width, manualBox.Width, 3);
        Assert.Equal(expectedManual.Height, manualBox.Height, 3);
        Assert.Equal((120d, 72d), (legacyBox.Width, legacyBox.Height));
    }

    [Fact]
    public Task LogoSizeEditor_handles_auto_label_presets_clamping_and_invalid_drafts() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new EditorHost();
            Assert.Equal("Auto", host.Input.Text);
            Assert.False(host.UnitLabel.IsVisible);

            // 热切换 AutoLabel 为中文“自动”时，同步刷新输入框显示和下拉首项，同时保持底层值 "auto"
            host.Editor.AutoLabel = "自动";
            Assert.Equal("自动", host.Input.Text);
            Assert.Equal("auto", host.Model.Text);
            var flyout = Assert.IsType<Flyout>(host.PresetButton.Flyout);
            var list   = Assert.IsType<ListBox>(flyout.Content);
            Assert.Equal("自动", list.Items.Cast<string>().First());

            // 选择数字预设：提交数值并显示 du 单位
            flyout.ShowAt(host.PresetButton);
            Assert.True(flyout.IsOpen);
            list.SelectedItem = "72";
            Assert.Equal("72", host.Model.Text);
            Assert.Equal("72", host.Editor.DraftText);
            Assert.True(host.UnitLabel.IsVisible);
            Assert.False(flyout.IsOpen);

            // 输入超出上限与下限的数值时，失去焦点或回车自动夹紧到 [16, 240]
            host.Input.SetCurrentValue(TextBox.TextProperty, "500");
            host.Input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal("240", host.Model.Text);
            Assert.Equal("240", host.Editor.DraftText);

            host.Input.SetCurrentValue(TextBox.TextProperty, "3");
            host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal("16", host.Model.Text);
            Assert.Equal("16", host.Editor.DraftText);

            // 输入非法文本不提交并恢复原值
            host.Input.SetCurrentValue(TextBox.TextProperty, "bad");
            Assert.False(host.Editor.CommitEdit());
            Assert.Equal("16", host.Model.Text);
            Assert.Equal("16", host.Editor.DraftText);

            // 从下拉选择“自动”重新回到自动档位并隐藏 du
            flyout.ShowAt(host.PresetButton);
            list.SelectedItem = "自动";
            Assert.Equal("auto", host.Model.Text);
            Assert.Equal("自动", host.Editor.DraftText);
            Assert.False(host.UnitLabel.IsVisible);
        });

    [Fact]
    public Task LogoSizeEditor_discards_draft_when_disabled_or_rebound_and_commits_same_preset_once() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var host = new EditorHost(dataContextBinding: true);
            host.Input.SetCurrentValue(TextBox.TextProperty, "88");
            Assert.True(host.UnitLabel.IsVisible);

            // 控件失活时自动丢弃未提交草稿，恢复显示 Auto 并隐藏单位
            host.Editor.IsEnabled = false;
            Assert.Equal("Auto", host.Editor.DraftText);
            Assert.False(host.UnitLabel.IsVisible);
            Assert.False(host.Editor.CommitEdit());
            Assert.Equal("auto", host.Model.Text);

            // 切换 DataContext 时自动收起旧弹层并拦截跨绑定代际的延迟选中
            host.Editor.IsEnabled = true;
            host.Input.SetCurrentValue(TextBox.TextProperty, "96");
            var flyout = Assert.IsType<Flyout>(host.PresetButton.Flyout);
            var list   = Assert.IsType<ListBox>(flyout.Content);
            flyout.ShowAt(host.PresetButton);
            Assert.True(flyout.IsOpen);

            var replacement = new SizeModel { Text = "64" };
            host.Editor.DataContext = replacement;
            Assert.False(flyout.IsOpen);
            host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            list.SelectedItem = "120";
            Assert.Equal("auto", host.Model.Text);
            Assert.Equal("64", replacement.Text);
            Assert.Equal("64", host.Editor.DraftText);

            // 选择与当前显示一致的预设仍触发 1 次提交事件，失焦不再二次提交
            var commits = 0;
            host.Editor.ValueCommitted += (_, _) => commits++;
            flyout.ShowAt(host.PresetButton);
            list.SelectedItem = "64";
            Assert.Equal(1, commits);
            Assert.False(flyout.IsOpen);
            host.Input.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal(1, commits);
        });

    private static DuRect FindBox(LayoutBox root, string suffix)
    {
        if (root.NodeId.EndsWith(":" + suffix, StringComparison.Ordinal))
        {
            return root.Bounds;
        }

        foreach (var child in root.Children)
        {
            if (TryFindBox(child, suffix) is { } found)
            {
                return found;
            }
        }

        throw new InvalidOperationException($"Layout box for '{suffix}' was not found.");
    }

    private static DuRect? TryFindBox(LayoutBox box, string suffix)
    {
        if (box.NodeId.EndsWith(":" + suffix, StringComparison.Ordinal))
        {
            return box.Bounds;
        }

        foreach (var child in box.Children)
        {
            if (TryFindBox(child, suffix) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private sealed class SizeModel : ViewModelBase
    {
        private string _text = LogoSizePolicy.AutoToken;

        public string Text
        {
            get => _text;
            set => SetProperty(ref _text, value);
        }
    }

    private sealed class EditorHost : IDisposable
    {
        private readonly Window      _window;
        private readonly IDisposable _binding;

        public EditorHost(bool dataContextBinding = false)
        {
            Editor = new LogoSizeEditor
            {
                DataContext = Model, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left
            };
            var binding = new Binding(nameof(SizeModel.Text));
            if (!dataContextBinding)
            {
                binding.Source = Model;
            }

            _binding = Editor.Bind(LogoSizeEditor.TextProperty, binding);
            _window  = new Window { Width = 180, Height = 80, Content = new StackPanel { Children = { Editor } } };
            _window.Measure(new Size(180, 80));
            _window.Arrange(new Rect(0, 0, 180, 80));
            _window.UpdateLayout();
            Input        = Editor.FindControl<TextBox>("LogoSizeInput")!;
            UnitLabel    = Editor.FindControl<TextBlock>("LogoSizeUnitLabel")!;
            PresetButton = Editor.FindControl<Button>("LogoSizePresetButton")!;
        }

        public SizeModel Model
        {
            get;
        } = new();

        public LogoSizeEditor Editor
        {
            get;
        }

        public TextBox Input
        {
            get;
        }

        public TextBlock UnitLabel
        {
            get;
        }

        public Button PresetButton
        {
            get;
        }

        public void Dispose()
        {
            ((Flyout)PresetButton.Flyout!).Hide();
            _window.Content = null;
            _binding.Dispose();
            _window.Close();
        }
    }
}
