using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Parergon.App.Views.Gallery;

public partial class GalleryStyleStripView : UserControl
{
    /// <summary>Horizontal distance scrolled per wheel notch, about one style card.</summary>
    internal const double WheelStep = 120d;

    public GalleryStyleStripView()
    {
        InitializeComponent();
        // Tunnel so the vertical wheel turns into horizontal scrolling before the
        // ScrollViewer (which has no vertical range here) sees it.
        GalleryStyleStripScroll.AddHandler(PointerWheelChangedEvent, OnStripWheel, RoutingStrategies.Tunnel);
    }

    private void OnStripWheel(object? sender, PointerWheelEventArgs e)
    {
        // A real horizontal gesture (touchpad, tilt wheel) keeps its native handling.
        if (e.Delta.Y == 0 || Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y))
        {
            return;
        }

        e.Handled = ScrollBy(GalleryStyleStripScroll, -e.Delta.Y * WheelStep);
    }

    internal static bool ScrollBy(ScrollViewer scroll, double dx)
    {
        var max = Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width);
        if (max <= 0)
        {
            return false;
        }

        var x = Math.Clamp(scroll.Offset.X + dx, 0, max);
        scroll.Offset = new Vector(x, scroll.Offset.Y);
        return true;
    }
}
