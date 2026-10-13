#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <limits>
#include <span>
#include <string>
#include <vector>

#include "watermark_core/color_compositor.h"
#include "watermark_core/color_management.h"
#include "watermark_core/decoded_image.h"
#include "watermark_core/image_error.h"
#include "watermark_core/png_decoder.h"
#include "watermark_core/pixel_buffer.h"

namespace {

using watermark::core::ColorManagedCompositor;
using watermark::core::ColorProfile;
using watermark::core::ColorRenderingIntent;
using watermark::core::ColorTransform;
using watermark::core::DecodeOptions;
using watermark::core::DecodedImage;
using watermark::core::ImageErrorCode;
using watermark::core::ImageFormat;
using watermark::core::PixelBuffer;
using watermark::core::PixelFormat;
using watermark::core::PngDecoder;
using watermark::core::RgbColorProfile;
using watermark::core::SrgbRgbaColor;

constexpr std::byte k_padding_byte { 0xA5 };

void store_u16(std::span<std::byte> row, std::size_t offset, std::uint16_t value) {
    std::memcpy(row.data() + offset, &value, sizeof(value));
}

[[nodiscard]] std::uint16_t load_u16(std::span<const std::byte> row, std::size_t offset) {
    std::uint16_t value = 0;
    std::memcpy(&value, row.data() + offset, sizeof(value));
    return value;
}

[[nodiscard]] PixelBuffer make_pixels(
    PixelFormat format,
    std::size_t width,
    std::size_t height,
    std::size_t padding = 0) {
    const auto format_info = watermark::core::get_pixel_format_info(format);
    PixelBuffer pixels(
        width,
        height,
        format,
        (width * static_cast<std::size_t>(format_info.bytes_per_pixel)) + padding);
    for (std::size_t y = 0; y < height; ++y) {
        std::fill(pixels.row(y).begin(), pixels.row(y).end(), k_padding_byte);
    }

    return pixels;
}

void set_rgb8(
    PixelBuffer& pixels,
    std::size_t x,
    std::size_t y,
    std::array<unsigned char, 3> color) {
    auto row = pixels.row(y);
    const auto offset = x * 3;
    row[offset + 0] = std::byte { color[0] };
    row[offset + 1] = std::byte { color[1] };
    row[offset + 2] = std::byte { color[2] };
}

void set_rgba8(
    PixelBuffer& pixels,
    std::size_t x,
    std::size_t y,
    std::array<unsigned char, 4> color) {
    auto row = pixels.row(y);
    const auto offset = x * 4;
    row[offset + 0] = std::byte { color[0] };
    row[offset + 1] = std::byte { color[1] };
    row[offset + 2] = std::byte { color[2] };
    row[offset + 3] = std::byte { color[3] };
}

void set_rgba16(
    PixelBuffer& pixels,
    std::size_t x,
    std::size_t y,
    std::array<std::uint16_t, 4> color) {
    auto row = pixels.row(y);
    const auto offset = x * 8;
    store_u16(row, offset + 0, color[0]);
    store_u16(row, offset + 2, color[1]);
    store_u16(row, offset + 4, color[2]);
    store_u16(row, offset + 6, color[3]);
}

[[nodiscard]] std::array<unsigned char, 3> get_rgb8(
    const PixelBuffer& pixels,
    std::size_t x,
    std::size_t y) {
    const auto row = pixels.row(y);
    const auto offset = x * 3;
    return std::array<unsigned char, 3> {
        std::to_integer<unsigned char>(row[offset + 0]),
        std::to_integer<unsigned char>(row[offset + 1]),
        std::to_integer<unsigned char>(row[offset + 2]),
    };
}

[[nodiscard]] std::array<unsigned char, 4> get_rgba8(
    const PixelBuffer& pixels,
    std::size_t x,
    std::size_t y) {
    const auto row = pixels.row(y);
    const auto offset = x * 4;
    return std::array<unsigned char, 4> {
        std::to_integer<unsigned char>(row[offset + 0]),
        std::to_integer<unsigned char>(row[offset + 1]),
        std::to_integer<unsigned char>(row[offset + 2]),
        std::to_integer<unsigned char>(row[offset + 3]),
    };
}

[[nodiscard]] bool has_expected_padding(const PixelBuffer& pixels) {
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        const auto row = pixels.row(y);
        if (!std::all_of(
                row.begin() + pixels.tight_row_stride(),
                row.end(),
                [](std::byte value) { return value == k_padding_byte; })) {
            return false;
        }
    }

