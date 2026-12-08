using System.Reflection;
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Gallery;
using Parergon.App.Views.Shared;
using Parergon.App.Views.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class TopLevelScalingObserverTests
{
    [Fact]
    public Task Unattached_host_falls_back_to_unit_scaling_and_detach_is_idempotent() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var host = new Border();
            var observer = new TopLevelScalingObserver(host, () =>
            {
            });

            Assert.Null(observer.CurrentTopLevel);
            Assert.Equal(1d, observer.RenderScaling);

            observer.Detach();
            observer.Detach();

            Assert.Null(observer.CurrentTopLevel);
            Assert.Equal(1d, observer.RenderScaling);
        });

    [Fact]
    public Task Attach_subscribes_idempotently_and_switches_windows_without_leaking_handlers() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var host             = new Border();
            var scalingChanges   = 0;
            var deactivatedCount = 0;
            var observer = new TopLevelScalingObserver(
                host,
                () => scalingChanges++,
                () => deactivatedCount++);

            var firstWindow = new Window
            {
                Content = host, Width = 320, Height = 240, ShowInTaskbar = false,
            };
            var secondWindow = new Window { Width = 320, Height = 240, ShowInTaskbar = false, };

            try
            {
                firstWindow.Show();
                secondWindow.Show();

                observer.Attach();
                observer.Attach();
                Assert.Same(firstWindow, observer.CurrentTopLevel);
                Assert.True(observer.RenderScaling > 0d);

                RaiseScalingChanged(firstWindow, 2d);
                RaiseDeactivated(firstWindow);
                Assert.Equal(1, scalingChanges);
                Assert.Equal(1, deactivatedCount);

                // 切换到第二个窗口后，旧窗口事件不得再触发回调。
                observer.AttachTo(secondWindow);
                Assert.Same(secondWindow, observer.CurrentTopLevel);

                RaiseScalingChanged(firstWindow, 1.25d);
                RaiseDeactivated(firstWindow);
                Assert.Equal(1, scalingChanges);
                Assert.Equal(1, deactivatedCount);

                RaiseScalingChanged(secondWindow, 1.75d);
                RaiseDeactivated(secondWindow);
                Assert.Equal(2, scalingChanges);
                Assert.Equal(2, deactivatedCount);

                // Detach 后所有事件停止触发，再次 Detach 保持幂等。
                observer.Detach();
                observer.Detach();
                Assert.Null(observer.CurrentTopLevel);

                RaiseScalingChanged(secondWindow, 1.5d);
                RaiseDeactivated(secondWindow);
                Assert.Equal(2, scalingChanges);
                Assert.Equal(2, deactivatedCount);
            }
            finally
            {
                observer.Detach();
                firstWindow.Close();
                secondWindow.Close();
            }
        });

    [Fact]
    public Task GalleryView_and_StudioView_attach_handle_scaling_and_detach_cleanly() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var services = new ServiceCollection()
                .AddWatermarkApplication()
                .AddSingleton<ITemplateLibraryRepository>(new ControlledStudioRepository(StudioTestFixtures.Document()))
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();

            var galleryView = new GalleryView();
            var galleryWindow = new Window
            {
                Content = galleryView, Width = 800, Height = 600, ShowInTaskbar = false,
            };

            try
            {
                galleryWindow.Show();
                galleryWindow.UpdateLayout();
                RaiseScalingChanged(galleryWindow, 1.5d);
                RaiseDeactivated(galleryWindow);
            }
            finally
            {
                galleryWindow.Content = null;
                galleryWindow.Close();
            }

            var studioVm   = services.GetRequiredService<StudioWorkspaceViewModel>();
            var studioView = new StudioView { DataContext = studioVm, };
            var studioWindow = new Window
            {
                Content = studioView, Width = 800, Height = 600, ShowInTaskbar = false,
            };

            try
            {
                studioWindow.Show();
                studioWindow.UpdateLayout();
                RaiseScalingChanged(studioWindow, 1.5d);
                RaiseDeactivated(studioWindow);
            }
            finally
            {
                studioWindow.Content   = null;
                studioView.DataContext = null;
                studioWindow.Close();
            }
        });

    private static void RaiseScalingChanged(TopLevel topLevel, double scaling)
    {
        var method = typeof(TopLevel).GetMethod(
            "HandleScalingChanged",
            BindingFlags.Instance | BindingFlags.NonPublic,
            [typeof(double)]);
        Assert.NotNull(method);
        method.Invoke(topLevel, [scaling]);
    }

    private static void RaiseDeactivated(WindowBase window)
    {
        var method = typeof(WindowBase).GetMethod(
            "HandleDeactivated",
            BindingFlags.Instance | BindingFlags.NonPublic,
            Type.EmptyTypes);
        Assert.NotNull(method);
        method.Invoke(window, null);
    }
}
