#pragma once

#include "watermark_renderer/preview_frame_api.h"

#ifdef __cplusplus
#define WATERMARK_THUMBNAIL_NOEXCEPT noexcept
extern "C" {
#else
#define WATERMARK_THUMBNAIL_NOEXCEPT
#endif

/// <summary>
/// A self-contained source-image thumbnail request. It deliberately contains
/// no template, preview revision, zoom, or render-composition state.
/// </summary>
typedef struct NativeThumbnailRequest {
    uint32_t       source_image_format;
    uint32_t       orientation;
    uint32_t       color_configuration;
    uint32_t       target_long_edge;
    const uint8_t *source_path_utf8;
    uint64_t       source_path_size;
} NativeThumbnailRequest;

/// <summary>
/// Produces an orientation-normalized, aspect-preserving source thumbnail as
/// BGRA8 premultiplied sRGB. JPEG uses a valid sufficiently large embedded
/// EXIF thumbnail first and otherwise libjpeg-turbo scaled decoding; PNG uses
/// controlled decoding. The returned frame is released by release_preview_frame.
/// </summary>
WATERMARK_RENDERER_EXPORT int32_t create_thumbnail_frame_from_file(
    const NativeThumbnailRequest *request, NativePreviewFrame *output) WATERMARK_THUMBNAIL_NOEXCEPT;

#ifdef __cplusplus
}
#endif

#undef WATERMARK_THUMBNAIL_NOEXCEPT
