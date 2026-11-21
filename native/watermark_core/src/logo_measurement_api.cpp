#include "watermark_renderer/logo_measurement_api.h"

#include <cmath>
#include <exception>

#include "watermark_core/info_bar_logo_renderer.h"

extern "C" int32_t measure_logo_content_bounds_utf8(const char *resource_path_utf8,
                                                    uint32_t    format,
                                                    double      intrinsic_width,
                                                    double      intrinsic_height,
                                                    double     *top,
                                                    double     *bottom) noexcept
{
    if (top != nullptr) {
        *top = 0.0;
    }
    if (bottom != nullptr) {
        *bottom = 1.0;
    }
    if (resource_path_utf8 == nullptr || resource_path_utf8[0] == '\0'
        || format > static_cast<uint32_t>(watermark::core::NativeLogoFormat::Jpeg)
        || !std::isfinite(intrinsic_width) || intrinsic_width <= 0.0
        || !std::isfinite(intrinsic_height) || intrinsic_height <= 0.0 || top == nullptr
        || bottom == nullptr) {
        return 1;
    }

    try {
        watermark::core::NativeResolvedLogo logo{
            .resource_path  = resource_path_utf8,
            .format         = static_cast<watermark::core::NativeLogoFormat>(format),
            .intrinsic_size = {intrinsic_width, intrinsic_height},
        };
        const auto result =
            watermark::core::InfoBarLogoRenderer::measure_vertical_content_bounds(logo);
        if (!result.succeeded()) {
            return 2;
        }
        *top    = result.value().top;
        *bottom = result.value().bottom;
        return 0;
    } catch (const std::exception &) {
        return 2;
    } catch (...) {
        return 2;
    }
}
