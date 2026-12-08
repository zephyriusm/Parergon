using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Controls;
using Parergon.App.Views.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class RevealIntoViewBehaviorTests
{
    [Fact]
    public Task Same_context_reveal_scrolls_target_into_view_while_context_switch_does_not() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var first  = new RevealModel { Shown = false };
            var second = new RevealModel { Shown = true };
            var target = new Border
            {
                Height  = 60,
                IsVisible = false,
            };
            target.Bind(Visual.IsVisibleProperty, new Avalonia.Data.Binding(nameof(RevealModel.Shown)));
            RevealIntoViewBehavior.SetIsEnabled(target, true);
            RevealIntoViewBehavior.SetBottomPadding(target, 14);

            var scroll = new ScrollViewer
            {
                Width  = 240,
                Height = 200,
                Content = new StackPanel
                {
                    Children =
                    {
                        new Border { Height = 260 },
                        target,
                        new Border { Height = 20 },
                    }
                }
            };
            var window = new Window
            {
                Width       = 260,
                Height      = 220,
                DataContext = first,
                Content     = scroll,
            };
            try
            {
                window.Show();
                await StudioInteractionViewTests.DrainAsync(window, scroll);
                Assert.Equal(0, scroll.Offset.Y, 0.5);

                // 同一上下文下从隐藏变为可见：自动向下滚入视口并保留底部留白。
                first.Shown = true;
                await StudioInteractionViewTests.DrainAsync(window, scroll);
                Assert.True(scroll.Offset.Y > 0);
                var bottomInViewport = target.TranslatePoint(new Point(0, target.Bounds.Height + 14), scroll)!.Value.Y;
                Assert.True(bottomInViewport <= scroll.Viewport.Height + 1.0,
                    $"Target bottom {bottomInViewport} exceeded viewport {scroll.Viewport.Height}.");

                // 重置滚动位置并切换到初始已可见的新上下文：不得误触发滚动。
                scroll.Offset = new Vector(0, 0);
                await StudioInteractionViewTests.DrainAsync(window, scroll);
                window.DataContext = second;
                await StudioInteractionViewTests.DrainAsync(window, scroll);
                Assert.Equal(0, scroll.Offset.Y, 0.5);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Studio_radius_reveal_scrolls_inspector_down_to_expose_radius_input() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var services = new ServiceCollection()
                .AddWatermarkApplication()
                .AddSingleton<ApplicationConfigurationService>(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();
            var studio = services.GetRequiredService<StudioWorkspaceViewModel>();
            studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));

            var view = new StudioView { DataContext = studio };
            // 模拟较矮窗口，使右侧属性检查器需要滚动才能看到最底部的圆角行。
            var window = new Window { Width = 1280, Height = 560, Content = view };
            try
            {
                window.Show();
                await StudioInteractionViewTests.DrainAsync(window, view);

                studio.AddContainerCommand.Execute(null);
                await StudioInteractionViewTests.DrainAsync(window, view);

                var inspector = view.FindStudioControl<StudioObjectInspectorView>("StudioObjectInspector")!;
                var scroll    = inspector.FindAncestorOfType<ScrollViewer>()!;
                var radiusGroup = view.FindStudioControl<Grid>("StudioRadiusGroup")!;

                // 展开底框样式，滚动条自动带出展开区。
                view.FindStudioControl<Button>("StudioAddBoxStyleButton")!.Command!.Execute(null);
                await StudioInteractionViewTests.DrainAsync(window, view);
                var offsetBeforeRadius = scroll.Offset.Y;

                // 输入边框线宽触发圆角行弹出：自动向下滚动确保圆角行完整可见。
                studio.ObjectPanel!.BorderWidth = "2";
                await StudioInteractionViewTests.DrainAsync(window, view);
                Assert.True(radiusGroup.IsVisible);
                Assert.True(scroll.Offset.Y >= offsetBeforeRadius);
                var radiusBottom = radiusGroup.TranslatePoint(new Point(0, radiusGroup.Bounds.Height), scroll)!.Value.Y;
                Assert.True(radiusBottom <= scroll.Viewport.Height + 1.0,
                    $"Radius group bottom {radiusBottom} exceeded scroll viewport {scroll.Viewport.Height}.");
                await studio.LiveApplyWork;

                // 切去根节点再切回该已有圆角的容器：若手动置顶，切回时不会误滚到底部。
                var containerNode = studio.SelectedNode!;
                studio.SelectedNode = studio.RootNodes[0];
                await StudioInteractionViewTests.DrainAsync(window, view);
                scroll.Offset = new Vector(0, 0);
                await StudioInteractionViewTests.DrainAsync(window, view);

                studio.SelectedNode = containerNode;
                await StudioInteractionViewTests.DrainAsync(window, view);
                Assert.True(radiusGroup.IsVisible);
                Assert.Equal(0, scroll.Offset.Y, 0.5);
            }
            finally
            {
                window.Close();
            }
        });

    private sealed class RevealModel : ViewModelBase
    {
        private bool _shown;

        public bool Shown
        {
            get => _shown;
            set => SetProperty(ref _shown, value);
        }
    }
}
