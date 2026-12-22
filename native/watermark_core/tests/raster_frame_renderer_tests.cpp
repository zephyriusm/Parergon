#include <algorithm>
#include <array>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <limits>
#include <optional>
#include <span>
#include <string>
#include <string_view>
#include <system_error>
#include <utility>
#include <vector>

#include "watermark_core/color_compositor.h"
#include "watermark_core/decoded_image.h"
#include "watermark_core/image_error.h"
#include "watermark_core/jpeg_decoder.h"
#include "watermark_core/jpeg_encoder.h"
#include "watermark_core/native_render_request.h"
#include "watermark_core/pixel_buffer.h"
#include "watermark_core/png_decoder.h"
#include "watermark_core/png_encoder.h"
#include "watermark_core/raster_frame_renderer.h"

namespace {

using watermark::core::ColorProfile;
using watermark::core::DecodedImage;
using watermark::core::DecodeOptions;
using watermark::core::FrameSideType;
using watermark::core::ImageErrorCode;
using watermark::core::ImageFormat;
using watermark::core::JpegDecoder;
using watermark::core::JpegEncodeOptions;
using watermark::core::JpegEncoder;
using watermark::core::NativeArgbColor;
using watermark::core::NativeBackgroundMode;
using watermark::core::NativeBackgroundPlan;
using watermark::core::NativeCompositionPlan;
using watermark::core::NativeConnectorInfoBarItem;
using watermark::core::NativeConnectorRenderKind;
using watermark::core::NativeInfoBarPlan;
using watermark::core::NativePhotoPlan;
using watermark::core::NativeTextInfoBarItem;
using watermark::core::PixelBuffer;
using watermark::core::PixelFormat;
using watermark::core::PixelRect;
using watermark::core::PixelSize;
using watermark::core::PngDecoder;
using watermark::core::PngEncodeOptions;
using watermark::core::PngEncoder;
using watermark::core::RasterFrameRenderer;
using watermark::core::RasterFrameRenderTiming;
using watermark::core::ResolvedFrameSide;
using watermark::core::ResolvedLayout;
using watermark::core::ResolvedOverlay;
using watermark::core::SrgbRgbaColor;

class TemporaryEncodedFile final {
public:
    explicit TemporaryEncodedFile(std::string_view extension)
        : _path(make_path(extension))
    {}

    ~TemporaryEncodedFile()
    {
        std::error_code error;
        std::filesystem::remove(_path, error);
    }

    TemporaryEncodedFile(const TemporaryEncodedFile &)            = delete;
    TemporaryEncodedFile &operator=(const TemporaryEncodedFile &) = delete;

    [[nodiscard]] const std::filesystem::path &path() const noexcept
    {
        return _path;
    }

    [[nodiscard]] bool write(const std::vector<std::byte> &data) const
    {
        std::ofstream output(_path, std::ios::binary | std::ios::trunc);
        if (!output) {
            return false;
        }

        output.write(reinterpret_cast<const char *>(data.data()),
                     static_cast<std::streamsize>(data.size()));
        return static_cast<bool>(output);
    }

private:
    [[nodiscard]] static std::filesystem::path make_path(std::string_view extension)
    {
        static std::atomic_uint64_t counter{};
        const auto timestamp = std::chrono::duration_cast<std::chrono::nanoseconds>(
                                   std::chrono::system_clock::now().time_since_epoch())
                                   .count();
        return std::filesystem::temp_directory_path()
               / (std::string("watermark-core-phase864-") + std::to_string(timestamp) + "-"
                  + std::to_string(counter.fetch_add(1, std::memory_order_relaxed))
                  + std::string(extension));
    }

