#pragma once

#include <cstddef>
#include <cstdint>
#include <cstring>
#include <optional>
#include <stdexcept>
#include <utility>
#include <vector>

#include "watermark_core/decoded_image.h"
#include "watermark_renderer/preview_frame_api.h"

namespace watermark::renderer::detail {

[[nodiscard]] inline std::optional<watermark::core::ColorProfile> copy_color_profile(
    const watermark::core::DecodedImage& source) {
    if (!source.color_profile().has_value()) {
        return std::nullopt;
    }

    return watermark::core::ColorProfile {
        .icc_data = source.color_profile()->icc_data,
    };
}

[[nodiscard]] inline std::uint16_t read_channel(
    const watermark::core::PixelBuffer& pixels,
    std::size_t x,
    std::size_t y,
    std::size_t channel) {
    const auto format = pixels.format_info();
    const auto bytes_per_channel = static_cast<std::size_t>(format.bits_per_channel / 8U);
    const auto offset = x * static_cast<std::size_t>(format.bytes_per_pixel)
        + channel * bytes_per_channel;
    const auto row = pixels.row(y);
    if (format.bits_per_channel == 8) {
        return std::to_integer<std::uint8_t>(row[offset]);
    }

    std::uint16_t sample = 0;
    std::memcpy(&sample, row.data() + offset, sizeof(sample));
    return sample;
}

inline void write_channel(
    watermark::core::PixelBuffer& pixels,
    std::size_t x,
    std::size_t y,
    std::size_t channel,
    std::uint16_t sample) {
    const auto format = pixels.format_info();
    const auto bytes_per_channel = static_cast<std::size_t>(format.bits_per_channel / 8U);
    const auto offset = x * static_cast<std::size_t>(format.bytes_per_pixel)
        + channel * bytes_per_channel;
    auto row = pixels.row(y);
    if (format.bits_per_channel == 8) {
        row[offset] = std::byte { static_cast<unsigned char>(sample) };
        return;
    }

    std::memcpy(row.data() + offset, &sample, sizeof(sample));
}

[[nodiscard]] inline std::uint16_t load_u16(const std::byte* source) noexcept {
    std::uint16_t value = 0;
    std::memcpy(&value, source, sizeof(value));
    return value;
}

[[nodiscard]] inline std::uint8_t reduce_to_u8(std::uint16_t value) noexcept {
    return static_cast<std::uint8_t>((static_cast<std::uint32_t>(value) + 128U) / 257U);
}

[[nodiscard]] inline std::uint8_t premultiply(
    std::uint8_t component,
    std::uint8_t alpha) noexcept {
    return static_cast<std::uint8_t>(
        (static_cast<std::uint32_t>(component) * alpha + 127U) / 255U);
}

// Callers retain source validation, color conversion, and checked output sizing.
[[nodiscard]] inline bool pack_bgra8_premultiplied(
    const watermark::core::PixelBuffer& pixels,
    std::uint64_t row_stride,
    std::size_t data_size,
    std::vector<std::uint8_t>& output_pixels) {
    const auto format = pixels.format();
    const auto format_info = pixels.format_info();
    std::vector<std::uint8_t> packed_pixels(data_size);
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        const auto source_row = pixels.row(y);
        auto* destination = packed_pixels.data() + (y * static_cast<std::size_t>(row_stride));
        for (std::size_t x = 0; x < pixels.width(); ++x) {
            const auto source_offset = x * static_cast<std::size_t>(format_info.bytes_per_pixel);
            const auto* source = source_row.data() + source_offset;

            std::uint8_t red = 0;
            std::uint8_t green = 0;
            std::uint8_t blue = 0;
            std::uint8_t alpha = 255U;
            switch (format) {
            case watermark::core::PixelFormat::Rgb8:
                red = static_cast<std::uint8_t>(source[0]);
                green = static_cast<std::uint8_t>(source[1]);
                blue = static_cast<std::uint8_t>(source[2]);
                break;
            case watermark::core::PixelFormat::Rgba8:
                red = static_cast<std::uint8_t>(source[0]);
                green = static_cast<std::uint8_t>(source[1]);
                blue = static_cast<std::uint8_t>(source[2]);
                alpha = static_cast<std::uint8_t>(source[3]);
                break;
            case watermark::core::PixelFormat::Rgb16:
                red = reduce_to_u8(load_u16(source));
                green = reduce_to_u8(load_u16(source + 2U));
                blue = reduce_to_u8(load_u16(source + 4U));
                break;
            case watermark::core::PixelFormat::Rgba16:
                red = reduce_to_u8(load_u16(source));
                green = reduce_to_u8(load_u16(source + 2U));
                blue = reduce_to_u8(load_u16(source + 4U));
                alpha = reduce_to_u8(load_u16(source + 6U));
                break;
            default:
                return false;
            }

            const auto destination_offset = x * 4U;
            destination[destination_offset] = premultiply(blue, alpha);
            destination[destination_offset + 1U] = premultiply(green, alpha);
            destination[destination_offset + 2U] = premultiply(red, alpha);
            destination[destination_offset + 3U] = alpha;
        }
    }

