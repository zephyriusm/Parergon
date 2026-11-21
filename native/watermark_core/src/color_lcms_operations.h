#pragma once

#include <cstddef>
#include <limits>
#include <optional>

#include <lcms2.h>

#include "watermark_core/color_management.h"

namespace watermark::core::detail {

[[nodiscard]] inline std::optional<cmsUInt32Number> to_lcms_format(PixelFormat format) noexcept
{
    switch (format) {
        case PixelFormat::Rgb8:
            return TYPE_RGB_8;
        case PixelFormat::Rgba8:
            return TYPE_RGBA_8;
        case PixelFormat::Rgb16:
            return TYPE_RGB_16;
        case PixelFormat::Rgba16:
            return TYPE_RGBA_16;
        default:
            return std::nullopt;
    }
}

[[nodiscard]] inline std::optional<cmsUInt32Number>
to_lcms_intent(ColorRenderingIntent intent) noexcept
{
    switch (intent) {
        case ColorRenderingIntent::Perceptual:
            return INTENT_PERCEPTUAL;
        case ColorRenderingIntent::RelativeColorimetric:
            return INTENT_RELATIVE_COLORIMETRIC;
        case ColorRenderingIntent::Saturation:
            return INTENT_SATURATION;
        case ColorRenderingIntent::AbsoluteColorimetric:
            return INTENT_ABSOLUTE_COLORIMETRIC;
        default:
            return std::nullopt;
    }
}

[[nodiscard]] inline bool has_valid_pixel_storage(const PixelBuffer &pixels) noexcept
{
    const auto format_info = pixels.format_info();
    if (format_info.bytes_per_pixel == 0 || pixels.width() == 0 || pixels.height() == 0) {
        return false;
    }

    const auto bytes_per_pixel = static_cast<std::size_t>(format_info.bytes_per_pixel);
    if (pixels.width() > std::numeric_limits<std::size_t>::max() / bytes_per_pixel) {
        return false;
    }

    const auto tight_row_stride = pixels.width() * bytes_per_pixel;
    if (pixels.row_stride() < tight_row_stride || pixels.row_stride() == 0) {
        return false;
    }

    if (pixels.height() > std::numeric_limits<std::size_t>::max() / pixels.row_stride()) {
        return false;
    }

    return pixels.size_bytes() >= pixels.height() * pixels.row_stride();
}

} // namespace watermark::core::detail