    std::filesystem::path _path;
};

[[nodiscard]] PixelBuffer
make_pixels(PixelFormat format, std::size_t width, std::size_t height, std::size_t padding = 0)
{
    const auto bytes_per_pixel =
        static_cast<std::size_t>(watermark::core::get_pixel_format_info(format).bytes_per_pixel);
    PixelBuffer pixels(width, height, format, (width * bytes_per_pixel) + padding);
    for (std::size_t y = 0; y < height; ++y) {
        std::fill(pixels.row(y).begin(), pixels.row(y).end(), std::byte{0xA5});
    }

    return pixels;
}

void set_rgb8(PixelBuffer &pixels, std::size_t x, std::size_t y, std::array<unsigned char, 3> value)
{
    auto       row    = pixels.row(y);
    const auto offset = x * 3;
    row[offset + 0]   = std::byte{value[0]};
    row[offset + 1]   = std::byte{value[1]};
    row[offset + 2]   = std::byte{value[2]};
}

void set_rgba8(PixelBuffer                 &pixels,
               std::size_t                  x,
               std::size_t                  y,
               std::array<unsigned char, 4> value)
{
    auto       row    = pixels.row(y);
    const auto offset = x * 4;
    row[offset + 0]   = std::byte{value[0]};
    row[offset + 1]   = std::byte{value[1]};
    row[offset + 2]   = std::byte{value[2]};
    row[offset + 3]   = std::byte{value[3]};
}

void store_u16(std::span<std::byte> row, std::size_t offset, std::uint16_t value)
{
    std::memcpy(row.data() + offset, &value, sizeof(value));
}

[[nodiscard]] std::uint16_t load_u16(std::span<const std::byte> row, std::size_t offset)
{
    std::uint16_t value = 0;
    std::memcpy(&value, row.data() + offset, sizeof(value));
    return value;
}

void set_rgba16(PixelBuffer                 &pixels,
                std::size_t                  x,
                std::size_t                  y,
                std::array<std::uint16_t, 4> value)
{
    auto       row    = pixels.row(y);
    const auto offset = x * 8;
    store_u16(row, offset + 0, value[0]);
    store_u16(row, offset + 2, value[1]);
    store_u16(row, offset + 4, value[2]);
    store_u16(row, offset + 6, value[3]);
}

[[nodiscard]] std::array<unsigned char, 3>
get_rgb8(const PixelBuffer &pixels, std::size_t x, std::size_t y)
{
    const auto row    = pixels.row(y);
    const auto offset = x * 3;
    return std::array<unsigned char, 3>{
        std::to_integer<unsigned char>(row[offset + 0]),
        std::to_integer<unsigned char>(row[offset + 1]),
        std::to_integer<unsigned char>(row[offset + 2]),
    };
}

[[nodiscard]] std::array<unsigned char, 4>
get_rgba8(const PixelBuffer &pixels, std::size_t x, std::size_t y)
{
    const auto row    = pixels.row(y);
    const auto offset = x * 4;
    return std::array<unsigned char, 4>{
        std::to_integer<unsigned char>(row[offset + 0]),
        std::to_integer<unsigned char>(row[offset + 1]),
        std::to_integer<unsigned char>(row[offset + 2]),
        std::to_integer<unsigned char>(row[offset + 3]),
    };
}

[[nodiscard]] ResolvedFrameSide make_none()
{
    return ResolvedFrameSide{
        .type   = FrameSideType::None,
        .bounds = PixelRect{},
    };
}

[[nodiscard]] ResolvedFrameSide make_border(PixelRect bounds, SrgbRgbaColor color)
{
    return ResolvedFrameSide{
        .type   = FrameSideType::Border,
        .bounds = bounds,
        .color  = color,
    };
}

[[nodiscard]] ResolvedFrameSide make_info_bar(PixelRect bounds, std::string id)
{
    return ResolvedFrameSide{
        .type        = FrameSideType::InfoBar,
        .bounds      = bounds,
        .info_bar_id = std::move(id),
    };
}

[[nodiscard]] NativeCompositionPlan make_no_frame_plan(std::size_t width, std::size_t height)
{
    return NativeCompositionPlan{
        .layout =
            ResolvedLayout{
                .canvas_size =
                    PixelSize{
                        .width  = static_cast<std::uint32_t>(width),
                        .height = static_cast<std::uint32_t>(height),
                    },
                .image_bounds =
                    PixelRect{
                        .x      = 0,
                        .y      = 0,
                        .width  = static_cast<std::uint32_t>(width),
                        .height = static_cast<std::uint32_t>(height),
                    },
                .top    = make_none(),
                .right  = make_none(),
                .bottom = make_none(),
                .left   = make_none(),
            },
    };
}

[[nodiscard]] bool approximately_equal(unsigned char actual, unsigned char expected)
{
    return std::abs(static_cast<int>(actual) - static_cast<int>(expected)) <= 2;
}

[[nodiscard]] bool approximately_equal(std::array<unsigned char, 3> actual,
                                       std::array<unsigned char, 3> expected)
{
    return approximately_equal(actual[0], expected[0])
           && approximately_equal(actual[1], expected[1])
           && approximately_equal(actual[2], expected[2]);
}

[[nodiscard]] std::vector<std::byte> read_binary_file(const std::filesystem::path &path)
{
    std::ifstream input(path, std::ios::binary | std::ios::ate);
    if (!input) {
        return {};
    }

    const auto file_size = input.tellg();
    if (file_size <= 0) {
        return {};
    }

    std::vector<std::byte> data(static_cast<std::size_t>(file_size));
    input.seekg(0, std::ios::beg);
    input.read(reinterpret_cast<char *>(data.data()), static_cast<std::streamsize>(data.size()));
    return input ? data : std::vector<std::byte>{};
}

[[nodiscard]] bool renders_padded_rgb8_with_structural_regions()
{
    auto pixels = make_pixels(PixelFormat::Rgb8, 3, 2, 5);
    set_rgb8(pixels, 0, 0, {10, 20, 30});
    set_rgb8(pixels, 1, 0, {40, 50, 60});
    set_rgb8(pixels, 2, 0, {70, 80, 90});
    set_rgb8(pixels, 0, 1, {110, 120, 130});
    set_rgb8(pixels, 1, 1, {140, 150, 160});
    set_rgb8(pixels, 2, 1, {170, 180, 190});
    DecodedImage source(std::move(pixels), ImageFormat::Png);

    NativeCompositionPlan composition{
        .layout =
            ResolvedLayout{
                .canvas_size  = PixelSize{.width = 7, .height = 6},
                .image_bounds = PixelRect{.x = 1, .y = 1, .width = 3, .height = 2},
                .top          = make_border(PixelRect{.x = 1, .y = 0, .width = 3, .height = 1},
                                   SrgbRgbaColor{.red = 255, .green = 0, .blue = 0, .alpha = 255}),
                .right =
                    make_border(PixelRect{.x = 4, .y = 0, .width = 3, .height = 6},
                                SrgbRgbaColor{.red = 0, .green = 255, .blue = 0, .alpha = 255}),
                .bottom = make_info_bar(PixelRect{.x = 1, .y = 3, .width = 3, .height = 3},
                                        "bottom-info"),
                .left =
                    make_border(PixelRect{.x = 0, .y = 0, .width = 1, .height = 6},
                                SrgbRgbaColor{.red = 255, .green = 255, .blue = 0, .alpha = 255}),
            },
        .info_bars =
            {
                NativeInfoBarPlan{
                    .id = "bottom-info",
                    .background_color =
                        NativeArgbColor{
                            .alpha = 255,
                            .red   = 0,
                            .green = 0,
                            .blue  = 255,
                        },
                },
            },
    };

    RasterFrameRenderer renderer;
    const auto          result = renderer.render(source, composition);
    if (!result.succeeded()) {
        return false;
    }

    const auto &output = result.value();
    return output.source_format() == ImageFormat::Png
           && output.pixels().format() == PixelFormat::Rgb8 && output.pixels().width() == 7
           && output.pixels().height() == 6 && !output.color_profile().has_value()
           && output.metadata().blocks.empty()
           && approximately_equal(get_rgb8(output.pixels(), 0, 0), {255, 255, 0})
           && approximately_equal(get_rgb8(output.pixels(), 1, 0), {255, 0, 0})
           && approximately_equal(get_rgb8(output.pixels(), 4, 0), {0, 255, 0})
           && approximately_equal(get_rgb8(output.pixels(), 1, 3), {0, 0, 255})
           && get_rgb8(output.pixels(), 1, 1) == std::array<unsigned char, 3>{10, 20, 30}
           && get_rgb8(output.pixels(), 3, 2) == std::array<unsigned char, 3>{170, 180, 190};
}

[[nodiscard]] bool fills_the_entire_fixed_canvas_with_the_requested_solid_color()
{
    auto pixels = make_pixels(PixelFormat::Rgb8, 2, 2);
    for (std::size_t y = 0; y < 2; ++y) {
        for (std::size_t x = 0; x < 2; ++x) {
            set_rgb8(pixels, x, y, {80, 100, 120});
        }
    }
    DecodedImage source(std::move(pixels), ImageFormat::Png);
    auto         composition        = make_no_frame_plan(6, 6);
    composition.layout.image_bounds = PixelRect{.x = 2, .y = 2, .width = 2, .height = 2};
    composition.background          = NativeBackgroundPlan{
                 .mode           = NativeBackgroundMode::Solid,
                 .blur_intensity = 0.0,
                 .solid_color =
            watermark::core::NativeArgbColor{
                         .alpha = 255,
                         .red   = 0,
                         .green = 0,
                         .blue  = 0,
            },
    };
    RasterFrameRenderer renderer;
    const auto          rendered = renderer.render(source, composition);
    return rendered.succeeded()
           && get_rgb8(rendered.value().pixels(), 0, 0) == std::array<unsigned char, 3>{0, 0, 0}
           && get_rgb8(rendered.value().pixels(), 5, 5) == std::array<unsigned char, 3>{0, 0, 0}
           && get_rgb8(rendered.value().pixels(), 2, 2)
                  == std::array<unsigned char, 3>{80, 100, 120};
}

[[nodiscard]] bool scales_the_complete_photo_and_applies_rounded_corners()
{
    auto pixels = make_pixels(PixelFormat::Rgb8, 2, 2);
    set_rgb8(pixels, 0, 0, {220, 20, 20});
    set_rgb8(pixels, 1, 0, {20, 220, 20});
    set_rgb8(pixels, 0, 1, {20, 20, 220});
    set_rgb8(pixels, 1, 1, {220, 220, 20});
    DecodedImage source(std::move(pixels), ImageFormat::Png);
    auto         composition        = make_no_frame_plan(8, 8);
    composition.layout.image_bounds = PixelRect{.x = 2, .y = 2, .width = 4, .height = 4};
    composition.photo               = watermark::core::NativePhotoPlan{.corner_radius_px = 2.0};

    RasterFrameRenderer renderer;
    const auto          rounded         = renderer.render(source, composition);
    composition.photo->corner_radius_px = 0.0;
    const auto square                   = renderer.render(source, composition);
    if (!rounded.succeeded() || !square.succeeded()) {
        return false;
    }
    const auto rounded_corner = get_rgb8(rounded.value().pixels(), 2, 2);
    const auto square_corner  = get_rgb8(square.value().pixels(), 2, 2);
    const auto lower_right    = get_rgb8(rounded.value().pixels(), 5, 5);
    return get_rgb8(rounded.value().pixels(), 0, 0) == std::array<unsigned char, 3>{255, 255, 255}
           && rounded_corner != square_corner && rounded_corner[1] > square_corner[1]
           && lower_right[0] > 100 && lower_right[1] > 100;
}

[[nodiscard]] bool renders_image_background_only_outside_source_bounds()
{
    auto pixels = make_pixels(PixelFormat::Rgb8, 2, 2);
    set_rgb8(pixels, 0, 0, {10, 20, 30});
    set_rgb8(pixels, 1, 0, {40, 50, 60});
    set_rgb8(pixels, 0, 1, {70, 80, 90});
    set_rgb8(pixels, 1, 1, {100, 110, 120});
    DecodedImage source(std::move(pixels), ImageFormat::Png);

    auto composition                = make_no_frame_plan(4, 4);
    composition.layout.image_bounds = PixelRect{.x = 1, .y = 1, .width = 2, .height = 2};
    composition.background          = watermark::core::NativeBackgroundPlan{
                 .mode           = NativeBackgroundMode::Image,
                 .blur_intensity = 0.0,
    };

    RasterFrameRenderer renderer;
    const auto          image_result = renderer.render(source, composition);
    if (!image_result.succeeded()) {
        return false;
    }

    const auto &image_output = image_result.value().pixels();
    if (get_rgb8(image_output, 1, 1) != std::array<unsigned char, 3>{10, 20, 30}
        || get_rgb8(image_output, 2, 2) != std::array<unsigned char, 3>{100, 110, 120}
        || get_rgb8(image_output, 0, 0) != std::array<unsigned char, 3>{10, 20, 30}
        || get_rgb8(image_output, 3, 0) != std::array<unsigned char, 3>{40, 50, 60}
        || get_rgb8(image_output, 0, 3) != std::array<unsigned char, 3>{70, 80, 90}
        || get_rgb8(image_output, 3, 3) != std::array<unsigned char, 3>{100, 110, 120}) {
        return false;
    }

    composition.background.blur_intensity = 1.0;
    const auto blur_result                = renderer.render(source, composition);
    if (!blur_result.succeeded()) {
        return false;
    }

    const auto blurred_background = get_rgb8(blur_result.value().pixels(), 0, 0);
    if (blurred_background == std::array<unsigned char, 3>{10, 20, 30}
        || get_rgb8(blur_result.value().pixels(), 1, 1)
               != std::array<unsigned char, 3>{10, 20, 30}) {
        return false;
    }

    composition.background = watermark::core::NativeBackgroundPlan{
        .mode           = NativeBackgroundMode::Solid,
        .blur_intensity = 0.0,
    };
    const auto no_shadow_result           = renderer.render(source, composition);
    composition.background.blur_intensity = 1.0;
    const auto solid_blur_result          = renderer.render(source, composition);
    composition.photo                     = watermark::core::NativePhotoPlan{
        .corner_radius_px = 0.0,
        .shadow           = watermark::core::NativePhotoShadow{.blur_radius_px = 4.0, .opacity = 0.35},
    };
    const auto shadow_result = renderer.render(source, composition);
    if (!no_shadow_result.succeeded() || !solid_blur_result.succeeded()
        || !shadow_result.succeeded()) {
        return false;
    }

    if (get_rgb8(solid_blur_result.value().pixels(), 0, 0)
            != get_rgb8(no_shadow_result.value().pixels(), 0, 0)
        || get_rgb8(solid_blur_result.value().pixels(), 3, 3)
               != get_rgb8(no_shadow_result.value().pixels(), 3, 3)
        || get_rgb8(solid_blur_result.value().pixels(), 1, 1)
               != get_rgb8(no_shadow_result.value().pixels(), 1, 1)) {
        return false;
    }

    const auto no_shadow_pixel = get_rgb8(no_shadow_result.value().pixels(), 0, 1);
    const auto shadow_left     = get_rgb8(shadow_result.value().pixels(), 0, 1);
    const auto shadow_right    = get_rgb8(shadow_result.value().pixels(), 3, 1);
    const auto shadow_top      = get_rgb8(shadow_result.value().pixels(), 1, 0);
    const auto shadow_bottom   = get_rgb8(shadow_result.value().pixels(), 1, 3);
    // Verify four-way uniform symmetric attenuation without touching photo interior pixels.
    return no_shadow_pixel == std::array<unsigned char, 3>{255, 255, 255}
           && shadow_left[0] < no_shadow_pixel[0] && shadow_left[1] < no_shadow_pixel[1]
           && shadow_left[2] < no_shadow_pixel[2]
           && shadow_left == shadow_right && shadow_left == shadow_top
           && shadow_left == shadow_bottom
           && get_rgb8(shadow_result.value().pixels(), 1, 1)
                  == std::array<unsigned char, 3>{10, 20, 30};
}

[[nodiscard]] bool renders_blurry_background_through_all_frame_sides()
{
    auto pixels = make_pixels(PixelFormat::Rgb8, 2, 2);
    set_rgb8(pixels, 0, 0, {10, 20, 30});
    set_rgb8(pixels, 1, 0, {40, 50, 60});
    set_rgb8(pixels, 0, 1, {70, 80, 90});
    set_rgb8(pixels, 1, 1, {100, 110, 120});
    DecodedImage source(std::move(pixels), ImageFormat::Png);

    NativeCompositionPlan composition{
        .layout =
            ResolvedLayout{
                .canvas_size  = PixelSize{.width = 4, .height = 4},
                .image_bounds = PixelRect{.x = 1, .y = 1, .width = 2, .height = 2},
                .top =
                    make_border(PixelRect{.x = 1, .y = 0, .width = 2, .height = 1},
                                SrgbRgbaColor{.red = 255, .green = 255, .blue = 255, .alpha = 255}),
                .right =
                    make_border(PixelRect{.x = 3, .y = 0, .width = 1, .height = 4},
                                SrgbRgbaColor{.red = 255, .green = 255, .blue = 255, .alpha = 255}),
                .bottom = make_info_bar(PixelRect{.x = 1, .y = 3, .width = 2, .height = 1},
                                        "bottom-info"),
                .left =
                    make_border(PixelRect{.x = 0, .y = 0, .width = 1, .height = 4},
                                SrgbRgbaColor{.red = 255, .green = 255, .blue = 255, .alpha = 255}),
            },
        .info_bars =
            {
                NativeInfoBarPlan{
                    .id = "bottom-info",
                    .background_color =
                        NativeArgbColor{
                            .alpha = 255,
                            .red   = 0,
                            .green = 0,
                            .blue  = 255,
                        },
                },
            },
        .background =
            NativeBackgroundPlan{
                .mode           = NativeBackgroundMode::Image,
                .blur_intensity = 0.0,
            },
    };

    RasterFrameRenderer renderer;
    const auto          result = renderer.render(source, composition);
    if (!result.succeeded()) {
        return false;
    }

    const auto &output   = result.value().pixels();
    const auto  top_left = get_rgb8(output, 0, 0);
    const auto  top      = get_rgb8(output, 1, 0);
    const auto  right    = get_rgb8(output, 3, 0);
    const auto  bottom   = get_rgb8(output, 1, 3);
    const auto  main     = get_rgb8(output, 1, 1);
    return top_left == std::array<unsigned char, 3>{10, 20, 30}
           && approximately_equal(top, {18, 28, 38})
           && right == std::array<unsigned char, 3>{40, 50, 60}
           && approximately_equal(bottom, {78, 88, 98})
           && main == std::array<unsigned char, 3>{10, 20, 30};
}

[[nodiscard]] bool covers_landscape_and_portrait_sources_without_stretching()
{
    {
        auto pixels = make_pixels(PixelFormat::Rgb8, 4, 2);
        for (std::size_t x = 0; x < 4; ++x) {
            set_rgb8(pixels, x, 0, {static_cast<unsigned char>(x * 60), 0, 0});
            set_rgb8(pixels, x, 1, {static_cast<unsigned char>(x * 60), 0, 0});
        }
        DecodedImage source(std::move(pixels), ImageFormat::Png);

        auto composition                = make_no_frame_plan(6, 6);
        composition.layout.image_bounds = PixelRect{.x = 1, .y = 2, .width = 4, .height = 2};
        composition.background          = NativeBackgroundPlan{
                     .mode           = NativeBackgroundMode::Image,
                     .blur_intensity = 0.0,
        };

        RasterFrameRenderer renderer;
        const auto          result = renderer.render(source, composition);
        if (!result.succeeded()
            || get_rgb8(result.value().pixels(), 0, 0) != std::array<unsigned char, 3>{40, 0, 0}) {
            return false;
        }
    }

    {
        auto pixels = make_pixels(PixelFormat::Rgb8, 2, 4);
        for (std::size_t y = 0; y < 4; ++y) {
            set_rgb8(pixels, 0, y, {0, static_cast<unsigned char>(y * 60), 0});
            set_rgb8(pixels, 1, y, {0, static_cast<unsigned char>(y * 60), 0});
        }
        DecodedImage source(std::move(pixels), ImageFormat::Png);

        auto composition                = make_no_frame_plan(6, 6);
        composition.layout.image_bounds = PixelRect{.x = 2, .y = 1, .width = 2, .height = 4};
        composition.background          = NativeBackgroundPlan{
                     .mode           = NativeBackgroundMode::Image,
                     .blur_intensity = 0.0,
        };

        RasterFrameRenderer renderer;
        const auto          result = renderer.render(source, composition);
        if (!result.succeeded()
            || get_rgb8(result.value().pixels(), 0, 0) != std::array<unsigned char, 3>{0, 40, 0}) {
            return false;
        }
    }

    return true;
}

[[nodiscard]] bool distinguishes_logical_blur_levels_and_records_timing()
{
    auto pixels = make_pixels(PixelFormat::Rgb8, 2, 2);
    set_rgb8(pixels, 0, 0, {0, 0, 0});
    set_rgb8(pixels, 1, 0, {255, 255, 255});
    set_rgb8(pixels, 0, 1, {255, 255, 255});
    set_rgb8(pixels, 1, 1, {0, 0, 0});
    DecodedImage source(std::move(pixels), ImageFormat::Png);

    auto composition                = make_no_frame_plan(100, 100);
    composition.layout.image_bounds = PixelRect{.x = 70, .y = 70, .width = 2, .height = 2};
    composition.background          = NativeBackgroundPlan{
                 .mode           = NativeBackgroundMode::Image,
                 .blur_intensity = 0.5,
    };

    RasterFrameRenderer     renderer;
    RasterFrameRenderTiming half_timing;
    const auto half_result = renderer.render(source, composition, nullptr, &half_timing);
    if (!half_result.succeeded() || half_timing.background_cover_microseconds == 0
        || half_timing.background_blur_microseconds == 0) {
        return false;
    }

    composition.background.blur_intensity = 1.0;
    RasterFrameRenderTiming full_timing;
    const auto full_result = renderer.render(source, composition, nullptr, &full_timing);
    if (!full_result.succeeded() || full_timing.background_cover_microseconds == 0
        || full_timing.background_blur_microseconds == 0) {
        return false;
    }

    for (std::size_t y = 0; y < 100; ++y) {
        for (std::size_t x = 0; x < 100; ++x) {
            if (x >= 70 && x < 72 && y >= 70 && y < 72) {
                continue;
            }

            if (get_rgb8(half_result.value().pixels(), x, y)
                != get_rgb8(full_result.value().pixels(), x, y)) {
                return true;
            }
        }
    }

    return false;
}

[[nodiscard]] bool makes_blurry_rgba_background_opaque()
{
    auto pixels = make_pixels(PixelFormat::Rgba8, 2, 2);
    set_rgba8(pixels, 0, 0, {0, 0, 0, 0});
    set_rgba8(pixels, 1, 0, {255, 0, 0, 0});
    set_rgba8(pixels, 0, 1, {0, 255, 0, 0});
    set_rgba8(pixels, 1, 1, {0, 0, 255, 0});
    DecodedImage source(std::move(pixels), ImageFormat::Png);

    auto composition                = make_no_frame_plan(4, 4);
    composition.layout.image_bounds = PixelRect{.x = 1, .y = 1, .width = 2, .height = 2};
    composition.background          = NativeBackgroundPlan{
                 .mode           = NativeBackgroundMode::Image,
                 .blur_intensity = 0.0,
    };

    RasterFrameRenderer renderer;
    const auto          result = renderer.render(source, composition);
    if (!result.succeeded()) {
        return false;
    }

    const auto &output      = result.value().pixels();
    const auto  frame_pixel = get_rgba8(output, 0, 0);
    const auto  main_pixel  = get_rgba8(output, 1, 1);
    return frame_pixel == std::array<unsigned char, 4>{255, 255, 255, 255} && main_pixel[3] == 0;
}

[[nodiscard]] NativeCompositionPlan make_background_sample_plan(std::uint32_t width,
                                                                std::uint32_t height)
{
    auto composition = make_no_frame_plan(width, height);
    // Keep the foreground in one corner so the background can be sampled directly.
    composition.layout.image_bounds = PixelRect{
        .x      = width - 1,
        .y      = height - 1,
        .width  = 1,
        .height = 1,
    };
    composition.photo      = NativePhotoPlan{.corner_radius_px = 0.0};
    composition.background = NativeBackgroundPlan{
        .mode           = NativeBackgroundMode::Image,
        .blur_intensity = 1.0,
    };
    return composition;
}

// Scalar reference for the old Cover sampler. Keep this independent of any
// production sampling plan so precomputed coordinates cannot mask a change to
// crop positioning, straight-alpha interpolation or 16-bit rounding.
[[nodiscard]] std::array<std::uint16_t, 4>
reference_cover_pixel(const PixelBuffer &source, PixelSize canvas, std::size_t x, std::size_t y)
{
    const auto info    = source.format_info();
    const auto maximum = info.bits_per_channel == 16 ? 65535.0 : 255.0;
    const auto scale   = std::max(static_cast<double>(canvas.width) / source.width(),
                                static_cast<double>(canvas.height) / source.height());
    const auto crop_x  = (source.width() * scale - canvas.width) / (2.0 * scale);
    const auto crop_y  = (source.height() * scale - canvas.height) / (2.0 * scale);
    const auto sx      = std::clamp(((static_cast<double>(x) + 0.5) / scale) + crop_x - 0.5,
                               0.0,
                               static_cast<double>(source.width() - 1));
    const auto sy      = std::clamp(((static_cast<double>(y) + 0.5) / scale) + crop_y - 0.5,
                               0.0,
                               static_cast<double>(source.height() - 1));
    const auto x0      = static_cast<std::size_t>(std::floor(sx));
    const auto y0      = static_cast<std::size_t>(std::floor(sy));
    const auto x1      = std::min(x0 + 1, source.width() - 1);
    const auto y1      = std::min(y0 + 1, source.height() - 1);
    const auto wx      = sx - static_cast<double>(x0);
    const auto wy      = sy - static_cast<double>(y0);
    const auto read    = [&](std::size_t source_x, std::size_t source_y, std::size_t channel) {
        if (channel == 3 && !info.has_alpha)
            return maximum;
        const auto row    = source.row(source_y);
        const auto offset = source_x * info.bytes_per_pixel;
        return info.bits_per_channel == 16
                      ? static_cast<double>(load_u16(row, offset + channel * 2))
                      : static_cast<double>(std::to_integer<unsigned char>(row[offset + channel]));
    };
    const auto interpolate = [wx, wy](double a, double b, double c, double d) {
        const auto top    = a + (b - a) * wx;
        const auto bottom = c + (d - c) * wx;
        return top + (bottom - top) * wy;
    };
    const auto alpha =
        info.has_alpha
            ? interpolate(read(x0, y0, 3), read(x1, y0, 3), read(x0, y1, 3), read(x1, y1, 3))
            : maximum;
    std::array<std::uint16_t, 4> output;
    output.fill(static_cast<std::uint16_t>(maximum));
    if (info.has_alpha && alpha <= std::numeric_limits<double>::epsilon())
        return output;
    for (std::size_t channel = 0; channel < 3; ++channel) {
        auto value = info.has_alpha ? interpolate(read(x0, y0, channel) * read(x0, y0, 3),
                                                  read(x1, y0, channel) * read(x1, y0, 3),
                                                  read(x0, y1, channel) * read(x0, y1, 3),
                                                  read(x1, y1, channel) * read(x1, y1, 3))
                                          / alpha
                                    : interpolate(read(x0, y0, channel),
                                                  read(x1, y0, channel),
                                                  read(x0, y1, channel),
                                                  read(x1, y1, channel));
        if (info.has_alpha) {
            const auto source_alpha = alpha / maximum;
            value                   = value * source_alpha + maximum * (1.0 - source_alpha);
        }
        output[channel] = static_cast<std::uint16_t>(std::clamp(std::round(value), 0.0, maximum));
    }
    return output;
}

[[nodiscard]] bool background_cover_plans_preserve_scalar_pixels_and_budget_fallback(
    const std::vector<std::byte> &profile_data)
{
    for (const auto format :
         {PixelFormat::Rgb8, PixelFormat::Rgba8, PixelFormat::Rgb16, PixelFormat::Rgba16}) {
        for (const auto declared_profile : {false, true}) {
            auto       pixels  = make_pixels(format, 13, 7, 9);
            const auto info    = pixels.format_info();
            const auto maximum = info.bits_per_channel == 16 ? 65535U : 255U;
            for (std::size_t y = 0; y < pixels.height(); ++y) {
                auto row = pixels.row(y);
                for (std::size_t x = 0; x < pixels.width(); ++x) {
                    for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                        const auto value = static_cast<std::uint16_t>(
                            channel == 3 ? ((x + y) % 4) * (maximum / 3)
                                         : (x * 431 + y * 977 + channel * 3191) % (maximum + 1));
                        if (info.bits_per_channel == 16) {
                            store_u16(row, x * info.bytes_per_pixel + channel * 2, value);
                        } else {
                            row[x * info.bytes_per_pixel + channel] = static_cast<std::byte>(value);
                        }
                    }
                }
            }
            DecodedImage source(std::move(pixels),
                                ImageFormat::Png,
                                declared_profile ? std::optional<ColorProfile>(
                                                       ColorProfile{.icc_data = profile_data})
                                                 : std::nullopt);
            // Fractional crops in both orientations, narrow edges, and a wide
            // canvas exceeding the optional 256 KiB Cover-plan allowance.
            for (const auto canvas :
                 {PixelSize{17, 11}, PixelSize{9, 21}, PixelSize{1, 29}, PixelSize{12001, 7}}) {
                auto plan = make_background_sample_plan(canvas.width, canvas.height);
                plan.background.blur_intensity = 0.0;
                const auto rendered            = RasterFrameRenderer().render(source, plan);
                if (!rendered.succeeded() || rendered.value().pixels().format() != format
                    || rendered.value().color_profile().has_value() != declared_profile
                    || (declared_profile
                        && rendered.value().color_profile()->icc_data != profile_data))
                    return false;
                for (std::size_t y = 0; y < canvas.height; ++y) {
                    const auto row = rendered.value().pixels().row(y);
                    for (std::size_t x = 0; x < canvas.width; ++x) {
                        if (x == canvas.width - 1 && y == canvas.height - 1)
                            continue;
                        const auto expected = reference_cover_pixel(source.pixels(), canvas, x, y);
                        for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                            const auto offset = x * info.bytes_per_pixel;
                            const auto actual =
                                info.bits_per_channel == 16
                                    ? load_u16(row, offset + channel * 2)
                                    : std::to_integer<unsigned char>(row[offset + channel]);
                            if (actual != expected[channel]) {
                                std::fprintf(stderr,
                                             "Cover plan mismatch: format=%u, profile=%d, "
                                             "canvas=%ux%u, pixel=%zux%zu, channel=%zu.\n",
                                             static_cast<unsigned>(format),
                                             declared_profile,
                                             canvas.width,
                                             canvas.height,
                                             x,
                                             y,
                                             channel);
                                return false;
                            }
                        }
                    }
                }
            }
        }
    }
    return true;
}

