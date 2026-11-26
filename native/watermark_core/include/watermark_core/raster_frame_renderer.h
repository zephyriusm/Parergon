#pragma once

#include <cstdint>
#include <list>

#include "watermark_core/color_compositor.h"
#include "watermark_core/decoded_image.h"
#include "watermark_core/image_error.h"
#include "watermark_core/info_bar_text_renderer.h"
#include "watermark_core/native_render_request.h"

namespace watermark::core {

enum class SourcePlacementMode {
    Copy,
    Composite,
    Convert,
    Other,
};

struct RasterFrameRenderDiagnostics {
    SourcePlacementMode source_placement_mode  = SourcePlacementMode::Other;
    PixelFormat         source_format          = PixelFormat::Rgb8;
    PixelFormat         destination_format     = PixelFormat::Rgb8;
    std::uint64_t       source_pixels          = 0;
    std::uint64_t       source_bytes_processed = 0;
};

/// <summary>
/// Optional component timings from one raster-frame render. They are
/// diagnostic-only and don't change the rendering sequence. Components that
/// are not independently measurable in the current renderer remain zero;
/// residual native work is attributed to other_microseconds.
/// </summary>
struct RasterFrameRenderTiming {
    std::uint64_t canvas_allocate_microseconds  = 0;
    std::uint64_t canvas_clear_microseconds     = 0;
    std::uint64_t background_cover_microseconds = 0;
    std::uint64_t background_blur_microseconds  = 0;
    // Children of background_blur_microseconds, not additional totals.
    std::uint64_t background_downsample_microseconds          = 0;
    std::uint64_t background_gaussian_horizontal_microseconds = 0;
    std::uint64_t background_gaussian_vertical_microseconds   = 0;
    std::uint64_t background_upsample_microseconds            = 0;
    // Child of source_place_microseconds (resizing and corner preparation).
    std::uint64_t photo_prepare_microseconds = 0;
    // Children of source_place_microseconds; collected only for photo placement.
    ColorCompositeTiming photo_composite;
    std::uint64_t        source_place_microseconds     = 0;
    std::uint64_t        border_render_microseconds    = 0;
    std::uint64_t        shadow_microseconds           = 0;
    std::uint64_t        infobar_layout_microseconds   = 0;
    std::uint64_t        text_measure_microseconds     = 0;
    std::uint64_t        text_rasterize_microseconds   = 0;
    std::uint64_t        text_composite_microseconds   = 0;
    std::uint64_t        logo_decode_microseconds      = 0;
    std::uint64_t        logo_resize_microseconds      = 0;
    std::uint64_t        logo_composite_microseconds   = 0;
    std::uint64_t        connector_render_microseconds = 0;
    std::uint64_t        color_transform_microseconds  = 0;
    // Parent of automatic-foreground resolution and individual content items.
    std::uint64_t                content_render_microseconds  = 0;
    std::uint64_t                auto_foreground_microseconds = 0;
    std::uint64_t                base_clone_microseconds      = 0;
    std::uint64_t                other_microseconds           = 0;
    RasterFrameRenderDiagnostics diagnostics;
};

/// <summary>
/// Renders resolved frame geometry into a newly owned raster. It consumes only
/// decoded pixels plus the already-resolved native composition plan: no file
/// I/O, template parsing, font discovery, asset discovery, or encoding is
/// performed here.
///
/// RGB input is placed on an opaque white canvas. RGBA input is placed on a
/// transparent canvas so its straight alpha remains meaningful for PNG output.
/// Generated frame colors are authored in sRGB and are converted into the
/// source image's resolved RGB ICC profile by ColorManagedCompositor.
/// </summary>
/// <summary>
/// Bounded 512px-tier blurred background cache reused across viewport ROI renders.
/// </summary>
class BlurredBackgroundWorkCache final {
public:
    explicit BlurredBackgroundWorkCache(std::size_t entry_limit = 2) noexcept
        : _entry_limit(entry_limit)
    {}

    [[nodiscard]] const DecodedImage *find(std::uint64_t virtual_width_bits,
                                           std::uint64_t virtual_height_bits,
                                           std::uint64_t blur_intensity_bits,
                                           PixelFormat   format) noexcept;

    void insert(std::uint64_t       virtual_width_bits,
                std::uint64_t       virtual_height_bits,
                std::uint64_t       blur_intensity_bits,
                PixelFormat         format,
                const DecodedImage &blurred_work) noexcept;

private:
    struct Entry {
        std::uint64_t virtual_width_bits  = 0;
        std::uint64_t virtual_height_bits = 0;
        std::uint64_t blur_intensity_bits = 0;
        PixelFormat   format              = PixelFormat::Rgb8;
        DecodedImage  blurred_work;
    };

    std::size_t      _entry_limit;
    std::list<Entry> _entries;
};

class RasterFrameRenderer final {
public:
    /// <summary>
    /// Produces a new raster with the source image at layout.image_bounds,
    /// structural border sides, structural information-bar backgrounds, and
    /// resolved Text Items. Overlay information bars remain background-free,
    /// but their Text Items are rendered over the source image.
    /// The result preserves the source pixel format and ICC profile, but omits
    /// opaque metadata because metadata preservation is outside raster rendering.
    /// </summary>
    [[nodiscard]] ImageResult<DecodedImage>
    render(const DecodedImage           &source,
           const NativeCompositionPlan  &composition,
           InfoBarTextRenderDiagnostics *text_diagnostics = nullptr,
           RasterFrameRenderTiming      *timing           = nullptr) const;

    // Experimental preview split. The base contains the background, photo,
    // structural frame and shadow in the source color space and bit depth.
    [[nodiscard]] ImageResult<DecodedImage>
    render_base(const DecodedImage          &source,
                const NativeCompositionPlan &composition,
                RasterFrameRenderTiming     *timing     = nullptr,
                BlurredBackgroundWorkCache  *blur_cache = nullptr) const;

    // Consumes an independently owned copy of a base from the same source and
    // base-affecting plan. Content still uses the normal color-managed renderer.
    [[nodiscard]] ImageResult<DecodedImage>
    render_content(DecodedImage                  base,
                   const DecodedImage           &source,
                   const NativeCompositionPlan  &composition,
                   InfoBarTextRenderDiagnostics *text_diagnostics = nullptr,
                   RasterFrameRenderTiming      *timing           = nullptr) const;
};

/// <summary>
/// Explicitly prepares a rendered image for JpegEncoder without changing that
/// encoder's strict RGB8 contract. RGBA pixels are composited over white in
/// the image's resolved ICC profile and 16-bit samples are converted through
/// the same color-managed compositor. The returned RGB8 raster carries the
/// original ICC profile and intentionally has no opaque metadata.
/// </summary>
[[nodiscard]] ImageResult<DecodedImage> prepare_for_jpeg(const DecodedImage &image);

} // namespace watermark::core