    return true;
}

[[nodiscard]] std::vector<std::byte> copy_effective_pixels(const PixelBuffer& pixels) {
    std::vector<std::byte> result;
    result.reserve(pixels.tight_row_stride() * pixels.height());
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        const auto row = pixels.row(y);
        result.insert(
            result.end(),
            row.begin(),
            row.begin() + static_cast<std::ptrdiff_t>(pixels.tight_row_stride()));
    }

    return result;
}

[[nodiscard]] std::vector<std::byte> read_binary_file(const std::filesystem::path& path) {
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
    input.read(reinterpret_cast<char*>(data.data()), static_cast<std::streamsize>(data.size()));
    return input ? data : std::vector<std::byte> {};
}

[[nodiscard]] bool fills_in_linear_light() {
    auto pixels = make_pixels(PixelFormat::Rgb8, 1, 1);
    set_rgb8(pixels, 0, 0, { 0, 0, 0 });
    DecodedImage destination(std::move(pixels), ImageFormat::Png);

    const auto result = ColorManagedCompositor::fill_srgb_rectangle(
        destination,
        0,
        0,
        1,
        1,
        SrgbRgbaColor { .red = 255, .green = 255, .blue = 255, .alpha = 128 });
    if (!result.succeeded()) {
        return false;
    }

    const auto output = get_rgb8(destination.pixels(), 0, 0);
    return std::all_of(
        output.begin(),
        output.end(),
        [](unsigned char value) { return value >= 186 && value <= 190; });
}

[[nodiscard]] bool accepts_all_compositor_rendering_intents() {
    constexpr std::array intents {
        ColorRenderingIntent::Perceptual,
        ColorRenderingIntent::RelativeColorimetric,
        ColorRenderingIntent::Saturation,
        ColorRenderingIntent::AbsoluteColorimetric,
    };
    auto source_pixels = make_pixels(PixelFormat::Rgba8, 1, 1, 3);
    set_rgba8(source_pixels, 0, 0, { 255, 255, 255, 128 });
    DecodedImage source(std::move(source_pixels), ImageFormat::Png);
    for (const auto intent : intents) {
        auto composite_pixels = make_pixels(PixelFormat::Rgb8, 1, 1, 5);
        auto fill_pixels = make_pixels(PixelFormat::Rgb8, 1, 1, 5);
        set_rgb8(composite_pixels, 0, 0, { 0, 0, 0 });
        set_rgb8(fill_pixels, 0, 0, { 0, 0, 0 });
        DecodedImage composite_destination(std::move(composite_pixels), ImageFormat::Png);
        DecodedImage fill_destination(std::move(fill_pixels), ImageFormat::Png);
        const auto composite_result = ColorManagedCompositor::composite(
            composite_destination, source, 0, 0, intent);
        const auto fill_result = ColorManagedCompositor::fill_srgb_rectangle(
            fill_destination, 0, 0, 1, 1,
            SrgbRgbaColor { .red = 255, .green = 255, .blue = 255, .alpha = 128 }, intent);
        if (!composite_result.succeeded()
            || !fill_result.succeeded()
            || get_rgb8(composite_destination.pixels(), 0, 0) != get_rgb8(fill_destination.pixels(), 0, 0)
            || get_rgb8(fill_destination.pixels(), 0, 0) == std::array<unsigned char, 3> { 0, 0, 0 }
            || !has_expected_padding(composite_destination.pixels())
            || !has_expected_padding(fill_destination.pixels())) {
            return false;
        }
    }

    return true;
}

