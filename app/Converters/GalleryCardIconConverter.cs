using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Parergon.App.ViewModels.Gallery;

namespace Parergon.App.Converters;

/// <summary>将 Gallery 卡片的语义图标类别映射为 Icons.axaml 中的矢量几何资源。</summary>
public sealed class GalleryCardIconConverter : IValueConverter
{
    public static string ResourceKey(GalleryCardIconKind kind) => kind switch
    {
        GalleryCardIconKind.CustomText => "Geometry.Text",
        GalleryCardIconKind.Gear => "Geometry.Camera",
        GalleryCardIconKind.Exposure => "Geometry.Inspector",
        GalleryCardIconKind.Time => "Geometry.Clock",
        GalleryCardIconKind.Location => "Geometry.MapPin",
        GalleryCardIconKind.Author => "Geometry.User",
        GalleryCardIconKind.General => "Geometry.Info",
        GalleryCardIconKind.Logo => "Geometry.Award",
        GalleryCardIconKind.Mixed => "Geometry.Layers",
        GalleryCardIconKind.Anchor => "Geometry.Grid",
        _ => "Geometry.Layers",
    };

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not GalleryCardIconKind kind)
        {
            return null;
        }

        var key = ResourceKey(kind);
        return Application.Current is { } app
               && app.TryFindResource(key, out var resource)
               && resource is Geometry geometry
            ? geometry
            : null;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
