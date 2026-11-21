#pragma once

#include "watermark_renderer/preview_frame_api.h"

#ifdef __cplusplus
#define WATERMARK_LOGO_NOEXCEPT noexcept
extern "C" {
#else
#define WATERMARK_LOGO_NOEXCEPT
#endif

/// Format values match NativeLogoFormat: PNG=0, SVG=1, JPEG=2. Output edges
/// are normalized to the source height, with an exclusive bottom edge.
/// Returns 0 on success, 1 for invalid arguments, 2 for a decoding failure.
WATERMARK_RENDERER_EXPORT int32_t measure_logo_content_bounds_utf8(const char *resource_path_utf8,
                                                                   uint32_t    format,
                                                                   double      intrinsic_width,
                                                                   double      intrinsic_height,
                                                                   double     *top,
                                                                   double     *bottom)
    WATERMARK_LOGO_NOEXCEPT;

#ifdef __cplusplus
}
#endif

#undef WATERMARK_LOGO_NOEXCEPT