[[nodiscard]] bool rejects_invalid_compositor_inputs_before_noop() {
    DecodedImage destination(make_pixels(PixelFormat::Rgb8, 2, 1, 5), ImageFormat::Png);
    const auto destination_row = destination.pixels().row(0);
    const std::vector<std::byte> before(destination_row.begin(), destination_row.end());
    DecodedImage source(
        make_pixels(PixelFormat::Rgb8, 2, 1, 5), ImageFormat::Png,
        ColorProfile { .icc_data = { std::byte { 0 } } });
    auto retained_source = std::move(source.pixels());
    const auto invalid_intent = static_cast<ColorRenderingIntent>(99);
    const auto composite_intent = ColorManagedCompositor::composite(
        destination, source, 99, 99, invalid_intent);
    const auto composite_storage = ColorManagedCompositor::composite(destination, source, 99, 99);
    const auto transparent_intent = ColorManagedCompositor::fill_srgb_rectangle(
        destination, 99, 99, 0, 0, SrgbRgbaColor { .alpha = 0 }, invalid_intent);
    DecodedImage empty_destination(make_pixels(PixelFormat::Rgb8, 2, 1), ImageFormat::Png);
    empty_destination.pixels() = PixelBuffer {};
    const auto fill_intent = ColorManagedCompositor::fill_srgb_rectangle(
        empty_destination, 99, 99, 0, 0, SrgbRgbaColor { .alpha = 0 }, invalid_intent);
    const auto fill_storage = ColorManagedCompositor::fill_srgb_rectangle(
        empty_destination, 99, 99, 0, 0, SrgbRgbaColor { .alpha = 0 });
    const auto destination_storage = ColorManagedCompositor::composite(
        empty_destination, destination, 99, 99);
    DecodedImage clipped_source(
        make_pixels(PixelFormat::Rgb8, 1, 1), ImageFormat::Png,
        ColorProfile { .icc_data = { std::byte { 0 } } });
    const auto clipped_profile = ColorManagedCompositor::composite(destination, clipped_source, 99, 99);
    return !composite_intent.succeeded()
        && composite_intent.error().code == ImageErrorCode::InvalidInput
        && composite_intent.error().message == "The requested color rendering intent is not supported."
        && !composite_storage.succeeded()
        && composite_storage.error().code == ImageErrorCode::InvalidInput
        && composite_storage.error().message == "The compositor requires valid source and destination pixel storage."
        && !transparent_intent.succeeded()
        && transparent_intent.error().code == ImageErrorCode::InvalidInput
        && transparent_intent.error().message == composite_intent.error().message
        && !fill_intent.succeeded()
        && fill_intent.error().code == ImageErrorCode::InvalidInput
        && fill_intent.error().message == composite_intent.error().message
        && !fill_storage.succeeded()
        && fill_storage.error().code == ImageErrorCode::InvalidInput
        && fill_storage.error().message == "The compositor requires valid destination pixel storage."
        && !destination_storage.succeeded()
        && destination_storage.error().code == ImageErrorCode::InvalidInput
        && destination_storage.error().message == composite_storage.error().message
        && clipped_profile.succeeded()
        && empty_destination.pixels().is_empty()
        && std::equal(before.begin(), before.end(), destination.pixels().row(0).begin())
        && std::equal(before.begin(), before.end(), retained_source.row(0).begin());
}