[[nodiscard]] std::uint16_t
roi_test_sample(const PixelBuffer &pixels, std::size_t x, std::size_t y, std::size_t channel)
{
    const auto info   = pixels.format_info();
    const auto row    = pixels.row(y);
    const auto offset = x * info.bytes_per_pixel;
    return info.bits_per_channel == 16 ? load_u16(row, offset + channel * 2)
                                       : std::to_integer<unsigned char>(row[offset + channel]);
}

[[nodiscard]] DecodedImage make_roi_test_source(PixelFormat                        format,
                                                std::uint32_t                      width,
                                                std::uint32_t                      height,
                                                const std::optional<ColorProfile> &profile,
                                                bool transparent_stripe = false)
{
    auto       pixels  = make_pixels(format, width, height, 11);
    const auto info    = pixels.format_info();
    const auto maximum = info.bits_per_channel == 16 ? 65535U : 255U;
    for (std::size_t y = 0; y < height; ++y) {
        auto row = pixels.row(y);
        for (std::size_t x = 0; x < width; ++x) {
            for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                const auto value = static_cast<std::uint16_t>(
                    channel == 3
                        ? (transparent_stripe && x >= 238 && x <= 240 ? 0U : maximum)
                        // Multiples of four avoid half-integer Cover ties where
                        // RGB and premultiplied RGBA arithmetic can round apart.
                        : ((x * 431U + y * 977U + channel * 3191U) % (maximum / 4U + 1U)) * 4U);
                const auto offset = x * info.bytes_per_pixel;
                if (info.bits_per_channel == 16)
                    store_u16(row, offset + channel * 2, value);
                else
                    row[offset + channel] = static_cast<std::byte>(value);
            }
        }
    }
    return DecodedImage(std::move(pixels), ImageFormat::Png, profile);
}

[[nodiscard]] std::vector<std::byte> roi_source_snapshot(const DecodedImage &source)
{
    std::vector<std::byte> bytes;
    for (std::size_t y = 0; y < source.pixels().height(); ++y) {
        const auto row = source.pixels().row(y);
        bytes.insert(bytes.end(), row.begin(), row.end());
    }
    return bytes;
}

[[nodiscard]] bool roi_source_unchanged(const DecodedImage           &source,
                                        const std::vector<std::byte> &snapshot)
{
    for (std::size_t y = 0; y < source.pixels().height(); ++y) {
        const auto row = source.pixels().row(y);
        if (std::memcmp(row.data(), snapshot.data() + y * source.pixels().row_stride(), row.size())
            != 0)
            return false;
    }
    return true;
}

// Keep the original full-photo sampling and mask calculation independent of
// production preparation shortcuts. In particular, zero-weight neighbours,
// premultiplication and the full-image rounded distance are intentional here.
struct ReferencePhotoAxis {
    std::size_t first;
    std::size_t last;
    double      begin;
    double      end;
    bool        area;

    [[nodiscard]] double weight(std::size_t index) const
    {
        if (area) {
            return std::max(0.0,
                            std::min(end, static_cast<double>(index + 1))
                                - std::max(begin, static_cast<double>(index)))
                   / (end - begin);
        }
        if (first == last)
            return 1.0;
        const auto fraction = begin - static_cast<double>(first);
        return index == first ? 1.0 - fraction : fraction;
    }
};

[[nodiscard]] ReferencePhotoAxis
reference_photo_axis(std::size_t index, std::size_t source_size, std::size_t target_size)
{
    const auto scale = static_cast<double>(source_size) / target_size;
    if (source_size > target_size) {
        const auto begin = static_cast<double>(index) * scale;
        const auto end =
            std::min(static_cast<double>(index + 1) * scale, static_cast<double>(source_size));
        return {std::min(static_cast<std::size_t>(std::floor(begin)), source_size - 1),
                std::min(static_cast<std::size_t>(std::ceil(end)) - 1, source_size - 1),
                begin,
                end,
                true};
    }
    const auto coordinate = std::clamp((static_cast<double>(index) + 0.5) * scale - 0.5,
                                       0.0,
                                       static_cast<double>(source_size - 1));
    const auto first      = static_cast<std::size_t>(std::floor(coordinate));
    return {first, std::min(first + 1, source_size - 1), coordinate, coordinate, false};
}

