#pragma once

#include <cstddef>
#include <cstdint>
#include <list>
#include <mutex>
#include <string>

#include "watermark_core/raster_frame_renderer.h"

namespace watermark::core {

struct LayeredFrameStatistics {
    std::uint64_t base_render_microseconds    = 0;
    std::uint64_t content_render_microseconds = 0;
    std::uint64_t cached_pixel_bytes          = 0;
    std::uint32_t cached_bases                = 0;
    bool          base_reused                 = false;
};

// A bounded experimental cache owned by one immutable decoded preview proxy.
// It never stores source paths, metadata or final mutable content. The source
// must outlive this object; callers keep the proxy alive while rendering.
class LayeredFrameRenderer final {
public:
    explicit LayeredFrameRenderer(const DecodedImage &source,
                                  std::size_t         pixel_budget = 128U * 1024U * 1024U,
                                  std::size_t         entry_limit  = 6) noexcept;

    [[nodiscard]] ImageResult<DecodedImage> render(const NativeCompositionPlan &composition,
                                                   LayeredFrameStatistics  *statistics = nullptr,
                                                   RasterFrameRenderTiming *timing     = nullptr);

private:
    struct Entry {
        std::string  key;
        DecodedImage base;
    };

    const DecodedImage        &_source;
    const std::size_t          _pixel_budget;
    const std::size_t          _entry_limit;
    std::mutex                 _mutex;
    std::list<Entry>           _bases;
    BlurredBackgroundWorkCache _blur_cache;
    std::size_t                _cached_pixel_bytes = 0;
};

} // namespace watermark::core
