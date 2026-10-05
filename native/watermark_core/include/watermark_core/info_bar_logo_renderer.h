#pragma once

#include <cstdint>

#include "watermark_core/decoded_image.h"
#include "watermark_core/image_error.h"
#include "watermark_core/native_render_request.h"

namespace watermark::core {

/// <summary>
/// Optional per-item timing for logo work. SVG parsing/rasterization is
/// accounted as decode work because it creates the source logo raster.
/// </summary>
struct InfoBarLogoRenderTiming {
    std::uint64_t decode_microseconds = 0;
    std::uint64_t resize_microseconds = 0;
    std::uint64_t composite_microseconds = 0;
};

/// <summary>
/// Decodes a LogoRegistry-resolved PNG, JPEG, or SVG resource, rasterizes it
/// to its final Managed bounds, clips it, and composites it color-managed onto
/// the destination. It never resolves template assets, Grid fields, or Logo
/// intrinsic metadata.
/// </summary>
class InfoBarLogoRenderer final {
public:
    /// <summary>
    /// Drops all process-wide decoded/scaled Logo entries. Callers that
    /// replace resolved Logo resources explicitly must invalidate this cache.
    /// </summary>
    static void invalidate_cache() noexcept;

    /// <summary>Shares the untinted raster cache with rendering. Colored or
    /// unextractable opaque assets do not vote in automatic foreground selection.</summary>
    [[nodiscard]] static ImageResult<bool> supports_auto_foreground(const NativeLogoInfoBarItem& logo);

    [[nodiscard]] static ImageResult<void> render(
        DecodedImage& destination,
        const NativeLogoInfoBarItem& logo,
        InfoBarLogoRenderTiming* timing = nullptr);
};

}  // namespace watermark::core