[[nodiscard]] bool opaque_full_canvas_fill_matches_generic_path(
    const std::vector<std::byte>& prophoto_profile_data) {
    constexpr std::array<PixelFormat, 4> formats {
        PixelFormat::Rgb8,
        PixelFormat::Rgba8,
        PixelFormat::Rgb16,
        PixelFormat::Rgba16,
    };
    constexpr SrgbRgbaColor fill_color {
        .red = 255,
        .green = 255,
        .blue = 255,
        .alpha = 255,
    };

    for (const auto format : formats) {
        auto fast_pixels = make_pixels(format, 3, 2, 5);
        auto generic_pixels = make_pixels(format, 5, 4, 5);
        DecodedImage fast(
            std::move(fast_pixels),
            ImageFormat::Png,
            ColorProfile { .icc_data = prophoto_profile_data });
        DecodedImage generic(
            std::move(generic_pixels),
            ImageFormat::Png,
            ColorProfile { .icc_data = prophoto_profile_data });
        const auto fast_result = ColorManagedCompositor::fill_srgb_rectangle(
            fast,
            0,
            0,
            fast.pixels().width(),
            fast.pixels().height(),
            fill_color);
        const auto generic_result = ColorManagedCompositor::fill_srgb_rectangle(
            generic,
            1,
            1,
            fast.pixels().width(),
            fast.pixels().height(),
            fill_color);
        if (!fast_result.succeeded()
            || !generic_result.succeeded()
            || !has_expected_padding(fast.pixels())
            || !has_expected_padding(generic.pixels())) {
            return false;
        }

        const auto bytes_per_pixel = static_cast<std::size_t>(
            watermark::core::get_pixel_format_info(format).bytes_per_pixel);
        for (std::size_t y = 0; y < fast.pixels().height(); ++y) {
            const auto fast_row = fast.pixels().row(y);
            const auto generic_row = generic.pixels().row(y + 1);
            for (std::size_t x = 0; x < fast.pixels().width(); ++x) {
                const auto fast_offset = x * bytes_per_pixel;
                const auto generic_offset = (x + 1U) * bytes_per_pixel;
                if (!std::equal(
                        fast_row.begin() + static_cast<std::ptrdiff_t>(fast_offset),
                        fast_row.begin() + static_cast<std::ptrdiff_t>(fast_offset + bytes_per_pixel),
                        generic_row.begin() + static_cast<std::ptrdiff_t>(generic_offset))) {
                    return false;
                }
            }
        }
    }

    return true;
}

[[nodiscard]] bool composites_between_profiles_and_preserves_profile(
    const std::vector<std::byte>& prophoto_profile_data) {
    const auto destination_profile = RgbColorProfile::from_icc_bytes(prophoto_profile_data);
    const auto srgb_profile = RgbColorProfile::create_srgb();
    if (!destination_profile.succeeded() || !srgb_profile.succeeded()) {
        return false;
    }

    auto source_pixels = make_pixels(PixelFormat::Rgba8, 2, 1, 3);
    set_rgba8(source_pixels, 0, 0, { 255, 0, 0, 128 });
    set_rgba8(source_pixels, 1, 0, { 21, 87, 203, 0 });
    DecodedImage source(std::move(source_pixels), ImageFormat::Png);

    auto srgb_baseline = make_pixels(PixelFormat::Rgb8, 2, 1, 3);
    set_rgb8(srgb_baseline, 0, 0, { 0, 0, 255 });
    set_rgb8(srgb_baseline, 1, 0, { 0, 0, 0 });
    auto destination_pixels = make_pixels(PixelFormat::Rgb8, 2, 1, 3);
    const auto to_prophoto = ColorTransform::create(
        srgb_profile.value(),
        destination_profile.value(),
        PixelFormat::Rgb8);
    if (!to_prophoto.succeeded()
        || !to_prophoto.value().apply(srgb_baseline, destination_pixels).succeeded()) {
        return false;
    }

    DecodedImage destination(
        std::move(destination_pixels),
        ImageFormat::Png,
        ColorProfile { .icc_data = prophoto_profile_data });
    const auto original_profile = destination.color_profile()->icc_data;
    const auto original_transparent_target = get_rgb8(destination.pixels(), 1, 0);

    const auto result = ColorManagedCompositor::composite(destination, source, 0, 0);
    if (!result.succeeded()
        || !destination.color_profile().has_value()
        || destination.color_profile()->icc_data != original_profile
        || get_rgb8(destination.pixels(), 1, 0) != original_transparent_target
        || !has_expected_padding(destination.pixels())) {
        return false;
    }

    PixelBuffer restored_pixels(2, 1, PixelFormat::Rgb8);
    const auto to_srgb = ColorTransform::create(
        destination_profile.value(),
        srgb_profile.value(),
        PixelFormat::Rgb8);
    if (!to_srgb.succeeded()
        || !to_srgb.value().apply(destination.pixels(), restored_pixels).succeeded()) {
        return false;
    }

    const auto restored = get_rgb8(restored_pixels, 0, 0);
    return restored[0] >= 180
        && restored[0] <= 194
        && restored[1] <= 8
        && restored[2] >= 180
        && restored[2] <= 194;
}