[[nodiscard]] DecodedImage
reference_prepare_photo(const DecodedImage &source, PixelSize target_size, double radius)
{
    const auto  info    = source.pixels().format_info();
    const auto  maximum = info.bits_per_channel == 16 ? 65535.0 : 255.0;
    PixelBuffer pixels(target_size.width,
                       target_size.height,
                       info.bits_per_channel == 16 ? PixelFormat::Rgba16 : PixelFormat::Rgba8);
    const auto  quantize = [maximum](double value) {
        return static_cast<std::uint16_t>(std::clamp(std::round(value), 0.0, maximum));
    };
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        const auto ys  = reference_photo_axis(y, source.pixels().height(), pixels.height());
        auto       row = pixels.row(y);
        for (std::size_t x = 0; x < pixels.width(); ++x) {
            const auto xs    = reference_photo_axis(x, source.pixels().width(), pixels.width());
            double     alpha = 0.0;
            std::array<double, 3> premultiplied{};
            for (auto sy = ys.first; sy <= ys.last; ++sy) {
                const auto y_weight = ys.weight(sy);
                for (auto sx = xs.first; sx <= xs.last; ++sx) {
                    const auto sample_alpha =
                        info.has_alpha
                            ? static_cast<double>(roi_test_sample(source.pixels(), sx, sy, 3))
                            : maximum;
                    const auto weighted_alpha = sample_alpha * (y_weight * xs.weight(sx));
                    alpha += weighted_alpha;
                    for (std::size_t channel = 0; channel < 3; ++channel) {
                        premultiplied[channel] += roi_test_sample(source.pixels(), sx, sy, channel)
                                                  * weighted_alpha / maximum;
                    }
                }
            }
            const auto qx = std::abs(static_cast<double>(x) + 0.5 - target_size.width / 2.0)
                            - (target_size.width / 2.0 - radius);
            const auto qy = std::abs(static_cast<double>(y) + 0.5 - target_size.height / 2.0)
                            - (target_size.height / 2.0 - radius);
            const auto dx = std::max(qx, 0.0);
            const auto dy = std::max(qy, 0.0);
            const auto distance =
                std::sqrt(dx * dx + dy * dy) + std::min(std::max(qx, qy), 0.0) - radius;
            const auto coverage      = radius > 0.0 ? std::clamp(0.5 - distance, 0.0, 1.0) : 1.0;
            const auto unpremultiply = alpha > 0.0 ? maximum / alpha : 0.0;
            for (std::size_t channel = 0; channel < 4; ++channel) {
                const auto value = quantize(channel == 3 ? alpha * coverage
                                                         : premultiplied[channel] * unpremultiply);
                if (info.bits_per_channel == 16)
                    store_u16(row, x * 8 + channel * 2, value);
                else
                    row[x * 4 + channel] = static_cast<std::byte>(value);
            }
        }
    }
    return DecodedImage(std::move(pixels), source.source_format(), source.color_profile());
}

[[nodiscard]] DecodedImage make_photo_preparation_test_source(
    PixelFormat format, PixelSize size, const std::optional<ColorProfile> &profile)
{
    auto                               pixels  = make_pixels(format, size.width, size.height, 5);
    const auto                         info    = pixels.format_info();
    const auto                         maximum = info.bits_per_channel == 16 ? 65535U : 255U;
    const std::array<std::uint32_t, 8> palette{
        0,
        1,
        maximum,
        maximum - 1,
        maximum / 2,
        2,
        maximum / 3,
        maximum - 2,
    };
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        auto row = pixels.row(y);
        for (std::size_t x = 0; x < pixels.width(); ++x) {
            for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                const auto index = (x + y * pixels.width() + channel * 3) % palette.size();
                const auto value = static_cast<std::uint16_t>(palette[index]);
                if (info.bits_per_channel == 16) {
                    store_u16(row, x * info.bytes_per_pixel + channel * 2, value);
                } else {
                    row[x * info.bytes_per_pixel + channel] = static_cast<std::byte>(value);
                }
            }
        }
    }
    return DecodedImage(std::move(pixels), ImageFormat::Png, profile);
}

