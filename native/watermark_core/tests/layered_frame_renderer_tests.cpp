#include <array>
#include <cstddef>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <future>
#include <iterator>
#include <optional>
#include <string>
#include <vector>

#include "watermark_core/layered_frame_renderer.h"

namespace {

using namespace watermark::core;

[[nodiscard]] DecodedImage source_image(PixelFormat                        format,
                                        const std::optional<ColorProfile> &profile)
{
    PixelBuffer pixels(96, 64, format, 96 * get_pixel_format_info(format).bytes_per_pixel + 12);
    const auto  info = pixels.format_info();
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        auto row = pixels.row(y);
        for (std::size_t x = 0; x < pixels.width(); ++x) {
            for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                const auto value =
                    static_cast<std::uint16_t>((x * 613 + y * 479 + channel * 7011) % 65536);
                const auto offset = (x * info.bytes_per_pixel)
                                    + channel * (info.bytes_per_pixel / info.channel_count);
                if ((info.bytes_per_pixel / info.channel_count) == 1) {
                    row[offset] = static_cast<std::byte>(value >> 8);
                } else {
                    std::memcpy(row.data() + offset, &value, sizeof(value));
                }
            }
        }
    }
    return DecodedImage(std::move(pixels), ImageFormat::Png, profile);
}

[[nodiscard]] NativeCompositionPlan composition(const std::string &font)
{
    NativeCompositionPlan plan;
    plan.layout.canvas_size  = {116, 90};
    plan.layout.image_bounds = {10, 5, 96, 64};
    plan.layout.top    = {FrameSideType::Border, {0, 0, 116, 5}, SrgbRgbaColor{64, 87, 123, 128}};
    plan.layout.right  = {FrameSideType::Border, {106, 5, 10, 64}, SrgbRgbaColor{22, 12, 200, 255}};
    plan.layout.left   = {FrameSideType::Border, {0, 5, 10, 64}, SrgbRgbaColor{200, 12, 22, 255}};
    plan.layout.bottom = {FrameSideType::InfoBar, {0, 69, 116, 21}, std::nullopt, "bar"};
    plan.photo         = NativePhotoPlan{
        .corner_radius_px = 4.5,
        .shadow           = watermark::core::NativePhotoShadow{.blur_radius_px = 8.0, .opacity = 0.3},
    };
    NativeTextInfoBarItem text{
        .id              = "model",
        .bounds          = {4, 71, 108, 17},
        .clip_bounds     = {0, 69, 116, 21},
        .text            = "NIKON Z50_2",
        .font_path       = font,
        .color        = {255, 0, 0, 0},
        .font_size_px = 9,
    };
    NativeDividerInfoBarItem divider{
        .id          = "divider",
        .bounds      = {108, 72, 1.5, 13},
        .clip_bounds = {0, 69, 116, 21},
        .color       = {128, 255, 0, 0},
    };
    plan.info_bars.push_back(
        NativeInfoBarPlan{"bar", NativeArgbColor{255, 230, 230, 230}, {text, divider}});
    return plan;
}