[[nodiscard]] bool uses_straight_alpha_and_preserves_transparent_pixels() {
    auto source_pixels = make_pixels(PixelFormat::Rgba8, 2, 1, 5);
    set_rgba8(source_pixels, 0, 0, { 255, 0, 0, 128 });
    set_rgba8(source_pixels, 1, 0, { 37, 89, 211, 0 });
    DecodedImage source(std::move(source_pixels), ImageFormat::Png);

    auto destination_pixels = make_pixels(PixelFormat::Rgba8, 2, 1, 5);
    set_rgba8(destination_pixels, 0, 0, { 17, 37, 79, 200 });
    set_rgba8(destination_pixels, 1, 0, { 81, 35, 17, 95 });
    DecodedImage destination(std::move(destination_pixels), ImageFormat::Png);
    const auto transparent_target = get_rgba8(destination.pixels(), 1, 0);

    const auto result = ColorManagedCompositor::composite(destination, source, 0, 0);
    if (!result.succeeded() || !has_expected_padding(destination.pixels())) {
        return false;
    }

    const auto blended = get_rgba8(destination.pixels(), 0, 0);
    const auto expected_alpha = static_cast<int>(std::lround(
        ((128.0 / 255.0) + ((200.0 / 255.0) * (1.0 - (128.0 / 255.0)))) * 255.0));
    return std::abs(static_cast<int>(blended[3]) - expected_alpha) <= 1
        && blended[0] > 17
        && get_rgba8(destination.pixels(), 1, 0) == transparent_target;
}

[[nodiscard]] bool composites_rgba16_without_touching_padding() {
    auto source_pixels = make_pixels(PixelFormat::Rgba16, 1, 1, 4);
    set_rgba16(source_pixels, 0, 0, { 0xFFFF, 0x0000, 0x0000, 0x8000 });
    DecodedImage source(std::move(source_pixels), ImageFormat::Png);

    auto destination_pixels = make_pixels(PixelFormat::Rgba16, 1, 1, 4);
    set_rgba16(destination_pixels, 0, 0, { 0x0000, 0x0000, 0x0000, 0x8000 });
    DecodedImage destination(std::move(destination_pixels), ImageFormat::Png);

    const auto result = ColorManagedCompositor::composite(destination, source, 0, 0);
    if (!result.succeeded() || !has_expected_padding(destination.pixels())) {
        return false;
    }

    const auto row = destination.pixels().row(0);
    const auto alpha = load_u16(row, 6);
    return alpha > 0x8000 && alpha < 0xFFFF && load_u16(row, 0) != 0;
}

