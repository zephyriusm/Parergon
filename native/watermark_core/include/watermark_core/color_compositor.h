#pragma once

#include <cstddef>
#include <cstdint>

#include "watermark_core/color_management.h"
#include "watermark_core/decoded_image.h"
#include "watermark_core/image_error.h"

namespace watermark::core {

/// <summary>
/// An encoded sRGB straight-alpha color used for generated decoration pixels,
/// such as frame edges. The compositor converts it into the destination image
/// profile before blending.
/// </summary>
struct SrgbRgbaColor {
    std::uint8_t red = 0;
    std::uint8_t green = 0;
    std::uint8_t blue = 0;
    std::uint8_t alpha = 255;
};

/// <summary>
/// Composites prepared raster layers in the destination image's resolved RGB
/// ICC profile. RGB samples are converted to linear CIE XYZ before straight
/// source-over alpha blending, then converted back to the destination profile.
/// It deliberately does not decode files, resize layers, rasterize fonts, or
/// choose canvas layout.
/// </summary>
class ColorManagedCompositor final {
public:
    /// <summary>
    /// Composites source at the signed destination offset. Source and
    /// destination may independently use RGB/RGBA 8/16-bit storage and padded
    /// row strides. The destination profile remains its output profile. A
    /// fully clipped layer succeeds without modifying destination.
    /// </summary>
    [[nodiscard]] static ImageResult<void> composite(
        DecodedImage& destination,
        const DecodedImage& source,
        std::int64_t destination_x,
        std::int64_t destination_y,
        ColorRenderingIntent intent = ColorRenderingIntent::RelativeColorimetric);

    /// <summary>
    /// Fills a signed destination rectangle with an encoded sRGB straight-alpha
    /// color using the same color-managed linear-light source-over operation as
    /// composite(). This is the primitive used for frame edges and other solid
    /// decorations.
    /// </summary>
    [[nodiscard]] static ImageResult<void> fill_srgb_rectangle(
        DecodedImage& destination,
        std::int64_t destination_x,
        std::int64_t destination_y,
        std::size_t width,
        std::size_t height,
        SrgbRgbaColor color,
        ColorRenderingIntent intent = ColorRenderingIntent::RelativeColorimetric);

};

}  // namespace watermark::core