[[nodiscard]] bool same_pixels(const DecodedImage &left, const DecodedImage &right)
{
    if (left.pixels().width() != right.pixels().width()
        || left.pixels().height() != right.pixels().height()
        || left.pixels().format() != right.pixels().format()
        || left.color_profile().has_value() != right.color_profile().has_value()) {
        return false;
    }
    if (left.color_profile().has_value()
        && left.color_profile()->icc_data != right.color_profile()->icc_data) {
        return false;
    }
    for (std::size_t y = 0; y < left.pixels().height(); ++y) {
        if (std::memcmp(left.pixels().row(y).data(),
                        right.pixels().row(y).data(),
                        left.pixels().tight_row_stride())
            != 0) {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool verify(LayeredFrameRenderer        &layered,
                          const DecodedImage          &source,
                          const NativeCompositionPlan &plan,
                          bool                         expected_reuse,
                          const char                  *label)
{
    const auto              reference = RasterFrameRenderer().render(source, plan);
    LayeredFrameStatistics  statistics;
    RasterFrameRenderTiming timing;
    const auto              candidate = layered.render(plan, &statistics, &timing);
    if (!reference.succeeded() || !candidate.succeeded() || statistics.base_reused != expected_reuse
        || !same_pixels(reference.value(), candidate.value())
        || (expected_reuse
            && (timing.canvas_allocate_microseconds != 0
                || timing.background_cover_microseconds != 0
                || timing.background_blur_microseconds != 0 || timing.source_place_microseconds != 0
                || timing.photo_prepare_microseconds != 0))) {
        std::fprintf(stderr,
                     "Layered render mismatch: %s, full=%d, layered=%d, hit=%d, expected=%d.\n",
                     label,
                     reference.succeeded(),
                     candidate.succeeded(),
                     statistics.base_reused,
                     expected_reuse);
        if (!reference.succeeded())
            std::fprintf(stderr, "Full: %s\n", reference.error().message.c_str());
        if (!candidate.succeeded())
            std::fprintf(stderr, "Layered: %s\n", candidate.error().message.c_str());
        return false;
    }
    return true;
}

[[nodiscard]] bool
exercise(PixelFormat format, const std::optional<ColorProfile> &profile, const std::string &font)
{
    auto                   source = source_image(format, profile);
    std::vector<std::byte> original;
    for (std::size_t y = 0; y < source.pixels().height(); ++y) {
        const auto row = source.pixels().row(y);
        original.insert(original.end(), row.begin(), row.end());
    }
    LayeredFrameRenderer layered(source);
    auto                 plan = composition(font);
    if (!verify(layered, source, plan, false, "cold")
        || !verify(layered, source, plan, true, "warm"))
        return false;
    auto &text            = std::get<NativeTextInfoBarItem>(plan.info_bars[0].items[0]);
    text.text             = "NIKON Z fc";
    text.font_size_px     = 11;
    text.synthetic_italic = true;
    text.bounds.x         = 8;
    if (!verify(layered, source, plan, true, "content and font"))
        return false;
    plan.info_bars[0].background_color = NativeArgbColor{255, 12, 34, 56};
    if (!verify(layered, source, plan, false, "bar background"))
        return false;
    plan.photo->corner_radius_px = 8;
    if (!verify(layered, source, plan, false, "corner radius"))
        return false;
    plan.background.mode           = NativeBackgroundMode::Image;
    plan.background.blur_intensity = 0.4;
    if (!verify(layered, source, plan, false, "blur and shadow"))
        return false;
    if (!verify(layered, source, plan, true, "warm blur"))
        return false;
    plan.background.blur_intensity = 0.7;
    if (!verify(layered, source, plan, false, "blur intensity"))
        return false;
    plan.layout.canvas_size.height += 3;
    plan.layout.bottom.bounds.height += 3;
    if (!verify(layered, source, plan, false, "content sized frame"))
        return false;
    plan.layout.overlays.push_back({"overlay", {-2, 3, 40, 20}, "bar"});
    if (!verify(layered, source, plan, true, "overlay placement"))
        return false;
    auto viewport_plan                      = composition(font);
    viewport_plan.viewport                  = NativeRenderViewport{
                         .virtual_canvas_width_px  = 232.0,
                         .virtual_canvas_height_px = 180.0,
                         .photo_bounds_px          = {20.0, 10.0, 192.0, 128.0},
                         .origin_x_px              = 0.0,
                         .origin_y_px              = 130.0,
                         .output_size              = {232, 50},
    };
    viewport_plan.photo->shadow             = watermark::core::NativePhotoShadow{
                    .blur_radius_px = 16.0,
                    .opacity        = 0.3,
    };
    viewport_plan.layout.canvas_size        = viewport_plan.viewport->output_size;
    viewport_plan.layout.top                = {FrameSideType::None, {0, 0, 0, 0}, std::nullopt, std::nullopt};
    viewport_plan.layout.right              = {FrameSideType::None, {0, 0, 0, 0}, std::nullopt, std::nullopt};
    viewport_plan.layout.left               = {FrameSideType::None, {0, 0, 0, 0}, std::nullopt, std::nullopt};
    viewport_plan.layout.bottom             = {FrameSideType::InfoBar, {0, 8, 232, 42}, std::nullopt, "bar"};
    viewport_plan.info_bars[0].items.resize(1);
    auto &vp_text                           = std::get<NativeTextInfoBarItem>(viewport_plan.info_bars[0].items[0]);
    vp_text.bounds                          = {8, 12, 216, 34};
    vp_text.clip_bounds                     = {0, 8, 232, 42};
    vp_text.font_size_px                    = 18;
    if (!verify(layered, source, viewport_plan, false, "viewport cold")
        || !verify(layered, source, viewport_plan, true, "viewport warm"))
        return false;
    vp_text.text = "SONY ILCE-7M4";
    if (!verify(layered, source, viewport_plan, true, "viewport content edit"))
        return false;
    viewport_plan.viewport->origin_y_px = 128.0;
    if (!verify(layered, source, viewport_plan, false, "viewport origin change"))
        return false;

    // Crop invalidation and full-frame / -0.0 canonicalization.
    auto full_none  = composition(font);
    full_none.photo = std::nullopt;
    auto full_explicit = full_none;
    full_explicit.photo = NativePhotoPlan{
        .corner_radius_px = -0.0,
        .source_crop      = NativeNormalizedCropRect{-0.0, -0.0, 1.0, 1.0},
    };
    if (!verify(layered, source, full_none, false, "full photo none cold")
        || !verify(layered, source, full_explicit, true, "full photo canonicalized hit"))
        return false;

    auto cropped_plan = composition(font);
    cropped_plan.layout.image_bounds = {10, 5, 48, 64};
    cropped_plan.layout.canvas_size  = {68, 90};
    cropped_plan.layout.top.bounds   = {0, 0, 68, 5};
    cropped_plan.layout.right.bounds = {58, 5, 10, 64};
    cropped_plan.layout.bottom.bounds = {0, 69, 68, 21};
    cropped_plan.info_bars[0].items.resize(1);
    auto &crop_text       = std::get<NativeTextInfoBarItem>(cropped_plan.info_bars[0].items[0]);
    crop_text.bounds      = {4, 71, 60, 17};
    crop_text.clip_bounds = {0, 69, 68, 21};
    cropped_plan.photo    = NativePhotoPlan{
           .corner_radius_px = 4.5,
           .source_crop      = NativeNormalizedCropRect{0.0, 0.0, 0.5, 1.0},
    };
    if (!verify(layered, source, cropped_plan, false, "crop left cold")
        || !verify(layered, source, cropped_plan, true, "crop left warm"))
        return false;
    cropped_plan.photo->source_crop = NativeNormalizedCropRect{0.5, 0.0, 0.5, 1.0};
    if (!verify(layered, source, cropped_plan, false, "crop shifted must invalidate base"))
        return false;
    text.text.clear();
    if (layered.render(plan).succeeded())
        return false;
    text.text = "ISO 100";
    if (!verify(layered, source, plan, true, "invalid content cannot poison the base"))
        return false;
    for (std::size_t y = 0; y < source.pixels().height(); ++y) {
        if (std::memcmp(source.pixels().row(y).data(),
                        original.data() + y * source.pixels().row_stride(),
                        source.pixels().row_stride())
            != 0)
            return false;
    }
    return true;
}

[[nodiscard]] bool eviction_and_concurrency(const std::string &font)
{
    const auto           source = source_image(PixelFormat::Rgb8, std::nullopt);
    const auto           bytes  = 116U * 90U * 3U;
    LayeredFrameRenderer bounded(source, bytes * 2, 2);
    auto first = composition(font);
    auto second = first;
    second.photo->shadow = watermark::core::NativePhotoShadow{.blur_radius_px = 12.0, .opacity = 0.32};
    auto third = first;
    third.photo->shadow = watermark::core::NativePhotoShadow{.blur_radius_px = 18.0, .opacity = 0.36};
    if (!verify(bounded, source, first, false, "lru first")
        || !verify(bounded, source, second, false, "lru second")
        || !verify(bounded, source, first, true, "lru promote")
        || !verify(bounded, source, third, false, "lru evict")
        || !verify(bounded, source, first, true, "lru retained")
        || !verify(bounded, source, second, false, "lru evicted"))
        return false;
    LayeredFrameStatistics stats;
    if (!bounded.render(second, &stats).succeeded() || stats.cached_bases != 2
        || stats.cached_pixel_bytes != bytes * 2)
        return false;
    LayeredFrameRenderer oversized(source, bytes - 1);
    if (!oversized.render(first, &stats).succeeded() || stats.cached_bases != 0
        || stats.cached_pixel_bytes != 0
        || !verify(oversized, source, first, false, "oversized bypass"))
        return false;
    auto a = std::async(std::launch::async,
                        [&] { return verify(bounded, source, first, true, "concurrent first"); });
    auto b = std::async(std::launch::async,
                        [&] { return verify(bounded, source, second, true, "concurrent second"); });
    return a.get() && b.get();
}

} // namespace

int main(int count, char *args[])
{
    if (count != 3)
        return 1;
    std::ifstream           input(std::filesystem::u8path(args[1]), std::ios::binary);
    const std::vector<char> bytes((std::istreambuf_iterator<char>(input)),
                                  std::istreambuf_iterator<char>());
    if (bytes.empty())
        return 2;
    ColorProfile profile;
    profile.icc_data.resize(bytes.size());
    std::memcpy(profile.icc_data.data(), bytes.data(), bytes.size());
    for (const auto format :
         {PixelFormat::Rgb8, PixelFormat::Rgba8, PixelFormat::Rgb16, PixelFormat::Rgba16}) {
        if (!exercise(format, std::nullopt, args[2]) || !exercise(format, profile, args[2]))
            return 3;
    }
    if (!eviction_and_concurrency(args[2]))
        return 4;
    std::puts("Layered pixels match full rendering: 4 formats x 2 profiles, edits, invalidation, "
              "LRU and concurrency.");
    return 0;
}
