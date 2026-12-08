using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Rendering;
using Parergon.App.Services;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.Views.Gallery;
using Xunit;
using Pointer = Avalonia.Input.Pointer;
namespace Parergon.TemplateContractTests;

public sealed class PreviewViewportInteractionTests
{
    [Theory]
    [InlineData(1536, 1152)]
    [InlineData(4096, 3072)]
    [InlineData(512, 384)]
    public Task Proxy_replacement_preserves_display_size_pan_and_mouse_anchor(int width, int height) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture       = new Fixture();
            var       position      = new Point(fixture.Center.X * 0.7d, fixture.Center.Y * 0.7d);
            var       expectedWidth = fixture.DisplayWidth * 1.15d;
            fixture.Wheel(position, 1);
            fixture.BeginPan();
            fixture.Move(fixture.Center - new Vector(50, 40));
            fixture.Release();
            var before = fixture.Transform;
            var anchor = fixture.CanvasPoint(position);
            var zoom   = fixture.State.CustomZoom;

            fixture.SetFrame(new PixelSize(width, height));

            Assert.Equal(zoom, fixture.State.CustomZoom);
            Assert.Equal(before.M11, fixture.Transform.M11, 12);
            Assert.Equal(before.M22, fixture.Transform.M22, 12);
            Assert.Equal(before.M31, fixture.Transform.M31, 12);
            Assert.Equal(before.M32, fixture.Transform.M32, 12);
            Assert.Equal(expectedWidth, fixture.DisplayWidth, 9);
            Assert.Equal(anchor.X, fixture.CanvasPoint(position).X, 9);
            Assert.Equal(anchor.Y, fixture.CanvasPoint(position).Y, 9);
            Assert.Equal(Stretch.Fill, fixture.Surface.Stretch);
        });

    [Fact]
    public Task Full_canvas_and_proxy_replacement_do_not_resize_the_viewport_during_layout() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture      = new Fixture();
            var       viewportSize = fixture.Viewport.Bounds.Size;
            Assert.InRange(viewportSize.Width, 1d, fixture.Host.PreviewCanvasPixelSize.Width - 1d);
            fixture.Wheel(fixture.Center, 1);
            var transform = fixture.Transform;

            fixture.SetFrame(new PixelSize(4096, 3072));
            fixture.Window.UpdateLayout();

            Assert.Equal(viewportSize, fixture.Viewport.Bounds.Size);
            Assert.Equal(PreviewZoomMode.Custom, fixture.State.Mode);
            Assert.Equal(transform, fixture.Transform);
        });

    [Fact]
    public Task First_wheel_uses_full_canvas_geometry_for_both_display_and_quality() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture = new Fixture();
            var fitScale = Math.Min(fixture.Viewport.Bounds.Width / 4096d, fixture.Viewport.Bounds.Height / 3072d);
            var expectedWidth = fixture.DisplayWidth * 1.15d;
            Assert.True(fixture.Wheel(fixture.Center, 1).Handled);

            Assert.Equal(fitScale * fixture.Window.RenderScaling * 1.15d, fixture.State.CustomZoom, 12);
            Assert.Equal(expectedWidth, fixture.DisplayWidth, 9);
            var settings = new PreviewQualitySettings();
            var requirement = new PreviewResolutionEvaluator(settings).Evaluate(
                fixture.State, fixture.Viewport.Bounds.Size, fixture.Host.PreviewCanvasPixelSize,
                new RasterImageSize(4096, 3072), fixture.Window.RenderScaling);
            Assert.Equal(PreviewProxyLevel.LongEdge1536,
                new PreviewLevelSelector(settings).Select(requirement, 4096, PreviewProxyLevel.LongEdge1024));
        });

    [Fact]
    public Task Pending_canvas_geometry_does_not_replace_the_displayed_frames_coordinates() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture       = new Fixture();
            var       expectedWidth = fixture.DisplayWidth * 1.15d;
            fixture.SetPendingCanvasSize(new PixelSize(8192, 6144));

            fixture.Wheel(fixture.Center, 1);

            Assert.Equal(new PixelSize(4096, 3072), fixture.Host.PreviewCanvasPixelSize);
            Assert.Equal(expectedWidth, fixture.DisplayWidth, 9);
        });

    [Fact]
    public Task Bitmap_notifications_expose_matching_canvas_geometry_and_clear_it_with_the_frame() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture   = new Fixture();
            var       snapshots = new List<PixelSize>();
            fixture.Host.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(GalleryPhotoSessionViewModel.PreviewBitmap))
                {
                    snapshots.Add(fixture.Host.PreviewCanvasPixelSize);
                }
            };

            fixture.SetPendingCanvasSize(new PixelSize(8192, 6144));
            fixture.SetFrame(new PixelSize(2048, 1536), updateCanvas: false);
            fixture.ClearFrame();

            Assert.Equal(new[] { new PixelSize(8192, 6144), default }, snapshots);
            Assert.False(fixture.Host.HasPreviewBitmap);
        });

    [Theory]
    [InlineData(-0.1d, 0.5d)]
    [InlineData(1d, 0.5d)]
    [InlineData(1.1d, 0.5d)]
    [InlineData(0.5d, -0.1d)]
    [InlineData(0.5d, 1d)]
    [InlineData(0.5d, 1.1d)]
    [InlineData(double.NaN, 0.5d)]
    [InlineData(0.5d, double.PositiveInfinity)]
    public Task Outside_wheel_is_ignored_even_when_preview_has_pointer_capture(double x, double y) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture = new Fixture();
            fixture.Wheel(fixture.Center, 1);
            fixture.BeginPan();
            Assert.Same(fixture.Viewport, fixture.Pointer.Captured);
            var before = fixture.Transform;
            var zoom   = fixture.State.CustomZoom;

            var wheel = fixture.Wheel(new Point(x * fixture.Viewport.Bounds.Width, y * fixture.Viewport.Bounds.Height),
                1);

            Assert.False(wheel.Handled);
            Assert.Equal(zoom, fixture.State.CustomZoom);
            Assert.Equal(before, fixture.Transform);
        });

    [Fact]
    public Task Fractional_wheel_deltas_accumulate_like_one_complete_notch() => AvaloniaTestRuntime.RunAsync(() =>
    {
        using var fractional = new Fixture();
        using var complete   = new Fixture();
        for (var index = 0; index < 10; index++)
        {
            fractional.Wheel(fractional.Center, 0.1d);
        }

        complete.Wheel(complete.Center, 1d);

        Assert.Equal(complete.State.CustomZoom, fractional.State.CustomZoom, 12);
        Assert.Equal(complete.Transform.M11, fractional.Transform.M11, 12);
        Assert.Equal(complete.Transform.M31, fractional.Transform.M31, 9);
        Assert.Equal(complete.Transform.M32, fractional.Transform.M32, 9);
    });

    [Theory]
    [InlineData(0d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public Task Non_finite_and_zero_wheel_deltas_are_ignored(double delta) => AvaloniaTestRuntime.RunAsync(() =>
    {
        using var fixture = new Fixture();
        var       before  = fixture.Transform;

        Assert.False(fixture.Wheel(fixture.Center, delta).Handled);

        Assert.Equal(PreviewZoomMode.Fit, fixture.State.Mode);
        Assert.Equal(before, fixture.Transform);
    });

    [Theory]
    [InlineData(double.MaxValue, PreviewViewportState.MaximumCustomZoom)]
    [InlineData(double.MinValue, PreviewViewportState.MinimumCustomZoom)]
    public Task Large_finite_wheel_deltas_respect_zoom_limits(double delta, double expected) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture = new Fixture();

            fixture.Wheel(fixture.Center, delta);

            Assert.Equal(expected, fixture.State.CustomZoom);
            Assert.True(double.IsFinite(fixture.Transform.M11));
            Assert.True(double.IsFinite(fixture.Transform.M31));
            Assert.True(double.IsFinite(fixture.Transform.M32));
        });

    [Fact]
    public Task Viewport_resize_releases_pan_capture() => AvaloniaTestRuntime.RunAsync(() =>
    {
        using var fixture = new Fixture();
        fixture.Wheel(fixture.Center, 1);
        fixture.BeginPan();

        fixture.Viewport.Arrange(new Rect(0, 0, fixture.Viewport.Bounds.Width + 1, fixture.Viewport.Bounds.Height));

        Assert.Null(fixture.Pointer.Captured);
        Assert.Equal(PreviewZoomMode.Fit, fixture.State.Mode);
    });

    [Fact]
    public Task Hiding_gallery_releases_pan_capture_and_showing_it_preserves_zoom_and_pan() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            fixture.Wheel(fixture.Center, 1);
            fixture.BeginPan();
            fixture.Move(fixture.Center - new Vector(50, 40));
            var zoom   = fixture.State.CustomZoom;
            var before = fixture.Transform;

            fixture.Gallery.IsVisible = false;
            fixture.Window.UpdateLayout();

            Assert.Null(fixture.Pointer.Captured);
            fixture.Gallery.IsVisible = true;
            fixture.Window.UpdateLayout();
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
            }, DispatcherPriority.Background);

            Assert.Equal(PreviewZoomMode.Custom, fixture.State.Mode);
            Assert.Equal(zoom, fixture.State.CustomZoom);
            Assert.Equal(before, fixture.Transform);
        });

    [Fact]
    public Task Detaching_gallery_releases_capture_and_reattaching_resumes_preview_updates() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture = new Fixture();
            fixture.Wheel(fixture.Center, 1);
            fixture.BeginPan();
            var displayedCanvasWidth = fixture.Surface.Width;

            fixture.Window.Content = null;

            Assert.Null(fixture.Pointer.Captured);
            fixture.SetPendingCanvasSize(new PixelSize(8192, 6144));
            fixture.SetFrame(new PixelSize(2048, 1536), updateCanvas: false);
            Assert.Equal(displayedCanvasWidth, fixture.Surface.Width);

            fixture.Window.Content = fixture.Gallery;
            fixture.Window.UpdateLayout();

            Assert.Equal(8192d, fixture.Surface.Width);
            Assert.True(fixture.Wheel(fixture.Center, 1).Handled);
            Assert.Equal(PreviewZoomMode.Custom, fixture.State.Mode);
            fixture.BeginPan();
            fixture.ClearFrame();
            Assert.Null(fixture.Pointer.Captured);
        });

    [Fact]
    public Task Missing_button_release_is_recovered_on_the_next_pointer_move() => AvaloniaTestRuntime.RunAsync(() =>
    {
        using var fixture = new Fixture();
        fixture.Wheel(fixture.Center, 1);
        fixture.BeginPan();
        var before = fixture.Transform;

        fixture.Move(fixture.Center + new Vector(50, 50), leftButton: false);

        Assert.Null(fixture.Pointer.Captured);
        Assert.Equal(before, fixture.Transform);
    });

    [Fact]
    public Task Lost_capture_does_not_release_the_new_capture_owner() => AvaloniaTestRuntime.RunAsync(() =>
    {
        using var fixture = new Fixture();
        fixture.Wheel(fixture.Center, 1);
        fixture.BeginPan();
        var before = fixture.Transform;
        var other  = new Border();

        fixture.Pointer.Capture(other);
        fixture.Move(fixture.Center + new Vector(50, 50));

        Assert.Same(other, fixture.Pointer.Captured);
        Assert.Equal(before, fixture.Transform);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Clearing_the_frame_or_changing_context_releases_pan_capture(bool clearFrame) =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture = new Fixture();
            fixture.Wheel(fixture.Center, 1);
            fixture.BeginPan();

            if (clearFrame)
            {
                fixture.ClearFrame();
            }
            else
            {
                fixture.Gallery.DataContext = null;
            }

            Assert.Null(fixture.Pointer.Captured);
        });

    [Fact]
    public Task Starting_a_wheel_zoom_ends_the_previous_pan_gesture() => AvaloniaTestRuntime.RunAsync(() =>
    {
        using var fixture = new Fixture();
        fixture.Wheel(fixture.Center, 1);
        fixture.BeginPan();

        fixture.Wheel(fixture.Center, 0.1d);
        var afterZoom = fixture.Transform;
        fixture.Move(fixture.Center + new Vector(50, 50));

        Assert.Null(fixture.Pointer.Captured);
        Assert.Equal(afterZoom, fixture.Transform);
    });

    private sealed class Fixture : IDisposable
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        private readonly ServiceProvider _services = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
            .BuildServiceProvider();

        public Fixture()
        {
            var workspace = _services.GetRequiredService<GalleryWorkspaceViewModel>();
            Host    = workspace.Session;
            Gallery = new GalleryView { DataContext = workspace };
            Window  = new Window { Content          = Gallery, Width = 1440, Height = 940 };
            Window.Measure(new Size(1440, 940));
            Window.Arrange(new Rect(0, 0, 1440, 940));
            Viewport = Gallery.FindControl<Grid>("PreviewViewport")!;
            Surface  = Gallery.FindControl<Image>("PreviewSurface")!;
            State = (PreviewViewportState)typeof(GalleryView).GetField("_previewViewportState", PrivateInstance)!
                .GetValue(Gallery)!;
            SetFrame(new PixelSize(1024, 768));
            Window.UpdateLayout();
        }

        public GalleryPhotoSessionViewModel Host
        {
            get;
        }

        public GalleryView Gallery
        {
            get;
        }

        public Window Window
        {
            get;
        }

        public Grid Viewport
        {
            get;
        }

        public Image Surface
        {
            get;
        }

        public PreviewViewportState State
        {
            get;
        }

        public Pointer Pointer
        {
            get;
        } = new(Pointer.GetNextFreeId(), PointerType.Mouse, true);

        public Matrix Transform    => ((MatrixTransform)Surface.RenderTransform!).Matrix;
        public double DisplayWidth => Surface.Width * Transform.M11;
        public Point  Center       => new(Viewport.Bounds.Width / 2d, Viewport.Bounds.Height / 2d);

        // Supply renderer output directly so input/placement regressions do not
        // depend on image decoding, native rendering speed or asynchronous timing.
        public void SetPendingCanvasSize(PixelSize size) =>
            typeof(GalleryPhotoSessionViewModel).GetField("_fullCanvasPixelSize", PrivateInstance)!
                .SetValue(Host, size);

        public void SetFrame(PixelSize size, bool updateCanvas = true)
        {
            if (updateCanvas)
            {
                SetPendingCanvasSize(new PixelSize(4096, 3072));
            }

            SetFrameCore(new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul));
        }

        public void ClearFrame() => SetFrameCore(null);

        private void SetFrameCore(WriteableBitmap? bitmap) =>
            typeof(GalleryPhotoSessionViewModel).GetMethod("SetPreviewBitmap", PrivateInstance)!.Invoke(Host, [bitmap]);

        public Point CanvasPoint(Point position) => new(
            (position.X - Transform.M31) / Transform.M11,
            (position.Y - Transform.M32) / Transform.M22);

        public PointerWheelEventArgs Wheel(Point position, double delta)
        {
            var args = new PointerWheelEventArgs(Viewport, Pointer, Window, ToWindowPoint(position), 0,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other),
                KeyModifiers.None, new Vector(0, delta));
            Viewport.RaiseEvent(args);
            return args;
        }

        public void BeginPan()
        {
            Viewport.RaiseEvent(new PointerPressedEventArgs(Viewport, Pointer, Window, ToWindowPoint(Center), 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None, 1));
            Assert.Same(Viewport, Pointer.Captured);
        }

        public void Move(Point position, bool leftButton = true) =>
            Viewport.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, Viewport, Pointer, Window,
                ToWindowPoint(position), 0,
                new PointerPointProperties(leftButton ? RawInputModifiers.LeftMouseButton : RawInputModifiers.None,
                    PointerUpdateKind.Other), KeyModifiers.None));

        public void Release() => Viewport.RaiseEvent(new PointerReleasedEventArgs(Viewport, Pointer, Window,
            ToWindowPoint(Center), 0,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
            KeyModifiers.None, MouseButton.Left));

        private Point ToWindowPoint(Point position) => Viewport.TranslatePoint(position, Window)
                                                       ?? throw new InvalidOperationException(
                                                           "The preview is not attached to its window.");

        public void Dispose()
        {
            Pointer.Capture(null);
            Gallery.DataContext = null;
            Window.Close();
            _services.Dispose();
        }
    }
}
