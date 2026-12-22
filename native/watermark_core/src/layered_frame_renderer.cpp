#include "watermark_core/layered_frame_renderer.h"

#include <algorithm>
#include <chrono>
#include <cstring>
#include <type_traits>
#include <utility>

namespace watermark::core {
namespace {

// Store each scalar separately (never struct padding) and compare the complete
// key. There are no hash collisions or ambiguous concatenated string fields.
template <typename T>
void append(std::string &key, const T &value)
{
    static_assert(std::is_arithmetic_v<T> || std::is_enum_v<T>);
    key.append(reinterpret_cast<const char *>(&value), sizeof(value));
}

void append(std::string &key, const std::string &value)
{
    append(key, static_cast<std::uint64_t>(value.size()));
    key.append(value);
}

void append(std::string &key, const PixelRect &value)
{
    append(key, value.x);
    append(key, value.y);
    append(key, value.width);
    append(key, value.height);
}

void append(std::string &key, const NativeArgbColor &color)
{
    append(key, color.alpha);
    append(key, color.red);
    append(key, color.green);
    append(key, color.blue);
}

void append(std::string &key, const SrgbRgbaColor &color)
{
    append(key, color.red);
    append(key, color.green);
    append(key, color.blue);
    append(key, color.alpha);
}

template <typename T>
void append(std::string &key, const std::optional<T> &value)
{
    append(key, value.has_value());
    if (value.has_value()) {
        append(key, *value);
    }
}

[[nodiscard]] std::string base_key(const NativeCompositionPlan &plan)
{
    std::string key;
    append(key, plan.layout.canvas_size.width);
    append(key, plan.layout.canvas_size.height);
    append(key, plan.layout.image_bounds);
    append(key, plan.background.mode);
    append(key, plan.background.blur_intensity);
    append(key, plan.background.solid_color);
    const auto canonicalize_zero = [](double value) noexcept {
        return value == 0.0 ? 0.0 : value;
    };
    const double corner_radius =
        plan.photo.has_value() ? canonicalize_zero(plan.photo->corner_radius_px) : 0.0;
    const NativeNormalizedCropRect effective_crop =
        (plan.photo.has_value() && plan.photo->source_crop.has_value())
            ? normalize_crop_rect(*plan.photo->source_crop)
            : NativeNormalizedCropRect{};
    const bool has_shadow = plan.photo.has_value() && plan.photo->shadow.has_value()
                            && plan.photo->shadow->blur_radius_px > 1e-6
                            && plan.photo->shadow->opacity > 0.0;
    append(key, corner_radius);
    append(key, effective_crop.x);
    append(key, effective_crop.y);
    append(key, effective_crop.width);
    append(key, effective_crop.height);
    append(key, has_shadow);
    if (has_shadow) {
        append(key, canonicalize_zero(plan.photo->shadow->blur_radius_px));
        append(key, canonicalize_zero(plan.photo->shadow->opacity));
    }
    for (const auto *side :
         {&plan.layout.top, &plan.layout.right, &plan.layout.bottom, &plan.layout.left}) {
        append(key, side->type);
        append(key, side->bounds);
        append(key, side->color);
        append(key, side->info_bar_id);
        if (side->type == FrameSideType::InfoBar && side->info_bar_id.has_value()) {
            const auto bar = std::find_if(
                plan.info_bars.begin(), plan.info_bars.end(), [side](const auto &candidate) {
                    return candidate.id == *side->info_bar_id;
                });
            append(key, bar != plan.info_bars.end());
            if (bar != plan.info_bars.end()) {
                append(key, bar->background_color);
            }
        }
    }
    append(key, plan.viewport.has_value());
    if (plan.viewport.has_value()) {
        append(key, plan.viewport->virtual_canvas_width_px);
        append(key, plan.viewport->virtual_canvas_height_px);
        append(key, plan.viewport->photo_bounds_px.x);
        append(key, plan.viewport->photo_bounds_px.y);
        append(key, plan.viewport->photo_bounds_px.width);
        append(key, plan.viewport->photo_bounds_px.height);
        append(key, plan.viewport->origin_x_px);
        append(key, plan.viewport->origin_y_px);
        append(key, plan.viewport->output_size.width);
        append(key, plan.viewport->output_size.height);
    }
    return key;
}

[[nodiscard]] DecodedImage clone_base(const DecodedImage &base)
{
    const auto &pixels = base.pixels();
    PixelBuffer copy(pixels.width(), pixels.height(), pixels.format());
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        std::memcpy(copy.row(y).data(), pixels.row(y).data(), pixels.tight_row_stride());
    }
    return DecodedImage(std::move(copy), base.source_format(), base.color_profile());
}

using Clock = std::chrono::steady_clock;

[[nodiscard]] std::uint64_t elapsed(Clock::time_point start) noexcept
{
    return static_cast<std::uint64_t>(
        std::chrono::duration_cast<std::chrono::microseconds>(Clock::now() - start).count());
}

} // namespace