[[nodiscard]] bool photo_preparation_matches_original_reference(const DecodedImage &source,
                                                                PixelSize           target_size,
                                                                double              radius)
{
    auto plan                = make_no_frame_plan(target_size.width + 5, target_size.height + 3);
    plan.layout.image_bounds = {2, 1, target_size.width, target_size.height};
    plan.photo               = NativePhotoPlan{.corner_radius_px = radius};
    const auto snapshot      = roi_source_snapshot(source);
    const auto rendered      = RasterFrameRenderer().render(source, plan);
    if (!rendered.succeeded())
        return false;

    const auto &output = rendered.value();
    PixelBuffer expected_pixels(
        plan.layout.canvas_size.width, plan.layout.canvas_size.height, source.pixels().format());
    DecodedImage expected(
        std::move(expected_pixels), source.source_format(), source.color_profile());
    for (std::size_t y = 0; y < expected.pixels().height(); ++y) {
        auto row = expected.pixels().row(y);
        std::fill(row.begin(), row.end(), std::byte{0});
    }
    if (!source.pixels().format_info().has_alpha) {
        const auto filled =
            watermark::core::ColorManagedCompositor::fill_srgb_rectangle(expected,
                                                                         0,
                                                                         0,
                                                                         expected.pixels().width(),
                                                                         expected.pixels().height(),
                                                                         {255, 255, 255, 255});
        if (!filled.succeeded())
            return false;
    }
    const auto layer = reference_prepare_photo(source, target_size, radius);
    if (!watermark::core::ColorManagedCompositor::composite(expected, layer, 2, 1).succeeded())
        return false;

    if (output.pixels().format() != expected.pixels().format()
        || output.pixels().row_stride() != expected.pixels().row_stride()
        || output.source_format() != source.source_format()
        || output.color_profile().has_value() != source.color_profile().has_value()
        || (source.color_profile().has_value()
            && output.color_profile()->icc_data != source.color_profile()->icc_data)
        || !roi_source_unchanged(source, snapshot))
        return false;
    for (std::size_t y = 0; y < output.pixels().height(); ++y) {
        const auto actual    = output.pixels().row(y);
        const auto reference = expected.pixels().row(y);
        if (!std::equal(actual.begin(), actual.end(), reference.begin())) {
            std::fprintf(stderr,
                         "Photo preparation mismatch: format=%u, profile=%d, source=%zux%zu, "
                         "target=%ux%u, radius=%.17g, row=%zu.\n",
                         static_cast<unsigned>(source.pixels().format()),
                         source.color_profile().has_value(),
                         source.pixels().width(),
                         source.pixels().height(),
                         target_size.width,
                         target_size.height,
                         radius,
                         y);
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool
same_size_rounded_rgb_preserves_original_preparation(const std::vector<std::byte> &profile_data)
{
    const std::array sizes{
        PixelSize{1, 1},
        PixelSize{1, 7},
        PixelSize{8, 1},
        PixelSize{2, 2},
        PixelSize{3, 5},
        PixelSize{4, 6},
        PixelSize{7, 7},
        PixelSize{8, 6},
        PixelSize{13, 9},
    };
    for (const auto format : {PixelFormat::Rgb8, PixelFormat::Rgb16}) {
        for (const auto declared_profile : {false, true}) {
            const auto profile =
                declared_profile
                    ? std::optional<ColorProfile>(ColorProfile{.icc_data = profile_data})
                    : std::nullopt;
            for (const auto size : sizes) {
                const auto source = make_photo_preparation_test_source(format, size, profile);
                const auto maximum_radius = std::min(size.width, size.height) / 2.0;
                std::vector<double> radii{1.0e-8,
                                          std::min(0.25, maximum_radius),
                                          std::min(0.5, maximum_radius),
                                          maximum_radius * 0.5,
                                          maximum_radius,
                                          std::min(1.0 - 1.0e-9, maximum_radius),
                                          std::min(1.0 + 1.0e-9, maximum_radius)};
                std::sort(radii.begin(), radii.end());
                radii.erase(std::unique(radii.begin(), radii.end()), radii.end());
                for (const auto radius : radii) {
                    if (!photo_preparation_matches_original_reference(source, size, radius))
                        return false;
                }
            }
        }
    }
    return true;
}

[[nodiscard]] bool
rgba_and_resized_photos_preserve_original_preparation(const std::vector<std::byte> &profile_data)
{
    for (const auto format :
         {PixelFormat::Rgb8, PixelFormat::Rgb16, PixelFormat::Rgba8, PixelFormat::Rgba16}) {
        for (const auto declared_profile : {false, true}) {
            const auto profile =
                declared_profile
                    ? std::optional<ColorProfile>(ColorProfile{.icc_data = profile_data})
                    : std::nullopt;
            const auto source = make_photo_preparation_test_source(format, {7, 5}, profile);
            for (const auto size : {PixelSize{14, 10}, PixelSize{3, 2}}) {
                if (!photo_preparation_matches_original_reference(source, size, 0.75))
                    return false;
            }
            if (source.pixels().format_info().has_alpha
                && !photo_preparation_matches_original_reference(source, {7, 5}, 2.5))
                return false;
        }
    }
    return true;
}

// An opaque RGBA source retains the full-canvas upsample path. Equal RGB
// samples therefore form an independent oracle for skipped RGB background
// pixels, including rounded edges, ICC blending and frame/shadow composition.
[[nodiscard]] bool
background_upsample_roi_matches_full_rgba_reference(const std::vector<std::byte> &profile_data)
{
    struct Case {
        const char *name;
        PixelSize   source;
        PixelRect   photo;
        double      radius;
        double      blur;
        bool        photo_enabled = true;
    };
    const std::array cases{
        Case{"square corners", {563, 95}, {41, 17, 563, 95}, 0.0, 1.0},
        Case{"half pixel", {563, 95}, {41, 17, 563, 95}, 0.5, 1.0},
        Case{"fractional radius", {563, 95}, {41, 17, 563, 95}, 12.5, 1.0},
        Case{"near half size", {563, 95}, {41, 17, 563, 95}, 47.49, 1.0},
        Case{"fractional resize", {263, 47}, {43, 14, 565, 101}, 0.0, 1.0},
        Case{"rounded resize fallback", {263, 47}, {43, 14, 565, 101}, 12.5, 1.0},
        Case{"zero blur", {563, 95}, {41, 17, 563, 95}, 12.5, 0.0},
        Case{"low blur fallback", {563, 95}, {41, 17, 563, 95}, 12.5, 0.01},
        Case{"narrow no interior", {41, 1}, {319, 67, 41, 1}, 0.5, 1.0},
        Case{"no photo plan", {563, 95}, {41, 17, 563, 95}, 0.0, 1.0, false},
        Case{"touch top left", {563, 95}, {0, 0, 563, 95}, 0.5, 1.0},
        Case{"touch bottom right", {563, 95}, {120, 42, 563, 95}, 12.5, 1.0},
        Case{"full canvas no upsample spans", {683, 137}, {0, 0, 683, 137}, 0.0, 1.0},
    };
    for (const auto sixteen_bit : {false, true}) {
        const auto rgb_format  = sixteen_bit ? PixelFormat::Rgb16 : PixelFormat::Rgb8;
        const auto rgba_format = sixteen_bit ? PixelFormat::Rgba16 : PixelFormat::Rgba8;
        for (const auto declared_profile : {false, true}) {
            const auto profile =
                declared_profile
                    ? std::optional<ColorProfile>(ColorProfile{.icc_data = profile_data})
                    : std::nullopt;
            for (const auto &item : cases) {
                const auto source = make_roi_test_source(
                    rgb_format, item.source.width, item.source.height, profile);
                const auto reference_source = make_roi_test_source(
                    rgba_format, item.source.width, item.source.height, profile);
                const auto original           = roi_source_snapshot(source);
                const auto reference_original = roi_source_snapshot(reference_source);
                auto       plan               = make_no_frame_plan(683, 137);
                plan.layout.image_bounds      = item.photo;
                plan.layout.top               = make_border({0, 0, 683, 3}, {23, 117, 191, 128});
                plan.background               = {NativeBackgroundMode::Image, item.blur};
                if (item.photo_enabled)
                    plan.photo = NativePhotoPlan{
                        .corner_radius_px = item.radius,
                        .shadow           = watermark::core::NativePhotoShadow{.blur_radius_px = 6.0, .opacity = 0.3},
                    };
                const auto candidate = RasterFrameRenderer().render(source, plan);
                const auto reference = RasterFrameRenderer().render(reference_source, plan);
                if (!candidate.succeeded() || !reference.succeeded())
                    return false;
                // At radius zero the RGB producer copies the opaque photo,
                // whereas RGBA performs an ICC round trip. Use a solid-background
                // RGB render only for those fully overwritten photo pixels.
                std::optional<DecodedImage> opaque_photo_reference;
                if (item.radius == 0.0) {
                    auto solid_plan                      = plan;
                    solid_plan.background.mode           = NativeBackgroundMode::Solid;
                    solid_plan.background.blur_intensity = 0.0;
                    // Image mode suppresses structural background colors.
                    // Match that rule when the photo touches the top side.
                    solid_plan.layout.top = make_none();
                    auto solid            = RasterFrameRenderer().render(source, solid_plan);
                    if (!solid.succeeded())
                        return false;
                    opaque_photo_reference.emplace(std::move(solid.value()));
                }
                const auto &actual = candidate.value().pixels();
                for (std::size_t y = 0; y < actual.height(); ++y) {
                    for (std::size_t x = 0; x < actual.width(); ++x) {
                        const auto inside_photo = x >= item.photo.x && y >= item.photo.y
                                                  && x < item.photo.x + item.photo.width
                                                  && y < item.photo.y + item.photo.height;
                        const auto &expected = opaque_photo_reference.has_value() && inside_photo
                                                   ? opaque_photo_reference->pixels()
                                                   : reference.value().pixels();
                        for (std::size_t channel = 0; channel < 3; ++channel) {
                            if (roi_test_sample(actual, x, y, channel)
                                != roi_test_sample(expected, x, y, channel)) {
                                std::fprintf(stderr,
                                             "Upsample ROI mismatch: case=%s, 16bit=%d, ICC=%d, "
                                             "pixel=%zux%zu, channel=%zu.\n",
                                             item.name,
                                             sixteen_bit,
                                             declared_profile,
                                             x,
                                             y,
                                             channel);
                                return false;
                            }
                        }
                    }
                }
                if (candidate.value().color_profile().has_value() != declared_profile
                    || (declared_profile
                        && candidate.value().color_profile()->icc_data != profile_data)
                    || !roi_source_unchanged(source, original)
                    || !roi_source_unchanged(reference_source, reference_original))
                    return false;
            }
        }
    }
    return true;
}

[[nodiscard]] bool
rgba_transparency_retains_background_inside_photo_bounds(const std::vector<std::byte> &profile_data)
{
    for (const auto format : {PixelFormat::Rgba8, PixelFormat::Rgba16}) {
        for (const auto declared_profile : {false, true}) {
            const auto profile =
                declared_profile
                    ? std::optional<ColorProfile>(ColorProfile{.icc_data = profile_data})
                    : std::nullopt;
            const auto source          = make_roi_test_source(format, 563, 95, profile, true);
            const auto original        = roi_source_snapshot(source);
            auto       plan            = make_no_frame_plan(683, 137);
            plan.layout.image_bounds   = {41, 17, 563, 95};
            plan.photo                 = NativePhotoPlan{12.5};
            plan.background            = {NativeBackgroundMode::Image, 1.0};
            const auto candidate       = RasterFrameRenderer().render(source, plan);
            auto       background_plan = plan;
            background_plan.layout.image_bounds = {682, 136, 1, 1};
            background_plan.photo               = NativePhotoPlan{0.0};
            const auto background          = RasterFrameRenderer().render(source, background_plan);
            plan.background.blur_intensity = 0.0;
            const auto unblurred           = RasterFrameRenderer().render(source, plan);
            if (!candidate.succeeded() || !background.succeeded() || !unblurred.succeeded())
                return false;
            bool different_from_cover = false;
            for (std::size_t channel = 0; channel < 4; ++channel) {
                const auto actual = roi_test_sample(candidate.value().pixels(), 280, 64, channel);
                if (actual != roi_test_sample(background.value().pixels(), 280, 64, channel))
                    return false;
                different_from_cover =
                    different_from_cover
                    || actual != roi_test_sample(unblurred.value().pixels(), 280, 64, channel);
            }
            if (!different_from_cover || !roi_source_unchanged(source, original))
                return false;
        }
    }
    return true;
}

[[nodiscard]] bool gaussian_background_has_a_symmetric_falling_impulse_response()
{
    // The larger case exercises the reduced-resolution background path. A box
    // filter would leave a flat plateau around this narrow bright stripe.
    for (const auto dimension : {129U, 1025U}) {
        auto       pixels            = make_pixels(PixelFormat::Rgb8, dimension, dimension);
        const auto center            = dimension / 2;
        const auto stripe_half_width = dimension / 64;
        for (std::size_t y = 0; y < dimension; ++y) {
            for (std::size_t x = 0; x < dimension; ++x) {
                const auto value = static_cast<unsigned char>(
                    x >= center - stripe_half_width && x <= center + stripe_half_width ? 255 : 0);
                set_rgb8(pixels, x, y, {value, value, value});
            }
        }
        DecodedImage        source(std::move(pixels), ImageFormat::Png);
        auto                composition = make_background_sample_plan(dimension, dimension);
        RasterFrameRenderer renderer;
        const auto          result = renderer.render(source, composition);
        if (!result.succeeded()) {
            return false;
        }

        const auto &output       = result.value().pixels();
        const auto  inner_offset = dimension / 16;
        const auto  outer_offset = dimension / 8;
        const auto  peak         = get_rgb8(output, center, 0)[0];
        const auto  shoulder     = get_rgb8(output, center + inner_offset, 0)[0];
        const auto  tail         = get_rgb8(output, center + outer_offset, 0)[0];
        if (!(peak > shoulder && shoulder > tail && tail > 0)
            || get_rgb8(output, center + dimension / 4, 0)[0] > 2) {
            return false;
        }
        for (std::size_t offset = 0; offset <= outer_offset; ++offset) {
            const auto left  = get_rgb8(output, center - offset, 0);
            const auto right = get_rgb8(output, center + offset, 0);
            if (!approximately_equal(left, right) || left[0] != left[1] || left[1] != left[2]) {
                return false;
            }
        }

        composition.background.blur_intensity = 0.0;
        const auto sharp                      = renderer.render(source, composition);
        if (!sharp.succeeded() || get_rgb8(sharp.value().pixels(), center, 0)[0] != 255
            || get_rgb8(sharp.value().pixels(), center + inner_offset, 0)[0] != 0) {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool gaussian_background_preserves_constant_colors_and_narrow_edges()
{
    const std::array sizes{
        PixelSize{.width = 1, .height = 1},
        PixelSize{.width = 1, .height = 257},
        PixelSize{.width = 257, .height = 1},
        PixelSize{.width = 33, .height = 33},
        PixelSize{.width = 1025, .height = 513},
    };
    for (const auto size : sizes) {
        auto                               pixels = make_pixels(PixelFormat::Rgb8, 1, 1);
        const std::array<unsigned char, 3> color{17, 103, 229};
        set_rgb8(pixels, 0, 0, color);
        DecodedImage        source(std::move(pixels), ImageFormat::Png);
        const auto          composition = make_background_sample_plan(size.width, size.height);
        RasterFrameRenderer renderer;
        const auto          result = renderer.render(source, composition);
        if (!result.succeeded()) {
            return false;
        }
        for (std::size_t y = 0; y < size.height; ++y) {
            for (std::size_t x = 0; x < size.width; ++x) {
                if (get_rgb8(result.value().pixels(), x, y) != color) {
                    return false;
                }
            }
        }
    }
    return true;
}

[[nodiscard]] bool gaussian_background_preserves_16bit_color_precision()
{
    for (const auto dimension : {33U, 1025U}) {
        auto pixels = make_pixels(PixelFormat::Rgba16, 1, 1, 4);
        // Values intentionally contain precision that would be lost in an 8-bit
        // intermediate, including in the reduced-resolution blur path.
        const std::array<std::uint16_t, 4> color{0x1234, 0x6789, 0xABCD, 0xFFFF};
        set_rgba16(pixels, 0, 0, color);
        DecodedImage        source(std::move(pixels), ImageFormat::Png);
        const auto          composition = make_background_sample_plan(dimension, dimension);
        RasterFrameRenderer renderer;
        const auto          result = renderer.render(source, composition);
        if (!result.succeeded() || result.value().pixels().format() != PixelFormat::Rgba16) {
            return false;
        }
        for (std::size_t y = 0; y < dimension; ++y) {
            const auto row = result.value().pixels().row(y);
            for (std::size_t x = 0; x < dimension; ++x) {
                for (std::size_t channel = 0; channel < color.size(); ++channel) {
                    if (load_u16(row, x * 8 + channel * 2) != color[channel]) {
                        return false;
                    }
                }
            }
        }
    }
    return true;
}

[[nodiscard]] bool preserves_rgba8_alpha_on_a_transparent_canvas()
{
    auto pixels = make_pixels(PixelFormat::Rgba8, 2, 1, 3);
    set_rgba8(pixels, 0, 0, {200, 20, 50, 128});
    set_rgba8(pixels, 1, 0, {10, 250, 30, 0});
    DecodedImage source(std::move(pixels), ImageFormat::Png);

    auto composition                = make_no_frame_plan(4, 3);
    composition.layout.image_bounds = PixelRect{.x = 1, .y = 1, .width = 2, .height = 1};
    composition.layout.overlays     = {
        ResolvedOverlay{
                .id          = "transparent-overlay",
                .bounds      = PixelRect{.x = 0, .y = 0, .width = 4, .height = 3},
                .info_bar_id = "overlay-info",
        },
    };
    composition.info_bars = {
        NativeInfoBarPlan{
            .id = "overlay-info",
            .background_color =
                NativeArgbColor{
                    .alpha = 255,
                    .red   = 0,
                    .green = 255,
                    .blue  = 0,
                },
        },
    };

    RasterFrameRenderer renderer;
    const auto          result = renderer.render(source, composition);
    if (!result.succeeded()) {
        return false;
    }

    const auto &output           = result.value();
    const auto  semi_transparent = get_rgba8(output.pixels(), 1, 1);
    const auto  transparent      = get_rgba8(output.pixels(), 2, 1);
    return output.pixels().format() == PixelFormat::Rgba8
           && get_rgba8(output.pixels(), 0, 0) == std::array<unsigned char, 4>{0, 0, 0, 0}
           && std::abs(static_cast<int>(semi_transparent[3]) - 128) <= 1
           && semi_transparent[0] > 150 && semi_transparent[1] < 80 && semi_transparent[2] < 100
           && transparent[3] == 0
           && get_rgba8(output.pixels(), 3, 2) == std::array<unsigned char, 4>{0, 0, 0, 0};
}

[[nodiscard]] bool
preserves_a_prophoto_profile_and_rgba16_alpha(const std::vector<std::byte> &profile_data)
{
    auto pixels = make_pixels(PixelFormat::Rgba16, 1, 1, 4);
    set_rgba16(pixels, 0, 0, {0x7000, 0x2000, 0xA000, 0x8000});
    DecodedImage source(
        std::move(pixels), ImageFormat::Png, ColorProfile{.icc_data = profile_data});

    auto composition                = make_no_frame_plan(3, 3);
    composition.layout.image_bounds = PixelRect{.x = 1, .y = 1, .width = 1, .height = 1};

    RasterFrameRenderer renderer;
    const auto          result = renderer.render(source, composition);
    if (!result.succeeded()) {
        return false;
    }

    const auto &output     = result.value();
    const auto  source_row = output.pixels().row(1);
    return output.pixels().format() == PixelFormat::Rgba16 && output.color_profile().has_value()
           && output.color_profile()->icc_data == profile_data
           && load_u16(source_row, (1 * 8) + 6) >= 0x7FFF
           && load_u16(source_row, (1 * 8) + 6) <= 0x8001
           && load_u16(output.pixels().row(0), 6) == 0;
}

[[nodiscard]] bool preserves_padded_rgb16_without_lowering_bit_depth()
{
    auto pixels = make_pixels(PixelFormat::Rgb16, 2, 1, 4);
    auto row    = pixels.row(0);
    store_u16(row, 0, 0x1234);
    store_u16(row, 2, 0x5678);
    store_u16(row, 4, 0x9ABC);
    store_u16(row, 6, 0xDEF0);
    store_u16(row, 8, 0x1357);
    store_u16(row, 10, 0x2468);
    DecodedImage source(std::move(pixels), ImageFormat::Png);

    auto composition                = make_no_frame_plan(4, 2);
    composition.layout.image_bounds = PixelRect{.x = 1, .y = 1, .width = 2, .height = 1};

    RasterFrameRenderer renderer;
    const auto          result = renderer.render(source, composition);
    if (!result.succeeded() || result.value().pixels().format() != PixelFormat::Rgb16) {
        return false;
    }

    const auto output_row = result.value().pixels().row(1);
    return load_u16(output_row, 6) == 0x1234 && load_u16(output_row, 8) == 0x5678
           && load_u16(output_row, 10) == 0x9ABC && load_u16(output_row, 12) == 0xDEF0
           && load_u16(output_row, 14) == 0x1357 && load_u16(output_row, 16) == 0x2468;
}

[[nodiscard]] bool rejects_invalid_geometry_and_moved_from_images()
{
    auto         source_pixels = make_pixels(PixelFormat::Rgb8, 2, 2);
    DecodedImage source(std::move(source_pixels), ImageFormat::Png);
    auto         invalid_plan              = make_no_frame_plan(3, 3);
    invalid_plan.layout.image_bounds.width = 1;

    RasterFrameRenderer renderer;
    const auto          invalid_geometry = renderer.render(source, invalid_plan);
    if (invalid_geometry.succeeded()
        || invalid_geometry.error().code != ImageErrorCode::InvalidInput) {
        return false;
    }

    auto invalid_region_plan = make_no_frame_plan(2, 2);
    invalid_region_plan.layout.top =
        make_border(PixelRect{.x = 0, .y = 0, .width = 3, .height = 1},
                    SrgbRgbaColor{.red = 255, .green = 255, .blue = 255, .alpha = 255});
    const auto invalid_region = renderer.render(source, invalid_region_plan);
    if (invalid_region.succeeded() || invalid_region.error().code != ImageErrorCode::InvalidInput) {
        return false;
    }

    auto overflowing_canvas_plan               = make_no_frame_plan(2, 2);
    overflowing_canvas_plan.layout.canvas_size = PixelSize{
        .width  = std::numeric_limits<std::uint32_t>::max(),
        .height = std::numeric_limits<std::uint32_t>::max(),
    };
    const auto overflowing_canvas = renderer.render(source, overflowing_canvas_plan);
    if (overflowing_canvas.succeeded()
        || overflowing_canvas.error().code != ImageErrorCode::InvalidInput) {
        return false;
    }

    DecodedImage moved_destination(std::move(source));
    const auto   moved_from = renderer.render(source, make_no_frame_plan(2, 2));
    return !moved_from.succeeded() && moved_from.error().code == ImageErrorCode::InvalidInput
           && !moved_destination.pixels().is_empty();
}

[[nodiscard]] bool explicitly_prepares_rgba_and_16bit_images_for_jpeg()
{
    auto rgba_pixels = make_pixels(PixelFormat::Rgba8, 2, 1);
    set_rgba8(rgba_pixels, 0, 0, {0, 0, 255, 0});
    set_rgba8(rgba_pixels, 1, 0, {255, 0, 0, 128});
    DecodedImage rgba_source(std::move(rgba_pixels), ImageFormat::Png);
    const auto   rgba_prepared = watermark::core::prepare_for_jpeg(rgba_source);
    if (!rgba_prepared.succeeded()) {
        return false;
    }

    const auto transparent_flattened      = get_rgb8(rgba_prepared.value().pixels(), 0, 0);
    const auto semi_transparent_flattened = get_rgb8(rgba_prepared.value().pixels(), 1, 0);
    if (rgba_prepared.value().pixels().format() != PixelFormat::Rgb8
        || rgba_prepared.value().source_format() != ImageFormat::Jpeg
        || !approximately_equal(transparent_flattened, {255, 255, 255})
        || semi_transparent_flattened[0] < 250 || semi_transparent_flattened[1] < 160
        || semi_transparent_flattened[2] < 160) {
        return false;
    }

    auto rgb16_pixels = make_pixels(PixelFormat::Rgb16, 1, 1);
    auto row          = rgb16_pixels.row(0);
    store_u16(row, 0, 0x8000);
    store_u16(row, 2, 0x4000);
    store_u16(row, 4, 0xC000);
    DecodedImage rgb16_source(std::move(rgb16_pixels), ImageFormat::Png);
    const auto   rgb16_prepared = watermark::core::prepare_for_jpeg(rgb16_source);
    return rgb16_prepared.succeeded()
           && rgb16_prepared.value().pixels().format() == PixelFormat::Rgb8
           && rgb16_prepared.value().pixels().width() == 1
           && rgb16_prepared.value().pixels().height() == 1;
}

[[nodiscard]] bool round_trips_decode_render_encode()
{
    auto source_pixels = make_pixels(PixelFormat::Rgb8, 5, 3);
    for (std::size_t y = 0; y < source_pixels.height(); ++y) {
        for (std::size_t x = 0; x < source_pixels.width(); ++x) {
            set_rgb8(source_pixels,
                     x,
                     y,
                     {
                         static_cast<unsigned char>(20 + (x * 13)),
                         static_cast<unsigned char>(40 + (y * 17)),
                         static_cast<unsigned char>(60 + (x * 7) + (y * 11)),
                     });
        }
    }
    DecodedImage source(std::move(source_pixels), ImageFormat::Png);

    PngEncoder encoder;
    const auto original_encoded = encoder.encode(source, PngEncodeOptions{});
    if (!original_encoded.succeeded()) {
        return false;
    }

    TemporaryEncodedFile input_file(".png");
    if (!input_file.write(original_encoded.value().data)) {
        return false;
    }

    PngDecoder decoder;
    auto       decoded = decoder.decode(input_file.path(), DecodeOptions{});
    if (!decoded.succeeded()) {
        return false;
    }

    auto composition                = make_no_frame_plan(5, 4);
    composition.layout.image_bounds = PixelRect{.x = 0, .y = 1, .width = 5, .height = 3};
    composition.layout.top =
        make_border(PixelRect{.x = 0, .y = 0, .width = 5, .height = 1},
                    SrgbRgbaColor{.red = 255, .green = 255, .blue = 255, .alpha = 255});

    RasterFrameRenderer renderer;
    auto                rendered = renderer.render(decoded.value(), composition);
    if (!rendered.succeeded()) {
        return false;
    }

    const auto encoded = encoder.encode(rendered.value(), PngEncodeOptions{});
    if (!encoded.succeeded()) {
        return false;
    }

    TemporaryEncodedFile output_file(".png");
    if (!output_file.write(encoded.value().data)) {
        return false;
    }

    const auto final_image = decoder.decode(output_file.path(), DecodeOptions{});
    return final_image.succeeded() && final_image.value().pixels().format() == PixelFormat::Rgb8
           && final_image.value().pixels().width() == 5
           && final_image.value().pixels().height() == 4
           && approximately_equal(get_rgb8(final_image.value().pixels(), 0, 0), {255, 255, 255});
}

[[nodiscard]] bool round_trips_jpeg_decode_render_encode()
{
    auto source_pixels = make_pixels(PixelFormat::Rgb8, 16, 12);
    for (std::size_t y = 0; y < source_pixels.height(); ++y) {
        for (std::size_t x = 0; x < source_pixels.width(); ++x) {
            set_rgb8(source_pixels,
                     x,
                     y,
                     {
                         static_cast<unsigned char>(24 + (x * 7)),
                         static_cast<unsigned char>(46 + (y * 9)),
                         static_cast<unsigned char>(72 + ((x + y) * 5)),
                     });
        }
    }
    DecodedImage source(std::move(source_pixels), ImageFormat::Jpeg);

    JpegEncoder encoder;
    const auto  input_encoded = encoder.encode(source, JpegEncodeOptions{.quality = 95});
    if (!input_encoded.succeeded()) {
        return false;
    }

    TemporaryEncodedFile input_file(".jpg");
    if (!input_file.write(input_encoded.value().data)) {
        return false;
    }

    JpegDecoder decoder;
    auto        decoded = decoder.decode(input_file.path(), DecodeOptions{});
    if (!decoded.succeeded()) {
        return false;
    }

    auto composition                = make_no_frame_plan(16, 13);
    composition.layout.image_bounds = PixelRect{.x = 0, .y = 1, .width = 16, .height = 12};
    composition.layout.top =
        make_border(PixelRect{.x = 0, .y = 0, .width = 16, .height = 1},
                    SrgbRgbaColor{.red = 255, .green = 255, .blue = 255, .alpha = 255});

    RasterFrameRenderer renderer;
    const auto          rendered = renderer.render(decoded.value(), composition);
    if (!rendered.succeeded()) {
        return false;
    }

    const auto jpeg_input = watermark::core::prepare_for_jpeg(rendered.value());
    if (!jpeg_input.succeeded()) {
        return false;
    }

    const auto output_encoded =
        encoder.encode(jpeg_input.value(), JpegEncodeOptions{.quality = 95});
    if (!output_encoded.succeeded()) {
        return false;
    }

    TemporaryEncodedFile output_file(".jpg");
    if (!output_file.write(output_encoded.value().data)) {
        return false;
    }

    const auto final_image = decoder.decode(output_file.path(), DecodeOptions{});
    return final_image.succeeded() && final_image.value().pixels().format() == PixelFormat::Rgb8
           && final_image.value().pixels().width() == 16
           && final_image.value().pixels().height() == 13
           && std::to_integer<unsigned char>(final_image.value().pixels().row(0)[0]) >= 245;
}

[[nodiscard]] bool preserves_primitive_rounding_and_rejects_unsafe_integer_boundaries()
{
    using watermark::core::NativeContentPixelRect;
    using watermark::core::NativeDividerInfoBarItem;
    using watermark::core::NativeInfoBarItem;

    struct GeometryCase {
        NativeContentPixelRect bounds{1, 1, 2, 2};
        NativeContentPixelRect clip_bounds{0, 0, 4, 4};
        bool                   succeeds = true;
        PixelRect              painted_bounds{1, 1, 2, 2};
    };
    struct GeometryField {
        bool   is_clip;
        double NativeContentPixelRect::*member;
        bool                            is_origin;
    };
    constexpr std::array fields{
        GeometryField{false, &NativeContentPixelRect::x, true},
        GeometryField{false, &NativeContentPixelRect::y, true},
        GeometryField{false, &NativeContentPixelRect::width, false},
        GeometryField{false, &NativeContentPixelRect::height, false},
        GeometryField{true, &NativeContentPixelRect::x, true},
        GeometryField{true, &NativeContentPixelRect::y, true},
        GeometryField{true, &NativeContentPixelRect::width, false},
        GeometryField{true, &NativeContentPixelRect::height, false},
    };
    const auto       upper_predecessor = std::nextafter(0x1p63, 0.0);
    const std::array upper_values{
        0x1p63, upper_predecessor, std::nextafter(0x1p63, std::numeric_limits<double>::infinity())};
    const std::array lower_values{
        -0x1p63,
        std::nextafter(-0x1p63, 0.0),
        std::nextafter(-0x1p63, -std::numeric_limits<double>::infinity())};
    std::vector<GeometryCase> cases;
    const auto set_field = [](GeometryCase &test_case, const GeometryField &field, double value) {
        auto &rectangle         = field.is_clip ? test_case.clip_bounds : test_case.bounds;
        rectangle.*field.member = value;
    };
    for (const auto &field : fields) {
        for (const auto value : upper_values) {
            GeometryCase test_case;
            set_field(test_case, field, value);
            test_case.succeeds = value == upper_predecessor;
            if (field.is_origin) {
                test_case.painted_bounds = {};
            } else if (!field.is_clip) {
                if (field.member == &NativeContentPixelRect::width) {
                    test_case.painted_bounds.width = 3;
                } else {
                    test_case.painted_bounds.height = 3;
                }
            }
            cases.push_back(test_case);
        }
        if (field.is_origin) {
            for (const auto value : lower_values) {
                GeometryCase test_case;
                set_field(test_case, field, value);
                test_case.succeeds       = value >= -0x1p63;
                test_case.painted_bounds = {};
                cases.push_back(test_case);
            }
        }
    }

    struct FractionalCase {
        std::size_t field_index;
        double      value;
        bool        succeeds;
        PixelRect   painted_bounds;
    };
    const std::array fractional_cases{
        FractionalCase{0, 0.5, true, {1, 1, 2, 2}},
        FractionalCase{0, -0.5, true, {0, 1, 1, 2}},
        FractionalCase{1, 0.5, true, {1, 1, 2, 2}},
        FractionalCase{1, -0.5, true, {1, 0, 2, 1}},
        FractionalCase{2, 0.5, true, {1, 1, 1, 2}},
        FractionalCase{2, 0.49, false, {}},
        FractionalCase{3, 0.5, true, {1, 1, 2, 1}},
        FractionalCase{3, 0.49, false, {}},
        FractionalCase{4, 1.25, true, {1, 1, 2, 2}},
        FractionalCase{4, 2.25, true, {2, 1, 1, 2}},
        FractionalCase{4, -0.25, true, {1, 1, 2, 2}},
        FractionalCase{5, 1.25, true, {1, 1, 2, 2}},
        FractionalCase{5, 2.25, true, {1, 2, 2, 1}},
        FractionalCase{5, -0.25, true, {1, 1, 2, 2}},
        FractionalCase{6, 2.75, true, {1, 1, 2, 2}},
        FractionalCase{6, 2.25, true, {1, 1, 2, 2}},
        FractionalCase{6, 1.75, true, {1, 1, 1, 2}},
        FractionalCase{7, 2.75, true, {1, 1, 2, 2}},
        FractionalCase{7, 2.25, true, {1, 1, 2, 2}},
        FractionalCase{7, 1.75, true, {1, 1, 2, 1}},
    };
    for (const auto &fractional : fractional_cases) {
        GeometryCase test_case;
        set_field(test_case, fields[fractional.field_index], fractional.value);
        test_case.succeeds       = fractional.succeeds;
        test_case.painted_bounds = fractional.painted_bounds;
        cases.push_back(test_case);
    }
    for (const auto member : {&NativeContentPixelRect::x, &NativeContentPixelRect::y}) {
        GeometryCase test_case;
        test_case.bounds.*member = upper_predecessor;
        if (member == &NativeContentPixelRect::x) {
            test_case.bounds.width = 2048;
        } else {
            test_case.bounds.height = 2048;
        }
        test_case.succeeds = false;
        cases.push_back(test_case);
    }

    auto pixels = make_pixels(PixelFormat::Rgba8, 4, 4, 3);
    for (std::size_t y = 0; y < 4; ++y) {
        for (std::size_t x = 0; x < 4; ++x) {
            set_rgba8(pixels, x, y, {23, 47, 89, 255});
        }
    }
    DecodedImage           source(std::move(pixels), ImageFormat::Png);
    std::vector<std::byte> source_bytes;
    for (std::size_t y = 0; y < 4; ++y) {
        const auto row = source.pixels().row(y);
        source_bytes.insert(source_bytes.end(), row.begin(), row.end());
    }
    RasterFrameRenderer renderer;
    for (const auto is_divider : {false, true}) {
        for (std::size_t case_index = 0; case_index < cases.size(); ++case_index) {
            const auto &test_case       = cases[case_index];
            auto        composition     = make_no_frame_plan(4, 4);
            composition.layout.overlays = {
                {.id = "boundary-overlay", .bounds = {0, 0, 4, 4}, .info_bar_id = "boundary-info"},
            };
            NativeInfoBarItem item =
                is_divider ? NativeInfoBarItem(NativeDividerInfoBarItem{
                                 .id          = "boundary-divider",
                                 .bounds      = test_case.bounds,
                                 .clip_bounds = test_case.clip_bounds,
                                 .color       = {255, 255, 255, 255},
                             })
                           : NativeInfoBarItem(NativeConnectorInfoBarItem{
                                 .id          = "boundary-connector",
                                 .bounds      = test_case.bounds,
                                 .clip_bounds = test_case.clip_bounds,
                                 .render_kind = NativeConnectorRenderKind::PrimitiveVerticalLine,
                                 .color       = {255, 255, 255, 255},
                             });
            composition.info_bars = {
                {.id = "boundary-info", .items = {std::move(item)}},
            };
            const auto result  = renderer.render(source, composition);
            bool       matches = result.succeeded() == test_case.succeeds;
            if (matches && !result.succeeded()) {
                matches = result.error().code == ImageErrorCode::InvalidInput
                          && result.error().message
                                 == "Primitive Connector bounds cannot be converted to a safe "
                                    "physical rectangle.";
            }
            for (std::size_t y = 0; y < 4; ++y) {
                const auto source_row = source.pixels().row(y);
                matches               = matches
                          && std::equal(source_row.begin(),
                                        source_row.end(),
                                        source_bytes.begin() + (y * source.pixels().row_stride()));
                if (!result.succeeded()) {
                    continue;
                }
                for (std::size_t x = 0; x < 4; ++x) {
                    const auto &painted = test_case.painted_bounds;
                    const auto  is_painted =
                        static_cast<std::int64_t>(x) >= painted.x
                        && static_cast<std::int64_t>(y) >= painted.y
                        && static_cast<std::int64_t>(x) < painted.x + painted.width
                        && static_cast<std::int64_t>(y) < painted.y + painted.height;
                    const auto expected = is_painted
                                              ? std::array<unsigned char, 4>{255, 255, 255, 255}
                                              : std::array<unsigned char, 4>{23, 47, 89, 255};
                    matches = matches && get_rgba8(result.value().pixels(), x, y) == expected;
                }
            }
            if (!matches) {
                std::fprintf(
                    stderr,
                    "Primitive integer-boundary regression failed: divider=%d, case=%zu.\n",
                    is_divider ? 1 : 0,
                    case_index);
                return false;
            }
        }
    }
    return true;
}

[[nodiscard]] bool paints_subpixel_rounded_rectangles_with_inner_strokes_and_hard_clips()
{
    using watermark::core::NativeDividerInfoBarItem;
    using watermark::core::NativeRectangleDecoration;
    DecodedImage        source(PixelBuffer(8, 8, PixelFormat::Rgba8), ImageFormat::Png);
    RasterFrameRenderer renderer;
    const auto          render = [&](const NativeDividerInfoBarItem &rectangle) {
        auto composition            = make_no_frame_plan(8, 8);
        composition.layout.overlays = {
            {.id = "shape-overlay", .bounds = {0, 0, 8, 8}, .info_bar_id = "shape-info"},
        };
        composition.info_bars = {{.id = "shape-info", .items = {rectangle}}};
        return renderer.render(source, composition);
    };
    NativeDividerInfoBarItem rectangle{
        .id          = "rectangle",
        .bounds      = {1, 1, 6, 6},
        .clip_bounds = {0, 0, 8, 8},
        .color       = {255, 255, 255, 255},
        .decoration  = NativeRectangleDecoration{.corner_radius_px = 2.0},
    };
    const auto rounded = render(rectangle);
    if (!rounded.succeeded()) {
        return false;
    }
    const auto corner = get_rgba8(rounded.value().pixels(), 1, 1)[3];
    if (corner == 0 || corner == 255 || get_rgba8(rounded.value().pixels(), 0, 0)[3] != 0
        || get_rgba8(rounded.value().pixels(), 3, 3)[3] != 255
        || get_rgba8(rounded.value().pixels(), 6, 1)[3] != corner
        || get_rgba8(rounded.value().pixels(), 1, 6)[3] != corner
        || get_rgba8(rounded.value().pixels(), 6, 6)[3] != corner) {
        return false;
    }
    rectangle.decoration->corner_radius_px = 100;
    const auto clamped                     = render(rectangle);
    rectangle.decoration->corner_radius_px = 3;
    const auto circle                      = render(rectangle);
    if (!clamped.succeeded() || !circle.succeeded()) {
        return false;
    }
    double circle_area = 0;
    for (std::size_t y = 0; y < 8; ++y) {
        for (std::size_t x = 0; x < 8; ++x) {
            if (get_rgba8(clamped.value().pixels(), x, y)
                != get_rgba8(circle.value().pixels(), x, y)) {
                return false;
            }
            circle_area += get_rgba8(circle.value().pixels(), x, y)[3] / 255.0;
        }
    }
    if (std::abs(circle_area - 9.0 * std::acos(-1.0)) > 0.06) {
        return false;
    }
    rectangle.bounds      = {0.125, 0.25, 0.03125, 0.5};
    rectangle.decoration  = NativeRectangleDecoration{};
    const auto thin       = render(rectangle);
    rectangle.clip_bounds = {0.125, 0.25, 0.015625, 0.5};
    const auto clipped    = render(rectangle);
    if (!thin.succeeded() || !clipped.succeeded()
        || !approximately_equal(get_rgba8(thin.value().pixels(), 0, 0)[3], 4)
        || !approximately_equal(get_rgba8(clipped.value().pixels(), 0, 0)[3], 2)
        || get_rgba8(clipped.value().pixels(), 0, 0)[3] == 0
        || get_rgba8(thin.value().pixels(), 1, 0)[3] != 0) {
        return false;
    }
    rectangle.bounds      = {1, 1, 6, 6};
    rectangle.clip_bounds = {0, 0, 8, 8};
    rectangle.color       = {0, 0, 0, 0};
    rectangle.decoration  = NativeRectangleDecoration{
         .stroke_width_px = 0.25, .stroke_color = NativeArgbColor{255, 255, 0, 0}};
    const auto stroke = render(rectangle);
    if (!stroke.succeeded() || !approximately_equal(get_rgba8(stroke.value().pixels(), 1, 3)[3], 64)
        || get_rgba8(stroke.value().pixels(), 3, 3)[3] != 0
        || get_rgba8(stroke.value().pixels(), 0, 3)[3] != 0) {
        return false;
    }
    rectangle.color                       = {128, 255, 255, 255};
    rectangle.decoration->stroke_width_px = 2;
    rectangle.decoration->stroke_color    = NativeArgbColor{128, 255, 0, 0};
    const auto translucent                = render(rectangle);
    if (!translucent.succeeded()) {
        return false;
    }
    const auto edge = get_rgba8(translucent.value().pixels(), 1, 3);
    if (!approximately_equal(edge[0], 255) || !approximately_equal(edge[1], 156)
        || !approximately_equal(edge[2], 156) || !approximately_equal(edge[3], 192)
        || !approximately_equal(get_rgba8(translucent.value().pixels(), 3, 3)[3], 128)) {
        return false;
    }
    rectangle.decoration->stroke_width_px = 100;
    rectangle.decoration->stroke_color    = NativeArgbColor{255, 0, 0, 255};
    const auto thick                      = render(rectangle);
    if (!thick.succeeded()
        || get_rgba8(thick.value().pixels(), 3, 3)
               != std::array<unsigned char, 4>{0, 0, 255, 255}) {
        return false;
    }
    rectangle.decoration->corner_radius_px = std::numeric_limits<double>::quiet_NaN();
    if (render(rectangle).succeeded()) {
        return false;
    }
    rectangle.decoration->corner_radius_px = 0;
    rectangle.decoration->stroke_color.reset();
    return !render(rectangle).succeeded();
}

[[nodiscard]] bool renders_viewport_roi_consistently_with_full_canvas_and_upscales_sharply()
{
    using watermark::core::NativeDividerInfoBarItem;
    using watermark::core::NativeRectangleDecoration;
    using watermark::core::NativeRenderViewport;

    auto pixels = make_pixels(PixelFormat::Rgb8, 20, 12);
    for (std::size_t y = 0; y < 12; ++y) {
        for (std::size_t x = 0; x < 20; ++x) {
            set_rgb8(pixels,
                     x,
                     y,
                     {static_cast<unsigned char>(30 + x * 9),
                      static_cast<unsigned char>(50 + y * 12),
                      static_cast<unsigned char>(90 + ((x + y) % 8) * 15)});
        }
    }
    DecodedImage source(std::move(pixels), ImageFormat::Png);

    // 1. Solid + rounded photo + shadow + decorated rectangle: 1:1 ROI vs full-canvas crop.
    NativeCompositionPlan full_plan = make_no_frame_plan(28, 22);
    full_plan.layout.image_bounds   = PixelRect{.x = 4, .y = 2, .width = 20, .height = 12};
    full_plan.photo                 = NativePhotoPlan{
                        .corner_radius_px = 3.0,
                        .shadow           = watermark::core::NativePhotoShadow{.blur_radius_px = 4.0, .opacity = 0.32},
    };
    full_plan.background            = NativeBackgroundPlan{
                   .mode           = NativeBackgroundMode::Solid,
                   .blur_intensity = 0.0,
                   .solid_color    = NativeArgbColor{255, 240, 240, 245},
    };
    full_plan.layout.bottom =
        make_info_bar(PixelRect{.x = 4, .y = 14, .width = 20, .height = 8}, "bar");
    full_plan.info_bars = {{
        .id               = "bar",
        .background_color = NativeArgbColor{255, 255, 255, 255},
        .items =
            {
                NativeDividerInfoBarItem{
                    .id          = "pill",
                    .bounds      = {6.0, 15.0, 16.0, 5.0},
                    .clip_bounds = {4.0, 14.0, 20.0, 8.0},
                    .color       = {255, 20, 30, 40},
                    .decoration  = NativeRectangleDecoration{.corner_radius_px = 2.0},
                },
            },
    }};

    RasterFrameRenderer renderer;
    const auto          full_rendered = renderer.render(source, full_plan);
    if (!full_rendered.succeeded()) {
        return false;
    }

    NativeCompositionPlan roi_plan = full_plan;
    roi_plan.viewport              = NativeRenderViewport{
                     .virtual_canvas_width_px  = 28.0,
                     .virtual_canvas_height_px = 22.0,
                     .photo_bounds_px          = {4.0, 2.0, 20.0, 12.0},
                     .origin_x_px              = 2.0,
                     .origin_y_px              = 11.0,
                     .output_size              = PixelSize{.width = 24, .height = 11},
    };
    roi_plan.layout.canvas_size  = roi_plan.viewport->output_size;
    roi_plan.layout.image_bounds = PixelRect{.x = 0, .y = 0, .width = 1, .height = 1};
    roi_plan.layout.bottom =
        make_info_bar(PixelRect{.x = 2, .y = 3, .width = 20, .height = 8}, "bar");
    auto &pill       = std::get<NativeDividerInfoBarItem>(roi_plan.info_bars[0].items[0]);
    pill.bounds      = {4.0, 4.0, 16.0, 5.0};
    pill.clip_bounds = {2.0, 3.0, 20.0, 8.0};

    const auto roi_rendered = renderer.render(source, roi_plan);
    if (!roi_rendered.succeeded() || roi_rendered.value().pixels().width() != 24
        || roi_rendered.value().pixels().height() != 11) {
        return false;
    }
    for (std::size_t y = 0; y < 11; ++y) {
        for (std::size_t x = 0; x < 24; ++x) {
            const auto expected = get_rgb8(full_rendered.value().pixels(), x + 2, y + 11);
            const auto actual   = get_rgb8(roi_rendered.value().pixels(), x, y);
            if (!approximately_equal(actual, expected)) {
                return false;
            }
        }
    }

    // 2. High-magnification ROI (e.g., upscaled Overlay + blurred background + shadow) and cache reuse.
    NativeCompositionPlan zoom_plan = make_no_frame_plan(40, 24);
    zoom_plan.viewport              = NativeRenderViewport{
                     .virtual_canvas_width_px  = 800.0,
                     .virtual_canvas_height_px = 600.0,
                     .photo_bounds_px          = {40.0, 40.0, 720.0, 432.0},
                     .origin_x_px              = 60.0,
                     .origin_y_px              = 450.0,
                     .output_size              = PixelSize{.width = 40, .height = 24},
    };
    zoom_plan.layout.canvas_size = zoom_plan.viewport->output_size;
    zoom_plan.photo              = NativePhotoPlan{
                     .corner_radius_px = 12.0,
                     .shadow           = watermark::core::NativePhotoShadow{.blur_radius_px = 16.0, .opacity = 0.3},
    };
    zoom_plan.background         = NativeBackgroundPlan{
                .mode           = NativeBackgroundMode::Image,
                .blur_intensity = 0.5,
    };
    watermark::core::BlurredBackgroundWorkCache blur_cache;
    const auto zoom_first = renderer.render_base(source, zoom_plan, nullptr, &blur_cache);
    const auto zoom_second = renderer.render_base(source, zoom_plan, nullptr, &blur_cache);
    if (!zoom_first.succeeded() || !zoom_second.succeeded()) {
        return false;
    }
    for (std::size_t y = 0; y < 24; ++y) {
        for (std::size_t x = 0; x < 40; ++x) {
            if (get_rgb8(zoom_first.value().pixels(), x, y)
                != get_rgb8(zoom_second.value().pixels(), x, y)) {
                return false;
            }
        }
    }

    // 3. Viewport completely outside photo bounds.
    NativeCompositionPlan outside_plan = make_no_frame_plan(20, 10);
    outside_plan.viewport              = NativeRenderViewport{
                     .virtual_canvas_width_px  = 100.0,
                     .virtual_canvas_height_px = 80.0,
                     .photo_bounds_px          = {10.0, 10.0, 50.0, 30.0},
                     .origin_x_px              = 70.0,
                     .origin_y_px              = 50.0,
                     .output_size              = PixelSize{.width = 20, .height = 10},
    };
    outside_plan.layout.canvas_size = outside_plan.viewport->output_size;
    outside_plan.background         = NativeBackgroundPlan{
                .mode           = NativeBackgroundMode::Solid,
                .blur_intensity = 0.0,
                .solid_color    = NativeArgbColor{255, 11, 22, 33},
    };
    const auto outside_rendered = renderer.render(source, outside_plan);
    return outside_rendered.succeeded()
           && get_rgb8(outside_rendered.value().pixels(), 0, 0)
                  == std::array<unsigned char, 3>{11, 22, 33};
}

[[nodiscard]] bool crops_8_and_16_bit_rgb_rgba_losslessly_without_bleed_and_matches_viewport_blur()
{
    using watermark::core::BlurredBackgroundWorkCache;
    using watermark::core::NativeNormalizedCropRect;
    using watermark::core::NativeRenderViewport;

    const RasterFrameRenderer renderer;

    // 1. Verify all 4 1:1 crop fast paths across 8-bit & 16-bit RGB/RGBA with non-tight row stride.
    // Source is 32x24: left half (x < 16) is distinct pattern, right half (x >= 16) is bright blue.
    for (const auto format :
         {PixelFormat::Rgb8, PixelFormat::Rgba8, PixelFormat::Rgb16, PixelFormat::Rgba16}) {
        const auto info = get_pixel_format_info(format);
        PixelBuffer src_pixels(32, 24, format, 32 * info.bytes_per_pixel + 16);
        for (std::size_t y = 0; y < 24; ++y) {
            auto row = src_pixels.row(y);
            for (std::size_t x = 0; x < 32; ++x) {
                const bool          left_half = x < 16;
                const std::uint16_t r =
                    left_half ? (info.bits_per_channel == 16 ? static_cast<std::uint16_t>(50000U + x * 50U)
                                                             : static_cast<std::uint16_t>(200U + x))
                              : 0U;
                const std::uint16_t g =
                    left_half ? (info.bits_per_channel == 16 ? static_cast<std::uint16_t>(1000U + y * 40U)
                                                             : static_cast<std::uint16_t>(10U + y))
                              : 0U;
                const std::uint16_t b =
                    left_half ? 0U
                              : (info.bits_per_channel == 16 ? 65535U : 255U);
                const std::uint16_t a =
                    info.bits_per_channel == 16 ? static_cast<std::uint16_t>(40000U + y * 500U)
                                                : static_cast<std::uint16_t>(180U + y * 2U);
                const auto offset = x * info.bytes_per_pixel;
                if (info.bits_per_channel == 8) {
                    row[offset + 0] = static_cast<std::byte>(r);
                    row[offset + 1] = static_cast<std::byte>(g);
                    row[offset + 2] = static_cast<std::byte>(b);
                    if (info.has_alpha) {
                        row[offset + 3] = static_cast<std::byte>(a);
                    }
                } else {
                    std::memcpy(row.data() + offset + 0, &r, 2);
                    std::memcpy(row.data() + offset + 2, &g, 2);
                    std::memcpy(row.data() + offset + 4, &b, 2);
                    if (info.has_alpha) {
                        std::memcpy(row.data() + offset + 6, &a, 2);
                    }
                }
            }
        }
        DecodedImage source(std::move(src_pixels), ImageFormat::Png, std::nullopt);

        for (const double radius : {0.0, 4.0}) {
            NativeCompositionPlan plan;
            plan.layout.canvas_size  = PixelSize{.width = 24, .height = 24};
            plan.layout.image_bounds = PixelRect{.x = 4, .y = 4, .width = 16, .height = 16};
            plan.photo               = NativePhotoPlan{
                              .corner_radius_px = radius,
                              .source_crop      = NativeNormalizedCropRect{0.0, 4.0 / 24.0, 0.5, 16.0 / 24.0},
            };
            plan.background.mode = NativeBackgroundMode::Solid;

            RasterFrameRenderTiming timing{};
            const auto              rendered = renderer.render(source, plan, nullptr, &timing);
            if (!rendered.succeeded()) {
                return false;
            }
            if (timing.diagnostics.source_pixels != 16U * 16U) {
                return false;
            }
            const auto &dst = rendered.value().pixels();
            const auto &src = source.pixels();
            // Interior pixels (away from 4px rounded corners) must match source crop 100% bit-exact.
            for (std::size_t y = 5; y < 11; ++y) {
                for (std::size_t x = 5; x < 11; ++x) {
                    const auto src_offset = x * info.bytes_per_pixel;
                    const auto dst_offset = (4 + x) * info.bytes_per_pixel;
                    if (std::memcmp(src.row(4 + y).data() + src_offset,
                                    dst.row(4 + y).data() + dst_offset,
                                    info.bytes_per_pixel)
                        != 0) {
                        return false;
                    }
                }
            }
            if (radius > 0.0 && info.has_alpha) {
                // Top-left corner pixel (4, 4) should be fully transparent after rounding.
                const auto corner_row    = dst.row(4);
                const auto corner_offset = 4 * info.bytes_per_pixel;
                if (info.bits_per_channel == 8) {
                    if (std::to_integer<std::uint8_t>(corner_row[corner_offset + 3]) != 0U) {
                        return false;
                    }
                } else {
                    std::uint16_t corner_alpha = 1U;
                    std::memcpy(&corner_alpha, corner_row.data() + corner_offset + 6, 2);
                    if (corner_alpha != 0U) {
                        return false;
                    }
                }
            }
        }
    }

    // 2. Crop boundary zero-bleed in full-canvas blur, scaled photo, and viewport ROI blur cache invalidation.
    // 64x32 RGB8: left half (x < 32) is pure red (240, 20, 0), right half (x >= 32) is pure blue (0, 20, 240).
    PixelBuffer split_pixels(64, 32, PixelFormat::Rgb8);
    for (std::size_t y = 0; y < 32; ++y) {
        auto row = split_pixels.row(y);
        for (std::size_t x = 0; x < 64; ++x) {
            row[x * 3 + 0] = static_cast<std::byte>(x < 32 ? 240 : 0);
            row[x * 3 + 1] = static_cast<std::byte>(20);
            row[x * 3 + 2] = static_cast<std::byte>(x < 32 ? 0 : 240);
        }
    }
    DecodedImage split_source(std::move(split_pixels), ImageFormat::Png, std::nullopt);

    // Full canvas with left-half crop + image blur + upscaled photo: blue channel must be 0 everywhere!
    NativeCompositionPlan full_blur_plan;
    full_blur_plan.layout.canvas_size  = PixelSize{.width = 80, .height = 80};
    full_blur_plan.layout.image_bounds = PixelRect{.x = 8, .y = 8, .width = 64, .height = 64};
    full_blur_plan.background = NativeBackgroundPlan{
        .mode           = NativeBackgroundMode::Image,
        .blur_intensity = 0.5,
    };
    full_blur_plan.photo = NativePhotoPlan{
        .corner_radius_px = 0.0,
        .source_crop      = NativeNormalizedCropRect{0.0, 0.0, 0.5, 1.0},
    };
    const auto full_blur_res = renderer.render(split_source, full_blur_plan);
    if (!full_blur_res.succeeded()) {
        return false;
    }
    for (std::size_t y = 0; y < 80; ++y) {
        for (std::size_t x = 0; x < 80; ++x) {
            const auto px = get_rgb8(full_blur_res.value().pixels(), x, y);
            if (px[2] != 0 || px[0] < 235) {
                return false;
            }
        }
    }

    // Viewport ROI blur with BlurredBackgroundWorkCache across 512px reduced path & local halo & zero blur:
    // Switching crop from left half (red) to right half (blue) must invalidate BlurredBackgroundWorkCache.
    BlurredBackgroundWorkCache blur_cache(4);
    for (const double blur_val : {0.0, 0.05, 0.6}) {
        const double vw = blur_val > 0.5 ? 1200.0 : 80.0;
        const double vh = blur_val > 0.5 ? 1200.0 : 80.0;
        const double pb = blur_val > 0.5 ? 900.0 : 64.0;
        const double off = (vw - pb) / 2.0;

        auto make_vp_plan = [&](NativeNormalizedCropRect crop) {
            NativeCompositionPlan plan;
            plan.viewport = NativeRenderViewport{
                .virtual_canvas_width_px  = vw,
                .virtual_canvas_height_px = vh,
                .photo_bounds_px          = {off, off, pb, pb},
                .origin_x_px              = 0.0,
                .origin_y_px              = 0.0,
                .output_size              = PixelSize{.width = 64, .height = 64},
            };
            plan.layout.canvas_size  = plan.viewport->output_size;
            plan.layout.image_bounds = PixelRect{.x = 0, .y = 0, .width = 1, .height = 1};
            plan.background          = NativeBackgroundPlan{
                         .mode           = NativeBackgroundMode::Image,
                         .blur_intensity = blur_val,
            };
            plan.photo = NativePhotoPlan{
                .corner_radius_px = 0.0,
                .source_crop      = crop,
            };
            return plan;
        };

        const auto left_res = renderer.render_base(
            split_source, make_vp_plan(NativeNormalizedCropRect{0.0, 0.0, 0.5, 1.0}), nullptr, &blur_cache);
        const auto right_res = renderer.render_base(
            split_source, make_vp_plan(NativeNormalizedCropRect{0.5, 0.0, 0.5, 1.0}), nullptr, &blur_cache);
        if (!left_res.succeeded() || !right_res.succeeded()) {
            return false;
        }
        const auto left_bg  = get_rgb8(left_res.value().pixels(), 2, 2);
        const auto right_bg = get_rgb8(right_res.value().pixels(), 2, 2);
        if (left_bg[2] != 0 || left_bg[0] < 235 || right_bg[0] != 0 || right_bg[2] < 235) {
            return false;
        }
    }

    return true;
}

} // namespace

int main(int argument_count, char *arguments[])
{
    if (argument_count != 2) {
        return 1;
    }

    const auto profile_data = read_binary_file(std::filesystem::u8path(arguments[1]));
    if (profile_data.empty()) {
        return 2;
    }
    if (!crops_8_and_16_bit_rgb_rgba_losslessly_without_bleed_and_matches_viewport_blur()) {
        return 30;
    }
    if (!renders_viewport_roi_consistently_with_full_canvas_and_upscales_sharply()) {
        return 29;
    }
    if (!paints_subpixel_rounded_rectangles_with_inner_strokes_and_hard_clips()) {
        return 28;
    }

    if (!renders_padded_rgb8_with_structural_regions()) {
        return 3;
    }
    if (!preserves_primitive_rounding_and_rejects_unsafe_integer_boundaries()) {
        return 22;
    }

    if (!fills_the_entire_fixed_canvas_with_the_requested_solid_color()) {
        return 17;
    }

    if (!scales_the_complete_photo_and_applies_rounded_corners()) {
        return 4;
    }
    if (!same_size_rounded_rgb_preserves_original_preparation(profile_data)) {
        return 26;
    }
    if (!rgba_and_resized_photos_preserve_original_preparation(profile_data)) {
        return 27;
    }

    if (!renders_image_background_only_outside_source_bounds()) {
        return 5;
    }

    if (!renders_blurry_background_through_all_frame_sides()) {
        return 6;
    }

    if (!covers_landscape_and_portrait_sources_without_stretching()) {
        return 7;
    }

    if (!distinguishes_logical_blur_levels_and_records_timing()) {
        return 8;
    }

    if (!makes_blurry_rgba_background_opaque()) {
        return 9;
    }

    if (!background_cover_plans_preserve_scalar_pixels_and_budget_fallback(profile_data)) {
        return 23;
    }
    if (!background_upsample_roi_matches_full_rgba_reference(profile_data)) {
        return 24;
    }
    if (!rgba_transparency_retains_background_inside_photo_bounds(profile_data)) {
        return 25;
    }

    if (!gaussian_background_has_a_symmetric_falling_impulse_response()) {
        return 18;
    }

    if (!gaussian_background_preserves_constant_colors_and_narrow_edges()) {
        return 19;
    }

    if (!gaussian_background_preserves_16bit_color_precision()) {
        return 20;
    }

    if (!preserves_rgba8_alpha_on_a_transparent_canvas()) {
        return 10;
    }

    if (!preserves_a_prophoto_profile_and_rgba16_alpha(profile_data)) {
        return 11;
    }

    if (!preserves_padded_rgb16_without_lowering_bit_depth()) {
        return 12;
    }

    if (!rejects_invalid_geometry_and_moved_from_images()) {
        return 13;
    }

    if (!explicitly_prepares_rgba_and_16bit_images_for_jpeg()) {
        return 14;
    }

    if (!round_trips_decode_render_encode()) {
        return 15;
    }

    if (!round_trips_jpeg_decode_render_encode()) {
        return 16;
    }

    return 0;
}