    output_pixels = std::move(packed_pixels);
    return true;
}

[[nodiscard]] inline watermark::core::DecodedImage orient_source(
    watermark::core::DecodedImage source,
    std::uint32_t orientation,
    const char* invalid_source_message,
    const char* invalid_orientation_message) {
    if (orientation == PREVIEW_IMAGE_ORIENTATION_NORMAL) {
        return std::move(source);
    }

    const auto& source_pixels = source.pixels();
    const auto format = source_pixels.format_info();
    if (source_pixels.is_empty()
        || source_pixels.width() == 0
        || source_pixels.height() == 0
        || format.bytes_per_pixel == 0) {
        throw std::invalid_argument(invalid_source_message);
    }

    const auto swaps_axes = orientation >= PREVIEW_IMAGE_ORIENTATION_TRANSPOSE;
    const auto target_width = swaps_axes ? source_pixels.height() : source_pixels.width();
    const auto target_height = swaps_axes ? source_pixels.width() : source_pixels.height();
    watermark::core::PixelBuffer target(target_width, target_height, source_pixels.format());
    const auto bytes_per_pixel = static_cast<std::size_t>(format.bytes_per_pixel);

    for (std::size_t y = 0; y < target_height; ++y) {
        for (std::size_t x = 0; x < target_width; ++x) {
            std::size_t source_x = 0;
            std::size_t source_y = 0;
            switch (orientation) {
            case PREVIEW_IMAGE_ORIENTATION_FLIP_HORIZONTAL:
                source_x = source_pixels.width() - 1U - x;
                source_y = y;
                break;
            case PREVIEW_IMAGE_ORIENTATION_ROTATE_180:
                source_x = source_pixels.width() - 1U - x;
                source_y = source_pixels.height() - 1U - y;
                break;
            case PREVIEW_IMAGE_ORIENTATION_FLIP_VERTICAL:
                source_x = x;
                source_y = source_pixels.height() - 1U - y;
                break;
            case PREVIEW_IMAGE_ORIENTATION_TRANSPOSE:
                source_x = y;
                source_y = x;
                break;
            case PREVIEW_IMAGE_ORIENTATION_ROTATE_90_CLOCKWISE:
                source_x = y;
                source_y = source_pixels.height() - 1U - x;
                break;
            case PREVIEW_IMAGE_ORIENTATION_TRANSVERSE:
                source_x = source_pixels.width() - 1U - y;
                source_y = source_pixels.height() - 1U - x;
                break;
            case PREVIEW_IMAGE_ORIENTATION_ROTATE_90_COUNTERCLOCKWISE:
                source_x = source_pixels.width() - 1U - y;
                source_y = x;
                break;
            default:
                throw std::invalid_argument(invalid_orientation_message);
            }

            const auto source_row = source_pixels.row(source_y);
            auto target_row = target.row(y);
            std::memcpy(
                target_row.data() + (x * bytes_per_pixel),
                source_row.data() + (source_x * bytes_per_pixel),
                bytes_per_pixel);
        }
    }

    return watermark::core::DecodedImage(
        std::move(target),
        source.source_format(),
        copy_color_profile(source));
}

}  // namespace watermark::renderer::detail