LayeredFrameRenderer::LayeredFrameRenderer(const DecodedImage &source,
                                           std::size_t         pixel_budget,
                                           std::size_t         entry_limit) noexcept
    : _source(source), _pixel_budget(pixel_budget), _entry_limit(entry_limit)
{}

ImageResult<DecodedImage> LayeredFrameRenderer::render(const NativeCompositionPlan &composition,
                                                       LayeredFrameStatistics      *statistics,
                                                       RasterFrameRenderTiming     *timing)
{
    if (timing != nullptr) {
        *timing = {};
    }
    std::lock_guard           lock(_mutex);
    LayeredFrameStatistics    measured;
    const RasterFrameRenderer renderer;
    const auto                key   = base_key(composition);
    auto                      found = std::find_if(
        _bases.begin(), _bases.end(), [&key](const auto &entry) { return entry.key == key; });
    if (found != _bases.end()) {
        measured.base_reused = true;
        _bases.splice(_bases.begin(), _bases, found);
    } else {
        const auto start                  = Clock::now();
        auto       base                   = renderer.render_base(_source, composition, timing, &_blur_cache);
        measured.base_render_microseconds = elapsed(start);
        if (!base.succeeded()) {
            return base;
        }
        const auto bytes = base.value().pixels().size_bytes();
        if (_entry_limit == 0 || bytes > _pixel_budget) {
            const auto content_start = Clock::now();
            auto       rendered      = renderer.render_content(
                std::move(base.value()), _source, composition, nullptr, timing);
            measured.content_render_microseconds = elapsed(content_start);
            measured.cached_pixel_bytes          = _cached_pixel_bytes;
            measured.cached_bases                = static_cast<std::uint32_t>(_bases.size());
            if (statistics != nullptr) {
                *statistics = measured;
            }
            return rendered;
        }
        while (!_bases.empty()
               && (_bases.size() >= _entry_limit || bytes > _pixel_budget - _cached_pixel_bytes)) {
            _cached_pixel_bytes -= _bases.back().base.pixels().size_bytes();
            _bases.pop_back();
        }
        _bases.push_front(Entry{key, std::move(base.value())});
        _cached_pixel_bytes += bytes;
    }
    const auto content_start = Clock::now();
    auto       base          = clone_base(_bases.front().base);
    if (timing != nullptr) {
        timing->base_clone_microseconds = elapsed(content_start);
    }
    auto rendered = renderer.render_content(std::move(base), _source, composition, nullptr, timing);
    measured.content_render_microseconds = elapsed(content_start);
    measured.cached_pixel_bytes          = _cached_pixel_bytes;
    measured.cached_bases                = static_cast<std::uint32_t>(_bases.size());
    if (statistics != nullptr) {
        *statistics = measured;
    }
    return rendered;
}

} // namespace watermark::core