[[nodiscard]] bool clips_layers_and_rejects_self_compositing() {
    auto source_pixels = make_pixels(PixelFormat::Rgb8, 2, 2);
    for (std::size_t y = 0; y < 2; ++y) {
        for (std::size_t x = 0; x < 2; ++x) {
            set_rgb8(source_pixels, x, y, { 255, 0, 0 });
        }
    }
    DecodedImage source(std::move(source_pixels), ImageFormat::Png);

    auto destination_pixels = make_pixels(PixelFormat::Rgb8, 3, 2, 3);
    for (std::size_t y = 0; y < 2; ++y) {
        for (std::size_t x = 0; x < 3; ++x) {
            set_rgb8(destination_pixels, x, y, { 0, 0, 0 });
        }
    }
    DecodedImage destination(std::move(destination_pixels), ImageFormat::Png);

    const auto clipped = ColorManagedCompositor::composite(destination, source, 2, 1);
    const auto after_clip = get_rgb8(destination.pixels(), 2, 1);
    const auto before_clip = get_rgb8(destination.pixels(), 1, 1);
    const auto far_left = ColorManagedCompositor::composite(
        destination,
        source,
        std::numeric_limits<std::int64_t>::min(),
        0);
    const auto far_right = ColorManagedCompositor::composite(
        destination,
        source,
        std::numeric_limits<std::int64_t>::max(),
        0);
    const auto self = ColorManagedCompositor::composite(destination, destination, 0, 0);
    const auto clipped_self = ColorManagedCompositor::composite(
        destination,
        destination,
        std::numeric_limits<std::int64_t>::max(),
        0);
    return clipped.succeeded()
        && after_clip[0] > 0
        && before_clip == std::array<unsigned char, 3> { 0, 0, 0 }
        && far_left.succeeded()
        && far_right.succeeded()
        && !self.succeeded()
        && self.error().code == ImageErrorCode::InvalidInput
        && clipped_self.succeeded()
        && has_expected_padding(destination.pixels());
}

[[nodiscard]] bool composites_a_real_logo_on_a_prophoto_canvas(
    const std::filesystem::path& logo_path,
    const std::vector<std::byte>& prophoto_profile_data) {
    PngDecoder decoder;
    auto source = decoder.decode(logo_path, DecodeOptions {});
    if (!source.succeeded()) {
        return false;
    }

    const auto source_width = source.value().pixels().width();
    const auto source_height = source.value().pixels().height();
    if (source_width == 0 || source_height == 0
        || source_width > (std::numeric_limits<std::size_t>::max() - 16)
        || source_height > (std::numeric_limits<std::size_t>::max() - 16)) {
        return false;
    }

    auto destination_pixels = make_pixels(
        PixelFormat::Rgb16,
        source_width + 16,
        source_height + 16,
        6);
    for (std::size_t y = 0; y < destination_pixels.height(); ++y) {
        for (std::size_t x = 0; x < destination_pixels.width(); ++x) {
            auto row = destination_pixels.row(y);
            const auto offset = x * 6;
            store_u16(row, offset + 0, 0x8000);
            store_u16(row, offset + 2, 0x8000);
            store_u16(row, offset + 4, 0x8000);
        }
    }
    DecodedImage destination(
        std::move(destination_pixels),
        ImageFormat::Png,
        ColorProfile { .icc_data = prophoto_profile_data });
    const auto before = copy_effective_pixels(destination.pixels());

    const auto result = ColorManagedCompositor::composite(destination, source.value(), 8, 8);
    return result.succeeded()
        && destination.color_profile().has_value()
        && destination.color_profile()->icc_data == prophoto_profile_data
        && copy_effective_pixels(destination.pixels()) != before
        && has_expected_padding(destination.pixels());
}

}  // namespace

int main(int argument_count, char* arguments[]) {
    if (argument_count != 3) {
        return 1;
    }

    const auto prophoto_profile_data = read_binary_file(std::filesystem::u8path(arguments[1]));
    if (prophoto_profile_data.empty()) {
        return 2;
    }

    if (!fills_in_linear_light()) {
        return 3;
    }

    if (!opaque_full_canvas_fill_matches_generic_path(prophoto_profile_data)) {
        return 4;
    }

    if (!composites_between_profiles_and_preserves_profile(prophoto_profile_data)) {
        return 5;
    }

    if (!uses_straight_alpha_and_preserves_transparent_pixels()) {
        return 6;
    }

    if (!composites_rgba16_without_touching_padding()) {
        return 7;
    }

    if (!clips_layers_and_rejects_self_compositing()) {
        return 8;
    }

    if (!composites_a_real_logo_on_a_prophoto_canvas(
            std::filesystem::u8path(arguments[2]),
            prophoto_profile_data)) {
        return 9;
    }

    if (!accepts_all_compositor_rendering_intents()) {
        return 10;
    }

    if (!rejects_invalid_compositor_inputs_before_noop()) {
        return 11;
    }

    return 0;
}
