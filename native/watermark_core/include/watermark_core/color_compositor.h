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
    std::uint8_t red   = 0;
    std::uint8_t green = 0;
    std::uint8_t blue  = 0;
    std::uint8_t alpha = 255;
};

// Optional diagnostics for one composite() call. Stage durations accumulate
// each worker's elapsed time; they may exceed the enclosing caller's wall time.
// Row counts refer only to the clipped source region. Timings never change ICC
// interpretation. Worker counts are internal C++ metadata, not part of the C ABI.
struct ColorCompositeTiming {
    std::uint64_t profile_resolve_microseconds    = 0;
    std::uint64_t transform_create_microseconds   = 0;
    std::uint64_t alpha_scan_microseconds         = 0;
    std::uint64_t source_to_xyz_microseconds      = 0;
    std::uint64_t destination_to_xyz_microseconds = 0;
    std::uint64_t blend_microseconds              = 0;
    std::uint64_t from_xyz_microseconds           = 0;
    std::uint64_t copy_microseconds               = 0;
    std::uint64_t opaque_rows                     = 0;
    std::uint64_t transparent_rows                = 0;
    std::uint64_t mixed_rows                      = 0;
    std::uint32_t worker_count                    = 0;
    std::uint32_t source_curve_workers            = 0;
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
    [[nodiscard]] static ImageResult<void>
    composite(DecodedImage         &destination,
              const DecodedImage   &source,
              std::int64_t          destination_x,
              std::int64_t          destination_y,
              ColorRenderingIntent  intent = ColorRenderingIntent::RelativeColorimetric,
              ColorCompositeTiming *timing = nullptr);

    /// <summary>
    /// Fills a signed destination rectangle with an encoded sRGB straight-alpha
    /// color using the same color-managed linear-light source-over operation as
    /// composite(). This is the primitive used for frame edges and other solid
    /// decorations.
    /// </summary>
    [[nodiscard]] static ImageResult<void>
    fill_srgb_rectangle(DecodedImage        &destination,
                        std::int64_t         destination_x,
                        std::int64_t         destination_y,
                        std::size_t          width,
                        std::size_t          height,
                        SrgbRgbaColor        color,
                        ColorRenderingIntent intent = ColorRenderingIntent::RelativeColorimetric);
};

} // namespace watermark::core
